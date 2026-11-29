using System.Diagnostics;
using HazzKaraokeHoster.Playback;

namespace HazzKaraokeHoster.App;

// One model per application, shared by both decks and preparation. Never called
// from an audio callback. Cancelling one deck cannot terminate the other deck's model.
internal static class LiveStemEngine
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static Process? _process;
    private static Task<string>? _errors;
    private static string? _directory;
    private static string _status = "Not loaded";
    internal static string Status => Volatile.Read(ref _status);
    internal static int ProcessStarts { get; private set; }
    static LiveStemEngine() => AppDomain.CurrentDomain.ProcessExit += (_, _) => Shutdown();
    internal static void Shutdown()
    {
        Volatile.Write(ref _status, "Not loaded");
        var process = Interlocked.Exchange(ref _process, null);
        if (process is null) return;
        try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        process.Dispose();
    }
    private static async Task EnsureStarted(string directory)
    {
        if (_process is { HasExited: false } && _directory == directory) return;
        Shutdown();
        Volatile.Write(ref _status, "Loading model in background…");
        var start = new ProcessStartInfo(Path.Combine(directory, "python", "python.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = directory,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add("-B"); start.ArgumentList.Add(Path.Combine(directory, "live_stems.py"));
        var process = _process = Process.Start(start) ?? throw new IOException("Could not start the Live Stems engine.");
        _directory = directory; ProcessStarts++;
        try { process.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        _errors = process.StandardError.ReadToEndAsync();
        var header = new byte[4];
        try
        {
            await process.StandardOutput.BaseStream.ReadExactlyAsync(header).AsTask().WaitAsync(TimeSpan.FromSeconds(45)).ConfigureAwait(false);
            if (!header.AsSpan().SequenceEqual("HST1"u8)) throw new InvalidDataException("Unexpected Live Stems protocol.");
            Volatile.Write(ref _status, "Warm • shared CPU model • saved-block cache");
        }
        catch { Shutdown(); throw; }
    }
    internal static async Task WarmAsync(string directory, CancellationToken token)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try { token.ThrowIfCancellationRequested(); await EnsureStarted(directory).ConfigureAwait(false); }
        finally { Gate.Release(); }
    }
    internal static async Task<LiveStemBlock> ComputeAsync(string directory, string identity, long start, int frames, int prefix, int keep, byte[] payload, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (LiveStemCache.Read(identity, start) is {} cached) return cached;
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();
            // Another deck or preparation job may have produced this while we waited.
            if (LiveStemCache.Read(identity, start) is {} shared) return shared;
            await EnsureStarted(directory).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var process = _process!;
            var result = new byte[frames * 32];
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try
            {
                var input = process.StandardInput.BaseStream; var output = process.StandardOutput.BaseStream;
                await input.WriteAsync(BitConverter.GetBytes(frames), timeout.Token).ConfigureAwait(false);
                await input.WriteAsync(payload.AsMemory(0, frames * 8), timeout.Token).ConfigureAwait(false);
                await input.FlushAsync(timeout.Token).ConfigureAwait(false);
                // Always drain an in-flight response, even if the requesting deck stops.
                // This keeps the shared binary stream aligned for the other deck.
                await output.ReadExactlyAsync(result, timeout.Token).ConfigureAwait(false);
            }
            catch { Shutdown(); throw; }
            var samples = new float[keep * 8];
            for (int stem = 0; stem < 4; stem++)
                Buffer.BlockCopy(result, (stem * frames + prefix) * 8, samples, stem * keep * 8, keep * 8);
            var block = new LiveStemBlock(start, keep, samples);
            LiveStemCache.Write(identity, block);
            token.ThrowIfCancellationRequested();
            return block;
        }
        finally { Gate.Release(); }
    }
}

using System.Security.Cryptography;
using System.Text;
using LibVLCSharp.Shared;
using NAudio.Wave;

namespace HazzKaraokeHoster.App;

// Normalize legacy MPEG program streams before opening them in the Windows
// karaoke player. VLC is used offline; it never drives the playback clock.
public static class LegacyMpegKaraoke
{
    public static bool AppliesTo(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".mpg" or ".mpeg";

    public static Task<string> PrepareAsync(string path, string cache, CancellationToken cancellationToken)
        => Task.Run(() => Prepare(path, cache, cancellationToken), cancellationToken);

    private static string Prepare(string path, string cache, CancellationToken token)
    {
        var info = new FileInfo(path);
        var length = info.Length;
        var modified = info.LastWriteTimeUtc;
        var identity = $"mpeg-v2|{info.FullName.ToUpperInvariant()}|{length}|{modified.Ticks}";
        Directory.CreateDirectory(cache);
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        var destination = Path.Combine(cache, key + ".mp4");
        if (File.Exists(destination)) return destination;
        var cadence = SequenceCadence(info.FullName, token);
        var temporary = Path.Combine(cache, Guid.NewGuid().ToString("N") + ".partial.mp4");
        try
        {
            LibVLCSharp.Shared.Core.Initialize(Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64"));
            using (var engine = new LibVLC("--no-video-title-show", "--avcodec-hw=none"))
            using (var player = new MediaPlayer(engine))
            using (var media = new Media(engine, new Uri(info.FullName)))
            {
                // Output only to a generated cache file. Never write to the source.
                // Paths with spaces and apostrophes are conveyed via the file URI.
                var target = temporary.Replace('\\', '/');
                if (target.Contains('\'') || target.Contains('"'))
                    throw new IOException("The MPEG compatibility cache path contains unsupported quote characters.");
                media.AddOption($":sout=#transcode{{vcodec=mp4v,vb=2000,{cadence}venc=avcodec{{keyint=30}},acodec=mp4a,ab=192,channels=2,samplerate=44100}}:std{{access=file,mux=mp4,dst='{target}'}}");
                var ended = 0;
                var failed = 0;
                player.EndReached += (_, _) => Volatile.Write(ref ended, 1);
                player.EncounteredError += (_, _) => Volatile.Write(ref failed, 1);
                token.ThrowIfCancellationRequested();
                if (!player.Play(media)) throw new IOException("Could not open the MPEG for conversion.");
                try
                {
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    while (Volatile.Read(ref ended) == 0)
                    {
                        token.ThrowIfCancellationRequested();
                        if (Volatile.Read(ref failed) != 0) throw new IOException("Could not decode the MPEG.");
                        if (timer.Elapsed > TimeSpan.FromMinutes(10)) throw new TimeoutException("MPEG conversion timed out.");
                        token.WaitHandle.WaitOne(100);
                    }
                }
                finally { player.Stop(); }
            }
            token.ThrowIfCancellationRequested();
            using (var audio = new MediaFoundationReader(temporary))
                if (audio.TotalTime <= TimeSpan.Zero) throw new InvalidDataException("The converted MPEG did not contain readable audio.");
            info.Refresh();
            if (info.Length != length || info.LastWriteTimeUtc != modified)
                throw new IOException("The MPEG changed during conversion; reload it to try again.");
            try { File.Move(temporary, destination); }
            catch (IOException) when (File.Exists(destination)) { }
            return destination;
        }
        finally
        {
            try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
    private static string SequenceCadence(string path, CancellationToken token)
    {
        // Read the MPEG sequence header before choosing a constant output rate.
        // Keep PAL and film sources at their own cadence rather than forcing NTSC.
        using var stream = File.OpenRead(path);
        var prefix = new byte[(int)Math.Min(stream.Length, 1024 * 1024)];
        token.ThrowIfCancellationRequested();
        stream.ReadExactly(prefix);
        for (int i = 0; i + 7 < prefix.Length; i++)
        {
            if (prefix[i] != 0 || prefix[i + 1] != 0 || prefix[i + 2] != 1 || prefix[i + 3] != 0xb3) continue;
            return (prefix[i + 7] & 15) switch
            {
                1 => "fps=23.976,", 2 => "fps=24,", 3 => "fps=25,", 4 => "fps=29.97,",
                5 => "fps=30,", 6 => "fps=50,", 7 => "fps=59.94,", 8 => "fps=60,", _ => ""
            };
        }
        return "";
    }

}

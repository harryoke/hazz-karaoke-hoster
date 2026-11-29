using System.Runtime.InteropServices;
using HazzKaraokeHoster.Playback;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace HazzKaraokeHoster.App;

internal static class LiveStemWorker
{
    internal static string EngineDirectory => Path.Combine(AppContext.BaseDirectory, "LiveStems");
    internal static bool Available => HasEngine(EngineDirectory);
    private static bool HasEngine(string engine) => File.Exists(Path.Combine(engine, "python", "python.exe")) &&
        File.Exists(Path.Combine(engine, "live_stems.py")) && File.Exists(Path.Combine(engine, "hdemucs_high_trained.pt"));
    internal static async Task WarmAsync(CancellationToken token = default, string? engineDirectory = null)
    {
        var engine = engineDirectory ?? EngineDirectory;
        if (HasEngine(engine)) await LiveStemEngine.WarmAsync(engine, token).ConfigureAwait(false);
    }
    internal static async Task RunAsync(string path, LiveStemSampleProvider sink, CancellationToken token, string? engineDirectory = null)
    {
        token.ThrowIfCancellationRequested();
        var engine = engineDirectory ?? EngineDirectory;
        if (!HasEngine(engine)) throw new InvalidOperationException("Install the LiveStems engine beside Hazz.");
        var identity = LiveStemCache.Identity(path);
        using var decoder = new SequentialStereoDecoder(path);
        var work = new float[(LiveStemBlock.BlockFrames + LiveStemBlock.Rate) * 2];
        var payload = new byte[work.Length * 4];
        var blocks = new SortedDictionary<long, LiveStemBlock>();
        long eof = long.MaxValue;
        try
        {
            while (!token.IsCancellationRequested)
            {
                long current = sink.Playhead / LiveStemBlock.BlockFrames * LiveStemBlock.BlockFrames;
                foreach (long key in blocks.Keys.Where(k => k < current - LiveStemBlock.BlockFrames || k > current + 3L * LiveStemBlock.BlockFrames).ToArray()) blocks.Remove(key);
                long next = current;
                while (blocks.ContainsKey(next)) next += LiveStemBlock.BlockFrames;
                if (next >= eof || next > current + 3L * LiveStemBlock.BlockFrames || sink.Mask is 0 or 15)
                {
                    await Task.Delay(sink.Mask is 0 or 15 ? 250 : 60, token).ConfigureAwait(false); continue;
                }
                var block = LiveStemCache.Read(identity, next);
                if (block is null)
                    block = await DecodeBlock(engine, identity, next, decoder, work, payload, token).ConfigureAwait(false);
                if (block is null) { eof = Math.Min(eof, next); continue; }
                if (block.Frames < LiveStemBlock.BlockFrames) eof = Math.Min(eof, next + block.Frames);
                blocks[next] = block;
                sink.Publish(blocks.Values.ToArray());
            }
        }
        finally { sink.Publish([]); }
    }
    internal static Task PrepareAsync(string path, TimeSpan start, IProgress<TimeSpan>? progress, CancellationToken token, string? engineDirectory = null)
        => PrepareRangeAsync(path, start, progress, token, engineDirectory, int.MaxValue);
    internal static Task PrepareStartAsync(string path, TimeSpan start, CancellationToken token, string? engineDirectory = null)
        => PrepareRangeAsync(path, start, null, token, engineDirectory, 3);
    private static async Task PrepareRangeAsync(string path, TimeSpan start, IProgress<TimeSpan>? progress, CancellationToken token, string? engineDirectory, int maxBlocks)
    {
        var engine = engineDirectory ?? EngineDirectory;
        if (!HasEngine(engine)) throw new InvalidOperationException("Install the LiveStems engine beside Hazz.");
        var identity = LiveStemCache.Identity(path);
        using var decoder = new SequentialStereoDecoder(path);
        var work = new float[(LiveStemBlock.BlockFrames + LiveStemBlock.Rate) * 2];
        var payload = new byte[work.Length * 4];
        long next = Math.Max(0, (long)(start.TotalSeconds * LiveStemBlock.Rate)) / LiveStemBlock.BlockFrames * LiveStemBlock.BlockFrames;
        for (int prepared = 0; prepared < maxBlocks; prepared++)
        {
            token.ThrowIfCancellationRequested();
            var block = LiveStemCache.Read(identity, next) ?? await DecodeBlock(engine, identity, next, decoder, work, payload, token).ConfigureAwait(false);
            if (block is null) break;
            progress?.Report(TimeSpan.FromSeconds((next + block.Frames) / (double)LiveStemBlock.Rate));
            if (block.Frames < LiveStemBlock.BlockFrames) break;
            next += LiveStemBlock.BlockFrames;
            // Live deck requests get a turn between preparation blocks.
            await Task.Delay(40, token).ConfigureAwait(false);
        }
    }
    private static async Task<LiveStemBlock?> DecodeBlock(string engine, string identity, long next, SequentialStereoDecoder decoder, float[] work, byte[] payload, CancellationToken token)
    {
        const int context = LiveStemBlock.Rate / 2;
        long left = Math.Max(0, next - context);
        int prefix = (int)(next - left);
        int frames = decoder.ReadAt(left, work, token) / 2;
        int keep = Math.Min(LiveStemBlock.BlockFrames, frames - prefix);
        if (keep <= 0) return null;
        MemoryMarshal.AsBytes(work.AsSpan(0, frames * 2)).CopyTo(payload);
        return await LiveStemEngine.ComputeAsync(engine, identity, next, frames, prefix, keep, payload, token).ConfigureAwait(false);
    }

    // Read sequentially from the start for sample alignment, even with compressed
    // formats whose native seek lands on a nearby packet rather than the exact sample.
    private sealed class SequentialStereoDecoder : IDisposable
    {
        private readonly string _path;
        private MediaFoundationReader? _reader;
        private ISampleProvider? _samples;
        private long _cursor;
        private readonly float[] _skip = new float[16384];
        private readonly float[] _tail = new float[LiveStemBlock.Rate * 4];
        private int _tailCount;

        public SequentialStereoDecoder(string path) => _path = path;
        private void Open()
        {
            _reader?.Dispose();
            _reader = new MediaFoundationReader(_path);
            ISampleProvider samples = _reader.ToSampleProvider();
            if (samples.WaveFormat.Channels == 1) samples = new MonoToStereoSampleProvider(samples);
            if (samples.WaveFormat.Channels != 2) throw new InvalidDataException("Live Stems requires mono or stereo audio.");
            _samples = samples.WaveFormat.SampleRate == LiveStemBlock.Rate ? samples
                : new WdlResamplingSampleProvider(samples, LiveStemBlock.Rate);
            _cursor = 0;
            _tailCount = 0;
        }

        public int ReadAt(long startFrame, float[] target, CancellationToken token)
        {
            long start = startFrame * 2;
            if (_samples is null || start < _cursor - _tailCount) Open();
            while (_cursor < start)
            {
                token.ThrowIfCancellationRequested();
                int read = _samples!.Read(_skip, 0, (int)Math.Min(_skip.Length, start - _cursor));
                if (read <= 0) return 0;
                _cursor += read;
                _tailCount = 0;
            }
            int copied = (int)(_cursor - start);
            if (copied > 0) Array.Copy(_tail, _tailCount - copied, target, 0, copied);
            int total = copied;
            while (total < target.Length)
            {
                token.ThrowIfCancellationRequested();
                int read = _samples!.Read(target, total, target.Length - total);
                if (read <= 0) break;
                total += read;
                _cursor += read;
            }
            _tailCount = Math.Min(total, _tail.Length);
            Array.Copy(target, total - _tailCount, _tail, 0, _tailCount);
            return total;
        }

        public void Dispose() => _reader?.Dispose();
    }
}

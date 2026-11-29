using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HazzKaraokeHoster.Playback;
using NAudio.Wave;

namespace HazzKaraokeHoster.App;

public static class MusicBeatAnalysisService
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly ConcurrentDictionary<string, BeatGridAnalysis> Cache = new();
    public static string CacheDirectory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hazz Karaoke Hoster", "BeatAnalysis-v2");
    public static async Task<BeatGridAnalysis> AnalyzeAsync(string path, CancellationToken token)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var file = new FileInfo(path);
            string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant() + "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks + "|onset-v2-kick-coherence")));
            if (Cache.TryGetValue(key, out var ready)) return ready;
            string cached = Path.Combine(CacheDirectory, key + ".json");
            try
            {
                if (File.Exists(cached) && JsonSerializer.Deserialize<BeatGridAnalysis>(File.ReadAllText(cached)) is {} saved &&
                    double.IsFinite(saved.Bpm) && double.IsFinite(saved.Confidence) && saved.Confidence is >= 0 and <= 1 &&
                    double.IsFinite(saved.Offset) && double.IsFinite(saved.FirstAudible) && double.IsFinite(saved.MixOutEnd) &&
                    saved.Duration is > 0 and <= 1801 && saved.FirstAudible >= 0 && saved.MixOutEnd >= saved.FirstAudible && saved.MixOutEnd <= saved.Duration + 0.1)
                { Cache[key] = saved; return saved; }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
            using var reader = new MediaFoundationReader(path);
            var decoded = reader.ToSampleProvider();
            if (reader.TotalTime.TotalMinutes > 30) return new(0, 0, 0, 0, reader.TotalTime.TotalSeconds, reader.TotalTime.TotalSeconds);
            var energy = new List<float>();
            var bassEnergy = new List<float>();
            var samples = new float[16384 * decoded.WaveFormat.Channels];
            int channels = decoded.WaveFormat.Channels, rate = decoded.WaveFormat.SampleRate;
            var previous = new double[channels]; var highPass = new double[channels];
            var lowPass = new double[channels]; var lowPass2 = new double[channels];
            double hp = Math.Exp(-2 * Math.PI * 30 / rate), lp = 1 - Math.Exp(-2 * Math.PI * 180 / rate);
            long sourceFrame = 0, bucket = 0; int countInBucket = 0, blocks = 0; double square = 0, bassSquare = 0;
            int count;
            while ((count = decoded.Read(samples, 0, samples.Length)) > 0)
            {
                token.ThrowIfCancellationRequested();
                for (int i = 0; i + channels <= count; i += channels, sourceFrame++)
                {
                    long next = sourceFrame * 100 / rate;
                    if (next != bucket)
                    {
                        energy.Add((float)Math.Sqrt(square / Math.Max(1, countInBucket)));
                        bassEnergy.Add((float)Math.Sqrt(bassSquare / Math.Max(1, countInBucket)));
                        square = bassSquare = 0; countInBucket = 0; bucket = next;
                    }
                    double frameEnergy = 0;
                    for (int c = 0; c < channels; c++)
                    {
                        double value = samples[i + c];
                        frameEnergy += value * value;
                        highPass[c] = hp * (highPass[c] + value - previous[c]); previous[c] = value;
                        lowPass[c] += lp * (highPass[c] - lowPass[c]); lowPass2[c] += lp * (lowPass[c] - lowPass2[c]);
                        bassSquare += lowPass2[c] * lowPass2[c] / channels;
                    }
                    square += frameEnergy / channels; countInBucket++;
                }
                if (++blocks % 8 == 0) await Task.Delay(4, token).ConfigureAwait(false);
            }
            if (countInBucket > 0) { energy.Add((float)Math.Sqrt(square / countInBucket)); bassEnergy.Add((float)Math.Sqrt(bassSquare / countInBucket)); }
            token.ThrowIfCancellationRequested();
            var full = BeatGridAnalyzer.Analyze(energy.ToArray());
            var bass = BeatGridAnalyzer.Analyze(bassEnergy.ToArray());
            // Keep full-band audible/outro detection even when kicks provide the grid.
            var grid = bass.Reliable ? bass : bass.Confidence > full.Confidence ? bass : full;
            var analysis = grid with { FirstAudible = full.FirstAudible, MixOutEnd = full.MixOutEnd, Duration = full.Duration };
            if (Cache.Count >= 64) Cache.Clear();
            Cache[key] = analysis;
            try { Directory.CreateDirectory(CacheDirectory); File.WriteAllText(cached, JsonSerializer.Serialize(analysis)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return analysis;
        }
        finally { Gate.Release(); }
    }
}

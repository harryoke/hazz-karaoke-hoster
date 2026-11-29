using System.Diagnostics;
using System.IO;
using System.Reflection;
using HazzKaraokeHoster.App;
using HazzKaraokeHoster.Playback;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

internal static class LiveStemChecks
{
static void Check(bool ok, string description)
{
    if (!ok) throw new Exception(description);
    Console.WriteLine("PASS " + description);
}

public static async Task Run(string[] args)
{
var fixture = Path.GetFullPath(args[0]);
var engine = Path.GetFullPath(args[1]);
var cacheType = typeof(RoutedMusicElement).Assembly.GetType("HazzKaraokeHoster.App.LiveStemCache")!;
var cacheRoot = Path.Combine(Path.GetDirectoryName(fixture)!, "stem-cache-checks-" + Guid.NewGuid().ToString("N"));
cacheType.GetProperty("Root", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, cacheRoot);
using (var reader = new MediaFoundationReader(fixture))
{
    var provider = new LiveStemSampleProvider(reader, reader.ToSampleProvider());
    int channels = provider.WaveFormat.Channels;
    var buffer = new float[2048 * channels];
    var original = new float[buffer.Length];
    var n = provider.Read(original, 0, original.Length);
    provider.Mask = 8;
    reader.Position = 0;
    Check(provider.Read(buffer, 0, n) == n && original.AsSpan(0, n).SequenceEqual(buffer.AsSpan(0, n)),
        "no ready stem block means unchanged original");
    var samples = new float[4 * 4096 * 2];
    for (int i = 0; i < 4; i++) Array.Fill(samples, 0.05f * (i + 1), i * 8192, 8192);
    provider.Publish([new(0, 4096, samples)]);
    foreach (var (mask, expected) in new[] { (8, 0.20f), (1, 0.05f), (7, 0.30f), (9, 0.25f), (0, 0f) })
    {
        provider.Mask = mask;
        reader.Position = 0;
        provider.Read(buffer, 0, n);
        Check(Math.Abs(buffer[n - 1] - expected) < 0.001f, $"stem mask {mask} mixes only selected parts");
    }
    provider.Mask = 15;
    reader.Position = 0;
    provider.Read(buffer, 0, n);
    Check(Math.Abs(original[n - 1] - buffer[n - 1]) < 0.001f, "restore returns to original audio");
}

var type = typeof(RoutedMusicElement).Assembly.GetType("HazzKaraokeHoster.App.LiveStemWorker")!;
var run = type.GetMethod("RunAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
using var modelReader = new MediaFoundationReader(fixture);
var sink = new LiveStemSampleProvider(modelReader, modelReader.ToSampleProvider()) { Mask = 8 };
using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(60));
var clock = Stopwatch.StartNew();
var job = (Task)run.Invoke(null, [fixture, sink, cancel.Token, engine])!;
try
{
    var buffer = new float[2048 * sink.WaveFormat.Channels];
    async Task WaitForCoverage(double seconds)
    {
        while (!sink.Covered)
        {
            if (job.IsCompleted) await job;
            cancel.Token.ThrowIfCancellationRequested();
            modelReader.CurrentTime = TimeSpan.FromSeconds(seconds);
            sink.Read(buffer, 0, buffer.Length);
            if (!sink.Covered) await Task.Delay(60, cancel.Token);
        }
    }
    await WaitForCoverage(0);
    Check(buffer.All(float.IsFinite) && buffer.Any(x => x != 0), $"real worker supplies finite vocals after {clock.Elapsed.TotalSeconds:F2}s");
    int uninterrupted = 0;
    modelReader.CurrentTime = TimeSpan.Zero;
    while (sink.Playhead < 6 * LiveStemBlock.Rate)
    {
        int count = sink.Read(buffer, 0, buffer.Length);
        if (count == 0 || !sink.Covered) break;
        uninterrupted++;
        await Task.Delay(TimeSpan.FromSeconds(count / (double)(sink.WaveFormat.SampleRate * sink.WaveFormat.Channels)), cancel.Token);
    }
    Check(sink.Covered && sink.Playhead >= 6 * LiveStemBlock.Rate && uninterrupted > 50,
        "real rolling model keeps coverage across a block boundary at playback speed");
    modelReader.CurrentTime = TimeSpan.FromSeconds(8.25);
    sink.Read(buffer, 0, buffer.Length);
    await WaitForCoverage(8.25);
    Check(sink.Playhead > 8 * LiveStemBlock.Rate, "rolling coverage follows a forward seek");
    modelReader.CurrentTime = TimeSpan.Zero;
    sink.Read(buffer, 0, buffer.Length);
    await WaitForCoverage(0);
    Check(sink.Playhead < LiveStemBlock.Rate, "rolling coverage follows a backward seek");
}
finally
{
    cancel.Cancel();
    try { await job.WaitAsync(TimeSpan.FromSeconds(10)); } catch (OperationCanceledException) { }
}
Check(job.IsCompleted, "cancellation stops a deck job without stopping the shared model");
var engineType = typeof(RoutedMusicElement).Assembly.GetType("HazzKaraokeHoster.App.LiveStemEngine")!;
int startsBefore = (int)engineType.GetProperty("ProcessStarts", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
Check(startsBefore == 1, "initial playback and seeks share a single model process");
// A new sink/reader must receive cached blocks before an inference pass is needed.
using var cachedReader = new MediaFoundationReader(fixture);
var cachedSink = new LiveStemSampleProvider(cachedReader, cachedReader.ToSampleProvider()) { Mask = 9 };
using var replayCancel = new CancellationTokenSource(TimeSpan.FromSeconds(10));
var replayClock = Stopwatch.StartNew();
var replay = (Task)run.Invoke(null, new object[] { fixture, cachedSink, replayCancel.Token, engine })!;
try
{
    var replayBuffer = new float[2048 * cachedSink.WaveFormat.Channels];
    while (!cachedSink.Covered)
    {
        if (replay.IsCompleted) await replay;
        replayCancel.Token.ThrowIfCancellationRequested();
        cachedReader.Position = 0; cachedSink.Read(replayBuffer, 0, replayBuffer.Length);
        if (!cachedSink.Covered) await Task.Delay(10, replayCancel.Token);
    }
    Check(replayClock.Elapsed.TotalSeconds < 2, $"saved stems become usable on replay in {replayClock.Elapsed.TotalMilliseconds:F0} ms");
}
finally { replayCancel.Cancel(); try { await replay.WaitAsync(TimeSpan.FromSeconds(5)); } catch (OperationCanceledException) { } }
var prepare = type.GetMethod("PrepareAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
using var preparedCancel = new CancellationTokenSource(TimeSpan.FromSeconds(45));
await (Task)prepare.Invoke(null, new object?[] { fixture, TimeSpan.Zero, null, preparedCancel.Token, engine })!;
Check(Directory.GetFiles(cacheRoot, "*.hsc", SearchOption.AllDirectories).Length >= 3, "preparation caches multiple complete source sections");
Check((int)engineType.GetProperty("ProcessStarts", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)! == startsBefore, "replay and preparation reuse the already warm model");
async Task<double> MeasureFirst(string source)
{
    using var reader = new MediaFoundationReader(source);
    var provider = new LiveStemSampleProvider(reader, reader.ToSampleProvider()) { Mask = 8 };
    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    var timer = Stopwatch.StartNew();
    var task = (Task)run.Invoke(null, new object[] { source, provider, stop.Token, engine })!;
    try
    {
        var samples = new float[2048 * provider.WaveFormat.Channels];
        while (!provider.Covered)
        {
            if (task.IsCompleted) await task;
            stop.Token.ThrowIfCancellationRequested();
            reader.Position = 0; provider.Read(samples, 0, samples.Length);
            if (!provider.Covered) await Task.Delay(10, stop.Token);
        }
        return timer.Elapsed.TotalSeconds;
    }
    finally { stop.Cancel(); try { await task.WaitAsync(TimeSpan.FromSeconds(10)); } catch (OperationCanceledException) { } }
}
string fresh = Path.Combine(cacheRoot, "new-uncached-source.wav");
File.Copy(fixture, fresh);
double warmSeconds = await MeasureFirst(fresh);
Check((int)engineType.GetProperty("ProcessStarts", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)! == startsBefore,
    $"warm model supplies an uncached track in {warmSeconds:F2}s without reloading");
using (var readerA = new MediaFoundationReader(fixture))
using (var readerB = new MediaFoundationReader(fixture))
using (var stopA = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
using (var stopB = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
{
    var a = new LiveStemSampleProvider(readerA, readerA.ToSampleProvider()) { Mask = 8 };
    var b = new LiveStemSampleProvider(readerB, readerB.ToSampleProvider()) { Mask = 9 };
    var taskA = (Task)run.Invoke(null, new object[] { fixture, a, stopA.Token, engine })!;
    var taskB = (Task)run.Invoke(null, new object[] { fixture, b, stopB.Token, engine })!;
    try
    {
        var samples = new float[4096];
        for (int i = 0; i < 100 && (!a.Covered || !b.Covered); i++)
        {
            readerA.Position = readerB.Position = 0;
            a.Read(samples, 0, samples.Length); b.Read(samples, 0, samples.Length);
            await Task.Delay(10);
        }
        Check(a.Covered && b.Covered, "both decks can use prepared stem sections concurrently");
        stopA.Cancel(); try { await taskA; } catch (OperationCanceledException) { }
        readerB.Position = 0; b.Read(samples, 0, samples.Length);
        Check(b.Covered && !taskB.IsCompleted, "stopping one deck leaves the other deck's stems running");
    }
    finally
    {
        stopA.Cancel(); stopB.Cancel();
        try { await Task.WhenAll(taskA, taskB).WaitAsync(TimeSpan.FromSeconds(10)); } catch (OperationCanceledException) { }
    }
}
string longSource = Path.Combine(cacheRoot, "bounded-queue-start.wav");
using (var decoded = new MemoryStream())
using (var reader = new MediaFoundationReader(fixture))
{
    reader.CopyTo(decoded); var bytes = decoded.ToArray();
    using var writer = new WaveFileWriter(longSource, reader.WaveFormat);
    for (int i = 0; i < 3; i++) writer.Write(bytes, 0, bytes.Length);
}
var prepareStart = type.GetMethod("PrepareStartAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
await (Task)prepareStart.Invoke(null, new object[] { longSource, TimeSpan.FromSeconds(8), CancellationToken.None, engine })!;
var longIdentity = (string)cacheType.GetMethod("Identity", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { longSource })!;
var preparedStarts = Directory.GetFiles(Path.Combine(cacheRoot, longIdentity), "*.hsc").Select(Path.GetFileNameWithoutExtension).Order().ToArray();
Check(preparedStarts.Length == 3 && preparedStarts.Contains((8L * LiveStemBlock.Rate).ToString()) && !preparedStarts.Contains("0"),
    "automatic queue preparation is bounded to three blocks from the selected cue");
engineType.GetMethod("Shutdown", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null);
double coldCachedSeconds = await MeasureFirst(fixture);
Check(coldCachedSeconds < 2 && (int)engineType.GetProperty("ProcessStarts", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)! == startsBefore,
    $"saved stems work with the model stopped in {coldCachedSeconds * 1000:F0} ms");
var identityMethod = cacheType.GetMethod("Identity", BindingFlags.Static | BindingFlags.NonPublic)!;
var oldIdentity = identityMethod.Invoke(null, new object[] { fresh });
File.SetLastWriteTimeUtc(fresh, File.GetLastWriteTimeUtc(fresh).AddSeconds(2));
Check(!Equals(oldIdentity, identityMethod.Invoke(null, new object[] { fresh })), "changed source files cannot reuse old stem blocks");
var identity = (string)cacheType.GetMethod("Identity", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { fixture })!;
string cachedFile = Path.Combine(cacheRoot, identity, "0.hsc");
File.WriteAllText(cachedFile, "incomplete");
Check(cacheType.GetMethod("Read", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { identity, 0L }) is null, "truncated cache blocks are rejected rather than played");
engineType.GetMethod("Shutdown", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null);
Console.WriteLine("ALL STEM PERFORMANCE CHECKS PASSED");

}
}

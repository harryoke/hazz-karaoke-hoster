using System.IO;
using System.Reflection;
using HazzKaraokeHoster.Playback;
using NAudio.Wave;

internal static class FxFadeMusicChecks
{
    internal static int Native(string source, string root)
    {
        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) => {
            var player = new HazzKaraokeHoster.App.RoutedMusicElement { Source = new Uri(source), IsMuted = true };
            try {
                typeof(HazzKaraokeHoster.App.RoutedMusicElement).GetMethod("PlayFrom", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(player, [TimeSpan.FromSeconds(112)]);
                await Task.Delay(10000);
                var fx = (FxFadeSampleProvider)typeof(HazzKaraokeHoster.App.RoutedMusicElement).GetField("_fadeFxAudio", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player)!;
                foreach (var mode in new[] { FxFadeMode.LoopOut, FxFadeMode.LoopChop, FxFadeMode.Backspin, FxFadeMode.BackspinPlus }) {
                    player.FadeFx.Trigger(mode, 120); await Task.Delay(300);
                    player.Pause(); await Task.Delay(100);
                    var capture = (float[])typeof(FxFadeSampleProvider).GetField("_capture", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fx)!;
                    int frames = (int)typeof(FxFadeSampleProvider).GetField("_captureFrames", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fx)!;
                    var samples = capture.Take(frames * fx.WaveFormat.Channels).ToArray();
                    double rms = Math.Sqrt(samples.Select(x => (double)x*x).DefaultIfEmpty().Average());
                    Console.WriteLine("FORMAT " + fx.WaveFormat + " samples " + string.Join(",", samples.Take(20)));
                    Console.WriteLine($"NATIVE {mode}: {frames} frames, rms={rms}, max={samples.Select(Math.Abs).DefaultIfEmpty().Max()}, history={fx.HistorySeconds}, progress={player.FadeFx.Progress}");
                    if (samples.Any(x => !float.IsFinite(x) || Math.Abs(x) > 1) || rms < .001) throw new Exception("Native capture is empty");
                    Directory.CreateDirectory(root);
                    using(var writer = new WaveFileWriter(Path.Combine(root, mode+"-capture.wav"), fx.WaveFormat)) writer.WriteSamples(samples,0,samples.Length);
                    player.FadeFx.Cancel(); player.Play(); await Task.Delay(300);
                }
                app.Shutdown(0);
            } catch(Exception ex) { Console.WriteLine(ex); app.Shutdown(1); }
            finally { player.Close(); }
        };
        return app.Run();
    }
    internal static int Run(string source, string root)
    {
        try
        {
            Directory.CreateDirectory(root);
            foreach (var mode in new[] { FxFadeMode.LoopOut, FxFadeMode.LoopChop, FxFadeMode.Backspin, FxFadeMode.BackspinPlus })
            {
                using var reader = new MediaFoundationReader(source);
                reader.CurrentTime = TimeSpan.FromSeconds(112);
                var tempo = new TempoSampleProvider(new LiveStemSampleProvider(reader, reader.ToSampleProvider()));
                var effects = new MusicEffectsState();
                var normal = new MusicEffectsSampleProvider(new NormalizingSampleProvider(tempo), () => effects.Options);
                var state = new FxFadeState(); var fx = new FxFadeSampleProvider(normal, () => state);
                int channels = fx.WaveFormat.Channels, rate = fx.WaveFormat.SampleRate;
                var buffer = new float[rate * channels];
                for (int i = 0; i < 10; i++) fx.Read(buffer, 0, buffer.Length);
                Console.WriteLine($"{mode}: {rate} Hz, {channels} channels, history {fx.HistorySeconds:F2}s");
                state.Trigger(mode, 120);
                using var writer = new WaveFileWriter(Path.Combine(root, mode + ".wav"), fx.WaveFormat);
                for (int i = 0; i < 3; i++)
                {
                    int n = fx.Read(buffer, 0, buffer.Length);
                    var rms = Math.Sqrt(buffer.Take(n).Select(x => (double)x * x).DefaultIfEmpty().Average());
                    Console.WriteLine($"  output {i}: rms={rms:F6}, progress={state.Progress:F4}");
                    writer.WriteSamples(buffer, 0, n);
                    if (i == 0)
                    {
                        var capture = (float[])typeof(FxFadeSampleProvider).GetField("_capture", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fx)!;
                        int frames = (int)typeof(FxFadeSampleProvider).GetField("_captureFrames", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fx)!;
                        Console.WriteLine($"  capture: {frames} frames, rms={Math.Sqrt(capture.Take(frames * channels).Select(x => (double)x * x).DefaultIfEmpty().Average()):F6}");
                    }
                }
            }
            return 0;
        }
        catch(Exception ex) { Console.WriteLine(ex); return 1; }
    }
}

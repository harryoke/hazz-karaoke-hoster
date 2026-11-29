using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using HazzKaraokeHoster.App;
using HazzKaraokeHoster.Playback;
using NAudio.Wave;

internal static class FxFadeChecks
{
    private static int _checks;
    private static void Check(bool ok, string text) { if (!ok) throw new Exception(text); _checks++; Console.WriteLine("PASS " + text); }
    private sealed class Signal : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(8000, 2);
        public long Frames;
        public long Limit = long.MaxValue;
        public bool Ramp, Flat;
        public int Read(float[] buffer, int offset, int count)
        {
            int frames = (int)Math.Min(count / 2, Math.Max(0, Limit - Frames));
            for (int i = 0; i < frames; i++, Frames++)
            {
                float value = Flat ? 0.4f : Ramp ? (float)(0.1 + 0.4 * (Frames % 160000) / 160000d)
                    : (float)(0.22 * Math.Sin(2 * Math.PI * 80 * Frames / 8000) + 0.22 * Math.Sin(2 * Math.PI * 2000 * Frames / 8000));
                buffer[offset + i * 2] = value; buffer[offset + i * 2 + 1] = value * 0.75f;
            }
            return frames * 2;
        }
    }
    private static float[] Render(FxFadeSampleProvider fx, double seconds)
    {
        var result = new float[(int)Math.Round(seconds * fx.WaveFormat.SampleRate) * 2];
        int at = 0;
        while (at < result.Length)
        {
            int n = fx.Read(result, at, Math.Min(512, result.Length - at));
            if (n == 0) break; at += n;
        }
        return result;
    }
    private static double Energy(float[] samples) => Math.Sqrt(samples.Where((_, i) => i % 2 == 0).Select(x => (double)x * x).Average());
    private static double Amplitude(float[] samples, double frequency)
    {
        double sin = 0, cos = 0; int frames = samples.Length / 2;
        for (int i = 0; i < frames; i++) { double angle = 2 * Math.PI * frequency * i / 8000; sin += samples[i * 2] * Math.Sin(angle); cos += samples[i * 2] * Math.Cos(angle); }
        return Math.Sqrt(sin * sin + cos * cos) * 2 / frames;
    }
    internal static int Run(string root)
    {
        Directory.CreateDirectory(root);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try { Pure(); await Routed(root); Console.WriteLine($"ALL {_checks} FX FADE CHECKS PASSED"); app.Shutdown(0); }
            catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
        };
        return app.Run();
    }
    private static void Pure()
    {
        var plain = new Signal(); var dry = new Signal(); var state = new FxFadeState();
        var fx = new FxFadeSampleProvider(plain, () => state); var actual = new float[4096]; var expected = new float[4096];
        fx.Read(actual, 0, actual.Length); dry.Read(expected, 0, expected.Length);
        Check(actual.SequenceEqual(expected), "bypass is bit-exact dry audio");
        Check(FxFadePresets.Pads.Length == 8 && FxFadePresets.Pads.Select(p => p.Mode).Distinct().Count() == 8, "all eight reference-style pads are distinct");
        foreach (var (mode, name) in FxFadePresets.Pads)
        {
            var input = new Signal(); var setting = new FxFadeState(); var provider = new FxFadeSampleProvider(input, () => setting);
            Render(provider, 4);
            long sourceStart = input.Frames;
            setting.Trigger(mode, 120); double duration = FxFadePresets.Beats(mode) * 0.5;
            var first = Render(provider, duration / 2);
            Check(first.All(float.IsFinite) && first.Max(x => Math.Abs(x)) <= 1, name + " produces bounded finite samples");
            Check(setting.ActiveMode == mode && setting.Progress is > 0.45 and < 0.55, name + " duration advances by processed beats");
            Render(provider, duration / 2 + 0.15);
            if (FxFadePresets.IsSpin(mode))
            {
                Check(setting.ActiveMode == FxFadeMode.None && !setting.Muted, name + " automatically returns to normal playback");
                Check(Energy(Render(provider, 0.2)) > 0.1, name + " returns audible dry audio");
            }
            else
            {
                Check(setting.Muted && setting.Progress == 1 && Energy(Render(provider, 0.1)) < 1e-6, name + " reaches silence and stays there until reset");
                setting.Cancel(); Render(provider, 0.12);
                Check(Energy(Render(provider, 0.2)) > 0.1 && setting.ActiveMode == FxFadeMode.None, name + " cancel restores current audio");
            }
            Check(input.Frames > sourceStart + duration * 8000, name + " keeps the source timeline moving");
            setting.Trigger(mode, 120); Render(provider, 0.1); setting.Cancel(); provider.Reset();
            var restored = new float[512]; long frame = input.Frames; provider.Read(restored, 0, restored.Length);
            var reference = new Signal { Frames = frame }; var referenceSamples = new float[512]; reference.Read(referenceSamples, 0, 512);
            Check(restored.SequenceEqual(referenceSamples), name + " transport reset cannot leak old captures");
        }
        foreach (var mode in new[] { FxFadeMode.Hp8, FxFadeMode.Lp8 })
        {
            var setting = new FxFadeState(); var provider = new FxFadeSampleProvider(new Signal(), () => setting);
            Render(provider, 1); setting.Trigger(mode, 120); Render(provider, 2.2); var samples = Render(provider, 0.25);
            double low = Amplitude(samples, 80), high = Amplitude(samples, 2000);
            Console.WriteLine($"FILTER {mode}: low={low:F5} high={high:F5}");
            Check(mode == FxFadeMode.Hp8 ? high > low * 4 : low > high * 4, mode + " sweeps the intended frequency band");
        }
        var loopState = new FxFadeState(); var ramp = new Signal { Ramp = true }; var loop = new FxFadeSampleProvider(ramp, () => loopState);
        Render(loop, 8.1); loopState.Trigger(FxFadeMode.LoopOut, 120); var loopSamples = Render(loop, 1);
        int a = 1000, b = a + 4000;
        double x = loopSamples[a * 2] / Math.Cos((a / 32000d) * Math.PI / 2);
        double y = loopSamples[b * 2] / Math.Cos((b / 32000d) * Math.PI / 2);
        Check(Math.Abs(x - y) < 1e-4, "Loop Out repeats captured one-beat audio across a rolling-buffer wrap");
        var chopState = new FxFadeState(); var chop = new FxFadeSampleProvider(new Signal { Flat = true }, () => chopState);
        Render(chop, 4); chopState.Trigger(FxFadeMode.LoopChop, 120); var chopped = Render(chop, 1);
        Check(chopped.Skip(1600).Min(Math.Abs) < 1e-6 && chopped.Skip(1600).Max(Math.Abs) > 0.2, "LoopChop creates rhythmic gates in the captured loop");
        var spinState = new FxFadeState(); var spinInput = new Signal { Ramp = true }; var spin = new FxFadeSampleProvider(spinInput, () => spinState);
        Render(spin, 4); spinState.Trigger(FxFadeMode.Backspin, 120); var spun = Render(spin, 0.8);
        double Value(int index) => spun[index * 2] / Math.Cos((index / 8000d) * Math.PI / 2);
        Check(Value(800) > Value(1600) && Value(800) - Value(1200) > (Value(4800) - Value(5200)) * 2,
            "backspin reads real audio in reverse and decelerates");
        foreach (var mode in new[] { FxFadeMode.Hp8, FxFadeMode.LoopChop, FxFadeMode.Backspin })
        {
            var setting = new FxFadeState(); var provider = new FxFadeSampleProvider(new Signal(), () => setting); Render(provider, 4);
            setting.Trigger(mode, 120); var samples = new float[512]; provider.Read(samples, 0, samples.Length);
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 150; i++) provider.Read(samples, 0, samples.Length);
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Check(allocated < 1024, mode + $" audio processing avoids callback allocations ({allocated} bytes)");
        }
        var eofInput = new Signal { Limit = 33000 }; var eofState = new FxFadeState(); var eof = new FxFadeSampleProvider(eofInput, () => eofState);
        Render(eof, 4); eofState.Trigger(FxFadeMode.LoopOut, 120); Render(eof, 4.1);
        Check(eofState.Muted && eof.Read(new float[512], 0, 512) == 0, "captured loop can finish its fade after source EOF without looping forever");
        // WASAPI's SampleToWaveProvider uses a WaveBuffer byte[]/float[] alias.
        // Array.Copy from that alias converts bytes numerically; ordinary float[] tests miss it.
        foreach (var mode in new[] { FxFadeMode.LoopOut, FxFadeMode.LoopChop, FxFadeMode.Backspin, FxFadeMode.BackspinPlus })
        {
            var expectedState = new FxFadeState(); var nativeState = new FxFadeState();
            var expectedFx = new FxFadeSampleProvider(new Signal(), () => expectedState);
            var nativeFx = new FxFadeSampleProvider(new Signal(), () => nativeState);
            var ordinary = new float[1032];
            var wave = new WaveBuffer(new byte[1032 * sizeof(float)]);
            var aliased = wave.FloatBuffer;
            const int offset = 8, count = 1000;
            for (int i = 0; i < 1920; i++) { expectedFx.Read(ordinary, offset, count); nativeFx.Read(aliased, offset, count); }
            expectedState.Trigger(mode, 120); nativeState.Trigger(mode, 120);
            double error = 0, energy = 0;
            for (int i = 0; i < 8; i++)
            {
                expectedFx.Read(ordinary, offset, count); nativeFx.Read(aliased, offset, count);
                for (int j = offset; j < offset + count; j++)
                { error = Math.Max(error, Math.Abs(ordinary[j] - aliased[j])); energy += aliased[j] * aliased[j]; }
            }
            Check(error < 1e-6 && energy > 1, mode + " preserves real PCM in WASAPI byte-backed buffers after two minutes and repeated ring wraps");
        }
        var replacement = new FxFadeState(); var current = new FxFadeState(); var swapped = new FxFadeSampleProvider(new Signal(), () => current);
        Render(swapped, 1); current.Trigger(FxFadeMode.Hp8, 120); Render(swapped, 0.1); current = replacement; Render(swapped, 0.2);
        Check(replacement.ActiveMode == FxFadeMode.None, "DSP follows a replaced deck state rather than an old player binding");
    }
    private static IEnumerable<DependencyObject> Walk(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) foreach (var nested in Walk(child)) yield return nested;
    }
    private static async Task Routed(string root)
    {
        string file = Path.Combine(root, "fx-tone.wav");
        using (var writer = new WaveFileWriter(file, WaveFormat.CreateIeeeFloatWaveFormat(44100, 2)))
        {
            var samples = new float[88200];
            for (int i = 0; i < 44100; i++) samples[i * 2] = samples[i * 2 + 1] = (float)(0.2 * Math.Sin(2 * Math.PI * 220 * i / 44100));
            for (int i = 0; i < 12; i++) writer.WriteSamples(samples, 0, samples.Length);
        }
        var a = new RoutedMusicElement { Source = new Uri(file), IsMuted = true, Volume = 0.37 };
        var b = new RoutedMusicElement { Source = new Uri(file), IsMuted = true, Volume = 0.42 };
        try
        {
            var play = typeof(RoutedMusicElement).GetMethod("PlayFrom", BindingFlags.Instance | BindingFlags.NonPublic)!;
            play.Invoke(a, new object[] { TimeSpan.Zero }); play.Invoke(b, new object[] { TimeSpan.Zero }); await Task.Delay(3200);
            var pads = new FxFadePads("DECK 2", () => b, () => (120, true));
            var buttons = Walk(pads).OfType<Button>().ToArray();
            Check(buttons.Length == 9, "each deck exposes eight pads and an explicit cancel control");
            buttons.Single(button => button.Content?.ToString() == "Loop Out").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(b.FadeFx.ActiveMode == FxFadeMode.LoopOut && a.FadeFx.ActiveMode == FxFadeMode.None, "Deck 2 pad changes only Deck 2");
            Check(a.Volume == 0.37 && b.Volume == 0.42 && a.IsMuted && b.IsMuted, "FX pads preserve user volumes and muted output routing");
            (a,b) = (b,a); pads.Refresh();
            buttons.Single(button => button.Content?.ToString() == "LP 8").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(b.FadeFx.ActiveMode == FxFadeMode.Lp8 && a.FadeFx.ActiveMode == FxFadeMode.LoopOut, "pads follow the current physical player after a deck swap");
            b.Pause(); await Task.Delay(150); double progress = b.FadeFx.Progress; await Task.Delay(200);
            Check(Math.Abs(b.FadeFx.Progress - progress) < 0.02, "pausing a deck pauses its FX envelope");
            b.Play(); await Task.Delay(180);
            Check(b.FadeFx.ActiveMode == FxFadeMode.Lp8 && b.FadeFx.Progress > progress, "resuming a paused deck continues its FX envelope without restarting");
            b.Pause();
            buttons.Single(button => button.Content?.ToString() == "CANCEL FX FADE / RESTORE").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(b.FadeFx.ActiveMode == FxFadeMode.None && a.FadeFx.ActiveMode == FxFadeMode.LoopOut, "cancel affects only its resolved deck, including while paused");
            a.Stop(); Check(a.FadeFx.ActiveMode == FxFadeMode.None, "Stop clears an active FX fade");
            b.Close(); pads.Refresh(); Check(buttons.Take(8).All(button => !button.IsEnabled), "closed or idle decks cannot trigger stale pads");
        }
        finally { a.Close(); b.Close(); }
    }
}

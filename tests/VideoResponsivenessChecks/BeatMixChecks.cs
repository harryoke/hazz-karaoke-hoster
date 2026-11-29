using System.Diagnostics;
using System.Reflection;
using System.IO;
using System.Windows;
using HazzKaraokeHoster.App;
using HazzKaraokeHoster.Playback;
using NAudio.Wave;

internal static class BeatMixChecks
{
    private static int count;
    private static void Check(bool ok, string text) { if (!ok) throw new Exception(text); Console.WriteLine("PASS " + text); count++; }
    private static float[] Envelope(double bpm, double offset = 0.23, int seconds = 90, bool fade = false)
    {
        var energy = Enumerable.Repeat(0.001f, seconds * 100).ToArray();
        var random = new Random(12);
        for (double at = offset; at < seconds - (fade ? 2 : 0); at += 60 / bpm)
        {
            int p = (int)Math.Round(at * 100);
            double level = fade ? Math.Clamp((seconds - 2 - at) / 10, 0, 1) : 1;
            for (int i = 0; i < 6 && p + i < energy.Length; i++) energy[p + i] += (float)(level * Math.Exp(-i * 0.7) * (0.85 + random.NextDouble() * 0.15));
        }
        return energy;
    }
    internal static int Run(string root)
    {
        Directory.CreateDirectory(root);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try { await RunAsync(root); Console.WriteLine($"ALL {count} BEAT MIX CHECKS PASSED"); app.Shutdown(0); }
            catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
        };
        return app.Run();
    }
    private static async Task RunAsync(string root)
    {
        foreach (double bpm in new[] { 60d, 72, 90, 100, 110, 120, 128, 135, 150, 174 })
        {
            var grid = BeatGridAnalyzer.Analyze(Envelope(bpm));
            Console.WriteLine($"GRID {bpm} => {grid.Bpm:F3}, confidence {grid.Confidence:F3}, phase {grid.Offset:F3}");
            double error = new[] { 0.5, 1d, 2 }.Min(f => Math.Abs(grid.Bpm * f - bpm));
            Check(grid.Reliable && error < 0.35, $"regular {bpm} BPM pulse train produces a reliable tempo grid");
            Check(Math.Abs(Math.IEEERemainder(grid.Offset - 0.23, 60 / grid.Bpm)) < 0.045, "beat offset tracks the actual pulse positions");
        }
        var busy = Envelope(120);
        for(double at=0.23;at<89;at+=0.5)
            foreach(double subdivision in new[]{0.125,0.25,0.375})
            {
                int start=(int)Math.Round((at+subdivision)*100);
                for(int i=0;i<5&&start+i<busy.Length;i++) busy[start+i]+=(float)(0.3*Math.Exp(-i*0.7));
            }
        var busyGrid=BeatGridAnalyzer.Analyze(busy);
        Check(busyGrid.Reliable&&Math.Abs(busyGrid.Bpm-120)<0.1,"syncopated subdivisions do not invalidate a stable musical beat");
        var fragment = Envelope(120);
        Array.Clear(fragment,2000,fragment.Length-2000);
        Check(!BeatGridAnalyzer.Analyze(fragment).Reliable,"one short rhythmic fragment cannot validate the whole track grid");
        var precise=BeatGridAnalyzer.Analyze(Envelope(123.45,seconds:300));
        Check(precise.Reliable&&Math.Abs(precise.Bpm-123.45)<0.015,"long-span refinement preserves fractional BPM without accumulating beat drift");
        var changedTempo=Envelope(120);var secondTempo=Envelope(136);
        Array.Copy(secondTempo,4500,changedTempo,4500,4500);
        Check(!BeatGridAnalyzer.Analyze(changedTempo).Reliable,"a tempo change halfway through the track rejects a single fixed grid");
        Check(!BeatGridAnalyzer.Analyze(new float[9000]).Reliable, "silence cannot enable beatmatching");
        var random = new Random(5); var noise = Enumerable.Range(0, 9000).Select(_ => (float)random.NextDouble()).ToArray();
        Check(!BeatGridAnalyzer.Analyze(noise).Reliable, "irregular unpitched energy uses fade fallback");
        var drifting = new float[9000]; double time = 0.2;
        while (time < 90) { drifting[(int)(time * 100)] = 1; time += 60 / (100 + time * 0.5); }
        var driftGrid = BeatGridAnalyzer.Analyze(drifting);
        Console.WriteLine($"DRIFT {driftGrid.Bpm:F3} confidence {driftGrid.Confidence:F3}");
        Check(!driftGrid.Reliable, "variable-tempo material is not forced onto a fixed grid");
        var faded = BeatGridAnalyzer.Analyze(Envelope(120, fade: true));
        Check(faded.MixOutEnd < 88 && faded.MixOutEnd > 75, "mix-out detection avoids the quiet fade and trailing silence");
        var outgoing = new BeatGridAnalysis(120, 0.23, 0.95, 0.23, 170, 180);
        var incoming = new BeatGridAnalysis(124, 0.17, 0.95, 0.17, 170, 180);
        foreach (var (a,b) in new[] { (outgoing, incoming), (incoming, outgoing) })
        {
            var plan = SmartMixPlanner.Plan(a, b, 60.37, 1, 1, 12.42, 4, 16);
            Check(plan.BeatMatched && Math.Abs(b.Bpm * plan.IncomingTempo - a.Bpm) < 0.01, "both deck directions converge on the outgoing BPM");
            Check(plan.IncomingStart >= 12.42 && plan.IncomingStart < 14, "matching never starts before the user's waveform cue");
            double phaseA = SmartMixPlanner.PositiveModulo((60.37 - a.Offset) * a.Bpm / 60, 1);
            double phaseB = SmartMixPlanner.PositiveModulo((plan.IncomingStart - b.Offset) / plan.IncomingPeriod, 1);
            Check(Math.Abs(Math.IEEERemainder(phaseA - phaseB, 1)) < 0.001, "transition plan aligns incoming and outgoing beat phases");
            Check(Math.Abs(plan.FadeSeconds - 16 * 60 / a.Bpm) < 0.01, "fade length is measured in musical beats");
        }
        double automaticStart = SmartMixPlanner.AutomaticStart(outgoing, 180, 1.04, 8);
        Check(automaticStart + 8.3 * 1.04 < outgoing.MixOutEnd && automaticStart < 170, "automatic transition completes before the detected quiet outro");
        Check(SmartMixPlanner.AutomaticStart(null, 180, 1, 4) <= 174, "unanalysed tracks still get an early fade safety margin");
        Check(!SmartMixPlanner.Plan(outgoing, incoming with { Confidence = 0.1 }, 60, 1, 1, 0, 4).BeatMatched, "uncertain analysis leaves original tempo and normal fade");
        Check(!SmartMixPlanner.Plan(outgoing, incoming with { Bpm = 150 }, 60, 1, 1, 0, 4).BeatMatched, "large tempo differences do not cause excessive stretching");
        Check(SmartMixPlanner.Plan(outgoing, incoming with { Bpm = 60 }, 60, 1, 1, 0, 4).BeatMatched, "half-time and double-time compatible grids can match");
        Check(!SmartMixPlanner.Plan(outgoing, incoming, 60, 1, 1, 169, 4).BeatMatched, "a cue too near EOF falls back safely");
        var startGains = SmartMixPlanner.Gains(0); var endGains = SmartMixPlanner.Gains(1);
        Check(startGains == (1d,0d) && Math.Abs(endGains.Outgoing) < 1e-9 && endGains.Incoming == 1, "smart fade has exact playable endpoints");
        for (int i = 0; i <= 100; i++)
        {
            var gains = SmartMixPlanner.Gains(i / 100d);
            if (Math.Abs(gains.Outgoing * gains.Outgoing + gains.Incoming * gains.Incoming - 1) > 1e-9) throw new Exception("Fade energy discontinuity");
        }
        Check(true, "equal-power blend is continuous throughout the transition");
        var tempoReturn = new SmartTempoReturn(); tempoReturn.Start(1.08, 1);
        double before = tempoReturn.Advance(TimeSpan.FromMilliseconds(50));
        double stalled = tempoReturn.Advance(TimeSpan.FromSeconds(30));
        Check(stalled < before && stalled > 1.079, "UI stalls cannot instantly reset a matched tempo");
        double last = stalled;
        for (int i = 0; i < 250; i++)
        {
            double next = tempoReturn.Advance(TimeSpan.FromMilliseconds(50));
            if (next > last + 1e-10) throw new Exception("Tempo return is not monotonic"); last = next;
        }
        Check(tempoReturn.Complete && Math.Abs(last - 1) < 1e-9, "tempo returns smoothly to its original value");
        foreach (double tempo in new[] { 0.96, 1.04 })
        {
            var stretched = new TempoSampleProvider(new ToneProvider()); stretched.Configure(tempo);
            var tone = new float[88200]; int read = stretched.Read(tone, 0, tone.Length);
            int crossings = 0;
            for (int i = 44102; i < read; i += 2) if (tone[i - 2] < 0 && tone[i] >= 0) crossings++;
            double pitch = crossings / ((read - 44102) / 2d / 44100);
            Check(Math.Abs(pitch - 440) < 3, $"tempo {tempo:0.00} preserves the generated 440 Hz pitch");
        }
        string aPath = Path.Combine(root, "120-bpm.wav"), bPath = Path.Combine(root, "124-bpm.wav");
        CreateClicks(aPath, 120, 0.23); CreateClicks(bPath, 124, 0.17);
        MusicBeatAnalysisService.CacheDirectory = Path.Combine(root, "analysis-cache-" + Guid.NewGuid().ToString("N"));
        var sourceStampA = File.GetLastWriteTimeUtc(aPath); var sourceStampB = File.GetLastWriteTimeUtc(bPath);
        var realA = await Task.Run(() => MusicBeatAnalysisService.AnalyzeAsync(aPath, CancellationToken.None));
        var realB = await Task.Run(() => MusicBeatAnalysisService.AnalyzeAsync(bPath, CancellationToken.None));
        Check(realA.Reliable && Math.Abs(realA.Bpm - 120) < 0.3 && realB.Reliable && Math.Abs(realB.Bpm - 124) < 0.3, "real WAV decoding agrees with the generated beat tempos");
        using (var cancelled = new CancellationTokenSource())
        {
            cancelled.Cancel(); bool stopped = false;
            try { await MusicBeatAnalysisService.AnalyzeAsync(aPath, cancelled.Token); } catch (OperationCanceledException) { stopped = true; }
            Check(stopped, "analysis can be cancelled without touching music playback");
        }
        Check(Directory.GetFiles(MusicBeatAnalysisService.CacheDirectory, "*.json").Length == 2 && File.GetLastWriteTimeUtc(aPath) == sourceStampA && File.GetLastWriteTimeUtc(bPath) == sourceStampB, "analyses are cached without modifying source files");
        string invertedPath = Path.Combine(root, "inverted-stereo.wav"); CreateClicks(invertedPath, 120, 0.23, true);
        var inverted = await Task.Run(() => MusicBeatAnalysisService.AnalyzeAsync(invertedPath, CancellationToken.None));
        Check(inverted.Reliable && Math.Abs(inverted.Bpm - 120) < 0.3, "opposite-polarity stereo channels do not cancel beat detection");
        var mediaA = new RoutedMusicElement { Source = new Uri(aPath), IsMuted = true };
        var mediaB = new RoutedMusicElement { Source = new Uri(bPath), IsMuted = true };
        var position = typeof(RoutedMusicElement).GetProperty("AudioPosition", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var play = typeof(RoutedMusicElement).GetMethod("PlayFrom", BindingFlags.Instance | BindingFlags.NonPublic)!;
        double Position(RoutedMusicElement m) => ((TimeSpan)position.GetValue(m)!).TotalSeconds;
        try
        {
            play.Invoke(mediaA, new object[] { TimeSpan.FromSeconds(5.23) }); await Task.Delay(350);
            double now = Position(mediaA);
            Check(now > 5.4 && now < 6, "routed audio clock advances independently of the WPF video clock");
            var plan = SmartMixPlanner.Plan(realA, realB, now, mediaA.Tempo, 1, 0, 4);
            mediaB.Tempo = plan.IncomingTempo;
            play.Invoke(mediaB, new object[] { TimeSpan.FromSeconds(plan.IncomingStart) }); await Task.Delay(500);
            double phaseA = SmartMixPlanner.PositiveModulo((Position(mediaA) - realA.Offset) * realA.Bpm / 60, 1);
            double phaseB = SmartMixPlanner.PositiveModulo((Position(mediaB) - realB.Offset) / plan.IncomingPeriod, 1);
            Check(Math.Abs(Math.IEEERemainder(phaseA - phaseB, 1)) * 60 / realA.Bpm < 0.12, "two muted routed players retain close beat phase at the matched tempo");
            mediaA.Pause(); double paused = Position(mediaA); await Task.Delay(200);
            Check(Math.Abs(Position(mediaA) - paused) < 0.06, "paused audio clock does not drift during alignment");
        }
        finally { mediaA.Close(); mediaB.Close(); }
    }
    private sealed class ToneProvider : ISampleProvider
    {
        private long sample;
        public WaveFormat WaveFormat => WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
        public int Read(float[] buffer, int offset, int count)
        {
            int n = (int)Math.Min(count, 4L * 44100 - sample);
            for (int i = 0; i < n; i++, sample++) buffer[offset + i] = (float)(0.5 * Math.Sin(2 * Math.PI * 440 * (sample / 2) / 44100));
            return n;
        }
    }
    private static void CreateClicks(string path, double bpm, double offset, bool invertRight = false)
    {
        const int rate = 44100, seconds = 36;
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(rate, 2));
        var buffer = new float[rate * 2];
        for (int second = 0; second < seconds; second++)
        {
            for (int i = 0; i < rate; i++)
            {
                double at = second + i / (double)rate;
                double distance = at < offset ? 1 : (at - offset) % (60 / bpm);
                float sample = (float)(0.7 * Math.Exp(-distance * 90) * Math.Sin(2 * Math.PI * 220 * distance));
                buffer[i * 2] = sample; buffer[i * 2 + 1] = invertRight ? -sample : sample;
            }
            writer.WriteSamples(buffer, 0, buffer.Length);
        }
    }
}

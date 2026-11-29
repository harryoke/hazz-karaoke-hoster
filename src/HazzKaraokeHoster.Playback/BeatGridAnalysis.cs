namespace HazzKaraokeHoster.Playback;

public sealed record BeatGridAnalysis(double Bpm, double Offset, double Confidence, double FirstAudible, double MixOutEnd, double Duration)
{
    public bool Reliable => Bpm is >= 60 and <= 180 && Confidence >= 0.65;
}

// Low-rate onset envelope analysis; independent of UI, devices and playback.
public static class BeatGridAnalyzer
{
    public static BeatGridAnalysis Analyze(float[] energy, double frameRate = 100)
    {
        if (energy.Length < frameRate * 12 || energy.Any(x => !float.IsFinite(x) || x < 0))
            return new(0, 0, 0, 0, energy.Length / frameRate, energy.Length / frameRate);
        double duration = energy.Length / frameRate;
        double peak = energy.Max();
        if (peak < 1e-5) return new(0, 0, 0, 0, duration, duration);
        double audible = Math.Max(1e-5, peak * 0.015);
        int first = Array.FindIndex(energy, x => x > audible);
        var sounding = energy.Where(x => x > audible).Order().ToArray();
        double strong = sounding[sounding.Length / 2] * 0.35;
        int last = Array.FindLastIndex(energy, x => x >= Math.Max(audible, strong));
        var onset = new double[energy.Length];
        double previous = 0;
        for (int i = 0; i < energy.Length; i++)
        {
            double smooth = i > 0 ? (energy[i] + energy[i - 1]) * 0.5 : energy[i];
            onset[i] = Math.Max(0, smooth - previous);
            previous = smooth;
        }
        double total = onset.Sum();
        if (total < 1e-5) return new(0, 0, 0, first / frameRate, (last + 1) / frameRate, duration);
        int low = (int)Math.Ceiling(frameRate * 60 / 180), high = (int)Math.Floor(frameRate * 60 / 60);
        var correlation = new double[high + 2];
        double norm = onset.Sum(x => x * x);
        for (int lag = low - 1; lag <= high + 1; lag++)
        {
            double sum = 0;
            for (int i = lag; i < onset.Length; i++) sum += onset[i] * onset[i - lag];
            correlation[lag] = sum / Math.Max(1e-9, norm);
        }
        int best = low;
        double Score(int lag) => correlation[lag] * (0.96 + 0.04 * Math.Exp(-Math.Pow((60 * frameRate / lag - 120) / 50, 2)));
        for (int lag = low + 1; lag <= high; lag++) if (Score(lag) > Score(best)) best = lag;
        double a = correlation[best - 1], b = correlation[best], c = correlation[best + 1];
        double refinement = Math.Abs(a - 2 * b + c) > 1e-9 ? Math.Clamp(0.5 * (a - c) / (a - 2 * b + c), -0.5, 0.5) : 0;
        double period = best + refinement;
        // Refine the period against onset-peak distances over long spans, avoiding
        // accumulated phase error caused by rounding a BPM to envelope frames.
        var peaks = new List<int>();
        double threshold = onset.Max() * 0.12;
        for (int i = 1; i < onset.Length - 1; i++)
            if (onset[i] >= threshold && onset[i] > onset[i - 1] && onset[i] >= onset[i + 1] && (peaks.Count == 0 || i - peaks[^1] > frameRate * 0.15)) peaks.Add(i);
        var estimates = new List<double>();
        for (int i = 0; i < peaks.Count; i++)
        {
            int j = Math.Min(peaks.Count - 1, i + 32);
            double beats = Math.Round((peaks[j] - peaks[i]) / period);
            if (beats >= 8)
            {
                double value = (peaks[j] - peaks[i]) / beats;
                if (Math.Abs(value / period - 1) < 0.015) estimates.Add(value);
            }
        }
        if (estimates.Count > 0) { estimates.Sort(); period = estimates[estimates.Count / 2]; }
        // Autocorrelation can prefer two beats when a period falls between envelope
        // samples. Recover the faster pulse only when its half-lag is also supported.
        int halfLag = (int)Math.Round(period / 2);
        if (halfLag >= low && correlation[halfLag] > b * 0.25) period /= 2;
        // Refine tempo by long-span phase coherence. Distances between adjacent
        // peaks can include syncopated notes and bias an otherwise correct BPM.
        double initialBpm = 60 * frameRate / period;
        double bestBpm = initialBpm, coherence = -1;
        double Coherence(double bpm)
        {
            double real = 0, imaginary = 0, weight = 0;
            foreach (int peakIndex in peaks)
            {
                double angle = 2 * Math.PI * peakIndex * bpm / (60 * frameRate);
                var (sin, cos) = Math.SinCos(angle);
                real += onset[peakIndex] * cos; imaginary += onset[peakIndex] * sin; weight += onset[peakIndex];
            }
            return Math.Sqrt(real * real + imaginary * imaginary) / Math.Max(1e-9, weight);
        }
        for (double bpm = Math.Max(60, initialBpm * 0.98); bpm <= Math.Min(180, initialBpm * 1.02); bpm += 0.05)
        {
            double value = Coherence(bpm);
            if (value > coherence) { coherence = value; bestBpm = bpm; }
        }
        double coarseBpm = bestBpm;
        for (double bpm = Math.Max(60, coarseBpm - 0.06); bpm <= Math.Min(180, coarseBpm + 0.06); bpm += 0.005)
        {
            double value = Coherence(bpm);
            if (value > coherence) { coherence = value; bestBpm = bpm; }
        }
        period = 60 * frameRate / bestBpm;
        double bestPhase = 0, bestWeight = -1;
        for (double phase = 0; phase < period; phase += 0.5)
        {
            double weight = 0;
            foreach (int p in peaks)
            {
                double distance = Math.Abs(Math.IEEERemainder(p - phase, period));
                if (distance <= 3) weight += onset[p] * (1 - distance / 4);
            }
            if (weight > bestWeight) { bestWeight = weight; bestPhase = phase; }
        }
        // Ask whether beats are supported throughout the recording, rather than
        // demanding that most notes land ON a beat. Real mixes contain offbeats.
        var sortedWeights = peaks.Select(p => onset[p]).Order().ToArray();
        double beatThreshold = sortedWeights.Length == 0 ? double.MaxValue : sortedWeights[(int)(sortedWeights.Length * 0.4)] * 0.5;
        int beatCount = Math.Max(1, (int)Math.Ceiling((energy.Length - bestPhase) / period));
        var beatWeights = new double[beatCount];
        foreach (int p in peaks)
        {
            int beat = (int)Math.Round((p - bestPhase) / period);
            if (beat >= 0 && beat < beatCount && Math.Abs(p - bestPhase - beat * period) <= frameRate * 0.04)
                beatWeights[beat] = Math.Max(beatWeights[beat], onset[p]);
        }
        double coverage = beatWeights.Count(w => w > beatThreshold) / (double)beatCount;
        double weakestQuarter = 1;
        for (int quarter = 0; quarter < 4; quarter++)
        {
            int start = quarter * beatCount / 4, end = (quarter + 1) * beatCount / 4, supported = 0;
            for (int beat = start; beat < end; beat++) if (beatWeights[beat] > beatThreshold) supported++;
            weakestQuarter = Math.Min(weakestQuarter, supported / (double)Math.Max(1, end - start));
        }
        double confidence = Math.Clamp(Math.Min(coverage / 0.75, weakestQuarter / 0.5) * Math.Min(1, coherence / 0.25) * Math.Min(1, b / 0.3), 0, 1);
        if (peaks.Count < 12) confidence = 0;
        return new(60 * frameRate / period, bestPhase / frameRate, confidence, first / frameRate, (last + 1) / frameRate, duration);
    }
}

public sealed record SmartMixPlan(bool BeatMatched, double IncomingStart, double IncomingTempo, double FadeSeconds, double IncomingPeriod, string Description);

public static class SmartMixPlanner
{
    public static SmartMixPlan Plan(BeatGridAnalysis? outgoing, BeatGridAnalysis? incoming, double outgoingPosition, double outgoingTempo,
        double incomingDefaultTempo, double cue, double normalFade, int beats = 16, double maxChange = 0.08)
    {
        SmartMixPlan Fallback(string reason) => new(false, cue, incomingDefaultTempo, normalFade, 0, reason + " • standard crossfade");
        if (outgoing is null || incoming is null) return Fallback("Beat analysis not ready");
        if (!outgoing.Reliable || !incoming.Reliable) return Fallback("Beat grid confidence too low");
        double target = outgoing.Bpm * outgoingTempo;
        double fold = new[] { 0.5, 1d, 2 }.MinBy(f => Math.Abs(Math.Log(target / (incoming.Bpm * f * incomingDefaultTempo))));
        double ratio = target / (incoming.Bpm * fold);
        if (ratio < 0.75 || ratio > 1.25 || Math.Abs(ratio / incomingDefaultTempo - 1) > maxChange) return Fallback("Tempos too far apart");
        double sourcePeriod = 60 / (incoming.Bpm * fold);
        double startBeat = incoming.Offset + Math.Ceiling((Math.Max(cue, incoming.FirstAudible) - incoming.Offset) / sourcePeriod) * sourcePeriod;
        double phase = PositiveModulo((outgoingPosition - outgoing.Offset) * outgoing.Bpm / 60, 1);
        double start = Math.Max(cue, startBeat + phase * sourcePeriod);
        double seconds = Math.Clamp(beats, 4, 32) * 60 / target;
        if (start + seconds * ratio > incoming.MixOutEnd - 1) return Fallback("Incoming cue is too close to its ending");
        return new(true, start, ratio, seconds, sourcePeriod, $"Beatmatched at {target:0.0} BPM • {beats}-beat transition");
    }
    public static double AutomaticStart(BeatGridAnalysis? grid, double duration, double sourceTempo, double fadeSeconds)
    {
        double end = Math.Min(duration - 0.5, grid?.MixOutEnd ?? duration - 1.5);
        double start = end - (fadeSeconds + 0.5) * sourceTempo;
        if (grid?.Reliable == true)
        {
            double period = 60 / grid.Bpm;
            start = grid.Offset + Math.Floor((start - grid.Offset) / period) * period;
        }
        return Math.Max(0, start);
    }
    public static double PositiveModulo(double value, double divisor) => (value % divisor + divisor) % divisor;
    public static (double Outgoing, double Incoming) Gains(double progress)
    {
        // Equal-power overlap with full-level endpoints.
        progress = Math.Clamp(progress, 0, 1);
        return (Math.Cos(progress * Math.PI / 2), Math.Sin(progress * Math.PI / 2));
    }
}

// Bounded steps avoid a sudden pitch-preserving tempo jump after a UI stall.
public sealed class SmartTempoReturn
{
    private double _from, _to, _elapsed;
    public bool Complete => _elapsed >= 12;
    public double Current { get; private set; } = 1;
    public void Start(double from, double to) { _from = Current = from; _to = to; _elapsed = 0; }
    public double Advance(TimeSpan elapsed)
    {
        _elapsed = Math.Min(12, _elapsed + Math.Clamp(elapsed.TotalSeconds, 0, 0.15));
        double p = _elapsed / 12;
        return Current = _from + (_to - _from) * p * p * (3 - 2 * p);
    }
}

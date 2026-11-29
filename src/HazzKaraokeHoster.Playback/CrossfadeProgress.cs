namespace HazzKaraokeHoster.Playback;

// Advance by delivered fade steps rather than jumping to the wall-clock deadline
// after a stalled dispatcher. A running fade retains the duration it started with.
public sealed class CrossfadeProgress
{
    private double _duration, _elapsed;
    public void Start(double seconds)
    {
        _duration = double.IsFinite(seconds) ? Math.Max(0.5, seconds) : 4;
        _elapsed = 0;
    }
    public double Advance(TimeSpan elapsed)
    {
        _elapsed += Math.Clamp(elapsed.TotalSeconds, 0, 0.1);
        return Math.Clamp(_elapsed / Math.Max(0.5, _duration), 0, 1);
    }
}

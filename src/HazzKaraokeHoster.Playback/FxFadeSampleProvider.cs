using NAudio.Wave;

namespace HazzKaraokeHoster.Playback;

public enum FxFadeMode { None, Hp8, Lp8, LoopOut, Backspin, Hp16, Lp16, LoopChop, BackspinPlus }
public sealed record FxFadeCommand(long Version, FxFadeMode Mode, double Bpm);
public static class FxFadePresets
{
    public static readonly (FxFadeMode Mode, string Name)[] Pads =
    [ (FxFadeMode.Hp8,"HP 8"), (FxFadeMode.Lp8,"LP 8"), (FxFadeMode.LoopOut,"Loop Out"), (FxFadeMode.Backspin,"BSpin"),
      (FxFadeMode.Hp16,"HP 16"), (FxFadeMode.Lp16,"LP 16"), (FxFadeMode.LoopChop,"LoopChop"), (FxFadeMode.BackspinPlus,"BSpin +") ];
    public static int Beats(FxFadeMode mode) => mode switch { FxFadeMode.Hp16 or FxFadeMode.Lp16 or FxFadeMode.LoopChop => 16, FxFadeMode.Backspin => 2, FxFadeMode.BackspinPlus => 4, _ => 8 };
    public static double RequiredHistory(FxFadeMode mode, double bpm)
    {
        double beat = 60 / Math.Clamp(double.IsFinite(bpm) ? bpm : 120, 40, 240);
        return mode switch
        {
            FxFadeMode.LoopOut => beat, FxFadeMode.LoopChop => Math.Min(8, beat * 4),
            FxFadeMode.Backspin => Math.Min(8, beat * 2 * 2.4 / 3 + 0.03),
            FxFadeMode.BackspinPlus => Math.Min(8, beat * 4 * 4 / 3 + 0.05), _ => 0
        };
    }
    public static bool IsSpin(FxFadeMode mode) => mode is FxFadeMode.Backspin or FxFadeMode.BackspinPlus;
    public static bool UsesHistory(FxFadeMode mode) => mode is FxFadeMode.LoopOut or FxFadeMode.LoopChop or FxFadeMode.Backspin or FxFadeMode.BackspinPlus;
}

// UI publishes commands; the audio callback owns all DSP and capture memory.
public sealed class FxFadeState
{
    private FxFadeCommand _command = new(0, FxFadeMode.None, 120);
    private long _version;
    private double _progress;
    private int _latched;
    private FxFadeCommand? _finished;
    public FxFadeCommand Command => Volatile.Read(ref _command);
    public FxFadeMode ActiveMode { get { var command = Command; return ReferenceEquals(command, Volatile.Read(ref _finished)) ? FxFadeMode.None : command.Mode; } }
    public double Progress => Volatile.Read(ref _progress);
    public bool Muted => Volatile.Read(ref _latched) != 0;
    public void Trigger(FxFadeMode mode, double bpm)
    {
        if (mode == FxFadeMode.None || !Enum.IsDefined(mode)) { Cancel(); return; }
        Volatile.Write(ref _finished, null);
        Volatile.Write(ref _progress, 0); Volatile.Write(ref _latched, 0);
        Volatile.Write(ref _command, new(Interlocked.Increment(ref _version), mode, double.IsFinite(bpm) ? Math.Clamp(bpm, 40, 240) : 120));
    }
    public void Cancel()
    {
        Volatile.Write(ref _command, new(Interlocked.Increment(ref _version), FxFadeMode.None, 120));
        Volatile.Write(ref _progress, 0); Volatile.Write(ref _latched, 0);
    }
    internal void Report(FxFadeCommand command, double progress, bool muted)
    {
        if (!ReferenceEquals(command, Command)) return;
        Volatile.Write(ref _progress, progress); Volatile.Write(ref _latched, muted ? 1 : 0);
    }
    internal void FinishSpin(FxFadeCommand command)
    {
        if (!ReferenceEquals(command, Command)) return;
        Volatile.Write(ref _finished, command);
        Volatile.Write(ref _progress, 0); Volatile.Write(ref _latched, 0);
    }
}

public sealed class FxFadeSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly Func<FxFadeState> _state;
    private readonly int _rate, _channels, _capacity;
    private readonly float[] _history, _capture, _last, _releaseFrom, _hp1, _hp2, _hpInput, _hpStageInput, _lp1, _lp2;
    private int _write, _filled, _captureFrames, _reset, _seenReset, _blendFrames;
    private FxFadeState? _seenState;
    private FxFadeCommand? _seenCommand;
    private long _elapsed, _total;
    private double _beatFrames, _spinPosition, _wet, _gate = 1, _coefficient;
    private bool _spinFinished;
    public WaveFormat WaveFormat => _source.WaveFormat;
    public double HistorySeconds => Volatile.Read(ref _reset) == Volatile.Read(ref _seenReset) ? Volatile.Read(ref _filled) / (double)_rate : 0;
    public FxFadeSampleProvider(ISampleProvider source, Func<FxFadeState> state)
    {
        _source = source; _state = state; _rate = source.WaveFormat.SampleRate; _channels = source.WaveFormat.Channels;
        _capacity = checked(_rate * 8);
        _history = new float[checked(_capacity * _channels)]; _capture = new float[_history.Length];
        _last = new float[_channels]; _releaseFrom = new float[_channels]; _hp1 = new float[_channels]; _hp2 = new float[_channels]; _hpInput = new float[_channels];
        _hpStageInput = new float[_channels]; _lp1 = new float[_channels]; _lp2 = new float[_channels];
    }
    public void Reset() => Interlocked.Increment(ref _reset);
    private void Start(FxFadeState state, FxFadeCommand command)
    {
        _seenState = state; _seenCommand = command; _elapsed = 0; _gate = 1; _spinFinished = false; _blendFrames = 0;
        _beatFrames = _rate * 60 / command.Bpm;
        _total = Math.Max(1, (long)Math.Round(FxFadePresets.Beats(command.Mode) * _beatFrames));
        if (command.Mode == FxFadeMode.None) { if (_wet > 0) { Array.Copy(_last, _releaseFrom, _channels); _wet = 1; } return; }
        Array.Clear(_hp1); Array.Clear(_hp2); Array.Clear(_hpInput); Array.Clear(_hpStageInput); Array.Clear(_lp1); Array.Clear(_lp2);
        if (FxFadePresets.UsesHistory(command.Mode))
        {
            double beats = command.Mode == FxFadeMode.LoopOut ? 1 : command.Mode == FxFadeMode.BackspinPlus ? 8 : 4;
            int wanted = (int)Math.Min(_capacity, Math.Round(beats * _beatFrames));
            while (!FxFadePresets.IsSpin(command.Mode) && wanted > _filled && wanted > _rate / 8) wanted /= 2;
            _captureFrames = Math.Min(wanted, _filled);
            int first = (_write - _captureFrames + _capacity) % _capacity;
            int firstPart = Math.Min(_captureFrames, _capacity - first);
            Array.Copy(_history, first * _channels, _capture, 0, firstPart * _channels);
            if (firstPart < _captureFrames) Array.Copy(_history, 0, _capture, firstPart * _channels, (_captureFrames - firstPart) * _channels);
            if (FxFadePresets.IsSpin(command.Mode) && _captureFrames > 0)
            {
                // Suppress high-frequency aliasing before faster reverse playback.
                double k = 1 - Math.Exp(-2 * Math.PI * (_rate * 0.45 / (command.Mode == FxFadeMode.BackspinPlus ? 4 : 2.4)) / _rate);
                for (int ch = 0; ch < _channels; ch++) _lp1[ch] = _lp2[ch] = _capture[ch];
                for (int i = 0; i < _captureFrames; i++)
                    for (int ch = 0; ch < _channels; ch++)
                    {
                        int at = i * _channels + ch;
                        _lp1[ch] += (float)(k * (_capture[at] - _lp1[ch]));
                        _lp2[ch] += (float)(k * (_lp1[ch] - _lp2[ch])); _capture[at] = _lp2[ch];
                    }
            }
            _spinPosition = _captureFrames - 1;
        }
        else _captureFrames = 0;
    }
    private float Captured(double frame, int channel, bool loop)
    {
        if (_captureFrames <= 0 || frame < 0) return 0;
        if (loop) frame %= _captureFrames;
        if (frame >= _captureFrames) return 0;
        int index = (int)frame, next = index + 1 < _captureFrames ? index + 1 : loop ? 0 : index;
        return _capture[index * _channels + channel] + (float)(frame - index) * (_capture[next * _channels + channel] - _capture[index * _channels + channel]);
    }
    public int Read(float[] buffer, int offset, int count)
    {
        count -= count % _channels;
        int read = _source.Read(buffer, offset, count);
        var state = _state(); var command = state.Command;
        int reset = Volatile.Read(ref _reset);
        if (reset != _seenReset)
        {
            _write = _filled = _captureFrames = 0; _wet = 0; _seenCommand = null; Array.Clear(_last); Volatile.Write(ref _seenReset, reset);
        }
        if (!ReferenceEquals(state, _seenState) || !ReferenceEquals(command, _seenCommand)) Start(state, command);
        bool synthetic = read == 0 && FxFadePresets.UsesHistory(command.Mode) && _elapsed < _total && _captureFrames > 0;
        if (synthetic) { read = count; Array.Clear(buffer, offset, read); }
        if ((command.Mode == FxFadeMode.None || _spinFinished) && _wet == 0)
        {
            int cursor = offset, frames = read / _channels;
            while (frames > 0)
            {
                int take = Math.Min(frames, _capacity - _write);
                // NAudio WaveBuffer can expose a byte[] as float[]. Array.Copy then
                // numerically converts bytes to floats instead of copying PCM samples.
                buffer.AsSpan(cursor, take * _channels).CopyTo(_history.AsSpan(_write * _channels));
                _write = (_write + take) % _capacity; _filled = Math.Min(_capacity, _filled + take);
                cursor += take * _channels; frames -= take;
            }
            if (read >= _channels) buffer.AsSpan(offset + read - _channels, _channels).CopyTo(_last);
            return read;
        }
        double attackStep = 1d / Math.Max(1, _rate * 0.01), releaseStep = 1d / Math.Max(1, _rate * 0.05);
        for (int i = 0; i + _channels <= read; i += _channels)
        {
            double p = Math.Clamp(_elapsed / (double)_total, 0, 1);
            bool active = command.Mode != FxFadeMode.None && !_spinFinished;
            _wet = active ? Math.Min(1, _wet + attackStep) : Math.Max(0, _wet - releaseStep);
            double fade = command.Mode == FxFadeMode.None || _spinFinished ? 1 : p >= 1 ? 0 : Math.Cos(p * Math.PI / 2);
            bool hp = command.Mode is FxFadeMode.Hp8 or FxFadeMode.Hp16;
            bool lp = command.Mode is FxFadeMode.Lp8 or FxFadeMode.Lp16;
            if ((hp || lp) && (_elapsed & 63) == 0)
            {
                double high = Math.Min(18000, _rate * 0.45);
                double cutoff = hp ? 25 * Math.Pow(high / 25, p) : high * Math.Pow(60 / high, p);
                _coefficient = Math.Exp(-2 * Math.PI * cutoff / _rate);
            }
            double loopFrames = Math.Max(8, _captureFrames);
            if (command.Mode == FxFadeMode.LoopChop) loopFrames = Math.Max(8, _captureFrames / (double)(1 << Math.Min(4, (int)(p * 4))));
            double loopAt = _elapsed % loopFrames;
            double edge = Math.Min(_rate * 0.004, loopFrames / 16);
            double seam = Math.Min(1, loopAt / Math.Max(1, edge)) * Math.Min(1, (loopFrames - loopAt) / Math.Max(1, edge));
            if (command.Mode == FxFadeMode.LoopChop)
            {
                double cycle = _beatFrames * (p < 0.5 ? 0.5 : p < 0.8 ? 0.25 : 0.125);
                double target = (_elapsed % cycle) / cycle < 0.5 ? 1 : 0;
                double step = 1d / Math.Max(1, _rate * 0.005);
                _gate += Math.Clamp(target - _gate, -step, step);
            }
            double switchBlend = Math.Min(1, _blendFrames / Math.Max(1d, _rate * 0.01));
            for (int ch = 0; ch < _channels; ch++)
            {
                float dry = float.IsFinite(buffer[offset + i + ch]) ? buffer[offset + i + ch] : 0;
                if (!synthetic) _history[_write * _channels + ch] = dry;
                double effect = command.Mode == FxFadeMode.None || _spinFinished ? _releaseFrom[ch] : dry;
                if (hp)
                {
                    var a = _coefficient * (_hp1[ch] + dry - _hpInput[ch]); _hpInput[ch] = dry; _hp1[ch] = (float)a;
                    var b = _coefficient * (_hp2[ch] + a - _hpStageInput[ch]); _hpStageInput[ch] = (float)a; _hp2[ch] = (float)b; effect = b;
                }
                else if (lp)
                {
                    _lp1[ch] += (float)((1 - _coefficient) * (dry - _lp1[ch]));
                    _lp2[ch] += (float)((1 - _coefficient) * (_lp1[ch] - _lp2[ch])); effect = _lp2[ch];
                }
                else if (!_spinFinished && FxFadePresets.IsSpin(command.Mode)) effect = Captured(_spinPosition, ch, false);
                else if (!_spinFinished && FxFadePresets.UsesHistory(command.Mode)) effect = Captured(loopAt, ch, true) * seam * (command.Mode == FxFadeMode.LoopChop ? _gate : 1);
                effect *= fade;
                double output = dry + _wet * (effect - dry);
                if (active && switchBlend < 1) output = _last[ch] + switchBlend * (output - _last[ch]);
                buffer[offset + i + ch] = _last[ch] = float.IsFinite((float)output) ? (float)Math.Clamp(output, -1, 1) : 0;
            }
            if (!synthetic) { _write = (_write + 1) % _capacity; _filled = Math.Min(_capacity, _filled + 1); }
            _blendFrames++;
            if (active)
            {
                if (FxFadePresets.IsSpin(command.Mode)) _spinPosition -= (command.Mode == FxFadeMode.BackspinPlus ? 4 : 2.4) * (1 - p) * (1 - p) + 0.015;
                _elapsed++;
                if (_elapsed >= _total && FxFadePresets.IsSpin(command.Mode)) { _spinFinished = true; Array.Clear(_releaseFrom); state.FinishSpin(command); }
            }
        }
        if (!_spinFinished) state.Report(command, Math.Clamp(_elapsed / (double)_total, 0, 1), command.Mode != FxFadeMode.None && _elapsed >= _total);
        return read;
    }
}

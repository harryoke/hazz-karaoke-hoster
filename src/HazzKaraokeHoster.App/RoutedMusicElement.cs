using System.Windows.Controls;
using HazzKaraokeHoster.Playback;
using NAudio.Wave;
using NAudio.CoreAudioApi;
using NAudio.Wave.SampleProviders;
using System.Windows.Threading;

namespace HazzKaraokeHoster.App;

// Video and timing stay with WPF; explicitly routed audio uses a stable Windows endpoint ID.
public class RoutedMusicElement : MediaElement
{
    public RoutedMusicElement()
    {
        LoadedBehavior = MediaState.Manual; UnloadedBehavior = MediaState.Manual;
        MediaEnded += (_, e) =>
        {
            // WPF is a muted visual clock. Only the routed audio endpoint can
            // announce the end of an active routed track.
            if (_output is not null && !_raisingAudioEnd) { e.Handled = true; return; }
            ResetStems(); FadeFx.Cancel(); _fadeFxAudio?.Reset(); Tempo = 1; Effects.Enabled = false; _effectsAudio?.Reset();
        };
    }
    public FxFadeState FadeFx { get; set; } = new();
    private FxFadeSampleProvider? _fadeFxAudio;
    internal bool CanUseFxFade => AudioIsPlaying && _fadeFxAudio is not null && _audioSource == Source;
    internal bool HasFxFadeHistory => _fadeFxAudio?.HistorySeconds >= 0.125;
    internal bool CanTriggerFxFade(FxFadeMode mode, double bpm) => CanUseFxFade && (_fadeFxAudio?.HistorySeconds ?? 0) + 0.002 >= FxFadePresets.RequiredHistory(mode, bpm);
    internal bool TriggerFxFade(FxFadeMode mode, double bpm)
    {
        if (!CanTriggerFxFade(mode, bpm) && FadeFx.ActiveMode != mode) return false;
        if (FadeFx.ActiveMode == mode) FadeFx.Cancel(); else FadeFx.Trigger(mode, bpm);
        return true;
    }
    public MusicEffectsState Effects { get; set; } = new();
    private MusicEffectsSampleProvider? _effectsAudio;
    public string? OutputDeviceId { get; set; }
    private MediaFoundationReader? _reader;
    private WasapiOut? _output;
    private MMDevice? _device;
    private bool _allowNaturalEnd, _raisingAudioEnd;
    private int _audioRunGeneration;
    private EndOfStreamTracker? _audioEnd;

    private sealed class EndOfStreamTracker(ISampleProvider source) : ISampleProvider
    {
        private int _ended;
        public WaveFormat WaveFormat => source.WaveFormat;
        public bool ReachedEnd => Volatile.Read(ref _ended) != 0;
        public void Reset() => Volatile.Write(ref _ended, 0);
        public int Read(float[] buffer, int offset, int count)
        {
            int read = source.Read(buffer, offset, count);
            if (count > 0) Volatile.Write(ref _ended, read == 0 ? 1 : 0);
            return read;
        }
    }
    internal bool AudioIsPlaying => _output?.PlaybackState == PlaybackState.Playing;
    private VolumeSampleProvider? _gain;
    private HazzKaraokeHoster.Playback.TempoSampleProvider? _tempoAudio;
    private double _tempo = 1;
    private bool _audioClockPaused = true;
    private double _audioClockSource;
    private long _audioClockBytes;
    internal TimeSpan AudioPosition
    {
        get
        {
            if (_output is null) return base.Position;
            if (_audioClockPaused) return TimeSpan.FromSeconds(Math.Max(0, _audioClockSource));
            try
            {
                double elapsed = Math.Max(0, _output.GetPosition() - _audioClockBytes) / (double)_output.OutputWaveFormat.AverageBytesPerSecond;
                return TimeSpan.FromSeconds(Math.Max(0, _audioClockSource + elapsed * _tempo));
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ObjectDisposedException) { return base.Position; }
        }
    }
    private void AnchorAudioClock(TimeSpan position)
    {
        _audioClockSource = position.TotalSeconds;
        try { _audioClockBytes = _output?.GetPosition() ?? 0; }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or ObjectDisposedException) { _audioClockBytes = 0; }
    }
    public double Tempo
    {
        get => _tempo;
        set
        {
            AnchorAudioClock(AudioPosition);
            _tempo = double.IsFinite(value) ? Math.Clamp(value, 0.75, 1.25) : 1;
            _tempoAudio?.Configure(_tempo);
            SpeedRatio = _tempo;
        }
    }
    private LiveStemSampleProvider? _liveStems;
    private CancellationTokenSource? _stemJob;
    private string? _stemError;
    internal int StemMuted { get; private set; }
    internal int StemSolo { get; private set; }
    internal bool CanUseStems => _liveStems is not null && _audioSource == Source &&
        _output?.PlaybackState is PlaybackState.Playing or PlaybackState.Paused;
    internal string StemStatus => !CanUseStems ? "Start an audio track on this deck"
        : _stemError ?? (_liveStems!.Mask == 15 ? "Original mix"
        : _liveStems.Mask == 0 ? "All stems muted"
        : _liveStems.Covered ? "Live stems active" : "Separating near playhead • original until ready");

    internal void SetStemMix(int muted, int solo)
    {
        if (!CanUseStems || _liveStems is not { } sink) return;
        StemMuted = muted & 15;
        StemSolo = solo & 15;
        sink.Mask = StemSolo != 0 ? StemSolo : 15 & ~StemMuted;
        if (sink.Mask is 0 or 15) { _stemError = null; return; }
        _stemError = null;
        WarmStems();
    }

    internal void WarmStems()
    {
        if (!CanUseStems || _liveStems is not { } sink || _stemJob is not null || _stemError is not null) return;
        if (_output?.PlaybackState != PlaybackState.Playing) return;
        var path = _audioSource!.LocalPath;
        var job = _stemJob = new CancellationTokenSource();
        var token = job.Token;
        _ = Task.Run(async () =>
        {
            string? error = null;
            try { await LiveStemWorker.RunAsync(path, sink, token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                error = "Stems unavailable • playing original";
                App.WriteDiagnostic("LIVE STEMS", ex.ToString());
            }
            try
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (ReferenceEquals(_stemJob, job))
                        {
                            _stemJob = null;
                            _stemError = error;
                        }
                    });
            }
            catch (OperationCanceledException) when (Dispatcher.HasShutdownStarted) { }
            finally { job.Dispose(); }
        });
    }

    private void ResetStems()
    {
        var job = _stemJob;
        _stemJob = null;
        job?.Cancel();
        if (_liveStems is not null) _liveStems.Mask = 15;
        StemMuted = StemSolo = 0;
        _stemError = null;
    }

    private Uri? _audioSource;
    private bool _muted;
    private double _volume = 0.5;
    private double _attenuation = 1;
    // Independent of deck faders, so temporary FX ducking cannot restore stale volumes.
    public double Attenuation
    {
        get => _attenuation;
        set { _attenuation = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 1; base.Volume = _volume * _attenuation; UpdateGain(); }
    }
    public event Action<Exception>? RoutingFailed;
    public new double Volume { get => _volume; set { _volume = value; base.Volume = value * _attenuation; UpdateGain(); } }
    public new bool IsMuted { get => _muted; set { _muted = value; base.IsMuted = _output is not null || value; UpdateGain(); } }
    public new TimeSpan Position
    {
        get => base.Position;
        set
        {
            _audioRunGeneration++;
            base.Position = value;
            AnchorAudioClock(value);
            _audioClockPaused = _output?.PlaybackState != PlaybackState.Playing;
            if (_reader is not null) _tempoAudio?.Seek(() => _reader.CurrentTime = value);
            _audioEnd?.Reset();
            _audioRunGeneration++;
            _effectsAudio?.Reset(); FadeFx.Cancel(); _fadeFxAudio?.Reset();
        }
    }
    private void UpdateGain() { if (_gain is not null) _gain.Volume = _muted ? 0 : (float)Math.Clamp(_volume * _attenuation, 0, 1); }
    internal bool ResumePausedAudio()
    {
        if (_output?.PlaybackState != PlaybackState.Paused || _audioSource != Source) return false;
        try
        {
            var position = AudioPosition;
            _audioRunGeneration++; _allowNaturalEnd = true;
            _output.Play(); AnchorAudioClock(position); _audioClockPaused = false;
            base.Play();
            if (_liveStems?.Mask is > 0 and < 15) WarmStems();
        }
        catch (Exception ex)
        {
            _allowNaturalEnd = false; base.Pause(); CloseAudio(); base.IsMuted = true; RoutingFailed?.Invoke(ex);
        }
        return true;
    }
    public new void Play() { if (!ResumePausedAudio()) PlayFrom(base.Position); }
    internal void PlayFrom(TimeSpan startPosition)
    {
        _audioRunGeneration++;
        try
        {
            if (_output is null || _audioSource != Source)
            {
                CloseAudio();
                using var enumerator = new MMDeviceEnumerator();
                _device = string.IsNullOrWhiteSpace(OutputDeviceId) ? enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia) : enumerator.GetDevice(OutputDeviceId);
                if (_device.State != DeviceState.Active) throw new InvalidOperationException("Selected audio device is disconnected");
                _reader = new MediaFoundationReader(Source.LocalPath);
                ISampleProvider samples = _reader.ToSampleProvider();
                if (MediaFileClassifier.Classify(Source.LocalPath) is HazzMediaKind.Audio or HazzMediaKind.Mp3Audio &&
                    samples.WaveFormat.Channels is 1 or 2)
                    samples = _liveStems = new LiveStemSampleProvider(_reader, samples);
                _tempoAudio = new HazzKaraokeHoster.Playback.TempoSampleProvider(samples);
                _tempoAudio.Configure(_tempo);
                _effectsAudio = new MusicEffectsSampleProvider(new NormalizingSampleProvider(_tempoAudio), () => Effects.Options);
                _fadeFxAudio = new FxFadeSampleProvider(_effectsAudio, () => FadeFx);
                _gain = new VolumeSampleProvider(_fadeFxAudio);
                _output = new WasapiOut(_device, AudioClientShareMode.Shared, true, PlaybackBufferSettings.LatencyMilliseconds);
                _audioEnd = new EndOfStreamTracker(_gain);
                _output.Init(_audioEnd);
                var captured = _output;
                _output.PlaybackStopped += (_, e) =>
                {
                    var generation = Volatile.Read(ref _audioRunGeneration);
                    var reachedEnd = _audioEnd?.ReachedEnd == true;
                    if (Dispatcher.HasShutdownStarted) return;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (!ReferenceEquals(captured, _output) || generation != _audioRunGeneration) return;
                        if (e.Exception is not null)
                        {
                            _allowNaturalEnd = false;
                            base.Pause();
                            RoutingFailed?.Invoke(e.Exception);
                            return;
                        }
                        if (!_allowNaturalEnd || !reachedEnd) return;
                        _allowNaturalEnd = false;
                        _raisingAudioEnd = true;
                        try { RaiseEvent(new System.Windows.RoutedEventArgs(MediaElement.MediaEndedEvent, this)); }
                        finally { _raisingAudioEnd = false; }
                    }));
                };
                _audioSource = Source;
            }
            UpdateGain();
            base.IsMuted = true;
            var position = startPosition < TimeSpan.Zero ? TimeSpan.Zero : startPosition;
            base.Position = position;
            _tempoAudio!.Seek(() => _reader!.CurrentTime = position);
            _effectsAudio?.Reset(); FadeFx.Cancel(); _fadeFxAudio?.Reset();
            SpeedRatio = _tempo;
            _audioEnd?.Reset();
            _allowNaturalEnd = true;
            _output!.Play();
            AnchorAudioClock(position);
            _audioClockPaused = false;
            if (_liveStems?.Mask is > 0 and < 15) WarmStems();
            base.Play();
        }
        catch (Exception ex) { _allowNaturalEnd = false; base.Pause(); CloseAudio(); base.IsMuted = true; RoutingFailed?.Invoke(ex); }
    }
    public new void Pause() { var at = AudioPosition; _audioRunGeneration++; _allowNaturalEnd = false; _output?.Pause(); base.Pause(); AnchorAudioClock(at); _audioClockPaused = true; }
    public new void Stop() { _audioRunGeneration++; _allowNaturalEnd = false; ResetStems(); FadeFx.Cancel(); _fadeFxAudio?.Reset(); Effects.Enabled = false; _effectsAudio?.Reset(); _output?.Stop(); base.Stop(); if (_reader is not null) _tempoAudio?.Seek(() => _reader.CurrentTime = TimeSpan.Zero); Tempo = 1; AnchorAudioClock(TimeSpan.Zero); _audioClockPaused = true; }
    public new void Close() { Effects.Enabled = false; CloseAudio(); base.Close(); }
    private void CloseAudio()
    {
        _audioRunGeneration++;
        _allowNaturalEnd = false;
        _audioEnd = null;
        ResetStems(); FadeFx.Cancel(); _fadeFxAudio?.Reset();
        _liveStems = null;
        var output = _output; _output = null;
        output?.Stop(); output?.Dispose(); _reader?.Dispose(); _reader = null;
        _device?.Dispose(); _device = null; _gain = null; _audioSource = null; _tempoAudio = null; _effectsAudio = null; _fadeFxAudio = null;
    }
}

using System.Windows;
using System.Windows.Controls;
using HazzKaraokeHoster.Playback;

namespace HazzKaraokeHoster.App;

public partial class MainWindow
{
    private bool _smartDjEnabled;
    private bool _updatingSmartDj;
    private int _smartDjBeats = 16;
    private readonly Dictionary<MusicQueueItem, (string Path, Task<BeatGridAnalysis> Task)> _smartAnalyses = new();
    private CancellationTokenSource? _smartAnalysisCancel;
    private DateTime _lastSmartRefresh;
    private SmartMixPlan? _runningSmartMix;
    private bool _smartPhaseAligned;
    private long _smartFadeStarted;
    private sealed class SmartTempoHold
    {
        internal MusicQueueItem? Item;
        internal double Original = 1, Applied = 1;
        internal bool Releasing;
        internal long LastTick;
        internal readonly SmartTempoReturn Return = new();
    }
    private readonly SmartTempoHold _smartTempo1 = new(), _smartTempo2 = new();
    private SmartTempoHold SmartTempoFor(MusicDeckId deck) => deck == MusicDeckId.Deck1 ? _smartTempo1 : _smartTempo2;
    private void SmartDjMix_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingSmartDj || !_mainLayoutReady || _restoringMainLayout) return;
        _smartDjEnabled = SmartDjMixCheck.IsChecked == true;
        if (_smartDjEnabled) { AutoCrossfadeCheck.IsChecked = true; _manualCrossfaderPosition = null; }
        else
        {
            _smartAnalysisCancel?.Cancel(); _smartAnalysisCancel?.Dispose(); _smartAnalysisCancel = null; _smartAnalyses.Clear();
            if (!_crossfadeActive) { ReleaseSmartTempo(MusicDeckId.Deck1); ReleaseSmartTempo(MusicDeckId.Deck2); }
        }
        SmartDjMixStatus.Visibility = _smartDjEnabled ? Visibility.Visible : Visibility.Collapsed;
        UpdateSmartDjMix(force: true); SaveMainLayout();
    }
    private void SmartDjOptions_Click(object sender, RoutedEventArgs e)
    {
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock { Text = "SMART DJ MIX", FontWeight = FontWeights.Bold, FontSize = 20 });
        panel.Children.Add(new TextBlock { Text = "Local tempo / beat analysis for new deck starts and transitions. Compatible tracks are matched within ±8% using pitch-preserving time stretching. Incoming beats align at or after your waveform cue. Uncertain grids and large tempo differences use a normal fade. Automatic mixing starts before the detected quiet ending.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 10) });
        panel.Children.Add(new TextBlock { Text = "Beatmatched transition length" });
        var length = new ComboBox { ItemsSource = new[] { 4, 8, 16, 32 }, SelectedItem = _smartDjBeats, Margin = new Thickness(0, 6, 0, 10) };
        length.SelectionChanged += (_, _) => { if (length.SelectedItem is int beats) { _smartDjBeats = beats; SaveMainLayout(); } };
        panel.Children.Add(length);
        panel.Children.Add(new TextBlock { Text = "The outgoing deck is the tempo master in either direction. After the handover, the new deck returns gradually to its saved tempo. Tempo changes are temporary. Analysis runs in the background and is cached. The first transition may use the normal fade while analysis finishes. This is signal-based beat analysis, not a generative AI service.", TextWrapping = TextWrapping.Wrap });
        new Window { Owner = this, Title = "Smart DJ Mix options", Width = 490, SizeToContent = SizeToContent.Height, Content = panel, WindowStartupLocation = WindowStartupLocation.CenterOwner }.Show();
    }
    private Task<BeatGridAnalysis>? EnsureBeatAnalysis(MusicQueueItem? item)
    {
        if (!_smartDjEnabled || item is null || MediaFileClassifier.Classify(item.FilePath) is not (HazzMediaKind.Audio or HazzMediaKind.Mp3Audio)) return null;
        if (_smartAnalyses.TryGetValue(item, out var existing) && existing.Path == item.FilePath) return existing.Task;
        _smartAnalysisCancel ??= CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var token = _smartAnalysisCancel.Token; string path = item.FilePath;
        var task = Task.Run(() => MusicBeatAnalysisService.AnalyzeAsync(path, token), token);
        // Observe failures without interrupting playback; this track falls back to a normal fade.
        _ = task.ContinueWith(t => App.WriteDiagnostic("BEAT ANALYSIS", t.Exception!.GetBaseException().Message), TaskContinuationOptions.OnlyOnFaulted);
        if (_smartAnalyses.Count >= 128)
            foreach (var key in _smartAnalyses.Where(pair => pair.Value.Task.IsCompleted).Take(64).Select(pair => pair.Key).ToArray()) _smartAnalyses.Remove(key);
        _smartAnalyses[item] = (path, task); return task;
    }
    private BeatGridAnalysis? BeatAnalysisFor(MusicQueueItem? item)
    {
        var task = EnsureBeatAnalysis(item);
        return task?.IsCompletedSuccessfully == true ? task.Result : null;
    }
    private void UpdateSmartDjMix(bool force = false)
    {
        UpdateSmartTempoRelease(MusicDeckId.Deck1); UpdateSmartTempoRelease(MusicDeckId.Deck2);
        if (!_smartDjEnabled || (!force && (DateTime.UtcNow - _lastSmartRefresh).TotalSeconds < 1)) return;
        _lastSmartRefresh = DateTime.UtcNow;
        foreach (var deck in new[] { MusicDeckId.Deck1, MusicDeckId.Deck2 })
        { EnsureBeatAnalysis(CurrentMusicItemFor(deck)); EnsureBeatAnalysis(GetScheduledItem(deck)); }
        string Describe(MusicDeckId deck)
        {
            var item = DeckHasLiveTrack(deck) ? CurrentMusicItemFor(deck) : GetScheduledItem(deck);
            var task = EnsureBeatAnalysis(item);
            if (item is null) return "empty";
            if (task is null) return "audio tracks only";
            if (!task.IsCompleted) return "analysing…";
            if (task.IsCanceled) return "analysis cancelled • fade fallback";
            if (task.IsFaulted) return "analysis failed • fade fallback (see log)";
            if (!task.Result.Reliable) return task.Result.Bpm > 0
                ? $"{task.Result.Bpm:0.0} BPM • confidence {task.Result.Confidence:P0} • fade fallback"
                : "no stable beat grid • fade fallback";
            return $"{task.Result.Bpm * (DeckHasLiveTrack(deck) ? MediaFor(deck).Tempo : 1):0.0} BPM";
        }
        SmartDjMixStatus.Text = _crossfadeActive && _runningSmartMix is {} plan ? plan.Description
            : $"SMART DJ • D1 {Describe(MusicDeckId.Deck1)} • D2 {Describe(MusicDeckId.Deck2)} • {_smartDjBeats}-beat mixes";
    }
    private SmartMixPlan? CreateSmartMixPlan(MusicDeckId from, MusicQueueItem incoming, double cue, double incomingTempo)
    {
        if (!_smartDjEnabled || from == MusicDeckId.None || !DeckIsRunning(from)) return null;
        return SmartMixPlanner.Plan(BeatAnalysisFor(CurrentMusicItemFor(from)), BeatAnalysisFor(incoming), MediaFor(from).AudioPosition.TotalSeconds,
            MediaFor(from).Tempo, incomingTempo, cue, CrossfadeSeconds, _smartDjBeats);
    }
    private bool TrySmartAutomaticMix(MusicDeckId from, MusicDeckId to)
    {
        if (!_smartDjEnabled) return false;
        var media = MediaFor(from);
        var incoming = GetScheduledItem(to);
        if (incoming is null) return true;
        var grid = BeatAnalysisFor(CurrentMusicItemFor(from));
        var plan = CreateSmartMixPlan(from, incoming, CueFor(to).StartFor(incoming).TotalSeconds, LoadTempo(incoming.FilePath));
        double duration = media.NaturalDuration.HasTimeSpan ? media.NaturalDuration.TimeSpan.TotalSeconds : grid?.Duration ?? 0;
        if (duration <= 0) return true;
        double start = SmartMixPlanner.AutomaticStart(grid, duration, media.Tempo, plan?.FadeSeconds ?? CrossfadeSeconds);
        if (media.AudioPosition.TotalSeconds >= Math.Max(0, start)) BeginCrossfade(from, to);
        return true;
    }
    private void RememberSmartTempo(MusicDeckId deck, MusicQueueItem item, double original, SmartMixPlan? plan)
    {
        var hold = SmartTempoFor(deck);
        hold.Item = plan?.BeatMatched == true ? item : null;
        hold.Original = original; hold.Applied = plan?.IncomingTempo ?? original; hold.Releasing = false;
    }
    private void ReleaseSmartTempo(MusicDeckId deck)
    {
        var hold = SmartTempoFor(deck);
        if (hold.Item is null || hold.Releasing) return;
        hold.Releasing = true; hold.LastTick = System.Diagnostics.Stopwatch.GetTimestamp(); hold.Return.Start(MediaFor(deck).Tempo, hold.Original);
    }
    private void UpdateSmartTempoRelease(MusicDeckId deck)
    {
        var hold = SmartTempoFor(deck);
        if (hold.Item is null) return;
        var media = MediaFor(deck);
        // A manual tempo change wins over the automatic return.
        if (!ReferenceEquals(hold.Item, CurrentMusicItemFor(deck)) || !DeckHasLiveTrack(deck) || Math.Abs(media.Tempo - hold.Applied) > 0.001)
        { hold.Item = null; return; }
        if (!hold.Releasing) return;
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(hold.LastTick, now); hold.LastTick = now;
        if (IsDeckPaused(deck) || _crossfadeActive) return;
        hold.Applied = hold.Return.Advance(elapsed);
        if (Math.Abs(media.Tempo - hold.Applied) > 0.0001 || hold.Return.Complete) media.Tempo = hold.Applied;
        if (hold.Return.Complete) hold.Item = null;
    }
    private void AlignSmartIncomingBeat()
    {
        if (_runningSmartMix?.BeatMatched != true) return;
        var grid = BeatAnalysisFor(CurrentMusicItemFor(_crossfadeFrom));
        var incomingGrid = BeatAnalysisFor(CurrentMusicItemFor(_crossfadeTo));
        if (grid is null || incomingGrid is null) return;
        var outgoing = MediaFor(_crossfadeFrom); var incoming = MediaFor(_crossfadeTo);
        double phaseOut = SmartMixPlanner.PositiveModulo((outgoing.AudioPosition.TotalSeconds - grid.Offset) * grid.Bpm / 60, 1);
        double phaseIn = SmartMixPlanner.PositiveModulo((incoming.AudioPosition.TotalSeconds - incomingGrid.Offset) / _runningSmartMix.IncomingPeriod, 1);
        double delta = Math.IEEERemainder(phaseOut - phaseIn, 1) * _runningSmartMix.IncomingPeriod;
        // One correction while the incoming gain is zero; never seek during the audible fade.
        if (Math.Abs(delta) > 0.02)
            incoming.Position = TimeSpan.FromSeconds(Math.Max(_runningSmartMix.IncomingStart, incoming.AudioPosition.TotalSeconds + delta));
    }
}

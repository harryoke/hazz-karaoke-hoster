using System.Windows;
using HazzKaraokeHoster.Playback;

namespace HazzKaraokeHoster.App;

public partial class MainWindow
{
    private bool _autoPrepareQueuedStems = true;
    private sealed class QueuedStemPreparation
    {
        public MusicQueueItem? Item;
        public string Path = "";
        public long Block = -1;
        public CancellationTokenSource? Cancel;
        public string Status = "Idle";
    }
    private readonly QueuedStemPreparation _deck1StemPreparation = new(), _deck2StemPreparation = new();
    private void CancelQueuedStemPreparation()
    {
        static void Cancel(QueuedStemPreparation state)
        { state.Cancel?.Cancel(); state.Cancel = null; state.Item = null; state.Status = "Idle"; }
        Cancel(_deck1StemPreparation); Cancel(_deck2StemPreparation);
    }
    private void RefreshQueuedStemPreparation()
    {
        if (PerformanceProfile.Laptop)
        {
            CancelQueuedStemPreparation();
            DjStemAutoStatus.Text = "Laptop mode • use PREPARE NEXT TRACK STEMS when needed";
            return;
        }
        if (!_autoPrepareQueuedStems || !IsDjOnly || !LiveStemWorker.Available || _stemPreparationCts is not null)
        { CancelQueuedStemPreparation(); return; }
        foreach (var deck in new[] { MusicDeckId.Deck1, MusicDeckId.Deck2 })
        {
            var state = deck == MusicDeckId.Deck1 ? _deck1StemPreparation : _deck2StemPreparation;
            var item = GetScheduledItem(deck);
            if (item is not null && MediaFileClassifier.Classify(item.FilePath) is not (HazzMediaKind.Audio or HazzMediaKind.Mp3Audio)) item = null;
            var start = item is null ? TimeSpan.Zero : CueFor(deck).StartFor(item);
            long block = (long)(start.TotalSeconds * LiveStemBlock.Rate) / LiveStemBlock.BlockFrames;
            if (ReferenceEquals(state.Item, item) && state.Path == (item?.FilePath ?? "") && state.Block == block) continue;
            state.Cancel?.Cancel(); state.Cancel = null;
            state.Item = item; state.Path = item?.FilePath ?? ""; state.Block = block;
            state.Status = item is null ? "Idle" : "Preparing";
            if (item is null) continue;
            var cancel = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            state.Cancel = cancel;
            var path = item.FilePath;
            _ = Task.Run(async () =>
            {
                try
                {
                    await LiveStemWorker.PrepareStartAsync(path, start, cancel.Token).ConfigureAwait(false);
                    if (!cancel.IsCancellationRequested) state.Status = "Ready";
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { if (!cancel.IsCancellationRequested) state.Status = "Unavailable"; App.WriteDiagnostic("QUEUED STEMS", ex.ToString()); }
                finally
                {
                    // Clear/dispose on the UI thread: a queue change may still try to cancel it.
                    if (!Dispatcher.HasShutdownStarted)
                        try { await Dispatcher.InvokeAsync(() => { if (ReferenceEquals(state.Cancel, cancel)) state.Cancel = null; }); }
                        catch (OperationCanceledException) { }
                    cancel.Dispose();
                }
            });
        }
        DjStemAutoStatus.Text = $"Queued starts • Deck 1: {_deck1StemPreparation.Status} • Deck 2: {_deck2StemPreparation.Status}";
    }
    private void AutoPrepareStems_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingDjOptions || !_mainLayoutReady || _restoringMainLayout) return;
        _autoPrepareQueuedStems = AutoPrepareStemsCheck.IsChecked == true;
        RefreshQueuedStemPreparation(); SaveMainLayout();
    }
    private Task? _stemWarmTask;
    private CancellationTokenSource? _stemPreparationCts;
    private void WarmSharedStemEngine()
    {
        if (PerformanceProfile.Laptop || !LiveStemWorker.Available || _stemWarmTask is { IsCompleted: false }) return;
        _stemWarmTask = Task.Run(async () =>
        {
            try { await LiveStemWorker.WarmAsync(_lifetime.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { App.WriteDiagnostic("STEMS WARMUP", ex.ToString()); }
        });
    }
    private async void PrepareNextStems_Click(object sender, RoutedEventArgs e)
    {
        if (_stemPreparationCts is not null) { _stemPreparationCts.Cancel(); return; }
        if (!LiveStemWorker.Available) { DjStemPreparationText.Text = "Install the bundled LiveStems folder before preparing tracks."; return; }
        var tracks = new[] { MusicDeckId.Deck1, MusicDeckId.Deck2 }
            .Select(deck => (Item: GetScheduledItem(deck), Start: GetScheduledItem(deck) is {} row ? CueFor(deck).StartFor(row) : TimeSpan.Zero))
            .Where(x => x.Item is not null && MediaFileClassifier.Classify(x.Item.FilePath) is HazzMediaKind.Audio or HazzMediaKind.Mp3Audio).ToArray();
        if (tracks.Length == 0) { DjStemPreparationText.Text = "Queue an audio track on either deck first. Video stems are not supported."; return; }
        CancelQueuedStemPreparation();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _stemPreparationCts = cancel;
        PrepareNextStemsButton.Content = "CANCEL PREPARATION";
        try
        {
            for (int i = 0; i < tracks.Length; i++)
            {
                var (item, start) = tracks[i];
                string title = item!.DisplayTitle;
                int number = i + 1;
                DjStemPreparationText.Text = $"Preparing {number}/{tracks.Length} • {title}";
                var progress = new Progress<TimeSpan>(position =>
                    DjStemPreparationText.Text = $"Preparing {number}/{tracks.Length} • {title} • {FormatClock(position)}" + (item.Duration is {} duration ? $" / {FormatClock(duration)}" : ""));
                await Task.Run(() => LiveStemWorker.PrepareAsync(item.FilePath, start, progress, cancel.Token));
            }
            DjStemPreparationText.Text = "Next tracks prepared from their cue points • stems are reused from the local cache.";
        }
        catch (OperationCanceledException) { DjStemPreparationText.Text = "Preparation cancelled • completed sections remain cached."; }
        catch (Exception ex) { DjStemPreparationText.Text = "Preparation failed: " + ex.Message; App.WriteDiagnostic("STEM PREPARATION", ex.ToString()); }
        finally { _stemPreparationCts = null; PrepareNextStemsButton.Content = "PREPARE NEXT TRACK STEMS"; }
    }
}

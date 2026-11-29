namespace HazzKaraokeHoster.App;

public partial class MainWindow
{
    private readonly MusicDeckCue _deck1Cue = new(), _deck2Cue = new();
    private MusicDeckCue CueFor(MusicDeckId deck) => deck == MusicDeckId.Deck1 ? _deck1Cue : _deck2Cue;
    private bool DeckHasLiveTrack(MusicDeckId deck) => CurrentMusicItemFor(deck)?.IsNowPlaying == true;

    private void UpdateDeckCueDisplay(MusicDeckId deck)
    {
        if (DeckHasLiveTrack(deck) || (_singleDeckMode && deck == MusicDeckId.Deck2)) return;
        var cue = CueFor(deck);
        cue.Select(GetScheduledItem(deck));
        var waveform = WaveformFor(deck);
        if (waveform.FilePath != cue.Item?.FilePath) waveform.FilePath = cue.Item?.FilePath;
        var total = cue.Item?.Duration ?? TimeSpan.Zero;
        waveform.Progress = total > TimeSpan.Zero ? cue.Position.TotalSeconds / total.TotalSeconds : 0;
        var slider = deck == MusicDeckId.Deck1 ? DeckAProgress : DeckBProgress;
        var text = deck == MusicDeckId.Deck1 ? DeckATimeText : DeckBTimeText;
        if (!(deck == MusicDeckId.Deck1 ? _deck1SeekDragging : _deck2SeekDragging))
        {
            slider.Maximum = Math.Max(1, total.TotalSeconds);
            slider.Value = cue.Position.TotalSeconds;
        }
        slider.IsEnabled = total > TimeSpan.Zero;
        UpdateTimeTextOnly(cue.Position, total, text);
        TitleFor(deck).Text = cue.Item is { } item ? $"CUED • {item.DisplayArtist} — {item.DisplayTitle}" : "No queued track";
    }

    private bool TrySeekIdleCue(MusicDeckId deck, double value, bool fraction)
    {
        if (DeckHasLiveTrack(deck)) return false;
        UpdateDeckCueDisplay(deck);
        var cue = CueFor(deck);
        if (cue.Item?.Duration is not TimeSpan duration || duration <= TimeSpan.Zero)
        {
            UpdateMusicAutomationStatus($"{DeckName(deck)} • waiting for queued track duration");
            return true;
        }
        cue.Seek(fraction ? duration.TotalSeconds * value : value);
        UpdateDeckCueDisplay(deck);
        UpdateMusicAutomationStatus($"{DeckName(deck)} cued at {FormatClock(cue.Position)} • Play or Fade Now starts here");
        return true;
    }
}

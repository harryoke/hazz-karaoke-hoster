using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using HazzKaraokeHoster.Playback;

namespace HazzKaraokeHoster.App;

public partial class MainWindow
{
    private Window? _fxFadeWindow;
    private DateTime _lastFxFadeIndicator;
    private void UpdateFxFadeIndicators()
    {
        if ((DateTime.UtcNow - _lastFxFadeIndicator).TotalMilliseconds < 250) return;
        _lastFxFadeIndicator = DateTime.UtcNow;
        bool a = DeckAMedia.FadeFx.ActiveMode != FxFadeMode.None, b = DeckBMedia.FadeFx.ActiveMode != FxFadeMode.None;
        bool mutedA = a && DeckAMedia.FadeFx.Muted, mutedB = b && DeckBMedia.FadeFx.Muted;
        void Update(Button button, bool active, bool muted, bool global = false)
        {
            string label = muted ? global ? "FX FADE MUTED" : "FX MUTED" : active ? "FX FADE ON" : "FX FADE";
            if (!Equals(button.Content, label)) button.Content = label;
            SetButtonActive(button, active);
            if (muted) button.Foreground = Brushes.Gold; else button.ClearValue(Control.ForegroundProperty);
        }
        Update(DeckAFxFadeButton, a, mutedA); Update(DeckBFxFadeButton, b, mutedB); Update(FxFadeButton, a || b, mutedA || mutedB, true);
    }
    private readonly Dictionary<MusicQueueItem, Task<BeatGridAnalysis>> _fxFadeAnalyses = new();
    private (double Bpm, bool Analysed) GetFxFadeTiming(MusicDeckId deck)
    {
        var item = CurrentMusicItemFor(deck);
        if (item is null || !MediaFor(deck).CanUseFxFade) return (120, false);
        var known = BeatAnalysisFor(item);
        if (known?.Reliable == true) return (known.Bpm * MediaFor(deck).Tempo, true);
        if (!_fxFadeAnalyses.TryGetValue(item, out var task))
        {
            if (_fxFadeAnalyses.Count >= 64) foreach (var key in _fxFadeAnalyses.Where(pair => pair.Value.IsCompleted).Take(32).Select(pair => pair.Key).ToArray()) _fxFadeAnalyses.Remove(key);
            string path = item.FilePath; var token = _lifetime.Token;
            task = Task.Run(() => MusicBeatAnalysisService.AnalyzeAsync(path, token), token);
            _ = task.ContinueWith(t => App.WriteDiagnostic("FX FADE BPM", t.Exception!.GetBaseException().Message), TaskContinuationOptions.OnlyOnFaulted);
            _fxFadeAnalyses[item] = task;
        }
        return task.IsCompletedSuccessfully && task.Result.Reliable ? (task.Result.Bpm * MediaFor(deck).Tempo, true) : (120, false);
    }
    private void FxFade_Click(object sender, RoutedEventArgs e)
    {
        if (_fxFadeWindow is not null) { _fxFadeWindow.Activate(); return; }
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = "FX Fade • both music decks", FontWeight = FontWeights.Bold, FontSize = 20 });
        panel.Children.Add(new TextBlock { Text = "Press a pad to apply it; press again or Cancel to restore. Filters and loops stay faded until reset. Backspins return automatically. Loop/spin pads enable after enough audio has played. The track timeline continues underneath; crossfader and volume controls remain independent.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) });
        var a = new FxFadePads("DECK 1", () => DeckAMedia, () => GetFxFadeTiming(MusicDeckId.Deck1));
        var b = new FxFadePads("DECK 2", () => DeckBMedia, () => GetFxFadeTiming(MusicDeckId.Deck2));
        panel.Children.Add(a); panel.Children.Add(b);
        var window = _fxFadeWindow = new Window { Owner = this, Title = "Hazz • FX Fade", Width = 620, MinWidth = 460, FontSize = 12 * _hostTextScale, Background = new SolidColorBrush(Color.FromRgb(15,24,34)), Foreground = Brushes.White, Height = Math.Min(680, SystemParameters.WorkArea.Height - 40),
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var buttons = new Style(typeof(Button));
        buttons.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.DarkSlateGray));
        buttons.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
        buttons.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.SlateGray));
        buttons.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6)));
        buttons.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 30d));
        window.Resources[typeof(Button)] = buttons;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        timer.Tick += (_, _) => { a.Refresh(); b.Refresh(); };
        window.Closed += (_, _) => { timer.Stop(); _fxFadeWindow = null; };
        timer.Start(); window.Show();
    }
}

using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;

namespace HazzKaraokeHoster.App;

public partial class MainWindow
{
    private bool IsDjOnly => _consoleSkin == "DJ";
    private string _djAudienceFolder = string.Empty;
    private bool _djSlideshowEnabled = true;
    private bool _updatingDjOptions;
    private DjDeckControls? _djDeck1Controls, _djDeck2Controls;
    private DateTime _lastDjRefresh;

    private void ApplyDjConsole()
    {
        if (DjDeckControlsHost is null) return;
        if (IsDjOnly)
        {
            WarmSharedStemEngine();
            if (_djDeck1Controls is null)
            {
                _djDeck1Controls = new DjDeckControls("DECK 1 • STEMS + FX", () => DeckAMedia, () => GetFxFadeTiming(MusicDeckId.Deck1));
                _djDeck2Controls = new DjDeckControls("DECK 2 • STEMS + FX", () => DeckBMedia, () => GetFxFadeTiming(MusicDeckId.Deck2));
                DjDeckControlsHost.Children.Add(_djDeck1Controls);
                DjDeckControlsHost.Children.Add(new Separator());
                DjDeckControlsHost.Children.Add(_djDeck2Controls);
            }
            if (!IsMusicSearchMode) { _searchMediaKind = "Music"; UpdateSearchModeUi(); }
            HostModeText.Text = "DJ ONLY • TWO DECK PERFORMANCE";
            MusicDeckAPanel.Visibility = MusicDeckBPanel.Visibility = Visibility.Visible;
            KaraokeFocusSingerHost.Visibility = Visibility.Collapsed;
            MusicAutomationPanel.Visibility = Visibility.Visible;
            RefreshDjControls(force: true);
        }
        else { CancelQueuedStemPreparation(); }
        if (!IsDjOnly) HostModeText.Text = _karaokeOnlyMode ? "KARAOKE ONLY MODE" : _karaokeFocusMode ? "KARAOKE FOCUS + SINGLE MUSIC DECK" : _singleDeckMode ? "KARAOKE + SINGLE MUSIC DECK" : "KARAOKE + MUSIC MODE";
        SearchKaraokeButton.Visibility = IsDjOnly ? Visibility.Collapsed : Visibility.Visible;
        _updatingDjOptions = true;
        DjSlideshowEnabledCheck.IsChecked = _djSlideshowEnabled;
        AutoPrepareStemsCheck.IsChecked = !PerformanceProfile.Laptop && _autoPrepareQueuedStems;
        AutoPrepareStemsCheck.IsEnabled = !PerformanceProfile.Laptop;
        _updatingDjOptions = false;
        DjFolderText.Text = string.IsNullOrWhiteSpace(_djAudienceFolder) ? "No DJ folder selected" : _djAudienceFolder;
        if (_mainLayoutReady && !_restoringMainLayout) ApplyOverlaySettings();
    }
    private void RefreshDjControls(bool force = false)
    {
        if (!IsDjOnly || (!force && (DateTime.UtcNow - _lastDjRefresh).TotalMilliseconds < 250)) return;
        _lastDjRefresh = DateTime.UtcNow;
        _djDeck1Controls?.Refresh(); _djDeck2Controls?.Refresh();
        DjStemEngineText.Text = "STEMS ENGINE • " + LiveStemEngine.Status;
        RefreshQueuedStemPreparation();
    }
    private void DjBypassEffects_Click(object sender, RoutedEventArgs e)
    {
        DeckAMedia.Effects.Enabled = DeckBMedia.Effects.Enabled = false;
        DeckAMedia.FadeFx.Cancel(); DeckBMedia.FadeFx.Cancel();
        RefreshDjControls(force: true);
    }
    private void DjChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose DJ audience images / videos slideshow folder" };
        if (System.IO.Directory.Exists(_djAudienceFolder)) dialog.InitialDirectory = _djAudienceFolder;
        if (dialog.ShowDialog(this) != true) return;
        _djAudienceFolder = dialog.FolderName;
        _djSlideshowEnabled = true;
        ApplyDjConsole();
        if (_mainLayoutReady && !_restoringMainLayout) SaveMainLayout();
    }
    private void DjClearFolder_Click(object sender, RoutedEventArgs e)
    {
        _djAudienceFolder = string.Empty;
        ApplyDjConsole();
        if (_mainLayoutReady && !_restoringMainLayout) SaveMainLayout();
    }
    private void DjSlideshow_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingDjOptions || !_mainLayoutReady || _restoringMainLayout) return;
        _djSlideshowEnabled = DjSlideshowEnabledCheck.IsChecked == true;
        ApplyOverlaySettings(); SaveMainLayout();
    }
}

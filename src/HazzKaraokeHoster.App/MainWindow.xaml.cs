using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HazzKaraokeHoster.Core;
using HazzKaraokeHoster.Core.Interfaces;
using HazzKaraokeHoster.Core.Models;
using HazzKaraokeHoster.Data;
using HazzKaraokeHoster.Playback;
using HazzKaraokeHoster.Playback.Cdg;
using Microsoft.Win32;
using Point = System.Windows.Point;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using DragEventArgs = System.Windows.DragEventArgs;
using ListBox = System.Windows.Controls.ListBox;

namespace HazzKaraokeHoster.App;

public partial class MainWindow : Window
{
    private const string SearchSongBatchDataFormat = "HazzSearchSongBatch";
    private const string SideListQueueBatchDataFormat = "HazzSideListQueueBatch";
    private const double KaraokePlaybackVolume = 0.9;
    private const double KaraokeStopHandoffSeconds = 1.5;
    private readonly HazzDatabase _db = new();
    private readonly ILibraryRepository _library;
    private readonly ILibraryImportService _libraryImporter;
    private readonly LibraryRootRepository _libraryRoots;
    private LibraryAutoWatchService? _libraryAutoWatch;
    private readonly ISingerRepository _singers;
    private readonly IKarmaImportService _karma;
    private readonly IBpmStudioImportService _bpmStudio;
    private readonly IExternalLibraryImportService _externalImporter;
    private readonly IExternalSingerHistoryImportService _externalSingerHistoryImporter;
    private readonly IMusicPlaylistRepository _musicPlaylists;
    private readonly CdgTimingController _cdgTiming = new();
    private RealtimePitchAudioPlayer _pitchAudio = new();
    private readonly ObservableCollection<SingerQueueEntry> _queue = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DispatcherTimer _karaokeVisualTimer = new();
    private DateTime _lastQueueEstimateUpdateUtc;
    private readonly DispatcherTimer _musicAutomationTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly DispatcherTimer _deckLedTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly byte[] _cdgFrameBuffer = new byte[CdgDecoder.Width * CdgDecoder.Height * 4];

    private enum MusicDeckId { None, Deck1, Deck2 }

    private MusicDeckId _activeMusicDeck = MusicDeckId.None;
    private MusicDeckId _crossfadeFrom = MusicDeckId.None;
    private MusicDeckId _crossfadeTo = MusicDeckId.None;
    private MusicDeckId _resumeMusicDeck = MusicDeckId.None;
    private int _resumeMusicIndex = -1;
    private MusicQueueItem? _resumeMusicItem;
    private int _deck1CurrentIndex = -1;
    private int _deck2CurrentIndex = -1;
    private int _deck1NextIndex;
    private int _deck2NextIndex;
    private double _deck1FadeFactor;
    private double _deck2FadeFactor;
    private bool _crossfadeActive;
    private bool _musicFadeOutForKaraoke;
    private bool _musicFadeInResume;
    private double _musicResumeFadeSeconds = 4.0;
    private bool _musicSuspendedForKaraoke;
    private bool _deck1Paused;
    private bool _deck2Paused;
    private TimeSpan _deck1PausedPosition;
    private TimeSpan _deck2PausedPosition;
    private bool _deck1SeekDragging;
    private bool _deck2SeekDragging;
    private bool _quickSearchMusicActive;
    private bool _quickSearchMusicFadeInActive;
    private DateTime _quickSearchMusicTransitionStartedUtc = DateTime.MinValue;
    private double _quickSearchFadeStartDeck1;
    private double _quickSearchFadeStartDeck2;
    private double _quickSearchTargetVolume = 0.85;
    private SongRecord? _quickSearchSong;
    private bool _quickSearchMusicVideo;
    private DateTime _musicTransitionStartedUtc = DateTime.MinValue;
    private double _fadeOutStartDeck1;
    private double _fadeOutStartDeck2;
    private bool _updatingVisualCrossfader;

    private Point _queueDragStart;
    private SingerQueueEntry? _queueDragItem;
    private Point _searchDragStart;
    private SongRecord? _searchDragSong;
    private Point _musicPlaylistDragStart;
    private MusicQueueItem? _musicPlaylistDragItem;
    private ListBox? _musicPlaylistDragSource;
    private MusicQueueItem? _deck1CurrentItem;
    private MusicQueueItem? _deck2CurrentItem;
    private readonly HashSet<string> _musicPlayedThisSession = new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _karaokeStopFadeCts;
    private CancellationTokenSource? _importCts;
    private CancellationTokenSource? _silenceScanCts;
    private string _searchMediaKind = "Karaoke";
    private AudienceWindow? _audience;
    private MusicDeckId _audienceMusicVideoDeck = MusicDeckId.None;
    private MusicArchiveWindow? _musicArchiveWindow;
    private ImportProgressWindow? _bpmImportProgressWindow;
    private LibraryBrowserWindow? _libraryBrowserWindow;
    private IReadOnlyList<DisplayTarget> _displayTargets = Array.Empty<DisplayTarget>();
    private KaraokePackage? _karaokePackage;
    private CdgDecoder? _cdgDecoder;
    private WriteableBitmap? _cdgBitmap;
    private long _lastRenderedCdgVersion = -1;
    private int _keyChange;
    private bool _karaokePlaying;
    private bool _karaokePaused;
    private bool _karaokePresentationActive;
    private bool _karaokeSeekDragging;

    private DateTime _lastPitchSyncUtc = DateTime.MinValue;
    private SingerQueueEntry? _activeSinger;
    private SingerSongEntry? _activeSingerSong;
    private bool _activeSingerSongCheckedOut;
    private SongRecord? _currentKaraokeRecord;
    private DateTime _lastTimelineUiUtc = DateTime.MinValue;
    private double _lastPreviewHeight = 250;
    private double _deckBPlayerHeightBeforeSideList = 205;
    private bool _singleDeckMode;
    private bool _karaokeFocusMode;
    private bool _autoCrossfadeBeforeSingleDeck = true;
    private string _audienceBackgroundFolderPath = string.Empty;
    private string _audienceBackgroundImagePath = string.Empty;
    private string _audienceBezelFolderPath = string.Empty;
    private string _audienceBezelImagePath = string.Empty;
    private string _audienceLogoImagePath = string.Empty;
    private string _audienceNextHeadingColor = "#FFFFD34D";
    private string _audienceNextPositionColor = "#FFFFD34D";
    private string _audienceNextSingerColor = "#FFFFFFFF";
    private string _audienceNextSongColor = "#FFD8E2EF";
    private string _audienceRotationScrollerColor = "#FFFFFFFF";
    private string _secondScrollerColor = "#FFFFD34D";
    private string _audienceVenueScrollerColor = "#FFFFD34D";
    private string _audienceKamikazeColor = "#FFFFD34D";
    private bool _kamikazeBannerRequested;
    private SingerQueueEntry? _kamikazeSinger;
    private SingerSongEntry? _kamikazeAssignedSong;
    private string _kamikazeLastPath = string.Empty;
    private CancellationTokenSource? _kamikazePickCts;
    private bool _kamikazePickInProgress;
    private bool _karaokeOnlyMode;
    private double _fullModeKaraokeDeckHeight = 250;
    private bool _layoutViewportUpdatePending;
    private readonly DispatcherTimer _musicQueueSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly DispatcherTimer _recoveryCheckpointTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private bool _restoringMusicDeckQueues;
    private bool _musicQueueStateDirty;
    private readonly LiveShowStateStore _liveShowStateStore = new();
    private readonly DispatcherTimer _liveShowStateSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(650) };
    private bool _restoringLiveShowState;
    private bool _liveShowStateDirty;
    private DateTimeOffset _showStartedUtc = DateTimeOffset.UtcNow;
    private DateTime _lastLedUpdateUtc = DateTime.UtcNow;
    private double _deckALedX = double.NaN;
    private double _deckBLedX = double.NaN;
    private string _deckALedMessage = string.Empty;
    private string _deckBLedMessage = string.Empty;
    private DateTime _lastLiveTimerErrorUtc = DateTime.MinValue;

    public MainWindow()
    {
        InitializeComponent();
        InitializePerformanceProfile();
        InitializeLocalFileDrops();
        DeckAWaveform.SeekRequested += fraction => SeekMusicDeckFraction(MusicDeckId.Deck1, fraction);
        DeckBWaveform.SeekRequested += fraction => SeekMusicDeckFraction(MusicDeckId.Deck2, fraction);
        SetupMusicContextMenus();
        SizeChanged += (_, _) => ScheduleViewportLayoutClamp();
        _library = new LibraryRepository(_db);
        _libraryImporter = new LibraryImportService(_db);
        _libraryRoots = new LibraryRootRepository(_db);
        _singers = new SingerRepository(_db);
        _karma = new KarmaImportService(_db, _singers);
        _bpmStudio = new BpmStudioImportService(_db);
        _externalImporter = new ExternalLibraryImportService(_db);
        _externalSingerHistoryImporter = new ExternalSingerHistoryImportService(_db);
        _musicPlaylists = new MusicPlaylistRepository(_db);

        QueueList.ItemsSource = _queue;
        foreach (var font in Fonts.SystemFontFamilies.Select(f => f.Source).OrderBy(x => x).Take(500))
        {
            NextFontCombo.Items.Add(font);
            ScrollerFontCombo.Items.Add(font);
            SecondScrollerFontCombo.Items.Add(font);
            KamikazeFontCombo.Items.Add(font);
        }

        NextFontCombo.SelectedItem = NextFontCombo.Items.Cast<object>()
            .FirstOrDefault(x => string.Equals(x?.ToString(), "Segoe UI", StringComparison.OrdinalIgnoreCase))
            ?? NextFontCombo.Items.Cast<object>().FirstOrDefault();
        ScrollerFontCombo.SelectedItem = NextFontCombo.SelectedItem;
        SecondScrollerFontCombo.SelectedItem = NextFontCombo.SelectedItem;
        KamikazeFontCombo.SelectedItem = KamikazeFontCombo.Items.Cast<object>()
            .FirstOrDefault(x => string.Equals(x?.ToString(), "Segoe UI Black", StringComparison.OrdinalIgnoreCase))
            ?? NextFontCombo.SelectedItem;
        UpdateSearchModeUi();

        _cdgTiming.OffsetChanged += (_, value) => Dispatcher.Invoke(() =>
        {
            if (_audience is not null) { _audience.VideoSyncOffsetSeconds = value; _audience.RepositionVideo(KaraokeMedia.Position); }
            CdgSyncText.Text = $"{value:+0.00;-0.00;0.00}s";
            if (_activeSingerSong is not null) _activeSingerSong.CdgSyncSeconds = value;
            MarkLiveShowStateDirty();
            RenderCdgAtCurrentPosition(force: true);
        });

        _karaokeVisualTimer.Tick += (_, _) => RunLiveTimerSafe("KARAOKE VISUAL TIMER", KaraokeVisualTimer_Tick);
        _musicAutomationTimer.Tick += (_, _) => RunLiveTimerSafe("MUSIC AUTOMATION TIMER", MusicAutomationTimer_Tick);
        _deckLedTimer.Tick += (_, _) => RunLiveTimerSafe("DECK LED TIMER", UpdateDeckLedDisplays);
        _musicQueueSaveTimer.Tick += (_, _) =>
        {
            _musicQueueSaveTimer.Stop();
            if (_musicQueueStateDirty) RunLiveTimerSafe("MUSIC QUEUE SAVE", SaveMusicDeckQueuesNow);
        };
        ((INotifyCollectionChanged)DeckAPlaylist.Items).CollectionChanged += (_, _) => MarkMusicDeckQueuesDirty();
        ((INotifyCollectionChanged)DeckBPlaylist.Items).CollectionChanged += (_, _) => MarkMusicDeckQueuesDirty();
        _queue.CollectionChanged += Queue_CollectionChanged;
        _liveShowStateSaveTimer.Tick += (_, _) =>
        {
            _liveShowStateSaveTimer.Stop();
            if (_liveShowStateDirty) RunLiveTimerSafe("SHOW RECOVERY SAVE", () => SaveLiveShowStateNow(cleanShutdown: false));
        };
        _recoveryCheckpointTimer.Tick += (_, _) => RunLiveTimerSafe("SHOW CHECKPOINT", () =>
        {
            SaveMusicDeckQueuesNow();
            SaveLiveShowStateNow(cleanShutdown: false);
        });

        InitializeConfidence();
        QuickMusicMedia.MediaEnded += (_, _) => FinishQuickSearchMusic("Quick music finished • waiting for NEXT KARAOKE SONG or PLAY MUSIC");
        QuickMusicMedia.MediaFailed += (_, e) =>
        {
            BrokenMediaRegistry.Mark(_quickSearchSong?.FilePath, e.ErrorException?.Message ?? "Music playback failed");
            if (_quickSearchMusicFadeInActive)
            {
                SetDeckFadeFactor(MusicDeckId.Deck1, _quickSearchFadeStartDeck1);
                SetDeckFadeFactor(MusicDeckId.Deck2, _quickSearchFadeStartDeck2);
            }
            StopQuickSearchMusic(includeRegularDecks: false, updateStatus: false);
            MessageBox.Show(e.ErrorException?.Message ?? "The selected music file could not be played with the installed Windows codecs.",
                "Quick Music Playback Error", MessageBoxButton.OK, MessageBoxImage.Error);
            UpdateMusicAutomationStatus("Quick music stopped • waiting for NEXT KARAOKE SONG or PLAY MUSIC");
        };

        Closing += MainWindow_Closing;

        KaraokeMedia.MediaOpened += (_, _) => _karaokeOpenedSource = KaraokeMedia.Source;
        KaraokeMedia.MediaEnded += async (_, _) => await RunLiveOperationSafeAsync("KARAOKE COMPLETION", KaraokeCompletedAsync);
        KaraokeMedia.MediaFailed += (_, e) =>
        {
            if (_karaokePreviewActive)
            {
                EndKaraokePreview();
                SearchStatus.Text = "Karaoke preview failed: " + e.ErrorException?.Message;
                return;
            }
            CloseTempoEditor();
            SetKaraokeTempo(1);
            BrokenMediaRegistry.Mark(_karaokePackage?.SourcePath, e.ErrorException?.Message ?? "Karaoke playback failed");
            _pitchAudio.Stop();
            _karaokePlaying = false;
            _karaokeVisualTimer.Stop();
            _karaokePaused = false;
            if (KaraokePauseButton is not null) KaraokePauseButton.Content = "Ⅱ PAUSE";
            _karaokePresentationActive = false;
            _audience?.SetKaraokeActive(false);
            _audience?.ClearKaraokeVisual();
            ClearStartedSingerSongReference();
            MessageBox.Show(e.ErrorException?.Message ?? "The media file could not be played with the installed Windows codecs.",
                "Karaoke Playback Error", MessageBoxButton.OK, MessageBoxImage.Error);
            UpdateAudienceNext();
            ResumeMusicAfterKaraoke();
        };

        Loaded += async (_, _) =>
        {
            RestoreMainLayout();
            InitializeSoundFx();
            FullAudiencePreview.GetAudience = () => EnsureAudienceWindow(show: false);
            RestoreMusicDeckQueues();
            ClampFixedRowsToViewport();
            _lastLedUpdateUtc = DateTime.UtcNow;
            _deckALedX = double.NaN;
            _deckBLedX = double.NaN;
            _musicAutomationTimer.Start();
            _deckLedTimer.Start();
            _recoveryCheckpointTimer.Start();
            UpdateMusicAutomationStatus("Music ready");
            RefreshDisplayTargets();
            UpdatePlayerTimeDisplays(force: true);
            try
            {
                await _library.InitializeAsync(_lifetime.Token);
                if (_sideFolderBrowserVisible) await ReloadSideListVirtualFoldersAsync();
                var databaseBytes = _db.GetStorageSizeBytes();
                if (databaseBytes >= 1024L * 1024 * 1024)
                    App.WriteDiagnostic("DATABASE SIZE", $"Hazz database storage is {databaseBytes / (1024d * 1024 * 1024):0.00} GB. Back up and review repeated imports if growth is unexpected.");
                TryRestoreLiveShowState();
                _showRecoveryReady = _liveShowStateStore.CanSave;
                await RefreshLibraryCountsAsync();
                await RefreshSavedSingerNamesAsync();
                await RefreshLibraryAutoWatchAsync();
                InitializeVenueAutosave();
                UpdateQueueTimeEstimate();
                SearchStatus.Text = "Database ready • library auto-watch ON";
            }
            catch (Exception ex)
            {
                SearchStatus.Text = "Database error: " + ex.Message;
            }
        };

        Closed += (_, _) =>
        {
            SaveMusicDeckQueuesNow();
            SaveLiveShowStateNow(cleanShutdown: true);
            SaveMainLayout();
            _libraryAutoWatch?.Dispose();
            _libraryAutoWatch = null;
            _lifetime.Cancel();
            _searchCts?.Cancel();
            _sideFolderLoadCts?.Cancel();
            _sideFolderLoadCts?.Dispose();
            _importCts?.Cancel();
            _silenceScanCts?.Cancel();
            _karaokeStopFadeCts?.Cancel();
            _karaokeVisualTimer.Stop();
            _musicAutomationTimer.Stop();
            _deckLedTimer.Stop();
            _musicQueueSaveTimer.Stop();
            _liveShowStateSaveTimer.Stop();
            _recoveryCheckpointTimer.Stop();
            DeckAMedia.Stop();
            DeckBMedia.Stop();
            QuickMusicMedia.Stop();
            KaraokeMedia.Stop();
            DeckAMedia.Source = null;
            DeckBMedia.Source = null;
            QuickMusicMedia.Source = null;
            KaraokeMedia.Source = null;
            DeckAMedia.Close();
            DeckBMedia.Close();
            QuickMusicMedia.Close();
            KaraokeMedia.Close();
            DisposeKaraokeAudioInBackground(_pitchAudio);
            _karaokePackage?.Dispose();
            DisposeSoundFx();
            FullAudiencePreview.Dispose();
            _audience?.Close();
            _musicArchiveWindow?.Close();
            _libraryBrowserWindow?.Close();
        };
    }

    private void RunLiveTimerSafe(string category, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var now = DateTime.UtcNow;
            if (now - _lastLiveTimerErrorUtc >= TimeSpan.FromMinutes(1))
            {
                _lastLiveTimerErrorUtc = now;
                App.WriteDiagnostic(category, ex.ToString());
            }
        }
    }

    private async Task RunLiveOperationSafeAsync(string category, Func<Task> operation)
    {
        try
        {
            await operation();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            App.WriteDiagnostic(category, ex.ToString());
            SearchStatus.Text = "Recovered from an operation error; playback remains available.";
        }
    }

    private async void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (_venueCloseReady) return;
        e.Cancel = true;
        if (_venueClosing || _venueDialogOpen) return;
        var result = MessageBox.Show(
            "Close Hazz Karaoke Hoster?\n\nAny karaoke or music playback will stop.",
            "Confirm Hazz Shutdown",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (result != MessageBoxResult.Yes) return;
        _venueClosing = true;
        IsEnabled = false;
        // A save can complete synchronously (especially with no active venue).
        // Always leave the original Closing event before closing or showing an error.
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        try
        {
            await SaveActiveVenueAsync();
            _venueCloseReady = true;
            Close();
        }
        catch (Exception ex)
        {
            _venueCloseReady = false;
            App.WriteDiagnostic("VENUE SHUTDOWN SAVE", ex.ToString());
            MessageBox.Show(this, "Venue saving failed. Hazz has stayed open so you can retry. Your current singers remain in the main database.\n\n" + ex.Message, "Venue Save Failed");
        }
        finally { _venueClosing = false; IsEnabled = true; }
    }

    private async Task RefreshLibraryAutoWatchAsync()
    {
        var roots = await _libraryRoots.GetRootsAsync(_lifetime.Token);
        _libraryAutoWatch ??= new LibraryAutoWatchService(_libraryImporter, _lifetime.Token);
        _libraryAutoWatch.TrackIndexed -= LibraryAutoWatch_TrackIndexed;
        _libraryAutoWatch.Warning -= LibraryAutoWatch_Warning;
        _libraryAutoWatch.TrackIndexed += LibraryAutoWatch_TrackIndexed;
        _libraryAutoWatch.Warning += LibraryAutoWatch_Warning;
        _libraryAutoWatch.Start(roots);
    }

    private void LibraryAutoWatch_TrackIndexed(object? sender, string path)
    {
        _ = Dispatcher.InvokeAsync(async () =>
        {
            SearchStatus.Text = $"Auto-added: {Path.GetFileNameWithoutExtension(path)}";
            try { await RefreshLibraryCountsAsync(); } catch { }
        });
    }

    private void LibraryAutoWatch_Warning(object? sender, string message)
    {
        _ = Dispatcher.InvokeAsync(() =>
        {
            SearchStatus.Text = "Library watcher warning";
            LibraryCountText.ToolTip = message;
        });
    }

    private async Task RefreshLibraryCountsAsync()
    {
        var counts = await _library.GetLibraryCountsAsync(_lifetime.Token);
        LibraryCountText.Text = $"Karaoke {counts.Karaoke:N0} • Music {counts.Music:N0} • Videos {counts.MusicVideo:N0}";
    }

    private CancellationTokenSource? _singerPickerCts;
    private bool _updatingSingerPicker;
    private bool _singerPickerReady;

    private Task RefreshSavedSingerNamesAsync()
    {
        _singerPickerReady = true;
        // Startup/import/add does not enumerate singers. Refresh only an open picker.
        return SingerNameBox.IsDropDownOpen ? SearchSingerPickerAsync(false) : Task.CompletedTask;
    }

    private async void SingerPicker_Opened(object sender, EventArgs e)
    {
        if (_singerPickerReady) await SearchSingerPickerAsync(false);
    }

    private void SingerPicker_Closed(object sender, EventArgs e) => _singerPickerCts?.Cancel();

    private async void SingerPicker_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updatingSingerPicker || !_singerPickerReady || !SingerNameBox.IsDropDownOpen) return;
        // ComboBox selection changes also update Text; do not filter during mouse/keyboard selection.
        if (SingerNameBox.SelectedItem is string selected && selected == SingerNameBox.Text) return;
        await SearchSingerPickerAsync(true);
    }

    private async Task SearchSingerPickerAsync(bool debounce)
    {
        _singerPickerCts?.Cancel();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _singerPickerCts = cts;
        var query = SingerNameBox.Text;
        try
        {
            if (debounce) await Task.Delay(180, cts.Token);
            var saved = await _singers.SearchSingersAsync(query, 100, cts.Token);
            if (cts.IsCancellationRequested || !SingerNameBox.IsDropDownOpen || SingerNameBox.Text != query) return;
            var editor = SingerNameBox.Template.FindName("PART_EditableTextBox", SingerNameBox) as TextBox;
            var caret = editor?.SelectionStart ?? query.Length;
            var selectionLength = editor?.SelectionLength ?? 0;
            _updatingSingerPicker = true;
            try
            {
                SingerNameBox.ItemsSource = saved.Select(x => x.DisplayName).ToList();
                SingerNameBox.Text = query;
                editor?.Select(Math.Min(caret, query.Length), Math.Min(selectionLength, query.Length - Math.Min(caret, query.Length)));
                SingerNameBox.ToolTip = saved.Count == 0 ? "No matching singers. You can still add a new name."
                    : "Up to 100 singers, most recently used first. Type here to search all saved singers.";
            }
            finally { _updatingSingerPicker = false; }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!cts.IsCancellationRequested)
                SingerNameBox.ToolTip = "Singer lookup failed. Close and reopen to retry. " + ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_singerPickerCts, cts)) _singerPickerCts = null;
        }
    }

    private bool _restoringMainLayout;
    private bool _mainLayoutReady;
    private bool _musicQueuesReady;
    private bool _showRecoveryReady;

    private void RestoreMainLayout()
    {
        _restoringMainLayout = true;
        _mainLayoutReady = false;
        try
        {
            RestoreMainLayoutCore();
            _mainLayoutReady = true;
        }
        finally { _restoringMainLayout = false; }
    }

    private void RestoreMainLayoutCore()
    {
        _consoleSkinLayout?.Apply("Classic", false, false);
        _consoleSkinLayout = null;
        // Close editors bound to the previous venue's outline settings.
        // Do not save the old editor over the profile being restored.
        if (_textOutlineWindow != null)
        {
            _restoringOutlineSettings = true;
            try { _textOutlineWindow.Close(); }
            finally { _restoringOutlineSettings = false; }
        }
        var settings = UiLayoutSettingsStore.Load();
        SingerColumnLayout.Apply(QueueList, settings.SingerColumns);
        _kamikazeFolderPath = settings.KamikazeFolderPath ?? string.Empty;
        UpdateKamikazeSourceMenu();
        _audienceTextStrokes = settings.AudienceTextStrokes ?? new();
        ApplyHostTextScale(settings.HostTextScale);
        ApplyAudienceVideoEngine(settings.UseLibVlcAudienceVideo);
        ApplyCdgSmoothing(settings.SmoothCdgPicture);

        ApplyKaraokeMusicAction(settings.KaraokeMusicAction);
        _consoleSkin = ConsoleSkinLayout.Normalize(settings.ConsoleSkin);
        _smartDjEnabled = settings.SmartDjMixEnabled;
        _smartDjBeats = settings.SmartDjMixBeats is 4 or 8 or 16 or 32 ? settings.SmartDjMixBeats : 16;
        _updatingSmartDj = true; SmartDjMixCheck.IsChecked = _smartDjEnabled; _updatingSmartDj = false;
        SmartDjMixStatus.Visibility = _smartDjEnabled ? Visibility.Visible : Visibility.Collapsed;
        _autoPrepareQueuedStems = settings.AutoPrepareQueuedStems;
        _djAudienceFolder = settings.DjAudienceFolderPath ?? string.Empty;
        _djSlideshowEnabled = settings.DjSlideshowEnabled;
        _fairRotation = settings.AutomaticRotation;
        _fairPrimary = settings.RotationPrimary;
        _newcomerPlacement = settings.NewcomerPlacement;
        _newcomerSpacing = settings.NewcomerSpacing;
        _fairSecondary = settings.RotationSecondary;
        _fairAvoidConsecutive = settings.RotationAvoidConsecutive;
        FairRotationMenuItem.IsChecked = _fairRotation;
        DeckAVolume.Value = Math.Clamp(settings.DefaultDeck1Volume, 0, 1);
        DeckBVolume.Value = Math.Clamp(settings.DefaultDeck2Volume, 0, 1);
        AutoCrossfadeCheck.IsChecked = settings.DefaultAutoCrossfade;
        CrossfadeSecondsSlider.Value = Math.Clamp(settings.DefaultCrossfadeSeconds, 0.5, 12);
        _crossfadePreset = CrossfadeCurve.Normalize(settings.CrossfadePreset);
        // Restore against the host monitor work area, not the whole virtual desktop.
        // This prevents a large saved host window from being restored partly off a laptop
        // simply because an audience TV extends the Windows virtual desktop.
        var work = SystemParameters.WorkArea;
        Width = Math.Clamp(settings.WindowWidth, MinWidth, Math.Max(MinWidth, work.Width));
        Height = Math.Clamp(settings.WindowHeight, MinHeight, Math.Max(MinHeight, work.Height));
        Dispatcher.BeginInvoke(() => WindowState = WindowState.Maximized, DispatcherPriority.Loaded);
        _classicLeftWeight = Math.Clamp(settings.LeftColumnWeight, 0.05, 10);
        _classicCenterWeight = Math.Clamp(settings.CenterColumnWeight, 0.05, 10);
        _classicRightWeight = Math.Clamp(settings.RightColumnWeight, 0.05, 10);
        MainLeftColumn.Width = new GridLength(_classicLeftWeight, GridUnitType.Star);
        MainCenterColumn.Width = new GridLength(Math.Clamp(settings.CenterColumnWeight, 0.05, 10), GridUnitType.Star);
        MainRightColumn.Width = new GridLength(Math.Clamp(settings.RightColumnWeight, 0.05, 10), GridUnitType.Star);
        _lastPreviewHeight = 120;
        SetPreviewVisible(settings.PreviewVisible);
        SetKaraokeOnlyMode(settings.KaraokeOnlyMode && !IsDjOnly, stopMusic: false, saveImmediately: false);
        _deckBPlayerHeightBeforeSideList = Math.Max(145, settings.DeckBPlayerHeight);
        _sideFolderBrowserVisible = settings.MusicSideListVirtualFoldersVisible;
        SetSingleDeckMode((settings.SingleDeckMode || settings.KaraokeFocusMode) && !IsDjOnly, stopDeck2: false, saveImmediately: false);
        SetKaraokeFocusMode(settings.KaraokeFocusMode && !IsDjOnly, stopDeck2: false, saveImmediately: false);
        ClampFixedRowsToViewport();
        BackgroundGifSpeedSlider.Value = double.IsFinite(settings.AudienceBackgroundGifSpeed) ? Math.Clamp(settings.AudienceBackgroundGifSpeed, 0.25, 4) : 1;
        SelectComboItemByContent(BackgroundStretchCombo, DisplayBackgroundStretch(settings.AudienceBackgroundStretchMode), "Fit");
        _audienceBackgroundFolderPath = settings.AudienceBackgroundFolderPath ?? string.Empty;
        _audienceBackgroundImagePath = settings.AudienceBackgroundImagePath ?? string.Empty;
        _audienceBezelFolderPath = settings.AudienceBezelFolderPath ?? string.Empty;
        _audienceBezelImagePath = settings.AudienceBezelImagePath ?? string.Empty;
        _audienceLogoImagePath = settings.AudienceLogoImagePath ?? string.Empty;
        AudienceBackgroundEnabledCheck.IsChecked = settings.AudienceBackgroundEnabled && (!string.IsNullOrWhiteSpace(_audienceBackgroundImagePath) || !string.IsNullOrWhiteSpace(_audienceBackgroundFolderPath));
        AudienceBezelEnabledCheck.IsChecked = settings.AudienceBezelEnabled && (!string.IsNullOrWhiteSpace(_audienceBezelImagePath) || !string.IsNullOrWhiteSpace(_audienceBezelFolderPath));
        BezelSlideshowSecondsSlider.Value = double.IsFinite(settings.AudienceBezelSlideshowSeconds) ? Math.Clamp(settings.AudienceBezelSlideshowSeconds, 5, 600) : 30;
        MusicVideoShowLogoCheck.IsChecked = settings.MusicVideoShowLogo;
        MusicVideoShowScrollerCheck.IsChecked = settings.MusicVideoShowScroller;
        MusicVideoShowSingersCheck.IsChecked = settings.MusicVideoShowSingers;
        MusicVideoShowKamikazeCheck.IsChecked = settings.MusicVideoShowKamikaze;
        SelectComboItemByContent(MusicVideoSizingCombo, settings.MusicVideoSizing, "Fit");
        SelectComboItemByContent(MusicVideoTransitionCombo, settings.MusicVideoTransition, "Cut");
        MusicVideoTransitionSecondsSlider.Value = double.IsFinite(settings.MusicVideoTransitionSeconds)
            ? Math.Clamp(settings.MusicVideoTransitionSeconds, 0.1, 5.0) : 0.75;
        AudienceLogoEnabledCheck.IsChecked = settings.AudienceLogoEnabled && !string.IsNullOrWhiteSpace(_audienceLogoImagePath);
        SelectComboItemByContent(LogoPositionCombo, settings.AudienceLogoPosition, "TopRight");
        LogoWidthSlider.Value = Math.Clamp(settings.AudienceLogoWidth, 60, 800);
        _audienceNextHeadingColor = NormalizeColor(settings.AudienceNextHeadingColor, "#FFFFD34D");
        _audienceNextPositionColor = NormalizeColor(settings.AudienceNextPositionColor, "#FFFFD34D");
        _audienceNextSingerColor = NormalizeColor(settings.AudienceNextSingerColor, "#FFFFFFFF");
        _audienceNextSongColor = NormalizeColor(settings.AudienceNextSongColor, "#FFD8E2EF");
        _audienceRotationScrollerColor = NormalizeColor(settings.AudienceRotationScrollerColor, "#FFFFFFFF");
        _audienceVenueScrollerColor = NormalizeColor(settings.AudienceVenueScrollerColor, "#FFFFD34D");

        // Restore the complete singer/audience text setup. Earlier builds only saved
        // colours/artwork, so the venue message and font selections reverted.
        ShowNextSingerCheck.IsChecked = settings.AudienceShowNextSinger;
        ShowNextSongCheck.IsChecked = settings.AudienceShowNextSong;
        ShowSingerPhotosCheck.IsChecked = settings.AudienceShowSingerPhotos;
        SingerPhotoSizeSlider.Value = Math.Clamp(settings.AudienceSingerPhotoSize, 36, 180);
        SelectComboItemByContent(SingerPhotoFitCombo, settings.AudienceSingerPhotoFit, "Fit");
        NextFontCombo.SelectedItem = NextFontCombo.Items.Cast<object>()
            .FirstOrDefault(x => string.Equals(x?.ToString(), settings.AudienceNextSingerFontFamily, StringComparison.OrdinalIgnoreCase))
            ?? NextFontCombo.SelectedItem;
        SelectComboItemByContent(NextSizeCombo, Math.Clamp(settings.AudienceNextSingerFontSize, 32, 192).ToString("0"), "48");
        SelectComboItemByContent(NextHeadingSizeCombo, Math.Clamp(settings.AudienceNextHeadingFontSize, 20, 128).ToString("0"), "36");
        SelectComboItemByContent(PositionCombo, settings.AudienceNextSingerPosition, "BottomCenter");
        _savedAvSync = new(settings.SavedAvSync ?? new(), StringComparer.OrdinalIgnoreCase);
        RestoreCdgPresentation(settings);
        ScrollerRotationCheck.IsChecked = settings.AudienceScrollerRotationEnabled;
        ScrollerMessageCheck.IsChecked = settings.AudienceScrollerMessageEnabled;
        SecondScrollerCheck.IsChecked = settings.AudienceSecondScrollerEnabled;
        SecondScrollerTextBox.Text = settings.AudienceSecondScrollerText ?? "";
        SecondScrollerFontCombo.SelectedItem = SecondScrollerFontCombo.Items.Cast<object>().FirstOrDefault(x => x?.ToString() == settings.AudienceSecondScrollerFontFamily) ?? SecondScrollerFontCombo.SelectedItem;
        SecondScrollerSizeSlider.Value = double.IsFinite(settings.AudienceSecondScrollerFontSize) ? Math.Clamp(settings.AudienceSecondScrollerFontSize, 16, 120) : 30;
        SecondScrollerSpeedSlider.Value = double.IsFinite(settings.AudienceSecondScrollerSpeed) ? Math.Clamp(settings.AudienceSecondScrollerSpeed, 40, 250) : 110;
        SecondScrollerInsetSlider.Value = double.IsFinite(settings.AudienceSecondScrollerInset) ? Math.Clamp(settings.AudienceSecondScrollerInset, 0, 250) : 0;
        _secondScrollerColor = NormalizeColor(settings.AudienceSecondScrollerColor, "#FFFFD34D");
        UpdateAudienceColorButton(SecondScrollerColorButton, _secondScrollerColor);
        SelectComboItemByContent(KaraokeSizingCombo, settings.AudienceKaraokeSizing, "Fit");
        ScrollerCheck.IsChecked = settings.AudienceScrollerEnabled;
        ScrollerTextBox.Text = settings.AudienceScrollerText ?? string.Empty;
        ScrollerFontCombo.SelectedItem = ScrollerFontCombo.Items.Cast<object>()
            .FirstOrDefault(x => string.Equals(x?.ToString(), settings.AudienceScrollerFontFamily, StringComparison.OrdinalIgnoreCase))
            ?? ScrollerFontCombo.SelectedItem;
        ScrollerSizeSlider.Value = double.IsFinite(settings.AudienceScrollerFontSize) ? Math.Clamp(settings.AudienceScrollerFontSize, 16, 120) : 30;
        ScrollerSpeedSlider.Value = Math.Clamp(settings.AudienceScrollerPixelsPerSecond, ScrollerSpeedSlider.Minimum, ScrollerSpeedSlider.Maximum);
        SelectComboItemByContent(ScrollerPositionCombo, settings.AudienceScrollerPosition, "Bottom");
        ScrollerInsetSlider.Value = double.IsFinite(settings.AudienceScrollerEdgeInset) ? Math.Clamp(settings.AudienceScrollerEdgeInset, 0, 250) : 0;

        _audienceKamikazeColor = NormalizeColor(settings.AudienceKamikazeColor, "#FFFFD34D");
        KamikazeTextBox.Text = string.IsNullOrWhiteSpace(settings.AudienceKamikazeText) ? "KAMIKAZE KARAOKE!" : settings.AudienceKamikazeText;
        KamikazeFontCombo.SelectedItem = KamikazeFontCombo.Items.Cast<object>()
            .FirstOrDefault(x => string.Equals(x?.ToString(), settings.AudienceKamikazeFontFamily, StringComparison.OrdinalIgnoreCase))
            ?? KamikazeFontCombo.SelectedItem;
        SelectComboItemByContent(KamikazeSizeCombo, Math.Clamp(settings.AudienceKamikazeFontSize, 48, 128).ToString("0"), "84");
        UpdateAudienceArtworkLabels();
        UpdateAudienceColorButtons();
        ApplyConsoleSkinLayout();
        ApplyOverlaySettings();
    }

    private bool SaveMainLayout()
    {
        if (!_mainLayoutReady || _restoringMainLayout) return false;
        RememberClassicWidths();
        var preservedSettings = UiLayoutSettingsStore.Load();
        var totalWidth = Math.Max(1.0, MainLeftColumn.ActualWidth + MainCenterColumn.ActualWidth + MainRightColumn.ActualWidth);
        return UiLayoutSettingsStore.Save(new UiLayoutSettings
        {
            SingerColumns = SingerColumnLayout.Capture(QueueList),
            AudienceTextStrokes = _audienceTextStrokes,
            HostTextScale = _hostTextScale,
            UseLibVlcAudienceVideo = _useLibVlcAudienceVideo,
            SmoothCdgPicture = _smoothCdgPicture,

            KaraokeMusicAction = _karaokeMusicAction,
            ConsoleSkin = _consoleSkin,
            SmartDjMixEnabled = _smartDjEnabled,
            SmartDjMixBeats = _smartDjBeats,
            AutoPrepareQueuedStems = _autoPrepareQueuedStems,
            DjAudienceFolderPath = _djAudienceFolder,
            DjSlideshowEnabled = _djSlideshowEnabled,
            KamikazeFolderPath = _kamikazeFolderPath,
            AutomaticRotation = _fairRotation,
            RotationPrimary = _fairPrimary,
            NewcomerPlacement = _newcomerPlacement,
            NewcomerSpacing = _newcomerSpacing,
            RotationSecondary = _fairSecondary,
            RotationAvoidConsecutive = _fairAvoidConsecutive,
            DefaultDeck1Volume = DeckAVolume.Value,
            DefaultDeck2Volume = DeckBVolume.Value,
            DefaultAutoCrossfade = AutoCrossfadeCheck.IsChecked == true,
            DefaultCrossfadeSeconds = CrossfadeSecondsSlider.Value,
            CrossfadePreset = _crossfadePreset,
            LeftColumnWeight = _classicLeftWeight,
            CenterColumnWeight = _classicCenterWeight,
            RightColumnWeight = _classicRightWeight,
            DeckAPlayerHeight = Math.Max(145, DeckAPlayerRow.ActualHeight),
            DeckBPlayerHeight = Math.Max(145, _singleDeckMode ? _deckBPlayerHeightBeforeSideList : DeckBPlayerRow.ActualHeight),
            KaraokeDeckHeight = Math.Max(185, _karaokeOnlyMode ? _fullModeKaraokeDeckHeight : KaraokeDeckRow.ActualHeight),
            KaraokePreviewHeight = Math.Max(80, KaraokePreviewPanel.Visibility == Visibility.Visible ? KaraokePreviewRow.ActualHeight : _lastPreviewHeight),
            PreviewVisible = KaraokePreviewPanel.Visibility == Visibility.Visible,
            WindowWidth = Math.Max(MinWidth, WindowState == WindowState.Maximized ? RestoreBounds.Width : ActualWidth),
            WindowHeight = Math.Max(MinHeight, WindowState == WindowState.Maximized ? RestoreBounds.Height : ActualHeight),
            WindowMaximized = WindowState == WindowState.Maximized,
            KaraokeOnlyMode = _karaokeOnlyMode,
            SingleDeckMode = _singleDeckMode,
            KaraokeFocusMode = _karaokeFocusMode,
            MusicSideListVirtualFoldersVisible = _sideFolderBrowserVisible,
            ExtensionData = preservedSettings.ExtensionData,
            AudienceBackgroundEnabled = AudienceBackgroundEnabledCheck.IsChecked == true,
            AudienceBackgroundGifSpeed = BackgroundGifSpeedSlider.Value,
            AudienceBackgroundStretchMode = SelectedBackgroundStretch(),
            AudienceBackgroundFolderPath = _audienceBackgroundFolderPath,
            AudienceBackgroundImagePath = _audienceBackgroundImagePath,
            AudienceBezelEnabled = AudienceBezelEnabledCheck.IsChecked == true,
            AudienceBezelFolderPath = _audienceBezelFolderPath,
            AudienceBezelImagePath = _audienceBezelImagePath,
            AudienceBezelSlideshowSeconds = BezelSlideshowSecondsSlider.Value,
            MusicVideoShowLogo = MusicVideoShowLogoCheck.IsChecked == true,
            MusicVideoShowScroller = MusicVideoShowScrollerCheck.IsChecked == true,
            MusicVideoShowSingers = MusicVideoShowSingersCheck.IsChecked == true,
            MusicVideoShowKamikaze = MusicVideoShowKamikazeCheck.IsChecked == true,
            MusicVideoSizing = (MusicVideoSizingCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Fit",
            MusicVideoTransition = (MusicVideoTransitionCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Cut",
            MusicVideoTransitionSeconds = MusicVideoTransitionSecondsSlider.Value,
            AudienceLogoEnabled = AudienceLogoEnabledCheck.IsChecked == true,
            AudienceLogoImagePath = _audienceLogoImagePath,
            AudienceLogoPosition = (LogoPositionCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "TopRight",
            AudienceLogoWidth = LogoWidthSlider.Value,
            AudienceNextHeadingColor = _audienceNextHeadingColor,
            AudienceNextPositionColor = _audienceNextPositionColor,
            AudienceNextSingerColor = _audienceNextSingerColor,
            AudienceNextSongColor = _audienceNextSongColor,
            AudienceRotationScrollerColor = _audienceRotationScrollerColor,
            AudienceVenueScrollerColor = _audienceVenueScrollerColor,
            AudienceShowNextSinger = ShowNextSingerCheck.IsChecked == true,
            AudienceShowNextSong = ShowNextSongCheck.IsChecked == true,
            AudienceShowSingerPhotos = ShowSingerPhotosCheck.IsChecked == true,
            AudienceSingerPhotoSize = SingerPhotoSizeSlider.Value,
            AudienceSingerPhotoFit = (SingerPhotoFitCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Fit",
            AudienceNextSingerFontFamily = NextFontCombo.SelectedItem?.ToString() ?? "Segoe UI",
            AudienceNextSingerFontSize = double.TryParse((NextSizeCombo.SelectedItem as ComboBoxItem)?.Content?.ToString(), out var nextSize) ? nextSize : 48,
            AudienceNextHeadingFontSize = double.TryParse((NextHeadingSizeCombo.SelectedItem as ComboBoxItem)?.Content?.ToString(), out var headingSize) ? headingSize : 36,
            AudienceNextSingerPosition = (PositionCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "BottomCenter",
            SavedAvSync = new(_savedAvSync, StringComparer.OrdinalIgnoreCase),
            CdgPresentation = _cdgDefaults with { },
            CdgSongPresentation = new(_cdgSongPresentation, StringComparer.OrdinalIgnoreCase),
            AudienceScrollerRotationEnabled = ScrollerRotationCheck.IsChecked == true,
            AudienceScrollerMessageEnabled = ScrollerMessageCheck.IsChecked == true,
            AudienceSecondScrollerEnabled = SecondScrollerCheck.IsChecked == true,
            AudienceSecondScrollerText = SecondScrollerTextBox.Text,
            AudienceSecondScrollerFontFamily = SecondScrollerFontCombo.SelectedItem?.ToString() ?? "Segoe UI",
            AudienceSecondScrollerFontSize = SecondScrollerSizeSlider.Value,
            AudienceSecondScrollerSpeed = SecondScrollerSpeedSlider.Value,
            AudienceSecondScrollerInset = SecondScrollerInsetSlider.Value,
            AudienceSecondScrollerColor = _secondScrollerColor,
            AudienceKaraokeSizing = (KaraokeSizingCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Fit",
            AudienceScrollerEnabled = ScrollerCheck.IsChecked == true,
            AudienceScrollerText = ScrollerTextBox.Text,
            AudienceScrollerFontFamily = ScrollerFontCombo.SelectedItem?.ToString() ?? "Segoe UI",
            AudienceScrollerFontSize = ScrollerSizeSlider.Value,
            AudienceScrollerPixelsPerSecond = ScrollerSpeedSlider.Value,
            AudienceScrollerPosition = (ScrollerPositionCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Bottom",
            AudienceScrollerEdgeInset = ScrollerInsetSlider.Value,
            AudienceKamikazeText = KamikazeTextBox.Text,
            AudienceKamikazeFontFamily = KamikazeFontCombo.SelectedItem?.ToString() ?? "Segoe UI Black",
            AudienceKamikazeFontSize = double.TryParse((KamikazeSizeCombo.SelectedItem as ComboBoxItem)?.Content?.ToString(), out var kamikazeSize) ? kamikazeSize : 84,
            AudienceKamikazeColor = _audienceKamikazeColor
        });
    }

    private void MarkMusicDeckQueuesDirty()
    {
        if (_restoringMusicDeckQueues) return;
        _musicQueueStateDirty = true;
        _musicQueueSaveTimer.Stop();
        _musicQueueSaveTimer.Start();
    }

    private void SaveMusicDeckQueuesNow()
    {
        if (!_musicQueuesReady || _restoringMusicDeckQueues) return;
        _musicQueueSaveTimer.Stop();
        var state = new MusicDeckQueueState
        {
            Deck1 = CaptureUnplayedMusicQueue(DeckAPlaylist, _deck1CurrentItem),
            Deck2 = CaptureUnplayedMusicQueue(DeckBPlaylist, _deck2CurrentItem)
        };
        MusicDeckQueueStateStore.Save(state);
        _musicQueueStateDirty = false;
    }

    private static List<MusicDeckQueueStateItem> CaptureUnplayedMusicQueue(ListBox list, MusicQueueItem? current)
    {
        var rows = new List<MusicDeckQueueStateItem>();
        foreach (var item in list.Items.OfType<MusicQueueItem>())
        {
            // A track that has actually started is consumed from the live queue even
            // if Hazz is closed while it is still playing/crossfading.
            if (current is not null && ReferenceEquals(item, current)) continue;
            rows.Add(new MusicDeckQueueStateItem
            {
                SongId = item.SongId,
                FilePath = item.FilePath,
                Artist = item.Artist,
                Title = item.Title,
                DurationSeconds = item.Duration is TimeSpan d && d > TimeSpan.Zero ? d.TotalSeconds : null
            });
        }
        return rows;
    }

    private void RestoreMusicDeckQueues()
    {
        _musicQueuesReady = false;
        var state = MusicDeckQueueStateStore.Load();
        _restoringMusicDeckQueues = true;
        try
        {
            DeckAPlaylist.Items.Clear();
            DeckBPlaylist.Items.Clear();
            RestoreMusicDeckQueue(DeckAPlaylist, state.Deck1);
            RestoreMusicDeckQueue(DeckBPlaylist, state.Deck2);
            _musicQueuesReady = true;
            RenumberPlaylist(DeckAPlaylist);
            RenumberPlaylist(DeckBPlaylist);
            RecalculateMusicDeckOrder(MusicDeckId.Deck1);
            RecalculateMusicDeckOrder(MusicDeckId.Deck2);
            if (DeckAPlaylist.Items.Count > 0) DeckAPlaylist.SelectedIndex = 0;
            if (DeckBPlaylist.Items.Count > 0) DeckBPlaylist.SelectedIndex = 0;
        }
        finally
        {
            _restoringMusicDeckQueues = false;
            _musicQueueStateDirty = false;
        }

        if (DeckAPlaylist.Items.Count > 0 || DeckBPlaylist.Items.Count > 0)
            UpdateMusicAutomationStatus($"Restored unplayed music queues • D1 {DeckAPlaylist.Items.Count:N0} • D2 {DeckBPlaylist.Items.Count:N0}");
    }

    private void RestoreMusicDeckQueue(ListBox list, IEnumerable<MusicDeckQueueStateItem>? rows)
    {
        if (rows is null) return;
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.FilePath)) continue;
            var item = new MusicQueueItem
            {
                SongId = row.SongId,
                FilePath = row.FilePath,
                Artist = row.Artist ?? string.Empty,
                Title = row.Title ?? string.Empty,
                Duration = row.DurationSeconds is double seconds && seconds > 0
                    ? TimeSpan.FromSeconds(seconds)
                    : null
            };
            list.Items.Add(item);
            _ = RefreshMusicTagsSafeAsync(item);
        }
    }

    private void MainWindow_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        // DisplaySettingsPopup has StaysOpen=True so nested controls such as ComboBox
        // popups and colour/file dialogs cannot accidentally dismiss it. Any click back
        // on the main Hazz window is an intentional click-away and closes the panel.
        if (!DisplaySettingsPopup.IsOpen) return;

        // Be defensive in case WPF routes an input event from the Popup presentation
        // source back to this Window on a particular Windows/theme combination.
        if (e.OriginalSource is DependencyObject source && DisplaySettingsPopup.Child is DependencyObject popupRoot)
        {
            for (DependencyObject? node = source; node is not null; node = GetVisualOrLogicalParent(node))
                if (ReferenceEquals(node, popupRoot)) return;
        }

        DisplaySettingsPopup.IsOpen = false;
        SaveMainLayout();
    }

    private static DependencyObject? GetVisualOrLogicalParent(DependencyObject node)
    {
        try
        {
            var visualParent = VisualTreeHelper.GetParent(node);
            if (visualParent is not null) return visualParent;
        }
        catch
        {
            // Some content elements are not in a VisualTree; fall back to logical parent.
        }
        return LogicalTreeHelper.GetParent(node);
    }

    private void CloseDisplaySettings_Click(object sender, RoutedEventArgs e)
    {
        DisplaySettingsPopup.IsOpen = false;
        SaveMainLayout();
    }

    private void TogglePreview_Click(object sender, RoutedEventArgs e)
    {
        SetPreviewVisible(KaraokePreviewPanel.Visibility != Visibility.Visible);
    }

    private void SetPreviewVisible(bool visible)
    {
        if (visible)
        {
            KaraokePreviewRow.MinHeight = 80;
            KaraokePreviewSplitterRow.Height = _karaokeFocusMode ? new GridLength(0) : new GridLength(8);
            KaraokePreviewRow.Height = _karaokeFocusMode
                ? new GridLength(1, GridUnitType.Star)
                : new GridLength(Math.Clamp(_lastPreviewHeight, 80, 650));
            KaraokePreviewSplitter.Visibility = _karaokeFocusMode ? Visibility.Collapsed : Visibility.Visible;
            KaraokePreviewPanel.Visibility = Visibility.Visible;
            PreviewToggleButton.Content = "HIDE PREVIEW";
        }
        else
        {
            if (KaraokePreviewPanel.Visibility == Visibility.Visible && KaraokePreviewRow.ActualHeight >= 80)
                _lastPreviewHeight = KaraokePreviewRow.ActualHeight;
            KaraokePreviewRow.MinHeight = 0;
            KaraokePreviewRow.Height = new GridLength(0);
            KaraokePreviewSplitterRow.Height = new GridLength(0);
            KaraokePreviewSplitter.Visibility = Visibility.Collapsed;
            KaraokePreviewPanel.Visibility = Visibility.Collapsed;
            PreviewToggleButton.Content = "SHOW PREVIEW";
        }
    }

    private void KaraokeOnlyMode_Click(object sender, RoutedEventArgs e)
    {
        SetKaraokeOnlyMode(KaraokeOnlyModeMenuItem.IsChecked, stopMusic: true, saveImmediately: true);
    }

    private void SingleDeckMode_Click(object sender, RoutedEventArgs e)
    {
        SetSingleDeckMode(SingleDeckModeMenuItem.IsChecked, stopDeck2: true, saveImmediately: true);
    }

    private void SetSingleDeckMode(bool enabled, bool stopDeck2, bool saveImmediately)
    {
        if (enabled && IsDjOnly) _consoleSkin = "Classic";
        if (!enabled && _karaokeFocusMode)
            SetKaraokeFocusMode(false, stopDeck2: false, saveImmediately: false);

        var wasSingleDeck = _singleDeckMode;
        _singleDeckMode = enabled;
        if (SingleDeckModeMenuItem is not null) SingleDeckModeMenuItem.IsChecked = enabled;

        VisualCrossfaderSlider.IsEnabled = !enabled;
        if (enabled)
        {
            _manualCrossfaderPosition = null;
            if (DeckBPlayerRow.ActualHeight >= 145) _deckBPlayerHeightBeforeSideList = DeckBPlayerRow.ActualHeight;
            if (stopDeck2) StopDeckTwoForSideListMode();
            CancelMusicTransitions();
            if (!wasSingleDeck) _autoCrossfadeBeforeSingleDeck = AutoCrossfadeCheck.IsChecked == true;
            AutoCrossfadeCheck.IsChecked = false;
            AutoCrossfadeCheck.IsEnabled = false;
            CrossfadeSecondsSlider.IsEnabled = false;
            FadeNowButton.IsEnabled = false;
            DeckBPlayerControlsPanel.Visibility = Visibility.Collapsed;
            DeckBSideListControlsPanel.Visibility = Visibility.Visible;
            DeckBPlaylistFooter.Visibility = Visibility.Collapsed;
            DeckBPlayerRow.MinHeight = 0;
            DeckBPlayerRow.Height = GridLength.Auto;
            DeckBSplitterRow.Height = new GridLength(0);
            DeckBSplitter.Visibility = Visibility.Collapsed;
            DeckBPlaylistHeading.Text = "MUSIC SIDE LIST";
            DeckBSideAddFilesButton.Visibility = Visibility.Collapsed;
            SearchAddDeck2Button.Content = "ADD TO SIDE LIST";
            DeckBPlaylist.ToolTip = "Holding list: select and drag tracks into Deck 1. Delete or Remove Selected removes them from this list.";
        }
        else
        {
            DeckBPlayerControlsPanel.Visibility = Visibility.Visible;
            DeckBSideListControlsPanel.Visibility = Visibility.Collapsed;
            DeckBPlaylistFooter.Visibility = Visibility.Visible;
            DeckBPlayerRow.MinHeight = 145;
            DeckBPlayerRow.Height = new GridLength(Math.Max(145, _deckBPlayerHeightBeforeSideList));
            DeckBSplitterRow.Height = new GridLength(8);
            DeckBSplitter.Visibility = Visibility.Visible;
            DeckBPlaylistHeading.Text = "DECK 2 PLAYLIST";
            DeckBSideAddFilesButton.Visibility = Visibility.Collapsed;
            SearchAddDeck2Button.Content = "ADD TO DECK 2";
            DeckBPlaylist.ToolTip = "Select one or more tracks. Press Delete or use REMOVE SELECTED to take them out of this deck queue.";
            AutoCrossfadeCheck.IsEnabled = true;
            CrossfadeSecondsSlider.IsEnabled = true;
            FadeNowButton.IsEnabled = true;
            AutoCrossfadeCheck.IsChecked = _autoCrossfadeBeforeSingleDeck;
        }

        UpdateSideListVirtualFolderBrowserVisibility();

        if (!_karaokeOnlyMode)
        {
            HostModeText.Text = enabled ? "KARAOKE + SINGLE MUSIC DECK" : "KARAOKE + MUSIC MODE";
            SearchStatus.Text = enabled ? "Single Deck mode • Deck 2 is a side list" : "Karaoke + Music Mode";
        }
        UpdateVisualCrossfader();
        ApplyConsoleSkinLayout();
        ClampFixedRowsToViewport();
        if (saveImmediately && IsLoaded) SaveMainLayout();
    }

    private void StopDeckTwoForSideListMode()
    {
        StopDeck(MusicDeckId.Deck2);
        SetDeckFadeFactor(MusicDeckId.Deck2, 0.0);
        _deck2CurrentItem = null;
        _deck2CurrentIndex = -1;
        if (_activeMusicDeck == MusicDeckId.Deck2) _activeMusicDeck = MusicDeckId.None;
        if (_resumeMusicDeck == MusicDeckId.Deck2)
        {
            _resumeMusicDeck = MusicDeckId.Deck1;
            _resumeMusicIndex = GetScheduledIndex(MusicDeckId.Deck1);
            _resumeMusicItem = _resumeMusicIndex >= 0
                ? PlaylistFor(MusicDeckId.Deck1).Items[_resumeMusicIndex] as MusicQueueItem
                : null;
        }
        RecalculateMusicDeckOrder(MusicDeckId.Deck2);
    }

    private void KaraokeFocusMode_Click(object sender, RoutedEventArgs e)
    {
        SetKaraokeFocusMode(KaraokeFocusModeMenuItem.IsChecked, stopDeck2: true, saveImmediately: true);
    }

    private void SetKaraokeFocusMode(bool enabled, bool stopDeck2, bool saveImmediately)
    {
        if (enabled && IsDjOnly) _consoleSkin = "Classic";
        if (enabled && _karaokeOnlyMode)
            SetKaraokeOnlyMode(false, stopMusic: false, saveImmediately: false);

        _karaokeFocusMode = enabled;
        if (KaraokeFocusModeMenuItem is not null) KaraokeFocusModeMenuItem.IsChecked = enabled;

        if (enabled)
        {
            SetSingleDeckMode(true, stopDeck2, saveImmediately: false);

            if (SingerListPanel.Parent is Panel currentParent)
                currentParent.Children.Remove(SingerListPanel);
            if (!KaraokeFocusSingerHost.Children.Contains(SingerListPanel))
                KaraokeFocusSingerHost.Children.Add(SingerListPanel);
            Grid.SetRow(SingerListPanel, 0);
            Grid.SetColumn(SingerListPanel, 0);

            SingerListRow.MinHeight = 0;
            SingerListRow.Height = new GridLength(0);
            KaraokeFocusSingerHost.Visibility = Visibility.Visible;
            MusicDeckBPanel.Visibility = Visibility.Collapsed;

            SetPreviewVisible(true);
            HostModeText.Text = "KARAOKE FOCUS + SINGLE MUSIC DECK";
            SearchStatus.Text = "Karaoke Focus • singer list on right • enlarged karaoke preview";
        }
        else
        {
            if (SingerListPanel.Parent is Panel currentParent)
                currentParent.Children.Remove(SingerListPanel);
            if (!SingerListHome.Children.Contains(SingerListPanel))
                SingerListHome.Children.Add(SingerListPanel);
            Grid.SetRow(SingerListPanel, 0);
            Grid.SetColumn(SingerListPanel, 0);

            KaraokeFocusSingerHost.Visibility = Visibility.Collapsed;
            if (!_karaokeOnlyMode) MusicDeckBPanel.Visibility = Visibility.Visible;
            SingerListRow.MinHeight = 105;
            SingerListRow.Height = new GridLength(1, GridUnitType.Star);

            if (KaraokePreviewPanel.Visibility == Visibility.Visible)
            {
                KaraokePreviewSplitterRow.Height = new GridLength(8);
                KaraokePreviewSplitter.Visibility = Visibility.Visible;
                KaraokePreviewRow.Height = new GridLength(Math.Clamp(_lastPreviewHeight, 80, 650));
            }

            if (!_karaokeOnlyMode)
            {
                HostModeText.Text = _singleDeckMode ? "KARAOKE + SINGLE MUSIC DECK" : "KARAOKE + MUSIC MODE";
                SearchStatus.Text = _singleDeckMode ? "Single Deck mode • Deck 2 is a side list" : "Karaoke + Music Mode";
            }
        }

        ClampFixedRowsToViewport();
        if (saveImmediately && IsLoaded) SaveMainLayout();
    }

    private void SetKaraokeOnlyMode(bool enabled, bool stopMusic, bool saveImmediately)
    {
        if (enabled && IsDjOnly) _consoleSkin = "Classic";
        if (enabled && _karaokeFocusMode)
            SetKaraokeFocusMode(false, stopDeck2: false, saveImmediately: false);

        _karaokeOnlyMode = enabled;
        if (KaraokeOnlyModeMenuItem is not null) KaraokeOnlyModeMenuItem.IsChecked = enabled;

        if (enabled)
        {
            if (stopMusic) StopMusicForKaraokeOnlyMode();

            // Keep the music code/data available so the mode is reversible, but remove
            // every music-only control from the live host workspace. The karaoke centre
            // grid spans the whole host area, reclaiming both deck columns.
            MusicDeckAPanel.Visibility = Visibility.Collapsed;
            MusicDeckBPanel.Visibility = Visibility.Collapsed;
            MainLeftSplitter.Visibility = Visibility.Collapsed;
            MainRightSplitter.Visibility = Visibility.Collapsed;
            MusicAutomationPanel.Visibility = Visibility.Collapsed;
            SearchMusicButton.Visibility = Visibility.Collapsed;
            SearchMusicVideoButton.Visibility = Visibility.Collapsed;
            Grid.SetColumn(KaraokeWorkspace, 0);
            Grid.SetColumnSpan(KaraokeWorkspace, 5);

            if (_searchMediaKind is "Music" or "MusicVideo")
            {
                _searchMediaKind = "Karaoke";
                UpdateSearchModeUi();
                _ = RunSearchAsync();
            }

            if (KaraokeDeckRow.ActualHeight >= 185)
                _fullModeKaraokeDeckHeight = KaraokeDeckRow.ActualHeight;
            KaraokeDeckRow.Height = new GridLength(220);
            HostModeText.Text = "KARAOKE ONLY MODE";
            HostModeText.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xD3, 0x4D));
            SearchStatus.Text = "Karaoke Only Mode • music decks hidden";
        }
        else
        {
            MusicDeckAPanel.Visibility = Visibility.Visible;
            MusicDeckBPanel.Visibility = Visibility.Visible;
            MainLeftSplitter.Visibility = Visibility.Visible;
            MainRightSplitter.Visibility = Visibility.Visible;
            MusicAutomationPanel.Visibility = Visibility.Visible;
            SearchMusicButton.Visibility = Visibility.Visible;
            SearchMusicVideoButton.Visibility = Visibility.Visible;
            Grid.SetColumn(KaraokeWorkspace, 2);
            Grid.SetColumnSpan(KaraokeWorkspace, 1);
            KaraokeDeckRow.Height = new GridLength(Math.Clamp(_fullModeKaraokeDeckHeight, 185, 700));
            HostModeText.Text = _singleDeckMode ? "KARAOKE + SINGLE MUSIC DECK" : "KARAOKE + MUSIC MODE";
            HostModeText.Foreground = new SolidColorBrush(Color.FromRgb(0x6E, 0xC1, 0xE4));
            SearchStatus.Text = _singleDeckMode ? "Single Deck mode • Deck 2 is a side list" : "Karaoke + Music Mode";
        }

        ApplyConsoleSkinLayout();
        ClampFixedRowsToViewport();
        if (saveImmediately && IsLoaded) SaveMainLayout();
    }

    private void StopMusicForKaraokeOnlyMode()
    {
        CancelMusicTransitions();
        DeckAMedia.Stop();
        DeckBMedia.Stop();
        if (_deck1CurrentItem is not null) _deck1CurrentItem.IsNowPlaying = false;
        if (_deck2CurrentItem is not null) _deck2CurrentItem.IsNowPlaying = false;
        _deck1CurrentItem = null;
        _deck2CurrentItem = null;
        _deck1CurrentIndex = -1;
        _deck2CurrentIndex = -1;
        _activeMusicDeck = MusicDeckId.None;
        _resumeMusicDeck = MusicDeckId.None;
        _resumeMusicIndex = -1;
        _resumeMusicItem = null;
        _musicSuspendedForKaraoke = false;
        _deck1Paused = false;
        _deck2Paused = false;
        SetDeckFadeFactor(MusicDeckId.Deck1, 0.0);
        SetDeckFadeFactor(MusicDeckId.Deck2, 0.0);
        RecalculateMusicDeckOrder(MusicDeckId.Deck1);
        RecalculateMusicDeckOrder(MusicDeckId.Deck2);
        UpdatePlayerTimeDisplays(force: true);
    }

    private void ScheduleViewportLayoutClamp()
    {
        if (!IsLoaded || _layoutViewportUpdatePending) return;
        _layoutViewportUpdatePending = true;
        Dispatcher.BeginInvoke(() =>
        {
            _layoutViewportUpdatePending = false;
            ClampFixedRowsToViewport();
        }, DispatcherPriority.Background);
    }

    private void ClampFixedRowsToViewport()
    {
        if (HostViewport is null || HostLayout is null) return;
        var width = HostViewport.ActualWidth;
        var height = HostViewport.ActualHeight;
        if (width <= 0 || height <= 0) return;
        var scale = Math.Min(1, Math.Min(width / 1696, height / 1116));
        HostLayout.Width = Math.Max(1680, width / scale - 16);
        HostLayout.Height = Math.Max(1100, height / scale - 16);
        // Auto rows measure the complete controls; the Viewbox fits the whole console.
        // Old saved splitter sizes must not clip transport, key or sync controls at startup.
        DeckAPlayerRow.Height = GridLength.Auto;
        DeckBPlayerRow.Height = GridLength.Auto;
        KaraokeDeckRow.Height = GridLength.Auto;
        if (KaraokePreviewPanel.Visibility == Visibility.Visible)
            KaraokePreviewRow.Height = _karaokeFocusMode
                ? new GridLength(1, GridUnitType.Star)
                : new GridLength(120);
        // Keep settings at the chosen font size; scroll instead of shrinking the panel.
        // WPF limits popups to 75% of the monitor height. Stay below that limit.
        var monitor = System.Windows.Forms.Screen.FromHandle(
            new System.Windows.Interop.WindowInteropHelper(this).Handle);
        var dpi = VisualTreeHelper.GetDpi(this);
        var monitorHeight = monitor.WorkingArea.Height / dpi.DpiScaleY;
        AudienceSettingsPanel.Width = Math.Min(900, Math.Max(100, width - 24));
        AudienceSettingsPanel.MaxHeight = Math.Max(100, Math.Min(height - 40,
            monitorHeight * 0.70));
    }

    private void HostViewport_SizeChanged(object sender, SizeChangedEventArgs e) => ClampFixedRowsToViewport();


    private void DisplaySettingsMenu_Click(object sender, RoutedEventArgs e)
    {
        ClampFixedRowsToViewport();
        DisplaySettingsPopup.IsOpen = true;
    }

    private void ChooseAudienceBackgroundFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Choose slideshow folder (1 minute per image or muted video)" };
        if (dlg.ShowDialog(this) != true) return;
        _audienceBackgroundFolderPath = dlg.FolderName;
        _audienceBackgroundImagePath = string.Empty;
        AudienceBackgroundEnabledCheck.IsChecked = true;
        UpdateAudienceArtworkLabels();
        ApplyOverlaySettings();
        SaveMainLayout();
    }

    private void ChooseAudienceBackground_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Choose singer-view background image or muted looping video",
            Filter = "Images and videos|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.mp4;*.m4v;*.wmv;*.avi;*.mov;*.mkv;*.webm;*.mpg;*.mpeg|All files|*.*",
            CheckFileExists = true
        };
        if (dlg.ShowDialog(this) != true) return;
        _audienceBackgroundFolderPath = string.Empty;
        _audienceBackgroundImagePath = dlg.FileName;
        AudienceBackgroundEnabledCheck.IsChecked = true;
        UpdateAudienceArtworkLabels();
        ApplyOverlaySettings();
    }

    private void ClearAudienceBackground_Click(object sender, RoutedEventArgs e)
    {
        _audienceBackgroundFolderPath = string.Empty;
        _audienceBackgroundImagePath = string.Empty;
        AudienceBackgroundEnabledCheck.IsChecked = false;
        UpdateAudienceArtworkLabels();
        ApplyOverlaySettings();
    }

    private void ChooseAudienceBezelFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Choose transparent PNG bezel slideshow folder" };
        if (dlg.ShowDialog(this) != true) return;
        _audienceBezelFolderPath = dlg.FolderName;
        _audienceBezelImagePath = string.Empty;
        AudienceBezelEnabledCheck.IsChecked = true;
        UpdateAudienceArtworkLabels();
        ApplyOverlaySettings();
        SaveMainLayout();
    }

    private void ChooseAudienceBezel_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Choose transparent PNG audience bezel",
            Filter = "Transparent PNG files|*.png|All files|*.*",
            CheckFileExists = true
        };
        if (dlg.ShowDialog(this) != true) return;
        _audienceBezelFolderPath = string.Empty;
        _audienceBezelImagePath = dlg.FileName;
        AudienceBezelEnabledCheck.IsChecked = true;
        UpdateAudienceArtworkLabels();
        ApplyOverlaySettings();
    }

    private void ClearAudienceBezel_Click(object sender, RoutedEventArgs e)
    {
        _audienceBezelFolderPath = string.Empty;
        _audienceBezelImagePath = string.Empty;
        AudienceBezelEnabledCheck.IsChecked = false;
        UpdateAudienceArtworkLabels();
        ApplyOverlaySettings();
    }

    private void ChooseAudienceLogo_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Choose audience logo",
            Filter = "Image files|*.png;*.jpg;*.jpeg;*.bmp;*.webp|All files|*.*",
            CheckFileExists = true
        };
        if (dlg.ShowDialog(this) != true) return;
        _audienceLogoImagePath = dlg.FileName;
        AudienceLogoEnabledCheck.IsChecked = true;
        UpdateAudienceArtworkLabels();
        ApplyOverlaySettings();
    }

    private void ClearAudienceLogo_Click(object sender, RoutedEventArgs e)
    {
        _audienceLogoImagePath = string.Empty;
        AudienceLogoEnabledCheck.IsChecked = false;
        UpdateAudienceArtworkLabels();
        ApplyOverlaySettings();
    }

    private void UpdateAudienceArtworkLabels()
    {
        if (AudienceBackgroundFileText is not null)
            AudienceBackgroundFileText.Text = !string.IsNullOrWhiteSpace(_audienceBackgroundFolderPath)
                ? $"Slideshow (1 minute): {_audienceBackgroundFolderPath}"
                : string.IsNullOrWhiteSpace(_audienceBackgroundImagePath)
                ? "No background selected"
                : Path.GetFileName(_audienceBackgroundImagePath);
        if (AudienceLogoFileText is not null)
            AudienceLogoFileText.Text = string.IsNullOrWhiteSpace(_audienceLogoImagePath)
                ? "No logo selected"
                : Path.GetFileName(_audienceLogoImagePath);
        if (AudienceBezelFileText is not null)
            AudienceBezelFileText.Text = !string.IsNullOrWhiteSpace(_audienceBezelFolderPath)
                ? $"PNG bezel slideshow ({BezelSlideshowSecondsSlider.Value:0}s): {_audienceBezelFolderPath}"
                : string.IsNullOrWhiteSpace(_audienceBezelImagePath)
                ? "No bezel selected"
                : Path.GetFileName(_audienceBezelImagePath);
        if (LogoWidthText is not null && LogoWidthSlider is not null)
            LogoWidthText.Text = $"{LogoWidthSlider.Value:0}px";
    }

    private void NextHeadingColor_Click(object sender, RoutedEventArgs e)
        => ChooseAudienceColor(ref _audienceNextHeadingColor, NextHeadingColorButton);

    private void NextPositionColor_Click(object sender, RoutedEventArgs e)
        => ChooseAudienceColor(ref _audienceNextPositionColor, NextPositionColorButton);

    private void NextSingerColor_Click(object sender, RoutedEventArgs e)
        => ChooseAudienceColor(ref _audienceNextSingerColor, NextSingerColorButton);

    private void NextSongColor_Click(object sender, RoutedEventArgs e)
        => ChooseAudienceColor(ref _audienceNextSongColor, NextSongColorButton);

    private void RotationScrollerColor_Click(object sender, RoutedEventArgs e)
        => ChooseAudienceColor(ref _audienceRotationScrollerColor, RotationScrollerColorButton);

    private void SecondScrollerColor_Click(object sender, RoutedEventArgs e)
        => ChooseAudienceColor(ref _secondScrollerColor, SecondScrollerColorButton);

    private void VenueScrollerColor_Click(object sender, RoutedEventArgs e)
        => ChooseAudienceColor(ref _audienceVenueScrollerColor, VenueScrollerColorButton);

    private void KamikazeColor_Click(object sender, RoutedEventArgs e)
        => ChooseAudienceColor(ref _audienceKamikazeColor, KamikazeColorButton);

    private void ChooseAudienceColor(ref string target, Button button)
    {
        var initial = ParseWpfColor(target, Colors.White);
        using var dialog = new System.Windows.Forms.ColorDialog
        {
            FullOpen = true,
            AnyColor = true,
            Color = System.Drawing.Color.FromArgb(initial.A, initial.R, initial.G, initial.B)
        };
        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

        var c = dialog.Color;
        target = $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
        UpdateAudienceColorButton(button, target);
        ApplyOverlaySettings();
        UpdateAudienceNext();
    }

    private void UpdateAudienceColorButtons()
    {
        UpdateAudienceColorButton(NextHeadingColorButton, _audienceNextHeadingColor);
        UpdateAudienceColorButton(NextPositionColorButton, _audienceNextPositionColor);
        UpdateAudienceColorButton(NextSingerColorButton, _audienceNextSingerColor);
        UpdateAudienceColorButton(NextSongColorButton, _audienceNextSongColor);
        UpdateAudienceColorButton(RotationScrollerColorButton, _audienceRotationScrollerColor);
        UpdateAudienceColorButton(VenueScrollerColorButton, _audienceVenueScrollerColor);
        UpdateAudienceColorButton(KamikazeColorButton, _audienceKamikazeColor);
    }

    private static void UpdateAudienceColorButton(Button? button, string colour)
    {
        if (button is null) return;
        var c = ParseWpfColor(colour, Colors.White);
        button.Background = new SolidColorBrush(c);
        var luminance = (299 * c.R + 587 * c.G + 114 * c.B) / 1000;
        button.Foreground = luminance >= 145 ? Brushes.Black : Brushes.White;
    }

    private static string NormalizeColor(string? value, string fallback)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(value) && ColorConverter.ConvertFromString(value) is Color)
                return value;
        }
        catch { }
        return fallback;
    }

    private static Color ParseWpfColor(string? value, Color fallback)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(value) && ColorConverter.ConvertFromString(value) is Color c)
                return c;
        }
        catch { }
        return fallback;
    }

    private static void SelectComboItemByContent(ComboBox combo, string? value, string fallback)
    {
        var wanted = string.IsNullOrWhiteSpace(value) ? fallback : value;
        var match = combo.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(x => string.Equals(x.Content?.ToString(), wanted, StringComparison.OrdinalIgnoreCase));
        combo.SelectedItem = match ?? combo.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(x => string.Equals(x.Content?.ToString(), fallback, StringComparison.OrdinalIgnoreCase));
    }

    private void LogoWidthSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        UpdateAudienceArtworkLabels();
        ApplyOverlaySettings();
    }

    private void DisplayTargetsMenu_Opened(object sender, RoutedEventArgs e)
    {
        RefreshDisplayTargets();
        DisplayTargetsMenuItem.Items.Clear();
        if (_displayTargets.Count == 0)
        {
            DisplayTargetsMenuItem.Items.Add(new MenuItem { Header = "No displays detected", IsEnabled = false });
            return;
        }

        foreach (var target in _displayTargets)
        {
            var item = new MenuItem
            {
                Header = target.Label,
                Tag = target.Index,
                IsCheckable = false
            };
            item.Click += DisplayTargetMenu_Click;
            DisplayTargetsMenuItem.Items.Add(item);
        }
    }

    private void DisplayTargetMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item || item.Tag is not int index) return;
        var target = _displayTargets.FirstOrDefault(x => x.Index == index);
        if (target is null) return;
        DisplayCombo.SelectedItem = target;
        EnsureAudienceWindow().SendToDisplay(target, fullScreen: true);
    }

    private void UpdatePlayerTimeDisplays(bool force = false)
    {
        if (!force && WindowState == WindowState.Minimized) return;
        var now = DateTime.UtcNow;
        if (!force && (now - _lastTimelineUiUtc).TotalMilliseconds < 180) return;
        _lastTimelineUiUtc = now;
        UpdateMediaTime(DeckAMedia, DeckATimeText, DeckAProgress, _deck1SeekDragging);
        UpdateMediaTime(DeckBMedia, DeckBTimeText, DeckBProgress, _deck2SeekDragging);
        UpdateWaveformProgress(DeckAMedia, DeckAWaveform);
        UpdateWaveformProgress(DeckBMedia, DeckBWaveform);
        UpdateDeckCueDisplay(MusicDeckId.Deck1);
        UpdateDeckCueDisplay(MusicDeckId.Deck2);

        var karaokeTotal = MediaDuration(KaraokeMedia);
        if (karaokeTotal <= TimeSpan.Zero && _pitchAudio.TotalTime > TimeSpan.Zero) karaokeTotal = _pitchAudio.TotalTime;
        UpdateTimeTextOnly(KaraokeMedia.Position, karaokeTotal, KaraokeTimeText);
        if (!_karaokeSeekDragging)
        {
            KaraokeProgress.Maximum = Math.Max(1.0, karaokeTotal.TotalSeconds);
            KaraokeProgress.Value = karaokeTotal > TimeSpan.Zero
                ? Math.Clamp(KaraokeMedia.Position.TotalSeconds, 0.0, karaokeTotal.TotalSeconds)
                : 0.0;
            KaraokeProgress.IsEnabled = karaokeTotal > TimeSpan.Zero;
        }
        // Queue mutations update immediately; only the running countdown needs polling.
        if (force || (_karaokePlaying && (now - _lastQueueEstimateUpdateUtc).TotalSeconds >= 2))
            UpdateQueueTimeEstimate();
    }

    private static void UpdateMediaTime(MediaElement media, TextBlock text, Slider seek, bool dragging)
    {
        var position = media.Position;
        var total = MediaDuration(media);
        UpdateTimeTextOnly(position, total, text);
        if (dragging) return;
        seek.Maximum = Math.Max(1.0, total.TotalSeconds);
        seek.Value = total > TimeSpan.Zero ? Math.Clamp(position.TotalSeconds, 0.0, total.TotalSeconds) : 0.0;
        seek.IsEnabled = total > TimeSpan.Zero;
    }

    private static TimeSpan MediaDuration(MediaElement media)
        => media.NaturalDuration.HasTimeSpan ? media.NaturalDuration.TimeSpan : TimeSpan.Zero;

    private static void UpdateWaveformProgress(MediaElement media, MusicWaveform waveform)
    {
        var total = MediaDuration(media);
        waveform.Progress = total > TimeSpan.Zero
            ? Math.Clamp(media.Position.TotalSeconds / total.TotalSeconds, 0d, 1d)
            : 0d;
    }

    private static void UpdateTimeText(TimeSpan position, TimeSpan total, TextBlock text, ProgressBar progress)
    {
        UpdateTimeTextOnly(position, total, text);
        progress.Value = total > TimeSpan.Zero ? Math.Clamp(position.TotalSeconds / total.TotalSeconds, 0.0, 1.0) : 0.0;
    }

    private static void UpdateTimeTextOnly(TimeSpan position, TimeSpan total, TextBlock text)
    {
        if (position < TimeSpan.Zero) position = TimeSpan.Zero;
        if (total > TimeSpan.Zero && position > total) position = total;
        var remaining = total > TimeSpan.Zero ? total - position : TimeSpan.Zero;
        text.Text = total > TimeSpan.Zero
            ? $"ELAPSED {FormatPlayerTime(position)}  •  REMAINING {FormatPlayerTime(remaining)}  •  TOTAL {FormatPlayerTime(total)}"
            : $"ELAPSED {FormatPlayerTime(position)}  •  REMAINING --:--  •  TOTAL --:--";
    }

    private TimeSpan KaraokeDuration()
    {
        var total = MediaDuration(KaraokeMedia);
        if (total <= TimeSpan.Zero && _pitchAudio.TotalTime > TimeSpan.Zero) total = _pitchAudio.TotalTime;
        if (total <= TimeSpan.Zero && _activeSingerSong?.DurationSeconds is double queuedSeconds && queuedSeconds > 0)
            total = TimeSpan.FromSeconds(queuedSeconds);
        if (total <= TimeSpan.Zero && _currentKaraokeRecord?.DurationSeconds is double recordSeconds && recordSeconds > 0)
            total = TimeSpan.FromSeconds(recordSeconds);
        return total;
    }

    private void KaraokeSeek_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => _karaokeSeekDragging = true;

    private void KaraokeSeek_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _karaokeSeekDragging = false;
        SeekKaraoke(KaraokeProgress.Value);
    }

    private void KaraokeSeek_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_karaokeSeekDragging) return;
        UpdateTimeTextOnly(TimeSpan.FromSeconds(e.NewValue), KaraokeDuration(), KaraokeTimeText);
    }

    private void KaraokeSeek_KeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right or Key.Home or Key.End or Key.PageUp or Key.PageDown)) return;
        SeekKaraoke(KaraokeProgress.Value);
    }

    private void KaraokeBack5_Click(object sender, RoutedEventArgs e)
        => SeekKaraoke(KaraokeMedia.Position.TotalSeconds - 5);

    private void KaraokeForward5_Click(object sender, RoutedEventArgs e)
        => SeekKaraoke(KaraokeMedia.Position.TotalSeconds + 5);

    private void SeekKaraoke(double seconds)
    {
        if (_karaokePackage is null || KaraokeMedia.Source is null)
        {
            SearchStatus.Text = "Load a karaoke track before seeking.";
            return;
        }

        var total = KaraokeDuration();
        if (total <= TimeSpan.Zero)
        {
            SearchStatus.Text = "Karaoke duration is not available yet.";
            return;
        }

        var target = TimeSpan.FromSeconds(Math.Clamp(seconds, 0.0, total.TotalSeconds));
        KaraokeMedia.Position = target;
        if (_pitchAudio.IsLoaded && !_karaokePreviewActive) _pitchAudio.Position = target;

        RenderCdgAtCurrentPosition(force: true);

        if (_karaokePackage.Kind == KaraokePackageKind.Video && (_karaokePresentationActive || _karaokePreviewActive))
        {
            _audience?.PlayVideo(target);
            if (_karaokePaused || _karaokePreviewPaused || (!_karaokePlaying && !_karaokePreviewActive)) _audience?.PauseVideo();
        }

        UpdatePlayerTimeDisplays(force: true);
        SearchStatus.Text = $"Karaoke positioned at {target:hh\\:mm\\:ss}.";
    }

    private void MusicSeek_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(sender, DeckAProgress)) _deck1SeekDragging = true;
        else if (ReferenceEquals(sender, DeckBProgress)) _deck2SeekDragging = true;
    }

    private void MusicSeek_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Slider slider) return;
        var deck = ReferenceEquals(slider, DeckAProgress) ? MusicDeckId.Deck1 : MusicDeckId.Deck2;
        if (deck == MusicDeckId.Deck1) _deck1SeekDragging = false;
        else _deck2SeekDragging = false;
        SeekMusicDeck(deck, slider.Value);
    }

    private void MusicSeek_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (sender is not Slider slider) return;
        var isDeck1 = ReferenceEquals(slider, DeckAProgress);
        if (!(isDeck1 ? _deck1SeekDragging : _deck2SeekDragging)) return;
        var media = isDeck1 ? DeckAMedia : DeckBMedia;
        var text = isDeck1 ? DeckATimeText : DeckBTimeText;
        UpdateTimeTextOnly(TimeSpan.FromSeconds(slider.Value), MediaDuration(media), text);
    }

    private void MusicSeek_KeyUp(object sender, KeyEventArgs e)
    {
        if (sender is not Slider slider || e.Key is not (Key.Left or Key.Right or Key.Home or Key.End or Key.PageUp or Key.PageDown)) return;
        SeekMusicDeck(ReferenceEquals(slider, DeckAProgress) ? MusicDeckId.Deck1 : MusicDeckId.Deck2, slider.Value);
    }

    private void SeekMusicDeck(MusicDeckId deck, double seconds)
    {
        if (TrySeekIdleCue(deck, seconds, fraction: false)) return;
        var media = MediaFor(deck);
        var total = MediaDuration(media);
        if (CurrentMusicItemFor(deck) is null || total <= TimeSpan.Zero)
        {
            UpdateMusicAutomationStatus($"Load and play a track on {DeckName(deck)} before seeking");
            return;
        }

        var target = TimeSpan.FromSeconds(Math.Clamp(seconds, 0.0, total.TotalSeconds));
        media.Position = target;
        if (IsDeckPaused(deck)) SetPausedPosition(deck, target);
        if (_audienceMusicVideoDeck == deck && CurrentMusicItemFor(deck) is { } videoItem)
            _audience?.ShowMusicVideo(videoItem.FilePath, target, !IsDeckPaused(deck));
        UpdatePlayerTimeDisplays(force: true);
        UpdateMusicAutomationStatus($"{DeckName(deck)} positioned at {target:hh\\:mm\\:ss\\.fff}");
    }

    private void SeekMusicDeckFraction(MusicDeckId deck, double fraction)
    {
        if (TrySeekIdleCue(deck, fraction, fraction: true)) return;
        var media = MediaFor(deck);
        var total = MediaDuration(media);
        if (CurrentMusicItemFor(deck) is null || total <= TimeSpan.Zero)
        {
            UpdateMusicAutomationStatus($"Load and play a track on {DeckName(deck)} before seeking");
            return;
        }

        SeekMusicDeck(deck, total.TotalSeconds * Math.Clamp(fraction, 0d, 1d));
    }

    private static string FormatPlayerTime(TimeSpan value)
    {
        if (value < TimeSpan.Zero) value = TimeSpan.Zero;
        return value.TotalHours >= 1
            ? $"{(int)value.TotalHours:00}:{value.Minutes:00}:{value.Seconds:00}"
            : $"{value.Minutes:00}:{value.Seconds:00}";
    }

    private void SearchKaraokeMode_Click(object sender, RoutedEventArgs e)
    {
        _searchMediaKind = "Karaoke";
        UpdateSearchModeUi();
        _ = RunSearchAsync();
    }

    private void SearchMusicMode_Click(object sender, RoutedEventArgs e)
    {
        _searchMediaKind = "Music";
        UpdateSearchModeUi();
        _ = RunSearchAsync();
    }

    private void SearchMusicVideoMode_Click(object sender, RoutedEventArgs e)
    {
        _searchMediaKind = "MusicVideo";
        UpdateSearchModeUi();
        _ = RunSearchAsync();
    }

    private bool IsMusicSearchMode => _searchMediaKind is "Music" or "MusicVideo";
    private static bool IsMusicDeckMedia(SongRecord song)
        => song.MediaKind is "Music" or "MusicVideo";

    private static LibraryImportMode MusicDeckImportModeForPath(string path)
        => MediaFileClassifier.Classify(path) == HazzMediaKind.Video
            ? LibraryImportMode.MusicVideo
            : LibraryImportMode.Music;

    private void UpdateSearchModeUi()
    {
        if (SearchKaraokeButton is null || SearchMusicButton is null || SearchMusicVideoButton is null) return;
        // Karaoke results leave the singer rotation visible as a drop target. Music
        // results move over the centre so both music playlists remain reachable.
        PositionSkinSearch();
        SetButtonActive(SearchKaraokeButton, _searchMediaKind == "Karaoke");
        SetButtonActive(SearchMusicButton, _searchMediaKind == "Music");
        SetButtonActive(SearchMusicVideoButton, _searchMediaKind == "MusicVideo");
        if (_searchColumnsButton is null)
            SearchDurationColumn.Visibility = _searchMediaKind == "Karaoke" ? Visibility.Visible : Visibility.Collapsed;
        else
            EnsureSearchColumnsForCurrentMode();
        SearchGrid.SelectionMode = IsMusicSearchMode ? DataGridSelectionMode.Extended : DataGridSelectionMode.Single;
        SearchSelectAllButton.Visibility = IsMusicSearchMode ? Visibility.Visible : Visibility.Collapsed;
        SearchResultsTitle.Text = _searchMediaKind == "MusicVideo" ? "MUSIC VIDEO SEARCH RESULTS" : _searchMediaKind.ToUpperInvariant() + " SEARCH RESULTS";
        SearchDragHint.Text = _searchMediaKind == "Karaoke"
            ? "Drag a karaoke result onto a singer. CD+G, ZIP and video karaoke are all treated as KARAOKE."
            : "Shift-click selects a range; Ctrl-click selects individual tracks; Ctrl+A selects every result. Drag or add the selection to a deck.";
    }

    private async void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => await RunSearchAsync();

    private void SearchBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (SearchBox.Text.Trim().Length >= 2 && SearchGrid.ItemsSource is not null)
            SearchResultsOverlay.Visibility = Visibility.Visible;
    }

    private async Task RunSearchAsync()
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var token = _searchCts.Token;
        var kind = _searchMediaKind;
        var text = SearchBox.Text.Trim();
        if (text.Length < 2)
        {
            SearchGrid.ItemsSource = null;
            SearchResultsOverlay.Visibility = Visibility.Collapsed;
            SearchStatus.Text = "Type 2+ characters";
            return;
        }

        try
        {
            await Task.Delay(120, token);

            // The old live search asked SQLite for only 300 rows. A broad maker/disc search
            // could therefore contain valid indexed tracks that were never supplied to the grid;
            // clicking a column merely sorted that incomplete 300-row subset.
            var displayLimit = text.Length >= 4 ? 20000 : text.Length == 3 ? 10000 : 5000;
            var fetchLimit = displayLimit + 1;
            IReadOnlyList<SongRecord> rows = await Task.Run(() => _library.SearchByKindAsync(text, kind, fetchLimit, token), token);
            token.ThrowIfCancellationRequested();

            var capped = rows.Count > displayLimit;
            if (capped) rows = rows.Take(displayLimit).ToArray();

            SearchGrid.ItemsSource = rows;
            ReapplySearchDiscSort();
            SearchResultsOverlay.Visibility = Visibility.Visible;
            SearchStatus.Text = SearchResultStatus(kind, rows.Count, capped);

            if (rows.Count > 0 && SearchDurationColumn.Visibility == Visibility.Visible)
            {
                SearchStatus.Text = SearchResultStatus(kind, rows.Count, capped) + " • reading track lengths…";
                var withDurations = await PopulateSearchDurationsAsync(rows, token);
                token.ThrowIfCancellationRequested();
                SearchGrid.ItemsSource = withDurations;
                ReapplySearchDiscSort();
                SearchStatus.Text = SearchResultStatus(kind, withDurations.Count, capped);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!token.IsCancellationRequested) SearchStatus.Text = "Search error: " + ex.Message; }
    }

    private static string SearchResultStatus(string kind, int count, bool capped)
        => capped
            ? $"Showing first {count:N0} {kind.ToLowerInvariant()} results • refine search to see every match"
            : $"{count:N0} {kind.ToLowerInvariant()} results";

    private void SearchGrid_Sorting(object sender, DataGridSortingEventArgs e)
    {
        var view = System.Windows.Data.CollectionViewSource.GetDefaultView(SearchGrid.ItemsSource);
        if (view is not System.Windows.Data.ListCollectionView listView) return;

        if (!string.Equals(e.Column.Header?.ToString(), "Disc", StringComparison.OrdinalIgnoreCase))
        {
            // Returning to a normal column should restore WPF's built-in property sorting.
            if (listView.CustomSort is SearchDiscNaturalComparer)
                listView.CustomSort = null;
            return;
        }

        e.Handled = true;
        var direction = e.Column.SortDirection == ListSortDirection.Ascending
            ? ListSortDirection.Descending
            : ListSortDirection.Ascending;

        foreach (var column in SearchGrid.Columns)
            column.SortDirection = null;
        e.Column.SortDirection = direction;
        listView.CustomSort = new SearchDiscNaturalComparer(direction == ListSortDirection.Descending);
    }

    private void ReapplySearchDiscSort()
    {
        var discColumn = SearchGrid.Columns.FirstOrDefault(column =>
            string.Equals(column.Header?.ToString(), "Disc", StringComparison.OrdinalIgnoreCase));
        if (discColumn?.SortDirection is not ListSortDirection direction) return;

        var view = System.Windows.Data.CollectionViewSource.GetDefaultView(SearchGrid.ItemsSource);
        if (view is System.Windows.Data.ListCollectionView listView)
            listView.CustomSort = new SearchDiscNaturalComparer(direction == ListSortDirection.Descending);
    }

    private sealed class SearchDiscNaturalComparer : System.Collections.IComparer
    {
        private readonly bool _descending;

        public SearchDiscNaturalComparer(bool descending) => _descending = descending;

        public int Compare(object? x, object? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x is not SongRecord left) return y is SongRecord ? -1 : 0;
            if (y is not SongRecord right) return 1;

            var result = CompareNaturalText(left.DiscId, right.DiscId);
            if (result == 0) result = StringComparer.OrdinalIgnoreCase.Compare(left.Artist, right.Artist);
            if (result == 0) result = StringComparer.OrdinalIgnoreCase.Compare(left.Title, right.Title);
            if (result == 0) result = StringComparer.OrdinalIgnoreCase.Compare(left.FilePath, right.FilePath);
            return _descending ? -result : result;
        }
    }

    private static int CompareNaturalText(string? left, string? right)
    {
        left ??= string.Empty;
        right ??= string.Empty;
        var i = 0;
        var j = 0;

        while (i < left.Length && j < right.Length)
        {
            var leftDigit = char.IsDigit(left[i]);
            var rightDigit = char.IsDigit(right[j]);
            if (leftDigit && rightDigit)
            {
                var leftStart = i;
                var rightStart = j;
                while (i < left.Length && char.IsDigit(left[i])) i++;
                while (j < right.Length && char.IsDigit(right[j])) j++;

                var leftNonZero = leftStart;
                var rightNonZero = rightStart;
                while (leftNonZero < i && left[leftNonZero] == '0') leftNonZero++;
                while (rightNonZero < j && right[rightNonZero] == '0') rightNonZero++;

                var leftDigits = i - leftNonZero;
                var rightDigits = j - rightNonZero;
                if (leftDigits != rightDigits) return leftDigits.CompareTo(rightDigits);

                for (var k = 0; k < leftDigits; k++)
                {
                    var difference = left[leftNonZero + k].CompareTo(right[rightNonZero + k]);
                    if (difference != 0) return difference;
                }

                var leftRunLength = i - leftStart;
                var rightRunLength = j - rightStart;
                if (leftRunLength != rightRunLength) return leftRunLength.CompareTo(rightRunLength);
                continue;
            }

            var lc = char.ToUpperInvariant(left[i]);
            var rc = char.ToUpperInvariant(right[j]);
            if (lc != rc) return lc.CompareTo(rc);
            i++;
            j++;
        }

        return (left.Length - i).CompareTo(right.Length - j);
    }

    private async Task<IReadOnlyList<SongRecord>> PopulateSearchDurationsAsync(IReadOnlyList<SongRecord> rows, CancellationToken token)
    {
        // Cap probing so broad searches stay responsive. Narrow searches such as a song title
        // normally resolve every result. Cached values are returned instantly on later searches.
        const int probeLimit = 80;
        var result = rows.ToArray();
        for (var i = 0; i < result.Length && i < probeLimit; i++)
        {
            token.ThrowIfCancellationRequested();
            if (result[i].DurationSeconds is double known && known > 0) continue;
            var seconds = await MediaDurationProbe.TryReadSecondsAsync(result[i].FilePath, token);
            if (seconds is not double duration || duration <= 0) continue;
            result[i] = result[i] with { DurationSeconds = duration };
            try { await _library.SaveDurationAsync(result[i].Id, duration, token); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { App.WriteDiagnostic("DURATION CACHE", ex.ToString()); }
        }
        return result;
    }

    private async Task<SongRecord> EnsureSongDurationAsync(SongRecord song, CancellationToken token)
    {
        if (song.DurationSeconds is double known && known > 0) return song;
        var seconds = await MediaDurationProbe.TryReadSecondsAsync(song.FilePath, token);
        if (seconds is not double duration || duration <= 0) return song;
        try { await _library.SaveDurationAsync(song.Id, duration, token); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { App.WriteDiagnostic("DURATION CACHE", ex.ToString()); }
        return song with { DurationSeconds = duration };
    }

    private void SearchClose_Click(object sender, RoutedEventArgs e)
    {
        SearchResultsOverlay.Visibility = Visibility.Collapsed;
        Keyboard.ClearFocus();
    }

    private async void SearchGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SearchGrid.SelectedItem is not SongRecord song) return;
        if (IsMusicSearchMode)
        {
            AddSearchSongToMusicDeck(song, DeckAPlaylist);
            SearchStatus.Text = $"Added {song.Title} to Deck 1";
            return;
        }

        if (QueueList.SelectedItem is SingerQueueEntry selectedSinger)
        {
            if (!await AddSongToSingerAsync(selectedSinger, song)) return;
            QueueDragHint.Text = $"Added {song.Title} to {selectedSinger.SingerName}";
            UpdateAudienceNext();
            return;
        }

        var singerName = SingerNameBox.Text.Trim();
        if (singerName.Length > 0)
        {
            var singer = await GetOrCreateQueueSingerAsync(singerName);
            if (!await AddSongToSingerAsync(singer, song)) return;
            QueueList.SelectedItem = singer;
            SingerNameBox.Text = string.Empty;
            UpdateAudienceNext();
            return;
        }

        MessageBox.Show("Select a singer row, type a singer name, or drag this karaoke result directly onto a singer.",
            "Assign Karaoke Song", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void SearchGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _searchDragStart = e.GetPosition(SearchGrid);
        _searchDragSong = FindVisualParent<DataGridRow>(e.OriginalSource as DependencyObject)?.Item as SongRecord;
    }

    private void SearchGrid_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _searchDragSong is null) return;
        var p = e.GetPosition(SearchGrid);
        if (Math.Abs(p.X - _searchDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(p.Y - _searchDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var song = _searchDragSong;
        var data = new DataObject(typeof(SongRecord), song);
        if (IsMusicSearchMode)
        {
            var songs = GetSelectedMusicSearchSongs();
            if (songs.Count > 0) data.SetData(SearchSongBatchDataFormat, songs.ToArray());
        }
        DragDrop.DoDragDrop(SearchGrid, data, DragDropEffects.Copy);
        _searchDragSong = null;
    }

    private void SearchGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || !IsMusicSearchMode) return;
        e.Handled = true;

        if (_quickSearchMusicActive || _quickSearchMusicFadeInActive)
        {
            StopQuickSearchMusic(includeRegularDecks: true, updateStatus: true);
            return;
        }

        if (SearchGrid.SelectedItem is not SongRecord song)
        {
            UpdateMusicAutomationStatus("Select a music search result, then press SPACE");
            return;
        }

        StartQuickSearchMusic(song);
    }

    private void StartQuickSearchMusic(SongRecord song)
    {
        if (!IsMusicDeckMedia(song)) return;
        if (_karaokePresentationActive || _karaokePlaying)
        {
            UpdateMusicAutomationStatus("SPACE quick-play is unavailable while karaoke is playing");
            return;
        }
        if (string.IsNullOrWhiteSpace(song.FilePath) || !File.Exists(song.FilePath))
        {
            BrokenMediaRegistry.Mark(song.FilePath, "File missing or unavailable");
            MessageBox.Show("The indexed file is no longer present:\n" + song.FilePath, "Missing Music File",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var kind = MediaFileClassifier.Classify(song.FilePath);
        if (kind is HazzMediaKind.ZipKaraoke or HazzMediaKind.CdgGraphics or HazzMediaKind.Unknown)
        {
            MessageBox.Show("That search result cannot be quick-played as a music track.", "Music Quick Play",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        CancelMusicTransitions();
        _musicSuspendedForKaraoke = false;
        _resumeMusicDeck = MusicDeckId.None;
        _resumeMusicIndex = -1;
        _resumeMusicItem = null;

        _quickSearchFadeStartDeck1 = _deck1FadeFactor;
        _quickSearchFadeStartDeck2 = _deck2FadeFactor;
        _quickSearchTargetVolume = Math.Clamp(
            _activeMusicDeck == MusicDeckId.Deck1 ? DeckAVolume.Value :
            _activeMusicDeck == MusicDeckId.Deck2 ? DeckBVolume.Value :
            Math.Max(DeckAVolume.Value, DeckBVolume.Value), 0.0, 1.0);
        _quickSearchSong = song;

        QuickMusicMedia.Stop();
        QuickMusicMedia.Source = new Uri(song.FilePath);
        CloseTempoEditor();
        QuickMusicMedia.Tempo = LoadTempo(song.FilePath);
        QuickMusicMedia.Volume = (_quickSearchFadeStartDeck1 > 0.0001 || _quickSearchFadeStartDeck2 > 0.0001) ? 0.0 : _quickSearchTargetVolume;
        QuickMusicMedia.Play();
        _quickSearchMusicActive = true;
        _quickSearchMusicVideo = MediaFileClassifier.Classify(song.FilePath) == HazzMediaKind.Video;
        _audienceMusicVideoDeck = MusicDeckId.None;
        if (_quickSearchMusicVideo)
            _audience?.ShowMusicVideo(song.FilePath, TimeSpan.Zero, playing: true);
        else
            _audience?.ClearMusicVideo();
        MarkMusicTrackPlayedThisSession(song.FilePath);
        _ = RecordQuickSearchMusicPlaySafeAsync(song);

        if (_quickSearchFadeStartDeck1 > 0.0001 || _quickSearchFadeStartDeck2 > 0.0001)
        {
            _quickSearchMusicFadeInActive = true;
            _quickSearchMusicTransitionStartedUtc = DateTime.UtcNow;
            UpdateMusicAutomationStatus($"Fading to quick play • {FormatSongLabel(song)}");
        }
        else
        {
            _quickSearchMusicFadeInActive = false;
            _activeMusicDeck = MusicDeckId.None;
            UpdateMusicAutomationStatus($"Quick play • {FormatSongLabel(song)} • SPACE again to stop");
        }
    }

    private void UpdateQuickSearchMusicFade()
    {
        var progress = Math.Clamp((DateTime.UtcNow - _quickSearchMusicTransitionStartedUtc).TotalSeconds / CrossfadeSeconds, 0.0, 1.0);
        SetDeckFadeFactor(MusicDeckId.Deck1, _quickSearchFadeStartDeck1 * (1.0 - progress));
        SetDeckFadeFactor(MusicDeckId.Deck2, _quickSearchFadeStartDeck2 * (1.0 - progress));
        QuickMusicMedia.Volume = _quickSearchTargetVolume * progress;
        if (progress < 1.0) return;

        ConsumePlayingRegularMusicDecks();
        _quickSearchMusicFadeInActive = false;
        _activeMusicDeck = MusicDeckId.None;
        if (_quickSearchSong is not null)
            UpdateMusicAutomationStatus($"Quick play • {FormatSongLabel(_quickSearchSong)} • SPACE again to stop");
    }

    private void StopQuickSearchMusic(bool includeRegularDecks, bool updateStatus)
    {
        CloseTempoEditor();
        _quickSearchMusicFadeInActive = false;
        _quickSearchMusicActive = false;
        QuickMusicMedia.Stop();
        QuickMusicMedia.Source = null;
        QuickMusicMedia.Volume = 0.0;
        _quickSearchSong = null;
        if (_quickSearchMusicVideo) _audience?.ClearMusicVideo();
        _quickSearchMusicVideo = false;

        if (includeRegularDecks) ConsumePlayingRegularMusicDecks();

        if (updateStatus)
            UpdateMusicAutomationStatus("Music stopped • waiting for NEXT KARAOKE SONG or PLAY MUSIC");
    }

    private void FinishQuickSearchMusic(string status)
    {
        CloseTempoEditor();
        _quickSearchMusicFadeInActive = false;
        _quickSearchMusicActive = false;
        QuickMusicMedia.Stop();
        QuickMusicMedia.Source = null;
        QuickMusicMedia.Volume = 0.0;
        _quickSearchSong = null;
        if (_quickSearchMusicVideo) _audience?.ClearMusicVideo();
        _quickSearchMusicVideo = false;
        ConsumePlayingRegularMusicDecks();
        UpdateMusicAutomationStatus(status);
    }

    private void ConsumePlayingRegularMusicDecks()
    {
        CancelMusicTransitions();
        foreach (var deck in new[] { MusicDeckId.Deck1, MusicDeckId.Deck2 })
        {
            StopDeck(deck);
            if (CurrentMusicItemFor(deck) is not null) RemovePlayedMusicItemFromPlaylist(deck);
            SetDeckFadeFactor(deck, 0.0);
        }
        _activeMusicDeck = MusicDeckId.None;
    }

    private async Task RecordQuickSearchMusicPlaySafeAsync(SongRecord song)
    {
        try
        {
            await Task.Delay(250, _lifetime.Token);
            double? durationSeconds = null;
            if (_quickSearchMusicActive && _quickSearchSong?.Id == song.Id)
            {
                var duration = MediaDuration(QuickMusicMedia);
                if (duration > TimeSpan.Zero) durationSeconds = duration.TotalSeconds;
            }
            await _musicPlaylists.RecordMusicPlayAsync(
                "Search Quick Play", 1, song.Id, song.FilePath, song.Artist, song.Title, DateTimeOffset.Now, durationSeconds, _lifetime.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Dispatcher.Invoke(() => UpdateMusicAutomationStatus("Music history warning: " + ex.Message));
        }
    }

    private static string FormatSongLabel(SongRecord song)
        => string.IsNullOrWhiteSpace(song.Artist) ? song.Title : $"{song.Artist} — {song.Title}";

    private void SearchAddDeck1_Click(object sender, RoutedEventArgs e)
    {
        AddSelectedSearchSongsToMusicDeck(DeckAPlaylist);
    }

    private void SearchAddDeck2_Click(object sender, RoutedEventArgs e)
    {
        AddSelectedSearchSongsToMusicDeck(DeckBPlaylist);
    }

    private void SearchSelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (!IsMusicSearchMode || SearchGrid.Items.Count == 0) return;
        SearchGrid.SelectAll();
        SearchStatus.Text = $"Selected {SearchGrid.SelectedItems.Count:N0} music results";
    }

    private IReadOnlyList<SongRecord> GetSelectedMusicSearchSongs()
    {
        if (!IsMusicSearchMode) return Array.Empty<SongRecord>();
        var selected = SearchGrid.SelectedItems.OfType<SongRecord>()
            .Where(IsMusicDeckMedia)
            .ToHashSet();
        if (selected.Count == 0 && SearchGrid.SelectedItem is SongRecord current &&
            IsMusicDeckMedia(current))
            selected.Add(current);
        return SearchGrid.Items.OfType<SongRecord>().Where(selected.Contains).ToArray();
    }

    private void AddSelectedSearchSongsToMusicDeck(ListBox deck)
    {
        var songs = GetSelectedMusicSearchSongs();
        if (songs.Count == 0)
        {
            SearchStatus.Text = "Select one or more music results first";
            return;
        }

        var added = 0;
        var broken = 0;
        foreach (var song in songs)
        {
            if (!File.Exists(song.FilePath))
            {
                BrokenMediaRegistry.Mark(song.FilePath, "File missing or unavailable");
                broken++;
                continue;
            }
            deck.Items.Add(CreateMusicQueueItem(song));
            added++;
        }

        RenumberPlaylist(deck);
        if (deck.SelectedIndex < 0 && deck.Items.Count > 0) deck.SelectedIndex = 0;
        var deckNumber = ReferenceEquals(deck, DeckBPlaylist) ? 2 : 1;
        var targetName = _singleDeckMode && deckNumber == 2 ? "Side List" : $"Deck {deckNumber}";
        SearchStatus.Text = broken == 0
            ? $"Added {added:N0} track(s) to {targetName}"
            : $"Added {added:N0} track(s) to {targetName}; skipped {broken:N0} missing file(s)";
    }

    private void AddSearchSongToMusicDeck(SongRecord song, ListBox deck)
    {
        if (!IsMusicSearchMode || !IsMusicDeckMedia(song))
        {
            MessageBox.Show("Switch search to MUSIC before adding a result to a music deck.", "Music Search");
            return;
        }
        if (!File.Exists(song.FilePath))
        {
            BrokenMediaRegistry.Mark(song.FilePath, "File missing or unavailable");
            MessageBox.Show("The indexed file is no longer present:\n" + song.FilePath, "Missing Music File");
            return;
        }
        deck.Items.Add(CreateMusicQueueItem(song));
        RenumberPlaylist(deck);
        if (deck.SelectedIndex < 0) deck.SelectedIndex = 0;
    }

    private void Queue_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (SingerQueueEntry singer in e.OldItems) singer.PropertyChanged -= QueueSinger_PropertyChanged;
        if (e.NewItems is not null)
            foreach (SingerQueueEntry singer in e.NewItems) singer.PropertyChanged += QueueSinger_PropertyChanged;
        MarkLiveShowStateDirty();
        UpdateQueueTimeEstimate();
    }

    private void QueueSinger_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        MarkLiveShowStateDirty();
        UpdateQueueTimeEstimate();
    }

    private void MarkLiveShowStateDirty()
    {
        if (_restoringLiveShowState) return;
        _liveShowStateDirty = true;
        _liveShowStateSaveTimer.Stop();
        _liveShowStateSaveTimer.Start();
    }

    private void SaveLiveShowStateNow(bool cleanShutdown)
    {
        if (!_showRecoveryReady) return;
        _liveShowStateSaveTimer.Stop();
        _liveShowStateDirty = false;
        if (_restoringLiveShowState) return;
        if (_queue.Count == 0 && CurrentMusicItemFor(MusicDeckId.Deck1) is null && CurrentMusicItemFor(MusicDeckId.Deck2) is null)
        {
            _liveShowStateStore.Clear();
            return;
        }

        var snapshot = new LiveShowSnapshot
        {
            FairRotation = _fairRotation,
            FairPrimary = _fairPrimary,
            RotationRound = _rotationRound,
            NewcomerPlacement = _newcomerPlacement,
            NewcomerSpacing = _newcomerSpacing,
            FairSecondary = _fairSecondary,
            FairAvoidConsecutive = _fairAvoidConsecutive,
            FairSequence = _fairSequence,
            FairTurns = new Dictionary<string, FairTurnRecord>(_fairTurns),
            MusicDecks = CaptureMusicRecovery(),
            ShowStartedUtc = _showStartedUtc,
            SavedUtc = DateTimeOffset.UtcNow,
            CleanShutdown = cleanShutdown,
            SelectedSingerQueueId = (QueueList.SelectedItem as SingerQueueEntry)?.Id,
            Singers = _queue.Select(singer => new LiveShowSingerSnapshot
            {
                QueueId = singer.Id,
                SingerId = singer.SingerId,
                SingerName = singer.SingerName,
                IsHeld = singer.IsHeld,
                Songs = singer.Songs.Select(song => new LiveShowSongSnapshot
                {
                    QueueSongId = song.Id,
                    SongId = song.SongId,
                    SongTitle = song.SongTitle,
                    Artist = song.Artist,
                    FilePath = song.FilePath,
                    DurationSeconds = song.DurationSeconds,
                    KeyChange = song.KeyChange,
                    CdgSyncSeconds = song.CdgSyncSeconds
                }).ToList()
            }).ToList()
        };
        _liveShowStateStore.Save(snapshot);
    }

    private void TryRestoreLiveShowState()
    {
        var snapshot = _liveShowStateStore.Load();
        if (snapshot is null || (snapshot.Singers.Count == 0 && snapshot.MusicDecks.Count == 0))
        {
            _showStartedUtc = DateTimeOffset.UtcNow;
            return;
        }

        var age = DateTimeOffset.UtcNow - snapshot.SavedUtc;
        var ageText = age.TotalHours >= 24
            ? $"{Math.Max(1, (int)Math.Round(age.TotalDays))} day(s) ago"
            : age.TotalHours >= 1
                ? $"{Math.Max(1, (int)Math.Round(age.TotalHours))} hour(s) ago"
                : $"{Math.Max(1, (int)Math.Round(age.TotalMinutes))} minute(s) ago";
        var heading = snapshot.CleanShutdown
            ? "Hazz has an unfinished singer rotation from the previous session."
            : "Hazz detected an interrupted show and has a recovery snapshot.";
        var result = MessageBox.Show(this,
            $"{heading}\n\nSaved {ageText}.\nSingers: {snapshot.Singers.Count:N0}\n\nRestore the singer rotation and every queued singer song?\n\nDeck 1 and Deck 2 remaining music queues are restored automatically as well.",
            "Restore Last Show", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result != MessageBoxResult.Yes)
        {
            _liveShowStateStore.Clear();
            _showStartedUtc = DateTimeOffset.UtcNow;
            return;
        }

        _restoringLiveShowState = true;
        try
        {
            _fairRotation = snapshot.FairRotation;
            _fairPrimary = snapshot.FairPrimary;
            _rotationRound = snapshot.RotationRound ?? new();
            _newcomerPlacement = snapshot.NewcomerPlacement;
            _newcomerSpacing = snapshot.NewcomerSpacing;
            _fairSecondary = snapshot.FairSecondary;
            _fairAvoidConsecutive = snapshot.FairAvoidConsecutive;
            FairRotationMenuItem.IsChecked = _fairRotation;
            _fairSequence = snapshot.FairSequence;
            _fairTurns = snapshot.FairTurns ?? new();
            _queue.Clear();
            foreach (var savedSinger in snapshot.Singers)
            {
                if (string.IsNullOrWhiteSpace(savedSinger.SingerName)) continue;
                var singer = new SingerQueueEntry
                {
                    Id = savedSinger.QueueId == Guid.Empty ? Guid.NewGuid() : savedSinger.QueueId,
                    SingerId = savedSinger.SingerId,
                    SingerName = savedSinger.SingerName,
                    IsHeld = savedSinger.IsHeld
                };
                foreach (var savedSong in savedSinger.Songs)
                {
                    singer.Songs.Add(new SingerSongEntry
                    {
                        Id = savedSong.QueueSongId == Guid.Empty ? Guid.NewGuid() : savedSong.QueueSongId,
                        SongId = savedSong.SongId,
                        SongTitle = savedSong.SongTitle,
                        Artist = savedSong.Artist,
                        FilePath = savedSong.FilePath,
                        DurationSeconds = savedSong.DurationSeconds,
                        KeyChange = savedSong.KeyChange,
                        CdgSyncSeconds = savedSong.CdgSyncSeconds
                    });
                }
                _queue.Add(singer);
            }
            RestoreCurrentMusic(snapshot.MusicDecks);
            _showStartedUtc = snapshot.ShowStartedUtc == default ? DateTimeOffset.UtcNow : snapshot.ShowStartedUtc;
            var selected = snapshot.SelectedSingerQueueId is Guid selectedId
                ? _queue.FirstOrDefault(x => x.Id == selectedId)
                : null;
            QueueList.SelectedItem = selected ?? _queue.FirstOrDefault(x => !x.IsHeld) ?? _queue.FirstOrDefault();
            if (QueueList.SelectedItem is not null) QueueList.ScrollIntoView(QueueList.SelectedItem);
            QueueList.Items.Refresh();
            QueueDragHint.Text = $"Recovered {_queue.Count:N0} singer(s) from the last show";
        }
        finally
        {
            _restoringLiveShowState = false;
        }
        UpdateAudienceNext();
        _ = HydrateQueueDurationsAsync();
        MarkLiveShowStateDirty(); // Marks this running session as not-clean until Hazz closes normally.
    }

    private bool _addingSinger;
    private async void SingerEntry_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = true;
        if (e.IsRepeat || _addingSinger) return;
        SingerNameBox.IsDropDownOpen = false;
        await AddSingerAsync();
    }

    private async void AddSinger_Click(object sender, RoutedEventArgs e) => await AddSingerAsync();

    private async Task AddSingerAsync()
    {
        if (_addingSinger) return;
        var singerName = SingerNameBox.Text.Trim();

        if (singerName.Length == 0)
        {
            QueueDragHint.Text = "Enter a singer name, then press ADD SINGER";
            SingerNameBox.Focus();
            return;
        }

        _addingSinger = true;
        try
        {
            var singer = await GetOrCreateQueueSingerAsync(singerName);
            SingerNameBox.Text = string.Empty;
            QueueList.SelectedItem = singer;
            QueueList.ScrollIntoView(singer);
            QueueDragHint.Text = $"Added {singer.SingerName} to the singers list";
            await RefreshSavedSingerNamesAsync();
            UpdateAudienceNext();
            MarkLiveShowStateDirty();
            SingerNameBox.Focus();
        }
        catch (Exception ex)
        {
            QueueDragHint.Text = "Singer could not be added";
            MessageBox.Show(this, $"Hazz could not add {singerName}.\n\n{ex.Message}",
                "Add Singer", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { _addingSinger = false; }
    }

    private async Task<SingerQueueEntry> GetOrCreateQueueSingerAsync(string singerName)
    {
        singerName = singerName.Trim();
        var existing = _queue.FirstOrDefault(x => string.Equals(x.SingerName, singerName, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return existing;
        var id = await _singers.UpsertSingerAsync(singerName, cancellationToken: _lifetime.Token);
        var singer = new SingerQueueEntry { SingerId = id, SingerName = singerName };
        _queue.Add(singer);
        return singer;
    }

    private async Task<bool> AddSongToSingerAsync(SingerQueueEntry singer, SongRecord song, bool warnAboutDuplicate = true)
    {
        if (!await EnsureIndexedSongAvailableAsync(song)) return false;
        if (warnAboutDuplicate && !await ConfirmDuplicateRequestAsync(singer, song.Id, song.Artist, song.Title)) return false;
        song = await EnsureSongDurationAsync(song, _lifetime.Token);
        singer.Songs.Add(new SingerSongEntry
        {
            SongId = song.Id,
            SongTitle = song.Title,
            Artist = song.Artist,
            FilePath = song.FilePath,
            DurationSeconds = song.DurationSeconds,
            KeyChange = song.PreferredKey,
            CdgSyncSeconds = song.CdgSyncSeconds
        });
        MarkLiveShowStateDirty();
        return true;
    }

    private async Task<bool> ConfirmDuplicateRequestAsync(SingerQueueEntry targetSinger, long? songId, string artist, string title)
    {
        try
        {
            var recent = await _singers.FindRecentPerformanceAsync(songId, artist, title, _showStartedUtc, _lifetime.Token);
            if (recent is null) return true;

            var elapsed = DateTimeOffset.UtcNow - recent.SungAt.ToUniversalTime();
            var ago = elapsed.TotalHours >= 1
                ? $"{Math.Max(1, (int)Math.Round(elapsed.TotalHours))} hour(s) ago"
                : $"{Math.Max(1, (int)Math.Round(elapsed.TotalMinutes))} minute(s) ago";
            var sameSinger = targetSinger.SingerId is long targetId && targetId == recent.SingerId;
            var message = sameSinger
                ? $"{targetSinger.SingerName} already sang '{title}' {ago} during this show.\n\nQueue the same song again?"
                : $"'{title}' was already sung by {recent.SingerName} {ago} during this show.\n\nQueue it for {targetSinger.SingerName} anyway?";
            return MessageBox.Show(this, message, "Duplicate Karaoke Request", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            App.WriteDiagnostic("DUPLICATE REQUEST CHECK", ex.ToString());
            // A duplicate-warning lookup must never prevent the host from queueing a song.
            return true;
        }
    }

    private void QueueUp_Click(object sender, RoutedEventArgs e)
    {
        var i = QueueList.SelectedIndex;
        if (i > 0) { _queue.Move(i, i - 1); QueueList.SelectedIndex = i - 1; UpdateAudienceNext(); }
    }

    private void QueueDown_Click(object sender, RoutedEventArgs e)
    {
        var i = QueueList.SelectedIndex;
        if (i >= 0 && i < _queue.Count - 1) { _queue.Move(i, i + 1); QueueList.SelectedIndex = i + 1; UpdateAudienceNext(); }
    }

    private void QueueRemove_Click(object sender, RoutedEventArgs e) => SingerMenuRemove_Click(sender, e);

    private void SetNext_Click(object sender, RoutedEventArgs e)
    {
        if (QueueList.SelectedItem is not SingerQueueEntry singer) return;
        singer.IsHeld = false;
        var i = _queue.IndexOf(singer);
        if (i > 0) _queue.Move(i, 0);
        QueueList.SelectedItem = singer;
        UpdateAudienceNext();
    }

    private void QueueList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (QueueList.SelectedItem is SingerQueueEntry singer) OpenSingerSongsWindow(singer);
    }

    private void OpenSingerSongsWindow(SingerQueueEntry singer)
    {
        var existing = Application.Current.Windows.OfType<SingerSongsWindow>().FirstOrDefault(w => ReferenceEquals(w.Singer, singer));
        if (existing is not null) { existing.Activate(); return; }
        var window = new SingerSongsWindow(singer, _singers, _library,
            (songId, artist, title) => ConfirmDuplicateRequestAsync(singer, songId, artist, title)) { Owner = this };
        window.Closed += (_, _) => { singer.RefreshSongSummary(); QueueList.Items.Refresh(); UpdateAudienceNext(); };
        window.Show(); // Keep the host enabled so queued songs can be dragged to its karaoke deck.
    }

    private void QueueList_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var row = FindVisualParent<DataGridRow>(e.OriginalSource as DependencyObject);
        if (row?.Item is SingerQueueEntry singer)
        {
            QueueList.SelectedItem = singer;
            row.Focus();
        }
    }

    private void SingerContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        var singer = QueueList.SelectedItem as SingerQueueEntry;
        var holdItem = menu.Items.OfType<MenuItem>().FirstOrDefault(x => string.Equals(x.Tag?.ToString(), "HoldToggle", StringComparison.Ordinal));
        if (holdItem is not null) holdItem.Header = singer?.IsHeld == true ? "RELEASE HOLD" : "HOLD SINGER";
    }

    private void SingerMenuAddSong_Click(object sender, RoutedEventArgs e)
    {
        if (QueueList.SelectedItem is not SingerQueueEntry singer) return;
        QueueList.SelectedItem = singer;
        _searchMediaKind = "Karaoke";
        UpdateSearchModeUi();
        SearchBox.Focus();
        Keyboard.Focus(SearchBox);
        SearchStatus.Text = $"Search karaoke for {singer.SingerName}";
    }

    private void SingerMenuOpenHistory_Click(object sender, RoutedEventArgs e)
    {
        if (QueueList.SelectedItem is SingerQueueEntry singer) OpenSingerSongsWindow(singer);
    }

    private void SingerMenuHold_Click(object sender, RoutedEventArgs e)
    {
        if (QueueList.SelectedItem is not SingerQueueEntry singer) return;
        singer.IsHeld = !singer.IsHeld;
        QueueDragHint.Text = singer.IsHeld
            ? $"{singer.SingerName} is ON HOLD and will be skipped until released"
            : $"{singer.SingerName} released from hold";
        QueueList.Items.Refresh();
        UpdateAudienceNext();
    }

    private void SingerMenuSkipOnce_Click(object sender, RoutedEventArgs e)
    {
        if (QueueList.SelectedItem is not SingerQueueEntry singer) return;
        var index = _queue.IndexOf(singer);
        if (index < 0) return;
        if (index < _queue.Count - 1) _queue.Move(index, _queue.Count - 1);
        QueueList.SelectedItem = singer;
        QueueList.ScrollIntoView(singer);
        QueueDragHint.Text = $"{singer.SingerName} skipped once • moved to the bottom of the rotation";
        UpdateAudienceNext();
    }

    private void SingerMenuSetNext_Click(object sender, RoutedEventArgs e)
    {
        if (QueueList.SelectedItem is not SingerQueueEntry singer) return;
        singer.IsHeld = false;
        var index = _queue.IndexOf(singer);
        if (index > 0) _queue.Move(index, 0);
        QueueList.SelectedItem = singer;
        QueueList.ScrollIntoView(singer);
        QueueDragHint.Text = $"{singer.SingerName} is now next";
        UpdateAudienceNext();
    }

    private void SingerMenuMoveUp_Click(object sender, RoutedEventArgs e) => QueueUp_Click(sender, e);
    private void SingerMenuMoveDown_Click(object sender, RoutedEventArgs e) => QueueDown_Click(sender, e);
    private void SingerMenuMoveTop_Click(object sender, RoutedEventArgs e) => SingerMenuSetNext_Click(sender, e);

    private async void SingerMenuKamikaze_Click(object sender, RoutedEventArgs e)
    {
        if (QueueList.SelectedItem is SingerQueueEntry singer) await ChooseKamikazeForSingerAsync(singer);
    }

    private void SingerMenuClearSongs_Click(object sender, RoutedEventArgs e)
    {
        if (QueueList.SelectedItem is not SingerQueueEntry singer || singer.Songs.Count == 0) return;
        if (MessageBox.Show(this,
                $"Remove all {singer.Songs.Count:N0} queued song(s) from {singer.SingerName}?\n\nThis does not delete karaoke files or singer history.",
                "Clear Singer Songs", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        singer.Songs.Clear();
        QueueDragHint.Text = $"Cleared queued songs for {singer.SingerName}";
        UpdateAudienceNext();
    }

    private async void SingerMenuEdit_Click(object sender, RoutedEventArgs e)
    {
        if (QueueList.SelectedItem is not SingerQueueEntry singer) return;
        try
        {
            var saved = singer.SingerId is long singerId ? await _singers.GetSingerAsync(singerId, _lifetime.Token) : null;
            var dialog = new SingerEditDialog(singer.SingerName, saved?.Notes) { Owner = this };
            if (dialog.ShowDialog() != true) return;

            if (singer.SingerId is long id)
                await _singers.UpdateSingerAsync(id, dialog.SingerName, dialog.Notes, _lifetime.Token);
            singer.SingerName = dialog.SingerName;
            await RefreshSavedSingerNamesAsync();
            QueueList.Items.Refresh();
            QueueDragHint.Text = $"Updated singer details for {singer.SingerName}";
            UpdateAudienceNext();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "Could not update the singer. The new name may already exist.\n\n" + ex.Message,
                "Singer Details", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void SingerMenuRemove_Click(object sender, RoutedEventArgs e)
    {
        if (QueueList.SelectedItem is not SingerQueueEntry singer) return;
        if (ReferenceEquals(_activeSinger, singer) && _activeSingerSong is not null)
        {
            MessageBox.Show(this, "This singer's karaoke song is currently loaded or playing. Press STOP before removing them from the show.",
                "Remove Singer", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(this,
                $"Remove {singer.SingerName} from this show?\n\nTheir permanent singer history is kept.",
                "Remove Singer", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _queue.Remove(singer);
        QueueDragHint.Text = $"Removed {singer.SingerName} from the current show";
        UpdateAudienceNext();
    }

    private void QueueList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _queueDragStart = e.GetPosition(QueueList);
        _queueDragItem = FindVisualParent<DataGridRow>(e.OriginalSource as DependencyObject)?.Item as SingerQueueEntry;
    }

    private void QueueList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _queueDragItem is null) return;
        var p = e.GetPosition(QueueList);
        if (Math.Abs(p.X - _queueDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(p.Y - _queueDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var item = _queueDragItem;
        QueueDragHint.Text = $"Moving {item.SingerName} — drop at the new position";
        DragDrop.DoDragDrop(QueueList, new DataObject(typeof(SingerQueueEntry), item), DragDropEffects.Move);
        _queueDragItem = null;
    }

    private void QueueList_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(typeof(SingerQueueEntry))) e.Effects = DragDropEffects.Move;
        else if (e.Data.GetDataPresent(typeof(SongRecord)))
        {
            var song = e.Data.GetData(typeof(SongRecord)) as SongRecord;
            e.Effects = song is not null && string.Equals(song.MediaKind, "Karaoke", StringComparison.OrdinalIgnoreCase)
                ? DragDropEffects.Copy : DragDropEffects.None;
        }
        else e.Effects = DragDropEffects.None;
        DragEdgeScroll.Update((ItemsControl)sender, e);
        e.Handled = true;
    }

    private async void QueueList_Drop(object sender, DragEventArgs e)
    {
        var point = e.GetPosition(QueueList);
        var hit = QueueList.InputHitTest(point) as DependencyObject;
        var row = FindVisualParent<DataGridRow>(hit);
        var targetSinger = row?.Item as SingerQueueEntry;

        if (e.Data.GetData(typeof(SongRecord)) is SongRecord song)
        {
            if (targetSinger is null || !string.Equals(song.MediaKind, "Karaoke", StringComparison.OrdinalIgnoreCase)) return;
            if (!await AddSongToSingerAsync(targetSinger, song)) { e.Handled = true; return; }
            QueueList.SelectedItem = targetSinger;
            QueueDragHint.Text = $"Added {song.Title} to {targetSinger.SingerName} ({targetSinger.SongCount} songs)";
            UpdateAudienceNext();
            e.Handled = true;
            return;
        }

        if (e.Data.GetData(typeof(SingerQueueEntry)) is not SingerQueueEntry dragged || !_queue.Contains(dragged)) return;
        if (ReferenceEquals(targetSinger, dragged)) return;
        _queue.Remove(dragged);
        var insertIndex = _queue.Count;
        if (targetSinger is not null)
        {
            insertIndex = _queue.IndexOf(targetSinger);
            if (insertIndex < 0) insertIndex = _queue.Count;
            else if (row is not null && e.GetPosition(row).Y > row.ActualHeight / 2.0) insertIndex++;
        }
        insertIndex = Math.Clamp(insertIndex, 0, _queue.Count);
        _queue.Insert(insertIndex, dragged);
        QueueList.SelectedItem = dragged;
        QueueList.ScrollIntoView(dragged);
        QueueDragHint.Text = $"{dragged.SingerName} moved to position {insertIndex + 1}";
        UpdateAudienceNext();
        e.Handled = true;
    }

    private static T? FindVisualParent<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child is not null)
        {
            if (child is T wanted) return wanted;
            child = VisualTreeHelper.GetParent(child);
        }
        return null;
    }

    private void RefreshDisplayTargets()
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        _displayTargets = screens.Select((screen, index) => new DisplayTarget(
            index, screen.DeviceName, screen.Primary, screen.Bounds.Left, screen.Bounds.Top, screen.Bounds.Width, screen.Bounds.Height)).ToArray();
        DisplayCombo.ItemsSource = _displayTargets;
        if (_displayTargets.Count == 0) return;
        DisplayCombo.SelectedIndex = _displayTargets.Count > 1 ? 1 : 0;
    }

    private AudienceWindow EnsureAudienceWindow(bool show = true)
    {
        if (_audience is not null) { if (show && !_audience.IsVisible) _audience.Show(); return _audience; }
        _audience = new AudienceWindow();
        _audience.SetVideoEnginePreference(_useLibVlcAudienceVideo);
        _audience.SetCdgSmoothing(_smoothCdgPicture);
        _audience.Closed += (_, _) => _audience = null;
        if (show) _audience.Show();
        _audience.VideoSyncOffsetSeconds = _cdgTiming.OffsetSeconds;
        ApplyOverlaySettings();
        UpdateAudienceNext();
        ApplyCurrentKaraokeVisualToAudience();
        _audience.SetKaraokeActive(_karaokePresentationActive || _karaokePreviewActive);
        ApplyCurrentMusicVideoToAudience();
        if (_kamikazeBannerRequested) _audience.ShowKamikazeBanner();
        return _audience;
    }

    private void AudienceButton_Click(object sender, RoutedEventArgs e)
    {
        var audience = EnsureAudienceWindow();
        audience.MakeWindowed();
        audience.Activate();
    }

    private void TvDisplay2_Click(object sender, RoutedEventArgs e)
    {
        // Fast live-show shortcut: bypass the Display menu and put the singer/audience
        // output straight onto Hazz's Display 2 target in borderless fullscreen mode.
        // Never fall back to Display 1: that could cover the host controls mid-show.
        RefreshDisplayTargets();
        var target = _displayTargets.FirstOrDefault(x => x.Index == 1);
        if (target is null)
        {
            MessageBox.Show(
                "Display 2 is not connected.\n\nConnect or enable the TV/second display in Windows, then press TV again.",
                "TV / Display 2",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        DisplayCombo.SelectedItem = target;
        EnsureAudienceWindow().SendToDisplay(target, fullScreen: true);
    }

    private DisplayTarget? SelectedDisplayTarget()
    {
        if (DisplayCombo.SelectedItem is DisplayTarget selected) return selected;
        RefreshDisplayTargets();
        return DisplayCombo.SelectedItem as DisplayTarget;
    }

    private void SendAudienceToDisplay_Click(object sender, RoutedEventArgs e)
    {
        var target = SelectedDisplayTarget();
        if (target is null) { MessageBox.Show("No Windows display was detected.", "Audience Display"); return; }
        EnsureAudienceWindow().SendToDisplay(target, fullScreen: false);
    }

    private void AudienceFullScreen_Click(object sender, RoutedEventArgs e)
    {
        var target = SelectedDisplayTarget();
        if (target is null) { MessageBox.Show("No Windows display was detected.", "Audience Display"); return; }
        EnsureAudienceWindow().SendToDisplay(target, fullScreen: true);
    }

    private void AudienceWindowed_Click(object sender, RoutedEventArgs e)
    {
        EnsureAudienceWindow().MakeWindowed();
    }

    private void OverlayChanged(object sender, RoutedEventArgs e) { if (IsLoaded && !_restoringMainLayout) ApplyOverlaySettings(); }
    private void OverlayChanged(object sender, TextChangedEventArgs e) { if (IsLoaded && !_restoringMainLayout) ApplyOverlaySettings(); }
    private void OverlayChanged(object sender, SelectionChangedEventArgs e) { if (IsLoaded && !_restoringMainLayout) ApplyOverlaySettings(); }
    private void OverlayChanged(object sender, RoutedPropertyChangedEventArgs<double> e) { if (IsLoaded && !_restoringMainLayout) ApplyOverlaySettings(); }

    private AudienceOverlaySettings CurrentOverlaySettings()
    {
        static double ComboNumber(ComboBox c, double fallback)
            => double.TryParse((c.SelectedItem as ComboBoxItem)?.Content?.ToString(), out var n) ? n : fallback;
        Enum.TryParse<OverlayPosition>((PositionCombo.SelectedItem as ComboBoxItem)?.Content?.ToString(), out var pos);
        return new AudienceOverlaySettings
        {
            DjMode = IsDjOnly,
            TextStrokes = _audienceTextStrokes,
            ShowNextSinger = ShowNextSingerCheck.IsChecked == true,
            ShowNextSong = ShowNextSongCheck.IsChecked == true,
            ShowSingerPhotos = ShowSingerPhotosCheck.IsChecked == true,
            SingerPhotoSize = SingerPhotoSizeSlider.Value,
            SingerPhotoFit = (SingerPhotoFitCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Fit",
            NextSingerFontFamily = NextFontCombo.SelectedItem?.ToString() ?? "Segoe UI",
            NextSingerFontSize = ComboNumber(NextSizeCombo, 48),
            NextHeadingFontSize = ComboNumber(NextHeadingSizeCombo, 36),
            NextSingerPosition = pos,
            CdgPresentation = CaptureCdgPresentation(),
            ScrollerRotationEnabled = ScrollerRotationCheck.IsChecked == true,
            ScrollerMessageEnabled = ScrollerMessageCheck.IsChecked == true,
            SecondScrollerEnabled = SecondScrollerCheck.IsChecked == true,
            SecondScrollerText = SecondScrollerTextBox.Text,
            SecondScrollerFontFamily = SecondScrollerFontCombo.SelectedItem?.ToString() ?? "Segoe UI",
            SecondScrollerFontSize = SecondScrollerSizeSlider.Value,
            SecondScrollerSpeed = SecondScrollerSpeedSlider.Value,
            SecondScrollerInset = SecondScrollerInsetSlider.Value,
            SecondScrollerColor = _secondScrollerColor,
            KaraokeSizing = (KaraokeSizingCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Fit",
            ScrollerEnabled = ScrollerCheck.IsChecked == true,
            ScrollerText = ScrollerTextBox.Text,
            ScrollerFontFamily = ScrollerFontCombo.SelectedItem?.ToString() ?? "Segoe UI",
            ScrollerFontSize = ScrollerSizeSlider.Value,
            ScrollerPixelsPerSecond = ScrollerSpeedSlider.Value,
            ScrollerPosition = (ScrollerPositionCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Bottom",
            ScrollerEdgeInset = ScrollerInsetSlider.Value,
            NextHeadingColor = _audienceNextHeadingColor,
            NextPositionColor = _audienceNextPositionColor,
            NextSingerColor = _audienceNextSingerColor,
            NextSongColor = _audienceNextSongColor,
            RotationScrollerColor = _audienceRotationScrollerColor,
            VenueScrollerColor = _audienceVenueScrollerColor,
            BackgroundImageEnabled = IsDjOnly ? _djSlideshowEnabled && !string.IsNullOrWhiteSpace(_djAudienceFolder) : AudienceBackgroundEnabledCheck.IsChecked == true && (!string.IsNullOrWhiteSpace(_audienceBackgroundImagePath) || !string.IsNullOrWhiteSpace(_audienceBackgroundFolderPath)),
            BackgroundGifSpeed = BackgroundGifSpeedSlider.Value,
            BackgroundStretchMode = SelectedBackgroundStretch(),
            BackgroundFolderPath = IsDjOnly ? _djAudienceFolder : _audienceBackgroundFolderPath,
            BackgroundImagePath = IsDjOnly ? string.Empty : _audienceBackgroundImagePath,
            BezelEnabled = AudienceBezelEnabledCheck.IsChecked == true && (!string.IsNullOrWhiteSpace(_audienceBezelImagePath) || !string.IsNullOrWhiteSpace(_audienceBezelFolderPath)),
            BezelFolderPath = _audienceBezelFolderPath,
            BezelImagePath = _audienceBezelImagePath,
            BezelSlideshowSeconds = BezelSlideshowSecondsSlider.Value,
            MusicVideoShowLogo = MusicVideoShowLogoCheck.IsChecked == true,
            MusicVideoShowScroller = MusicVideoShowScrollerCheck.IsChecked == true,
            MusicVideoShowSingers = MusicVideoShowSingersCheck.IsChecked == true,
            MusicVideoShowKamikaze = MusicVideoShowKamikazeCheck.IsChecked == true,
            MusicVideoSizing = (MusicVideoSizingCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Fit",
            MusicVideoTransition = (MusicVideoTransitionCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Cut",
            MusicVideoTransitionSeconds = MusicVideoTransitionSecondsSlider.Value,
            LogoEnabled = AudienceLogoEnabledCheck.IsChecked == true && !string.IsNullOrWhiteSpace(_audienceLogoImagePath),
            LogoImagePath = _audienceLogoImagePath,
            LogoPosition = Enum.TryParse<OverlayPosition>((LogoPositionCombo.SelectedItem as ComboBoxItem)?.Content?.ToString(), out var logoPos) ? logoPos : OverlayPosition.TopRight,
            LogoWidth = LogoWidthSlider.Value,
            KamikazeText = KamikazeTextBox.Text,
            KamikazeFontFamily = KamikazeFontCombo.SelectedItem?.ToString() ?? "Segoe UI Black",
            KamikazeFontSize = ComboNumber(KamikazeSizeCombo, 84),
            KamikazeColor = _audienceKamikazeColor
        };
    }

    private string SelectedBackgroundStretch()
        => (BackgroundStretchCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() switch
        {
            "Fill (crop)" => "FillCrop",
            "Stretch" => "Stretch",
            "Center" => "Center",
            _ => "Fit"
        };

    private static string DisplayBackgroundStretch(string? value)
        => value switch
        {
            "FillCrop" => "Fill (crop)",
            "Stretch" => "Stretch",
            "Center" => "Center",
            _ => "Fit"
        };

    private void ApplyOverlaySettings()
    {
        ScrollerSpeedText.Text = $"{ScrollerSpeedSlider.Value:0} px/s";
            SingerPhotoSizeText.Text = $"{SingerPhotoSizeSlider.Value:0}px";
        if (LogoWidthText is not null) LogoWidthText.Text = $"{LogoWidthSlider.Value:0}px";
        _audience?.Apply(CurrentOverlaySettings());
        _audience?.SetKaraokeActive(_karaokePresentationActive || _karaokePreviewActive);
        if (_kamikazeBannerRequested) _audience?.ShowKamikazeBanner();
    }

    private void UpdateQueueTimeEstimate()
    {
        if (QueueTimeText is null) return;
        _lastQueueEstimateUpdateUtc = DateTime.UtcNow;
        double seconds = 0;
        var queuedRequests = 0;
        var unknown = 0;
        var heldExcluded = 0;

        foreach (var singer in _queue)
        {
            if (singer.IsHeld)
            {
                heldExcluded += singer.Songs.Count;
                continue;
            }
            foreach (var song in singer.Songs)
            {
                queuedRequests++;
                if (song.DurationSeconds is double duration && duration > 0) seconds += duration;
                else { seconds += 240; unknown++; } // conservative four-minute estimate until duration is known
            }
        }

        // The currently singing track was checked out of the singer queue at PLAY,
        // so add only the remaining portion here to represent time until the show is clear.
        if (_karaokePlaying || _karaokePaused)
        {
            var total = KaraokeDuration();
            if (total > TimeSpan.Zero)
                seconds += Math.Max(0, (total - KaraokeMedia.Position).TotalSeconds);
        }

        var totalTime = TimeSpan.FromSeconds(Math.Max(0, seconds));
        var text = totalTime.TotalHours >= 1
            ? $"{(int)totalTime.TotalHours}h {totalTime.Minutes:00}m"
            : $"{Math.Max(0, (int)Math.Ceiling(totalTime.TotalMinutes))}m";
        QueueTimeText.Text = $"REMAINING {(unknown > 0 ? "~" : "")}{text}";
        QueueTimeText.ToolTip = $"{queuedRequests} queued request(s)" +
                                (unknown > 0 ? $" • {unknown} length(s) estimated at 4 minutes" : "") +
                                (heldExcluded > 0 ? $" • {heldExcluded} held request(s) excluded" : "") +
                                ". Includes the remaining time of the song currently playing.";
    }

    private async Task HydrateQueueDurationsAsync()
    {
        try
        {
            foreach (var queuedSong in _queue.SelectMany(singer => singer.Songs).ToArray())
            {
                _lifetime.Token.ThrowIfCancellationRequested();
                if (queuedSong.DurationSeconds is double known && known > 0) continue;
                SongRecord? librarySong = null;
                if (!string.IsNullOrWhiteSpace(queuedSong.FilePath))
                    librarySong = await _library.FindByFilePathAsync(queuedSong.FilePath, _lifetime.Token);
                if (librarySong is not null && librarySong.DurationSeconds is double cached && cached > 0)
                {
                    queuedSong.DurationSeconds = cached;
                    continue;
                }
                var seconds = await MediaDurationProbe.TryReadSecondsAsync(queuedSong.FilePath, _lifetime.Token);
                if (seconds is not double duration || duration <= 0) continue;
                queuedSong.DurationSeconds = duration;
                if (queuedSong.SongId is long songId && songId > 0)
                {
                    try { await _library.SaveDurationAsync(songId, duration, _lifetime.Token); }
                    catch (Exception ex) when (ex is not OperationCanceledException) { App.WriteDiagnostic("DURATION CACHE", ex.ToString()); }
                }
            }
            UpdateQueueTimeEstimate();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { App.WriteDiagnostic("QUEUE DURATION", ex.ToString()); }
    }

    private void UpdateSingerRotationIndicators()
    {
        // Rotation standing belongs to every active (non-HOLD) singer, even if they have
        // not yet chosen a song. This keeps 1 / N, 2 / N, etc. aligned with the host's
        // visible rotation rather than with request availability.
        var activeRotation = _queue
            .Where(singer => !singer.IsHeld)
            .ToArray();
        var total = activeRotation.Length;
        var nextPlayable = activeRotation.FirstOrDefault(singer => singer.Songs.Count > 0);

        for (var i = 0; i < activeRotation.Length; i++)
        {
            var singer = activeRotation[i];
            singer.SetRotationStanding(i + 1, total, isNext: ReferenceEquals(singer, nextPlayable));
        }

        foreach (var singer in _queue.Where(singer => singer.IsHeld))
            singer.SetRotationStanding(null, total, isNext: false);

        // DataGrid virtualization can retain a recycled row's visual until binding refreshes.
        QueueList?.Items.Refresh();
    }

    private void UpdateAudienceNext()
    {
        ApplyFairRotation();
        UpdateSingerRotationIndicators();
        MarkLiveShowStateDirty();
        if (_audience is null) return;

        // Preserve the existing audience rotation behaviour: held/no-show singers are skipped,
        // while host-only standing/highlight logic above separately counts ready singers.
        var rotation = _queue.Where(singer => !singer.IsHeld).Select((singer, index) =>
        {
            var next = singer.NextSong;
            var songText = next is null
                ? string.Empty
                : string.Join(" — ", new[] { next.SongTitle, next.Artist }.Where(x => !string.IsNullOrWhiteSpace(x)));
            return new AudienceSingerDisplayItem
            {
                Position = index + 1,
                SingerName = singer.SingerName,
                SongText = songText,
                PhotoPath = SingerPortrait.PhotoPath(SingerPhotoVenue, singer.SingerName)
            };
        }).ToList();

        _audience.SetSingerRotation(rotation, ShowNextSongCheck.IsChecked == true);
    }

    private void CdgEarlier_Click(object sender, RoutedEventArgs e) => _cdgTiming.Earlier();
    private void CdgLater_Click(object sender, RoutedEventArgs e) => _cdgTiming.Later();
    private void CdgReset_Click(object sender, RoutedEventArgs e) => _cdgTiming.Reset();
    private void KeyDown_Click(object sender, RoutedEventArgs e) => SetKaraokeKey(_keyChange - 1);
    private void KeyUp_Click(object sender, RoutedEventArgs e) => SetKaraokeKey(_keyChange + 1);
    private void KeyReset_Click(object sender, RoutedEventArgs e) => SetKaraokeKey(0);

    private void SetKaraokeKey(int semitones)
    {
        _keyChange = Math.Clamp(semitones, -6, 6);
        KeyText.Text = $"{_keyChange:+0;-0;0}";
        _pitchAudio.SetSemitones(_keyChange);
        if (_activeSingerSong is not null) _activeSingerSong.KeyChange = _keyChange;
        MarkLiveShowStateDirty();
        if ((_karaokePlaying || _karaokePaused) && !_pitchAudio.IsLoaded)
            SearchStatus.Text = "Live key change unavailable for this file/codec; the selected key is still saved for the singer.";
    }

    private bool CheckoutActiveSingerSongForPerformance()
    {
        if (_activeSingerSongCheckedOut || _activeSinger is null || _activeSingerSong is null) return false;

        var singer = _activeSinger;
        var song = _activeSingerSong;
        if (singer.Songs.Contains(song)) singer.Songs.Remove(song);
        _activeSingerSongCheckedOut = true;
        RecordFairTurn(singer);

        // PLAY is the rotation handoff point: the singer who has just started moves
        // to the bottom immediately, so the next waiting singer becomes position #1.
        var index = _queue.IndexOf(singer);
        if (index >= 0 && index < _queue.Count - 1) _queue.Move(index, _queue.Count - 1);
        var nextSinger = _queue.FirstOrDefault(x => !x.IsHeld) ?? _queue.FirstOrDefault();
        QueueList.SelectedItem = nextSinger;
        if (nextSinger is not null) QueueList.ScrollIntoView(nextSinger);
        QueueDragHint.Text = $"{singer.SingerName} is singing • moved to the bottom • next singer is now at the top";
        UpdateAudienceNext();
        return true;
    }

    private async Task RecordActiveSingerHistoryAtPlayAsync()
    {
        var singer = _activeSinger;
        var song = _activeSingerSong;
        if (!_activeSingerSongCheckedOut || singer?.SingerId is not long singerId || song is null) return;

        try
        {
            song.KeyChange = _keyChange;
            song.CdgSyncSeconds = _cdgTiming.OffsetSeconds;
            await _singers.AddHistoryAsync(singerId, song.SongId, song.Artist, song.SongTitle, song.FilePath,
                DateTimeOffset.Now, song.KeyChange, song.CdgSyncSeconds, _lifetime.Token);

            // If the singer's song/history window is already open, refresh it immediately so
            // the just-started performance appears while the singer is still on stage.
            foreach (var window in Application.Current.Windows.OfType<SingerSongsWindow>()
                         .Where(w => w.SingerId == singerId))
                await window.RefreshHistoryAsync();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            SearchStatus.Text = "History save warning: " + ex.Message;
        }
    }

    private void ClearStartedSingerSongReference()
    {
        // Once PLAY has handed a request off, that request is consumed from the active
        // singer list. STOP, playback failure, manual music resume, or loading another
        // karaoke track must never silently put it back. Singer history is written at
        // PLAY time, so even a subsequently stopped performance remains in history.
        _activeSingerSongCheckedOut = false;
        _activeSinger = null;
        _activeSingerSong = null;
        QueueList.Items.Refresh();
        UpdateAudienceNext();
    }

    private async void LoadNextSinger_Click(object sender, RoutedEventArgs e) => await LoadNextSingerAsync();

    private async Task<bool> LoadNextSingerAsync()
    {
        if (_activeSingerSongCheckedOut && !_karaokePlaying && !_karaokePaused) ClearStartedSingerSongReference();
        var singer = _queue.FirstOrDefault(x => !x.IsHeld && x.Songs.Count > 0);
        var song = singer?.NextSong;
        if (singer is null || song is null)
        {
            MessageBox.Show("There is no singer with a queued song.", "Load Next Singer", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        if (string.IsNullOrWhiteSpace(song.FilePath) || !File.Exists(song.FilePath))
        {
            BrokenMediaRegistry.Mark(song.FilePath, "File missing or unavailable");
            MessageBox.Show($"{singer.SingerName}'s next song does not have a valid karaoke file assigned.\n\nDouble-click the singer to manage their songs, or drag a KARAOKE search result onto their name.",
                "Karaoke File Missing", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        // Loading resets the live sync control and applies the track default.
        // Preserve this queued singer's own correction across those change events.
        var singerSync = song.CdgSyncSeconds;
        _activeSinger = singer;
        _activeSingerSong = song;
        _activeSingerSongCheckedOut = false;
        var loaded = await LoadKaraokeAsync(song.FilePath);
        song.CdgSyncSeconds = singerSync;
        if (!loaded)
        {
            _activeSinger = null;
            _activeSingerSong = null;
            return false;
        }

        _keyChange = Math.Clamp(song.KeyChange, -6, 6);
        KeyText.Text = $"{_keyChange:+0;-0;0}";
        _pitchAudio.SetSemitones(_keyChange);
        _cdgTiming.Set(singerSync);
        SetKaraokeTempo(_pitchAudio.IsLoaded ? LoadTempo(song.FilePath, TempoSinger) : 1);
        KaraokeNowText.Text = $"{singer.SingerName} — {song.SongTitle}" + (string.IsNullOrWhiteSpace(song.Artist) ? string.Empty : $" — {song.Artist}");
        QueueList.SelectedItem = singer;
        return true;
    }

    private async void LoadKaraoke_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Load karaoke",
            Filter = "Karaoke and video|*.zip;*.cdg;*.mp3;*.wav;*.wma;*.m4a;*.aac;*.flac;*.ogg;*.mp4;*.mkv;*.avi;*.mov;*.mpeg;*.mpg;*.wmv;*.m4v;*.vob;*.ts;*.m2ts;*.webm;*.divx|All files|*.*"
        };
        if (dlg.ShowDialog() != true) return;
        ClearStartedSingerSongReference();
        _activeSinger = null;
        _activeSingerSong = null;
        _activeSingerSongCheckedOut = false;
        await LoadKaraokeAsync(dlg.FileName);
    }

    private void KaraokeDeck_DragOver(object sender, DragEventArgs e)
    {
        var karaokeRecord = e.Data.GetData(typeof(SongRecord)) as SongRecord;
        var filePaths = e.Data.GetData(DataFormats.FileDrop) as string[];
        var supportedFile = filePaths?.FirstOrDefault(IsSupportedKaraokeDropPath);
        var queued = e.Data.GetData(typeof(SingerSongEntry)) as SingerSongEntry;
        e.Effects = queued is not null ? DragDropEffects.Move : (karaokeRecord is not null && !IsMusicDeckMedia(karaokeRecord)) || supportedFile is not null
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void KaraokeDeck_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_karaokePlaying || _karaokePaused || _karaokePresentationActive || _callingNextSinger)
        {
            UpdateMusicAutomationStatus("Fade Stop the current karaoke song before loading another track");
            return;
        }

        if (e.Data.GetData(typeof(SingerSongEntry)) is SingerSongEntry queued)
        {
            var owner = _queue.FirstOrDefault(s => s.Songs.Contains(queued));
            if (owner is not null) await LoadQueuedChoiceAsync(owner, queued);
            return;
        }

        var record = e.Data.GetData(typeof(SongRecord)) as SongRecord;
        if (record is not null && IsMusicDeckMedia(record)) record = null;
        var path = record?.FilePath;
        if (string.IsNullOrWhiteSpace(path) && e.Data.GetData(DataFormats.FileDrop) is string[] filePaths)
            path = filePaths.FirstOrDefault(IsSupportedKaraokeDropPath);
        if (string.IsNullOrWhiteSpace(path))
        {
            UpdateMusicAutomationStatus("That item is not a supported karaoke track");
            return;
        }

        if (!await LoadKaraokeAsync(path)) return;
        ClearStartedSingerSongReference();
        _activeSinger = null;
        _activeSingerSong = null;
        _activeSingerSongCheckedOut = false;
        if (record is not null)
        {
            _currentKaraokeRecord = record;
            KaraokeNowText.Text = string.IsNullOrWhiteSpace(record.Artist) ? record.Title : $"{record.Artist} — {record.Title}";
        }
        UpdateMusicAutomationStatus($"Karaoke Deck loaded • {KaraokeNowText.Text}");
    }

    private static bool IsSupportedKaraokeDropPath(string? path)
        => !string.IsNullOrWhiteSpace(path) && MediaFileClassifier.Classify(path) != HazzMediaKind.Unknown;

    private bool _karaokeLoadInProgress;
    private async Task<bool> LoadKaraokeAsync(string path)
    {
        if (_karaokeLoadInProgress)
        {
            SearchStatus.Text = "Please wait for the karaoke track to finish loading.";
            return false;
        }
        _karaokeLoadInProgress = true;
        RealtimePitchAudioPlayer? preparedAudio = null;
        KaraokeNowText.Text = "Loading " + Path.GetFileName(path) + "...";
        KaraokePackage? candidate = null;
        CdgDecoder? candidateDecoder = null;
        try
        {
            candidate = await KaraokePackageLoader.LoadAsync(path, _lifetime.Token);
            if (candidate.Kind == KaraokePackageKind.Video && LegacyMpegKaraoke.AppliesTo(candidate.SourcePath))
            {
                KaraokeNowText.Text = "Preparing MPEG compatibility copy…";
                var cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Hazz Karaoke Hoster", "MpegCompatibility");
                var compatible = await LegacyMpegKaraoke.PrepareAsync(candidate.SourcePath, cache, _lifetime.Token);
                candidate = new KaraokePackage
                {
                    Kind = KaraokePackageKind.Video,
                    SourcePath = candidate.SourcePath,
                    PlaybackPath = compatible
                };
            }
            if (candidate.Kind == KaraokePackageKind.CdgPair)
            {
                if (candidate.CdgPath is null) throw new InvalidDataException("CD+G package did not resolve a graphics file.");
                var bytes = await File.ReadAllBytesAsync(candidate.CdgPath, _lifetime.Token);
                candidateDecoder = new CdgDecoder();
                candidateDecoder.Load(bytes);
            }
            // Media Foundation may probe a video's streams for several seconds.
            // Build an independent audio pipeline away from the dispatcher; the
            // current pipeline remains usable until the new one is ready.
            preparedAudio = await RealtimePitchAudioPlayer.PrepareAsync(
                candidate.PlaybackPath, _pitchAudio.OutputDeviceId, _lifetime.Token);
            var audio = preparedAudio;
            var preparation = (ready: audio.IsLoaded, error: audio.LastLoadError);
            _lifetime.Token.ThrowIfCancellationRequested();
            if (!string.Equals(audio.OutputDeviceId, _pitchAudio.OutputDeviceId, StringComparison.Ordinal))
                throw new InvalidOperationException("Karaoke output changed while loading. Please load the track again.");
            if (!preparation.ready && (AudioNormalization.Enabled || !string.IsNullOrWhiteSpace(_soundRoutes.Karaoke)))
                throw new InvalidOperationException("Selected karaoke output could not be prepared: " + preparation.error);
            ReplaceKaraokePackage(candidate, candidateDecoder, audio, preparation.ready, preparation.error);
            preparedAudio = null; // ownership transferred to the live deck
            candidate = null;
            try
            {
                _currentKaraokeRecord = await _library.FindByFilePathAsync(path, _lifetime.Token);
                if (_currentKaraokeRecord is not null &&
                    (_currentKaraokeRecord.DurationSeconds is not double cachedDuration || cachedDuration <= 0) &&
                    _pitchAudio.TotalTime > TimeSpan.Zero)
                {
                    var seconds = _pitchAudio.TotalTime.TotalSeconds;
                    await _library.SaveDurationAsync(_currentKaraokeRecord.Id, seconds, _lifetime.Token);
                    _currentKaraokeRecord = _currentKaraokeRecord with { DurationSeconds = seconds };
                }
            }
            catch { _currentKaraokeRecord = null; }
            _cdgTiming.Set(SavedSync(path, _currentKaraokeRecord?.CdgSyncSeconds ?? 0));
            KaraokeNowText.Text = _karaokePackage?.DisplayTitle ?? Path.GetFileNameWithoutExtension(path);
            return true;
        }
        catch (OperationCanceledException)
        {
            candidate?.Dispose();
            return false;
        }
        catch (Exception ex)
        {
            candidate?.Dispose();
            BrokenMediaRegistry.Mark(path, ex.Message);
            KaraokeNowText.Text = _karaokePackage?.DisplayTitle ?? "No karaoke track loaded";
            MessageBox.Show(ex.Message, "Load Karaoke", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        finally
        {
            _karaokeLoadInProgress = false;
            if (preparedAudio is not null) DisposeKaraokeAudioInBackground(preparedAudio);
        }
    }

    private static void DisposeKaraokeAudioInBackground(RealtimePitchAudioPlayer audio)
        => _ = Task.Run(() =>
        {
            try { audio.Dispose(); }
            catch (Exception ex) { App.WriteDiagnostic("KARAOKE AUDIO CLEANUP", ex.ToString()); }
        });

    private void ReplaceKaraokePackage(KaraokePackage package, CdgDecoder? decoder,
        RealtimePitchAudioPlayer preparedAudio, bool pitchReady, string? pitchError, bool preservePresentation = false)
    {
        EndKaraokePreview();
        CloseTempoEditor();
        CancelKaraokeStopFade();
        RestoreKaraokePlaybackVolume();
        var keepAudienceInKaraokeMode = preservePresentation && _karaokePresentationActive;
        KaraokeMedia.Stop();
        KaraokeMedia.Source = null;
        _karaokeOpenedSource = null;
        _audience?.StopVideo();

        var previous = _karaokePackage;
        _karaokePackage = package;
        _cdgDecoder = decoder;
        LoadCdgPresentationForSong(package.SourcePath);
        _cdgTiming.Reset();
        _keyChange = 0;
        KeyText.Text = "0";
        _karaokePlaying = false;
        _karaokeVisualTimer.Stop();
        _karaokePaused = false;
        if (KaraokePauseButton is not null) KaraokePauseButton.Content = "Ⅱ PAUSE";
        _karaokePresentationActive = keepAudienceInKaraokeMode;
        _audience?.SetKaraokeActive(keepAudienceInKaraokeMode);
        _lastRenderedCdgVersion = -1;

        if (package.Kind == KaraokePackageKind.CdgPair)
        {
            _cdgBitmap = new WriteableBitmap(CdgDecoder.Width, CdgDecoder.Height, 96, 96, PixelFormats.Bgra32, null);
            CdgPreview.Source = _cdgBitmap;
            CdgPreview.Visibility = Visibility.Visible;
            KaraokeMedia.Opacity = 0;
            KaraokePreviewLabel.Visibility = Visibility.Collapsed;
            KaraokeMedia.Source = new Uri(package.PlaybackPath);
            RenderCdgAtCurrentPosition(force: true);
        }
        else
        {
            _cdgBitmap = null;
            CdgPreview.Source = null;
            CdgPreview.Visibility = Visibility.Collapsed;
            KaraokeMedia.Opacity = package.Kind == KaraokePackageKind.Video ? 1 : 0;
            KaraokePreviewLabel.Text = package.Kind == KaraokePackageKind.AudioOnly ? "AUDIO ONLY" : "KARAOKE PREVIEW";
            KaraokePreviewLabel.Visibility = package.Kind == KaraokePackageKind.AudioOnly ? Visibility.Visible : Visibility.Collapsed;
            KaraokeMedia.Source = new Uri(package.PlaybackPath);
        }

        var previousAudio = _pitchAudio;
        previousAudio.Pause();
        _pitchAudio = preparedAudio;
        DisposeKaraokeAudioInBackground(previousAudio);
        SetKaraokeTempo(pitchReady ? LoadTempo(package.SourcePath) : 1);
        KaraokeMedia.IsMuted = pitchReady || AudioNormalization.Enabled || !string.IsNullOrWhiteSpace(_soundRoutes.Karaoke);
        _pitchAudio.SetSemitones(_keyChange);
        if (!pitchReady && !string.IsNullOrWhiteSpace(pitchError))
            SearchStatus.Text = "Windows playback loaded; live key DSP unavailable for this file: " + pitchError;

        previous?.Dispose();
        ApplyCurrentKaraokeVisualToAudience();
    }

    private bool _karaokeStartInProgress;
    private CancellationTokenSource? _karaokeStartCts;
    private Uri? _karaokeOpenedSource;
    private async void KaraokePlay_Click(object sender, RoutedEventArgs e)
        => await StartKaraokeSafeAsync(restart: false);

    private async void KaraokeRestart_Click(object sender, RoutedEventArgs e)
    {
        if (_karaokePreviewActive)
        {
            EndKaraokePreview();
            KaraokePreview_Click(sender, e);
            return;
        }
        await StartKaraokeSafeAsync(restart: true);
    }

    private async Task StartKaraokeSafeAsync(bool restart)
    {
        if (_karaokeStartInProgress || (!restart && _karaokePlaying)) return;
        if (restart && (_karaokePackage is null || KaraokeMedia.Source is null))
        {
            SearchStatus.Text = "Load a karaoke song before using Restart Song.";
            return;
        }
        _karaokeStartInProgress = true;
        using var startCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _karaokeStartCts = startCts;
        try
        {
            await RunLiveOperationSafeAsync("KARAOKE START", async () =>
            {
                try { await StartKaraokeAsync(restart, startCts.Token); }
                catch (OperationCanceledException) when (startCts.IsCancellationRequested) { }
            });
        }
        finally
        {
            _karaokeStartCts = null;
            _karaokeStartInProgress = false;
        }
    }

    private async Task StartKaraokeAsync(bool restart, CancellationToken startToken)
    {
        if (IsDjOnly) { SearchStatus.Text = "Choose a karaoke console layout before starting a singer."; return; }
        if (_karaokeLoadInProgress) { SearchStatus.Text = "Please wait for the karaoke track to finish loading."; return; }
        if (_callingNextSinger) { SearchStatus.Text = "Please wait for the next singer track to finish loading."; return; }
        EndKaraokePreview();
        if (restart)
        {
            _silenceScanCts?.Cancel();
            CancelKaraokeStopFade();
            RestoreKaraokePlaybackVolume();
            KaraokeMedia.Pause();
            _pitchAudio.Pause();
            _audience?.PauseVideo();
            KaraokeMedia.Position = TimeSpan.Zero;
            if (_pitchAudio.IsLoaded) _pitchAudio.Position = TimeSpan.Zero;
            _cdgDecoder?.Reset();
            _lastRenderedCdgVersion = -1;
            RenderCdgAtCurrentPosition(force: true);
            if (_karaokePresentationActive)
            {
                // Restart this performance without another rotation handoff or history entry.
                _karaokePlaying = false;
                _karaokeVisualTimer.Stop();
                _karaokePaused = true;
                KaraokePause_Click(this, new RoutedEventArgs());
                UpdatePlayerTimeDisplays(force: true);
                SearchStatus.Text = "Karaoke restarted from 00:00";
                return;
            }
        }
        else if (_karaokePaused)
        {
            KaraokePause_Click(this, new RoutedEventArgs());
            return;
        }
        CloseTempoEditor();
        if (_karaokePackage is null || KaraokeMedia.Source is null)
        {
            if (!await LoadNextSingerAsync()) return;
        }
        if (_karaokePackage is null || KaraokeMedia.Source is null) return;
        if (!_karaokePresentationActive)
            SetKaraokeTempo(_pitchAudio.IsLoaded ? LoadTempo(_karaokePackage.SourcePath, TempoSinger) : 1);

        CancelKaraokeStopFade();
        RestoreKaraokePlaybackVolume();

        var startingPackage = _karaokePackage;
        var startPosition = KaraokeMedia.Position;
        if (!restart && AutoSkipSilenceCheck?.IsChecked == true && startPosition.TotalSeconds < 0.15)
        {
            var target = await SkipSilenceAsync(autoStart: true);
            startToken.ThrowIfCancellationRequested();
            if (!ReferenceEquals(startingPackage, _karaokePackage)) return;
            if (target is { } skipPosition)
            {
                // Carry the scan result explicitly. MediaElement.Position can still
                // report its old clock until the decoder has opened and sought.
                await KaraokeMediaStart.PrepareSeekAsync(KaraokeMedia, skipPosition,
                    _karaokeOpenedSource == KaraokeMedia.Source, startToken);
                startPosition = skipPosition;
            }
        }
        startToken.ThrowIfCancellationRequested();
        if (!ReferenceEquals(startingPackage, _karaokePackage)) return;

        // Starting the next karaoke song ends any pending Kamikaze announcement.
        _kamikazeBannerRequested = false;
        _audience?.HideKamikazeBanner();
        var startedSingerPerformance = CheckoutActiveSingerSongForPerformance();
        if (_quickSearchMusicActive || _quickSearchMusicFadeInActive)
            StopQuickSearchMusic(includeRegularDecks: false, updateStatus: false);
        BeginMusicFadeForKaraoke();
        _karaokePresentationActive = true;
        _audience?.SetKaraokeActive(true);
        ApplyCurrentKaraokeVisualToAudience();
        if (_pitchAudio.IsLoaded) _pitchAudio.Play(startPosition);
        KaraokeMedia.Play();
        _karaokePlaying = true;
        _karaokePaused = false;
        if (_karaokePackage.Kind == KaraokePackageKind.Video)
            _audience?.PlayVideo(startPosition);
        KaraokePauseButton.Content = "Ⅱ PAUSE";
        StartKaraokeVisualUpdates();
        ShowNowSingingForActiveSingerTest();
        if (startedSingerPerformance) await RecordActiveSingerHistoryAtPlayAsync();
    }

    private void SkipSilencePreRoll_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SkipSilencePreRollText is not null) SkipSilencePreRollText.Text = $"{e.NewValue:0.00}s";
    }

    private double SkipSilencePreRollSeconds => Math.Clamp(SkipSilencePreRollSlider?.Value ?? 0.5, 0.0, 2.0);

    private async void SkipSilenceNow_Click(object sender, RoutedEventArgs e)
        => await SkipSilenceAsync(autoStart: false);

    private async Task<TimeSpan?> SkipSilenceAsync(bool autoStart)
    {
        if (_karaokePackage is null || string.IsNullOrWhiteSpace(_karaokePackage.PlaybackPath) || !File.Exists(_karaokePackage.PlaybackPath))
            return null;

        _silenceScanCts?.Cancel();
        _silenceScanCts?.Dispose();
        var scanPackage = _karaokePackage;
        _silenceScanCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, _karaokeStartCts?.Token ?? default);
        var token = _silenceScanCts.Token;

        var start = autoStart ? TimeSpan.Zero : KaraokeMedia.Position;
        var previousStatus = SearchStatus.Text;
        SearchStatus.Text = autoStart ? "Checking karaoke lead-in for silence..." : "Looking for the next audible section...";

        try
        {
            var audible = await SilenceDetector.FindNextAudibleAsync(
                _karaokePackage.PlaybackPath,
                start,
                thresholdDb: -45.0,
                maxScan: autoStart ? TimeSpan.FromMinutes(3) : TimeSpan.FromMinutes(5),
                cancellationToken: token);

            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(scanPackage, _karaokePackage)) return null;
            if (audible is null)
            {
                SearchStatus.Text = autoStart ? previousStatus : "No later audible section found";
                return null;
            }

            var target = audible.Value - TimeSpan.FromSeconds(SkipSilencePreRollSeconds);
            if (target < TimeSpan.Zero) target = TimeSpan.Zero;

            // If we are already in audible material, do not create a pointless seek.
            if (!autoStart && target <= start + TimeSpan.FromMilliseconds(150))
            {
                SearchStatus.Text = "Current position is already audible";
                return null;
            }

            if (autoStart)
            {
                SearchStatus.Text = target.TotalSeconds >= 0.15 ? $"Silent intro skipped • {target.TotalSeconds:0.00}s" : previousStatus;
                return target;
            }
            KaraokeMedia.Position = target;
            if (_pitchAudio.IsLoaded && !_karaokePreviewActive) _pitchAudio.Position = target;
            RenderCdgAtCurrentPosition(force: true);

            if (_karaokePackage.Kind == KaraokePackageKind.Video && (_karaokePresentationActive || _karaokePreviewActive))
            {
                _audience?.PlayVideo(target);
                if (_karaokePaused || _karaokePreviewPaused) _audience?.PauseVideo();
            }

            UpdatePlayerTimeDisplays(force: true);
            var skipped = Math.Max(0, (target - start).TotalSeconds);
            SearchStatus.Text = autoStart
                ? (skipped >= 0.15 ? $"Silent intro skipped • {skipped:0.00}s" : previousStatus)
                : $"Skipped {skipped:0.00}s of silence";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            SearchStatus.Text = "Skip silence unavailable for this file/codec: " + ex.Message;
        }
        return null;
    }

    private void KaraokePause_Click(object sender, RoutedEventArgs e)
    {
        if (_karaokePreviewActive) { PauseKaraokePreview(); return; }
        if (_karaokePackage is null || KaraokeMedia.Source is null || !_karaokePresentationActive) return;

        if (_karaokePlaying)
        {
            KaraokeMedia.Pause();
            _pitchAudio.Pause();
            _karaokePlaying = false;
            _karaokeVisualTimer.Stop();
            _karaokePaused = true;
            KaraokePauseButton.Content = "▶ RESUME";
            _audience?.PauseVideo();
            _audience?.SetKaraokeActive(true);
            RenderCdgAtCurrentPosition(force: true);
            return;
        }

        if (_karaokePaused)
        {
            if (_pitchAudio.IsLoaded) _pitchAudio.Play(KaraokeMedia.Position);
            KaraokeMedia.Play();
            _karaokePlaying = true;
            _karaokePaused = false;
            KaraokePauseButton.Content = "Ⅱ PAUSE";
            _audience?.SetKaraokeActive(true);
            if (_karaokePackage.Kind == KaraokePackageKind.Video) _audience?.PlayVideo(KaraokeMedia.Position);
            StartKaraokeVisualUpdates();
        }
    }

    private async void KaraokeStop_Click(object sender, RoutedEventArgs e)
    {
        // STOP is the live-show handoff back to background music. The singer request
        // remains consumed (it is not restored and is not written to history), the
        // audience karaoke visual is cleared, and the music scheduler resumes from the
        // next track that was remembered when karaoke started.
        await FadeOutKaraokeForMusicResumeAsync();
    }

    private async Task FadeOutKaraokeForMusicResumeAsync()
    {
        if (_karaokePreviewActive)
        {
            EndKaraokePreview();
            SearchStatus.Text = "Karaoke preview ended • music continues";
            return;
        }
        CancelKaraokeStopFade();
        if (!_karaokePlaying || _karaokePaused)
        {
            KaraokeStopForMusicResume(cancelPendingFade: false);
            RestoreKaraokePlaybackVolume();
            ResumeMusicAfterKaraoke(forceStart: true, fadeInSeconds: KaraokeStopHandoffSeconds);
            return;
        }

        var fadeCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _karaokeStopFadeCts = fadeCts;
        KaraokeStopButton.IsEnabled = false;
        const int fadeSteps = 20;
        var startingMediaVolume = Math.Clamp(KaraokeMedia.Volume, 0.0, KaraokePlaybackVolume);

        try
        {
            for (var step = 1; step <= fadeSteps; step++)
            {
                fadeCts.Token.ThrowIfCancellationRequested();
                var factor = 1.0 - step / (double)fadeSteps;
                KaraokeMedia.Volume = startingMediaVolume * factor;
                _pitchAudio.SetVolume(KaraokePlaybackVolume * factor);
                await Task.Delay(75, fadeCts.Token);
            }

            KaraokeStopForMusicResume(cancelPendingFade: false);
            RestoreKaraokePlaybackVolume();
            ResumeMusicAfterKaraoke(forceStart: true, fadeInSeconds: KaraokeStopHandoffSeconds);
        }
        catch (OperationCanceledException)
        {
            RestoreKaraokePlaybackVolume();
        }
        finally
        {
            if (ReferenceEquals(_karaokeStopFadeCts, fadeCts)) _karaokeStopFadeCts = null;
            fadeCts.Dispose();
            KaraokeStopButton.IsEnabled = true;
        }
    }

    private void CancelKaraokeStopFade()
    {
        var pending = _karaokeStopFadeCts;
        _karaokeStopFadeCts = null;
        pending?.Cancel();
    }

    private void RestoreKaraokePlaybackVolume()
    {
        var volume = _karaokePreviewActive ? 0 : KaraokePlaybackVolume;
        KaraokeMedia.Volume = volume;
        _pitchAudio.SetVolume(volume);
    }

    private async void Kamikaze_Click(object sender, RoutedEventArgs e)
    {
        var singer = _queue.FirstOrDefault(x => !x.IsHeld);
        if (singer is null)
        {
            MessageBox.Show("Add or release at least one singer in the rotation before using Kamikaze Karaoke.", "Kamikaze Karaoke", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        await ChooseKamikazeForSingerAsync(singer);
    }

    private async Task ChooseKamikazeForSingerAsync(SingerQueueEntry singer)
    {
        // Never let a second click start another expensive library request in parallel.
        // The button is re-enabled as soon as the small random candidate query is complete.
        if (_kamikazePickInProgress) return;
        _kamikazePickInProgress = true;
        KamikazeButton.IsEnabled = false;
        KamikazeButton.Content = "CHOOSING...";
        _kamikazePickCts?.Cancel();
        _kamikazePickCts?.Dispose();
        _kamikazePickCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var token = _kamikazePickCts.Token;

        try
        {
            SearchStatus.Text = $"Kamikaze: choosing a random karaoke song for {singer.SingerName}...";
            var randomSong = await PickRandomKaraokeSongAsync(_kamikazeLastPath, token);
            if (randomSong is null)
            {
                MessageBox.Show(!string.IsNullOrWhiteSpace(_kamikazeFolderPath)
                    ? "No supported songs were found in the chosen Kamikaze folder. Add songs directly to that folder, or choose another folder under SHOW > Kamikaze song source. Subfolders are excluded; the full library was not used."
                    : "No playable karaoke tracks were found in the indexed Karaoke library. Import or rescan your karaoke folders first.",
                    "Kamikaze Karaoke", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // Repeated presses replace the previous Kamikaze choice instead of stacking
            // random tracks in front of the singer's genuine requests.
            if (_kamikazeSinger is not null && _kamikazeAssignedSong is not null && _kamikazeSinger.Songs.Contains(_kamikazeAssignedSong))
                _kamikazeSinger.Songs.Remove(_kamikazeAssignedSong);

            var assigned = new SingerSongEntry
            {
                SongId = randomSong.Id,
                SongTitle = randomSong.Title,
                Artist = randomSong.Artist,
                FilePath = randomSong.FilePath,
                DurationSeconds = randomSong.DurationSeconds,
                KeyChange = randomSong.PreferredKey,
                CdgSyncSeconds = randomSong.CdgSyncSeconds
            };
            singer.Songs.Insert(0, assigned);
            _kamikazeSinger = singer;
            _kamikazeAssignedSong = assigned;
            _kamikazeLastPath = randomSong.FilePath;
            _kamikazeBannerRequested = true;

            ApplyOverlaySettings();
            _audience?.ShowKamikazeBanner();
            if (!_karaokePresentationActive && !_karaokePlaying && !_karaokePaused && _soundFx.KamikazeSlot is >= 0 and < 9)
                _ = PlaySoundFxAsync(_soundFx.KamikazeSlot, true);
            UpdateAudienceNext();
            QueueList.SelectedItem = singer;
            QueueList.ScrollIntoView(singer);

            // If no karaoke performance is currently under way, prepare the random track
            // immediately. Package/ZIP work already runs off the UI thread in KaraokePackageLoader.
            if (!_karaokePresentationActive && !_karaokePlaying && !_karaokePaused)
            {
                _activeSinger = singer;
                _activeSingerSong = assigned;
                _activeSingerSongCheckedOut = false;
                if (await LoadKaraokeAsync(randomSong.FilePath))
                {
                    _keyChange = Math.Clamp(assigned.KeyChange, -6, 6);
                    KeyText.Text = $"{_keyChange:+0;-0;0}";
                    _pitchAudio.SetSemitones(_keyChange);
                    _cdgTiming.Set(SavedSync(assigned.FilePath, assigned.CdgSyncSeconds));
                    KaraokeNowText.Text = $"KAMIKAZE • {singer.SingerName} — {assigned.SongTitle}" +
                        (string.IsNullOrWhiteSpace(assigned.Artist) ? string.Empty : $" — {assigned.Artist}");
                    // Keep the random selection visually hidden until PLAY. The audience sees
                    // the Kamikaze announcement/background rather than a revealing CD+G title card.
                    _audience?.ClearKaraokeVisual();
                }
            }

            SearchStatus.Text = $"Kamikaze selected for {singer.SingerName} • press KAMIKAZE again for another random song";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            App.WriteDiagnostic("KAMIKAZE", ex.ToString());
            MessageBox.Show(ex.Message, "Kamikaze Karaoke", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _kamikazePickInProgress = false;
            if (KamikazeButton is not null)
            {
                KamikazeButton.Content = "KAMIKAZE";
                KamikazeButton.IsEnabled = true;
            }
        }
    }

    private async Task<SongRecord?> PickRandomKaraokeSongAsync(string? excludePath, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(_kamikazeFolderPath))
            return await PickFolderKaraokeSongAsync(excludePath, cancellationToken);

        // IMPORTANT: do not use BrowseAsync with a random OFFSET here. OFFSET + ORDER BY Artist
        // can walk/sort a huge part of a multi-million-row library and previously froze WPF's UI.
        // The repository now jumps to a random indexed song ID and reads only a tiny candidate window.
        var candidates = await Task.Run(
            () => _library.GetRandomCandidatesAsync("Karaoke", 96, cancellationToken),
            cancellationToken);

        if (candidates.Count == 0) return null;
        SongRecord? fallback = null;
        var checkedCount = 0;
        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(candidate.FilePath)) continue;
            if (!string.IsNullOrWhiteSpace(excludePath) && PathEqualsSafe(candidate.FilePath, excludePath)) continue;

            fallback ??= candidate;
            // File-system probes can stall on a disconnected network/USB path. Keep them off the UI
            // thread and bound the number of probes; LoadKaraokeAsync will provide the final validation.
            if (++checkedCount > 24) break;
            if (await FileExistsOffUiThreadAsync(candidate.FilePath, cancellationToken)) return candidate;
        }
        return fallback;
    }

    private static bool PathEqualsSafe(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    }

    private static async Task<bool> FileExistsOffUiThreadAsync(string path, CancellationToken cancellationToken)
    {
        // A local File.Exists is normally instant, but a dead network share/removable drive can block.
        // A 350 ms budget keeps Kamikaze responsive and simply moves on to another indexed candidate.
        var probe = Task.Run(() => File.Exists(path));
        var timeout = Task.Delay(350, cancellationToken);
        var completed = await Task.WhenAny(probe, timeout);
        if (completed != probe)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return false;
        }
        return await probe;
    }

    private async Task KaraokeCompletedAsync()
    {
        if (_karaokePreviewActive)
        {
            EndKaraokePreview();
            SearchStatus.Text = "Karaoke preview finished • music continues";
            return;
        }
        if (!_karaokePlaying && !_karaokePaused && !_karaokePresentationActive) return;
        CloseTempoEditor();
        SetKaraokeTempo(1);
        CancelKaraokeStopFade();
        RestoreKaraokePlaybackVolume();
        _pitchAudio.Stop();
        _karaokePlaying = false;
        _karaokeVisualTimer.Stop();
        _karaokePaused = false;
        UpdateQueueTimeEstimate();
        KaraokePauseButton.Content = "Ⅱ PAUSE";
        _karaokePresentationActive = false;
        _audience?.SetKaraokeActive(false);
        _audience?.ClearKaraokeVisual();

        var song = _activeSingerSong;
        if (song is not null)
        {
            try
            {
                // Singer history was written when PLAY started, so completion must not
                // create a duplicate row. Completion only persists the final per-track
                // key/CD+G preferences after any live adjustments made during the song.
                song.KeyChange = _keyChange;
                song.CdgSyncSeconds = _cdgTiming.OffsetSeconds;
                if (song.SongId is long songId)
                    await _library.SaveTrackPreferencesAsync(songId, song.KeyChange, song.CdgSyncSeconds, _lifetime.Token);
            }
            catch (Exception ex)
            {
                SearchStatus.Text = "Track preference save warning: " + ex.Message;
            }

            _activeSingerSongCheckedOut = false;
        }

        _activeSinger = null;
        _activeSingerSong = null;
        _activeSingerSongCheckedOut = false;
        UpdateAudienceNext();
        ResumeMusicAfterKaraoke();
        RefreshAudienceBroadcastStatusTest();
        ShowSingerCallUpForNextTest();
    }

    private void StartKaraokeVisualUpdates()
    {
        _karaokeVisualTimer.Interval = TimeSpan.FromMilliseconds(_karaokePackage?.Kind switch
        {
            KaraokePackageKind.CdgPair => 20,
            KaraokePackageKind.Video => 100,
            _ => 250
        });
        _karaokeVisualTimer.Start();
    }

    private void KaraokeVisualTimer_Tick()
    {
        if (!_karaokePlaying && (!_karaokePreviewActive || _karaokePreviewPaused)) return;
        if (!_karaokePreviewActive && _pitchAudio.IsLoaded && (DateTime.UtcNow - _lastPitchSyncUtc).TotalSeconds >= 2.0)
        {
            _lastPitchSyncUtc = DateTime.UtcNow;
            _pitchAudio.SyncTo(KaraokeMedia.Position);
        }

        if (_karaokePackage?.Kind == KaraokePackageKind.CdgPair)
        {
            RenderCdgAtCurrentPosition();
            return;
        }

        if (_karaokePackage?.Kind == KaraokePackageKind.Video && _audience is not null)
        {
            _audience.SyncVideo(KaraokeMedia.Position);
        }
    }

    private void RenderCdgAtCurrentPosition(bool force = false)
    {
        if (_cdgDecoder is null || _cdgBitmap is null) return;
        var graphicsTime = _cdgTiming.GetGraphicsTime(KaraokeMedia.Position);
        _cdgDecoder.Seek(graphicsTime);
        if (!force && _cdgDecoder.FrameVersion == _lastRenderedCdgVersion) return;

        var presentation = CaptureCdgPresentation();
        _cdgDecoder.CopyBgra32(_cdgFrameBuffer, presentation.Enabled ? presentation.BackgroundColour : null);
        _cdgBitmap.WritePixels(
            new Int32Rect(0, 0, CdgDecoder.Width, CdgDecoder.Height),
            _cdgFrameBuffer,
            CdgDecoder.Width * 4,
            0);
        _lastRenderedCdgVersion = _cdgDecoder.FrameVersion;
    }

    private void ApplyCurrentKaraokeVisualToAudience()
    {
        if (_audience is null) return;
        _audience.SetKaraokeTempo(_karaokeTempo);
        // Preparing a song is private to the host. A freshly loaded CD+G
        // frame or an unopened video is usually black and must not cover
        // the venue display or an already-running music video until Play.
        if (!_karaokePresentationActive && !_karaokePreviewActive)
        {
            _audience.ClearKaraokeVisual();
            return;
        }
        if (_karaokePackage?.Kind == KaraokePackageKind.CdgPair && _cdgBitmap is not null)
        {
            _audience.ShowCdg(_cdgBitmap);
        }
        else if (_karaokePackage?.Kind == KaraokePackageKind.Video)
        {
            _audience.LoadMutedVideo(_karaokePackage.PlaybackPath, LegacyMpegKaraoke.AppliesTo(_karaokePackage.SourcePath));
            if (_karaokePlaying || (_karaokePreviewActive && !_karaokePreviewPaused))
                _audience.PlayVideo(KaraokeMedia.Position);
        }
        else
        {
            _audience.ClearKaraokeVisual();
        }
    }

    private void DeckAAdd_Click(object sender, RoutedEventArgs e) => AddMusic(DeckAPlaylist);
    private void DeckBAdd_Click(object sender, RoutedEventArgs e) => AddMusic(DeckBPlaylist);

    private void AddMusic(ListBox list)
    {
        var d = new OpenFileDialog
        {
            Multiselect = true,
            Filter = "Music / video|*.mp3;*.wav;*.wma;*.m4a;*.aac;*.flac;*.ogg;*.aif;*.aiff;*.mp4;*.mkv;*.avi;*.wmv;*.mov;*.mpeg;*.mpg;*.m4v;*.vob;*.ts;*.m2ts;*.webm;*.divx|All files|*.*"
        };
        if (d.ShowDialog() != true) return;
        foreach (var f in d.FileNames) list.Items.Add(CreateMusicQueueItem(f));
        RenumberPlaylist(list);
        if (list.SelectedIndex < 0 && list.Items.Count > 0) list.SelectedIndex = 0;
    }

    private void DeckAPlay_Click(object sender, RoutedEventArgs e) => StartManualMusicDeck(MusicDeckId.Deck1);
    private void DeckBPlay_Click(object sender, RoutedEventArgs e) => StartManualMusicDeck(MusicDeckId.Deck2);

    private void DeckAShuffle_Click(object sender, RoutedEventArgs e) => ShuffleMusicDeck(MusicDeckId.Deck1);
    private void DeckBShuffle_Click(object sender, RoutedEventArgs e) => ShuffleMusicDeck(MusicDeckId.Deck2);

    private void ShuffleMusicDeck(MusicDeckId deck)
    {
        var list = PlaylistFor(deck);
        if (list.Items.Count < 2)
        {
            UpdateMusicAutomationStatus($"{DeckName(deck)} needs at least two tracks to shuffle");
            return;
        }

        var current = CurrentMusicItemFor(deck);
        var queued = list.Items.OfType<MusicQueueItem>()
            .Where(item => current is null || !ReferenceEquals(item, current))
            .ToList();
        if (queued.Count < 2)
        {
            UpdateMusicAutomationStatus($"{DeckName(deck)} has fewer than two queued tracks to shuffle");
            return;
        }

        for (var i = queued.Count - 1; i > 0; i--)
        {
            var j = Random.Shared.Next(i + 1);
            (queued[i], queued[j]) = (queued[j], queued[i]);
        }

        list.Items.Clear();
        if (current is not null) list.Items.Add(current);
        foreach (var item in queued) list.Items.Add(item);
        RenumberPlaylist(list);
        RecalculateMusicDeckOrder(deck);
        list.SelectedIndex = current is not null ? 0 : (list.Items.Count > 0 ? 0 : -1);
        UpdateMusicAutomationStatus($"{DeckName(deck)} shuffled • {queued.Count:N0} queued track(s) randomised");
    }

    private void StartManualMusicDeck(MusicDeckId deck)
    {
        if (_singleDeckMode && deck == MusicDeckId.Deck2)
        {
            UpdateMusicAutomationStatus("Deck 2 is a side list • drag tracks into Deck 1 to play them");
            return;
        }
        if (_karaokePresentationActive)
        {
            KaraokeStopForMusicResume();
        }
        if (IsDeckPaused(deck) && CurrentMusicItemFor(deck) is not null)
        {
            ResumePausedMusicDeck(deck);
            return;
        }

        CancelMusicTransitions();
        _musicSuspendedForKaraoke = false;
        _resumeMusicDeck = MusicDeckId.None;
        _resumeMusicIndex = -1;
        _resumeMusicItem = null;

        var list = PlaylistFor(deck);
        if (list.Items.Count == 0) return;
        var index = GetScheduledIndex(deck);
        if (index < 0) return;

        var other = Opposite(deck);
        if (!_singleDeckMode && DeckIsRunning(other) && !ManualMixEnabled)
            SetManualCrossfader(other == MusicDeckId.Deck2 ? 1 : 0);
        if (ManualMixEnabled)
        {
            _manualCrossfaderPosition ??= DeckIsRunning(other)
                ? (other == MusicDeckId.Deck2 ? 1 : 0)
                : (deck == MusicDeckId.Deck2 ? 1 : 0);
            ApplyManualCrossfader();
            if (StartDeckAt(deck, index, ManualGain(deck), makeActive: false))
            {
                SelectManualActiveDeck();
                UpdateMusicAutomationStatus($"{DeckName(deck)} playing • manual crossfade");
            }
            return;
        }
        StopDeck(other);
        SetDeckFadeFactor(other, 0);
        if (StartDeckAt(deck, index, 1.0, makeActive: true))
            UpdateMusicAutomationStatus($"{DeckName(deck)} playing");
    }

    private bool StartDeckAt(MusicDeckId deck, int index, double fadeFactor, bool makeActive, SmartMixPlan? smartPlan = null)
    {
        if (_singleDeckMode && deck == MusicDeckId.Deck2) return false;
        var list = PlaylistFor(deck);
        if (list.Items.Count == 0) return false;
        index = Math.Clamp(index, 0, list.Items.Count - 1);

        // Treat each music playlist as a live queue: the track that starts becomes
        // position #1, and the remaining order follows it. This keeps #1 meaningful
        // as NOW PLAYING while still allowing the user to drag the queue into any order.
        RotatePlaylistToIndex(list, index);
        index = 0;
        if (list.Items[index] is not MusicQueueItem item || string.IsNullOrWhiteSpace(item.FilePath)) return false;

        var cue = CueFor(deck);
        var startAt = cue.StartFor(item);
        var media = MediaFor(deck);
        media.OutputDeviceId = deck == MusicDeckId.Deck1 ? _soundRoutes.Deck1 : _soundRoutes.Deck2;
        if (TakeReadyCue(deck, item.FilePath)) media = MediaFor(deck);
        else if (!TryLoadStandardMedia(media, item.FilePath)) return false;
        CloseTempoEditor();
        double originalTempo = LoadTempo(item.FilePath);
        smartPlan ??= CreateSmartMixPlan(Opposite(deck), item, startAt.TotalSeconds, originalTempo);
        if (smartPlan?.BeatMatched == true) startAt = TimeSpan.FromSeconds(smartPlan.IncomingStart);
        media.Tempo = smartPlan?.BeatMatched == true ? smartPlan.IncomingTempo : originalTempo;
        RememberSmartTempo(deck, item, originalTempo, smartPlan);

        list.SelectedIndex = index;
        SetCurrentMusicItem(deck, item);
        WaveformFor(deck).FilePath = item.FilePath;
        WaveformFor(deck).Progress = item.Duration is TimeSpan duration && duration > TimeSpan.Zero ? startAt.TotalSeconds / duration.TotalSeconds : 0;
        cue.Select(null);
        // The started track is no longer an "unplayed" queue item, so persist the
        // remaining queue immediately even when it happened to already be row #1.
        MarkMusicDeckQueuesDirty();
        MarkMusicTrackPlayedThisSession(item.FilePath);
        TitleFor(deck).Text = string.IsNullOrWhiteSpace(item.Artist) ? item.DisplayTitle : $"{item.DisplayArtist} — {item.DisplayTitle}";
        SetCurrentIndexAndAdvance(deck, index);
        SetDeckPaused(deck, false);
        SetDeckFadeFactor(deck, fadeFactor);
        media.PlayFrom(startAt);
        if (!media.AudioIsPlaying)
        {
            item.IsNowPlaying = false;
            SetDeckFadeFactor(deck, 0);
            UpdateMusicAutomationStatus($"{DeckName(deck)} could not start • current music continues");
            return false;
        }
        if (MediaFileClassifier.Classify(item.FilePath) == HazzMediaKind.Video)
        {
            _audienceMusicVideoDeck = deck;
            _audience?.ShowMusicVideo(item.FilePath, startAt, playing: true);
        }
        else if (makeActive)
        {
            _audienceMusicVideoDeck = MusicDeckId.None;
            _audience?.ClearMusicVideo();
        }
        _ = RecordMusicPlaySafeAsync(deck, item);
        if (makeActive) _activeMusicDeck = deck;
        return true;
    }

    private bool TryLoadStandardMedia(RoutedMusicElement media, string path)
    {
        var kind = MediaFileClassifier.Classify(path);
        if (kind is HazzMediaKind.ZipKaraoke or HazzMediaKind.CdgGraphics)
        {
            MessageBox.Show("Use the Karaoke Deck for CD+G or ZIP karaoke packages.", "Hazz Karaoke Hoster");
            return false;
        }
        if (kind == HazzMediaKind.Unknown)
        {
            MessageBox.Show("That file type is not recognised by Hazz Karaoke Hoster.", "Hazz Karaoke Hoster");
            return false;
        }

        media.Stop();
        media.Source = new Uri(path);
        media.Tempo = LoadTempo(path);
        return true;
    }

    private void DeckAPause_Click(object sender, RoutedEventArgs e) => PauseDeck(MusicDeckId.Deck1);
    private void DeckAStop_Click(object sender, RoutedEventArgs e) => StopDeckFromButton(MusicDeckId.Deck1);
    private void DeckBPause_Click(object sender, RoutedEventArgs e) => PauseDeck(MusicDeckId.Deck2);
    private void DeckBStop_Click(object sender, RoutedEventArgs e) => StopDeckFromButton(MusicDeckId.Deck2);

    private void PauseDeck(MusicDeckId deck)
    {
        var current = CurrentMusicItemFor(deck);
        if (current is null)
        {
            UpdateMusicAutomationStatus($"{DeckName(deck)} has no playing track to pause");
            return;
        }

        if (IsDeckPaused(deck))
        {
            ResumePausedMusicDeck(deck);
            return;
        }

        var media = MediaFor(deck);
        SetPausedPosition(deck, media.AudioPosition);
        media.Pause();
        SetDeckPaused(deck, true);
        if (_audienceMusicVideoDeck == deck) _audience?.PauseMusicVideo();
        UpdateMusicAutomationStatus($"{DeckName(deck)} paused at {FormatClock(PausedPositionFor(deck))} • press Pause or Play to resume");
    }

    private void ResumePausedMusicDeck(MusicDeckId deck)
    {
        var media = MediaFor(deck);
        var resumeAt = PausedPositionFor(deck);
        if (!media.ResumePausedAudio()) media.PlayFrom(resumeAt);
        if (!media.AudioIsPlaying) { UpdateMusicAutomationStatus($"{DeckName(deck)} could not resume • check Sound Devices"); return; }
        SetDeckPaused(deck, false);
        if (CurrentMusicItemFor(deck) is { } item && MediaFileClassifier.Classify(item.FilePath) == HazzMediaKind.Video)
        {
            _audienceMusicVideoDeck = deck;
            _audience?.ShowMusicVideo(item.FilePath, resumeAt, playing: true);
        }
        if (ManualMixEnabled && _manualCrossfaderPosition.HasValue) ApplyManualCrossfader();
        else _activeMusicDeck = deck;
        UpdateMusicAutomationStatus($"{DeckName(deck)} resumed at {FormatClock(resumeAt)}");
    }

    private TimeSpan PausedPositionFor(MusicDeckId deck)
        => deck == MusicDeckId.Deck1 ? _deck1PausedPosition : _deck2PausedPosition;

    private void SetPausedPosition(MusicDeckId deck, TimeSpan position)
    {
        if (deck == MusicDeckId.Deck1) _deck1PausedPosition = position;
        else if (deck == MusicDeckId.Deck2) _deck2PausedPosition = position;
    }

    private static string FormatClock(TimeSpan time)
        => time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");

    private void StopDeckFromButton(MusicDeckId deck)
    {
        var transitionWasActive = _crossfadeActive || _musicFadeInResume;
        var other = Opposite(deck);
        CancelMusicTransitions();

        // Once a music track has actually started it is consumed from the live
        // playlist. STOP must not leave a played track sitting in the queue.
        StopDeck(deck);
        RemovePlayedMusicItemFromPlaylist(deck);
        SetDeckFadeFactor(deck, 0.0);
        if (transitionWasActive)
        {
            StopDeck(other);
            RemovePlayedMusicItemFromPlaylist(other);
            SetDeckFadeFactor(other, 0.0);
        }
        if (ManualMixEnabled && _manualCrossfaderPosition.HasValue) ApplyManualCrossfader();
        else if (_activeMusicDeck == deck || transitionWasActive) _activeMusicDeck = MusicDeckId.None;
        UpdateMusicAutomationStatus("Music stopped • played track removed from playlist");
    }

    private void DeckAVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (DeckAMedia != null) DeckAMedia.Volume = e.NewValue * _deck1FadeFactor;
    }

    private void DeckBVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (DeckBMedia != null) DeckBMedia.Volume = e.NewValue * _deck2FadeFactor;
    }

    private void CrossfadeSeconds_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (CrossfadeSecondsText is not null) CrossfadeSecondsText.Text = $"{e.NewValue:0.0}s";
    }

    private double CrossfadeSeconds => Math.Max(0.5, CrossfadeSecondsSlider?.Value ?? 4.0);

    private void FadeNow_Click(object sender, RoutedEventArgs e)
    {
        if (_singleDeckMode)
        {
            UpdateMusicAutomationStatus("Fade Now is unavailable in Single Deck mode");
            return;
        }
        if (_karaokePresentationActive || _musicSuspendedForKaraoke)
        {
            UpdateMusicAutomationStatus("FADE NOW unavailable while karaoke owns the audience output");
            return;
        }
        if (_crossfadeActive)
        {
            UpdateMusicAutomationStatus("Crossfade already in progress");
            return;
        }
        if (_activeMusicDeck == MusicDeckId.None)
        {
            UpdateMusicAutomationStatus("Start Deck 1 or Deck 2 first, then press FADE NOW");
            return;
        }

        var to = Opposite(_activeMusicDeck);
        if (DeckIsRunning(to))
        {
            UpdateMusicAutomationStatus("Both decks are running • drag the crossfader to mix them");
            return;
        }
        if (!HasTracks(to))
        {
            UpdateMusicAutomationStatus($"{DeckName(to)} has no queued music");
            return;
        }
        BeginCrossfade(_activeMusicDeck, to);
    }

    private void PlayMusic_Click(object sender, RoutedEventArgs e)
    {
        if (_quickSearchMusicActive || _quickSearchMusicFadeInActive)
            StopQuickSearchMusic(includeRegularDecks: true, updateStatus: false);

        if (!_musicSuspendedForKaraoke && !_karaokePresentationActive && _activeMusicDeck != MusicDeckId.None)
            return;

        if (_karaokePresentationActive || (!_karaokePreviewActive && KaraokeMedia.Position > TimeSpan.Zero))
            KaraokeStopForMusicResume();
        ResumeMusicAfterKaraoke(forceStart: true);
    }

    private void KaraokeStopForMusicResume(bool cancelPendingFade = true)
    {
        _karaokeStartCts?.Cancel();
        _silenceScanCts?.Cancel();
        CloseTempoEditor();
        SetKaraokeTempo(1);
        if (cancelPendingFade) CancelKaraokeStopFade();
        KaraokeMedia.Stop();
        _pitchAudio.Stop();
        _karaokePlaying = false;
        _karaokeVisualTimer.Stop();
        _karaokePaused = false;
        UpdateQueueTimeEstimate();
        KaraokePauseButton.Content = "Ⅱ PAUSE";
        _karaokePresentationActive = false;
        _audience?.SetKaraokeActive(false);
        _audience?.ClearKaraokeVisual();
        if (_cdgDecoder is not null)
        {
            _cdgDecoder.Reset();
            _lastRenderedCdgVersion = -1;
        }

        // Karaoke can be stopped before the automatic music fade-out has completed.
        // Consume any music tracks that had already started, exactly as the completed
        // fade-out path does, so Hazz never resumes/replays the interrupted track.
        FinalizeMusicSuspensionBeforeResume();

        ClearStartedSingerSongReference();
        UpdatePlayerTimeDisplays(force: true);
        UpdateAudienceNext();
    }

    private void FinalizeMusicSuspensionBeforeResume()
    {
        if (_musicSuspendedForKaraoke && _retainedMusicDeck != MusicDeckId.None) return;
        _musicFadeOutForKaraoke = false;
        _crossfadeActive = false;
        _crossfadeFrom = MusicDeckId.None;
        _crossfadeTo = MusicDeckId.None;

        foreach (var deck in new[] { MusicDeckId.Deck1, MusicDeckId.Deck2 })
        {
            if (CurrentMusicItemFor(deck) is null) continue;
            StopDeck(deck);
            RemovePlayedMusicItemFromPlaylist(deck);
        }

        SetDeckFadeFactor(MusicDeckId.Deck1, 0.0);
        SetDeckFadeFactor(MusicDeckId.Deck2, 0.0);
        _activeMusicDeck = MusicDeckId.None;
    }

    private void MusicAutomationTimer_Tick()
    {
        // Cue checks have their own one-second timer. Keep this fast timer for fades.
        if ((DateTime.UtcNow - _lastHostDisplayUpdate).TotalMilliseconds >= PerformanceProfile.HostDisplayMilliseconds)
        {
            _lastHostDisplayUpdate = DateTime.UtcNow;
            if (WindowState != WindowState.Minimized)
            {
                UpdatePlayerTimeDisplays(); RefreshDjControls(); UpdateFxFadeIndicators();
                UpdateIlluminatedButtons();
            }
        }
        UpdateSmartDjMix();

        if (_quickSearchMusicVideo && _quickSearchMusicActive && !_karaokePresentationActive)
        {
            _audience?.SetMusicTempo(QuickMusicMedia.Tempo);
            _audience?.SyncMusicVideo(QuickMusicMedia.Position);
        }
        else if (_audienceMusicVideoDeck != MusicDeckId.None && !_karaokePresentationActive && !IsDeckPaused(_audienceMusicVideoDeck))
        {
            _audience?.SetMusicTempo(MediaFor(_audienceMusicVideoDeck).Tempo);
            _audience?.SyncMusicVideo(MediaFor(_audienceMusicVideoDeck).Position);
        }
        if (_karaokeOnlyMode) return;
        if (_quickSearchMusicFadeInActive)
        {
            UpdateQuickSearchMusicFade();
            return;
        }
        if (_quickSearchMusicActive) return;
        if (_musicFadeOutForKaraoke)
        {
            UpdateMusicFadeOutForKaraoke();
            return;
        }

        if (_musicFadeInResume)
        {
            UpdateMusicFadeInResume();
            return;
        }

        if (_crossfadeActive)
        {
            UpdateCrossfade();
            return;
        }

        if (_musicSuspendedForKaraoke || AutoCrossfadeCheck?.IsChecked != true || _activeMusicDeck == MusicDeckId.None || IsDeckPaused(_activeMusicDeck))
            return;

        TryBeginAutomaticCrossfade();
    }

    private void UpdateDeckLedDisplays()
    {
        var now = DateTime.UtcNow;
        var elapsed = Math.Clamp((now - _lastLedUpdateUtc).TotalSeconds, 0, 0.2);
        _lastLedUpdateUtc = now;
        UpdateDeckLed(MusicDeckId.Deck1, DeckALedViewport, DeckALedText, DeckALedTransform, ref _deckALedX, ref _deckALedMessage, elapsed);
        UpdateDeckLed(MusicDeckId.Deck2, DeckBLedViewport, DeckBLedText, DeckBLedTransform, ref _deckBLedX, ref _deckBLedMessage, elapsed);
    }

    private void UpdateDeckLed(
        MusicDeckId deck,
        FrameworkElement viewport,
        TextBlock textBlock,
        TranslateTransform transform,
        ref double position,
        ref string previousMessage,
        double elapsed)
    {
        if (!viewport.IsVisible || WindowState == WindowState.Minimized) return;
        var viewportWidth = viewport.ActualWidth;
        if (double.IsNaN(viewportWidth) || viewportWidth <= 1) return;
        var item = CurrentMusicItemFor(deck);
        var deckNumber = deck == MusicDeckId.Deck1 ? 1 : 2;
        string message;
        if (item is null)
        {
            message = $"DECK {deckNumber} READY  •  LOAD MUSIC";
        }
        else
        {
            var state = IsDeckPaused(deck)
                ? "PAUSED"
                : (deck == MusicDeckId.Deck1 ? _deck1FadeFactor : _deck2FadeFactor) > 0.001
                    ? "NOW PLAYING"
                    : "CUED";
            message = $"{state}  •  {item.DisplayArtist}  —  {item.DisplayTitle}";
        }

        if (!string.Equals(message, previousMessage, StringComparison.Ordinal))
        {
            previousMessage = message;
            textBlock.Text = message + "     ◆     ";
            textBlock.Measure(new Size(double.PositiveInfinity, viewport.ActualHeight > 1 ? viewport.ActualHeight : 48));
            position = viewportWidth;
        }

        if (double.IsNaN(position)) position = viewportWidth;
        var textWidth = Math.Max(textBlock.ActualWidth, textBlock.DesiredSize.Width);
        if (double.IsNaN(textWidth) || textWidth <= 1)
        {
            textBlock.Measure(new Size(double.PositiveInfinity, 48));
            textWidth = textBlock.DesiredSize.Width;
            if (textWidth <= 1) return;
        }
        position -= 68 * Math.Max(0, elapsed);
        if (position < -textWidth) position = viewportWidth;
        transform.X = position;
    }

    private void UpdateIlluminatedButtons()
    {
        var deck1Playing = _deck1CurrentItem is not null && !_deck1Paused && _deck1FadeFactor > 0.001;
        var deck2Playing = _deck2CurrentItem is not null && !_deck2Paused && _deck2FadeFactor > 0.001;
        SetButtonActive(DeckAPlayButton, deck1Playing);
        SetButtonActive(DeckAPauseButton, _deck1CurrentItem is not null && _deck1Paused);
        SetButtonActive(DeckBPlayButton, deck2Playing);
        SetButtonActive(DeckBPauseButton, _deck2CurrentItem is not null && _deck2Paused);
        SetButtonActive(KaraokePreviewButton, _karaokePreviewActive);
        SetButtonActive(KaraokePlayButton, _karaokePlaying);
        SetButtonActive(KaraokePauseButton, _karaokePaused || (_karaokePreviewActive && _karaokePreviewPaused));
        SetButtonActive(TvDisplay2Button, _audience?.IsVisible == true);
        SetButtonActive(KamikazeButton, _kamikazePickInProgress);
        SetButtonActive(PlayMusicButton, (deck1Playing || deck2Playing) && !_karaokePresentationActive);
    }

    private static void SetButtonActive(Button? button, bool active)
    {
        if (button is null) return;
        var value = active ? "Active" : null;
        if (!Equals(button.Tag, value)) button.Tag = value;
    }

    private void TryBeginAutomaticCrossfade()
    {
        if (_singleDeckMode) return;
        var from = _activeMusicDeck;
        if (IsDeckPaused(from)) return;
        var next = Opposite(from);
        if (!DeckIsRunning(next) && HasTracks(next) && TrySmartAutomaticMix(from, next)) return;
        var media = MediaFor(from);
        if (!media.NaturalDuration.HasTimeSpan) return;

        var duration = media.NaturalDuration.TimeSpan;
        if (duration <= TimeSpan.Zero) return;
        var remaining = TimeSpan.FromTicks((long)((duration - media.Position).Ticks / media.Tempo));
        if (remaining.TotalSeconds <= 0 || remaining.TotalSeconds > CrossfadeSeconds) return;

        var to = Opposite(from);
        if (DeckIsRunning(to) || !HasTracks(to)) return;
        BeginCrossfade(from, to);
    }

    private readonly CrossfadeProgress _crossfadeProgress = new();
    private long _crossfadeLastTick;
    private double _crossfadeOutgoingStart = 1;

    private void BeginCrossfade(MusicDeckId from, MusicDeckId to)
    {
        if (_singleDeckMode) return;
        if (_crossfadeActive || from == MusicDeckId.None || to == MusicDeckId.None) return;
        var index = GetScheduledIndex(to);
        if (index < 0) return;
        var item = GetScheduledItem(to)!;
        var smartPlan = CreateSmartMixPlan(from, item, CueFor(to).StartFor(item).TotalSeconds, LoadTempo(item.FilePath));
        if (!StartDeckAt(to, index, 0.0, makeActive: false, smartPlan)) return;

        _crossfadeOutgoingStart = from == MusicDeckId.Deck1 ? _deck1FadeFactor : _deck2FadeFactor;
        CancelMusicTransitions();
        _runningSmartMix = smartPlan;
        _smartPhaseAligned = smartPlan?.BeatMatched != true;
        _smartFadeStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        _crossfadeProgress.Start(smartPlan?.FadeSeconds ?? CrossfadeSeconds);
        _crossfadeLastTick = System.Diagnostics.Stopwatch.GetTimestamp();
        _manualCrossfaderPosition = null;
        _runningCrossfadePreset = _crossfadePreset;
        _crossfadeFrom = from;
        _crossfadeTo = to;
        _crossfadeActive = true;
        _musicTransitionStartedUtc = DateTime.UtcNow;
        SetDeckFadeFactor(from, _crossfadeOutgoingStart);
        SetDeckFadeFactor(to, 0.0);
        UpdateMusicAutomationStatus($"Crossfading {DeckName(from)} → {DeckName(to)}");
    }

    private void UpdateCrossfade()
    {
        if (!MediaFor(_crossfadeTo).AudioIsPlaying)
        {
            var from = _crossfadeFrom;
            var to = _crossfadeTo;
            StopDeck(to);
            SetDeckFadeFactor(to, 0);
            SetDeckFadeFactor(from, _crossfadeOutgoingStart);
            _activeMusicDeck = from;
            CancelMusicTransitions();
            UpdateMusicAutomationStatus("Fade cancelled • incoming audio stopped; current deck continues");
            return;
        }
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!_smartPhaseAligned)
        {
            if (System.Diagnostics.Stopwatch.GetElapsedTime(_smartFadeStarted, now).TotalSeconds < 0.2) return;
            AlignSmartIncomingBeat(); _smartPhaseAligned = true; _crossfadeLastTick = now; return;
        }
        var progress = _crossfadeProgress.Advance(System.Diagnostics.Stopwatch.GetElapsedTime(_crossfadeLastTick, now));
        _crossfadeLastTick = now;
        var gains = _runningSmartMix?.BeatMatched == true ? SmartMixPlanner.Gains(progress) : CrossfadeCurve.Gains(_runningCrossfadePreset, progress);
        SetDeckFadeFactor(_crossfadeFrom, _crossfadeOutgoingStart * gains.Outgoing);
        SetDeckFadeFactor(_crossfadeTo, gains.Incoming);
        if (progress < 1.0) return;
        CompleteCrossfade();
    }

    private void CompleteCrossfade()
    {
        var from = _crossfadeFrom;
        var to = _crossfadeTo;
        StopDeck(from);
        AdvanceCompletedMusicItem(from);
        SetDeckFadeFactor(from, 0.0);
        SetDeckFadeFactor(to, 1.0);
        _activeMusicDeck = to;
        ReleaseSmartTempo(to);
        _runningSmartMix = null;
        _crossfadeActive = false;
        _crossfadeFrom = MusicDeckId.None;
        _crossfadeTo = MusicDeckId.None;
        UpdateMusicAutomationStatus($"{DeckName(to)} playing • next {DeckName(Opposite(to))}");
    }

    private void HandleMusicDeckEnded(MusicDeckId deck)
    {
        CloseTempoEditor();
        if (_musicSuspendedForKaraoke || _musicFadeOutForKaraoke)
        {
            if (deck == _retainedMusicDeck) _retainedMusicEnded = true;
            return;
        }

        if (_crossfadeActive)
        {
            if (deck == _crossfadeFrom) CompleteCrossfade();
            return;
        }

        if (ManualMixEnabled && _manualCrossfaderPosition.HasValue)
        {
            ClearMusicVideoForDeck(deck);
            AdvanceCompletedMusicItem(deck);
            ApplyManualCrossfader();
            UpdateMusicAutomationStatus($"{DeckName(deck)} finished • manual crossfade");
            return;
        }
        var other = Opposite(deck);
        if (DeckIsRunning(other))
        {
            ClearMusicVideoForDeck(deck);
            AdvanceCompletedMusicItem(deck);
            SetDeckFadeFactor(deck, 0);
            SetDeckFadeFactor(other, 1);
            _activeMusicDeck = other;
            return;
        }
        if (_activeMusicDeck != deck) return;
        ClearMusicVideoForDeck(deck);
        SetDeckFadeFactor(deck, 0.0);
        AdvanceCompletedMusicItem(deck);

        if (_singleDeckMode && deck == MusicDeckId.Deck1)
        {
            var nextIndex = GetScheduledIndex(MusicDeckId.Deck1);
            if (nextIndex >= 0 && StartDeckAt(MusicDeckId.Deck1, nextIndex, 1.0, makeActive: true))
            {
                UpdateMusicAutomationStatus("Deck 1 playing next queued track");
                return;
            }
            _activeMusicDeck = MusicDeckId.None;
            UpdateMusicAutomationStatus("Deck 1 playlist finished");
            return;
        }

        if (AutoCrossfadeCheck?.IsChecked == true)
        {
            var nextDeck = HasTracks(Opposite(deck)) ? Opposite(deck) : deck;
            var index = GetScheduledIndex(nextDeck);
            if (index >= 0 && StartDeckAt(nextDeck, index, 1.0, makeActive: true))
            {
                UpdateMusicAutomationStatus($"{DeckName(nextDeck)} playing");
                return;
            }
        }

        _activeMusicDeck = MusicDeckId.None;
        UpdateMusicAutomationStatus("Music finished");
    }

    private void HandleMusicDeckFailed(MusicDeckId deck, Exception? error)
    {
        if (_musicSuspendedForKaraoke) { if (deck == _retainedMusicDeck) _retainedMusicEnded = true; return; }
        ClearMusicVideoForDeck(deck);
        BrokenMediaRegistry.Mark((deck == MusicDeckId.Deck1 ? _deck1CurrentItem : _deck2CurrentItem)?.FilePath, error?.Message ?? "Music playback failed");
        UpdateMusicAutomationStatus($"{DeckName(deck)} playback error");
        MessageBox.Show(error?.Message ?? $"{DeckName(deck)} could not play that file with the installed Windows codecs.",
            "Music Playback Error", MessageBoxButton.OK, MessageBoxImage.Error);

        if (_crossfadeActive && deck == _crossfadeTo)
        {
            StopDeck(_crossfadeTo);
            RemovePlayedMusicItemFromPlaylist(_crossfadeTo);
            SetDeckFadeFactor(_crossfadeTo, 0.0);
            SetDeckFadeFactor(_crossfadeFrom, 1.0);
            _activeMusicDeck = _crossfadeFrom;
            _crossfadeActive = false;
            _crossfadeFrom = MusicDeckId.None;
            _crossfadeTo = MusicDeckId.None;
            UpdateMusicAutomationStatus($"Crossfade cancelled • {DeckName(_activeMusicDeck)} continues");
            return;
        }

        HandleMusicDeckEnded(deck);
    }

    private void BeginMusicFadeForKaraoke()
    {
        if (_karaokeOnlyMode) return;
        if (_musicSuspendedForKaraoke) return;

        CaptureMusicResumeTarget();
        CaptureRetainedMusic();
        _manualCrossfaderPosition = null;
        _musicSuspendedForKaraoke = true;
        _musicFadeInResume = false;
        _musicFadeOutForKaraoke = _activeMusicDeck != MusicDeckId.None || _crossfadeActive;
        _fadeOutStartDeck1 = _deck1FadeFactor;
        _fadeOutStartDeck2 = _deck2FadeFactor;
        _musicTransitionStartedUtc = DateTime.UtcNow;
        _crossfadeActive = false;
        _crossfadeFrom = MusicDeckId.None;
        _crossfadeTo = MusicDeckId.None;

        if (_musicFadeOutForKaraoke)
            UpdateMusicAutomationStatus("Karaoke started • fading music");
        else
            UpdateMusicAutomationStatus("Karaoke playing • next music remembered");
    }

    private void CaptureMusicResumeTarget()
    {
        _resumeMusicDeck = MusicDeckId.None;
        _resumeMusicIndex = -1;
        _resumeMusicItem = null;

        // Karaoke Focus and Single Deck mode intentionally make Deck 2 a holding list.
        // Never capture that non-playable side list as the post-karaoke resume target.
        if (_singleDeckMode)
        {
            if (HasTracks(MusicDeckId.Deck1))
            {
                _resumeMusicDeck = MusicDeckId.Deck1;
                _resumeMusicItem = GetScheduledItem(MusicDeckId.Deck1);
                _resumeMusicIndex = _resumeMusicItem is null ? -1 : PlaylistFor(MusicDeckId.Deck1).Items.IndexOf(_resumeMusicItem);
            }
            return;
        }

        // During an active crossfade both current tracks have already started and
        // will therefore be consumed when karaoke takes over. Resume from the next
        // still-unplayed item on the incoming deck instead of replaying either one.
        if (_crossfadeActive && _crossfadeTo != MusicDeckId.None)
        {
            var incoming = _crossfadeTo;
            var next = GetScheduledItem(incoming);
            if (next is not null && !ReferenceEquals(next, CurrentMusicItemFor(incoming)))
            {
                _resumeMusicDeck = incoming;
                _resumeMusicItem = next;
                _resumeMusicIndex = PlaylistFor(incoming).Items.IndexOf(next);
                return;
            }
        }

        if (_activeMusicDeck != MusicDeckId.None)
        {
            var preferred = Opposite(_activeMusicDeck);
            if (HasTracks(preferred))
            {
                _resumeMusicDeck = preferred;
                _resumeMusicItem = GetScheduledItem(preferred);
                _resumeMusicIndex = _resumeMusicItem is null ? -1 : PlaylistFor(preferred).Items.IndexOf(_resumeMusicItem);
            }
            else
            {
                _resumeMusicDeck = _activeMusicDeck;
                _resumeMusicItem = GetScheduledItem(_activeMusicDeck);
                _resumeMusicIndex = _resumeMusicItem is null ? -1 : PlaylistFor(_activeMusicDeck).Items.IndexOf(_resumeMusicItem);
            }
            return;
        }

        if (HasTracks(MusicDeckId.Deck1))
        {
            _resumeMusicDeck = MusicDeckId.Deck1;
            _resumeMusicItem = GetScheduledItem(MusicDeckId.Deck1);
            _resumeMusicIndex = _resumeMusicItem is null ? -1 : PlaylistFor(MusicDeckId.Deck1).Items.IndexOf(_resumeMusicItem);
        }
        else if (HasTracks(MusicDeckId.Deck2))
        {
            _resumeMusicDeck = MusicDeckId.Deck2;
            _resumeMusicItem = GetScheduledItem(MusicDeckId.Deck2);
            _resumeMusicIndex = _resumeMusicItem is null ? -1 : PlaylistFor(MusicDeckId.Deck2).Items.IndexOf(_resumeMusicItem);
        }
    }

    private void UpdateMusicFadeOutForKaraoke()
    {
        var progress = TransitionProgress();
        SetDeckFadeFactor(MusicDeckId.Deck1, _fadeOutStartDeck1 * (1.0 - progress));
        SetDeckFadeFactor(MusicDeckId.Deck2, _fadeOutStartDeck2 * (1.0 - progress));
        if (progress < 1.0) return;
        if (FinishRetainedMusicFade()) return;

        StopDeck(MusicDeckId.Deck1);
        StopDeck(MusicDeckId.Deck2);
        RemovePlayedMusicItemFromPlaylist(MusicDeckId.Deck1);
        RemovePlayedMusicItemFromPlaylist(MusicDeckId.Deck2);
        SetDeckFadeFactor(MusicDeckId.Deck1, 0.0);
        SetDeckFadeFactor(MusicDeckId.Deck2, 0.0);
        _activeMusicDeck = MusicDeckId.None;
        _musicFadeOutForKaraoke = false;
        UpdateMusicAutomationStatus("Karaoke playing • music queued for return");
    }

    private void ResumeMusicAfterKaraoke(bool forceStart = false, double? fadeInSeconds = null)
    {
        if (_karaokeOnlyMode)
        {
            _musicSuspendedForKaraoke = false;
            _musicFadeOutForKaraoke = false;
            _musicFadeInResume = false;
            return;
        }
        if (!_musicSuspendedForKaraoke && !forceStart) return;
        if (_musicFadeInResume) return;
        if (ResumeRetainedMusic(fadeInSeconds)) return;

        _musicFadeOutForKaraoke = false;
        StopDeck(MusicDeckId.Deck1);
        StopDeck(MusicDeckId.Deck2);
        SetDeckFadeFactor(MusicDeckId.Deck1, 0.0);
        SetDeckFadeFactor(MusicDeckId.Deck2, 0.0);

        var deck = _resumeMusicDeck;
        var index = -1;

        // A saved/recovered resume target from an older build may still point at Deck 2.
        // In single-deck layouts Deck 2 is a side list and StartDeckAt deliberately refuses it,
        // so normalise the handoff back to the playable Deck 1 before validating the index.
        if (_singleDeckMode && deck == MusicDeckId.Deck2)
        {
            deck = MusicDeckId.Deck1;
            _resumeMusicItem = GetScheduledItem(MusicDeckId.Deck1);
            _resumeMusicIndex = _resumeMusicItem is null ? -1 : PlaylistFor(MusicDeckId.Deck1).Items.IndexOf(_resumeMusicItem);
        }

        if (deck != MusicDeckId.None && _resumeMusicItem is not null)
            index = PlaylistFor(deck).Items.IndexOf(_resumeMusicItem);
        if (index < 0) index = _resumeMusicIndex;
        if (deck == MusicDeckId.None || !HasTracks(deck) || index < 0 || index >= PlaylistFor(deck).Items.Count)
        {
            deck = HasTracks(MusicDeckId.Deck1)
                ? MusicDeckId.Deck1
                : !_singleDeckMode && HasTracks(MusicDeckId.Deck2) ? MusicDeckId.Deck2 : MusicDeckId.None;
            index = deck == MusicDeckId.None ? -1 : GetScheduledIndex(deck);
        }

        if (deck == MusicDeckId.None || index < 0)
        {
            _musicSuspendedForKaraoke = false;
            UpdateMusicAutomationStatus("No music queued");
            return;
        }

        if (!StartDeckAt(deck, index, 0.0, makeActive: true))
        {
            _musicSuspendedForKaraoke = false;
            return;
        }

        _musicSuspendedForKaraoke = false;
        _musicResumeFadeSeconds = Math.Max(0.1, fadeInSeconds ?? CrossfadeSeconds);
        _musicFadeInResume = true;
        _musicTransitionStartedUtc = DateTime.UtcNow;
        _resumeMusicDeck = MusicDeckId.None;
        _resumeMusicIndex = -1;
        _resumeMusicItem = null;
        UpdateMusicAutomationStatus($"Resuming with {DeckName(deck)} • {_musicResumeFadeSeconds:0.0}s fade in");
    }

    private void UpdateMusicFadeInResume()
    {
        var progress = Math.Clamp((DateTime.UtcNow - _musicTransitionStartedUtc).TotalSeconds / _musicResumeFadeSeconds, 0.0, 1.0);
        if (_activeMusicDeck != MusicDeckId.None) SetDeckFadeFactor(_activeMusicDeck, progress);
        if (progress < 1.0) return;
        _musicFadeInResume = false;
        UpdateMusicAutomationStatus($"{DeckName(_activeMusicDeck)} playing");
    }

    private double TransitionProgress()
        => Math.Clamp((DateTime.UtcNow - _musicTransitionStartedUtc).TotalSeconds / CrossfadeSeconds, 0.0, 1.0);

    private void CancelMusicTransitions()
    {
        _runningSmartMix = null;
        _crossfadeActive = false;
        _musicFadeOutForKaraoke = false;
        _musicFadeInResume = false;
        _crossfadeFrom = MusicDeckId.None;
        _crossfadeTo = MusicDeckId.None;
    }

    private void StopDeck(MusicDeckId deck)
    {
        if (deck == MusicDeckId.None) return;
        CloseTempoEditor();
        MediaFor(deck).Stop();
        ClearMusicVideoForDeck(deck);
        var current = CurrentMusicItemFor(deck);
        if (current is not null) current.IsNowPlaying = false;
        SetDeckPaused(deck, false);
    }

    private void ApplyCurrentMusicVideoToAudience()
    {
        if (_audience is null) return;
        var deck = _audienceMusicVideoDeck != MusicDeckId.None ? _audienceMusicVideoDeck : _activeMusicDeck;
        var item = CurrentMusicItemFor(deck);
        if (deck != MusicDeckId.None && item is not null && MediaFileClassifier.Classify(item.FilePath) == HazzMediaKind.Video)
        {
            _audienceMusicVideoDeck = deck;
            _audience.ShowMusicVideo(item.FilePath, MediaFor(deck).Position, !IsDeckPaused(deck));
            return;
        }
        _audienceMusicVideoDeck = MusicDeckId.None;
        _audience.ClearMusicVideo();
    }

    private void ClearMusicVideoForDeck(MusicDeckId deck)
    {
        if (_audienceMusicVideoDeck != deck) return;
        _audienceMusicVideoDeck = MusicDeckId.None;
        _audience?.ClearMusicVideo();
    }

    private void SetDeckPaused(MusicDeckId deck, bool paused)
    {
        if (deck == MusicDeckId.Deck1)
        {
            _deck1Paused = paused;
            if (DeckAPauseButton is not null) DeckAPauseButton.Content = paused ? "▶ RESUME" : "Ⅱ PAUSE";
            if (!paused) _deck1PausedPosition = TimeSpan.Zero;
        }
        else if (deck == MusicDeckId.Deck2)
        {
            _deck2Paused = paused;
            if (DeckBPauseButton is not null) DeckBPauseButton.Content = paused ? "▶ RESUME" : "Ⅱ PAUSE";
            if (!paused) _deck2PausedPosition = TimeSpan.Zero;
        }
    }

    private bool IsDeckPaused(MusicDeckId deck)
        => deck == MusicDeckId.Deck1 ? _deck1Paused : deck == MusicDeckId.Deck2 && _deck2Paused;

    private void SetDeckFadeFactor(MusicDeckId deck, double factor)
    {
        factor = Math.Clamp(factor, 0.0, 1.0);
        if (deck == MusicDeckId.Deck1)
        {
            _deck1FadeFactor = factor;
            if (DeckAMedia is not null) DeckAMedia.Volume = DeckAVolume.Value * factor;
        }
        else if (deck == MusicDeckId.Deck2)
        {
            _deck2FadeFactor = factor;
            if (DeckBMedia is not null) DeckBMedia.Volume = DeckBVolume.Value * factor;
        }
        UpdateVisualCrossfader();
    }

    private double? _manualCrossfaderPosition;

    private bool ManualMixEnabled => !_singleDeckMode && AutoCrossfadeCheck?.IsChecked == false;
    private bool DeckIsRunning(MusicDeckId deck)
        => CurrentMusicItemFor(deck)?.IsNowPlaying == true && !IsDeckPaused(deck);
    private double ManualGain(MusicDeckId deck)
        => deck == MusicDeckId.Deck2 ? _manualCrossfaderPosition!.Value : 1 - _manualCrossfaderPosition!.Value;

    private void AutoCrossfade_Checked(object sender, RoutedEventArgs e)
        => _manualCrossfaderPosition = null;

    private void ManualCrossfader_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _updatingVisualCrossfader || _singleDeckMode) return;
        if (_karaokePresentationActive || _musicSuspendedForKaraoke || _musicFadeInResume ||
            _quickSearchMusicActive || _quickSearchMusicFadeInActive)
        {
            UpdateVisualCrossfader();
            return;
        }

        SetManualCrossfader(e.NewValue / 100);
    }

    private void SetManualCrossfader(double position)
    {
        CancelMusicTransitions();
        AutoCrossfadeCheck.IsChecked = false;
        _manualCrossfaderPosition = Math.Clamp(position, 0, 1);
        ApplyManualCrossfader();
    }

    private void ApplyManualCrossfader()
    {
        _updatingVisualCrossfader = true;
        try
        {
            SetDeckFadeFactor(MusicDeckId.Deck1, ManualGain(MusicDeckId.Deck1));
            SetDeckFadeFactor(MusicDeckId.Deck2, ManualGain(MusicDeckId.Deck2));
        }
        finally { _updatingVisualCrossfader = false; }
        SelectManualActiveDeck();
        UpdateVisualCrossfader();
    }

    private void SelectManualActiveDeck()
    {
        var preferred = _manualCrossfaderPosition >= 0.5 ? MusicDeckId.Deck2 : MusicDeckId.Deck1;
        var other = Opposite(preferred);
        _activeMusicDeck = DeckIsRunning(preferred) ? preferred
            : DeckIsRunning(other) ? other
            : IsDeckPaused(preferred) ? preferred
            : IsDeckPaused(other) ? other : MusicDeckId.None;
    }

    private void UpdateVisualCrossfader()
    {
        if (VisualCrossfaderSlider is null || CrossfaderPositionText is null || _updatingVisualCrossfader) return;

        var total = _deck1FadeFactor + _deck2FadeFactor;
        if (total <= 0.0001)
        {
            CrossfaderPositionText.Text = "MUSIC MUTED";
            return;
        }

        var deck1Share = _deck1FadeFactor / total;
        var deck2Share = _deck2FadeFactor / total;
        _updatingVisualCrossfader = true;
        try
        {
            VisualCrossfaderSlider.Value = deck2Share * 100.0;
            CrossfaderPositionText.Text = $"D1 {deck1Share * 100:0}%  •  D2 {deck2Share * 100:0}%";
        }
        finally
        {
            _updatingVisualCrossfader = false;
        }
    }

    private static void RotatePlaylistToIndex(ListBox list, int index)
    {
        if (list.Items.Count <= 1 || index <= 0 || index >= list.Items.Count)
        {
            RenumberPlaylist(list);
            return;
        }

        var leading = new List<object>(index);
        for (var i = 0; i < index; i++)
        {
            var item = list.Items[0]!;
            list.Items.RemoveAt(0);
            leading.Add(item);
        }
        foreach (var item in leading) list.Items.Add(item);
        RenumberPlaylist(list);
    }

    private void AdvanceCompletedMusicItem(MusicDeckId deck)
    {
        // Played tracks leave the live deck playlist permanently. They remain in
        // Music Play History and the session-played set, but are never moved to
        // the bottom of the live queue.
        RemovePlayedMusicItemFromPlaylist(deck);
    }

    private void RemovePlayedMusicItemFromPlaylist(MusicDeckId deck)
    {
        if (deck == MusicDeckId.None) return;
        var list = PlaylistFor(deck);
        var current = CurrentMusicItemFor(deck);
        if (current is not null)
        {
            current.IsNowPlaying = false;
            if (list.Items.Contains(current)) list.Items.Remove(current);
        }

        if (deck == MusicDeckId.Deck1)
        {
            _deck1CurrentItem = null;
            _deck1CurrentIndex = -1;
            _deck1NextIndex = 0;
        }
        else
        {
            _deck2CurrentItem = null;
            _deck2CurrentIndex = -1;
            _deck2NextIndex = 0;
        }

        WaveformFor(deck).FilePath = null;
        WaveformFor(deck).Progress = 0;

        RenumberPlaylist(list);
        if (list.Items.Count > 0) list.SelectedIndex = 0;
        else list.SelectedIndex = -1;
    }

    private MusicQueueItem CreateMusicQueueItem(SongRecord song)
    {
        var item = MusicQueueItem.FromSong(song);
        item.IsPlayedThisSession = _musicPlayedThisSession.Contains(item.FilePath);
        _ = RefreshMusicTagsSafeAsync(item);
        if (item.Duration is null || item.Duration <= TimeSpan.Zero)
            _ = HydrateMusicQueueItemDurationAsync(item);
        return item;
    }

    private MusicQueueItem CreateMusicQueueItem(string path)
    {
        var item = MusicQueueItem.FromPath(path);
        item.IsPlayedThisSession = _musicPlayedThisSession.Contains(item.FilePath);
        _ = RefreshMusicTagsSafeAsync(item);
        _ = HydrateMusicQueueItemDurationAsync(item);
        return item;
    }

    private async Task HydrateMusicQueueItemDurationAsync(MusicQueueItem item)
    {
        try
        {
            if (item.Duration is TimeSpan existing && existing > TimeSpan.Zero) return;

            SongRecord? song = null;
            if (!string.IsNullOrWhiteSpace(item.FilePath))
                song = await _library.FindByFilePathAsync(item.FilePath, _lifetime.Token);

            if (song?.DurationSeconds is double cached && cached > 0)
            {
                item.Duration = TimeSpan.FromSeconds(cached);
                return;
            }

            var seconds = await MediaDurationProbe.TryReadSecondsAsync(item.FilePath, _lifetime.Token);
            if (seconds is not double duration || duration <= 0) return;

            item.Duration = TimeSpan.FromSeconds(duration);
            if (song is not null)
            {
                try { await _library.SaveDurationAsync(song.Id, duration, _lifetime.Token); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { App.WriteDiagnostic("MUSIC DURATION CACHE", ex.ToString()); }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { App.WriteDiagnostic("MUSIC DURATION", ex.ToString()); }
    }

    private void MarkMusicTrackPlayedThisSession(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        _musicPlayedThisSession.Add(path);
        RefreshSessionPlayedColours();
    }

    private void RefreshSessionPlayedColours()
    {
        foreach (var list in new[] { DeckAPlaylist, DeckBPlaylist })
            foreach (var item in list.Items.OfType<MusicQueueItem>())
                item.IsPlayedThisSession = _musicPlayedThisSession.Contains(item.FilePath);
    }

    private MusicQueueItem? CurrentMusicItemFor(MusicDeckId deck)
        => deck == MusicDeckId.Deck1 ? _deck1CurrentItem : deck == MusicDeckId.Deck2 ? _deck2CurrentItem : null;

    private void SetCurrentMusicItem(MusicDeckId deck, MusicQueueItem item)
    {
        var previous = CurrentMusicItemFor(deck);
        if (previous is not null && !ReferenceEquals(previous, item)) previous.IsNowPlaying = false;
        item.IsNowPlaying = true;
        if (deck == MusicDeckId.Deck1) _deck1CurrentItem = item;
        else if (deck == MusicDeckId.Deck2) _deck2CurrentItem = item;
        RenumberPlaylist(PlaylistFor(deck));
        _ = RefreshMusicTagsSafeAsync(item);
    }

    private async Task RefreshMusicTagsSafeAsync(MusicQueueItem item)
    {
        try
        {
            await item.RefreshTagsAsync();
            item.IsFavourite = await Task.Run(() => MusicFavourites.Default.Contains(item.FilePath));
            foreach (var deck in new[] { MusicDeckId.Deck1, MusicDeckId.Deck2 })
                if (ReferenceEquals(CurrentMusicItemFor(deck), item))
                    TitleFor(deck).Text = string.IsNullOrWhiteSpace(item.Artist) ? item.DisplayTitle : $"{item.DisplayArtist} — {item.DisplayTitle}";
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Music tags: {ex.Message}"); }
    }

    private void UpdateOpenedMusicMetadata(MusicDeckId deck)
    {
        var item = CurrentMusicItemFor(deck);
        if (item is null) return;
        var duration = MediaDuration(MediaFor(deck));
        if (duration > TimeSpan.Zero) item.Duration = duration;
    }

    private async Task RecordMusicPlaySafeAsync(MusicDeckId deck, MusicQueueItem item)
    {
        try
        {
            // Allow MediaElement a moment to expose NaturalDuration so the history entry
            // can include it when the installed codec provides it.
            await Task.Delay(250, _lifetime.Token);
            var duration = item.Duration;
            if ((duration is null || duration <= TimeSpan.Zero) && ReferenceEquals(CurrentMusicItemFor(deck), item))
            {
                var mediaDuration = MediaDuration(MediaFor(deck));
                if (mediaDuration > TimeSpan.Zero)
                {
                    item.Duration = mediaDuration;
                    duration = mediaDuration;
                }
            }
            await _musicPlaylists.RecordMusicPlayAsync(
                DeckName(deck),
                Math.Max(1, item.Number),
                item.SongId,
                item.FilePath,
                item.Artist,
                item.DisplayTitle,
                DateTimeOffset.Now,
                duration?.TotalSeconds,
                _lifetime.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Dispatcher.Invoke(() => UpdateMusicAutomationStatus("Music history warning: " + ex.Message));
        }
    }

    private static void RenumberPlaylist(ListBox list)
    {
        for (var i = 0; i < list.Items.Count; i++)
            if (list.Items[i] is MusicQueueItem item) item.Number = i + 1;
    }

    private void RecalculateMusicDeckOrder(MusicDeckId deck)
    {
        var list = PlaylistFor(deck);
        RenumberPlaylist(list);
        var current = CurrentMusicItemFor(deck);
        var currentIndex = current is null ? -1 : list.Items.IndexOf(current);
        if (deck == MusicDeckId.Deck1)
        {
            _deck1CurrentIndex = currentIndex;
            _deck1NextIndex = list.Items.Count == 0 ? 0 : currentIndex >= 0 ? (currentIndex + 1) % list.Items.Count : 0;
        }
        else if (deck == MusicDeckId.Deck2)
        {
            _deck2CurrentIndex = currentIndex;
            _deck2NextIndex = list.Items.Count == 0 ? 0 : currentIndex >= 0 ? (currentIndex + 1) % list.Items.Count : 0;
        }
    }

    private void SetCurrentIndexAndAdvance(MusicDeckId deck, int index)
    {
        var count = PlaylistFor(deck).Items.Count;
        if (deck == MusicDeckId.Deck1)
        {
            _deck1CurrentIndex = index;
            _deck1NextIndex = count == 0 ? 0 : (index + 1) % count;
        }
        else
        {
            _deck2CurrentIndex = index;
            _deck2NextIndex = count == 0 ? 0 : (index + 1) % count;
        }
    }

    private int GetScheduledIndex(MusicDeckId deck)
    {
        if (deck == MusicDeckId.None) return -1;
        return MusicDeckCue.NextIndex(PlaylistFor(deck).Items.OfType<MusicQueueItem>(), CurrentMusicItemFor(deck));
    }

    private MusicQueueItem? GetScheduledItem(MusicDeckId deck)
    {
        var index = GetScheduledIndex(deck);
        return index >= 0 && index < PlaylistFor(deck).Items.Count
            ? PlaylistFor(deck).Items[index] as MusicQueueItem
            : null;
    }

    private int CurrentIndexFor(MusicDeckId deck)
        => deck == MusicDeckId.Deck1 ? _deck1CurrentIndex : deck == MusicDeckId.Deck2 ? _deck2CurrentIndex : -1;

    private bool HasTracks(MusicDeckId deck) => deck != MusicDeckId.None && PlaylistFor(deck).Items.Count > 0;
    private static MusicDeckId Opposite(MusicDeckId deck) => deck == MusicDeckId.Deck1 ? MusicDeckId.Deck2 : deck == MusicDeckId.Deck2 ? MusicDeckId.Deck1 : MusicDeckId.None;
    private string DeckName(MusicDeckId deck) => deck == MusicDeckId.Deck1 ? "Deck 1" : deck == MusicDeckId.Deck2 ? (_singleDeckMode ? "Side List" : "Deck 2") : "Music";

    private ListBox PlaylistFor(MusicDeckId deck) => deck == MusicDeckId.Deck1 ? DeckAPlaylist : DeckBPlaylist;
    private RoutedMusicElement MediaFor(MusicDeckId deck) => deck == MusicDeckId.Deck1 ? DeckAMedia : DeckBMedia;
    private TextBlock TitleFor(MusicDeckId deck) => deck == MusicDeckId.Deck1 ? DeckATitle : DeckBTitle;
    private MusicWaveform WaveformFor(MusicDeckId deck) => deck == MusicDeckId.Deck1 ? DeckAWaveform : DeckBWaveform;

    private void UpdateMusicAutomationStatus(string text)
    {
        if (MusicAutomationStatus is not null) MusicAutomationStatus.Text = text;
    }

    private async void RescanWatchedFolders_Click(object sender, RoutedEventArgs e)
    {
        if (_importCts is not null)
        {
            MessageBox.Show("A library import/rescan is already running.", "Library Rescan");
            return;
        }

        var roots = await _libraryRoots.GetRootsAsync(_lifetime.Token);
        var existing = roots.Where(x => Directory.Exists(x.Path)).ToArray();
        if (existing.Length == 0)
        {
            MessageBox.Show("No watched library folders are configured yet. Use IMPORT > Import Karaoke Folders, Import Music Folders or Import Music Video Folders first.",
                "Library Rescan", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var go = MessageBox.Show(
            $"Rescan {existing.Length:N0} watched folder(s) for new or changed tracks?\n\nThis runs in the background and updates existing records rather than rebuilding the Hazz database.",
            "Rescan Watched Folders", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (go != MessageBoxResult.Yes) return;

        _importCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        CancelImportButton.Visibility = Visibility.Visible;
        try
        {
            var token = _importCts.Token;
            long indexed = 0, scanned = 0, errors = 0;
            foreach (var group in existing.GroupBy(x => x.MediaKind, StringComparer.OrdinalIgnoreCase))
            {
                var mode = string.Equals(group.Key, "Music", StringComparison.OrdinalIgnoreCase) ? LibraryImportMode.Music
                    : string.Equals(group.Key, "MusicVideo", StringComparison.OrdinalIgnoreCase) ? LibraryImportMode.MusicVideo
                    : string.Equals(group.Key, "Auto", StringComparison.OrdinalIgnoreCase) ? LibraryImportMode.Auto : LibraryImportMode.Karaoke;
                var rootPaths = group.Select(x => x.Path).ToArray();
                var progress = new Progress<LibraryImportProgress>(p =>
                    SearchStatus.Text = $"Rescanning {group.Key.ToLowerInvariant()} • {p.FilesScanned:N0} examined • {p.RecordsImported:N0} indexed/updated");
                var result = await Task.Run(async () =>
                    await _libraryImporter.ImportAsync(new LibraryImportOptions(rootPaths, mode, true), progress, token), token);
                indexed += result.RecordsImported;
                scanned += result.FilesScanned;
                errors += result.Errors;
            }
            await RefreshLibraryCountsAsync();
            await RefreshLibraryAutoWatchAsync();
            SearchStatus.Text = $"Rescan complete • {indexed:N0} indexed/updated";
            MessageBox.Show($"Watched-folder rescan complete.\n\nFiles examined: {scanned:N0}\nTracks indexed/updated: {indexed:N0}\nErrors: {errors:N0}",
                "Library Rescan", MessageBoxButton.OK, errors == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (OperationCanceledException) { SearchStatus.Text = "Library rescan cancelled"; }
        catch (Exception ex)
        {
            SearchStatus.Text = "Library rescan error";
            MessageBox.Show(ex.Message, "Library Rescan Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _importCts?.Dispose();
            _importCts = null;
            CancelImportButton.Visibility = Visibility.Collapsed;
        }
    }

    private async void ImportKarmaLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (_importCts is not null)
        {
            MessageBox.Show("A library import is already running.", "Karma Library Import");
            return;
        }

        var dlg = new OpenFileDialog
        {
            Title = "Select Karma karaoke database",
            Filter = "Karma database|*.kdb;*.mdb;*.accdb|All files|*.*"
        };
        if (dlg.ShowDialog() != true) return;

        _importCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        CancelImportButton.Visibility = Visibility.Visible;
        try
        {
            var token = _importCts.Token;
            SearchStatus.Text = "Inspecting Karma database schema...";
            var inspection = await Task.Run(async () => await _karma.InspectLibraryAsync(dlg.FileName, token), token);
            if (inspection.SuggestedMapping is null)
            {
                var schema = string.Join("\n", inspection.TablesAndColumns.Take(16));
                var warnings = string.Join("\n", inspection.Warnings);
                MessageBox.Show($"Hazz could not safely identify the Karma media table. Nothing was imported.\n\n{warnings}\n\nDetected tables/columns:\n{schema}",
                    "Karma Database Inspector", MessageBoxButton.OK, MessageBoxImage.Warning);
                SearchStatus.Text = "Karma library mapping not recognised";
                return;
            }

            var m = inspection.SuggestedMapping;
            var preview = string.Join("\n", inspection.PreviewRows.Take(8).Select((r, i) =>
                $"{i + 1}. {r.Artist} - {r.Title}\n   {r.FilePath}"));
            var countText = inspection.EstimatedRows > 0 ? inspection.EstimatedRows.ToString("N0") : "unknown";
            var choice = MessageBox.Show(
                $"KARMA DATABASE INSPECTOR\n\nDetected media table: {m.TableName}\nFile/path column: {m.PathColumn}" +
                (string.IsNullOrWhiteSpace(m.FolderColumn) ? string.Empty : $"\nFolder column: {m.FolderColumn}") +
                $"\nArtist: {m.ArtistColumn ?? "filename fallback"}\nTitle: {m.TitleColumn ?? "filename fallback"}\nManufacturer: {m.ManufacturerColumn ?? "filename fallback"}\nDisc ID: {m.DiscIdColumn ?? "filename fallback"}\nApprox. rows: {countText}\n\nSample:\n{preview}\n\n" +
                "YES = FAST IMPORT using Karma's stored paths (recommended; no full HDD check)\nNO = IMPORT + verify every path exists (slower)\nCANCEL = do nothing\n\nThe Karma database remains READ-ONLY.",
                "Import Complete Karma Karaoke Library", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (choice == MessageBoxResult.Cancel) return;
            var verify = choice == MessageBoxResult.No;

            var progress = new Progress<KarmaLibraryImportProgress>(p =>
            {
                SearchStatus.Text = $"Karma library • {p.RowsRead:N0} read • {p.RecordsImported:N0} indexed" + (verify ? $" • {p.MissingFiles:N0} missing" : string.Empty);
                if (!string.IsNullOrWhiteSpace(p.CurrentPath)) LibraryCountText.ToolTip = p.CurrentPath;
            });

            var result = await Task.Run(async () =>
                await _karma.ImportLibraryAsync(dlg.FileName, m, verify, progress, token), token);
            await RefreshLibraryCountsAsync();
            await RefreshLibraryAutoWatchAsync();
            SearchStatus.Text = $"Karma library import complete • {result.RecordsImported:N0} tracks";
            var roots = result.WatchRootsAdded.Count == 0 ? "None detected" : string.Join("\n", result.WatchRootsAdded);
            var warningText = result.Warnings.Count == 0 ? string.Empty : $"\n\nNotes:\n{string.Join("\n", result.Warnings.Take(10))}";
            MessageBox.Show(
                $"Karma karaoke-library import complete.\n\nRows read: {result.RowsRead:N0}\nTracks indexed/updated: {result.RecordsImported:N0}" +
                (verify ? $"\nMissing paths: {result.MissingFiles:N0}" : string.Empty) +
                $"\nErrors: {result.Errors:N0}\n\nAuto-watch roots added:\n{roots}{warningText}",
                "Karma Library Import", MessageBoxButton.OK, result.Errors == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (OperationCanceledException) { SearchStatus.Text = "Karma library import cancelled"; }
        catch (Exception ex)
        {
            SearchStatus.Text = "Karma library import error";
            MessageBox.Show(ex.Message, "Karma Library Import Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _importCts?.Dispose();
            _importCts = null;
            CancelImportButton.Visibility = Visibility.Collapsed;
            LibraryCountText.ToolTip = null;
        }
    }

    private async void ImportKaraoke_Click(object sender, RoutedEventArgs e)
        => await ImportLibraryAsync(LibraryImportMode.Karaoke);

    private async void ImportMusic_Click(object sender, RoutedEventArgs e)
        => await ImportLibraryAsync(LibraryImportMode.Music);

    private async void ImportMusicVideoFolders_Click(object sender, RoutedEventArgs e)
        => await ImportLibraryAsync(LibraryImportMode.MusicVideo);

    private async void ImportMusicVideoFiles_Click(object sender, RoutedEventArgs e)
    {
        if (_importCts is not null)
        {
            MessageBox.Show("A library import is already running.", "Music Video Import");
            return;
        }

        var picker = new OpenFileDialog
        {
            Title = "Import Music Video Files",
            Multiselect = true,
            CheckFileExists = true,
            Filter = "Music video files|*.mp4;*.m4v;*.mkv;*.avi;*.wmv;*.mov;*.mpeg;*.mpg;*.vob;*.ts;*.m2ts;*.webm;*.divx|All files|*.*"
        };
        if (picker.ShowDialog(this) != true || picker.FileNames.Length == 0) return;

        _importCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        CancelImportButton.Visibility = Visibility.Visible;
        var token = _importCts.Token;
        var indexed = 0;
        var unsupported = 0;
        var errors = new List<string>();
        try
        {
            for (var i = 0; i < picker.FileNames.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var file = picker.FileNames[i];
                SearchStatus.Text = $"Importing music video {i + 1:N0}/{picker.FileNames.Length:N0} • {Path.GetFileName(file)}";
                var result = await _libraryImporter.IndexFileAsync(file, LibraryImportMode.MusicVideo, token);
                if (result.Outcome == SingleFileIndexOutcome.Indexed) indexed++;
                else if (result.Outcome == SingleFileIndexOutcome.Unsupported) unsupported++;
                else if (result.Outcome == SingleFileIndexOutcome.Error && errors.Count < 12)
                    errors.Add($"{Path.GetFileName(file)}: {result.Message}");
            }
            await RefreshLibraryCountsAsync();
            SearchStatus.Text = $"Music video import complete • {indexed:N0} indexed";
            var warning = errors.Count == 0 ? string.Empty : "\n\nErrors:\n" + string.Join("\n", errors);
            MessageBox.Show($"Music video file import complete.\n\nFiles selected: {picker.FileNames.Length:N0}\nIndexed/updated: {indexed:N0}\nUnsupported: {unsupported:N0}{warning}",
                "Music Video Import", MessageBoxButton.OK, errors.Count == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (OperationCanceledException) { SearchStatus.Text = "Music video import cancelled"; }
        finally
        {
            _importCts?.Dispose();
            _importCts = null;
            CancelImportButton.Visibility = Visibility.Collapsed;
        }
    }

    private void CancelImport_Click(object sender, RoutedEventArgs e) => _importCts?.Cancel();

    private async Task ImportLibraryAsync(LibraryImportMode mode)
    {
        if (_importCts is not null)
        {
            MessageBox.Show("A library import is already running.", "Library Import");
            return;
        }

        var pickerTitle = mode switch
        {
            LibraryImportMode.Karaoke => "Import Karaoke Folders",
            LibraryImportMode.MusicVideo => "Import Music Video Folders",
            _ => "Import Music Folders"
        };
        var picker = new LibrarySourcesWindow(pickerTitle)
        {
            Owner = this
        };
        if (picker.ShowDialog() != true || picker.SelectedFolders.Count == 0) return;

        _importCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        CancelImportButton.Visibility = Visibility.Visible;
        SearchStatus.Text = $"Starting {mode.ToString().ToLowerInvariant()} import from {picker.SelectedFolders.Count} folder(s)...";
        var progress = new Progress<LibraryImportProgress>(p =>
        {
            var root = p.RootCount > 0 ? $" • folder {p.CurrentRoot}/{p.RootCount}" : string.Empty;
            SearchStatus.Text = $"Scanning {p.FilesScanned:N0} • indexed {p.RecordsImported:N0} • companion audio {p.CompanionAudioIgnored:N0} • unsupported {p.Unsupported:N0}{root}";
            if (!string.IsNullOrWhiteSpace(p.CurrentPath)) LibraryCountText.ToolTip = p.CurrentPath;
        });

        try
        {
            var options = new LibraryImportOptions(picker.SelectedFolders, mode, IncludeSubfolders: true);
            var token = _importCts.Token;
            var result = await Task.Run(async () => await _libraryImporter.ImportAsync(options, progress, token), token);
            var rootKind = mode switch
            {
                LibraryImportMode.Music => "Music",
                LibraryImportMode.MusicVideo => "MusicVideo",
                LibraryImportMode.Auto => "Auto",
                _ => "Karaoke"
            };
            await _libraryRoots.UpsertRootsAsync(picker.SelectedFolders, rootKind, true, token);
            await RefreshLibraryAutoWatchAsync();
            await RefreshLibraryCountsAsync();
            SearchStatus.Text = $"Import complete • {result.RecordsImported:N0} indexed in {result.Elapsed:g}";
            var warningText = result.Warnings.Count == 0 ? string.Empty : $"\n\nWarnings (first {Math.Min(result.Warnings.Count, 12)}):\n{string.Join("\n", result.Warnings.Take(12))}";
            MessageBox.Show(
                $"{mode} import complete.\n\nFolders processed: {result.RootsProcessed:N0}\nFiles examined: {result.FilesScanned:N0}\nTracks indexed/updated: {result.RecordsImported:N0}\nCompanion MP3/audio ignored: {result.CompanionAudioIgnored:N0}\nUnsupported/non-library files: {result.Unsupported:N0}\nErrors: {result.Errors:N0}\nElapsed: {result.Elapsed:g}{warningText}",
                "Hazz Library Import", MessageBoxButton.OK,
                result.Errors == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (OperationCanceledException)
        {
            SearchStatus.Text = "Library import cancelled";
        }
        catch (Exception ex)
        {
            SearchStatus.Text = "Import error";
            MessageBox.Show(ex.Message, "Library Import Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _importCts?.Dispose();
            _importCts = null;
            CancelImportButton.Visibility = Visibility.Collapsed;
            LibraryCountText.ToolTip = null;
        }
    }

    private void OpenDatabaseFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = Path.GetDirectoryName(_db.DatabasePath);
            if (string.IsNullOrWhiteSpace(folder)) return;
            Directory.CreateDirectory(folder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Open Database Folder", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void BackupDatabase_Click(object sender, RoutedEventArgs e)
    {
        var folder = Path.GetDirectoryName(_db.DatabasePath) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var dlg = new SaveFileDialog
        {
            Title = "Back up Hazz Karaoke Hoster database",
            Filter = "Hazz database backup|*.db|All files|*.*",
            FileName = $"hazz-hoster-backup-{DateTime.Now:yyyy-MM-dd-HHmm}.db",
            InitialDirectory = Directory.Exists(folder) ? folder : null,
            AddExtension = true,
            DefaultExt = ".db"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            SearchStatus.Text = "Backing up Hazz database...";
            await _db.BackupAsync(dlg.FileName, _lifetime.Token);
            SearchStatus.Text = "Database backup complete";
            MessageBox.Show($"Backup created successfully:\n\n{dlg.FileName}", "Hazz Database Backup", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            SearchStatus.Text = "Database backup failed";
            MessageBox.Show(ex.Message, "Hazz Database Backup", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void ImportVirtualDj_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select VirtualDJ database.xml",
            Filter = "VirtualDJ database.xml|database.xml;*.xml|XML files|*.xml|All files|*.*",
            CheckFileExists = true
        };
        if (dlg.ShowDialog() != true) return;
        await ImportExternalSourceAsync(dlg.FileName);
    }

    private async void ImportOtherSoftware_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Smart Import — select an application database, playlist or export",
            Filter = "Smart Import files|*.xml;*.vdjfolder;*.json;*.m3u;*.m3u8;*.pls;*.lst;*.kpl;*.wpl;*.xspf;*.asx;*.csv;*.tsv;*.txt;*.db;*.db3;*.sqlite;*.sqlite3;*.s3db;*.sqlitedb;*.musicdb;*.mdb;*.accdb;*.kdb|Database files|*.db;*.db3;*.sqlite;*.sqlite3;*.s3db;*.sqlitedb;*.musicdb;*.mdb;*.accdb;*.kdb|Exports and playlists|*.xml;*.vdjfolder;*.json;*.csv;*.tsv;*.txt;*.m3u;*.m3u8;*.pls;*.lst;*.kpl;*.wpl;*.xspf;*.asx|All files|*.*",
            CheckFileExists = true
        };
        if (dlg.ShowDialog() != true) return;
        await ImportExternalSourceAsync(dlg.FileName);
    }

    private async void ImportSingerHistory_Click(object sender, RoutedEventArgs e)
    {
        if (_importCts is not null)
        {
            MessageBox.Show("An import is already running.", "Singer History Import", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dlg = new OpenFileDialog
        {
            Title = "Import Singer History — select another karaoke program's export or database",
            Filter = "Singer history files|*.csv;*.tsv;*.txt;*.json;*.xml;*.db;*.db3;*.sqlite;*.sqlite3;*.s3db;*.sqlitedb;*.musicdb;*.mdb;*.accdb;*.kdb|All files|*.*",
            CheckFileExists = true
        };
        if (dlg.ShowDialog() != true) return;

        _importCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        CancelImportButton.Visibility = Visibility.Visible;
        try
        {
            var token = _importCts.Token;
            SearchStatus.Text = "Inspecting singer history read-only...";
            var preview = await _externalSingerHistoryImporter.PreviewAsync(dlg.FileName, token);
            var samples = preview.SampleRows.Count == 0 ? "No usable sample rows found."
                : string.Join("\n", preview.SampleRows.Take(8).Select(x => $"{x.Singer} — {x.Artist} — {x.Title} — {x.SungAt}"));
            var notes = preview.Warnings.Count == 0 ? string.Empty : $"\n\nNotes:\n{string.Join("\n", preview.Warnings.Take(6))}";
            var go = MessageBox.Show(
                $"Detected: {preview.DetectedSource}\n\nMapping:\n{preview.DetectedMapping}\n\nSample:\n{samples}{notes}\n\nImport this singer history into Hazz?\nThe source remains read-only. Reimporting the same file safely replaces its earlier imported rows.",
                "Singer History Import Preview", MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (go != MessageBoxResult.Yes) { SearchStatus.Text = "Singer history import cancelled"; return; }

            var progress = new Progress<SingerHistoryImportProgress>(p => SearchStatus.Text =
                $"Singer history • {p.RowsRead:N0} read • {p.Imported:N0} imported • {p.MatchedSongs:N0} matched");
            var result = await Task.Run(async () => await _externalSingerHistoryImporter.ImportAsync(dlg.FileName, progress, token), token);
            await RefreshSavedSingerNamesAsync();
            SearchStatus.Text = $"Singer history imported • {result.HistoryRowsImported:N0} performances";
            var warningText = result.Warnings.Count == 0 ? string.Empty : $"\n\nNotes (first {Math.Min(10, result.Warnings.Count)}):\n{string.Join("\n", result.Warnings.Take(10))}";
            MessageBox.Show(
                $"{result.DetectedSource} singer history import complete.\n\nRows read: {result.RowsRead:N0}\nSingers: {result.SingersImported:N0}\nHistory performances: {result.HistoryRowsImported:N0}\nMatched to Hazz songs: {result.MatchedSongs:N0}\nPreserved without a library match: {result.UnmatchedSongs:N0}\nErrors: {result.Errors:N0}{warningText}",
                "Singer History Import", MessageBoxButton.OK, result.Errors == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (OperationCanceledException) { SearchStatus.Text = "Singer history import cancelled"; }
        catch (Exception ex)
        {
            SearchStatus.Text = "Singer history import error";
            MessageBox.Show(ex.Message, "Singer History Import Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _importCts?.Dispose();
            _importCts = null;
            CancelImportButton.Visibility = Visibility.Collapsed;
        }
    }

    private async void ImportSmartFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Smart Import — select the other application's data or export folder" };
        if (dlg.ShowDialog(this) != true) return;
        await ImportExternalSourceAsync(dlg.FolderName);
    }

    private async Task ImportExternalSourceAsync(string sourcePath)
    {
        if (_importCts is not null)
        {
            MessageBox.Show("A library import is already running.", "Other Software Import", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _importCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        CancelImportButton.Visibility = Visibility.Visible;
        try
        {
            var token = _importCts.Token;
            SearchStatus.Text = "Inspecting external library read-only...";
            var preview = await _externalImporter.PreviewAsync(sourcePath, token);
            var options = new ExternalImportWindow(preview) { Owner = this };
            if (options.ShowDialog() != true)
            {
                SearchStatus.Text = "External import cancelled";
                return;
            }

            // Read WPF control-backed options while still on the UI thread. Accessing
            // VerifyPathsCheck from inside Task.Run throws a cross-thread ownership error.
            var selectedMediaMode = options.SelectedMediaMode;
            var verifyPaths = options.VerifyPaths;

            var progress = new Progress<ExternalImportProgress>(p =>
            {
                _ = Dispatcher.InvokeAsync(() =>
                {
                    SearchStatus.Text = $"External import • {p.RowsRead:N0} read • {p.RecordsImported:N0} indexed • {p.MissingFiles:N0} missing";
                    if (!string.IsNullOrWhiteSpace(p.CurrentPath)) LibraryCountText.ToolTip = p.CurrentPath;
                });
            });

            var result = await Task.Run(async () =>
                await _externalImporter.ImportAsync(sourcePath, selectedMediaMode, verifyPaths, progress, token), token);

            foreach (var group in result.WatchRoots.GroupBy(x => x.MediaKind, StringComparer.OrdinalIgnoreCase))
                await _libraryRoots.UpsertRootsAsync(group.Select(x => x.Path), group.Key, true, token);

            await RefreshLibraryCountsAsync();
            await RefreshLibraryAutoWatchAsync();
            SearchStatus.Text = $"{result.DetectedSource} import complete • {result.RecordsImported:N0} tracks";

            var rootsText = result.WatchRoots.Count == 0
                ? "No watch roots inferred. Add folders under IMPORT if you want Hazz to monitor them for new files."
                : string.Join("\n", result.WatchRoots.Select(x => $"{x.MediaKind}: {x.Path}"));
            var warnings = result.Warnings.Count == 0 ? string.Empty : $"\n\nNotes (first {Math.Min(12, result.Warnings.Count)}):\n{string.Join("\n", result.Warnings.Take(12))}";
            MessageBox.Show(
                $"{result.DetectedSource} import complete.\n\nRows read: {result.RowsRead:N0}\nTracks indexed/updated: {result.RecordsImported:N0}\nKaraoke: {result.KaraokeImported:N0}\nMusic: {result.MusicImported:N0}\nPlaylists: {result.PlaylistsImported:N0}\nPlaylist items: {result.PlaylistItemsImported:N0}\nVirtual folders created: {result.VirtualFoldersImported:N0}\nVirtual-folder track links added: {result.VirtualFolderTrackLinksImported:N0}\nMissing paths: {result.MissingFiles:N0}\nErrors: {result.Errors:N0}\n\nWatched roots:\n{rootsText}{warnings}",
                "Other Software Import", MessageBoxButton.OK,
                result.Errors == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (OperationCanceledException)
        {
            SearchStatus.Text = "External import cancelled";
        }
        catch (Exception ex)
        {
            SearchStatus.Text = "External import error";
            MessageBox.Show(ex.Message, "Other Software Import Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _importCts?.Dispose();
            _importCts = null;
            CancelImportButton.Visibility = Visibility.Collapsed;
            LibraryCountText.ToolTip = null;
        }
    }

    private async void ImportKarma_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select Karma KDB / legacy datamain.xml",
            Filter = "Karma data|*.kdb;*.mdb;*.accdb;*.xml|All files|*.*"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var preview = await _karma.PreviewAsync(dlg.FileName, _lifetime.Token);
            var go = MessageBox.Show(
                $"Detected: {preview.SourceType}\nObjects: {preview.TablesOrFiles.Count}\n\nImport singers into Hazz?\nThe Karma file will remain READ-ONLY.",
                "Karma Import Preview", MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (go != MessageBoxResult.Yes) return;

            var result = await _karma.ImportAsync(dlg.FileName, _lifetime.Token);
            await RefreshSavedSingerNamesAsync();
            MessageBox.Show(
                $"Singers imported: {result.SingersImported}\nHistory rows imported: {result.HistoryRowsImported}\n\n{string.Join("\n", result.Warnings)}",
                "Karma Import", MessageBoxButton.OK,
                result.Warnings.Count == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Karma Import Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void ImportBpmStudio_Click(object sender, RoutedEventArgs e)
    {
        if (_bpmImportProgressWindow is { IsLoaded: true })
        {
            _bpmImportProgressWindow.Activate();
            return;
        }

        var folder = new OpenFolderDialog { Title = "Select BPM Studio data / playlist folder" };
        if (folder.ShowDialog(this) != true) return;
        try
        {
            var preview = await _bpmStudio.PreviewAsync(folder.FolderName, _lifetime.Token);
            var go = MessageBox.Show(
                $"BPM Studio files found:\n\nPlaylists: {preview.PlaylistFiles:N0}\nHistory lists: {preview.HistoryFiles:N0}\nArchive group files detected: {preview.ArchiveGroupFiles:N0}\n\nImport playlists, history and BPM virtual folders using FAST mode?\n\nThe import does not test every music file on disk. BPM .GRP/.PLG archive groups become Hazz virtual folders while their tracks stay in their original locations.\n\nBPM Studio files remain READ-ONLY.\n\nA progress window will remain visible during the import.",
                "BPM Studio Import Preview", MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (go != MessageBoxResult.Yes) return;

            var progressWindow = new ImportProgressWindow("Importing BPM Studio") { Owner = this };
            _bpmImportProgressWindow = progressWindow;
            progressWindow.Closed += (_, _) =>
            {
                if (ReferenceEquals(_bpmImportProgressWindow, progressWindow))
                    _bpmImportProgressWindow = null;
            };
            progressWindow.Show();

            using var importCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, progressWindow.CancellationToken);
            var progress = new Progress<BpmStudioImportProgress>(progressWindow.Update);

            try
            {
                var result = await _bpmStudio.ImportAsync(folder.FolderName, progress, importCts.Token);
                await RefreshLibraryCountsAsync();
                if (_sideFolderBrowserVisible) await ReloadSideListVirtualFoldersAsync();
                progressWindow.Complete();
                progressWindow.CloseAfterImport();

                var warningText = result.Warnings.Count == 0 ? string.Empty : $"\n\nWarnings (first {Math.Min(12, result.Warnings.Count)}):\n{string.Join("\n", result.Warnings.Take(12))}";
                MessageBox.Show(
                    $"BPM Studio fast import complete.\n\nPlaylists imported: {result.PlaylistsImported:N0}\nHistory lists imported: {result.HistoryListsImported:N0}\nPlaylist items: {result.PlaylistItemsImported:N0}\nHistory items: {result.HistoryItemsImported:N0}\nUnique referenced music paths indexed: {result.MusicTracksLinkedOrIndexed:N0}\nVirtual folders created: {result.VirtualFoldersImported:N0}\nVirtual-folder track links added: {result.VirtualFolderTrackLinksImported:N0}\nUnreadable/unsupported list/group files: {result.UnsupportedFiles:N0}{warningText}",
                    "BPM Studio Import", MessageBoxButton.OK, result.UnsupportedFiles == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }
            catch (OperationCanceledException)
            {
                progressWindow.Complete("Import cancelled — no partial transaction was committed.");
                progressWindow.CloseAfterImport();
                MessageBox.Show(this, "BPM Studio import was cancelled. Hazz rolled back the in-progress database transaction.",
                    "BPM Studio Import", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch
            {
                progressWindow.CloseAfterImport();
                throw;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "BPM Studio Import Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenLibraryBrowser_Click(object sender, RoutedEventArgs e)
    {
        if (_libraryBrowserWindow is { IsLoaded: true })
        {
            _libraryBrowserWindow.Activate();
            return;
        }

        _libraryBrowserWindow = new LibraryBrowserWindow(_library) { Owner = this };
        _libraryBrowserWindow.AddToSingerRequested += async (_, song) => await AddBrowserSongToSelectedSingerAsync(song);
        _libraryBrowserWindow.AddToDeckRequested += (_, request) => AddBrowserSongToDeck(request.Deck, request.Song);
        _libraryBrowserWindow.Closed += (_, _) => _libraryBrowserWindow = null;
        _libraryBrowserWindow.Show();
    }

    private async Task AddBrowserSongToSelectedSingerAsync(SongRecord song)
    {
        if (!string.Equals(song.MediaKind, "Karaoke", StringComparison.OrdinalIgnoreCase)) return;
        SingerQueueEntry? singer = QueueList.SelectedItem as SingerQueueEntry;
        if (singer is null)
        {
            var typedName = SingerNameBox.Text.Trim();
            if (typedName.Length > 0) singer = await GetOrCreateQueueSingerAsync(typedName);
        }
        if (singer is null)
        {
            MessageBox.Show("Select a singer in the main rotation first, then choose ADD TO SELECTED SINGER in the Library Browser.",
                "Library Browser", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!await AddSongToSingerAsync(singer, song)) return;
        QueueList.SelectedItem = singer;
        QueueList.ScrollIntoView(singer);
        QueueDragHint.Text = $"Added {song.Title} to {singer.SingerName} ({singer.SongCount} songs)";
        UpdateAudienceNext();
    }

    private void AddBrowserSongToDeck(int deck, SongRecord song)
    {
        if (!IsMusicDeckMedia(song)) return;
        if (!File.Exists(song.FilePath))
        {
            BrokenMediaRegistry.Mark(song.FilePath, "File missing or unavailable");
            MessageBox.Show("The indexed music file is no longer present:\n" + song.FilePath, "Missing Music File");
            return;
        }
        var list = deck == 2 ? DeckBPlaylist : DeckAPlaylist;
        list.Items.Add(CreateMusicQueueItem(song));
        RenumberPlaylist(list);
        if (list.SelectedIndex < 0) list.SelectedIndex = 0;
        UpdateMusicAutomationStatus(_singleDeckMode && deck == 2
            ? $"Added {song.Title} to the Side List"
            : $"Added {song.Title} to Deck {deck}");
    }

    private void MusicPlaylist_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBox list) return;
        _musicPlaylistDragStart = e.GetPosition(list);
        _musicPlaylistDragSource = list;
        _musicPlaylistDragItem = FindMusicQueueItemAt(list, e.OriginalSource as DependencyObject);
        if (_musicPlaylistDragItem?.IsNowPlaying == true)
        {
            _musicPlaylistDragItem = null;
            _musicPlaylistDragSource = null;
            UpdateMusicAutomationStatus("The NOW PLAYING row stays at #1; reorder the queued tracks underneath it");
        }
    }

    private void MusicPlaylist_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _musicPlaylistDragItem is null || _musicPlaylistDragSource is null) return;
        var p = e.GetPosition(_musicPlaylistDragSource);
        if (Math.Abs(p.X - _musicPlaylistDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(p.Y - _musicPlaylistDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var item = _musicPlaylistDragItem;
        var source = _musicPlaylistDragSource;
        var data = new DataObject();
        data.SetData(typeof(MusicQueueItem), item);
        data.SetData("HazzMusicPlaylistSource", source.Name);
        if (_singleDeckMode && ReferenceEquals(source, DeckBPlaylist))
        {
            var selected = source.SelectedItems.OfType<MusicQueueItem>().ToHashSet();
            if (!selected.Contains(item)) selected = new HashSet<MusicQueueItem> { item };
            var ordered = source.Items.OfType<MusicQueueItem>()
                .Where(selected.Contains)
                .Where(candidate => !candidate.IsNowPlaying)
                .ToArray();
            if (ordered.Length > 0) data.SetData(SideListQueueBatchDataFormat, ordered);
        }
        DragDrop.DoDragDrop(source, data, DragDropEffects.Move);
        _musicPlaylistDragItem = null;
        _musicPlaylistDragSource = null;
    }

    private void MusicPlaylist_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            e.Effects = files.Length is > 0 and <= LocalFileCatalog.DropLimit && files.Any(p => LocalFileCatalog.Supported(p, musicOnly: true)) ? DragDropEffects.Copy : DragDropEffects.None;
        else if (e.Data.GetData(SideListQueueBatchDataFormat) is MusicQueueItem[] queued && queued.Length > 0)
            e.Effects = _singleDeckMode && (ReferenceEquals(sender, DeckAPlaylist) || ReferenceEquals(sender, DeckBPlaylist))
                ? DragDropEffects.Move : DragDropEffects.None;
        else if (e.Data.GetData(typeof(MusicQueueItem)) is MusicQueueItem)
            e.Effects = DragDropEffects.Move;
        else if (e.Data.GetData(SearchSongBatchDataFormat) is SongRecord[] songs && songs.Length > 0 &&
                 songs.All(IsMusicDeckMedia))
            e.Effects = DragDropEffects.Copy;
        else if (e.Data.GetData(typeof(SongRecord)) is SongRecord song &&
                 IsMusicDeckMedia(song))
            e.Effects = DragDropEffects.Copy;
        else
            e.Effects = DragDropEffects.None;
        DragEdgeScroll.Update((ItemsControl)sender, e);
        e.Handled = true;
    }

    private void DeckAPlaylist_Drop(object sender, DragEventArgs e) => HandleMusicPlaylistDrop(DeckAPlaylist, MusicDeckId.Deck1, e);
    private void DeckBPlaylist_Drop(object sender, DragEventArgs e) => HandleMusicPlaylistDrop(DeckBPlaylist, MusicDeckId.Deck2, e);

    private async void HandleMusicPlaylistDrop(ListBox target, MusicDeckId targetDeck, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            e.Handled = true;
            int insertion = GetMusicPlaylistInsertIndex(target, e.OriginalSource as DependencyObject, e.GetPosition(target));
            await AddLocalMusicFilesAsync(target, targetDeck, files, insertion);
            return;
        }
        if (e.Data.GetData(SideListQueueBatchDataFormat) is MusicQueueItem[] sideListItems && sideListItems.Length > 0)
        {
            var sideSourceName = e.Data.GetData("HazzMusicPlaylistSource") as string;
            if (!_singleDeckMode || !string.Equals(sideSourceName, DeckBPlaylist.Name, StringComparison.Ordinal) ||
                (!ReferenceEquals(target, DeckAPlaylist) && !ReferenceEquals(target, DeckBPlaylist)))
            {
                e.Handled = true;
                return;
            }

            var insertAt = GetMusicPlaylistInsertIndex(target, e.OriginalSource as DependencyObject, e.GetPosition(target));
            var movingItems = sideListItems.Where(item => DeckBPlaylist.Items.Contains(item) && !item.IsNowPlaying).ToArray();
            if (ReferenceEquals(target, DeckBPlaylist))
            {
                insertAt -= movingItems.Count(item => DeckBPlaylist.Items.IndexOf(item) < insertAt);
            }
            foreach (var sideListItem in movingItems) DeckBPlaylist.Items.Remove(sideListItem);
            insertAt = Math.Clamp(insertAt, 0, target.Items.Count);
            foreach (var sideListItem in movingItems) target.Items.Insert(insertAt++, sideListItem);
            RenumberPlaylist(DeckBPlaylist);
            RenumberPlaylist(target);
            RecalculateMusicDeckOrder(MusicDeckId.Deck1);
            RecalculateMusicDeckOrder(MusicDeckId.Deck2);
            var firstMoved = movingItems.FirstOrDefault();
            if (firstMoved is not null)
            {
                target.SelectedItem = firstMoved;
                target.ScrollIntoView(firstMoved);
            }
            UpdateMusicAutomationStatus(ReferenceEquals(target, DeckAPlaylist)
                ? $"Moved {movingItems.Length:N0} track(s) from the side list to Deck 1"
                : $"Reordered {movingItems.Length:N0} track(s) in the side list");
            e.Handled = true;
            return;
        }

        if (e.Data.GetData(SearchSongBatchDataFormat) is SongRecord[] songs && songs.Length > 0)
        {
            var insertAt = GetMusicPlaylistInsertIndex(target, e.OriginalSource as DependencyObject, e.GetPosition(target));
            var firstInserted = -1;
            var added = 0;
            var broken = 0;
            foreach (var selectedSong in songs.Where(IsMusicDeckMedia))
            {
                if (!File.Exists(selectedSong.FilePath))
                {
                    BrokenMediaRegistry.Mark(selectedSong.FilePath, "File missing or unavailable");
                    broken++;
                    continue;
                }
                if (firstInserted < 0) firstInserted = insertAt;
                target.Items.Insert(insertAt++, CreateMusicQueueItem(selectedSong));
                added++;
            }
            RenumberPlaylist(target);
            RecalculateMusicDeckOrder(targetDeck);
            if (firstInserted >= 0) target.SelectedIndex = firstInserted;
            var targetName = _singleDeckMode && targetDeck == MusicDeckId.Deck2
                ? "Side List"
                : $"Deck {(targetDeck == MusicDeckId.Deck2 ? 2 : 1)}";
            UpdateMusicAutomationStatus(broken == 0
                ? $"Added {added:N0} selected track(s) to {targetName}"
                : $"Added {added:N0} selected track(s); skipped {broken:N0} missing file(s)");
            e.Handled = true;
            return;
        }

        if (e.Data.GetData(typeof(SongRecord)) is SongRecord song)
        {
            if (!IsMusicDeckMedia(song)) return;
            var insertAt = GetMusicPlaylistInsertIndex(target, e.OriginalSource as DependencyObject, e.GetPosition(target));
            target.Items.Insert(insertAt, CreateMusicQueueItem(song));
            RenumberPlaylist(target);
            RecalculateMusicDeckOrder(targetDeck);
            target.SelectedIndex = insertAt;
            e.Handled = true;
            return;
        }

        if (e.Data.GetData(typeof(MusicQueueItem)) is not MusicQueueItem item) return;
        var sourceName = e.Data.GetData("HazzMusicPlaylistSource") as string;
        var source = string.Equals(sourceName, DeckBPlaylist.Name, StringComparison.Ordinal) ? DeckBPlaylist : DeckAPlaylist;
        var sourceDeck = ReferenceEquals(source, DeckBPlaylist) ? MusicDeckId.Deck2 : MusicDeckId.Deck1;
        if (!source.Items.Contains(item)) return;

        // Never move the live row between decks. The mouse-down guard already blocks
        // starting this drag, but keep the drop path defensive for synthetic/stale drags.
        if (ReferenceEquals(item, CurrentMusicItemFor(sourceDeck)) || item.IsNowPlaying)
        {
            UpdateMusicAutomationStatus($"{DeckName(sourceDeck)}: the NOW PLAYING track cannot be moved");
            e.Handled = true;
            return;
        }

        var insertIndex = GetMusicPlaylistInsertIndex(target, e.OriginalSource as DependencyObject, e.GetPosition(target));
        var oldIndex = source.Items.IndexOf(item);
        source.Items.Remove(item);

        if (ReferenceEquals(source, target) && oldIndex < insertIndex) insertIndex--;

        // Keep a receiving deck's live track at #1 even when the operator drops above it.
        var targetCurrent = CurrentMusicItemFor(targetDeck);
        if (targetCurrent is not null && target.Items.Contains(targetCurrent))
        {
            var currentIndex = target.Items.IndexOf(targetCurrent);
            if (insertIndex <= currentIndex) insertIndex = currentIndex + 1;
        }

        insertIndex = Math.Clamp(insertIndex, 0, target.Items.Count);
        target.Items.Insert(insertIndex, item);

        RecalculateMusicDeckOrder(sourceDeck);
        if (targetDeck != sourceDeck) RecalculateMusicDeckOrder(targetDeck);
        else RenumberPlaylist(target);
        MarkMusicDeckQueuesDirty();
        target.SelectedItem = item;
        target.ScrollIntoView(item);

        if (!ReferenceEquals(source, target))
            UpdateMusicAutomationStatus($"Moved {DeckName(sourceDeck)} → {DeckName(targetDeck)} • {item.DisplayArtist} — {item.DisplayTitle}");
        else
            UpdateMusicAutomationStatus($"Playlist order changed • {item.DisplayArtist} — {item.DisplayTitle}");
        e.Handled = true;
    }

    private static MusicQueueItem? FindMusicQueueItemAt(ListBox list, DependencyObject? original)
    {
        if (original is null) return null;
        var container = ItemsControl.ContainerFromElement(list, original) as ListBoxItem;
        return container is null ? null : list.ItemContainerGenerator.ItemFromContainer(container) as MusicQueueItem;
    }

    private static int GetMusicPlaylistInsertIndex(ListBox list, DependencyObject? original, Point pointInList)
    {
        if (original is null) return list.Items.Count;
        var container = ItemsControl.ContainerFromElement(list, original) as ListBoxItem;
        if (container is null) return list.Items.Count;
        var index = list.ItemContainerGenerator.IndexFromContainer(container);
        if (index < 0) return list.Items.Count;
        var pointInItem = list.TranslatePoint(pointInList, container);
        if (pointInItem.Y > container.ActualHeight / 2.0) index++;
        return Math.Clamp(index, 0, list.Items.Count);
    }

    private void OpenMusicArchive_Click(object sender, RoutedEventArgs e) => OpenMusicArchive(null);
    private void DeckALoadPlaylist_Click(object sender, RoutedEventArgs e) => OpenMusicArchive(1);
    private void DeckBLoadPlaylist_Click(object sender, RoutedEventArgs e) => OpenMusicArchive(2);
    private async void DeckASavePlaylist_Click(object sender, RoutedEventArgs e) => await SaveMusicDeckPlaylistAsync(1);
    private async void DeckBSavePlaylist_Click(object sender, RoutedEventArgs e) => await SaveMusicDeckPlaylistAsync(2);
    private void DeckARemoveSelected_Click(object sender, RoutedEventArgs e) => RemoveSelectedMusicTracks(MusicDeckId.Deck1);
    private void DeckBRemoveSelected_Click(object sender, RoutedEventArgs e) => RemoveSelectedMusicTracks(MusicDeckId.Deck2);

    private void DeckAPlaylist_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete) return;
        RemoveSelectedMusicTracks(MusicDeckId.Deck1);
        e.Handled = true;
    }

    private void DeckBPlaylist_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete) return;
        RemoveSelectedMusicTracks(MusicDeckId.Deck2);
        e.Handled = true;
    }

    private void SideListSelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (!_singleDeckMode) return;
        DeckBPlaylist.SelectAll();
        UpdateMusicAutomationStatus(DeckBPlaylist.Items.Count == 0
            ? "Side List is empty"
            : $"Side List • selected all {DeckBPlaylist.Items.Count:N0} track(s)");
    }

    private void SideListMoveUp_Click(object sender, RoutedEventArgs e) => MoveSideListSelection(-1);
    private void SideListMoveDown_Click(object sender, RoutedEventArgs e) => MoveSideListSelection(1);

    private void MoveSideListSelection(int direction)
    {
        if (!_singleDeckMode) return;
        var selected = DeckBPlaylist.SelectedItems.OfType<MusicQueueItem>().ToHashSet();
        if (selected.Count == 0)
        {
            UpdateMusicAutomationStatus("Select one or more Side List tracks to move");
            return;
        }

        if (direction < 0)
        {
            for (var index = 1; index < DeckBPlaylist.Items.Count; index++)
            {
                var item = DeckBPlaylist.Items[index] as MusicQueueItem;
                var previous = DeckBPlaylist.Items[index - 1] as MusicQueueItem;
                if (item is null || previous is null || !selected.Contains(item) || selected.Contains(previous)) continue;
                DeckBPlaylist.Items.RemoveAt(index);
                DeckBPlaylist.Items.Insert(index - 1, item);
            }
        }
        else
        {
            for (var index = DeckBPlaylist.Items.Count - 2; index >= 0; index--)
            {
                var item = DeckBPlaylist.Items[index] as MusicQueueItem;
                var next = DeckBPlaylist.Items[index + 1] as MusicQueueItem;
                if (item is null || next is null || !selected.Contains(item) || selected.Contains(next)) continue;
                DeckBPlaylist.Items.RemoveAt(index);
                DeckBPlaylist.Items.Insert(index + 1, item);
            }
        }

        RenumberPlaylist(DeckBPlaylist);
        RecalculateMusicDeckOrder(MusicDeckId.Deck2);
        DeckBPlaylist.SelectedItems.Clear();
        foreach (var item in DeckBPlaylist.Items.OfType<MusicQueueItem>().Where(selected.Contains))
            DeckBPlaylist.SelectedItems.Add(item);
        if (DeckBPlaylist.SelectedItems.Count > 0) DeckBPlaylist.ScrollIntoView(DeckBPlaylist.SelectedItems[0]);
        MarkMusicDeckQueuesDirty();
        UpdateMusicAutomationStatus($"Side List • moved {selected.Count:N0} track(s) {(direction < 0 ? "up" : "down")}");
    }

    private void SideListSendToDeck1_Click(object sender, RoutedEventArgs e)
    {
        if (!_singleDeckMode) return;
        var selected = DeckBPlaylist.Items.OfType<MusicQueueItem>()
            .Where(item => DeckBPlaylist.SelectedItems.Contains(item))
            .ToArray();
        if (selected.Length == 0)
        {
            UpdateMusicAutomationStatus("Select one or more Side List tracks to send to Deck 1");
            return;
        }

        foreach (var item in selected) DeckBPlaylist.Items.Remove(item);
        foreach (var item in selected) DeckAPlaylist.Items.Add(item);
        RenumberPlaylist(DeckBPlaylist);
        RenumberPlaylist(DeckAPlaylist);
        RecalculateMusicDeckOrder(MusicDeckId.Deck2);
        RecalculateMusicDeckOrder(MusicDeckId.Deck1);
        DeckAPlaylist.SelectedItems.Clear();
        foreach (var item in selected) DeckAPlaylist.SelectedItems.Add(item);
        DeckAPlaylist.ScrollIntoView(selected[0]);
        MarkMusicDeckQueuesDirty();
        UpdateMusicAutomationStatus($"Moved {selected.Length:N0} track(s) from the Side List to Deck 1");
    }

    private void SideListClear_Click(object sender, RoutedEventArgs e)
    {
        if (!_singleDeckMode) return;
        if (DeckBPlaylist.Items.Count == 0)
        {
            UpdateMusicAutomationStatus("Side List is already empty");
            return;
        }
        if (MessageBox.Show(this,
                $"Remove all {DeckBPlaylist.Items.Count:N0} tracks from the Side List?\n\nNo music files will be deleted.",
                "Clear Side List", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        ClearMusicPlaylist(MusicDeckId.Deck2);
    }

    private void RemoveSelectedMusicTracks(MusicDeckId deck)
    {
        var list = PlaylistFor(deck);
        var selected = list.SelectedItems.OfType<MusicQueueItem>().ToList();
        if (selected.Count == 0)
        {
            UpdateMusicAutomationStatus($"Select a track in {DeckName(deck)} to remove it");
            return;
        }

        var current = CurrentMusicItemFor(deck);
        var removable = selected
            .Where(item => current is null || !ReferenceEquals(item, current))
            .ToList();
        var skippedCurrent = selected.Count - removable.Count;

        if (removable.Count == 0)
        {
            UpdateMusicAutomationStatus($"{DeckName(deck)}: the NOW PLAYING track cannot be removed until it is stopped or finishes");
            return;
        }

        var firstIndex = removable
            .Select(item => list.Items.IndexOf(item))
            .Where(index => index >= 0)
            .DefaultIfEmpty(0)
            .Min();

        foreach (var item in removable)
            list.Items.Remove(item);

        RecalculateMusicDeckOrder(deck);

        // If karaoke had remembered a specific unplayed track to resume with and
        // the operator removes it, immediately pick the next valid queued track.
        if (_resumeMusicDeck == deck && (_resumeMusicItem is null || !list.Items.Contains(_resumeMusicItem)))
        {
            _resumeMusicItem = GetScheduledItem(deck);
            _resumeMusicIndex = _resumeMusicItem is null ? -1 : list.Items.IndexOf(_resumeMusicItem);
        }

        list.SelectedItems.Clear();
        if (list.Items.Count > 0)
        {
            var selectionIndex = Math.Clamp(firstIndex, 0, list.Items.Count - 1);
            if (list.Items[selectionIndex] is MusicQueueItem remaining)
            {
                list.SelectedItem = remaining;
                list.ScrollIntoView(remaining);
            }
        }

        MarkMusicDeckQueuesDirty();
        var suffix = skippedCurrent > 0 ? " • NOW PLAYING left in place" : string.Empty;
        UpdateMusicAutomationStatus($"{DeckName(deck)} • removed {removable.Count:N0} queued track(s){suffix}");
    }

    private async Task SaveMusicDeckPlaylistAsync(int deck)
    {
        var list = deck == 1 ? DeckAPlaylist : DeckBPlaylist;
        var current = deck == 1 ? _deck1CurrentItem : _deck2CurrentItem;
        var items = list.Items.OfType<MusicQueueItem>()
            .Where(item => current is null || !ReferenceEquals(item, current))
            .Select(item => new MusicPlaylistSaveItem(item.SongId, item.FilePath, item.Artist, item.Title))
            .ToArray();

        if (items.Length == 0)
        {
            MessageBox.Show(this,
                $"Deck {deck} has no remaining unplayed tracks to save.",
                "Save Playlist",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var suggestedName = $"Deck {deck} - {DateTime.Now:yyyy-MM-dd HHmm}";
        var dialog = new PlaylistNameDialog(suggestedName) { Owner = this };
        if (dialog.ShowDialog() != true) return;

        try
        {
            await _musicPlaylists.SavePlaylistAsync(dialog.PlaylistName, items, _lifetime.Token);
            if (_musicArchiveWindow is { IsLoaded: true })
                await _musicArchiveWindow.RefreshFromHostAsync();

            UpdateMusicAutomationStatus($"Saved playlist '{dialog.PlaylistName}' • {items.Length:N0} track(s)");
            MessageBox.Show(this,
                $"Saved '{dialog.PlaylistName}' with {items.Length:N0} remaining track(s).\n\nYou can reload it from LOAD PLAYLIST / HISTORY.",
                "Playlist Saved",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "Could not save the playlist.\n\n" + ex.Message,
                "Save Playlist",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void OpenMusicArchive(int? preferredDeck)
    {
        if (_musicArchiveWindow is { IsLoaded: true })
        {
            _musicArchiveWindow.SetPreferredDeck(preferredDeck);
            _musicArchiveWindow.Activate();
            return;
        }
        _musicArchiveWindow = new MusicArchiveWindow(_musicPlaylists, preferredDeck) { Owner = this };
        _musicArchiveWindow.LoadToDeckRequested += (_, request) => AddPathsToMusicDeck(request.Deck, request.Paths);
        _musicArchiveWindow.Closed += (_, _) => _musicArchiveWindow = null;
        _musicArchiveWindow.Show();
    }

    private void AddPathsToMusicDeck(int deck, IReadOnlyList<string> paths)
    {
        var list = deck == 1 ? DeckAPlaylist : DeckBPlaylist;
        foreach (var path in paths.Where(File.Exists)) list.Items.Add(CreateMusicQueueItem(path));
        RenumberPlaylist(list);
        RecalculateMusicDeckOrder(deck == 1 ? MusicDeckId.Deck1 : MusicDeckId.Deck2);
        if (list.SelectedIndex < 0 && list.Items.Count > 0) list.SelectedIndex = 0;
        UpdateMusicAutomationStatus($"Added {paths.Count:N0} track(s) to Deck {deck}");
    }

    private void NewShow_Click(object sender, RoutedEventArgs e)
    {
        if (_queue.Count > 0 && MessageBox.Show("Clear the current singer rotation for a new show?", "New Show", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
            return;
        _queue.Clear();
        _showStartedUtc = DateTimeOffset.UtcNow;
        _fairTurns.Clear();
        _fairSequence = 0;
        _rotationRound = new();
        _liveShowStateStore.Clear();
        _kamikazeSinger = null;
        _kamikazeAssignedSong = null;
        _kamikazeLastPath = string.Empty;
        _kamikazeBannerRequested = false;
        _audience?.HideKamikazeBanner();
        _musicPlayedThisSession.Clear();
        RefreshSessionPlayedColours();
        UpdateMusicAutomationStatus("New show started — session played-track colours cleared");
        UpdateAudienceNext();
    }
}

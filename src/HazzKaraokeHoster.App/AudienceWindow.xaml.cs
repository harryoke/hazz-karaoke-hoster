using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HazzKaraokeHoster.Core.Models;

namespace HazzKaraokeHoster.App;

public partial class AudienceWindow : Window
{
    private Dictionary<string, TextStrokeSettings> _textStrokes = new();
    private void SetTextStroke(StrokeTextBlock text, string key)
    {
        var s = _textStrokes.GetValueOrDefault(key);
        var width = s?.Enabled == true && double.IsFinite(s.Width) ? Math.Clamp(s.Width, 0, 8) : 0;
        StrokeTextBlock.SetStroke(text, BrushFromHex(s?.Color, Brushes.Black));
        StrokeTextBlock.SetStrokeWidth(text, width);
        text.Padding = new Thickness(width / 2);
    }
    private Run StrokeRun(string text, Brush fill, string key)
    {
        var run = new Run(text) { Foreground = fill };
        var s = _textStrokes.GetValueOrDefault(key);
        StrokeTextBlock.SetStroke(run, BrushFromHex(s?.Color, Brushes.Black));
        StrokeTextBlock.SetStrokeWidth(run, s?.Enabled == true && double.IsFinite(s.Width) ? Math.Clamp(s.Width, 0, 8) : 0);
        return run;
    }
    public void SetCdgSmoothing(bool smooth) => RenderOptions.SetBitmapScalingMode(AudienceCdgImage,
        smooth ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor);
    public void SetVideoEnginePreference(bool useVlc)
    {
        AudienceMedia.UseLibVlc = useVlc;
        MusicVideoMedia.UseLibVlc = useVlc;
    }
    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SwpShowWindow = 0x0040;
    private const uint SwpFrameChanged = 0x0020;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    private readonly DispatcherTimer _ticker = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<AudienceSingerDisplayItem> _rotation = new();

    private double _lastSeconds;
    private double _speed = 110;
    private bool _videoPlaying;
    private bool _musicVideoPlaying;
    private bool _karaokeActive;
    private CdgPresentationSettings _cdgPresentation = new();
    private double _videoSyncOffset;
    private bool _videoWaiting;
    private DateTime _lastVideoCorrection;
    private bool _legacyMpegVideo;
    private int _legacyVideoDriftCount;
    private int _legacyVideoDriftDirection;
    public double VideoSyncOffsetSeconds
    {
        get => _videoSyncOffset;
        set { _videoSyncOffset = double.IsFinite(value) ? Math.Clamp(value, -10, 10) : 0; }
    }
    public TimeSpan AdjustedVideoPosition(TimeSpan audioPosition)
    {
        var seconds = Math.Max(0, audioPosition.TotalSeconds + _videoSyncOffset);
        if (AudienceMedia.Duration is { } duration && duration.TotalSeconds > 0)
            seconds = Math.Min(seconds, Math.Max(0, duration.TotalSeconds - 0.01));
        return TimeSpan.FromSeconds(seconds);
    }
    public void RepositionVideo(TimeSpan audioPosition)
    {
        if (AudienceMedia.Source is null) return;
        AudienceMedia.Position = AdjustedVideoPosition(audioPosition);
        _videoWaiting = audioPosition.TotalSeconds + _videoSyncOffset < 0;
        if (_videoPlaying) { if (_videoWaiting) AudienceMedia.Pause(); else AudienceMedia.Play(); }
    }
    private bool _showNextSinger = true;
    private bool _showNextSong = true;
    private bool _showSingerPhotos = true;
    private double _singerPhotoSize = 64;
    private string _singerPhotoFit = "Fit";
    private bool _hasNextSinger;
    private bool _rotationEnabled = true, _messageEnabled = true, _secondEnabled;
    private double _secondSpeed = 110, _secondInset;
    private bool _scrollerEnabled = true;
    private bool _scrollerAtTop;
    private double _scrollerEdgeInset;
    private OverlayPosition _nextSingerPosition = OverlayPosition.BottomCenter;
    private bool _backgroundImageEnabled;
    private bool _logoEnabled;
    private bool _kamikazeVisible;
    private string _backgroundImagePath = string.Empty;
    private string _logoImagePath = string.Empty;
    private string _venueMessage = "WELCOME TO KARAOKE WITH HAZZ";
    private FontFamily _nextFontFamily = new("Segoe UI");
    private double _nextFontSize = 48;
    private FontFamily _kamikazeFontFamily = new("Segoe UI Black");
    private double _kamikazeFontSize = 84;
    private Brush _kamikazeBrush = BrushFromHex("#FFFFD34D", Brushes.Gold);

    private Brush _nextHeadingBrush = BrushFromHex("#FFFFD34D", Brushes.Gold);
    private Brush _nextPositionBrush = BrushFromHex("#FFFFD34D", Brushes.Gold);
    private Brush _nextSingerBrush = Brushes.White;
    private Brush _nextSongBrush = BrushFromHex("#FFD8E2EF", Brushes.LightGray);
    private Brush _rotationScrollerBrush = Brushes.White;
    private Brush _venueScrollerBrush = BrushFromHex("#FFFFD34D", Brushes.Gold);
    private DateTime _lastTickerErrorUtc = DateTime.MinValue;

    public AudienceWindow()
    {
        InitializeComponent();
        InitializeAudienceEnhancements();
        IsVisibleChanged += (_, _) => { if (IsVisible) { Root.Width = double.NaN; Root.Height = double.NaN; } };
        AudienceMedia.BackendChanged += (_, _) => UpdateOverlayLayerVisibility();
        MusicVideoMedia.BackendChanged += (_, _) => UpdateOverlayLayerVisibility();
        MusicVideoMedia.MediaOpened += (_, _) => StartPendingMusicVideoTransition();
        _ticker.Tick += (_, _) => TickScrollerSafe();
        Loaded += (_, _) => { ResetScroller(); _ticker.Start(); UpdateOverlayLayerVisibility(); };
        Closed += (_, _) =>
        {
            _ticker.Stop();
            MoveNativeOverlays(null);
            StopBackgroundSlideshow();
            AudienceMedia.Stop();
            AudienceMedia.Source = null;
            AudienceMedia.Close();
            MusicVideoMedia.Stop();
            MusicVideoMedia.Source = null;
            MusicVideoMedia.Close();
            SingerBackgroundVideo.Stop();
            SingerBackgroundVideo.Source = null;
            SingerBackgroundVideo.Close();
        };
        SizeChanged += (_, _) => { ResetScroller(); FitSingerPanel(); ApplyBezelViewport(); };
    }

    public void SendToDisplay(DisplayTarget target, bool fullScreen)
    {
        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowState = WindowState.Normal;

        if (!IsVisible) Show();

        if (fullScreen)
        {
            // Screen.Bounds is reported by WinForms in monitor coordinates. Using the native
            // window API here avoids WPF device-independent-coordinate/DPI conversion issues
            // when the host laptop and audience TV use different Windows scaling values.
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;

            UpdateLayout();
            var hwnd = new WindowInteropHelper(this).EnsureHandle();
            if (!SetWindowPos(hwnd, HwndTopmost, target.Left, target.Top, target.Width, target.Height, SwpShowWindow | SwpFrameChanged))
            {
                // Safe WPF fallback if the native move is rejected for any reason.
                Left = target.Left;
                Top = target.Top;
                Width = target.Width;
                Height = target.Height;
            }
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            ShowInTaskbar = true;
            Topmost = false;
            var width = Math.Min(Math.Max(640, Width), Math.Max(640, target.Width));
            var height = Math.Min(Math.Max(360, Height), Math.Max(360, target.Height));
            Width = width;
            Height = height;
            Left = target.Left + Math.Max(0, (target.Width - width) / 2.0);
            Top = target.Top + Math.Max(0, (target.Height - height) / 2.0);
        }

        Activate();
        Focus();
    }

    public void MakeWindowed()
    {
        WindowState = WindowState.Normal;
        WindowStyle = WindowStyle.SingleBorderWindow;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = true;
        Topmost = false;
        Activate();
    }

    public void SetKaraokeActive(bool active)
    {
        _karaokeActive = active;
        SetEnhancementPlaybackActive(active);
        if (!active) ClearNowSinging();
        if (active) MusicVideoMedia.Pause();
        else if (_musicVideoPlaying && MusicVideoMedia.Source is not null) MusicVideoMedia.Play();
        UpdateOverlayLayerVisibility();
    }

    public void ShowKamikazeBanner()
    {
        _kamikazeVisible = true;
        UpdateOverlayLayerVisibility();
    }

    public void HideKamikazeBanner()
    {
        _kamikazeVisible = false;
        UpdateOverlayLayerVisibility();
    }

    public void SetSingerRotation(IReadOnlyList<AudienceSingerDisplayItem> rotation, bool showSong)
    {
        _rotation.Clear();
        if (rotation is not null) _rotation.AddRange(rotation);
        _hasNextSinger = _rotation.Count > 0;
        _showNextSong = showSong;
        RenderNextSingers();
        RebuildScroller();
        UpdateOverlayLayerVisibility();
    }

    public void Apply(AudienceOverlaySettings s)
    {
        _cdgPresentation = s.CdgPresentation ?? new();
        _textStrokes = s.TextStrokes ?? new();
        SetTextStroke(NextSingerHeadingText, "Heading");
        SetTextStroke(KamikazeTextBlock, "Kamikaze");
        _djAudienceMode = s.DjMode;
        Title = s.DjMode ? "Hazz • DJ Audience" : "Hazz • Audience";
        if (s.DjMode) { ClearSingerCallUp(); ClearNowSinging(); }
        _showNextSinger = !s.DjMode && s.ShowNextSinger;
        _showNextSong = s.ShowNextSong;
        _showSingerPhotos = s.ShowSingerPhotos;
        _singerPhotoSize = double.IsFinite(s.SingerPhotoSize) ? Math.Clamp(s.SingerPhotoSize, 36, 180) : 64;
        _singerPhotoFit = string.IsNullOrWhiteSpace(s.SingerPhotoFit) ? "Fit" : s.SingerPhotoFit;
        _nextFontFamily = new FontFamily(s.NextSingerFontFamily);
        _nextFontSize = double.IsFinite(s.NextSingerFontSize) ? Math.Clamp(s.NextSingerFontSize, 32, 192) : 48;
        _nextSingerPosition = s.NextSingerPosition;

        _rotationEnabled = !s.DjMode && s.ScrollerRotationEnabled;
        _messageEnabled = s.ScrollerMessageEnabled;
        AudienceCdgImage.Stretch = s.KaraokeSizing == "Stretch" ? Stretch.Fill : Stretch.Uniform;
        AudienceMedia.StretchToFill = s.KaraokeSizing == "Stretch";
        _secondEnabled = !s.DjMode && s.SecondScrollerEnabled && !string.IsNullOrWhiteSpace(s.SecondScrollerText);
        _secondSpeed = double.IsFinite(s.SecondScrollerSpeed) ? Math.Clamp(s.SecondScrollerSpeed, 20, 500) : 110;
        _secondInset = double.IsFinite(s.SecondScrollerInset) ? Math.Clamp(s.SecondScrollerInset, 0, 250) : 0;
        SecondScrollerText.Text = s.SecondScrollerText ?? "";
        SecondScrollerText.FontFamily = new FontFamily(string.IsNullOrWhiteSpace(s.SecondScrollerFontFamily) ? "Segoe UI" : s.SecondScrollerFontFamily);
        SecondScrollerText.FontSize = double.IsFinite(s.SecondScrollerFontSize) ? Math.Clamp(s.SecondScrollerFontSize, 16, 120) : 30;
        SecondScrollerText.Foreground = BrushFromHex(s.SecondScrollerColor, Brushes.Gold);
        SecondScrollerText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        _scrollerEnabled = !s.DjMode && s.ScrollerEnabled;
        _venueMessage = s.ScrollerText?.Trim() ?? string.Empty;
        ScrollerText.FontFamily = new FontFamily(s.ScrollerFontFamily);
        ScrollerText.FontSize = double.IsFinite(s.ScrollerFontSize) ? Math.Clamp(s.ScrollerFontSize, 16, 120) : 30;
        _speed = Math.Clamp(s.ScrollerPixelsPerSecond, 20, 500);
        _scrollerAtTop = string.Equals(s.ScrollerPosition, "Top", StringComparison.OrdinalIgnoreCase);
        ScrollerPanel.VerticalAlignment = _scrollerAtTop ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        _scrollerEdgeInset = double.IsFinite(s.ScrollerEdgeInset) ? Math.Clamp(s.ScrollerEdgeInset, 0, 250) : 0;
        ScrollerPanel.Margin = _scrollerAtTop ? new Thickness(0, _scrollerEdgeInset, 0, 0) : new Thickness(0, 0, 0, _scrollerEdgeInset);
        Position(_nextSingerPosition);

        var backgroundStretch = s.BackgroundStretchMode switch
        {
            "FillCrop" => Stretch.UniformToFill,
            "Stretch" => Stretch.Fill,
            "Center" => Stretch.None,
            _ => Stretch.Uniform
        };
        SingerBackgroundImage.Stretch = backgroundStretch;
        SingerBackgroundGif.Stretch = backgroundStretch;
        SingerBackgroundVideo.Stretch = backgroundStretch;

        _nextHeadingBrush = BrushFromHex(s.NextHeadingColor, Brushes.Gold);
        _nextPositionBrush = BrushFromHex(s.NextPositionColor, Brushes.Gold);
        _nextSingerBrush = BrushFromHex(s.NextSingerColor, Brushes.White);
        _nextSongBrush = BrushFromHex(s.NextSongColor, Brushes.LightGray);
        _rotationScrollerBrush = BrushFromHex(s.RotationScrollerColor, Brushes.White);
        _venueScrollerBrush = BrushFromHex(s.VenueScrollerColor, Brushes.Gold);
        NextSingerHeadingText.Foreground = _nextHeadingBrush;
        NextSingerHeadingText.FontSize = double.IsFinite(s.NextHeadingFontSize) ? Math.Clamp(s.NextHeadingFontSize, 20, 128) : 36;

        _backgroundImageEnabled = s.BackgroundImageEnabled;
        _logoEnabled = s.LogoEnabled;
        _musicVideoShowLogo = s.MusicVideoShowLogo;
        _musicVideoShowScroller = s.MusicVideoShowScroller;
        _musicVideoShowSingers = s.MusicVideoShowSingers;
        _musicVideoShowKamikaze = s.MusicVideoShowKamikaze;
        MusicVideoMedia.StretchToFill = string.Equals(s.MusicVideoSizing, "Stretch", StringComparison.OrdinalIgnoreCase);
        _musicVideoTransition = NormalizeMusicVideoTransition(s.MusicVideoTransition);
        _musicVideoTransitionSeconds = double.IsFinite(s.MusicVideoTransitionSeconds)
            ? Math.Clamp(s.MusicVideoTransitionSeconds, 0.1, 5.0) : 0.75;

        ConfigureBackgroundSlideshow(s);
        ConfigureBezel(s);
        SetCachedImage(AudienceLogoImage, s.LogoImagePath, ref _logoImagePath);
        PositionLogo(s.LogoPosition, s.LogoWidth);

        _kamikazeFontFamily = new FontFamily(string.IsNullOrWhiteSpace(s.KamikazeFontFamily) ? "Segoe UI Black" : s.KamikazeFontFamily);
        _kamikazeFontSize = Math.Clamp(s.KamikazeFontSize, 36, 180);
        _kamikazeBrush = BrushFromHex(s.KamikazeColor, Brushes.Gold);
        KamikazeTextBlock.Text = string.IsNullOrWhiteSpace(s.KamikazeText) ? "KAMIKAZE KARAOKE!" : s.KamikazeText.Trim();
        KamikazeTextBlock.FontFamily = _kamikazeFontFamily;
        KamikazeTextBlock.FontSize = _kamikazeFontSize;
        KamikazeTextBlock.Foreground = _kamikazeBrush;

        RenderNextSingers();
        RebuildScroller();
        UpdateOverlayLayerVisibility();
    }

    private void FitSingerPanel()
    {
        if (SingerTextContent is null || Root.ActualWidth <= 0 || Root.ActualHeight <= 0) return;
        var margin = NextSingerPanel.Margin;
        NextSingerPanel.MaxWidth = Math.Max(1, Root.ActualWidth - margin.Left - margin.Right);
        SingerTextContent.Width = Math.Max(1, NextSingerPanel.MaxWidth - 44);
        SingerTextFit.MaxHeight = Math.Max(1, Root.ActualHeight - margin.Top - margin.Bottom - 28);
    }

    private void RenderNextSingers()
    {
        FitSingerPanel();
        NextSingersStack.Children.Clear();
        foreach (var item in _rotation.Take(Math.Clamp(_enhancementSettings.ComingUpCount, 1, 4)))
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = _showSingerPhotos ? new GridLength(_singerPhotoSize) : new GridLength(0) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var number = new StrokeTextBlock
            {
                Text = $"{item.Position}.",
                FontFamily = _nextFontFamily,
                FontSize = Math.Max(20, _nextFontSize * 0.72),
                FontWeight = FontWeights.Bold,
                Foreground = _nextPositionBrush,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Right,
                Margin = new Thickness(0, 0, 10, 0)
            };
            Grid.SetColumn(number, 0);
            SetTextStroke(number, "Position");
            row.Children.Add(number);

            if (_showSingerPhotos && !string.IsNullOrWhiteSpace(item.PhotoPath) && File.Exists(item.PhotoPath))
            {
                var fit = _singerPhotoFit switch
                {
                    "Fill / crop" => Stretch.UniformToFill,
                    "Stretch" => Stretch.Fill,
                    "Center" => Stretch.None,
                    _ => Stretch.Uniform
                };
                var portrait = new Image
                {
                    Width = _singerPhotoSize,
                    Height = _singerPhotoSize,
                    Stretch = fit,
                    Margin = new Thickness(0, 0, 10, 0),
                    Source = LoadImageUnlocked(item.PhotoPath)
                };
                // Keep every photo inside a predictable square tile.  The selected
                // fit mode controls how the original aspect ratio is handled.
                portrait.Clip = new RectangleGeometry(new Rect(0, 0, _singerPhotoSize, _singerPhotoSize));
                Grid.SetColumn(portrait, 1); Grid.SetRowSpan(portrait, 2); row.Children.Add(portrait);
            }

            var singer = new StrokeTextBlock
            {
                Text = item.SingerName,
                FontFamily = _nextFontFamily,
                FontSize = _nextFontSize,
                FontWeight = FontWeights.Bold,
                Foreground = _nextSingerBrush,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.None,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 14, 0)
            };
            Grid.SetColumn(singer, 2);
            SetTextStroke(singer, "Singer");
            row.Children.Add(singer);

            var songText = string.IsNullOrWhiteSpace(item.SongText) ? "Waiting for song" : item.SongText;
            var song = new StrokeTextBlock
            {
                Text = _showNextSong ? songText : string.Empty,
                FontFamily = _nextFontFamily,
                FontSize = Math.Max(18, _nextFontSize * 0.55),
                Foreground = _nextSongBrush,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Visibility = _showNextSong ? Visibility.Visible : Visibility.Collapsed
            };
            Grid.SetColumn(song, 2);
            SetTextStroke(song, "Song");
            Grid.SetRow(song, 1);
            row.Children.Add(song);

            NextSingersStack.Children.Add(row);
        }
    }

    private void RebuildScroller()
    {
        ScrollerText.Inlines.Clear();

        if (_rotationEnabled && _rotation.Count > 0)
        {
            for (var i = 0; i < _rotation.Count; i++)
            {
                var item = _rotation[i];
                if (i > 0) ScrollerText.Inlines.Add(StrokeRun("   •   ", _rotationScrollerBrush, "Rotation"));
                ScrollerText.Inlines.Add(StrokeRun($"{item.Position}. {item.SingerName}", _rotationScrollerBrush, "Rotation"));
            }
        }
        else if (_rotationEnabled)
        {
            ScrollerText.Inlines.Add(StrokeRun("Singer rotation empty", _rotationScrollerBrush, "Rotation"));
        }

        if (_messageEnabled && !string.IsNullOrWhiteSpace(_venueMessage))
        {
            if (ScrollerText.Inlines.Count > 0) ScrollerText.Inlines.Add(StrokeRun("   ◆   ", _venueScrollerBrush, "Venue"));
            ScrollerText.Inlines.Add(StrokeRun(_venueMessage, _venueScrollerBrush, "Venue"));
        }

        var strokePad = ScrollerText.Inlines.Select(StrokeTextBlock.GetStrokeWidth).DefaultIfEmpty(0).Max() / 2;
        ScrollerText.Padding = new Thickness(strokePad);
        ScrollerText.InvalidateMeasure(); ScrollerText.InvalidateVisual();
        ScrollerText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        ScrollerPanel.Height = Math.Max(52, ScrollerText.DesiredSize.Height + 8);
        Position(_nextSingerPosition);
        ResetScroller();
    }

    private bool _musicVideoShowLogo;
    private bool _musicVideoShowScroller;
    private bool _musicVideoShowSingers;
    private bool _musicVideoShowKamikaze;
    private string _musicVideoTransition = "Cut";
    private string _activeMusicVideoTransition = "Cut";
    private static readonly string[] FancyMusicVideoTransitions =
    {
        "Fade from Black", "Fade from White", "Flash White", "Wipe Left", "Wipe Right", "Wipe Up", "Wipe Down",
        "Zoom Reveal", "Spin Zoom", "Curtain Horizontal", "Curtain Vertical", "Diagonal Sweep", "Neon Sweep"
    };
    private double _musicVideoTransitionSeconds = 0.75;
    private bool _musicVideoTransitionPending;
    private int _musicVideoTransitionGeneration;
    private bool _djAudienceMode;
    private void UpdateOverlayLayerVisibility()
    {
        FitSingerPanel();
        MoveNativeOverlays(_karaokeActive && AudienceMedia.Source is not null && AudienceMedia.NativeActive ? AudienceMedia
            : !_karaokeActive && MusicVideoMedia.Source is not null && MusicVideoMedia.NativeActive ? MusicVideoMedia : null);
        ApplyBezelViewport();
        var musicVideoVisible = !_karaokeActive && MusicVideoMedia.Source is not null;
        var transparentCdg = _karaokeActive && AudienceCdgImage.Source is not null && _cdgPresentation.Enabled;
        var backgroundVisible = !musicVideoVisible && (!_karaokeActive || transparentCdg);
        var backdropOpacity = transparentCdg && double.IsFinite(_cdgPresentation.BackgroundOpacity) ? Math.Clamp(_cdgPresentation.BackgroundOpacity, 0, 1) : 1;
        SingerBackgroundImage.Opacity = SingerBackgroundGif.Opacity = SingerBackgroundVideo.Opacity = backdropOpacity;
        AudienceCdgImage.Opacity = transparentCdg && double.IsFinite(_cdgPresentation.LyricsOpacity) ? Math.Clamp(_cdgPresentation.LyricsOpacity, 0, 1) : 1;
        SingerBackgroundGif.Visibility = backgroundVisible && _backgroundImageEnabled && _backgroundGifPath.Length > 0
            ? Visibility.Visible : Visibility.Collapsed;
        SingerBackgroundVideo.Visibility = backgroundVisible && _backgroundImageEnabled && SingerBackgroundVideo.Source is not null
            ? Visibility.Visible : Visibility.Collapsed;
        MusicVideoMedia.Visibility = musicVideoVisible
            ? Visibility.Visible : Visibility.Collapsed;
        // Informational overlays hide during karaoke; transparent CDG may retain the artwork.
        // The logo is different: if enabled it remains above CD+G/video for the whole show.
        SingerBackgroundImage.Visibility = backgroundVisible && _backgroundImageEnabled && SingerBackgroundImage.Source is not null
            ? Visibility.Visible
            : Visibility.Collapsed;
        AudienceLogoImage.Visibility = (!musicVideoVisible || _musicVideoShowLogo) && _logoEnabled && AudienceLogoImage.Source is not null
            ? Visibility.Visible
            : Visibility.Collapsed;

        KamikazePanel.Visibility = !_djAudienceMode && (!musicVideoVisible || _musicVideoShowKamikaze) && !_karaokeActive && _kamikazeVisible
            ? Visibility.Visible
            : Visibility.Collapsed;

        // Kamikaze mode intentionally replaces the ordinary singer/rotation information so
        // the random selection remains a surprise until the karaoke track actually starts.
        NextSingerPanel.Visibility = (!musicVideoVisible || _musicVideoShowSingers) && !_karaokeActive && !_kamikazeVisible && _showNextSinger && _hasNextSinger
            ? Visibility.Visible
            : Visibility.Collapsed;
        ScrollerPanel.Visibility = (!musicVideoVisible || _musicVideoShowScroller) && !_karaokeActive && !_kamikazeVisible && _scrollerEnabled && ScrollerText.Inlines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SecondScrollerPanel.Visibility = (!musicVideoVisible || _musicVideoShowScroller) && !_karaokeActive && !_kamikazeVisible && _secondEnabled ? Visibility.Visible : Visibility.Collapsed;
        RefreshBroadcastBars(animate: false);
        if (_kamikazeVisible || (musicVideoVisible && !_musicVideoShowSingers)) ClearSingerCallUp();
        if (!backgroundVisible)
        {
            SingerBackgroundTransitionImage.Visibility = Visibility.Collapsed;
            SingerBackgroundTransitionImage.Source = null;
        }
        LayoutScrollers();
        Position(_nextSingerPosition);
        FitSingerPanel();
    }

    private static Brush BrushFromHex(string? value, Brush fallback)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            var converted = ColorConverter.ConvertFromString(value);
            if (converted is Color color)
            {
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                return brush;
            }
        }
        catch { }
        return fallback;
    }

    private static void SetCachedImage(Image image, string? path, ref string cachedPath)
    {
        path = path?.Trim() ?? string.Empty;
        if (string.Equals(path, cachedPath, StringComparison.OrdinalIgnoreCase)) return;
        cachedPath = path;
        image.Source = LoadImageUnlocked(path);
    }

    private static BitmapSource? LoadImageUnlocked(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private void PositionLogo(OverlayPosition position, double width)
    {
        AudienceLogoImage.Width = Math.Clamp(width, 60, 800);
        AudienceLogoImage.HorizontalAlignment = position switch
        {
            OverlayPosition.TopLeft or OverlayPosition.BottomLeft => HorizontalAlignment.Left,
            OverlayPosition.TopRight or OverlayPosition.BottomRight => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center
        };
        AudienceLogoImage.VerticalAlignment = position switch
        {
            OverlayPosition.TopLeft or OverlayPosition.TopCenter or OverlayPosition.TopRight => VerticalAlignment.Top,
            _ => VerticalAlignment.Bottom
        };
        AudienceLogoImage.Margin = position is OverlayPosition.BottomLeft or OverlayPosition.BottomCenter or OverlayPosition.BottomRight
            ? new Thickness(24, 24, 24, 74)
            : new Thickness(24);
    }

    public void ShowCdg(ImageSource source)
    {
        AudienceMedia.Stop();
        AudienceMedia.Source = null;
        AudienceMedia.Visibility = Visibility.Collapsed;
        AudienceCdgImage.Source = source;
        AudienceCdgImage.Visibility = Visibility.Visible;
        _videoPlaying = false;
        UpdateOverlayLayerVisibility();
    }

    public void LoadMutedVideo(string path, bool preferWindows = false)
    {
        AudienceCdgImage.Source = null;
        AudienceCdgImage.Visibility = Visibility.Collapsed;
        AudienceMedia.Visibility = Visibility.Visible;
        AudienceMedia.Source = null;
        _legacyMpegVideo = preferWindows;
        _legacyVideoDriftCount = 0;
        var preferred = AudienceMedia.UseLibVlc;
        try
        {
            if (preferWindows) AudienceMedia.UseLibVlc = false;
            AudienceMedia.Source = new Uri(path);
        }
        finally { AudienceMedia.UseLibVlc = preferred; }
        _videoPlaying = false;
        UpdateOverlayLayerVisibility();
    }

    public void PlayVideo(TimeSpan position)
    {
        if (AudienceMedia.Source is null) return;
        _legacyVideoDriftCount = 0;
        _lastVideoCorrection = DateTime.UtcNow;
        AudienceMedia.Position = AdjustedVideoPosition(position);
        AudienceMedia.Play();
        _videoPlaying = true;
        _videoWaiting = position.TotalSeconds + _videoSyncOffset < 0;
        if (_videoWaiting) AudienceMedia.Pause();
    }

    public void PauseVideo()
    {
        AudienceMedia.Pause();
        _videoPlaying = false;
    }

    public void StopVideo()
    {
        AudienceMedia.Stop();
        _videoPlaying = false;
    }

    public void SetKaraokeTempo(double tempo) => AudienceMedia.Tempo = tempo;
    public void SetMusicTempo(double tempo) => MusicVideoMedia.Tempo = tempo;

    public void SyncVideo(TimeSpan hostPosition)
    {
        if (!_videoPlaying || AudienceMedia.Source is null) return;
        if (hostPosition.TotalSeconds + _videoSyncOffset < 0)
        {
            if (!_videoWaiting) { AudienceMedia.Position = TimeSpan.Zero; AudienceMedia.Pause(); _videoWaiting = true; }
            return;
        }
        if (_videoWaiting) { _videoWaiting = false; AudienceMedia.Position = AdjustedVideoPosition(hostPosition); AudienceMedia.Play(); }
        if ((DateTime.UtcNow - _lastVideoCorrection).TotalMilliseconds < 500) return;
        _lastVideoCorrection = DateTime.UtcNow;
        hostPosition = AdjustedVideoPosition(hostPosition);
        var drift = (AudienceMedia.Position - hostPosition).TotalMilliseconds;
        if (_legacyMpegVideo)
        {
            // Do not repeatedly seek an older recording on one stale clock sample.
            var direction = drift > 300 ? 1 : drift < -300 ? -1 : 0;
            if (direction == 0 || direction != _legacyVideoDriftDirection) _legacyVideoDriftCount = 0;
            _legacyVideoDriftDirection = direction;
            if (direction == 0 || ++_legacyVideoDriftCount < 3) return;
            _legacyVideoDriftCount = 0;
        }
        if (Math.Abs(drift) > 250) AudienceMedia.Position = hostPosition;
    }

    public void ClearKaraokeVisual()
    {
        AudienceMedia.Stop();
        AudienceMedia.Source = null;
        AudienceMedia.Visibility = Visibility.Collapsed;
        AudienceCdgImage.Source = null;
        AudienceCdgImage.Visibility = Visibility.Collapsed;
        _videoPlaying = false;
        UpdateOverlayLayerVisibility();
    }

    public void ShowMusicVideo(string path, TimeSpan position, bool playing)
    {
        var uri = new Uri(path);
        if (MusicVideoMedia.Source is null || !string.Equals(MusicVideoMedia.Source.LocalPath, uri.LocalPath, StringComparison.OrdinalIgnoreCase))
        {
            PrepareMusicVideoTransition();
            MusicVideoMedia.Stop();
            MusicVideoMedia.Source = uri;
        }
        MusicVideoMedia.Position = position;
        _musicVideoPlaying = playing;
        if (!_karaokeActive && playing) MusicVideoMedia.Play();
        else MusicVideoMedia.Pause();
        UpdateOverlayLayerVisibility();
    }

    public void PauseMusicVideo()
    {
        MusicVideoMedia.Pause();
        _musicVideoPlaying = false;
    }

    public void ResumeMusicVideo(TimeSpan position)
    {
        if (MusicVideoMedia.Source is null) return;
        MusicVideoMedia.Position = position;
        _musicVideoPlaying = true;
        if (!_karaokeActive) MusicVideoMedia.Play();
        UpdateOverlayLayerVisibility();
    }

    public void SyncMusicVideo(TimeSpan hostPosition)
    {
        if (!_musicVideoPlaying || _karaokeActive || MusicVideoMedia.Source is null) return;
        var drift = Math.Abs((MusicVideoMedia.Position - hostPosition).TotalMilliseconds);
        if (drift > 250) MusicVideoMedia.Position = hostPosition;
    }

    public void ClearMusicVideo()
    {
        ResetMusicVideoTransitionOverlay();
        MusicVideoMedia.Stop();
        MusicVideoMedia.Source = null;
        MusicVideoMedia.Visibility = Visibility.Collapsed;
        _musicVideoPlaying = false;
        UpdateOverlayLayerVisibility();
    }

    private static string NormalizeMusicVideoTransition(string? transition)
        => transition switch
        {
            "Random Fancy" => "Random Fancy",
            "Fade from Black" => "Fade from Black",
            "Fade from White" => "Fade from White",
            "Flash White" => "Flash White",
            "Wipe Left" => "Wipe Left",
            "Wipe Right" => "Wipe Right",
            "Wipe Up" => "Wipe Up",
            "Wipe Down" => "Wipe Down",
            "Zoom Reveal" => "Zoom Reveal",
            "Spin Zoom" => "Spin Zoom",
            "Curtain Horizontal" => "Curtain Horizontal",
            "Curtain Vertical" => "Curtain Vertical",
            "Diagonal Sweep" => "Diagonal Sweep",
            "Neon Sweep" => "Neon Sweep",
            _ => "Cut"
        };

    private void PrepareMusicVideoTransition()
    {
        _musicVideoTransitionGeneration++;
        ResetMusicVideoTransitionVisuals();
        _activeMusicVideoTransition = _musicVideoTransition == "Random Fancy"
            ? FancyMusicVideoTransitions[Random.Shared.Next(FancyMusicVideoTransitions.Length)]
            : _musicVideoTransition;
        _musicVideoTransitionPending = _activeMusicVideoTransition != "Cut";
        if (!_musicVideoTransitionPending)
        {
            MusicVideoTransitionOverlay.Visibility = Visibility.Collapsed;
            return;
        }

        MusicVideoTransitionOverlay.Background = _activeMusicVideoTransition switch
        {
            "Fade from White" or "Flash White" => Brushes.White,
            "Neon Sweep" => new LinearGradientBrush(
                new GradientStopCollection
                {
                    new(Color.FromRgb(0x05, 0xF2, 0xDB), 0.0),
                    new(Color.FromRgb(0x7C, 0x3A, 0xED), 0.48),
                    new(Color.FromRgb(0xFF, 0x2D, 0x95), 1.0)
                },
                new Point(0, 0.5), new Point(1, 0.5)),
            _ => Brushes.Black
        };
        MusicVideoTransitionOverlay.Visibility = Visibility.Visible;
    }

    private void StartPendingMusicVideoTransition()
    {
        if (!_musicVideoTransitionPending || _karaokeActive || MusicVideoMedia.Source is null) return;
        _musicVideoTransitionPending = false;
        var generation = _musicVideoTransitionGeneration;
        var seconds = Math.Clamp(_musicVideoTransitionSeconds, 0.1, 5.0);
        var duration = TimeSpan.FromSeconds(seconds);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };

        void Finish(object? sender, EventArgs e)
        {
            if (generation != _musicVideoTransitionGeneration) return;
            ResetMusicVideoTransitionOverlay(incrementGeneration: false);
        }

        DoubleAnimation Anim(double from, double to, TimeSpan? customDuration = null)
            => new(from, to, customDuration ?? duration)
            {
                FillBehavior = FillBehavior.Stop,
                EasingFunction = ease
            };

        void FadeOverlay(TimeSpan? customDuration = null)
        {
            var fade = Anim(1, 0, customDuration);
            fade.Completed += Finish;
            MusicVideoTransitionOverlay.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        switch (_activeMusicVideoTransition)
        {
            case "Fade from Black":
            case "Fade from White":
                FadeOverlay();
                return;

            case "Flash White":
                FadeOverlay(TimeSpan.FromSeconds(Math.Clamp(seconds * 0.35, 0.10, 0.50)));
                return;

            case "Wipe Left":
            case "Wipe Right":
            {
                var width = Math.Max(1, Root.ActualWidth > 0 ? Root.ActualWidth : ActualWidth);
                var destination = _activeMusicVideoTransition == "Wipe Left" ? -width : width;
                var wipe = Anim(0, destination);
                wipe.Completed += Finish;
                MusicVideoTransitionTranslate.BeginAnimation(TranslateTransform.XProperty, wipe);
                return;
            }

            case "Wipe Up":
            case "Wipe Down":
            {
                var height = Math.Max(1, Root.ActualHeight > 0 ? Root.ActualHeight : ActualHeight);
                var destination = _activeMusicVideoTransition == "Wipe Up" ? -height : height;
                var wipe = Anim(0, destination);
                wipe.Completed += Finish;
                MusicVideoTransitionTranslate.BeginAnimation(TranslateTransform.YProperty, wipe);
                return;
            }

            case "Zoom Reveal":
            {
                var x = Anim(1, 0);
                var y = Anim(1, 0);
                y.Completed += Finish;
                MusicVideoTransitionScale.BeginAnimation(ScaleTransform.ScaleXProperty, x);
                MusicVideoTransitionScale.BeginAnimation(ScaleTransform.ScaleYProperty, y);
                return;
            }

            case "Spin Zoom":
            {
                var x = Anim(1, 0);
                var y = Anim(1, 0);
                var rotate = Anim(0, 180);
                y.Completed += Finish;
                MusicVideoTransitionScale.BeginAnimation(ScaleTransform.ScaleXProperty, x);
                MusicVideoTransitionScale.BeginAnimation(ScaleTransform.ScaleYProperty, y);
                MusicVideoTransitionRotate.BeginAnimation(RotateTransform.AngleProperty, rotate);
                return;
            }

            case "Curtain Horizontal":
            {
                var close = Anim(1, 0);
                close.Completed += Finish;
                MusicVideoTransitionScale.BeginAnimation(ScaleTransform.ScaleYProperty, close);
                return;
            }

            case "Curtain Vertical":
            {
                var close = Anim(1, 0);
                close.Completed += Finish;
                MusicVideoTransitionScale.BeginAnimation(ScaleTransform.ScaleXProperty, close);
                return;
            }

            case "Diagonal Sweep":
            {
                var width = Math.Max(1, Root.ActualWidth > 0 ? Root.ActualWidth : ActualWidth);
                var height = Math.Max(1, Root.ActualHeight > 0 ? Root.ActualHeight : ActualHeight);
                var x = Anim(0, width);
                var y = Anim(0, -height);
                y.Completed += Finish;
                MusicVideoTransitionTranslate.BeginAnimation(TranslateTransform.XProperty, x);
                MusicVideoTransitionTranslate.BeginAnimation(TranslateTransform.YProperty, y);
                return;
            }

            case "Neon Sweep":
            {
                var width = Math.Max(1, Root.ActualWidth > 0 ? Root.ActualWidth : ActualWidth);
                var sweep = Anim(0, width * 1.15);
                sweep.Completed += Finish;
                MusicVideoTransitionTranslate.BeginAnimation(TranslateTransform.XProperty, sweep);
                return;
            }

            default:
                ResetMusicVideoTransitionOverlay(incrementGeneration: false);
                return;
        }
    }

    private void ResetMusicVideoTransitionVisuals()
    {
        MusicVideoTransitionOverlay.BeginAnimation(UIElement.OpacityProperty, null);
        MusicVideoTransitionTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        MusicVideoTransitionTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        MusicVideoTransitionScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        MusicVideoTransitionScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        MusicVideoTransitionRotate.BeginAnimation(RotateTransform.AngleProperty, null);
        MusicVideoTransitionOverlay.Opacity = 1;
        MusicVideoTransitionTranslate.X = 0;
        MusicVideoTransitionTranslate.Y = 0;
        MusicVideoTransitionScale.ScaleX = 1;
        MusicVideoTransitionScale.ScaleY = 1;
        MusicVideoTransitionRotate.Angle = 0;
        MusicVideoTransitionOverlay.Background = Brushes.Black;
    }

    private void ResetMusicVideoTransitionOverlay(bool incrementGeneration = true)
    {
        if (incrementGeneration) _musicVideoTransitionGeneration++;
        _musicVideoTransitionPending = false;
        _activeMusicVideoTransition = "Cut";
        ResetMusicVideoTransitionVisuals();
        MusicVideoTransitionOverlay.Visibility = Visibility.Collapsed;
    }

    // The music-video surface is a muted visual mirror of Deck 1/Deck 2/quick-play.
    // Its own MediaEnded event must NOT own playlist lifecycle: when two videos are
    // consecutive, the outgoing mirror can report MediaEnded after the host deck has
    // already loaded the next video. Clearing here would then erase video #2 while
    // its deck audio continues. The host music player is the authoritative end event
    // and explicitly calls ClearMusicVideo/ShowMusicVideo during queue advancement.
    private void MusicVideo_Failed(object? sender, EventArgs e) => ClearMusicVideo();

    private AudienceVideoSurface? _overlayOwner;
    private void MoveNativeOverlays(AudienceVideoSurface? target)
    {
        if (_overlayOwner == target) return;
        if (_overlayOwner is not null) _overlayOwner.Overlay = null;
        else Root.Children.Remove(AudienceOverlays);
        _overlayOwner = target;
        if (target is not null) target.Overlay = AudienceOverlays;
        else Root.Children.Add(AudienceOverlays);
    }

    private void Position(OverlayPosition p)
    {
        NextSingerPanel.HorizontalAlignment = p switch
        {
            OverlayPosition.TopLeft or OverlayPosition.BottomLeft => System.Windows.HorizontalAlignment.Left,
            OverlayPosition.TopRight or OverlayPosition.BottomRight => System.Windows.HorizontalAlignment.Right,
            _ => System.Windows.HorizontalAlignment.Center
        };
        NextSingerPanel.VerticalAlignment = p switch
        {
            OverlayPosition.TopLeft or OverlayPosition.TopCenter or OverlayPosition.TopRight => System.Windows.VerticalAlignment.Top,
            _ => System.Windows.VerticalAlignment.Bottom
        };
        NextSingerPanel.Margin = new Thickness(
            30,
            ScrollerClearance(true),
            30,
            ScrollerClearance(false));
    }

    private void ResetScroller()
    {
        if (ScrollerText is null || ScrollerPanel is null) return;
        ScrollerText.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(ScrollerText, Math.Max(Root.ActualWidth, 10));
        Canvas.SetTop(ScrollerText, Math.Max(0, (ScrollerPanel.ActualHeight - ScrollerText.DesiredSize.Height) / 2));
        LayoutScrollers();
        Canvas.SetLeft(SecondScrollerText, Math.Max(Root.ActualWidth, 10));
        Position(_nextSingerPosition);
        _lastSeconds = _clock.Elapsed.TotalSeconds;
    }

    private double ScrollerClearance(bool top)
    {
        var result = 30d;
        foreach (var bar in new[] { ScrollerPanel, SecondScrollerPanel })
            if (bar.Visibility == Visibility.Visible && (bar.VerticalAlignment == VerticalAlignment.Top) == top)
                result = Math.Max(result, bar.Height + 22 + (top ? bar.Margin.Top : bar.Margin.Bottom));
        return result;
    }

    private void LayoutScrollers()
    {
        if (SecondScrollerPanel is null) return;
        // Each bar stays inside its own half of the audience area, including inset.
        var half = Math.Max(1, (Root.ActualHeight > 0 ? Root.ActualHeight : Math.Max(Height, 2)) / 2 - 2);
        Place(ScrollerPanel, ScrollerText, _scrollerAtTop, _scrollerEdgeInset);
        Place(SecondScrollerPanel, SecondScrollerText, !_scrollerAtTop, _secondInset);
        void Place(Border bar, StrokeTextBlock text, bool top, double inset)
        {
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            bar.Height = Math.Min(half, Math.Max(52, text.DesiredSize.Height + 8));
            inset = Math.Min(inset, Math.Max(0, half - bar.Height));
            bar.VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            bar.Margin = top ? new Thickness(0, inset, 0, 0) : new Thickness(0, 0, 0, inset);
            Canvas.SetTop(text, Math.Max(0, (bar.Height - text.DesiredSize.Height) / 2));
        }
    }

    private void TickScroller()
    {
        var now = _clock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(now - _lastSeconds, 0, 0.1);
        _lastSeconds = now;
        Advance(ScrollerPanel, ScrollerText, _speed);
        Advance(SecondScrollerPanel, SecondScrollerText, _secondSpeed);
        void Advance(Border bar, StrokeTextBlock text, double speed)
        {
            if (bar.Visibility != Visibility.Visible) return;
            var left = Canvas.GetLeft(text);
            if (double.IsNaN(left)) left = Root.ActualWidth;
            left -= speed * dt;
            if (left + text.ActualWidth < 0) left = Math.Max(Root.ActualWidth, 10);
            Canvas.SetLeft(text, left);
        }
    }

    private void TickScrollerSafe()
    {
        try
        {
            TickScroller();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var now = DateTime.UtcNow;
            if (now - _lastTickerErrorUtc < TimeSpan.FromMinutes(1)) return;
            _lastTickerErrorUtc = now;
            App.WriteDiagnostic("AUDIENCE TICKER", ex.ToString());
        }
    }
}

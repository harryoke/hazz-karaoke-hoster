using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using HazzKaraokeHoster.App;
using HazzKaraokeHoster.Playback;

// Actual production preview lifecycle; media/audio/audience adapters are in-memory.
// No user data, separator process, audio endpoint or singer queue is opened.
internal static class KaraokePreviewChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var host = new MainWindow();
        host.DeckAMedia.SetStemMix(1, 8);
        host.DeckBMedia.SetStemMix(2, 9);
        host.TestPreviewToggle();
        check(!host.PreviewActive && host.PreviewStatus.Contains("Load"), "empty karaoke preview stays idle");
        foreach (var kind in new[] { KaraokePackageKind.Video, KaraokePackageKind.CdgPair })
        {
            host.ConfigurePreview(kind);
            host.TestPreviewToggle();
            check(host.PreviewActive && !host.PerformanceActive &&
                host.PreviewMedia.IsMuted && host.PreviewMedia.Volume == 0 &&
                host.PreviewAudio.Volume == 0 && host.PreviewAudio.Pauses > 0 &&
                host.PreviewMedia.State == "playing",
                $"{kind} preview starts the visual clock with both karaoke audio paths muted");
            check(host.DeckAMedia.StemMuted == 1 && host.DeckAMedia.StemSolo == 8 &&
                host.DeckBMedia.StemMuted == 2 && host.DeckBMedia.StemSolo == 9 &&
                host.PreviewAudience.Active && host.PreviewAudience.VideoPlays == (kind == KaraokePackageKind.Video ? 1 : 0),
                $"{kind} preview reaches the audience without changing either music deck");
            host.TestPreviewPause();
            check(host.PreviewPaused && host.PreviewMedia.State == "paused" &&
                host.PreviewMedia.Volume == 0 && host.PreviewAudio.Volume == 0,
                $"{kind} preview pauses silently");
            host.TestPreviewPause();
            check(!host.PreviewPaused && host.PreviewMedia.State == "playing" &&
                host.PreviewMedia.Volume == 0 && host.PreviewAudio.Volume == 0,
                $"{kind} preview resumes without enabling karaoke audio");
            host.TestPreviewToggle();
            check(!host.PreviewActive && !host.PreviewAudience.Active &&
                host.PreviewMedia.Position == TimeSpan.Zero && host.PreviewMedia.State == "stopped" &&
                !host.PreviewMedia.IsMuted && host.PreviewMedia.Volume == 0.9 &&
                host.PreviewAudio.Volume == 0.9 && host.MusicPictureRestores > 0,
                $"{kind} ending preview restores the loaded track and music picture");
        }

        host.ConfigurePreview(KaraokePackageKind.Video);
        host.PreviewMedia.IsMuted = true;
        host.TestPreviewToggle(); host.TestEndPreview();
        check(host.PreviewMedia.IsMuted, "ending preview preserves an already-muted host audio path");
        host.ConfigurePreview(KaraokePackageKind.Video);
        host.PerformanceActive = true;
        host.TestPreviewToggle();
        check(!host.PreviewActive && host.PreviewMedia.Volume == 0.9, "preview cannot mute an active karaoke performance");
        host.PerformanceActive = false;
        host.ConfigurePreview(KaraokePackageKind.AudioOnly);
        host.TestPreviewToggle();
        check(!host.PreviewActive && host.PreviewMedia.State == "stopped", "audio-only files cannot start a visual preview");
        host.ConfigurePreview(KaraokePackageKind.Video);
        host.FailPreviewAudience = true;
        host.TestPreviewToggle();
        check(!host.PreviewActive && !host.PreviewMedia.IsMuted && host.PreviewAudio.Volume == 0.9,
            "failed audience startup restores mute and volume state");
        host.Close();
    }
}

namespace HazzKaraokeHoster.App
{
    public sealed class PreviewTestMedia
    {
        public Uri? Source;
        public bool IsMuted;
        public double Volume = 0.9;
        public TimeSpan Position;
        public string State = "stopped";
        public void Play() => State = "playing";
        public void Pause() => State = "paused";
        public void Stop() { State = "stopped"; Position = TimeSpan.Zero; }
    }
    public sealed class PreviewTestAudio
    {
        public double Volume = 0.9;
        public int Pauses;
        public void Pause() => Pauses++;
        public void SetVolume(double volume) => Volume = volume;
    }
    public sealed class PreviewTestAudience
    {
        public bool Active;
        public int VideoPlays;
        public void SetKaraokeActive(bool active) => Active = active;
        public void PlayVideo(TimeSpan position) => VideoPlays++;
        public void PauseVideo() { }
        public void ClearKaraokeVisual() { }
    }
    public sealed class PreviewTestDecoder { public void Reset() { } }

    public partial class MainWindow
    {
        private bool _karaokeLoadInProgress, _karaokeStartInProgress, _callingNextSinger;
        private bool _karaokePlaying, _karaokePaused, _karaokePresentationActive;
        private KaraokePackage? _karaokePackage;
        private readonly PreviewTestMedia KaraokeMedia = new();
        private readonly PreviewTestAudio _pitchAudio = new();
        private readonly PreviewTestAudience _audience = new();
        private readonly PreviewTestDecoder _cdgDecoder = new();
        private readonly DispatcherTimer _karaokeVisualTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
        private int _lastRenderedCdgVersion;
        private readonly Button KaraokePreviewButton = new(), KaraokePauseButton = new();
        private readonly TextBlock SearchStatus = new();
        public bool FailPreviewAudience;
        public int MusicPictureRestores;
        public bool PreviewActive => _karaokePreviewActive;
        public bool PreviewPaused => _karaokePreviewPaused;
        public bool PerformanceActive { get => _karaokePresentationActive; set => _karaokePresentationActive = value; }
        public PreviewTestMedia PreviewMedia => KaraokeMedia;
        public PreviewTestAudio PreviewAudio => _pitchAudio;
        public PreviewTestAudience PreviewAudience => _audience;
        public string PreviewStatus => SearchStatus.Text;

        public void TestPreviewToggle() => KaraokePreview_Click(this, new RoutedEventArgs());
        public void TestPreviewPause() => PauseKaraokePreview();
        public void TestEndPreview() => EndKaraokePreview();
        public void ConfigurePreview(KaraokePackageKind kind)
        {
            _karaokePackage = new() { Kind = kind, SourcePath = "test.mp4", PlaybackPath = "test.mp4" };
            KaraokeMedia.Source = new Uri("file:///C:/test.mp4");
            KaraokeMedia.IsMuted = false;
            _audience.VideoPlays = 0;
        }
        private void CancelKaraokeStopFade() { }
        private void CloseTempoEditor() { }
        private void RenderCdgAtCurrentPosition(bool force = false) { }
        private PreviewTestAudience EnsureAudienceWindow(bool show = true)
        {
            if (FailPreviewAudience) throw new InvalidOperationException("test audience failure");
            return _audience;
        }
        private void ApplyCurrentKaraokeVisualToAudience() { }
        private void ApplyCurrentMusicVideoToAudience() => MusicPictureRestores++;
        private void StartKaraokeVisualUpdates() => _karaokeVisualTimer.Start();
        private void RestoreKaraokePlaybackVolume() { KaraokeMedia.Volume = 0.9; _pitchAudio.SetVolume(0.9); }
    }
}

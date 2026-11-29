using System.Windows;
using HazzKaraokeHoster.Playback;

namespace HazzKaraokeHoster.App;

public partial class MainWindow
{
    private bool _karaokePreviewActive, _karaokePreviewPaused, _karaokePreviewOriginalMuted;

    private void KaraokePreview_Click(object sender, RoutedEventArgs e)
    {
        if (_karaokePreviewActive)
        {
            EndKaraokePreview();
            SearchStatus.Text = "Karaoke preview ended • music continues";
            return;
        }
        if (_karaokeLoadInProgress || _karaokeStartInProgress || _callingNextSinger)
        {
            SearchStatus.Text = "Wait for the karaoke track to finish loading before previewing.";
            return;
        }
        if (_karaokePlaying || _karaokePaused || _karaokePresentationActive)
        {
            SearchStatus.Text = "Stop the karaoke performance before using silent preview.";
            return;
        }
        if (_karaokePackage is null || KaraokeMedia.Source is null)
        {
            SearchStatus.Text = "Load a karaoke file before using Preview.";
            return;
        }
        if (_karaokePackage.Kind == KaraokePackageKind.AudioOnly)
        {
            SearchStatus.Text = "Silent preview needs CD+G graphics or a video karaoke file.";
            return;
        }

        try
        {
            CancelKaraokeStopFade();
            CloseTempoEditor();
            _karaokePreviewOriginalMuted = KaraokeMedia.IsMuted;
            _karaokePreviewActive = true;
            _karaokePreviewPaused = true;
            // Both audio paths are silenced before starting the visual clock.
            _pitchAudio.Pause();
            KaraokeMedia.IsMuted = true;
            KaraokeMedia.Volume = 0;
            _pitchAudio.SetVolume(0);
            KaraokeMedia.Stop();
            KaraokeMedia.Position = TimeSpan.Zero;
            _cdgDecoder?.Reset();
            _lastRenderedCdgVersion = -1;
            RenderCdgAtCurrentPosition(force: true);
            var audience = EnsureAudienceWindow(show: true);
            audience.SetKaraokeActive(true);
            ApplyCurrentKaraokeVisualToAudience();
            KaraokeMedia.Play();
            _karaokePreviewPaused = false;
            if (_karaokePackage.Kind == KaraokePackageKind.Video) audience.PlayVideo(TimeSpan.Zero);
            StartKaraokeVisualUpdates();
            KaraokePreviewButton.Content = "END PREVIEW";
            KaraokePreviewButton.Tag = "Active";
            SearchStatus.Text = "Silent karaoke preview • music continues • PLAY starts the performance from the beginning";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            EndKaraokePreview();
            SearchStatus.Text = "Could not start karaoke preview: " + ex.Message;
        }
    }

    private void PauseKaraokePreview()
    {
        _karaokePreviewPaused = !_karaokePreviewPaused;
        if (_karaokePreviewPaused)
        {
            KaraokeMedia.Pause();
            _audience?.PauseVideo();
            _karaokeVisualTimer.Stop();
            KaraokePauseButton.Content = "▶ RESUME";
        }
        else
        {
            KaraokeMedia.Play();
            if (_karaokePackage?.Kind == KaraokePackageKind.Video) _audience?.PlayVideo(KaraokeMedia.Position);
            StartKaraokeVisualUpdates();
            KaraokePauseButton.Content = "Ⅱ PAUSE";
        }
    }

    private void EndKaraokePreview()
    {
        if (!_karaokePreviewActive) return;
        // Do not call music handoff, singer checkout, history or rotation methods.
        KaraokeMedia.Stop();
        _karaokeVisualTimer.Stop();
        KaraokeMedia.Position = TimeSpan.Zero;
        _pitchAudio.Pause();
        _karaokePreviewActive = _karaokePreviewPaused = false;
        KaraokeMedia.IsMuted = _karaokePreviewOriginalMuted;
        RestoreKaraokePlaybackVolume();
        _cdgDecoder?.Reset();
        _lastRenderedCdgVersion = -1;
        RenderCdgAtCurrentPosition(force: true);
        _audience?.ClearKaraokeVisual();
        ApplyCurrentMusicVideoToAudience();
        _audience?.SetKaraokeActive(_karaokePresentationActive);
        KaraokePreviewButton.Content = "PREVIEW";
        KaraokePreviewButton.Tag = null;
        KaraokePauseButton.Content = "Ⅱ PAUSE";
    }
}

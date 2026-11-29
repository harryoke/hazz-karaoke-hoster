using System.Windows;
using System.Windows.Controls;

namespace HazzKaraokeHoster.App;

public static class KaraokeMediaStart
{
    public static async Task PrepareSeekAsync(MediaElement media, TimeSpan target, bool alreadyOpened, CancellationToken token)
    {
        if (target <= TimeSpan.Zero) return;
        var source = media.Source ?? throw new InvalidOperationException("No karaoke source loaded.");
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var volume = media.Volume;
        void Opened(object? sender, RoutedEventArgs e) => ready.TrySetResult();
        void Failed(object? sender, ExceptionRoutedEventArgs e) => ready.TrySetException(e.ErrorException);
        media.MediaOpened += Opened;
        media.MediaFailed += Failed;
        try
        {
            token.ThrowIfCancellationRequested();
            media.Volume = 0;
            if (alreadyOpened) ready.TrySetResult();
            // WPF may not open a manually controlled MediaElement until first Play.
            media.Play();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            token.ThrowIfCancellationRequested();
            if (media.Source != source) throw new OperationCanceledException("Karaoke source changed.");
            media.Pause();
            media.Position = target;
        }
        finally
        {
            media.MediaOpened -= Opened;
            media.MediaFailed -= Failed;
            if (media.Source == source)
            {
                media.Pause();
                media.Volume = volume;
            }
        }
    }
}

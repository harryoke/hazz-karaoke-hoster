using HazzKaraokeHoster.App;
using System.Windows;
using System.Windows.Controls;
using System.IO;
using System.Diagnostics;

internal static class LegacyMpegChecks
{
    public static int Run(string source, string cache)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            var player = new MediaElement { IsMuted = true, LoadedBehavior = MediaState.Manual };
            var window = new Window { Content = player, Width = 320, Height = 240, ShowActivated = false };
            try
            {
                var watch = Stopwatch.StartNew();
                using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                string path = await LegacyMpegKaraoke.PrepareAsync(source, cache, stop.Token);
                Console.WriteLine($"Prepared in {watch.Elapsed.TotalSeconds:F1}s: {new FileInfo(path).Length} bytes");
                if (path != await LegacyMpegKaraoke.PrepareAsync(source, cache, stop.Token)) throw new Exception("Cache miss");
                var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                player.MediaOpened += (_, _) => opened.TrySetResult();
                player.MediaFailed += (_, e) => opened.TrySetException(e.ErrorException);
                window.Show();
                player.Source = new Uri(path);
                player.Play();
                await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await Task.Delay(1800);
                if (!player.HasAudio || player.NaturalVideoWidth == 0 || player.Position.TotalSeconds < 0.5)
                    throw new Exception("Windows player needs audio, picture, and an advancing clock");
                Console.WriteLine($"PASS cached MPEG gives Windows audio, {player.NaturalVideoWidth}x{player.NaturalVideoHeight} picture and a moving playback clock");
                app.Shutdown(0);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
            finally { player.Close(); window.Close(); }
        };
        return app.Run();
    }
}

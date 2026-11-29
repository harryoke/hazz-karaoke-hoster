using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using HazzKaraokeHoster.App;
using HazzKaraokeHoster.Playback;
using NAudio.Wave;
using NAudio.CoreAudioApi;

internal static class PlaybackHandoffChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        Console.WriteLine("PASS " + message);
    }
    public static int Run(string video, string root)
    {
        Directory.CreateDirectory(root);
        string audio = Path.Combine(root, "silent-intro.wav");
        string shortAudio = Path.Combine(root, "short.wav");
        CreateTone(audio, 14, 4); CreateTone(shortAudio, 2, 0);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                var fade = new CrossfadeProgress(); fade.Start(4);
                Check(fade.Advance(TimeSpan.Zero) == 0, "new fade begins at outgoing deck");
                var before = fade.Advance(TimeSpan.FromMilliseconds(50));
                var after = fade.Advance(TimeSpan.FromSeconds(12));
                Check(after > before && after < 0.05, "dispatcher stall cannot instantly complete a fade");
                double last = after;
                for (int i = 0; i < 90; i++)
                {
                    var next = fade.Advance(TimeSpan.FromMilliseconds(50));
                    CheckStep(next >= last, "Fade must be monotonic"); last = next;
                }
                Check(last == 1, "delivered fade steps reach the incoming deck");
                fade.Start(4);
                Check(fade.Advance(TimeSpan.FromSeconds(-2)) == 0, "negative clock movement does not advance fade");

                var audible = await SilenceDetector.FindNextAudibleAsync(audio, TimeSpan.Zero);
                Check(audible is { TotalSeconds: >= 3.8 and <= 4.1 }, "real silence scan finds generated four-second intro");
                var target = audible!.Value - TimeSpan.FromSeconds(0.5);
                using var devices = new MMDeviceEnumerator();
                using var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                foreach (bool native in new[] { false, true })
                {
                    var media = new MediaElement { LoadedBehavior = MediaState.Manual, IsMuted = true };
                    var host = new Window { Content = media, Width = 320, Height = 200, ShowActivated = false };
                    var audience = new AudienceWindow { Width = 320, Height = 200, ShowActivated = false };
                    var pitch = await RealtimePitchAudioPlayer.PrepareAsync(audio, device.ID);
                    pitch.SetVolume(0);
                    try
                    {
                        host.Show(); audience.Show();
                        media.Source = new Uri(Path.GetFullPath(video));
                        await KaraokeMediaStart.PrepareSeekAsync(media, target, false, CancellationToken.None);
                        audience.SetVideoEnginePreference(native); audience.SetKaraokeActive(true);
                        audience.LoadMutedVideo(Path.GetFullPath(video));
                        audience.PlayVideo(target);
                        pitch.Play(target); media.Play();
                        var surface = (AudienceVideoSurface)audience.FindName("AudienceMedia");
                        await Task.Delay(1000);
                        Check(media.Position >= target && surface.Position >= target && pitch.Position >= target,
                            $"skip target is shared by host, audio and {(native ? "VLC" : "Windows")} audience");
                        var timer = Stopwatch.StartNew();
                        while (timer.Elapsed < TimeSpan.FromSeconds(4))
                        {
                            await Task.Delay(150);
                            audience.SyncVideo(media.Position);
                            pitch.SyncTo(media.Position);
                            CheckStep(media.Position >= target && pitch.Position >= target && surface.Position >= target,
                                "Automatic sync must not return to the intro");
                        }
                        Check(Math.Abs((surface.Position - media.Position).TotalSeconds) < 0.9,
                            $"{(native ? "VLC" : "Windows")} audience stays aligned without restarting after skip");
                        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
                        bool stopped = false;
                        try { await KaraokeMediaStart.PrepareSeekAsync(media, target, true, cancelled.Token); }
                        catch (OperationCanceledException) { stopped = true; }
                        Check(stopped, "Stop can cancel pending seek preparation");
                    }
                    finally
                    {
                        media.Close(); host.Close(); audience.Close();
                        await Task.Run(pitch.Dispose);
                    }
                }

                var routed = new RoutedMusicElement { Source = new Uri(Path.GetFullPath(shortAudio)), IsMuted = true };
                var routedHost = new Window { Content = routed, Width = 200, Height = 140, ShowActivated = false };
                int ends = 0; routed.MediaEnded += (_, _) => ends++;
                try
                {
                    routedHost.Show(); routed.Play();
                    routed.RaiseEvent(new RoutedEventArgs(MediaElement.MediaEndedEvent, routed));
                    Check(ends == 0, "stale WPF ended event cannot complete a routed music handover");
                    var timer = Stopwatch.StartNew();
                    while (ends == 0 && timer.Elapsed < TimeSpan.FromSeconds(6)) await Task.Delay(50);
                    Check(ends == 1, "routed audio end is delivered once after real EOF");
                }
                finally { routed.Close(); routedHost.Close(); }
                var cued = new RoutedMusicElement { Source = new Uri(Path.GetFullPath(audio)), IsMuted = true };
                try
                {
                    typeof(RoutedMusicElement).GetMethod("PlayFrom", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(cued, new object[] { TimeSpan.FromSeconds(7) });
                    var reader = (MediaFoundationReader)typeof(RoutedMusicElement).GetField("_reader", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cued)!;
                    Check(reader.CurrentTime.TotalSeconds >= 6.9, "new routed decoder starts at explicit cue before its first audible buffer");
                    cued.Pause();
                    Check(reader.CurrentTime.TotalSeconds >= 6.9, "cue is retained when pausing newly started audio");
                }
                finally { cued.Close(); }
                var broken = new RoutedMusicElement { Source = new Uri(Path.GetFullPath(shortAudio)), OutputDeviceId = "missing-test-device" };
                bool failed = false; broken.RoutingFailed += _ => failed = true; broken.Play();
                var playing = (bool)typeof(RoutedMusicElement).GetProperty("AudioIsPlaying", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(broken)!;
                Check(failed && !playing, "failed incoming output cannot be treated as a playing deck");
                broken.Close();
                Console.WriteLine("ALL PLAYBACK HANDOFF CHECKS PASSED");
                app.Shutdown(0);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
        };
        return app.Run();
    }
    private static void CheckStep(bool ok, string message) { if (!ok) throw new Exception(message); }
    private static void CreateTone(string path, int seconds, int silence)
    {
        using var writer = new WaveFileWriter(path, new WaveFormat(44100, 16, 2));
        for (int i = 0; i < 44100 * seconds; i++)
        {
            float v = i < 44100 * silence ? 0 : (float)(0.03 * Math.Sin(i * 2 * Math.PI * 440 / 44100));
            writer.WriteSample(v); writer.WriteSample(v);
        }
    }
}

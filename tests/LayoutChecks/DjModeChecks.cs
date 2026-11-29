using System.IO;
using System.Reflection;
using System.Xml.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HazzKaraokeHoster.App;
using HazzKaraokeHoster.Core.Models;

internal static class DjModeChecks
{
    private static void Check(bool ok, string text) { if (!ok) throw new Exception(text); Console.WriteLine("PASS " + text); }
    private static IEnumerable<DependencyObject> Walk(DependencyObject o)
    {
        yield return o;
        foreach (var child in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>())
            foreach (var nested in Walk(child)) yield return nested;
    }
    internal static void Run(string xaml, string folder)
    {
        Directory.CreateDirectory(folder);
        var app = new Application();
        var doc = XDocument.Load(xaml); XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        doc.Root!.Attribute(x + "Class")!.Remove();
        foreach (var el in doc.Descendants().ToArray())
        {
            if (el.Name.LocalName == "EventSetter") { el.Remove(); continue; }
            foreach (var a in el.Attributes().ToArray())
                if (!a.IsNamespaceDeclaration && a.Name.NamespaceName == "" &&
                    (System.Text.RegularExpressions.Regex.IsMatch(a.Value, @"^[A-Za-z][A-Za-z0-9]*_[A-Za-z0-9_]+$") || a.Value == "OverlayChanged" || a.Value == "CdgPresentationChanged")) a.Remove();
            if (el.Name.LocalName == "Image" && el.Attribute("Source") is {} source)
                source.Value = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(xaml)!, source.Value));
        }
        var markup = doc.ToString().Replace("clr-namespace:HazzKaraokeHoster.App\"", "clr-namespace:HazzKaraokeHoster.App;assembly=Hazz Karaoke Hoster\"");
        var window = (Window)XamlReader.Parse(markup);
        T Find<T>(string name) => (T)window.FindName(name);
        var deck1 = new RoutedMusicElement(); var deck2 = new RoutedMusicElement();
        var host = Find<StackPanel>("DjDeckControlsHost");
        var controls1 = new DjDeckControls("DECK 1 • STEMS + FX", () => deck1);
        var controls2 = new DjDeckControls("DECK 2 • STEMS + FX", () => deck2);
        host.Children.Add(controls1); host.Children.Add(controls2);
        var type = typeof(MainWindow).Assembly.GetType("HazzKaraokeHoster.App.ConsoleSkinLayout")!;
        var engine = Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { window }, null)!;
        void Apply(string name)
        {
            type.GetMethod("Apply", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(engine, new object[] { name, false, false });
            Find<RowDefinition>("DeckAPlayerRow").Height = GridLength.Auto;
            Find<RowDefinition>("DeckBPlayerRow").Height = GridLength.Auto;
        }
        Find<RowDefinition>("DeckAPlayerRow").Height = GridLength.Auto;
        Find<RowDefinition>("DeckBPlayerRow").Height = GridLength.Auto;
        var automation = Find<Border>("MusicAutomationPanel"); var originalHome = automation.Parent;
        var playlist = Find<ListBox>("DeckAPlaylist"); var originalList = playlist.Items;
        Apply("DJ");
        Find<CheckBox>("SmartDjMixCheck").IsChecked = true;
        Find<TextBlock>("SmartDjMixStatus").Visibility = Visibility.Visible;
        Find<TextBlock>("SmartDjMixStatus").Text = "SMART DJ • D1 120.0 BPM • D2 124.0 BPM • 16-beat mixes";
        Check(Find<Grid>("KaraokeWorkspace").Visibility == Visibility.Collapsed && Find<Grid>("DjWorkspace").Visibility == Visibility.Visible, "DJ skin replaces the entire karaoke centre");
        Check(ReferenceEquals(automation.Parent, Find<Grid>("DjAutomationHost")), "DJ mode reuses the original fade and crossfader controls");
        Check(Walk(host).OfType<ToggleButton>().Count() == 18, "both DJ decks expose all stem mute/solo controls and FX enable switches");
        var fx = Walk(controls2).OfType<Button>().First(b => b.Content?.ToString() == "ECHO");
        fx.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(deck2.Effects.Enabled && deck2.Effects.Mode == "Echo" && !deck1.Effects.Enabled, "Deck 2 FX controls affect only Deck 2");
        (deck1, deck2) = (deck2, deck1); controls2.Refresh();
        fx.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(deck2.Effects.Enabled && deck2.Effects.Mode == "Echo", "DJ FX buttons resolve the current deck player after a cue swap");
        var viewport = Find<Grid>("HostViewport"); var layout = Find<Grid>("HostLayout");
        foreach (var size in new[] { (1920,1080), (1366,768), (1024,768), (800,600), (853,480) })
        {
            double scale = Math.Min(1, Math.Min(size.Item1 / 1696d, size.Item2 / 1116d));
            layout.Width = Math.Max(1680, size.Item1 / scale - 16); layout.Height = Math.Max(1100, size.Item2 / scale - 16);
            viewport.Measure(new Size(size.Item1, size.Item2)); viewport.Arrange(new Rect(0, 0, size.Item1, size.Item2)); viewport.UpdateLayout();
            var dj = Find<Grid>("DjWorkspace"); var scroll = Walk(dj).OfType<ScrollViewer>().First();
            Check(dj.ActualWidth > 400 && scroll.ExtentWidth <= scroll.ViewportWidth + 1 && automation.ActualHeight > 50, $"DJ layout at {size.Item1}x{size.Item2} fits horizontally and retains mixing controls");
            scroll.ScrollToEnd(); viewport.UpdateLayout();
            Check(scroll.VerticalOffset + scroll.ViewportHeight >= scroll.ExtentHeight - 1, "all DJ controls remain reachable by scrolling");
            scroll.ScrollToHome(); viewport.UpdateLayout();
            if (size.Item1 == 1366)
            {
                var bitmap = new RenderTargetBitmap(1366, 768, 96, 96, PixelFormats.Pbgra32); bitmap.Render(viewport);
                var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.Combine(folder, "dj-layout.png")); png.Save(file);
            }
        }
        foreach (string skin in new[] { "Classic", "DJ", "Copper", "DJ", "Midnight", "DJ", "Classic" }) Apply(skin);
        Check(ReferenceEquals(automation.Parent, originalHome) && Grid.GetRow(automation) == 4 && Find<Grid>("KaraokeWorkspace").Visibility == Visibility.Visible, "switching back restores the karaoke workspace and mixing controls");
        Check(ReferenceEquals(playlist.Items, originalList), "skin changes retain the original deck playlists");
        var settingsType = typeof(MainWindow).Assembly.GetType("HazzKaraokeHoster.App.UiLayoutSettings")!;
        var store = typeof(MainWindow).Assembly.GetType("HazzKaraokeHoster.App.UiLayoutSettingsStore")!;
        var defaults = Activator.CreateInstance(settingsType, nonPublic: true)!;
        Check(!(bool)settingsType.GetProperty("SmartDjMixEnabled")!.GetValue(defaults)! && (int)settingsType.GetProperty("SmartDjMixBeats")!.GetValue(defaults)! == 16,
            "Smart DJ is opt-in with a 16-beat default");
        var settingsPath = Path.Combine(folder, "settings.json");
        File.WriteAllText(settingsPath, "{\"AudienceBackgroundFolderPath\":\"karaoke-visuals\",\"DjAudienceFolderPath\":\"dj-visuals\",\"SmartDjMixEnabled\":true,\"SmartDjMixBeats\":32,\"SingleDeckMode\":true,\"KaraokeOnlyMode\":true,\"KaraokeFocusMode\":true}");
        store.GetMethod("SaveSkinTo", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[] { settingsPath, "DJ" });
        var saved = store.GetMethod("LoadFrom", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[] { settingsPath })!;
        Check((string)settingsType.GetProperty("DjAudienceFolderPath")!.GetValue(saved)! == "dj-visuals" && (string)settingsType.GetProperty("AudienceBackgroundFolderPath")!.GetValue(saved)! == "karaoke-visuals", "DJ skin persistence retains independent DJ and karaoke folders");
        Check((bool)settingsType.GetProperty("SmartDjMixEnabled")!.GetValue(saved)! && (int)settingsType.GetProperty("SmartDjMixBeats")!.GetValue(saved)! == 32,
            "skin changes retain the Smart DJ option and chosen beat count");
        Check(new[] { "SingleDeckMode", "KaraokeOnlyMode", "KaraokeFocusMode" }.All(name => !(bool)settingsType.GetProperty(name)!.GetValue(saved)!), "DJ mode restores with two music decks rather than conflicting karaoke modes");
        var audience = new AudienceWindow();
        try
        {
            audience.Apply(new AudienceOverlaySettings { DjMode = true, ScrollerEnabled = true, SecondScrollerEnabled = true, SecondScrollerText = "karaoke", ShowNextSinger = true });
            string normal = Path.Combine(folder, "karaoke-visuals"), djFolder = Path.Combine(folder, "dj-visuals");
            Directory.CreateDirectory(normal); Directory.CreateDirectory(djFolder);
            var slideField = typeof(AudienceWindow).GetField("_slideshowFolder", BindingFlags.Instance | BindingFlags.NonPublic)!;
            audience.Apply(new AudienceOverlaySettings { BackgroundImageEnabled = true, BackgroundFolderPath = normal });
            Check((string)slideField.GetValue(audience)! == normal, "normal audience selects the karaoke slideshow folder");
            audience.Apply(new AudienceOverlaySettings { DjMode = true, BackgroundImageEnabled = true, BackgroundFolderPath = djFolder, SecondScrollerEnabled = true, SecondScrollerText = "karaoke" });
            Check((string)slideField.GetValue(audience)! == djFolder, "DJ audience replaces the running slideshow folder");
            audience.ShowKamikazeBanner();
            foreach (var name in new[] { "NextSingerPanel", "ScrollerPanel", "SecondScrollerPanel", "KamikazePanel", "QueueStatusPanel", "SingerCallUpPanel", "NowSingingPanel" })
                Check(((UIElement)audience.FindName(name)).Visibility != Visibility.Visible, "DJ audience suppresses " + name);
            audience.Apply(new AudienceOverlaySettings { DjMode = false, BackgroundImageEnabled = true, BackgroundFolderPath = normal });
            Check((string)slideField.GetValue(audience)! == normal, "leaving DJ mode restores the normal slideshow folder");
            Check(audience.Title.Contains("Audience") && !audience.Title.Contains("DJ"), "audience returns to normal mode");
        }
        finally { audience.Close(); deck1.Close(); deck2.Close(); window.Close(); }
        Console.WriteLine("ALL DJ MODE CHECKS PASSED");
    }
}

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using HazzKaraokeHoster.App;

// Exercise the actual production Stems panel with independent in-memory players.
// This avoids opening user databases, audio endpoints or separator processes.
internal static class StemBindingChecks
{
    internal static async Task Run(Action<bool, string> check)
    {
        var host = new MainWindow { Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
        host.Show();
        var window = host.TestOpenStems();
        try
        {
            Button Find(string name) => Walk(window.Content).OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);
            Button Reset(int deck) => Walk(window.Content).OfType<StackPanel>()
                .Where(p => p.Children.OfType<TextBlock>().Any(t => t.Text.StartsWith("Deck " + deck + " • ")))
                .SelectMany(p => Walk(p)).OfType<Button>().Single(b => Equals(b.Content, "Restore original"));
            var solo1 = Find("Solo Vocals on Deck 1");
            var solo2 = Find("Solo Vocals on Deck 2");
            solo2.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(host.DeckBMedia.StemSolo == 8 && host.DeckAMedia.StemSolo == 0,
                "production Deck 2 stem button controls only Deck 2 before cue promotion");

            foreach (int deck in new[] { 2, 1, 2 })
            {
                var old = deck == 1 ? host.DeckAMedia : host.DeckBMedia;
                old.SetStemMix(0, 0);
                old.CanUseStems = false;
                var replacement = new RoutedMusicElement();
                if (deck == 1) host.DeckAMedia = replacement; else host.DeckBMedia = replacement;
                var other = deck == 1 ? host.DeckBMedia : host.DeckAMedia;
                int otherMuted = other.StemMuted, otherSolo = other.StemSolo, oldWarm = old.WarmCalls;
                await Task.Delay(300);
                var solo = deck == 1 ? solo1 : solo2;
                check(solo.IsEnabled && Equals(solo.Content, "Solo") && replacement.WarmCalls > 0 && old.WarmCalls == oldWarm,
                    $"Deck {deck} panel refresh and warm-up follow the replacement player");

                solo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Find("Solo Drums on Deck " + deck).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                check(replacement.StemSolo == 9 && old.StemSolo == 0 &&
                    other.StemMuted == otherMuted && other.StemSolo == otherSolo,
                    $"Deck {deck} multi-stem solo follows the current player without touching the other deck");

                await Task.Delay(300);
                check(Equals(solo.Content, "Solo on"), $"Deck {deck} selected-stem status comes from current player");
                Find("Mute Bass on Deck " + deck).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                check(replacement.StemMuted == 2 && replacement.StemSolo == 0 && old.StemMuted == 0,
                    $"Deck {deck} mute follows the current player");
                await Task.Delay(300);
                Reset(deck).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                check(replacement.StemMuted == 0 && replacement.StemSolo == 0,
                    $"Deck {deck} Restore original follows the current player");
            }
        }
        finally { window.Close(); host.Close(); }
    }

    private static IEnumerable<object> Walk(object? node)
    {
        if (node is null) yield break;
        yield return node;
        if (node is DependencyObject dependency)
            foreach (var child in LogicalTreeHelper.GetChildren(dependency))
                foreach (var descendant in Walk(child)) yield return descendant;
    }
}

namespace HazzKaraokeHoster.App
{
    internal static class LiveStemWorker { internal static bool Available => true; }
    public sealed class RoutedMusicElement
    {
        internal bool CanUseStems = true;
        internal int StemMuted, StemSolo, WarmCalls;
        internal string StemStatus => "test player";
        internal void WarmStems() => WarmCalls++;
        internal void SetStemMix(int muted, int solo)
        {
            if (!CanUseStems) return;
            StemMuted = muted; StemSolo = solo;
        }
    }
    public partial class MainWindow
    {
    private void WarmSharedStemEngine() { }

        public RoutedMusicElement DeckAMedia = new(), DeckBMedia = new();
        public Window TestOpenStems()
        {
            OpenLiveStems_Click(this, new RoutedEventArgs());
            return _liveStemsWindow!;
        }
    }
}

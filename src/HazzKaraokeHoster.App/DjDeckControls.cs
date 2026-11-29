using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using HazzKaraokeHoster.Playback;

namespace HazzKaraokeHoster.App;

public sealed class DjDeckControls : StackPanel
{
    private readonly Func<RoutedMusicElement> _media;
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 5) };
    private readonly List<(int Bit, ToggleButton Mute, ToggleButton Solo)> _parts = new();
    private readonly StackPanel _fx = new();
    private readonly Button _reset;
    private MusicEffectsState? _boundEffects;
    private readonly FxFadePads _fadePads;

    public DjDeckControls(string title, Func<RoutedMusicElement> media, Func<(double Bpm, bool Analysed)>? timing = null)
    {
        _media = media;
        Margin = new Thickness(0, 8, 0, 8);
        Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.Bold, FontSize = 17, Foreground = Brushes.LightSkyBlue });
        Children.Add(_status);
        var row = new UniformGrid { Columns = 4 };
        foreach (var (name, bit) in new[] { ("VOCALS", 8), ("DRUMS", 1), ("BASS", 2), ("OTHER", 4) })
        {
            var part = new StackPanel { Margin = new Thickness(2) };
            part.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
            var mute = MakeToggle("MUTE", title + " mute " + name);
            var solo = MakeToggle("SOLO", title + " solo " + name);
            mute.Click += (_, _) => { var player = _media(); player.SetStemMix(player.StemMuted ^ bit, 0); Refresh(); };
            solo.Click += (_, _) => { var player = _media(); player.SetStemMix(player.StemMuted, player.StemSolo ^ bit); Refresh(); };
            _parts.Add((bit, mute, solo));
            part.Children.Add(mute); part.Children.Add(solo); row.Children.Add(part);
        }
        Children.Add(row);
        _reset = new Button { Content = "RESTORE ORIGINAL MIX", Margin = new Thickness(2, 3, 2, 6) };
        _reset.Click += (_, _) => { _media().SetStemMix(0, 0); Refresh(); };
        Children.Add(_reset);
        var on = new CheckBox { Content = "DECK FX ON", Margin = new Thickness(2, 4, 2, 4) };
        on.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(MusicEffectsState.Enabled)) { Mode = BindingMode.TwoWay });
        _fx.Children.Add(on);
        var modes = new UniformGrid { Columns = 3 };
        foreach (var mode in MusicEffectsState.Modes)
        {
            var button = new Button { Content = mode.ToUpperInvariant(), Margin = new Thickness(2), Padding = new Thickness(3) };
            button.Click += (_, _) => { var state = _media().Effects; state.Mode = mode; state.Enabled = true; Refresh(); };
            modes.Children.Add(button);
        }
        _fx.Children.Add(modes);
        var level = new TextBlock { Margin = new Thickness(2, 4, 2, 0) };
        level.SetBinding(TextBlock.TextProperty, new Binding(nameof(MusicEffectsState.MixPercent)) { StringFormat = "FX wet / dry: {0:0}% wet" });
        _fx.Children.Add(level);
        var mix = new Slider { Minimum = 0, Maximum = 60, Margin = new Thickness(4, 2, 4, 4), ToolTip = "Effect mix: 0% is dry" };
        mix.SetBinding(Slider.ValueProperty, new Binding(nameof(MusicEffectsState.MixPercent)) { Mode = BindingMode.TwoWay });
        _fx.Children.Add(mix);
        Children.Add(_fx);
        _fadePads = new FxFadePads("FX FADE", media, timing); Children.Add(_fadePads);
        Refresh();
    }
    private static ToggleButton MakeToggle(string text, string name)
    {
        var button = new ToggleButton { Content = text, Margin = new Thickness(0, 3, 0, 0), MinHeight = 28,
            Background = Brushes.DarkSlateGray, Foreground = Brushes.White, BorderBrush = Brushes.SlateGray };
        button.ClearValue(Control.BackgroundProperty); button.ClearValue(Control.ForegroundProperty);
        var style = new Style(typeof(ToggleButton));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.DarkSlateGray));
        style.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
        var active = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        active.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.DarkOrange));
        active.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.Black));
        style.Triggers.Add(active); button.Style = style;
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        button.ToolTip = name;
        return button;
    }
    public void Refresh()
    {
        _fadePads.Refresh();
        var media = _media();
        if (!ReferenceEquals(_boundEffects, media.Effects))
        {
            _boundEffects = media.Effects;
            _fx.DataContext = _boundEffects;
        }
        bool ready = LiveStemWorker.Available && media.CanUseStems;
        _status.Text = LiveStemWorker.Available ? media.StemStatus : "LiveStems engine not installed";
        foreach (var (bit, mute, solo) in _parts)
        {
            mute.IsEnabled = solo.IsEnabled = ready;
            mute.IsChecked = (media.StemMuted & bit) != 0;
            solo.IsChecked = (media.StemSolo & bit) != 0;
        }
        _reset.IsEnabled = ready && (media.StemMuted != 0 || media.StemSolo != 0);
    }
}

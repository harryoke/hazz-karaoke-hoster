using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using HazzKaraokeHoster.Playback;

namespace HazzKaraokeHoster.App;

public sealed class FxFadePads : StackPanel
{
    private readonly Func<RoutedMusicElement> _media;
    private readonly Func<(double Bpm, bool Analysed)> _timing;
    private readonly List<(FxFadeMode Mode, Button Button)> _pads = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 4, 2, 5) };
    private readonly Button _cancel;
    public FxFadePads(string title, Func<RoutedMusicElement> media, Func<(double Bpm, bool Analysed)>? timing = null)
    {
        _media = media; _timing = timing ?? (() => (120, false)); Margin = new Thickness(0, 8, 0, 6);
        Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.Bold, Foreground = Brushes.LightSkyBlue, Margin = new Thickness(2, 2, 2, 4) });
        var grid = new UniformGrid { Columns = 4 };
        foreach (var (mode, name) in FxFadePresets.Pads)
        {
            var button = new Button { Content = name, Margin = new Thickness(2), MinWidth = 0, MinHeight = 38, Padding = new Thickness(3), Foreground = Brushes.White };
            button.ToolTip = mode switch
            {
                FxFadeMode.Hp8 or FxFadeMode.Hp16 => "High-pass sweep and fade out over " + FxFadePresets.Beats(mode) + " beats. Press again to restore.",
                FxFadeMode.Lp8 or FxFadeMode.Lp16 => "Low-pass sweep and fade out over " + FxFadePresets.Beats(mode) + " beats. Press again to restore.",
                FxFadeMode.LoopOut => "Capture a one-beat audio loop and fade it out over eight beats. Press again to restore.",
                FxFadeMode.LoopChop => "Capture audio, shorten and chop the loop, and fade over sixteen beats. Press again to restore.",
                _ => "Reverse buffered audio with a slowing backspin, then return to the continuing track. " + FxFadePresets.Beats(mode) + " beats."
            };
            if (FxFadePresets.UsesHistory(mode)) button.ToolTip += " Enables once enough audio history has played.";
            ToolTipService.SetShowOnDisabled(button, true);
            System.Windows.Automation.AutomationProperties.SetName(button, title + " " + name);
            button.Click += (_, _) => { var time = _timing(); _media().TriggerFxFade(mode, time.Bpm); Refresh(); };
            _pads.Add((mode, button)); grid.Children.Add(button);
        }
        Children.Add(grid);
        _cancel = new Button { Content = "CANCEL FX FADE / RESTORE", Margin = new Thickness(2, 5, 2, 2) };
        _cancel.Click += (_, _) => { _media().FadeFx.Cancel(); Refresh(); };
        Children.Add(_cancel); Children.Add(_status); Refresh();
    }
    public void Refresh()
    {
        var media = _media(); var state = media.FadeFx;
        var activeMode = state.ActiveMode; bool muted = state.Muted; double progress = state.Progress;
        var timing = _timing();
        foreach (var (mode, button) in _pads)
        {
            bool active = activeMode == mode;
            button.IsEnabled = media.CanUseFxFade && (active || media.CanTriggerFxFade(mode, timing.Bpm));
            button.Background = active ? muted ? Brushes.DarkOrange : Brushes.Teal : Brushes.DarkSlateGray;
            button.BorderBrush = active ? Brushes.Gold : mode is FxFadeMode.Hp8 or FxFadeMode.Hp16 ? Brushes.DarkKhaki
                : mode is FxFadeMode.Lp8 or FxFadeMode.Lp16 ? Brushes.RosyBrown : FxFadePresets.IsSpin(mode) ? Brushes.IndianRed : Brushes.DarkOrange;
        }
        _cancel.IsEnabled = activeMode != FxFadeMode.None;
        _status.Text = !media.CanUseFxFade ? "Start this music deck to use FX Fade."
            : (activeMode == FxFadeMode.None ? (media.CanTriggerFxFade(FxFadeMode.BackspinPlus, timing.Bpm) ? "Ready" : "Ready • buffering loop/spin pads") : muted ? "Faded to silence • press the pad again or Cancel to restore" : $"{FxFadePresets.Pads.First(p => p.Mode == activeMode).Name} • {progress:P0}")
            + (activeMode == FxFadeMode.None ? $" • {timing.Bpm:0.0} BPM" + (timing.Analysed ? "" : " fallback") : $" • {state.Command.Bpm:0.0} BPM at trigger");
    }
}

using System.Windows;
using System.Windows.Controls;
namespace HazzKaraokeHoster.App;
public partial class MainWindow
{
    private void InitializePerformanceProfile()
    {
        PerformanceProfile.Load(PerformanceProfile.SettingsPath);
        LaptopPerformanceMenu.IsChecked = PerformanceProfile.Laptop;
        _deckLedTimer.Interval = TimeSpan.FromMilliseconds(PerformanceProfile.LedMilliseconds);
    }
    private void LaptopPerformance_Click(object sender, RoutedEventArgs e)
    {
        if(sender is not MenuItem menu) return;
        PerformanceProfile.Laptop = menu.IsChecked;
        _deckLedTimer.Interval = TimeSpan.FromMilliseconds(PerformanceProfile.LedMilliseconds);
        if(PerformanceProfile.Laptop) CancelQueuedStemPreparation();
        // Never terminate a shared engine that could be processing an active deck.
        if(!PerformanceProfile.Laptop && IsDjOnly) WarmSharedStemEngine();
        _updatingDjOptions = true;
        try
        {
            AutoPrepareStemsCheck.IsChecked = !PerformanceProfile.Laptop && _autoPrepareQueuedStems;
            AutoPrepareStemsCheck.IsEnabled = !PerformanceProfile.Laptop;
        }
        finally { _updatingDjOptions = false; }
        try { PerformanceProfile.Save(PerformanceProfile.SettingsPath); }
        catch(Exception ex) { App.WriteDiagnostic("PERFORMANCE SETTINGS",ex.ToString()); }
        SearchStatus.Text = PerformanceProfile.Laptop
            ? "Laptop mode • lighter previews and displays; prepare stems on demand. Audio/fade timing unchanged."
            : "Full performance mode • automatic queued stem preparation available.";
    }
    private DateTime _lastHostDisplayUpdate;
}

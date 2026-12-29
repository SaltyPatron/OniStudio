using System.Windows;
using System.Windows.Controls;
using OniSave.Workshop;
using OniStudio.Dialogs;
using OniStudio.Settings;

namespace OniStudio;

public partial class MainWindow
{
    private bool _workshopOpen;
    private Task? _workshopCheck;

    private static WorkshopService Workshop() =>
        new(WorkshopPaths.Discover(StudioSettings.ResolveInstall(), StudioSettings.AppDirectory));

    private void RefreshWorkshop(object? sender, EventArgs args)
    {
        if (_workshopOpen || _workshopCheck is { IsCompleted: false }) return;
        _workshopCheck = UpdateWorkshopBadge();
    }

    private async Task UpdateWorkshopBadge()
    {
        try
        {
            var scan = await Task.Run(() => Workshop().Scan(remember: true));
            ShowWorkshopStatus(scan.Issues, scan.Issues == 0 ? "Workshop mods" :
                $"{scan.Issues} Workshop mods need attention. Check folders before updating ONI.");
        }
        catch (Exception ex) { ShowWorkshopStatus(-1, ex.Message); }
    }

    private void ShowWorkshopStatus(int count, string tooltip)
    {
        WorkshopButton.ToolTip = tooltip;
        WorkshopIcon.Text = count == 0 ? "\uE7B8" : "\uE7BA";
        WorkshopIcon.SetResourceReference(TextBlock.ForegroundProperty, count == 0 ? "App.Text" : "App.Accent");
        WorkshopCount.Text = count < 0 ? "  !" : count == 0 ? "" : $"  {count}";
    }

    private async void WorkshopClick(object sender, RoutedEventArgs args)
    {
        if (_workshopOpen) return;
        _workshopOpen = true;
        try
        {
            if (_workshopCheck != null) await _workshopCheck;
            if (!IsLoaded) return;
            new WorkshopDialog(Workshop()) { Owner = this }.ShowDialog();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Workshop mods", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally
        {
            _workshopOpen = false;
            RefreshWorkshop(this, EventArgs.Empty);
        }
    }
}

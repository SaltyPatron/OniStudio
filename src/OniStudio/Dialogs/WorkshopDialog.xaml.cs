using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using OniSave.Workshop;

namespace OniStudio.Dialogs;

public partial class WorkshopDialog : Window
{
    private sealed class Row(WorkshopItem item)
    {
        public WorkshopItem Item { get; } = item;
        public bool Selected { get; set; }
    }

    private readonly WorkshopService _service;
    private WorkshopScan? _scan;
    private Row[] _rows = [];
    private bool _busy;
    private bool _writing;
    private bool _syncing;

    public WorkshopDialog(WorkshopService service)
    {
        InitializeComponent();
        _service = service;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Location.Text = service.Paths.Mods;
        Loaded += async (_, _) => await ScanAsync();
    }

    private void Message(string message, string color)
    {
        Notice.Text = message;
        Notice.SetResourceReference(TextBlock.ForegroundProperty, color);
    }

    private async Task ScanAsync(string? result = null)
    {
        Busy(true);
        _scan = null;
        _rows = [];
        Summary.Text = "Checking installed mods…";
        try
        {
            _scan = await Task.Run(() => _service.Scan(remember: true));
            _rows = _scan.Items.Select(m => new Row(m)).ToArray();
            Summary.Text = $"{_rows.Length} mods    ·    {_scan.Issues} need attention    ·    " +
                $"{_rows.Count(r => r.Item.Pending)} pending updates";
            if (result != null) Message(result, _scan.Issues == 0 ? "App.Success" : "App.Accent");
            else if (_scan.Running) Message("ONI is running. Close it and scan again to enable repairs.", "App.Accent");
            else if (_rows.Any(r => r.Item.Restore))
                Message("Check enabled mods in ONI after recovery. Studio keeps disabled mods off unless you select a recorded DLC preference.", "App.Text");
            else Message("Studio backs up the mod list before repairing. It leaves saves and local mods alone.", "App.Muted");
        }
        catch (Exception e)
        {
            Summary.Text = "Scan incomplete";
            Message((result == null ? "" : result + "\n") + e.Message, "App.Danger");
        }
        finally
        {
            Busy(false);
            RefreshList();
        }
    }

    private void RefreshList()
    {
        var shown = _rows.Where(r => OnlyIssues.IsChecked != true || r.Item.Attention).ToArray();
        Rows.ItemsSource = shown;
        EmptyState.Text = shown.Length > 0 || _scan == null ? "" :
            _rows.Length == 0 ? "No Steam Workshop subscriptions found in ONI." : "No mods need attention.";
        UsePrevious.Visibility = _rows.Any(r => r.Item.Preference != null) ? Visibility.Visible : Visibility.Collapsed;
        Selection();
    }

    private void Selection()
    {
        var selected = _rows.Where(r => r.Selected).ToArray();
        SelectAll.IsEnabled = !_busy && _rows.Any(r => r.Item.CanRepair);
        _syncing = true;
        SelectAll.IsChecked = selected.Length > 0 && selected.Length == _rows.Count(r => r.Item.CanRepair);
        _syncing = false;
        Apply.IsEnabled = !_busy && _scan?.Running == false && selected.Length > 0;
        Totals.Text = $"{selected.Length} selected    ·    {selected.Sum(r => r.Item.ReadOnlyCount)} folders    ·    " +
            $"{selected.Sum(r => r.Item.MissingCount)} missing files";
    }

    private void Busy(bool value)
    {
        _busy = value;
        Rows.IsEnabled = OnlyIssues.IsEnabled = UsePrevious.IsEnabled = Rescan.IsEnabled = !value;
        Selection();
    }

    private void SelectAllClick(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        foreach (var row in _rows) row.Selected = row.Item.CanRepair && SelectAll.IsChecked == true;
        RefreshList();
    }

    private void FilterClick(object sender, RoutedEventArgs e) => RefreshList();
    private void RowClick(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: Row row } box)
        {
            row.Selected = row.Item.CanRepair && box.IsChecked == true;
            Selection();
        }
    }
    private async void RescanClick(object sender, RoutedEventArgs e) => await ScanAsync();

    private async void RepairClick(object sender, RoutedEventArgs e)
    {
        if (_busy || _scan == null || _scan.Running) return;
        var selected = _rows.Where(r => r.Selected).Select(r => r.Item).ToArray();
        if (selected.Length == 0) return;
        bool previous = UsePrevious.IsChecked == true;
        string settings = previous && selected.Any(i => i.Preference != null)
            ? "\nRestore recorded DLC selections for recovered mods." : "";
        if (MessageBox.Show(this, $"Repair {selected.Length} selected mods?\n\n" +
            $"Clear read-only on {selected.Sum(i => i.ReadOnlyCount)} folders.\n" +
            $"Restore {selected.Sum(i => i.MissingCount)} missing files from Steam.\n" +
            $"Recover {selected.Count(i => i.Restore)} installations.{settings}\n\n" +
            "Keep ONI closed until the check finishes.", "Confirm Workshop repair",
            MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;

        Busy(true);
        _writing = true;
        Dismiss.IsEnabled = false;
        Message("Repairing and verifying files…", "App.Text");
        try
        {
            var result = await Task.Run(() => _service.Repair(_scan, selected.Select(m => m.Id), previous));
            await ScanAsync($"Cleared {result.Folders} folders, restored {result.Files} files and recovered {result.Recovered} installations. " +
                $"Check enabled mods on launch. Backup saved in {result.Backup}");
        }
        catch (Exception ex)
        {
            _scan = null;
            Message($"{ex.Message} Scan again before retrying.", "App.Danger");
        }
        finally
        {
            _writing = false;
            Dismiss.IsEnabled = true;
            Busy(false);
        }
    }

    private void OnClosing(object? sender, CancelEventArgs args) => args.Cancel = _writing;
}

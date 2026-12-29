using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OniSave.Studio;

namespace OniStudio;

public partial class MainWindow
{
    private sealed record Destination(string Label, Action? Open, string? Prefab = null);
    private readonly List<Destination> _destinations = [];
    private IInputElement? _previousFocus;

    private void MoreClick(object sender, RoutedEventArgs e)
    {
        FileButton.ContextMenu.PlacementTarget = FileButton;
        FileButton.ContextMenu.IsOpen = true;
    }

    private void ReviewClick(object sender, RoutedEventArgs e)
    {
        NavHistory.IsChecked = true;
        _historyView.Review();
    }

    private void FindClick(object sender, RoutedEventArgs e)
    {
        if (!Finder.IsVisible) _previousFocus = Keyboard.FocusedElement;
        FinderHeading.Text = "Find a tool, item, duplicant or map object";
        _destinations.Clear();
        void Add(string label, RadioButton tab, Action? then = null, string? prefab = null) =>
            _destinations.Add(new Destination(label, () => { tab.IsChecked = true; then?.Invoke(); }, prefab));
        foreach (var tab in NavStack.Children.OfType<RadioButton>())
            Add($"Workspace    {tab.Content}", tab);
        foreach (var group in Tasks())
        foreach (var route in group.Links.Where(r => r.Unavailable == null))
            _destinations.Add(new Destination($"{group.Title}    {route.Label}", route.Open));
        _destinations.Add(new Destination("Workshop mods    Check updates, repair missing files and read-only folders", () => WorkshopClick(this, new())));
        _destinations.Add(new Destination("Settings    Installation, backups and game data", () => SettingsClick(this, new())));
        _destinations.Add(new Destination("Help    Keyboard shortcuts    F1", () => ShortcutsClick(this, new())));
        if (_save != null)
        {
            foreach (var dupe in DuplicantService.GetDuplicants(_save))
                Add($"Duplicant    {DuplicantService.GetName(dupe)}", NavDuplicants, () => _duplicantsView.SelectDuplicant(dupe));
            foreach (var obj in _mapView.MapObjects.Where(o => o.Record != null))
            {
                var record = obj.Record!;
                Add($"Map    {obj.Label} · {obj.Prefab}    ({Math.Floor(record.X)}, {Math.Floor(record.Y)})", NavMap, () => _mapView.ShowObject(record), obj.Prefab);
            }
        }
        foreach (string group in _spawnerView.AllCategories.Items.OfType<string>())
            Add($"Category    {group}", NavSpawner, () => _spawnerView.Browse(group));
        foreach (string id in _spawnerView.SpawnableIds)
            Add($"Spawn    {_session.Catalog.DisplayOf(id)}", NavSpawner, () => _spawnerView.Browse("All", id), id);
        OpenFinder();
    }

    private void ShortcutsClick(object sender, RoutedEventArgs e)
    {
        if (!Finder.IsVisible) _previousFocus = Keyboard.FocusedElement;
        _destinations.Clear();
        FinderHeading.Text = "Keyboard shortcuts";
        void Key(string keys, string label) => _destinations.Add(new Destination($"{keys}     ·     {label}", null));
        Key("Ctrl+K", "Find a workspace, tool, item or person");
        Key("Ctrl+F", "Search this workspace");
        Key("Alt+Home", "Colony overview");
        Key("Ctrl+B", "Toggle navigation");
        Key("Alt+Left / Right", "Previous / next workspace");
        Key("Ctrl+O", "Open a save");
        Key("Ctrl+S", "Save to the file shown on the Save button tooltip");
        Key("Ctrl+Shift+S", "Save as…");
        Key("Ctrl+N", "New copy");
        Key("Ctrl+Shift+D", "Compare with disk");
        Key("Arrows / Shift+arrows", "Map · Move by Step / five tiles");
        Key("F4", "Map · Toggle inspector");
        Key("PgUp / PgDn", "Map · Snap to a floor with room guides");
        Key("Ctrl+Z / Ctrl+Y", "Map · Undo / redo");
        Key("G / I", "Map · Grid / sample cell");
        foreach (var tool in _mapView.QuickTools.Children.OfType<RadioButton>())
            Key("Map", tool.ToolTip.ToString()!);
        foreach (var item in _mapView.ToolChooser.Items.OfType<ComboBoxItem>().Where(i => i.Tag != null))
            Key("Map", item.ToolTip.ToString()!);
        OpenFinder();
    }

    private void OpenFinder()
    {
        Finder.Visibility = Visibility.Visible;
        FindText.Clear();
        FilterFinder(this, EventArgs.Empty);
        FindText.Focus();
    }

    private void FilterFinder(object sender, EventArgs e)
    {
        var terms = FindText.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var matches = _destinations.Where(d => terms.All(t => t.StartsWith('=')
            ? string.Equals(d.Prefab, t[1..], StringComparison.OrdinalIgnoreCase)
            : d.Label.Contains(t, StringComparison.OrdinalIgnoreCase)));
        FindResults.ItemsSource = matches.OrderByDescending(d => d.Prefab != null &&
            terms.Contains(d.Prefab, StringComparer.OrdinalIgnoreCase)).ToList();
        if (FindResults.Items.Count > 0) FindResults.SelectedIndex = 0;
        FindHint.Text = FindResults.Items.Count == 0 ? "No matches. Try a different name, ID or action."
            : _destinations.FirstOrDefault()?.Open == null ? "Type to filter shortcuts      Esc   Dismiss"
            : $"{FindResults.Items.Count:N0} results      =ID   Exact prefab      ↑ ↓   Navigate      Enter   Open      Esc   Dismiss";
    }

    private void DismissFind(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource == Finder) CloseFinder();
    }

    private void CloseFinder()
    {
        Finder.Visibility = Visibility.Collapsed;
        FindResults.ItemsSource = null;
        _destinations.Clear();
        if (_previousFocus != null) Keyboard.Focus(_previousFocus);
    }

    private void CloseSearch(object sender, RoutedEventArgs e) => CloseFinder();

    private void OpenResult(object sender, MouseButtonEventArgs e) => RunResult();

    private void RunResult()
    {
        if (FindResults.SelectedItem is not Destination { Open: not null } result) return;
        CloseFinder();
        result.Open();
    }
}

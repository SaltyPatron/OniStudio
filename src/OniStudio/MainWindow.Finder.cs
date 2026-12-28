using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OniSave.Studio;

namespace OniStudio;

public partial class MainWindow
{
    private sealed record Destination(string Label, Action Open);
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
        _previousFocus = Keyboard.FocusedElement;
        _destinations.Clear();
        void Add(string label, RadioButton tab, Action? then = null) =>
            _destinations.Add(new Destination(label, () => { tab.IsChecked = true; then?.Invoke(); }));
        foreach (var tab in new[] { NavMap, NavDuplicants, NavSchedules, NavSpawner, NavResources, NavWorld, NavGeysers, NavHistory, NavRaw, NavCatalog })
            Add($"Workspace    {tab.Content}", tab);
        Add("Save    Review unsaved changes", NavHistory, _historyView.Review);
        Add("Map    Rooms · levels, shafts and center alignment", NavMap, _mapView.ShowRooms);
        Add("Map    Blueprints", NavMap, _mapView.ShowBlueprints);
        foreach (string group in _session.Items.Categories)
            Add($"Category    {group}", NavSpawner, () => _spawnerView.Browse(group));
        if (_save != null)
        {
            foreach (var dupe in DuplicantService.GetDuplicants(_save))
                Add($"Duplicant    {DuplicantService.GetName(dupe)}", NavDuplicants, () => _duplicantsView.SelectDuplicant(dupe));
            foreach (var obj in _mapView.MapObjects.Where(o => o.Record != null))
            {
                var record = obj.Record!;
                Add($"Map    {obj.Label} · {obj.Prefab}    ({Math.Floor(record.X)}, {Math.Floor(record.Y)})", NavMap, () => _mapView.ShowObject(record));
            }
        }
        foreach (string id in _session.Catalog.Prefabs.Select(p => p.Id).Concat(_session.Elements.Members.Select(m => m.Name))
            .Distinct().Where(id => id is not (SaveContext.OrganicModel or SaveContext.BionicModel)))
            Add($"Spawn    {_session.Catalog.DisplayOf(id)}", NavSpawner, () => _spawnerView.Browse("All", id));
        Finder.Visibility = Visibility.Visible;
        FindText.Clear();
        FilterFinder(this, EventArgs.Empty);
        FindText.Focus();
    }

    private void FilterFinder(object sender, EventArgs e)
    {
        var terms = FindText.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        FindResults.ItemsSource = _destinations.Where(d => terms.All(t => d.Label.Contains(t, StringComparison.OrdinalIgnoreCase))).ToList();
        if (FindResults.Items.Count > 0) FindResults.SelectedIndex = 0;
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

    private void OpenResult(object sender, MouseButtonEventArgs e) => RunResult();

    private void RunResult()
    {
        if (FindResults.SelectedItem is not Destination result) return;
        CloseFinder();
        result.Open();
    }
}

using System.Windows;
using System.Windows.Controls;
using OniSave.Host;
using OniSave.Studio;
using OniStudio.Controls;

namespace OniStudio.Views;

public partial class ResourcesWorkspace
{
    private sealed record ItemRow(ColonyItem Item, GameCatalog.PrefabInfo Prefab, string Label,
        ColonyItem.Amount? Amount, string Material, string Groups)
    {
        public string Quantity => Amount?.Units.ToString("#,##0.###") ?? "—";
        public string Mass => Amount?.Kg?.ToString("#,##0.###") ?? "—";
        public double? Kcal => Amount?.Kcal;
        public string Energy => Kcal?.ToString("N0") ?? "—";
        public string Where => $"{Item.Location} {Item.Owner} ({(int)Item.X}, {(int)Item.Y})";
    }

    private List<ItemRow> _stacks = [];
    private readonly SearchablePicker _foodTarget = new(260);
    private readonly Button _replaceFood = new() { Content = "Replace selected food", Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };

    public event Action<string>? SpawnMore;

    public void ShowStacks(string prefab)
    {
        TabItems.IsSelected = true;
        ItemGroup.SelectedIndex = ItemLocation.SelectedIndex = 0;
        ItemQuery.Text = "=" + prefab;
        if (ItemStacks.Items.Count > 0) ItemStacks.SelectedIndex = 0;
    }

    private void ResetItemFilters(object sender, RoutedEventArgs e)
    {
        ItemGroup.SelectedIndex = ItemLocation.SelectedIndex = 0;
        ItemQuery.Clear();
    }

    private void SpawnMoreClick(object sender, RoutedEventArgs e)
    {
        if (ItemStacks.SelectedItem is ItemRow row) SpawnMore?.Invoke(row.Item.Id);
    }

    private void InitializeItems()
    {
        ItemLocation.ItemsSource = new[] { "All locations", "Loose", "Stored", "Pockets", "Assigned", "Worn" };
        ItemLocation.SelectedIndex = 0;
        ItemGroup.SelectionChanged += (_, _) => FilterItems();
        ItemLocation.SelectionChanged += (_, _) => FilterItems();
        ItemQuery.TextChanged += (_, _) => FilterItems();
        ReplaceBar.Children.Add(new TextBlock { Text = "Replace with", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        ReplaceBar.Children.Add(_foodTarget);
        ReplaceBar.Children.Add(_replaceFood);
        ItemStacks.SelectionChanged += (_, _) =>
        {
            _replaceFood.IsEnabled = ItemStacks.SelectedItems.Count > 0 &&
                ItemStacks.SelectedItems.Cast<ItemRow>().All(row => row.Prefab.Food != null && row.Material == "Creature");
            ReplaceBar.Visibility = _replaceFood.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
            var selected = ItemStacks.SelectedItems.Cast<ItemRow>().ToArray();
            SpawnMoreButton.IsEnabled = selected.Length > 0 && selected.All(r => r.Item.Id == selected[0].Item.Id);
            StackActions.Visibility = Visibility.Collapsed;
            if (selected.Length == 0 || selected.Any(r => r.Amount == null)) return;
            var modes = new List<string> { "Units" };
            if (selected.All(r => r.Amount!.KgPerUnit > 0)) modes.Add("kg");
            if (selected.All(r => r.Amount!.KcalPerUnit > 0)) modes.Add("kcal");
            AmountMode.ItemsSource = modes;
            AmountMode.SelectedIndex = 0;
            PreviewAmount();
            StackActions.Visibility = Visibility.Visible;
        };
        _replaceFood.Click += ReplaceFood;
        AmountMode.SelectionChanged += (_, _) =>
        {
            if (AmountMode.SelectedItem is not string mode) return;
            var values = ItemStacks.SelectedItems.Cast<ItemRow>().Select(r => (double)r.Amount!.Units * Factor(r, mode))
                .Distinct().Take(2).ToArray();
            EditAmount.Text = values.Length == 1 ? values[0].ToString("G") : "";
            PreviewAmount();
        };
        EditAmount.TextChanged += (_, _) => PreviewAmount();
    }

    private static double Factor(ItemRow row, string mode) => mode switch
    {
        "kg" => row.Amount!.KgPerUnit!.Value,
        "kcal" => row.Amount!.KcalPerUnit!.Value,
        "Units" => 1,
        _ => throw new ArgumentException("Unknown measurement.")
    };

    private (ItemRow Row, float Units)[] PreviewAmount()
    {
        var rows = ItemStacks.SelectedItems.Cast<ItemRow>().ToArray();
        AmountHint.Text = $"Enter a positive amount for each of {rows.Length:N0} objects.";
        if (rows.Length == 0 || AmountMode.SelectedItem is not string mode ||
            !double.TryParse(EditAmount.Text, out double amount) || !double.IsFinite(amount) || amount <= 0) return [];
        var edits = rows.Select(row => (Row: row, Units: (float)(amount / Factor(row, mode)))).ToArray();
        if (edits.Any(e => !float.IsFinite(e.Units) || e.Units <= 0)) return [];
        string hint = $"{edits.Length:N0} {(edits.Length == 1 ? "object" : "objects")} · {edits.Sum(e => (double)e.Units):#,##0.######} units";
        if (rows.All(r => r.Amount!.KgPerUnit != null))
            hint += $" · {edits.Sum(e => e.Units * Factor(e.Row, "kg")):#,##0.######} kg";
        if (rows.All(r => r.Amount!.KcalPerUnit > 0))
            hint += $" · {edits.Sum(e => e.Units * Factor(e.Row, "kcal")):N0} kcal";
        if (rows.Any(r => r.Amount!.ReloadKg != null)) hint += " · ONI resets bank mass on load";
        AmountHint.Text = hint;
        return edits;
    }

    private void ApplyAmount(object sender, RoutedEventArgs e)
    {
        var edits = PreviewAmount();
        if (edits.Length == 0) return;
        foreach (var (row, units) in edits)
            InventoryService.WritePrimaryElement(row.Item.Record, null, units, null, clearDisease: false);
        _session.NotifyMutated($"Changed quantities on {edits.Length:N0} objects.");
    }

    private void RefreshItems()
    {
        _stacks.Clear();
        string group = ItemGroup.SelectedItem as string ?? "All items";
        ItemGroup.ItemsSource = _session.Items.Categories.Prepend("All items");
        ItemGroup.SelectedItem = _session.Items.Categories.Contains(group) ? group : "All items";
        var catalog = _session.Catalog;
        if (_session.Save is { } save)
        {
            _foodTarget.SetOptions(catalog.Prefabs.Where(p => p.Food != null &&
                    GameCatalog.IsDlcAllowed(p.Food.RequiredDlc, p.Food.ForbiddenDlc, _session.ActiveDlcs))
                .OrderBy(p => catalog.LabelOf(p.Id))
                .Select(p => new PickOption(catalog.DisplayOf(p.Id), $"{p.Food!.Kcal:N0} kcal/unit", p.Id)).ToList());
            foreach (var item in ColonyItem.Read(save, catalog))
            {
                var p = catalog.Prefab(item.Id);
                int hash = InventoryService.ReadPrimaryElement(item.Record).ElementHash;
                if (_session.Items.Matches(item.Id, "Critter") && item.Stored == null) continue;
                _stacks.Add(new ItemRow(item, p, catalog.LabelOf(item.Id), item.Measure(catalog, _session.Elements),
                    _session.Elements.NameOf(hash),
                    string.Join(", ", _session.Items.Groups(item.Id))));
            }
        }
        TabItems.Header = $"Items ({_stacks.Count:N0})";
        FilterItems();
    }

    private void FilterItems()
    {
        var query = ItemQuery.Text.Trim();
        var rows = _stacks.Where(row =>
            (ItemGroup.SelectedIndex <= 0 || _session.Items.Matches(row.Item.Id, (string)ItemGroup.SelectedItem)) &&
            (ItemLocation.SelectedIndex <= 0 || row.Item.Location == (string)ItemLocation.SelectedItem) &&
            (query.StartsWith('=') ? row.Item.Id.Equals(query[1..], StringComparison.OrdinalIgnoreCase) :
                query.Length == 0 || $"{row.Label} {row.Item.Id} {row.Item.Owner}".Contains(query, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(row => row.Label).ToList();
        ItemStacks.ItemsSource = rows;
        ItemEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ItemTotal.Text = $"{rows.Count:N0} {(rows.Count == 1 ? "stack" : "stacks")} · {rows.Sum(row => (double)(row.Kcal ?? 0)):N0} kcal";
    }

    private void ReplaceFood(object sender, RoutedEventArgs e)
    {
        if (_session.Save is not { } save) return;
        var target = _session.Catalog.Prefab(_foodTarget.SelectedValueId);
        if (target.Food == null) { _session.ReportStatus("Choose a replacement food.", true); return; }
        var rows = ItemStacks.SelectedItems.Cast<ItemRow>().Where(r => r.Item.Id != target.Id).ToArray();
        if (rows.Length == 0) return;
        double after = rows.Sum(r => (double)InventoryService.ReadPrimaryElement(r.Item.Record).Units * target.Food.Kcal);
        if (MessageBox.Show($"Replace {rows.Length} stacks with {_session.Catalog.DisplayOf(target.Id)}?\n" +
            $"{rows.Sum(r => r.Kcal):N0} → {after:N0} kcal. Existing component state will be kept.",
            "Change food prefab", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        foreach (var row in rows) row.Item.Retag(save, _session.Catalog, target.Id);
        _session.NotifyMutated($"Changed {rows.Length} food stacks to {_session.Catalog.LabelOf(target.Id)}.");
    }
}

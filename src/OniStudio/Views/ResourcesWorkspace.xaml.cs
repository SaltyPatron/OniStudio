using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OniSave.Save;
using OniSave.Sim;
using OniSave.Studio;
using OniStudio.Controls;

namespace OniStudio.Views;

public partial class ResourcesWorkspace : UserControl
{
    private readonly StudioSession _session;
    private readonly TextBox _matFilter = new() { Width = 220, Margin = new Thickness(0, 0, 12, 4), ToolTip = "Filter materials by name or state" };
    private readonly TextBox _bldFilter = new() { Width = 220, Margin = new Thickness(0, 0, 12, 4), ToolTip = "Filter buildings by type or material" };
    private readonly TextBox _critFilter = new() { Width = 200, Margin = new Thickness(0, 0, 12, 4), ToolTip = "Filter critters and eggs by species" };
    private readonly ComboBox _critMode = new() { Width = 135, Margin = new Thickness(0, 0, 12, 4) };

    private List<ResourceAuditRow> _resources = [];
    private List<BuildingGroupRow> _buildings = [];
    private List<CritterRecord> _critters = [];
    private List<EggRecord> _eggs = [];

    public ResourcesWorkspace(StudioSession session)
    {
        InitializeComponent();
        _session = session;
        InitializeItems();
        _critMode.Items.Add("Critters & Eggs");
        _critMode.Items.Add("Wild Critters");
        _critMode.Items.Add("Tame Critters");
        _critMode.Items.Add("Eggs Only");
        _critMode.SelectedIndex = 0;

        _matFilter.TextChanged += (_, _) => RenderMaterials();
        _bldFilter.TextChanged += (_, _) => RenderBuildings();
        _critFilter.TextChanged += (_, _) => RenderCritters();
        _critMode.SelectionChanged += (_, _) => RenderCritters();

        _session.SaveChanged += Refresh;
        _session.DataMutated += Refresh;
    }

    public void Refresh()
    {
        RefreshItems();
        MaterialsBar.Children.Clear();
        MaterialsPanel.Children.Clear();
        BuildingsBar.Children.Clear();
        BuildingsPanel.Children.Clear();
        CrittersBar.Children.Clear();
        CrittersPanel.Children.Clear();

        if (_session.Save == null)
        {
            TabMaterials.Header = "Materials & Debris";
            TabBuildings.Header = "Buildings & Pipes";
            TabCritters.Header = "Critters & Eggs";
            return;
        }

        ColonySave save = _session.Save;
        _resources = ColonyAnalyzerService.GetResourceSummary(save, _session.Elements, _session.Catalog, _session.Grid, _session.World);
        _buildings = ColonyAnalyzerService.GetBuildingGroups(save, _session.Elements, _session.Catalog);
        _critters = CritterService.GetCritters(save, _session.Catalog);
        _eggs = CritterService.GetEggs(save, _session.Catalog);

        TabMaterials.Header = $"Materials & Debris ({_resources.Count})";
        TabBuildings.Header = $"Buildings & Pipes ({_buildings.Sum(b => b.Count):N0})";
        TabCritters.Header = _eggs.Count > 0
            ? $"Critters & Eggs ({_critters.Count} + {_eggs.Count})"
            : $"Critters & Eggs ({_critters.Count})";

        // Materials bar
        AddLabel(MaterialsBar, "Filter:");
        MaterialsBar.Children.Add(_matFilter);
        var mergeBtn = new Button { Content = "Consolidate All Loose Debris (FPS Boost)", Style = (Style)FindResource("AccentButton"), Margin = new Thickness(0, 0, 10, 4) };
        mergeBtn.Click += (_, _) =>
        {
            (int groups, int removed) = InventoryService.ConsolidateWorldDebris(save);
            _session.NotifyMutated($"Consolidated {groups:N0} debris stacks (removed {removed:N0} duplicate objects).");
        };
        MaterialsBar.Children.Add(mergeBtn);
        var matSummary = new TextBlock
        {
            Text = $"Items/Debris: {_resources.Sum(r => r.ItemTotalKg) / 1000.0:N1} t ({_resources.Sum(r => r.LooseObjectCount):N0} piles)  •  World Tiles: {_resources.Sum(r => r.WorldTilesKg) / 1000.0:N0} t",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 4),
        };
        matSummary.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
        MaterialsBar.Children.Add(matSummary);

        // Buildings & Pipes bar
        AddLabel(BuildingsBar, "Filter:");
        BuildingsBar.Children.Add(_bldFilter);
        var repairBtn = new Button { Content = "Repair All Damaged", Style = (Style)FindResource("AccentButton"), Margin = new Thickness(0, 0, 8, 4) };
        repairBtn.Click += (_, _) =>
        {
            int n = ColonyAnalyzerService.RepairAllBuildings(save);
            _session.NotifyMutated(n > 0 ? $"Repaired {n:N0} damaged buildings to 100% HP." : "All buildings are already at full health.");
        };
        BuildingsBar.Children.Add(repairBtn);

        var coolBtn = new Button { Content = "Cool All to 20 °C", Margin = new Thickness(0, 0, 8, 4) };
        coolBtn.Click += (_, _) =>
        {
            int n = WorldMaintenanceService.CoolAndRepairAllBuildings(save, 293.15f);
            _session.NotifyMutated($"Cooled & disinfected {n:N0} buildings to 20 °C.");
        };
        BuildingsBar.Children.Add(coolBtn);

        var flushLiquidBtn = new Button { Content = "Empty Liquid Pipes", Margin = new Thickness(0, 0, 8, 4), ToolTip = "Clears all liquid conduit flow packets (fixes clogged pipes)" };
        flushLiquidBtn.Click += (_, _) =>
        {
            int n = ColonyAnalyzerService.EmptyConduitFlow(save, liquid: true);
            _session.NotifyMutated(n > 0 ? $"Flushed {n:N0} liquid conduit packets." : "Liquid pipes are already empty.");
        };
        BuildingsBar.Children.Add(flushLiquidBtn);

        var flushGasBtn = new Button { Content = "Empty Gas Pipes", Margin = new Thickness(0, 0, 8, 4), ToolTip = "Clears all gas conduit flow packets (fixes clogged vents)" };
        flushGasBtn.Click += (_, _) =>
        {
            int n = ColonyAnalyzerService.EmptyConduitFlow(save, liquid: false);
            _session.NotifyMutated(n > 0 ? $"Flushed {n:N0} gas conduit packets." : "Gas pipes are already empty.");
        };
        BuildingsBar.Children.Add(flushGasBtn);

        // Critters & Eggs bar
        AddLabel(CrittersBar, "Filter:");
        CrittersBar.Children.Add(_critFilter);
        CrittersBar.Children.Add(_critMode);

        var tameAllBtn = new Button { Content = $"Tame & Feed All ({_critters.Count})", Style = (Style)FindResource("AccentButton"), Margin = new Thickness(0, 0, 8, 4) };
        tameAllBtn.Click += (_, _) =>
        {
            int n = WorldMaintenanceService.TameAndCareAllCritters(save);
            _session.NotifyMutated($"Tamed, fed, and refreshed {n} critters.");
        };
        CrittersBar.Children.Add(tameAllBtn);

        if (_eggs.Count > 0)
        {
            var hatchAllBtn = new Button { Content = $"Hatch All Eggs ({_eggs.Count})", Margin = new Thickness(0, 0, 8, 4) };
            hatchAllBtn.Click += (_, _) =>
            {
                int n = 0;
                foreach (EggRecord egg in _eggs)
                {
                    if (CritterService.SetEggIncubation(save, egg.Object, 99f)) n++;
                }

                _session.NotifyMutated($"Set {n} eggs to 99% incubation (ready to hatch).");
            };
            CrittersBar.Children.Add(hatchAllBtn);
        }

        int wildCount = _critters.Count(c => !c.IsTame);
        var cullWildBtn = new Button { Content = $"Cull Wild Critters ({wildCount})", Style = (Style)FindResource("DangerButton"), Margin = new Thickness(0, 0, 8, 4), IsEnabled = wildCount > 0 };
        cullWildBtn.Click += (_, _) =>
        {
            if (MessageBox.Show($"Remove all {wildCount} wild critters across all asteroids? (Tame critters are kept.)", "Confirm Cull Wild Critters", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            int n = CritterService.CullWildCritters(save, _session.Catalog);
            _session.NotifyMutated($"Culled {n} wild critters.");
        };
        CrittersBar.Children.Add(cullWildBtn);

        RenderMaterials();
        RenderBuildings();
        RenderCritters();
    }

    private static void AddLabel(Panel host, string text)
    {
        var lbl = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 4) };
        lbl.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
        host.Children.Add(lbl);
    }

    private void RenderMaterials()
    {
        MaterialsPanel.Children.Clear();
        if (_session.Save == null) return;
        string q = _matFilter.Text.Trim();
        var filtered = string.IsNullOrEmpty(q)
            ? _resources
            : _resources.Where(r => r.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.ElementName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.Kind.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        foreach (ResourceAuditRow row in filtered)
        {
            ResourceAuditRow r = row;
            var dock = new DockPanel();

            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var locBtn = new Button { Content = "Locate", Padding = new Thickness(8, 2, 8, 2), FontSize = 11, Margin = new Thickness(6, 0, 0, 0) };
            locBtn.Click += (_, _) => _session.JumpToMap(r.LargestPileX, r.LargestPileY);
            actions.Children.Add(locBtn);

            if (r.LooseObjectCount > 0)
            {
                var delBtn = new Button { Content = $"Delete Loose ({r.LooseObjectCount})", Style = (Style)FindResource("DangerButton"), Padding = new Thickness(8, 2, 8, 2), FontSize = 11, Margin = new Thickness(6, 0, 0, 0) };
                delBtn.Click += (_, _) =>
                {
                    if (MessageBox.Show($"Delete all {r.LooseObjectCount} loose piles ({r.LooseDebrisKg:N0} kg) of {r.DisplayName}? (Stored items and world tiles are kept.)", "Delete Loose Debris", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                    int removed = ColonyAnalyzerService.DeleteLooseDebrisOfElement(_session.Save, r.ElementHash);
                    _session.NotifyMutated($"Deleted {removed:N0} loose piles of {r.DisplayName}.");
                };
                actions.Children.Add(delBtn);
            }

            DockPanel.SetDock(actions, Dock.Right);
            dock.Children.Add(actions);

            var info = new StackPanel();
            info.Children.Add(new TextBlock { Text = $"{r.DisplayName}  [{r.Kind}]  —  Debris/Stored: {FormatMass(r.ItemTotalKg)}  •  World Tiles: {FormatMass(r.WorldTilesKg)}", FontWeight = FontWeights.SemiBold });
            var sub = new TextBlock { Text = $"Loose Debris: {FormatMass(r.LooseDebrisKg)} ({r.LooseObjectCount:N0} piles)  •  In Storage: {FormatMass(r.StoredKg)}  •  Sample at ({r.LargestPileX}, {r.LargestPileY})", FontSize = 11 };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            info.Children.Add(sub);
            dock.Children.Add(info);

            MaterialsPanel.Children.Add(WrapRow(dock));
        }
    }

    private void RenderBuildings()
    {
        BuildingsPanel.Children.Clear();
        if (_session.Save == null) return;
        string q = _bldFilter.Text.Trim();
        var filtered = string.IsNullOrEmpty(q)
            ? _buildings
            : _buildings.Where(b => b.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || b.PrefabId.Contains(q, StringComparison.OrdinalIgnoreCase)
                || b.ElementName.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        List<PickOption> solidOptions = _session.Elements.Members
            .Where(m => m.Kind == "Solid")
            .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .Select(m => new PickOption(_session.Catalog.LabelOf(m.Name), m.Category, m.Name))
            .ToList();

        const int pageCap = 200;
        foreach (BuildingGroupRow row in filtered.Take(pageCap))
        {
            BuildingGroupRow b = row;
            var dock = new DockPanel();

            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (b.SupportsEnableToggle)
            {
                bool willEnable = b.DisabledCount > 0;
                var toggleBtn = new Button
                {
                    Content = willEnable ? $"Enable All ({b.DisabledCount} off)" : "Disable All",
                    Padding = new Thickness(8, 2, 8, 2),
                    FontSize = 11,
                    Margin = new Thickness(0, 0, 6, 0),
                };
                toggleBtn.Click += (_, _) =>
                {
                    int n = ColonyAnalyzerService.SetBuildingGroupEnabled(_session.Save, b.PrefabId, b.ElementHash, willEnable);
                    _session.NotifyMutated($"{(willEnable ? "Enabled" : "Disabled")} {n}× {b.DisplayName}.");
                };
                actions.Children.Add(toggleBtn);
            }

            if (b.ElementHash != 0)
            {
                var matPicker = new SearchablePicker(180) { Margin = new Thickness(0, 0, 6, 0) };
                matPicker.SetOptions(solidOptions, b.ElementName);
                var swapBtn = new Button { Content = "Swap Material", Padding = new Thickness(8, 2, 8, 2), FontSize = 11, Margin = new Thickness(0, 0, 6, 0) };
                swapBtn.Click += (_, _) =>
                {
                    string target = matPicker.SelectedValueId;
                    if (!_session.Elements.TryGet(target, out ElementMember em)) return;
                    int swapped = ColonyAnalyzerService.SwapBuildingMaterial(_session.Save, b.PrefabId, b.ElementHash, em.Hash);
                    if (swapped > 0)
                    {
                        _session.NotifyMutated($"Swapped {swapped}× {b.DisplayName} from {b.ElementName} → {em.Name}.");
                    }
                };
                actions.Children.Add(matPicker);
                actions.Children.Add(swapBtn);
            }

            var locBtn = new Button { Content = "Locate", Padding = new Thickness(8, 2, 8, 2), FontSize = 11 };
            locBtn.Click += (_, _) => _session.JumpToMap(b.SampleX, b.SampleY);
            actions.Children.Add(locBtn);

            DockPanel.SetDock(actions, Dock.Right);
            dock.Children.Add(actions);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            string statusNote = (b.DamagedCount > 0 ? $"  •  ⚠ {b.DamagedCount} damaged" : "")
                + (b.DisabledCount > 0 ? $"  •  {b.DisabledCount} disabled" : "");
            info.Children.Add(new TextBlock { Text = $"{b.Count}× {b.DisplayName}", FontWeight = FontWeights.SemiBold });
            var sub = new TextBlock { Text = $"Material: {_session.Catalog.LabelOf(b.ElementName)} ({b.ElementName})  •  Prefab: {b.PrefabId}{statusNote}", FontSize = 11 };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            info.Children.Add(sub);
            dock.Children.Add(info);

            BuildingsPanel.Children.Add(WrapRow(dock));
        }

        if (filtered.Count > pageCap)
        {
            var note = new TextBlock { Text = $"Showing first {pageCap} of {filtered.Count} building groups — use the Filter box above to narrow down.", Margin = new Thickness(4, 6, 0, 6), FontSize = 12 };
            note.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            BuildingsPanel.Children.Add(note);
        }
    }

    private void RenderCritters()
    {
        CrittersPanel.Children.Clear();
        if (_session.Save == null) return;

        string q = _critFilter.Text.Trim();
        int mode = _critMode.SelectedIndex;

        // 1. Critters (unless Eggs Only)
        if (mode != 3)
        {
            var filtered = _critters.Where(c =>
            {
                if (mode == 1 && c.IsTame) return false;
                if (mode == 2 && !c.IsTame) return false;
                if (!string.IsNullOrEmpty(q) && !c.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) && !c.PrefabId.Contains(q, StringComparison.OrdinalIgnoreCase)) return false;
                return true;
            }).ToList();

            const int critCap = 250;
            foreach (CritterRecord crit in filtered.Take(critCap))
            {
                CritterRecord c = crit;
                var dock = new DockPanel();

                var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                if (!c.IsTame)
                {
                    var tameBtn = new Button { Content = "Tame & Feed", Padding = new Thickness(8, 2, 8, 2), FontSize = 11, Margin = new Thickness(0, 0, 6, 0) };
                    tameBtn.Click += (_, _) => { CritterService.TameAndFeed(_session.Save, c.Object); _session.NotifyMutated($"Tamed {c.DisplayName}."); };
                    actions.Children.Add(tameBtn);
                }

                var youngBtn = new Button { Content = "Reset Age", Padding = new Thickness(8, 2, 8, 2), FontSize = 11, Margin = new Thickness(0, 0, 6, 0) };
                youngBtn.Click += (_, _) => { CritterService.ResetAge(_session.Save, c.Object); _session.NotifyMutated($"Reset age of {c.DisplayName} to 0 cycles."); };
                actions.Children.Add(youngBtn);

                var locBtn = new Button { Content = "Map", Padding = new Thickness(8, 2, 8, 2), FontSize = 11, Margin = new Thickness(0, 0, 6, 0) };
                locBtn.Click += (_, _) => _session.JumpToMap(c.X, c.Y);
                actions.Children.Add(locBtn);

                var delBtn = new Button { Content = "Remove", Style = (Style)FindResource("DangerButton"), Padding = new Thickness(8, 2, 8, 2), FontSize = 11 };
                delBtn.Click += (_, _) => { CritterService.DeleteCritter(c); _session.NotifyMutated($"Removed {c.DisplayName}."); };
                actions.Children.Add(delBtn);

                DockPanel.SetDock(actions, Dock.Right);
                dock.Children.Add(actions);

                var left = new StackPanel();
                var head = new StackPanel { Orientation = Orientation.Horizontal };
                head.Children.Add(new TextBlock { Text = c.DisplayName, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
                head.Children.Add(new Border
                {
                    Background = new SolidColorBrush(c.IsTame ? Color.FromRgb(46, 134, 72) : Color.FromRgb(140, 102, 42)),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(5, 0, 5, 0),
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = c.IsTame ? "TAME" : "WILD", FontSize = 9, FontWeight = FontWeights.Bold, Foreground = Brushes.White },
                });
                left.Children.Add(head);

                var sub = new TextBlock { Text = $"Age: {c.AgeCycles:0.#} cycles  •  Calories: {c.CaloriesKcal:N0} kcal  •  Pos ({c.X}, {c.Y})", FontSize = 11 };
                sub.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
                left.Children.Add(sub);
                dock.Children.Add(left);

                CrittersPanel.Children.Add(WrapRow(dock));
            }

            if (filtered.Count > critCap)
            {
                var note = new TextBlock { Text = $"Showing first {critCap} of {filtered.Count} critters — narrow the filter box above to see more.", Margin = new Thickness(4, 6, 0, 8), FontSize = 12 };
                note.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
                CrittersPanel.Children.Add(note);
            }
        }

        // 2. Eggs (when All or Eggs Only)
        if (mode is 0 or 3)
        {
            var filteredEggs = string.IsNullOrEmpty(q)
                ? _eggs
                : _eggs.Where(e => e.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) || e.PrefabId.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

            foreach (EggRecord egg in filteredEggs)
            {
                EggRecord e = egg;
                var dock = new DockPanel();
                var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

                var hatchBtn = new Button { Content = "Incubate 99%", Padding = new Thickness(8, 2, 8, 2), FontSize = 11, Margin = new Thickness(0, 0, 6, 0) };
                hatchBtn.Click += (_, _) => { CritterService.SetEggIncubation(_session.Save, e.Object, 99f); _session.NotifyMutated($"Set {e.DisplayName} incubation to 99%."); };
                actions.Children.Add(hatchBtn);

                var locBtn = new Button { Content = "Map", Padding = new Thickness(8, 2, 8, 2), FontSize = 11, Margin = new Thickness(0, 0, 6, 0) };
                locBtn.Click += (_, _) => _session.JumpToMap(e.X, e.Y);
                actions.Children.Add(locBtn);

                var delBtn = new Button { Content = "Remove", Style = (Style)FindResource("DangerButton"), Padding = new Thickness(8, 2, 8, 2), FontSize = 11 };
                delBtn.Click += (_, _) => { CritterService.DeleteEgg(e); _session.NotifyMutated($"Removed {e.DisplayName}."); };
                actions.Children.Add(delBtn);

                DockPanel.SetDock(actions, Dock.Right);
                dock.Children.Add(actions);

                var left = new StackPanel();
                var head = new StackPanel { Orientation = Orientation.Horizontal };
                head.Children.Add(new TextBlock { Text = e.DisplayName, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
                head.Children.Add(new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(126, 92, 168)),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(5, 0, 5, 0),
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = "EGG", FontSize = 9, FontWeight = FontWeights.Bold, Foreground = Brushes.White },
                });
                left.Children.Add(head);

                var sub = new TextBlock { Text = $"Incubation: {e.IncubationPercent:0.#}%  •  Pos ({e.X}, {e.Y})", FontSize = 11 };
                sub.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
                left.Children.Add(sub);
                dock.Children.Add(left);

                CrittersPanel.Children.Add(WrapRow(dock));
            }
        }
    }

    private static Border WrapRow(UIElement child)
    {
        var border = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 0, 0, 5),
            Child = child,
        };
        border.SetResourceReference(Border.BackgroundProperty, "App.Panel");
        border.SetResourceReference(Border.BorderBrushProperty, "App.Line");
        return border;
    }

    private static string FormatMass(double kg) =>
        kg >= 1000.0 ? $"{kg / 1000.0:N2} t" : $"{kg:N1} kg";
}

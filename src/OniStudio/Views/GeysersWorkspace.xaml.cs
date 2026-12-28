using System.Windows;
using System.Windows.Controls;
using OniSave.Save;
using OniSave.Studio;
using OniStudio.Controls;

namespace OniStudio.Views;

public partial class GeysersWorkspace : UserControl
{
    private readonly StudioSession _session;
    private void ToggleTools(object sender, RoutedEventArgs e)
    {
        bool open = TopBar.Visibility != Visibility.Visible;
        TopBar.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        More.Content = open ? "Hide tools" : "Spawn, align or edit all…";
    }
    private List<GeyserRecord> _geysers = [];
    private List<PickOption> _geyserOptions = [];

    public GeysersWorkspace(StudioSession session)
    {
        InitializeComponent();
        _session = session;
        Query.TextChanged += (_, _) => RenderList();
        State.SelectionChanged += (_, _) => RenderList();
        ActiveWorld.Click += (_, _) => RenderList();
        _session.SaveChanged += Refresh;
        _session.DataMutated += Refresh;
    }

    public void Refresh()
    {
        TopBar.Children.Clear();
        ListPanel.Children.Clear();
        if (_session.Save == null)
        {
            var empty = new TextBlock { Text = "Open a save file to inspect and edit geysers, vents, and volcanoes." };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            ListPanel.Children.Add(empty);
            return;
        }

        ColonySave save = _session.Save;
        _geysers = GeyserService.GetGeysers(save, _session.Catalog);
        _geyserOptions = _session.Catalog.Geysers
            .Select(id => new PickOption(_session.Catalog.LabelOf(id), id, id))
            .OrderBy(p => p.Display, StringComparer.OrdinalIgnoreCase)
            .ToList();

        ActiveWorld.Content = _session.World?.Name ?? "Active asteroid";
        ActiveWorld.IsEnabled = _session.World != null;

        var maxAllBtn = new Button { Content = $"Whole colony · Reveal all and max {_geysers.Count(g => !g.IsBuried)} spawned geysers", Style = (Style)FindResource("AccentButton"), Margin = new Thickness(0, 0, 16, 4) };
        maxAllBtn.Click += (_, _) =>
        {
            foreach (GeyserRecord g in _geysers)
                GeyserService.ApplyEdit(save, g, _session.Catalog, g.TypeId, uncovered: true, rateRoll: 1f, iterPctRoll: 1f, yearPctRoll: 1f);
            _session.NotifyMutated($"Requested reveal for {_geysers.Count} geysers. Only spawned geysers have editable rolls.");
        };
        TopBar.Children.Add(maxAllBtn);

        int defX = _session.World != null ? ColonyWorlds.WorldOriginX(_session.World) + _session.World.Width / 2 : 128;
        int defY = _session.World != null ? ColonyWorlds.WorldOriginY(_session.World) + _session.World.Height / 2 : 150;
        var spawnPicker = new SearchablePicker(230) { Margin = new Thickness(0, 0, 8, 4) };
        spawnPicker.SetOptions(_geyserOptions, _geyserOptions.FirstOrDefault()?.Value);
        var xField = new NumericField(defX, 0, 4096, false, "X:", boxWidth: 55) { Margin = new Thickness(0, 0, 8, 4) };
        var yField = new NumericField(defY, 0, 4096, false, "Y:", boxWidth: 55) { Margin = new Thickness(0, 0, 8, 4) };
        var pickBtn = new Button { Content = "Pick on Map", Margin = new Thickness(0, 0, 8, 4), ToolTip = "Click a tile on the map to fill X and Y" };
        pickBtn.Click += (_, _) => _session.RequestMapTilePick("Select spawn tile for Geyser", (wx, wy) =>
        {
            xField.Value = wx;
            yField.Value = wy;
            _session.ReportStatus($"Picked geyser spawn coordinates ({wx}, {wy}).");
        });
        var spawnBtn = new Button { Content = "+ Spawn Geyser", Margin = new Thickness(0, 0, 0, 4) };
        spawnBtn.Click += (_, _) =>
        {
            string typeId = spawnPicker.SelectedValueId;
            if (string.IsNullOrEmpty(typeId)) return;
            if (GeyserService.SpawnGeyser(save, _session.Catalog, typeId, xField.IntValue, yField.IntValue))
            {
                _session.NotifyMutated($"Spawned {typeId} at ({xField.IntValue}, {yField.IntValue}).");
            }
        };
        TopBar.Children.Add(spawnPicker);
        TopBar.Children.Add(xField);
        TopBar.Children.Add(yField);
        TopBar.Children.Add(pickBtn);
        TopBar.Children.Add(spawnBtn);
        AddLayoutControls(save);

        RenderList();
    }

    private void RenderList()
    {
        ListPanel.Children.Clear();
        if (_session.Save == null) return;

        string q = Query.Text.Trim();
        bool InScope(GeyserRecord g) => ActiveWorld.IsChecked != true || _session.World is not { } world ||
            (uint)(g.X - ColonyWorlds.WorldOriginX(world)) < world.Width &&
            (uint)(g.Y - ColonyWorlds.WorldOriginY(world)) < world.Height;
        var filtered = _geysers.Where(g => InScope(g) && (State.SelectedIndex == 0 || g.IsBuried == (State.SelectedIndex == 1))
            && $"{g.DisplayName} {g.TypeId} {g.Kind}".Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        ResultCount.Text = $"{filtered.Count} of {_geysers.Count}";
        if (filtered.Count == 0)
            ListPanel.Children.Add(new TextBlock { Text = "No geysers match. Check the asteroid, state and search filters." });

        foreach (GeyserRecord geyser in filtered)
        {
            GeyserRecord g = geyser;
            var row = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

            TextBlock? statsLine = null;
            void RefreshStatsLine()
            {
                if (statsLine == null) return;
                if (GeyserService.TryComputeOutput(g, _session.Catalog, _session.Elements, out GeyserOutputStats s))
                {
                    statsLine.Text = $"{s.ElementName} @ {s.TemperatureC:0.#} °C  •  Erupting: {s.EruptionGramsPerSec:N0} g/s ({s.EruptionSeconds:0}s / {s.PeriodSeconds:0}s)  •  Lifetime Avg: {s.AverageGramsPerSec:N0} g/s ({s.AverageKgPerCycle:N1} kg/cycle)  •  Active {s.ActiveCycles:0.#} cyc / Dormant {s.DormantCycles:0.#} cyc  •  Overpressure {s.MaxPressureKg:0.#} kg";
                    float buffer = s.DormantCycles * s.AverageKgPerCycle;
                    statsLine.Text += $" · Dormancy reserve at average draw {buffer:N0} kg";
                    if (g.IsBuried) statsLine.Text = "Midpoint estimate · Rolls assigned on spawn · " + statsLine.Text;
                    statsLine.Visibility = Visibility.Visible;
                }
                else
                {
                    statsLine.Visibility = Visibility.Collapsed;
                }
            }

            var picker = new SearchablePicker(240) { Margin = new Thickness(0, 0, 10, 4) };
            picker.SetOptions(_geyserOptions, g.TypeId);
            picker.OptionCommitted += opt =>
            {
                GeyserService.ApplyEdit(_session.Save, g, _session.Catalog, opt.Value, g.Uncovered, g.RateRoll, g.IterationPercentRoll, g.YearPercentRoll);
                RefreshStatsLine();
                _session.MarkDirty();
            };
            row.Children.Add(picker);

            var coords = new TextBlock { Text = $"({g.X}, {g.Y}) • {g.Kind}", Width = 175, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 4) };
            coords.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            row.Children.Add(coords);

            if (!g.IsBuried)
            {
                var uncov = new CheckBox { Content = "Uncovered", IsChecked = g.Uncovered, Margin = new Thickness(0, 0, 12, 4) };
                var rate = new NumericField(g.RateRoll * 100.0, 0, 100, true, "Output:", "%", 52) { Margin = new Thickness(0, 0, 10, 4) };
                var iter = new NumericField(g.IterationPercentRoll * 100.0, 0, 100, true, "Erupt:", "%", 52) { Margin = new Thickness(0, 0, 10, 4) };
                var year = new NumericField(g.YearPercentRoll * 100.0, 0, 100, true, "Active:", "%", 52) { Margin = new Thickness(0, 0, 10, 4) };

                void Commit()
                {
                    GeyserService.ApplyEdit(_session.Save, g, _session.Catalog, g.TypeId, uncov.IsChecked == true, (float)(rate.Value / 100.0), (float)(iter.Value / 100.0), (float)(year.Value / 100.0));
                    RefreshStatsLine();
                    _session.MarkDirty();
                }

                uncov.Checked += (_, _) => Commit();
                uncov.Unchecked += (_, _) => Commit();
                rate.ValueCommitted += _ => Commit();
                iter.ValueCommitted += _ => Commit();
                year.ValueCommitted += _ => Commit();

                var maxBtn = new Button { Content = "Max 100%", Margin = new Thickness(0, 0, 6, 4) };
                maxBtn.Click += (_, _) =>
                {
                    GeyserService.ApplyEdit(_session.Save, g, _session.Catalog, g.TypeId, true, 1f, 1f, 1f);
                    _session.NotifyMutated($"Maxed out {g.DisplayName}.");
                };

                row.Children.Add(uncov);
                row.Children.Add(rate);
                row.Children.Add(iter);
                row.Children.Add(year);
                row.Children.Add(maxBtn);
            }
            else
            {
                var revealBtn = new Button { Content = "Reveal area", Margin = new Thickness(0, 0, 6, 4) };
                revealBtn.Click += (_, _) =>
                {
                    GeyserService.ApplyEdit(_session.Save, g, _session.Catalog, g.TypeId, true, 1f, 1f, 1f);
                    _session.NotifyMutated($"Revealed buried geyser at ({g.X}, {g.Y}).");
                };
                row.Children.Add(revealBtn);
            }

            var jumpBtn = new Button { Content = "Locate on Map", Margin = new Thickness(0, 0, 0, 4) };
            jumpBtn.Click += (_, _) => _session.JumpToMap(g.X, g.Y);
            row.Children.Add(jumpBtn);

            var cardBody = new StackPanel();
            cardBody.Children.Add(row);

            statsLine = new TextBlock
            {
                FontSize = 11,
                Margin = new Thickness(2, 3, 0, 2),
                TextWrapping = TextWrapping.Wrap,
            };
            statsLine.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            RefreshStatsLine();
            cardBody.Children.Add(statsLine);

            var card = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 7, 10, 6), Margin = new Thickness(0, 0, 0, 6), Child = cardBody };
            card.SetResourceReference(Border.BackgroundProperty, "App.Panel");
            card.SetResourceReference(Border.BorderBrushProperty, "App.Line");
            ListPanel.Children.Add(card);
        }
    }
}

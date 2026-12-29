using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using OniSave.Save;
using OniSave.Sim;
using OniSave.Studio;
using OniStudio.Controls;
using OniStudio.Rendering;

namespace OniStudio.Views;

public partial class MapWorkspace : UserControl
{
    private sealed record BlueprintListItem(ColonyBlueprint Blueprint, bool IsCustom)
    {
        public string Name => Blueprint.Name;

        public string Category => IsCustom ? $"{Blueprint.Category} (Custom)" : Blueprint.Category;

        public string SizeBadge => $"{Blueprint.Width}×{Blueprint.Height} • {Blueprint.Buildings.Count}b";
    }

    private readonly StudioSession _session;
    private readonly EditTemplates _templates = EditTemplates.Load();
    private readonly SearchablePicker _brushElementPicker = new(175);
    private readonly NumericField _brushTempField;
    private readonly Button _tempUnitBtn = new() { Content = "°C", Width = 34, Padding = new Thickness(4, 3, 4, 3), Margin = new Thickness(4, 0, 0, 0), ToolTip = "Switch brush temperature between °C and Kelvin" };
    private readonly NumericField _brushMassField;
    private readonly NumericField _brushRadField;
    private readonly SearchablePicker _brushGermPicker = new(145);
    private readonly NumericField _brushGermCount;
    private readonly StackPanel _germStrip = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock _stampReadout = new() { Text = "Stamp: none", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 4, 0) };
    private readonly ComboBox _savedBrushBox = new() { Width = 122, Margin = new Thickness(6, 0, 0, 0) };
    private readonly ComboBox _savedRegionBox = new() { Width = 122, Margin = new Thickness(6, 0, 0, 0) };
    private readonly IReadOnlyList<GermType> _germs = Germs.Load();

    // Persistent Blueprint Studio controls (never reset on blueprint switch!)
    private readonly BlueprintMaterialProfile _bpProfile = BlueprintMaterialProfile.MidGame();
    private readonly SearchablePicker _bpMetalPicker = new(215);
    private readonly SearchablePicker _bpInsulationPicker = new(215);
    private readonly SearchablePicker _bpFluidPicker = new(215);
    private readonly SearchablePicker _bpTargetGasPicker = new(215);
    private readonly SearchablePicker _bpTargetLiquidPicker = new(215);
    private readonly CheckBox _bpFlipHCheck = new() { Content = "Flip H", Margin = new Thickness(0, 0, 12, 0) };
    private readonly CheckBox _bpFlipVCheck = new() { Content = "Flip V", Margin = new Thickness(0, 0, 12, 0) };
    private readonly TextBox _bpSaveNameBox = new() { Width = 160, ToolTip = "Name for saving your copied map region as a reusable .onibp.json blueprint" };
    private readonly TextBlock _bpDescText = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
    private readonly TextBlock _bpNotesText = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11.5 };
    private readonly TextBlock _bpStatsText = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
    private readonly Button _bpDeleteCustomBtn = new() { Content = "Delete", Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(6, 0, 0, 0), IsEnabled = false };
    private readonly List<BlueprintListItem> _allBlueprints = [];

    private bool _useCelsius = true;
    private bool _bpUiBuilt;
    private Action<int, int>? _tilePickCallback;
    private Action? _tilePickCancel;

    public void BeginTilePick(string prompt, Action<int, int> onPicked, Action onCancelled)
    {
        Viewport.ClearSelection();
        Viewport.PickingCoordinates = true;
        _tilePickCallback = onPicked;
        _tilePickCancel = onCancelled;
        TilePickText.Text = $"Pick Mode: {prompt} — Left-click any tile on the map.";
        TilePickBanner.Visibility = Visibility.Visible;
        SelectTool(MapToolMode.Pick);
    }

    private void CancelTilePickClick(object sender, RoutedEventArgs e)
    {
        Action? cancel = _tilePickCancel;
        EndTilePick();
        cancel?.Invoke();
    }

    internal void EndTilePick()
    {
        _tilePickCallback = null;
        Viewport.PickingCoordinates = false;
        _tilePickCancel = null;
        TilePickBanner.Visibility = Visibility.Collapsed;
    }

    public MapWorkspace(StudioSession session)
    {
        InitializeComponent();
        _session = session;

        _brushTempField = new NumericField(20, -273.15, 10000, true, "Temp:", null, 64);
        _brushMassField = new NumericField(1000, 0, 100000, true, "Mass:", "kg", 70);
        _brushRadField = new NumericField(0, 0, 100000, true, "Rad:", "rads", 56);
        _brushGermCount = new NumericField(0, 0, 2_000_000_000, false, "Count:", null, 68) { Margin = new Thickness(6, 0, 0, 0) };

        Viewport.MovePreviewChanged += message =>
        {
            PreviewText.Text = message;
            PreviewBanner.Visibility = message.Length != 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        Viewport.HistoryChanged += () =>
        {
            UndoButton.IsEnabled = Viewport.CanUndo;
            RedoButton.IsEnabled = Viewport.CanRedo;
        };
        BuildToolbar();
        BuildBrushStrip();
        BuildBlueprintStudioPanel();

        Viewport.BlueprintProfile = _bpProfile;
        Viewport.CellSelected += OnCellSelected;
        Viewport.CellHovered += OnCellHovered;
        Viewport.BrushSampled += OnBrushSampled;
        Viewport.RegionCopied += OnRegionCopied;
        Viewport.BlueprintCaptured += OnBlueprintCaptured;
        Viewport.StatusChanged += msg => _session.ReportStatus(msg);
        Viewport.GridEdited += () => _session.NotifyMutated(mapEdit: true);
        Viewport.PositionsEdited += _session.PositionsEdited;
        RightTabs.SelectionChanged += (_, e) => { if (e.Source == RightTabs && RoomsTab.IsSelected) RefreshRoomActions(); };
        _session.NonMapEdit += Viewport.ClearHistory;

        _session.SaveChanged += Refresh;
        _session.DataMutated += () =>
        {
            Viewport.RefreshEntities();
            Viewport.RefreshTerrain();
        };
    }

    public void JumpToWorldCoord(int worldX, int worldY)
    {
        if (_session.World == null) return;
        Viewport.ClearSelection();
        int lx = worldX - ColonyWorlds.WorldOriginX(_session.World);
        int ly = worldY - ColonyWorlds.WorldOriginY(_session.World);
        if (lx >= 0 && ly >= 0 && lx < _session.World.Width && ly < _session.World.Height)
        {
            Viewport.CenterOn(lx, ly, Math.Max(Viewport.ZoomLevel, 24.0));
        }
    }

    public void Refresh()
    {
        _brushElementPicker.SetOptions(_session.BuildElementOptions(includeVacuum: true), "SandStone");

        var germOpts = new List<PickOption> { new("(None)", "", "") };
        germOpts.AddRange(_germs.Select(g => new PickOption(g.Name, "Germ", g.Name)));
        _brushGermPicker.SetOptions(germOpts, "");

        PopulateBlueprintMaterialPickers();
        ReloadBlueprints();

        if (_session.Save == null || _session.World == null || _session.Grid == null)
        {
            Viewport.Bind(null, null, null, 0, 0);
            BindRooms();
            InspectorPanel.Children.Clear();
            _germStrip.Visibility = Visibility.Collapsed;
            return;
        }

        _germStrip.Visibility = _session.Grid.HasDisease ? Visibility.Visible : Visibility.Collapsed;
        (int homeX, int homeY) = FindHomeCell(_session.Save, _session.World);
        Viewport.Bind(_session.Save, _session.World, _session.Grid, homeX, homeY);
        BindRooms();
        RenderInspector(homeX, homeY);
    }

    private void BuildToolbar()
    {
        (MapToolMode Mode, string Label, string Tip)[] tools =
        [
            (MapToolMode.Pick, "Select & move", "Select or drag objects (V). Ctrl+click to group."),
            (MapToolMode.Paint, "Paint", "Paint cells with brush (P)"),
            (MapToolMode.Line, "Line", "Drag straight line; hold Shift to snap H/V/45° (L)"),
            (MapToolMode.Room, "Room", "Drag hollow room shell with live ONI room-size HUD (H)"),
            (MapToolMode.Box, "Box", "Drag filled rectangle (B)"),
            (MapToolMode.Fill, "Fill", "Flood fill connected element (F)"),
            (MapToolMode.Excavate, "Excavate", "Dig solid rock to O₂ or Vacuum while preserving liquids/gases (X)"),
            (MapToolMode.Thermal, "Thermal", "Paint temperature only without changing element or mass (T)"),
            (MapToolMode.Mass, "Mass", "Paint mass only without changing element or temperature (M)"),
            (MapToolMode.Copy, "Copy", "Copy multi-layer region (terrain + buildings) onto stamp (C)"),
            (MapToolMode.Stamp, "Stamp", "Stamp active blueprint or copied region (S)"),
            (MapToolMode.Replace, "Replace", "Replace all cells of clicked element (R)"),
        ];

        ToolChooser.Items.Add(new ComboBoxItem { Content = "More tools…", Visibility = Visibility.Collapsed });
        foreach ((MapToolMode mode, string label, string tip) in tools)
        {
            if (mode is MapToolMode.Pick or MapToolMode.Paint or MapToolMode.Room or MapToolMode.Excavate)
            {
                var shortcut = new RadioButton
                {
                    Content = mode == MapToolMode.Pick ? "Select & move" : label, ToolTip = tip, Tag = mode,
                    Style = (Style)FindResource("CategoryButton"), Margin = new Thickness(0, 0, 3, 0)
                };
                shortcut.Click += (_, _) => { SelectTool(mode); Viewport.Focus(); };
                QuickTools.Children.Add(shortcut);
            }
            else ToolChooser.Items.Add(new ComboBoxItem { Content = label, ToolTip = tip, Tag = mode });
        }

        SelectTool(MapToolMode.Pick);
    }

    private void BuildBrushStrip()
    {
        var lbl = new TextBlock { Text = "Brush:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        lbl.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
        BrushStrip.Children.Add(lbl);

        _brushElementPicker.OptionCommitted += opt =>
        {
            if (_session.Elements.TryGet(opt.Value, out ElementMember em))
            {
                (float defMass, float safeTempK) = _session.Elements.StableDefaultsFor(em.Hash);
                _brushMassField.Value = defMass;
                _brushTempField.Value = safeTempK <= 0.1f ? (_useCelsius ? -273.15 : 0) : Math.Round(_useCelsius ? safeTempK - 273.15 : safeTempK, 1);
                SyncBrushToViewport();
            }
        };
        BrushStrip.Children.Add(_brushElementPicker);

        _brushTempField.Margin = new Thickness(10, 0, 0, 0);
        _brushTempField.ValueCommitted += _ => SyncBrushToViewport();
        BrushStrip.Children.Add(_brushTempField);

        _tempUnitBtn.Click += (_, _) =>
        {
            double cur = _brushTempField.Value;
            _useCelsius = !_useCelsius;
            _tempUnitBtn.Content = _useCelsius ? "°C" : "K";
            _brushTempField.Value = _useCelsius ? cur - 273.15 : cur + 273.15;
            SyncBrushToViewport();
        };
        BrushStrip.Children.Add(_tempUnitBtn);

        _brushMassField.Margin = new Thickness(10, 0, 0, 0);
        _brushMassField.ValueCommitted += _ => SyncBrushToViewport();
        BrushStrip.Children.Add(_brushMassField);

        _brushRadField.Margin = new Thickness(10, 0, 0, 0);
        _brushRadField.ValueCommitted += _ => SyncBrushToViewport();
        BrushStrip.Children.Add(_brushRadField);

        // Germ brush controls (shown whenever sim image has a disease grid)
        var germLbl = new TextBlock { Text = "Germ:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        germLbl.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
        _germStrip.Children.Add(germLbl);
        _brushGermPicker.OptionCommitted += _ => SyncBrushToViewport();
        _brushGermCount.ValueCommitted += _ => SyncBrushToViewport();
        _germStrip.Children.Add(_brushGermPicker);
        _germStrip.Children.Add(_brushGermCount);
        BrushStrip.Children.Add(_germStrip);

        var nameBox = new TextBox { Width = 92, Margin = new Thickness(10, 0, 4, 0), ToolTip = "Template name" };
        var saveBrushBtn = new Button { Content = "Save Brush", Padding = new Thickness(8, 4, 8, 4) };
        saveBrushBtn.Click += (_, _) =>
        {
            SyncBrushToViewport();
            if (_templates.TryPutBrush(nameBox.Text, Viewport.Brush, out string err))
            {
                ReloadTemplates();
                _session.ReportStatus($"Saved brush '{nameBox.Text.Trim()}'.");
            }
            else
            {
                _session.ReportStatus(err, isError: true);
            }
        };
        TemplateStrip.Children.Add(nameBox);
        TemplateStrip.Children.Add(saveBrushBtn);

        _savedBrushBox.ToolTip = "Load saved brush";
        _savedBrushBox.SelectionChanged += (_, _) =>
        {
            if (_savedBrushBox.SelectedItem is EditTemplates.SavedBrush sb) OnBrushSampled(sb.ToBrush());
        };
        TemplateStrip.Children.Add(_savedBrushBox);

        _stampReadout.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
        TemplateStrip.Children.Add(_stampReadout);

        var saveRegionBtn = new Button { Content = "Save Stamp", Padding = new Thickness(8, 4, 8, 4) };
        saveRegionBtn.Click += (_, _) =>
        {
            if (Viewport.StampRegion == null) { _session.ReportStatus("Use Copy tool first.", isError: true); return; }
            if (_templates.TryPutRegion(nameBox.Text, Viewport.StampRegion, out string err))
            {
                ReloadTemplates();
                _session.ReportStatus($"Saved region '{nameBox.Text.Trim()}'.");
            }
            else
            {
                _session.ReportStatus(err, isError: true);
            }
        };
        TemplateStrip.Children.Add(saveRegionBtn);

        _savedRegionBox.ToolTip = "Load saved stamp region";
        _savedRegionBox.SelectionChanged += (_, _) =>
        {
            if (_savedRegionBox.SelectedItem is EditTemplates.SavedRegion sr && sr.ToRegion() is CellRegion reg)
            {
                Viewport.ActiveBlueprint = null;
                Viewport.StampRegion = reg;
                _stampReadout.Text = $"Stamp: {reg.Width}×{reg.Height}";
                SelectTool(MapToolMode.Stamp);
                _session.ReportStatus($"Loaded stamp '{sr.Name}' ({reg.Width}×{reg.Height}).");
            }
        };
        TemplateStrip.Children.Add(_savedRegionBox);
        ReloadTemplates();
    }

    private void BuildBlueprintStudioPanel()
    {
        if (_bpUiBuilt) return;
        _bpUiBuilt = true;

        // 1. Selected Blueprint Summary + Stamp Button
        var infoBody = new StackPanel();
        _bpStatsText.SetResourceReference(TextBlock.ForegroundProperty, "App.Accent");
        _bpNotesText.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
        infoBody.Children.Add(_bpStatsText);
        infoBody.Children.Add(_bpDescText);
        infoBody.Children.Add(_bpNotesText);

        var transformRow = new WrapPanel { Margin = new Thickness(0, 10, 0, 8), VerticalAlignment = VerticalAlignment.Center };
        _bpFlipHCheck.Checked += (_, _) => { Viewport.StampFlipX = true; Viewport.InvalidateVisual(); };
        _bpFlipHCheck.Unchecked += (_, _) => { Viewport.StampFlipX = false; Viewport.InvalidateVisual(); };
        _bpFlipVCheck.Checked += (_, _) => { Viewport.StampFlipY = true; Viewport.InvalidateVisual(); };
        _bpFlipVCheck.Unchecked += (_, _) => { Viewport.StampFlipY = false; Viewport.InvalidateVisual(); };
        transformRow.Children.Add(_bpFlipHCheck);
        transformRow.Children.Add(_bpFlipVCheck);

        var stampBtn = new Button
        {
            Content = "Stamp on Map",
            Padding = new Thickness(14, 5, 14, 5),
            Style = (Style)FindResource("AccentButton"),
            ToolTip = "Activate Stamp tool with live ghost preview under cursor",
        };
        stampBtn.Click += (_, _) => ActivateSelectedBlueprintForStamp();
        transformRow.Children.Add(stampBtn);
        infoBody.Children.Add(transformRow);

        BlueprintDetailPanel.Children.Add(new SectionCard("Selected Blueprint", "Live ghost preview follows cursor in Stamp mode", infoBody));

        // 2. Material & Fluid Substitution (persistent across blueprint selection!)
        var matBody = new StackPanel();
        var tierRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        Button MakeTierBtn(string label, Func<BlueprintMaterialProfile> factory)
        {
            var b = new Button { Content = label, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 5, 4) };
            b.Click += (_, _) =>
            {
                BlueprintMaterialProfile preset = factory();
                _bpProfile.Metal = preset.Metal;
                _bpProfile.Insulation = preset.Insulation;
                _bpProfile.Fluid = preset.Fluid;
                _bpProfile.TargetGas = preset.TargetGas;
                _bpProfile.TargetLiquid = preset.TargetLiquid;
                _bpProfile.RoomGas = preset.RoomGas;
                SyncMaterialPickersFromProfile();
                Viewport.InvalidateVisual();
                _session.ReportStatus($"Applied {label} material tier to blueprints.");
            };
            return b;
        }

        tierRow.Children.Add(MakeTierBtn("Early (Gold/Oil)", BlueprintMaterialProfile.EarlyGame));
        tierRow.Children.Add(MakeTierBtn("Mid (Steel/Petro)", BlueprintMaterialProfile.MidGame));
        tierRow.Children.Add(MakeTierBtn("Endgame (Thermium)", BlueprintMaterialProfile.Endgame));
        matBody.Children.Add(tierRow);

        UIElement MakeMatRow(string label, SearchablePicker picker, Action<string> apply)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(95) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var tb = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            Grid.SetColumn(tb, 0);
            Grid.SetColumn(picker, 1);
            picker.OptionCommitted += opt =>
            {
                apply(opt.Value);
                Viewport.InvalidateVisual();
            };
            g.Children.Add(tb);
            g.Children.Add(picker);
            return g;
        }

        matBody.Children.Add(MakeMatRow("Metal:", _bpMetalPicker, v => _bpProfile.Metal = v));
        matBody.Children.Add(MakeMatRow("Insulation:", _bpInsulationPicker, v => _bpProfile.Insulation = v));
        matBody.Children.Add(MakeMatRow("Fluid / Coolant:", _bpFluidPicker, v => _bpProfile.Fluid = v));
        matBody.Children.Add(MakeMatRow("Filter Gas:", _bpTargetGasPicker, v => _bpProfile.TargetGas = v));
        matBody.Children.Add(MakeMatRow("Filter Liquid:", _bpTargetLiquidPicker, v => _bpProfile.TargetLiquid = v));

        BlueprintDetailPanel.Children.Add(new SectionCard("Materials & Priming", "Applies cleanly to every contraption without resetting", matBody));

        // 3. Custom Blueprints: Capture / Save / Import / Export / Delete
        var customBody = new StackPanel();
        var captureRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8), VerticalAlignment = VerticalAlignment.Center };
        captureRow.Children.Add(_bpSaveNameBox);
        var saveCapBtn = new Button { Content = "Save Copied Region", Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(6, 0, 0, 0) };
        saveCapBtn.Click += SaveCapturedBlueprintClick;
        captureRow.Children.Add(saveCapBtn);
        customBody.Children.Add(captureRow);

        var ioRow = new WrapPanel();
        var importBtn = new Button { Content = "Import .onibp.json", Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 6, 4) };
        importBtn.Click += ImportBlueprintClick;
        var exportBtn = new Button { Content = "Export .onibp.json", Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 0, 4) };
        exportBtn.Click += ExportBlueprintClick;
        _bpDeleteCustomBtn.Click += DeleteCustomBlueprintClick;
        ioRow.Children.Add(importBtn);
        ioRow.Children.Add(exportBtn);
        ioRow.Children.Add(_bpDeleteCustomBtn);
        customBody.Children.Add(ioRow);

        BlueprintDetailPanel.Children.Add(new SectionCard("Custom Library (.onibp.json)", "Use Copy [C] on the map to capture your own builds", customBody));
    }

    private void PopulateBlueprintMaterialPickers()
    {
        List<PickOption> solids = _session.BuildElementOptions(includeVacuum: false, kindFilter: "Solid");
        List<PickOption> liquids = _session.BuildElementOptions(includeVacuum: false, kindFilter: "Liquid");
        List<PickOption> gases = _session.BuildElementOptions(includeVacuum: false, kindFilter: "Gas");

        _bpMetalPicker.SetOptions(solids, _bpProfile.Metal);
        _bpInsulationPicker.SetOptions(solids, _bpProfile.Insulation);
        _bpFluidPicker.SetOptions(liquids, _bpProfile.Fluid);
        _bpTargetGasPicker.SetOptions(gases, _bpProfile.TargetGas);
        _bpTargetLiquidPicker.SetOptions(liquids, _bpProfile.TargetLiquid);
    }

    private void SyncMaterialPickersFromProfile()
    {
        _bpMetalPicker.SelectValue(_bpProfile.Metal);
        _bpInsulationPicker.SelectValue(_bpProfile.Insulation);
        _bpFluidPicker.SelectValue(_bpProfile.Fluid);
        _bpTargetGasPicker.SelectValue(_bpProfile.TargetGas);
        _bpTargetLiquidPicker.SelectValue(_bpProfile.TargetLiquid);
    }

    private void ReloadBlueprints(string? selectId = null)
    {
        string? prevId = selectId ?? (BlueprintList.SelectedItem as BlueprintListItem)?.Blueprint.Id;
        _allBlueprints.Clear();
        foreach (ColonyBlueprint bp in BuiltInBlueprints.All)
        {
            _allBlueprints.Add(new BlueprintListItem(bp, IsCustom: false));
        }

        foreach (ColonyBlueprint bp in BlueprintLibrary.LoadUserBlueprints())
        {
            _allBlueprints.Add(new BlueprintListItem(bp, IsCustom: true));
        }

        string prevCat = BlueprintCategoryBox.SelectedItem?.ToString() ?? "All Categories";
        var cats = new List<string> { "All Categories" };
        cats.AddRange(_allBlueprints.Select(b => b.Blueprint.Category).Distinct(StringComparer.OrdinalIgnoreCase));
        BlueprintCategoryBox.ItemsSource = cats;
        BlueprintCategoryBox.SelectedItem = cats.Contains(prevCat) ? prevCat : "All Categories";

        ApplyBlueprintFilter(prevId);
    }

    private void BlueprintFilterChanged(object sender, EventArgs e) => ApplyBlueprintFilter(null);

    private void ApplyBlueprintFilter(string? selectId)
    {
        string query = BlueprintSearchBox?.Text?.Trim() ?? "";
        string cat = BlueprintCategoryBox?.SelectedItem?.ToString() ?? "All Categories";
        string[] tokens = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var filtered = _allBlueprints.Where(item =>
        {
            if (cat != "All Categories" && !item.Blueprint.Category.Equals(cat, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (tokens.Length == 0) return true;
            string hay = $"{item.Blueprint.Name} {item.Blueprint.Category} {item.Blueprint.Description} {item.Blueprint.Notes}";
            return tokens.All(t => hay.Contains(t, StringComparison.OrdinalIgnoreCase));
        }).ToList();

        BlueprintList.ItemsSource = filtered;
        int customCount = _allBlueprints.Count(x => x.IsCustom);
        BlueprintCountText.Text = $"Showing {filtered.Count} of {_allBlueprints.Count} ({BuiltInBlueprints.All.Count} built-in, {customCount} custom)";

        BlueprintListItem? toSelect = selectId != null
            ? filtered.FirstOrDefault(x => x.Blueprint.Id.Equals(selectId, StringComparison.OrdinalIgnoreCase))
            : filtered.FirstOrDefault();
        if (toSelect != null)
        {
            BlueprintList.SelectedItem = toSelect;
        }
        else
        {
            UpdateBlueprintDetailView(null);
        }
    }

    private void BlueprintSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        BlueprintListItem? item = BlueprintList.SelectedItem as BlueprintListItem;
        UpdateBlueprintDetailView(item);
        if (item != null && Viewport.Tool == MapToolMode.Stamp)
        {
            Viewport.ActiveBlueprint = item.Blueprint;
            _stampReadout.Text = $"BP: {item.Blueprint.Name} ({item.Blueprint.Width}×{item.Blueprint.Height})";
            Viewport.InvalidateVisual();
        }
    }

    private void UpdateBlueprintDetailView(BlueprintListItem? item)
    {
        if (item == null)
        {
            _bpStatsText.Text = "Select a contraption above.";
            _bpDescText.Text = "";
            _bpNotesText.Text = "";
            _bpDeleteCustomBtn.IsEnabled = false;
            return;
        }

        ColonyBlueprint bp = item.Blueprint;
        string pkt = bp.ConduitPackets.Count > 0 ? $"  •  {bp.ConduitPackets.Count} primed conduit packets" : "";
        _bpStatsText.Text = $"{bp.Width}×{bp.Height} tiles  •  {bp.Cells.Count} cells  •  {bp.Buildings.Count} buildings{pkt}";
        _bpDescText.Text = bp.Description;
        _bpNotesText.Text = string.IsNullOrWhiteSpace(bp.Notes) ? "" : $"Engineering Note: {bp.Notes}";
        _bpDeleteCustomBtn.IsEnabled = item.IsCustom;
    }

    private void ActivateSelectedBlueprintForStamp()
    {
        if (BlueprintList.SelectedItem is not BlueprintListItem item)
        {
            _session.ReportStatus("Select a blueprint first.", isError: true);
            return;
        }

        Viewport.ActiveBlueprint = item.Blueprint;
        Viewport.BlueprintProfile = _bpProfile;
        _stampReadout.Text = $"BP: {item.Blueprint.Name} ({item.Blueprint.Width}×{item.Blueprint.Height})";
        SelectTool(MapToolMode.Stamp);
        Viewport.Focus();
        Viewport.InvalidateVisual();
        _session.ReportStatus($"Ready to stamp '{item.Blueprint.Name}' ({item.Blueprint.Width}×{item.Blueprint.Height}). Left-click anywhere on the map.");
    }

    private void OnBlueprintCaptured(ColonyBlueprint bp)
    {
        _bpSaveNameBox.Text = bp.Name;
        _stampReadout.Text = $"Copied: {bp.Width}×{bp.Height} ({bp.Buildings.Count}b)";
    }

    private void SaveCapturedBlueprintClick(object sender, RoutedEventArgs e)
    {
        if (Viewport.LastCapturedBlueprint == null)
        {
            _session.ReportStatus("Use the Copy [C] tool on the map first to capture a region.", isError: true);
            return;
        }

        ColonyBlueprint bp = Viewport.LastCapturedBlueprint;
        string name = string.IsNullOrWhiteSpace(_bpSaveNameBox.Text) ? bp.Name : _bpSaveNameBox.Text.Trim();
        bp.Name = name;
        bp.Id = "custom_" + string.Concat(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_')) + "_" + Guid.NewGuid().ToString("N")[..4];
        bp.Category = "My Saved Blueprints";
        string savedPath = BlueprintLibrary.SaveUserBlueprint(bp);
        ReloadBlueprints(bp.Id);
        _session.ReportStatus($"Saved custom blueprint '{bp.Name}' -> {Path.GetFileName(savedPath)}.");
    }

    private void ImportBlueprintClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Import Oni Studio Blueprint",
            Filter = "Oni Studio Blueprint (*.onibp.json)|*.onibp.json|JSON Files (*.json)|*.json|All Files (*.*)|*.*",
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            ColonyBlueprint? bp = BlueprintEngine.DeserializeJson(File.ReadAllText(dlg.FileName));
            if (bp == null || bp.Width <= 0 || bp.Height <= 0)
            {
                _session.ReportStatus("Selected file is not a valid Oni Studio blueprint.", isError: true);
                return;
            }

            if (string.IsNullOrWhiteSpace(bp.Id) || BuiltInBlueprints.FindById(bp.Id) != null ||
                BlueprintLibrary.LoadUserBlueprints().Any(other => other.Id.Equals(bp.Id, StringComparison.OrdinalIgnoreCase)))
                bp.Id = "imported_" + Guid.NewGuid().ToString("N");
            if (string.IsNullOrWhiteSpace(bp.Category)) bp.Category = "My Saved Blueprints";
            BlueprintLibrary.SaveUserBlueprint(bp);
            ReloadBlueprints(bp.Id);
            _session.ReportStatus($"Imported blueprint '{bp.Name}' ({bp.Width}×{bp.Height}).");
        }
        catch (Exception ex)
        {
            _session.ReportStatus($"Blueprint import failed: {ex.Message}", isError: true);
        }
    }

    private void ExportBlueprintClick(object sender, RoutedEventArgs e)
    {
        ColonyBlueprint? bp = (BlueprintList.SelectedItem as BlueprintListItem)?.Blueprint ?? Viewport.LastCapturedBlueprint;
        if (bp == null)
        {
            _session.ReportStatus("Select a blueprint or copy a map region first.", isError: true);
            return;
        }

        var dlg = new SaveFileDialog
        {
            Title = "Export Oni Studio Blueprint",
            Filter = "Oni Studio Blueprint (*.onibp.json)|*.onibp.json",
            FileName = $"{bp.Id}.onibp.json",
        };
        if (dlg.ShowDialog() != true) return;
        File.WriteAllText(dlg.FileName, BlueprintEngine.SerializeJson(bp));
        _session.ReportStatus($"Exported '{bp.Name}' to {dlg.FileName}.");
    }

    private void DeleteCustomBlueprintClick(object sender, RoutedEventArgs e)
    {
        if (BlueprintList.SelectedItem is not BlueprintListItem item || !item.IsCustom) return;
        if (BlueprintLibrary.DeleteUserBlueprint(item.Blueprint.Id))
        {
            ReloadBlueprints();
            _session.ReportStatus($"Deleted custom blueprint '{item.Blueprint.Name}'.");
        }
    }

    private void ReloadTemplates()
    {
        _savedBrushBox.ItemsSource = _templates.Brushes.ToList();
        _savedRegionBox.ItemsSource = _templates.Regions.ToList();
    }

    private void SyncBrushToViewport()
    {
        string elemName = _brushElementPicker.SelectedValueId;
        int hash = _session.Elements.TryGet(elemName, out ElementMember em) ? em.Hash : ElementNames.Sdbm(elemName);
        float tempK = hash == ElementNames.Sdbm("Vacuum")
            ? 0f
            : (float)Math.Max(0.1, _useCelsius ? _brushTempField.Value + 273.15 : _brushTempField.Value);
        string germName = _brushGermPicker.SelectedValueId;
        int germHash = string.IsNullOrEmpty(germName) ? 0 : ElementNames.Sdbm(germName);
        int germCount = germHash == 0 ? 0 : _brushGermCount.IntValue;
        Viewport.Brush = new CellBrush(hash, tempK, _brushMassField.FloatValue, _brushRadField.FloatValue, germHash, germCount);
    }

    private void SelectTool(MapToolMode mode)
    {
        Viewport.Tool = mode;
        foreach (RadioButton shortcut in QuickTools.Children) shortcut.IsChecked = Equals(shortcut.Tag, mode);
        ToolChooser.SelectedItem = ToolChooser.Items.Cast<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, mode)) ?? ToolChooser.Items[0];
        bool paint = mode is not (MapToolMode.Pick or MapToolMode.Stamp or MapToolMode.Copy);
        BrushStrip.Visibility = paint ? Visibility.Visible : Visibility.Collapsed;
        Library.Visibility = mode == MapToolMode.Pick ? Visibility.Collapsed : Visibility.Visible;
        SizeControls.Visibility = mode is MapToolMode.Paint or MapToolMode.Line or MapToolMode.Excavate or MapToolMode.Thermal or MapToolMode.Mass
            ? Visibility.Visible : Visibility.Collapsed;
        InteriorToggleBtn.Visibility = mode is MapToolMode.Excavate or MapToolMode.Room ? Visibility.Visible : Visibility.Collapsed;
        if (mode != MapToolMode.Pick) Viewport.ClearSelection();
        if (_session.Save != null) RenderInspector(Viewport.SelectedX, Viewport.SelectedY);
        Viewport.InvalidateVisual();
    }

    private void ChangeTool(object sender, SelectionChangedEventArgs e)
    {
        if (ToolChooser.SelectedItem is ComboBoxItem { Tag: MapToolMode mode } && Viewport.Tool != mode)
        {
            SelectTool(mode);
            Viewport.Focus();
        }
    }

    private void ToggleActions(object sender, RoutedEventArgs e) =>
        MapActions.Visibility = MapActions.IsVisible ? Visibility.Collapsed : Visibility.Visible;

    private void SampleClick(object sender, RoutedEventArgs e) => Viewport.SampleAt(Viewport.SelectedX, Viewport.SelectedY);

    private void OnBrushSampled(CellBrush brush)
    {
        Viewport.Brush = brush;
        _brushElementPicker.SelectValue(_session.Elements.NameOf(brush.Element));
        _brushTempField.Value = brush.Temperature <= 0.1f
            ? (_useCelsius ? -273.15 : 0)
            : (_useCelsius ? brush.Temperature - 273.15 : brush.Temperature);
        _brushMassField.Value = brush.Mass;
        _brushRadField.Value = brush.Radiation;
        if (brush.DiseaseCount > 0 && brush.Disease != 0)
        {
            string gName = _germs.FirstOrDefault(g => g.Hash == brush.Disease)?.Name ?? "";
            _brushGermPicker.SelectValue(gName);
            _brushGermCount.Value = brush.DiseaseCount;
        }
        else
        {
            _brushGermPicker.SelectValue("");
            _brushGermCount.Value = 0;
        }
    }

    private void OnRegionCopied(CellRegion region)
    {
        _stampReadout.Text = $"Stamp: {region.Width}×{region.Height}";
        SelectTool(MapToolMode.Stamp);
    }

    private void OnCellHovered(int cx, int cy)
    {
        if (_session.Grid == null || _session.World == null) return;
        if (!CellEdit.TryRead(_session.Grid, _session.World, cx, cy, out CellBrush b)) return;
        int wx = ColonyWorlds.WorldOriginX(_session.World) + cx;
        int wy = ColonyWorlds.WorldOriginY(_session.World) + cy;
        string name = _session.Elements.NameOf(b.Element);
        string temp = b.Temperature <= 0.1f
            ? "Vacuum"
            : _useCelsius ? $"{b.Temperature - 273.15f:0.#} °C" : $"{b.Temperature:0.#} K";
        string germInfo = b.DiseaseCount > 0 ? $"  •  Germs: {b.DiseaseCount:N0}" : "";
        HudText.Text = $"Local ({cx}, {cy})  •  World ({wx}, {wy})  •  {name}  •  {b.Mass:0.##} kg  •  {temp}  •  Rad {b.Radiation:0.#}{germInfo}  •  Zoom {Viewport.ZoomLevel:0}px";
    }

    private void OnCellSelected(int cx, int cy)
    {
        if (_tilePickCallback != null && _session.World != null)
        {
            int wx = ColonyWorlds.WorldOriginX(_session.World) + cx;
            int wy = ColonyWorlds.WorldOriginY(_session.World) + cy;
            Action<int, int> cb = _tilePickCallback;
            _tilePickCallback = null;
            Viewport.PickingCoordinates = false;
            _tilePickCancel = null;
            TilePickBanner.Visibility = Visibility.Collapsed;
            cb(wx, wy);
            return;
        }

        if (Viewport.Tool == MapToolMode.Pick)
        {
            if (!RoomsTab.IsSelected) RightTabs.SelectedIndex = 0;
            else RefreshRoomActions();
            InspectorScroll.ScrollToHome();
        }
        RenderInspector(cx, cy);
    }

    private void RenderInspector(int cx, int cy)
    {
        InspectorPanel.Children.Clear();
        if (_session.Save == null || _session.World == null || _session.Grid == null) return;
        if (!CellEdit.TryRead(_session.Grid, _session.World, cx, cy, out CellBrush cell)) return;

        int wx = ColonyWorlds.WorldOriginX(_session.World) + cx;
        int wy = ColonyWorlds.WorldOriginY(_session.World) + cy;
        int simIdx = _session.Grid.Index(_session.World.SimX + cx, _session.World.SimY + cy);
        int worldIdx = ColonyWorlds.WorldIndex(_session.Save, _session.World, cx, cy);

        BuildSelection(cx, cy);

        // 1. Cell Terrain & Germ Properties
        var cellBody = new StackPanel();
        var elemPicker = new SearchablePicker(240);
        elemPicker.SetOptions(_session.BuildElementOptions(includeVacuum: true), _session.Elements.NameOf(cell.Element));
        var tempField = new NumericField(cell.Temperature <= 0.1f ? -273.15 : cell.Temperature - 273.15, -273.15, 9700, true, "Temp:", "°C", 90) { Margin = new Thickness(0, 8, 0, 0) };
        var massField = new NumericField(cell.Mass, 0, 100000, true, "Mass:", "kg", 90) { Margin = new Thickness(0, 8, 0, 0) };
        var radField = new NumericField(cell.Radiation, 0, 100000, true, "Radiation:", "rads", 90) { Margin = new Thickness(0, 8, 0, 0) };

        SearchablePicker? germPicker = null;
        NumericField? germCountField = null;
        if (_session.Grid.HasDisease)
        {
            germPicker = new SearchablePicker(180) { Margin = new Thickness(0, 8, 0, 0) };
            var gOpts = new List<PickOption> { new("(None)", "", "") };
            gOpts.AddRange(_germs.Select(g => new PickOption(g.Name, "Germ", g.Name)));
            string curGerm = cell.DiseaseCount > 0 ? (_germs.FirstOrDefault(g => g.Hash == cell.Disease)?.Name ?? "") : "";
            germPicker.SetOptions(gOpts, curGerm);
            germCountField = new NumericField(cell.DiseaseCount, 0, 2_000_000_000, false, "Germ Count:", null, 90) { Margin = new Thickness(0, 6, 0, 0) };
        }

        void ApplyCellEdit()
        {
            string eName = elemPicker.SelectedValueId;
            int hash = _session.Elements.TryGet(eName, out ElementMember em) ? em.Hash : ElementNames.Sdbm(eName);
            float tempK = hash == ElementNames.Sdbm("Vacuum") ? 0f : (float)(tempField.Value + 273.15);
            int dHash = 0;
            int dCount = 0;
            if (germPicker != null && germCountField != null && !string.IsNullOrEmpty(germPicker.SelectedValueId))
            {
                dHash = ElementNames.Sdbm(germPicker.SelectedValueId);
                dCount = germCountField.IntValue;
            }

            Viewport.PushUndoSnapshot();
            CellEdit.Apply(_session.Grid, _session.World, cx, cy, new CellBrush(hash, tempK, massField.FloatValue, radField.FloatValue, dHash, dCount));
            Viewport.RefreshTerrain();
            _session.NotifyMutated($"Updated cell ({cx}, {cy}) to {eName}.", mapEdit: true);
        }

        elemPicker.OptionCommitted += opt =>
        {
            if (_session.Elements.TryGet(opt.Value, out ElementMember em))
            {
                (float defM, float safeT) = _session.Elements.StableDefaultsFor(em.Hash);
                massField.Value = defM;
                tempField.Value = safeT <= 0.1f ? -273.15 : Math.Round(safeT - 273.15, 1);
            }

            ApplyCellEdit();
        };
        tempField.ValueCommitted += _ => ApplyCellEdit();
        massField.ValueCommitted += _ => ApplyCellEdit();
        radField.ValueCommitted += _ => ApplyCellEdit();

        cellBody.Children.Add(elemPicker);
        cellBody.Children.Add(tempField);
        cellBody.Children.Add(massField);
        cellBody.Children.Add(radField);
        if (germPicker != null && germCountField != null)
        {
            germPicker.OptionCommitted += _ => ApplyCellEdit();
            germCountField.ValueCommitted += _ => ApplyCellEdit();
            cellBody.Children.Add(germPicker);
            cellBody.Children.Add(germCountField);
        }

        // Fog visibility toggle for this cell (disabled on undiscovered asteroids to protect WorldGenSpawner)
        if (ColonyWorlds.TryStreamByte(_session.Save, "GridVisible", worldIdx, out byte visByte))
        {
            bool canReveal = _session.World.Discovered;
            var visCheck = new CheckBox
            {
                Content = canReveal ? "Cell Revealed (Visible)" : "Cell Revealed (Discover asteroid first)",
                IsChecked = visByte > 0,
                IsEnabled = canReveal,
                Margin = new Thickness(0, 8, 0, 0),
                ToolTip = canReveal
                    ? "Toggle fog-of-war visibility for this cell."
                    : "Discover this asteroid in World & Cluster before revealing cells so geysers, critters, and plants spawn properly.",
            };
            visCheck.Checked += (_, _) =>
            {
                ColonyWorlds.SetStreamByte(_session.Save, "GridVisible", worldIdx, 255);
                if (ColonyWorlds.TryStreamByte(_session.Save, "GridSpawnable", worldIdx, out _))
                    ColonyWorlds.SetStreamByte(_session.Save, "GridSpawnable", worldIdx, 255);
                Viewport.RefreshTerrain();
            };
            visCheck.Unchecked += (_, _) =>
            {
                ColonyWorlds.SetStreamByte(_session.Save, "GridVisible", worldIdx, 0);
                Viewport.RefreshTerrain();
            };
            cellBody.Children.Add(visCheck);
        }

        var btnRow = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        var copyToBrushBtn = new Button { Content = "Copy to Brush", Margin = new Thickness(0, 0, 6, 4) };
        copyToBrushBtn.Click += (_, _) => Viewport.SampleAt(cx, cy);
        var revealHereBtn = new Button { Content = "Reveal 9×9 Area", Margin = new Thickness(0, 0, 0, 4) };
        revealHereBtn.Click += (_, _) =>
        {
            WorldMaintenanceService.RevealCellsAround(_session.Save, wx, wy, 4);
            Viewport.RefreshTerrain();
            _session.ReportStatus($"Revealed area around ({wx}, {wy}).");
        };
        btnRow.Children.Add(copyToBrushBtn);
        btnRow.Children.Add(revealHereBtn);
        cellBody.Children.Add(btnRow);

        InspectorPanel.Children.Add(new SectionCard($"Cell ({cx}, {cy})", $"World ({wx}, {wy}) • Sim #{simIdx}", cellBody, collapsed: Viewport.Picked.Count > 0));

        // 2. Backwall card (when save has backwall layer)
        if (_session.Grid.HasBackwall)
        {
            int bwHash = _session.Grid.Tail(simIdx, 0);
            float bwMass = _session.Grid.TailSingle(simIdx, 1);
            float bwTempK = _session.Grid.TailSingle(simIdx, 2);
            var bwBody = new StackPanel();
            var bwPicker = new SearchablePicker(220);
            var bwOpts = new List<PickOption> { new("(None)", "", "") };
            bwOpts.AddRange(_session.BuildElementOptions(includeVacuum: false));
            bwPicker.SetOptions(bwOpts, bwHash == 0 ? "" : _session.Elements.NameOf(bwHash));
            var bwMassField = new NumericField(bwMass, 0, 10000, true, "Mass:", "kg", 75) { Margin = new Thickness(0, 6, 0, 0) };
            var bwTempField = new NumericField(bwTempK <= 0.1f ? 20 : bwTempK - 273.15, -273.15, 5000, true, "Temp:", "°C", 75) { Margin = new Thickness(0, 6, 0, 0) };

            void ApplyBackwall()
            {
                string id = bwPicker.SelectedValueId;
                int h = string.IsNullOrEmpty(id) ? 0 : (_session.Elements.TryGet(id, out ElementMember em) ? em.Hash : ElementNames.Sdbm(id));
                _session.Grid.SetBackwall(simIdx, h, h == 0 ? 0f : Math.Max(1f, bwMassField.FloatValue), h == 0 ? 0f : (float)(bwTempField.Value + 273.15));
                Viewport.RefreshTerrain();
            }

            bwPicker.OptionCommitted += _ => ApplyBackwall();
            bwMassField.ValueCommitted += _ => ApplyBackwall();
            bwTempField.ValueCommitted += _ => ApplyBackwall();
            bwBody.Children.Add(bwPicker);
            bwBody.Children.Add(bwMassField);
            bwBody.Children.Add(bwTempField);
            InspectorPanel.Children.Add(new SectionCard("Backwall", null, bwBody, collapsed: true));
        }

    }

    internal static (int X, int Y) FindHomeCell(ColonySave save, ColonyWorld world)
    {
        int ox = ColonyWorlds.WorldOriginX(world);
        int oy = ColonyWorlds.WorldOriginY(world);
        GameObjectRecord? hq = save.Body.Groups.FirstOrDefault(g => g.Name == "Headquarters")?.Objects.FirstOrDefault();
        if (hq != null)
        {
            int lx = (int)Math.Floor(hq.X) - ox;
            int ly = (int)Math.Floor(hq.Y) - oy;
            if (lx >= 0 && ly >= 0 && lx < world.Width && ly < world.Height) return (lx, ly);
        }

        return (world.Width / 2, world.Height / 2);
    }

    private void OverlayChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Viewport == null || OverlayBox?.SelectedItem is not ComboBoxItem item) return;
        Viewport.Overlay = item.Content?.ToString() switch
        {
            "Temperature" => MapOverlay.Temperature,
            "Mass" => MapOverlay.Mass,
            "Germs" => MapOverlay.Germs,
            "Radiation" => MapOverlay.Radiation,
            "Backwall" => MapOverlay.Backwall,
            _ => MapOverlay.Terrain,
        };
        Viewport.RefreshTerrain();
    }

    private void BrushSizeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Viewport == null) return;
        if (SizeBox?.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out int r))
        {
            Viewport.BrushRadius = r;
        }
    }

    private void BrushShapeChanged(object sender, RoutedEventArgs e)
    {
        if (Viewport != null && CircleBox != null) Viewport.CircleBrush = CircleBox.IsChecked == true;
    }

    private void InteriorToggleClick(object sender, RoutedEventArgs e)
    {
        Viewport.RoomInteriorIsVacuum = !Viewport.RoomInteriorIsVacuum;
        InteriorToggleBtn.Content = Viewport.RoomInteriorIsVacuum ? "Interior: Vacuum" : "Interior: O₂";
        _session.ReportStatus($"Room Shell & Excavate interior set to {(Viewport.RoomInteriorIsVacuum ? "Vacuum" : "Oxygen (2 kg @ 21 °C)")}.");
    }

    private void LayerToggleChanged(object sender, RoutedEventArgs e)
    {
        if (Viewport == null) return;
        if (EntitiesBox != null) Viewport.ShowEntities = EntitiesBox.IsChecked == true;
        if (FogBox != null) Viewport.ShowFog = FogBox.IsChecked == true;
        if (GridBox != null) Viewport.ShowGrid = GridBox.IsChecked == true;
        Viewport.RefreshTerrain();
    }

    private void UndoClick(object sender, RoutedEventArgs e) => Viewport.Undo();
    private void RedoClick(object sender, RoutedEventArgs e) => Viewport.Redo();
    private void FitWorldClick(object sender, RoutedEventArgs e) => Viewport.FitWorld();

    private void RevealClick(object sender, RoutedEventArgs e)
    {
        if (_session.Save == null || _session.World == null) return;
        if (!_session.World.Discovered)
        {
            _session.ReportStatus($"'{_session.World.Name}' is undiscovered — discover it first (World & Cluster tab) before revealing so geysers and critters spawn properly.", isError: true);
            return;
        }

        int cells = WorldMaintenanceService.RevealMap(_session.Save, 255, _session.World);
        Viewport.RefreshTerrain();
        _session.NotifyMutated($"Revealed {cells:N0} cells on '{_session.World.Name}'.");
    }

    private void PurgeGermsClick(object sender, RoutedEventArgs e)
    {
        if (_session.Grid == null || _session.World == null) return;
        Viewport.PushUndoSnapshot();
        int cleared = CellEdit.ClearGerms(_session.Grid, _session.World);
        Viewport.RefreshTerrain();
        _session.NotifyMutated($"Cleared germs from {cleared:N0} cells.", mapEdit: true);
    }

    private void PurgeRadClick(object sender, RoutedEventArgs e)
    {
        if (_session.Grid == null || _session.World == null) return;
        Viewport.PushUndoSnapshot();
        int cleared = CellEdit.ClearRadiation(_session.Grid, _session.World);
        Viewport.RefreshTerrain();
        _session.NotifyMutated($"Cleared radiation from {cleared:N0} cells.", mapEdit: true);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _tilePickCallback != null)
        {
            CancelTilePickClick(sender, e);
            e.Handled = true;
            return;
        }
        if (Viewport.PickingCoordinates || Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase) return;
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            if (e.Key == Key.Z) { Viewport.Undo(); e.Handled = true; }
            else if (e.Key == Key.Y) { Viewport.Redo(); e.Handled = true; }
            return;
        }

        if (!Viewport.IsKeyboardFocusWithin) return;
        if (HandleMovement(e)) { e.Handled = true; return; }

        switch (e.Key)
        {
            case Key.V: SelectTool(MapToolMode.Pick); e.Handled = true; break;
            case Key.P: SelectTool(MapToolMode.Paint); e.Handled = true; break;
            case Key.L: SelectTool(MapToolMode.Line); e.Handled = true; break;
            case Key.H: SelectTool(MapToolMode.Room); e.Handled = true; break;
            case Key.B: SelectTool(MapToolMode.Box); e.Handled = true; break;
            case Key.F: SelectTool(MapToolMode.Fill); e.Handled = true; break;
            case Key.X: SelectTool(MapToolMode.Excavate); e.Handled = true; break;
            case Key.T: SelectTool(MapToolMode.Thermal); e.Handled = true; break;
            case Key.M: SelectTool(MapToolMode.Mass); e.Handled = true; break;
            case Key.C: SelectTool(MapToolMode.Copy); e.Handled = true; break;
            case Key.S: SelectTool(MapToolMode.Stamp); e.Handled = true; break;
            case Key.R: SelectTool(MapToolMode.Replace); e.Handled = true; break;
            case Key.I: Viewport.SampleAt(Viewport.SelectedX, Viewport.SelectedY); e.Handled = true; break;
            case Key.G:
                GridBox.IsChecked = !(GridBox.IsChecked == true);
                e.Handled = true;
                break;
        }
    }
}

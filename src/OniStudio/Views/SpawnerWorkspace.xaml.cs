using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;
using OniSave.Studio;
using OniStudio.Controls;

namespace OniStudio.Views;

public partial class SpawnerWorkspace : UserControl
{
    private readonly StudioSession _session;
    private readonly List<CatalogItem> _allItems = [];
    private readonly List<BasketEntry> _basket = [];
    private readonly List<SpawnLogEntry> _log = [];

    private string _activeCategory = "All";
    private CatalogItem? _selected;
    private TemperatureMode _tempMode = TemperatureMode.StableRoomTemp;
    private SpawnTargetKind _targetKind = SpawnTargetKind.PrintingPod;
    private MassUnit _massUnit = MassUnit.Kilograms;
    private bool _updatingTemp;
    private bool _hasUserEditedCoords;
    private int _selectedDestInstanceId = -1;

    private (double Amount, MassUnit Unit) _materialAmount = (1000, MassUnit.Kilograms);
    private (double Amount, MassUnit Unit) _itemAmount = (1, MassUnit.Units);
    private bool _itemMode;
    private readonly List<Button> _amountPresets = new();
    private ComboBox? _tempModeBox;
    private NumericField? _tempField;
    private NumericField? _amountField;
    private ComboBox? _unitBox;
    private NumericField? _qtyField;
    private int CurrentCount => _qtyField?.IntValue ?? 1;
    internal IEnumerable<string> SpawnableIds => _allItems.Select(item => item.Id);
    public event Action<string>? InspectStacks;
    private void StacksClick(object sender, RoutedEventArgs e)
    {
        if (_selected != null) InspectStacks?.Invoke(_selected.Id);
    }

    private void BasketClick(object sender, RoutedEventArgs e) =>
        SpawnBody.ScrollToVerticalOffset(BasketHost.TranslatePoint(new Point(), SpawnBody).Y + SpawnBody.VerticalOffset);
    private Button? _yamlDefaultBtn;
    private Border? _stabilityBanner;
    private TextBlock? _stabilityText;
    private Button? _snapSafeBtn;

    // Destination controls
    private ComboBox? _destKindBox;
    private SearchablePicker? _destEntityPicker;
    private readonly Dictionary<string, (int InstanceId, object Target)> _destEntityMap = new(StringComparer.Ordinal);
    private NumericField? _destXField;
    private NumericField? _destYField;
    private StackPanel? _destCoordPanel;
    private TextBlock? _destHint;

    // Basket & Log panels
    private StackPanel? _basketListPanel;
    private Button? _spawnBasketBtn;
    private StackPanel? _logListPanel;

    public SpawnerWorkspace(StudioSession session)
    {
        InitializeComponent();
        _session = session;
        _session.SaveChanged += Refresh;
        _session.DataMutated += RefreshDestinationsOnly;
        BuildStaticPanels();
    }

    private enum SpawnTargetKind
    {
        PrintingPod,
        DuplicantFeet,
        DuplicantPockets,
        StorageContainer,
        CustomCoords,
    }

    private enum MassUnit
    {
        Grams,
        Kilograms,
        Tonnes,
        Units,
        Calories,
    }

    private sealed class CatalogItem
    {
        public required string Id { get; init; }

        public required string DisplayName { get; init; }

        public required string FilterGroup { get; init; }
        public string[] Groups { get; init; } = [];
        public string[] Facets { get; init; } = [];
        public GameCatalog.Nutrition? Nutrition { get; init; }
        public string? Details { get; init; }
        public bool Matches(string group) => group == "All" || group == FilterGroup || Groups.Contains(group);

        public required string BadgeText { get; init; }

        public required Brush BadgeBrush { get; init; }

        public required string Subtitle { get; init; }

        public required string SearchBlob { get; init; }

        public ElementMember? Element { get; init; }
    }

    private sealed class BasketEntry
    {
        public required string Id { get; init; }

        public required string DisplayName { get; init; }

        public required bool IsElement { get; init; }

        public float UnitsPerRecord { get; set; }

        public float TempKelvin { get; set; }

        public int Quantity { get; set; }
    }

    private sealed record SpawnLogEntry(
        string Time,
        string Summary,
        int WorldX,
        int WorldY);

    private sealed record QuickKit(
        string Name,
        string Description,
        (string Id, float UnitsPerRecord, int Qty)[] Items);

    private static readonly QuickKit[] Kits =
    [
        new(
            "Space & Endgame Materials",
            "Thermium, Insulation, Super Coolant, Steel, Plastic, Diamond, Tungsten, Niobium, Isoresin, Visco-Gel (all at safe temps).",
            [
                ("Steel", 20000f, 1),
                ("TempConductorSolid", 10000f, 1),
                ("SuperInsulator", 10000f, 1),
                ("SuperCoolant", 10000f, 1),
                ("Diamond", 10000f, 1),
                ("Polypropylene", 10000f, 1),
                ("Tungsten", 10000f, 1),
                ("Niobium", 5000f, 1),
                ("Isoresin", 5000f, 1),
                ("ViscoGel", 4000f, 1),
            ]),
        new(
            "Cryo Rocket Fuels",
            "Liquid Oxygen (-188 °C), Liquid Hydrogen (-253 °C), Petroleum (21 °C), Super Coolant (21 °C) — each auto-tuned to stay liquid.",
            [
                ("LiquidOxygen", 5000f, 1),
                ("LiquidHydrogen", 5000f, 1),
                ("Petroleum", 10000f, 1),
                ("SuperCoolant", 10000f, 1),
            ]),
        new(
            "Refined Metals Pack",
            "10 t each of Copper, Iron, Gold, Lead, Aluminum, Cobalt, and Steel at 21 °C.",
            [
                ("Copper", 10000f, 1),
                ("Iron", 10000f, 1),
                ("Gold", 10000f, 1),
                ("Lead", 10000f, 1),
                ("Aluminum", 10000f, 1),
                ("Cobalt", 10000f, 1),
                ("Steel", 10000f, 1),
            ]),
        new(
            "Colony Basics",
            "Oxygen canisters, Clean Water, Dirt, Algae, Sandstone, Coal, Lime, Ceramic, and Reed Fiber.",
            [
                ("Oxygen", 200f, 1),
                ("Water", 10000f, 1),
                ("Dirt", 20000f, 1),
                ("Algae", 10000f, 1),
                ("SandStone", 20000f, 1),
                ("Carbon", 20000f, 1),
                ("Lime", 10000f, 1),
                ("Ceramic", 10000f, 1),
                ("BasicFabric", 50f, 1),
            ]),
        new(
            "Thermal Extremes (Stable)",
            "Ice (-11 °C), Steam (109 °C), Solid CO₂ (-67 °C), Magma (1,425 °C) — each locked inside its stable phase.",
            [
                ("Ice", 5000f, 1),
                ("Steam", 500f, 1),
                ("SolidCarbonDioxide", 5000f, 1),
                ("Magma", 5000f, 1),
            ]),
    ];

    private void BuildStaticPanels()
    {
        _amountPresets.Clear();
        _massUnit = MassUnit.Kilograms;
        var configStack = new StackPanel();

        // Row 1: Amount + Unit + Stacks + Live Total
        var amountRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8), VerticalAlignment = VerticalAlignment.Center };
        _amountField = new NumericField(1000, 0.001, 10_000_000, true, "Per object", null, 88) { Margin = new Thickness(0, 0, 6, 4) };
        _amountField.ValueChanged += _ => UpdateTotalSummary();
        _amountField.ValueCommitted += _ => UpdateTotalSummary();
        amountRow.Children.Add(_amountField);

        _unitBox = new ComboBox { Width = 80, Margin = new Thickness(0, 0, 14, 4), ToolTip = "Per stack. Mass and item quantities are remembered separately." };
        _unitBox.Items.Add(new ComboBoxItem { Content = "g", Tag = MassUnit.Grams });
        _unitBox.Items.Add(new ComboBoxItem { Content = "kg", Tag = MassUnit.Kilograms });
        _unitBox.Items.Add(new ComboBoxItem { Content = "t (tons)", Tag = MassUnit.Tonnes });
        _unitBox.Items.Add(new ComboBoxItem { Content = "units", Tag = MassUnit.Units });
        _unitBox.Items.Add(new ComboBoxItem { Content = "kcal", Tag = MassUnit.Calories });
        _unitBox.SelectedIndex = 1; // kg default
        _unitBox.SelectionChanged += (_, _) =>
        {
            if (_unitBox.SelectedItem is ComboBoxItem ci && ci.Tag is MassUnit u)
            {
                _massUnit = u;
                UpdateTotalSummary();
            }
        };
        amountRow.Children.Add(_unitBox);

        _qtyField = new NumericField(1, 1, 100_000, false, "Objects", boxWidth: 72) { Margin = new Thickness(0, 0, 14, 4) };
        _qtyField.ValueChanged += _ => UpdateTotalSummary();
        _qtyField.ValueCommitted += _ => UpdateTotalSummary();
        amountRow.Children.Add(_qtyField);
        _qtyField.ToolTip = "Number of separate saved objects, each with its own ID and state.";
        _amountField.ToolTip = "Amount written to each object's PrimaryElement.Units, after any mass conversion.";
        configStack.Children.Add(amountRow);

        // Row 2: Fixed Quick Amount & Stack Presets (opt-in clicks, never forced!)
        var presetRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10), VerticalAlignment = VerticalAlignment.Center };
        var preLbl = new TextBlock { Text = "Per object", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 4), FontSize = 11 };
        preLbl.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
        presetRow.Children.Add(preLbl);

        void AddAmountPreset(string label, double amount, MassUnit unit)
        {
            var btn = new Button { Content = label, Margin = new Thickness(0, 0, 5, 4), Padding = new Thickness(8, 2, 8, 2), FontSize = 11 };
            btn.Tag = unit;
            _amountPresets.Add(btn);
            btn.Click += (_, _) => SetAmountAndUnit(amount, unit);
            presetRow.Children.Add(btn);
        }

        AddAmountPreset("100 g", 100, MassUnit.Grams);
        AddAmountPreset("500 g", 500, MassUnit.Grams);
        AddAmountPreset("10 kg", 10, MassUnit.Kilograms);
        AddAmountPreset("1 t", 1, MassUnit.Tonnes);
        AddAmountPreset("10 t", 10, MassUnit.Tonnes);
        AddAmountPreset("20 t", 20, MassUnit.Tonnes);
        AddAmountPreset("1 unit", 1, MassUnit.Units);
        AddAmountPreset("10 units", 10, MassUnit.Units);
        AddAmountPreset("100 units", 100, MassUnit.Units);
        AddAmountPreset("1,000 units", 1000, MassUnit.Units);

        _yamlDefaultBtn = new Button
        {
            Content = "Default amount",
            Margin = new Thickness(6, 0, 0, 4),
            Padding = new Thickness(8, 2, 8, 2),
            FontSize = 11,
            ToolTip = "Opt-in: fill Per Stack with this element's ONI YAML default mass (or 1 unit for items)",
        };
        _yamlDefaultBtn.Click += (_, _) => ApplySelectedItemDefaultAmount();
        presetRow.Children.Add(_yamlDefaultBtn);
        configStack.Children.Add(presetRow);
        var counts = new WrapPanel();
        counts.Children.Add(new TextBlock { Text = "Objects", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6) });
        foreach (int amount in new[] { 1, 5, 10, 25, 50, 100, 500, 1000 })
        {
            var button = new Button { Content = amount.ToString("N0"), Margin = new Thickness(0, 0, 5, 6) };
            button.Click += (_, _) => { _qtyField.Value = amount; UpdateTotalSummary(); };
            counts.Children.Add(button);
        }
        var roster = new Button { Content = "1 per dupe", Margin = new Thickness(0, 0, 5, 6),
            ToolTip = "Set quantity to the size of the colony roster. Items go to the selected destination." };
        roster.Click += (_, _) =>
        {
            int count = _session.Save is { } save ? DuplicantService.GetDuplicants(save).Count : 0;
            if (count == 0)
            {
                _session.ReportStatus("Open a save with duplicants first.", true);
                return;
            }
            _qtyField.Value = count;
            UpdateTotalSummary();
        };
        counts.Children.Add(roster);
        configStack.Children.Add(counts);

        // Row 3: Temperature Mode & Live °C Input
        var tempRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        var modeLbl = new TextBlock { Text = "Temp Mode:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 4) };
        modeLbl.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
        tempRow.Children.Add(modeLbl);

        _tempModeBox = new ComboBox { Width = 230, Margin = new Thickness(0, 0, 12, 4) };
        _tempModeBox.Items.Add(new ComboBoxItem { Content = "Auto Stable (Closest to 21 °C)", Tag = TemperatureMode.StableRoomTemp });
        _tempModeBox.Items.Add(new ComboBoxItem { Content = "Mid-Phase (Max Thermal Margin)", Tag = TemperatureMode.MidPhase });
        _tempModeBox.Items.Add(new ComboBoxItem { Content = "Game Default (ONI YAML)", Tag = TemperatureMode.GameDefault });
        _tempModeBox.Items.Add(new ComboBoxItem { Content = "Custom (Locked °C)", Tag = TemperatureMode.Custom });
        _tempModeBox.SelectedIndex = 0;
        _tempModeBox.SelectionChanged += (_, _) =>
        {
            if (_updatingTemp || _tempModeBox.SelectedItem is not ComboBoxItem item || item.Tag is not TemperatureMode mode) return;
            _tempMode = mode;
            ApplyTempModeToSelected();
        };
        tempRow.Children.Add(_tempModeBox);

        _tempField = new NumericField(21.0, -273.15, 9726.85, true, "Temp:", "°C", 78) { Margin = new Thickness(0, 0, 12, 4) };
        void OnUserTempChanged()
        {
            if (_updatingTemp) return;
            _tempMode = TemperatureMode.Custom;
            _updatingTemp = true;
            _tempModeBox.SelectedIndex = 3;
            _updatingTemp = false;
            UpdateStabilityBanner();
        }

        _tempField.ValueChanged += _ => OnUserTempChanged();
        _tempField.ValueCommitted += _ => OnUserTempChanged();
        tempRow.Children.Add(_tempField);
        configStack.Children.Add(tempRow);

        // Live Phase Stability Banner
        _stabilityBanner = new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 0, 0, 4),
            BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed,
        };
        var stabDock = new DockPanel();
        _snapSafeBtn = new Button { Content = "Snap to Safe Temp", Margin = new Thickness(10, 0, 0, 0), Visibility = Visibility.Collapsed };
        _snapSafeBtn.Click += (_, _) =>
        {
            _tempMode = TemperatureMode.StableRoomTemp;
            _updatingTemp = true;
            if (_tempModeBox != null) _tempModeBox.SelectedIndex = 0;
            _updatingTemp = false;
            ApplyTempModeToSelected();
        };
        DockPanel.SetDock(_snapSafeBtn, Dock.Right);
        stabDock.Children.Add(_snapSafeBtn);

        _stabilityText = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
        stabDock.Children.Add(_stabilityText);
        _stabilityBanner.Child = stabDock;
        configStack.Children.Add(_stabilityBanner);

        ConfigHost.Children.Add(new SectionCard(
            "Amount and temperature", null,
            configStack));

        // 2. Destination Card (preserves chosen target across spawns!)
        var destStack = new StackPanel();
        var destRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };

        var destLbl = new TextBlock { Text = "Spawn Into:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6) };
        destLbl.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
        destRow.Children.Add(destLbl);

        _destKindBox = new ComboBox { Width = 215, Margin = new Thickness(0, 0, 10, 6) };
        _destKindBox.Items.Add(new ComboBoxItem { Content = "Printing Pod (World)", Tag = SpawnTargetKind.PrintingPod });
        _destKindBox.Items.Add(new ComboBoxItem { Content = "At Duplicant's Feet", Tag = SpawnTargetKind.DuplicantFeet });
        _destKindBox.Items.Add(new ComboBoxItem { Content = "Duplicant's Pockets", Tag = SpawnTargetKind.DuplicantPockets });
        _destKindBox.Items.Add(new ComboBoxItem { Content = "Storage Container", Tag = SpawnTargetKind.StorageContainer });
        _destKindBox.Items.Add(new ComboBoxItem { Content = "Custom Coordinates (X, Y)", Tag = SpawnTargetKind.CustomCoords });
        _destKindBox.SelectedIndex = 0;
        _destKindBox.SelectionChanged += (_, _) =>
        {
            if (_destKindBox.SelectedItem is ComboBoxItem ci && ci.Tag is SpawnTargetKind kind)
            {
                _targetKind = kind;
                _selectedDestInstanceId = -1;
                UpdateDestinationControls();
            }
        };
        destRow.Children.Add(_destKindBox);

        _destEntityPicker = new SearchablePicker(290) { Margin = new Thickness(0, 0, 10, 6), Visibility = Visibility.Collapsed };
        _destEntityPicker.OptionCommitted += opt =>
        {
            if (_destEntityMap.TryGetValue(opt.Value, out var entry))
            {
                _selectedDestInstanceId = entry.InstanceId;
                UpdateSpawnTarget();
            }
        };
        destRow.Children.Add(_destEntityPicker);

        _destCoordPanel = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 10, 6) };
        _destXField = new NumericField(128, 0, 4096, false, "X:", boxWidth: 62) { Margin = new Thickness(0, 0, 8, 0) };
        _destYField = new NumericField(150, 0, 4096, false, "Y:", boxWidth: 62) { Margin = new Thickness(0, 0, 8, 0) };
        _destXField.ValueChanged += _ => UpdateSpawnTarget();
        _destYField.ValueChanged += _ => UpdateSpawnTarget();
        _destXField.ValueCommitted += _ => _hasUserEditedCoords = true;
        _destYField.ValueCommitted += _ => _hasUserEditedCoords = true;

        var pickOnMapBtn = new Button { Content = "Pick on Map", Margin = new Thickness(0, 0, 6, 0), ToolTip = "Click any tile on the map to set spawn coordinates" };
        pickOnMapBtn.Click += (_, _) => _session.RequestMapTilePick("Select item spawn tile", (wx, wy) =>
        {
            _destXField.Value = wx;
            _destYField.Value = wy;
            _hasUserEditedCoords = true;
            UpdateSpawnTarget();
            _session.ReportStatus($"Picked spawn coordinates ({wx}, {wy}).");
        });
        var locateBtn = new Button { Content = "Locate on Map" };
        locateBtn.Click += (_, _) => _session.JumpToMap(_destXField.IntValue, _destYField.IntValue);
        _destCoordPanel.Children.Add(_destXField);
        _destCoordPanel.Children.Add(_destYField);
        _destCoordPanel.Children.Add(pickOnMapBtn);
        _destCoordPanel.Children.Add(locateBtn);
        destRow.Children.Add(_destCoordPanel);
        destStack.Children.Add(destRow);

        _destHint = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap };
        _destHint.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
        destStack.Children.Add(_destHint);

        DestinationHost.Children.Add(new SectionCard(
            "Destination",
            null,
            destStack));

        // 3. Basket & Quick Kits Card (inline editable!)
        var basketStack = new StackPanel();
        var kitsLbl = new TextBlock { Text = "Quick Kits (click to add to basket — every item is editable before spawning):", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
        basketStack.Children.Add(kitsLbl);

        var kitsWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        foreach (QuickKit kit in Kits)
        {
            QuickKit captured = kit;
            var btn = new Button
            {
                Content = $"+ {kit.Name}",
                ToolTip = $"{kit.Description}\nClick to queue all {kit.Items.Length} items into the Spawn Basket.",
                Margin = new Thickness(0, 0, 8, 6),
            };
            btn.Click += (_, _) => LoadKitIntoBasket(captured);
            kitsWrap.Children.Add(btn);
        }

        basketStack.Children.Add(kitsWrap);

        var basketHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var clearBtn = new Button { Content = "Clear Basket", Margin = new Thickness(6, 0, 0, 0) };
        clearBtn.Click += (_, _) => { _basket.Clear(); RenderBasket(); };
        DockPanel.SetDock(clearBtn, Dock.Right);
        basketHeader.Children.Add(clearBtn);

        _spawnBasketBtn = new Button { Content = "Spawn Entire Basket (0)", Style = (Style)FindResource("AccentButton"), IsEnabled = false };
        _spawnBasketBtn.Click += (_, _) => SpawnEntireBasket();
        DockPanel.SetDock(_spawnBasketBtn, Dock.Right);
        basketHeader.Children.Add(_spawnBasketBtn);

        var basketTitle = new TextBlock { Text = "Queued Spawn Basket", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        basketHeader.Children.Add(basketTitle);
        basketStack.Children.Add(basketHeader);

        _basketListPanel = new StackPanel();
        basketStack.Children.Add(_basketListPanel);

        BasketHost.Children.Add(new SectionCard(
            "Batch Spawn Basket & Quick Kits",
            "Queue multiple items, adjust any row's mass, stacks, or °C inline, and spawn the whole batch in one click.",
            basketStack));

        // 4. Recent Spawns Log
        _logListPanel = new StackPanel();
        LogHost.Children.Add(new SectionCard("Session Spawn Log", "Everything spawned into the active save during this session.", _logListPanel));

        UpdateTotalSummary();
        RenderBasket();
        RenderLog();
    }

    public void Refresh()
    {
        _hasUserEditedCoords = false;
        RebuildCatalog();
        BuildFilters();
        RefreshDestinationsOnly();
        ApplyFilter();
        RenderLog();
    }

    private void SelectAmountMode(bool item)
    {
        if (_unitBox == null || _amountField == null || _selected == null) return;
        var info = _session.Catalog.Prefab(_selected.Id);
        bool Supports(MassUnit unit) => unit switch
        {
            MassUnit.Units => item,
            MassUnit.Calories => item && info.Food?.Kcal > 0,
            _ => !item || info.Units != null,
        };
        _amountField.ToolTip = "Amount per saved object.";
        if (item != _itemMode)
        {
            if (item) _materialAmount = (_amountField.Value, _massUnit);
            else _itemAmount = (_amountField.Value, _massUnit);
            _itemMode = item;
            var previous = item ? _itemAmount : _materialAmount;
            if (Supports(previous.Unit)) SetAmountAndUnit(previous.Amount, previous.Unit);
            else SetAmountAndUnit(1, MassUnit.Units);
        }
        else if (!Supports(_massUnit)) SetAmountAndUnit(1, MassUnit.Units);
        foreach (ComboBoxItem option in _unitBox.Items)
            option.Visibility = Supports((MassUnit)option.Tag) ? Visibility.Visible : Visibility.Collapsed;
        foreach (var button in _amountPresets)
            button.Visibility = (button.Tag is MassUnit.Units) == item ? Visibility.Visible : Visibility.Collapsed;
        UpdateTotalSummary();
    }

    private void SetAmountAndUnit(double amount, MassUnit unit)
    {
        if (_amountField == null || _unitBox == null) return;
        _massUnit = unit;
        _unitBox.SelectedIndex = unit switch
        {
            MassUnit.Grams => 0,
            MassUnit.Kilograms => 1,
            MassUnit.Tonnes => 2,
            MassUnit.Calories => 4,
            _ => 3,
        };
        _amountField.Value = amount;
        UpdateTotalSummary();
    }

    private float GetUnitsPerRecord()
    {
        double raw = _amountField?.Value ?? 1000.0;
        if (_massUnit == MassUnit.Units) return (float)raw;
        double kgPerUnit = 1;
        if (_selected is { Element: null })
        {
            var info = _session.Catalog.Prefab(_selected.Id);
            if (_massUnit == MassUnit.Calories) return (float)(raw / info.Food!.Kcal);
            kgPerUnit = info.Units!.KgPerUnit;
        }
        return _massUnit switch
        {
            MassUnit.Grams => (float)(raw / 1000 / kgPerUnit),
            MassUnit.Kilograms => (float)(raw / kgPerUnit),
            MassUnit.Tonnes => (float)(raw * 1000 / kgPerUnit),
            _ => throw new InvalidOperationException("Unsupported measurement."),
        };
    }

    private void UpdateTotalSummary()
    {
        if (_amountField == null || _qtyField == null) return;
        if (_selected == null) { SpawnSummary.Text = ""; return; }
        int stacks = CurrentCount;
        if (_selected is { Element: null })
        {
            var info = _session.Catalog.Prefab(_selected.Id);
            double units = (double)GetUnitsPerRecord() * stacks;
            string label = $"{stacks:N0} × {GetUnitsPerRecord():G7} = {units:#,##0.######} {(units == 1 ? "unit" : "units")}";
            if (info.Units != null) label += $" · {units * info.Units.KgPerUnit:#,##0.###} kg";
            _amountField.ToolTip = info.Units == null ? "Raw saved units. Mass per unit is unknown." : $"{info.Units.KgPerUnit:g} kg per saved unit.";
            if (info.Food is { Kcal: > 0 } meal) label += $" · {units * meal.Kcal:N0} kcal";
            if (info.Bank is { } bank) label += $" · {(double)stacks * bank.ChargeJ / 1000:N0} kJ";
            if (info.Bank?.MassOnLoadKg is float reset && info.Units != null)
                label += $"\nOn load · {stacks:N0} {(stacks == 1 ? "bank" : "banks")} at {reset:g} kg each · {(double)reset * stacks:#,##0.###} kg total";
            SpawnSummary.Text = label;
        }
        else
        {
            double totalKg = (double)GetUnitsPerRecord() * stacks;
            string formatted = totalKg >= 1000.0 ? $"{totalKg / 1000.0:0.##} t"
                : totalKg >= 1.0 ? $"{totalKg:0.##} kg"
                : $"{totalKg * 1000.0:0.#} g";
            SpawnSummary.Text = stacks == 1
                ? $"Total: {formatted}"
                : $"Total: {formatted} ({stacks} stacks)";
        }
    }

    private void ApplySelectedItemDefaultAmount()
    {
        if (_selected == null) return;
        if (_selected.Element is ElementMember em)
        {
            float defKg = em.DefaultMass;
            if (defKg <= 0 || !float.IsFinite(defKg)) { _session.ReportStatus("No positive default mass in the installed definition.", true); return; }
            if (defKg >= 1000f && Math.Abs(defKg % 1000f) < 0.01f)
            {
                SetAmountAndUnit(defKg / 1000.0, MassUnit.Tonnes);
            }
            else
            {
                SetAmountAndUnit(defKg, MassUnit.Kilograms);
            }
        }
        else
        {
            SetAmountAndUnit(1, MassUnit.Units);
        }
    }

    private void RebuildCatalog()
    {
        string? prevSelectedId = _selected?.Id;
        _allItems.Clear();
        GameCatalog cat = _session.Catalog;
        ElementCatalog elems = _session.Elements;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (ElementMember em in elems.Members
            .Where(m => m.Kind is "Solid" or "Liquid" or "Gas" && m.Name is not ("Vacuum" or "Void" or "COMPOSITION"))
            .OrderBy(m => m.Kind switch { "Solid" => 0, "Liquid" => 1, "Gas" => 2, _ => 3 })
            .ThenBy(m => cat.LabelOf(m.Name), StringComparer.OrdinalIgnoreCase))
        {
            if (!seen.Add(em.Name)) continue;
            string label = cat.LabelOf(em.Name);
            string display = label.Equals(em.Name, StringComparison.OrdinalIgnoreCase) ? em.Name : label;
            string range = ElementThermalPhysics.FormatRangeCelsius(em);
            float safeC = ElementThermalPhysics.ComputeStableTemperatureK(em) - ElementThermalPhysics.KelvinOffset;
            string sub = $"{em.Name}  •  Safe: {safeC:0.#} °C  ({range})";

            _allItems.Add(new CatalogItem
            {
                Id = em.Name,
                DisplayName = display,
                FilterGroup = em.Kind,
                Groups = _session.Items.Groups(em.Name).ToArray(),
                Facets = [.. (string.IsNullOrEmpty(em.Category) ? Array.Empty<string>() : new[] { em.Category }), "Raw materials"],
                BadgeText = em.Kind.ToUpperInvariant(),
                BadgeBrush = BadgeFor(em.Kind),
                Subtitle = sub,
                SearchBlob = $"{display} {em.Name} {em.Kind} {em.Category} {em.LowTempTransitionTarget} {em.HighTempTransitionTarget}".ToLowerInvariant(),
                Element = em,
            });
        }

        foreach (GameCatalog.PrefabInfo p in cat.Prefabs.OrderBy(x => cat.LabelOf(x.Id), StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(p.Id) || !seen.Add(p.Id)) continue;
            if (p.Id is SaveContext.OrganicModel or SaveContext.BionicModel) continue;

            string filterGroup = p.Category;
            var facets = new List<string>();
            if (p.InGroup("Ingredients")) facets.Add(p.Food?.Kcal > 0 ? "Edible ingredients" : "Non-edible ingredients");
            foreach (var recipe in p.Recipes ?? [])
                if (recipe.Station != null) facets.Add(cat.LabelOf(recipe.Station));
            facets.AddRange((p.ResourceTags ?? []).Select(t => "ONI · " + cat.ResourceCategories.GetValueOrDefault(t, t)));
            string detail = string.Join(" · ", _session.Items.Groups(p.Id));
            if (p.Material != null) detail += $" · Material {p.Material}";
            if (p.Food is { } food)
            {
                if (food.Kcal > 0) facets.Add(food.Cooked ? "Cooked" : "Uncooked");
                facets.Add(food.CanRot ? "Perishable" : "Shelf stable");
                if (food.Kcal > 0) facets.Add($"Quality {food.Quality:+0;-0;0}");
                if (p.InGroup("Ingredients")) facets.Add("Recipe input");
                string shelf = food.CanRot ? $"{food.SpoilSeconds / 600:0.#} cycles to spoil at base rate" : "Shelf stable";
                detail = $"{detail} · {food.Kcal:N0} kcal/unit · {shelf}";
                if (food.RequiredDlc.Length > 0)
                {
                    detail += $" · {string.Join(", ", food.RequiredDlc)}";
                    if (_session.Save != null && !GameCatalog.IsDlcAllowed(food.RequiredDlc, food.ForbiddenDlc, _session.ActiveDlcs))
                        detail += " (inactive in this colony)";
                }
                facets.Add(_session.Save == null || GameCatalog.IsDlcAllowed(food.RequiredDlc, food.ForbiddenDlc, _session.ActiveDlcs)
                    ? "Available" : "Inactive DLC");
            }
            if (p.Medical is { } med)
            {
                facets.Add(med.Station == null ? "Self administered" : "Doctor required");
                detail += " · " + (med.Station == null ? "Self administered" : cat.DisplayOf(med.Station)) +
                    " · " + string.Join(", ", med.Cures.Append(med.Effect).OfType<string>().Select(cat.LabelOf));
            }
            if (p.Category == "Critter") facets.Add(p.Id.EndsWith("Baby", StringComparison.Ordinal) ? "Young" : "Adult");
            if (p.InGroup("Plant Seed")) facets.Add("Seeds");
            string label = cat.LabelOf(p.Id);
            string display = label.Equals(p.Id, StringComparison.OrdinalIgnoreCase) ? p.Id : label;

            _allItems.Add(new CatalogItem
            {
                Id = p.Id,
                DisplayName = display,
                FilterGroup = filterGroup,
                Groups = _session.Items.Groups(p.Id).ToArray(),
                Facets = facets.ToArray(),
                Details = detail,
                Nutrition = p.Food,
                BadgeText = ShortBadge(p.Category),
                BadgeBrush = BadgeFor(filterGroup),
                Subtitle = p.Food is { } meal ? $"{p.Id} · {meal.Kcal:N0} kcal · {(meal.CanRot ? "Perishable" : "Shelf stable")}" : $"{p.Id} · {detail}",
                SearchBlob = $"{display} {p.Id} {p.Category} {detail} {string.Join(" ", facets)}".ToLowerInvariant(),
                Element = null,
            });
        }

        if (_session.Save != null)
        {
            foreach (string id in InventoryService.GetSpawnablePrefabs(_session.Save, elems, cat))
            {
                if (!seen.Add(id)) continue;
                if (id is SaveContext.OrganicModel or SaveContext.BionicModel) continue;

                string label = cat.LabelOf(id);
                string display = label.Equals(id, StringComparison.OrdinalIgnoreCase) ? id : label;
                _allItems.Add(new CatalogItem
                {
                    Id = id,
                    DisplayName = display,
                    FilterGroup = "Other",
                    Groups = _session.Items.Groups(id).ToArray(),
                    BadgeText = "SAVE",
                    BadgeBrush = BadgeFor("Other"),
                    Subtitle = $"{id}  •  Present in save",
                    SearchBlob = $"{display} {id} save prefab".ToLowerInvariant(),
                    Element = null,
                });
            }
        }

        if (prevSelectedId != null)
        {
            _selected = _allItems.FirstOrDefault(i => i.Id.Equals(prevSelectedId, StringComparison.OrdinalIgnoreCase));
        }
    }

    private void BuildFilters()
    {
        FilterPills.Children.Clear();
        string[] priority = ["All", "Food", "Ingredients", "Medical Supplies"];
        var categories = priority.Concat(_session.Items.Categories).Append("Other").Distinct()
            .Where(c => c == "All" || _allItems.Any(i => i.Matches(c))).ToList();
        if (!categories.Contains(_activeCategory)) _activeCategory = "All";
        AllCategories.ItemsSource = categories;
        AllCategories.SelectedItem = _activeCategory;
        foreach (string category in categories.Where(priority.Contains))
        {
            string caption = category;
            var button = new RadioButton
            {
                Content = $"{caption} ({_allItems.Count(i => i.Matches(category))})",
                Tag = category, GroupName = "SpawnerFilterCat", IsChecked = category == _activeCategory,
                Style = (Style)FindResource("CategoryButton"), ToolTip = $"Show {category}",
                Margin = new Thickness(2), FontSize = 12
            };
            button.Checked += (_, _) => AllCategories.SelectedItem = category;
            FilterPills.Children.Add(button);
        }
        SetFacets();
    }

    private void CategoryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AllCategories.SelectedItem is not string category || _activeCategory == category) return;
        _activeCategory = category;
        foreach (var button in FilterPills.Children.OfType<RadioButton>())
            button.IsChecked = Equals(button.Tag, category);
        SetFacets();
    }

    private void SetFacets()
    {
        string[] options = _allItems.Where(i => i.Matches(_activeCategory)).SelectMany(i => i.Facets)
            .Distinct().Order().Prepend("All subgroups").ToArray();
        Facet.ItemsSource = options;
        Facet.SelectedIndex = 0;
        Facet.IsEnabled = options.Length > 1;
        ApplyFilter();
    }

    private void FacetChanged(object sender, SelectionChangedEventArgs e) => ApplyFilter();

    private void ResetFilters(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        _activeCategory = "All";
        BuildFilters();
    }

    private static string ShortBadge(string category) => category switch
    {
        "Food" => "FOOD",
        "Equipment / Suit" => "SUIT",
        "Medical Supplies" => "MED",
        "Ingredients" => "PREP",
        "Critter" => "CRITTER",
        "Critter Egg" => "EGG",
        "Plant" => "PLANT",
        "Plant Seed" => "SEED",
        "Artifact" => "ARTIFACT",
        _ => "ITEM",
    };

    private static Brush BadgeFor(string group) => group switch
    {
        "Solid" => new SolidColorBrush(Color.FromRgb(108, 114, 128)),
        "Liquid" => new SolidColorBrush(Color.FromRgb(42, 118, 186)),
        "Gas" => new SolidColorBrush(Color.FromRgb(38, 146, 134)),
        "Food" => new SolidColorBrush(Color.FromRgb(64, 138, 72)),
        "Equipment / Suit" => new SolidColorBrush(Color.FromRgb(176, 128, 38)),
        "Medical Supplies" => new SolidColorBrush(Color.FromRgb(176, 68, 92)),
        "Critter" => new SolidColorBrush(Color.FromRgb(142, 92, 174)),
        "Plant" or "Plant Seed" or "Ingredients" => new SolidColorBrush(Color.FromRgb(74, 148, 96)),
        "Artifact" => new SolidColorBrush(Color.FromRgb(186, 98, 52)),
        _ => new SolidColorBrush(Color.FromRgb(90, 98, 112)),
    };

    public void Browse(string category, string? itemId = null)
    {
        if (!AllCategories.Items.Contains(category) ||
            itemId != null && !_allItems.Any(i => i.Id == itemId && i.Matches(category)))
        {
            _session.ReportStatus($"No spawnable entry for {itemId ?? category} in {category}.", isError: true);
            return;
        }
        ResetFilters(this, new RoutedEventArgs());
        AllCategories.SelectedItem = category;
        if (itemId != null) SearchBox.Text = "=" + itemId;
        SpawnBody.ScrollToTop();
    }

    private void ClearSearch(object sender, RoutedEventArgs e) => SearchBox.Clear();

    private void SearchChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void ApplyFilter()
    {
        string query = SearchBox?.Text.Trim().ToLowerInvariant() ?? "";
        bool exactId = query.StartsWith('=');
        string[] tokens = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var filtered = _allItems.Where(item =>
        {
            if (!item.Matches(_activeCategory) || (Facet?.SelectedIndex > 0 && !item.Facets.Contains((string)Facet.SelectedItem)))
            {
                return false;
            }

            if (exactId) return item.Id.Equals(query[1..], StringComparison.OrdinalIgnoreCase);
            foreach (string tok in tokens)
            {
                if (!item.SearchBlob.Contains(tok, StringComparison.Ordinal)) return false;
            }

            return true;
        }).OrderBy(i => i.DisplayName, StringComparer.CurrentCultureIgnoreCase).ThenBy(i => i.Id).ToList();

        CatalogList.ItemsSource = filtered;
        HeaderAddBasketBtn.IsEnabled = filtered.Count > 0;
        HeaderSpawnBtn.IsEnabled = StacksButton.IsEnabled = filtered.Count > 0 && _session.Save != null;
        ConfigHost.Visibility = ThermalHost.Visibility = filtered.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        CatalogCountBadge.Text = $"{filtered.Count:N0}";

        if (_selected != null && filtered.Contains(_selected))
        {
            CatalogList.SelectedItem = _selected;
        }
        else if (filtered.Count > 0) CatalogList.SelectedIndex = 0;
        else { _selected = null; RenderSelected(); }
        if (_selected != null) CatalogList.ScrollIntoView(_selected);
    }

    private void CatalogSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CatalogList.SelectedItem is CatalogItem item)
        {
            _selected = item;
            RenderSelected();
        }
    }

    private void CatalogDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_selected == null || e.ChangedButton != MouseButton.Left || e.OriginalSource is not DependencyObject hit) return;
        var row = ItemsControl.ContainerFromElement(CatalogList, hit);
        if (row is not ListBoxItem { Content: CatalogItem item } || item != _selected) return;
        for (DependencyObject? node = hit; node is Visual && node != row; node = VisualTreeHelper.GetParent(node))
            if (node is Button) return;
        SpawnSelectedNow();
    }

    private void HeaderSpawnClick(object sender, RoutedEventArgs e) => SpawnSelectedNow();

    private void HeaderAddBasketClick(object sender, RoutedEventArgs e) => AddSelectedToBasket();

    private void QuickAddBasketClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is CatalogItem item)
        {
            e.Handled = true;
            CatalogList.SelectedItem = item;
            float tempK = item.Element is ElementMember em
                ? ElementThermalPhysics.ResolveTemperatureK(em, _tempMode, (float)((_tempField?.Value ?? 21.0) + ElementThermalPhysics.KelvinOffset))
                : (_tempMode == TemperatureMode.Custom ? (float)((_tempField?.Value ?? 21.0) + ElementThermalPhysics.KelvinOffset) : ElementThermalPhysics.RoomTempK);
            float units = GetUnitsPerRecord();
            int qty = CurrentCount;

            _basket.Add(new BasketEntry
            {
                Id = item.Id,
                DisplayName = item.DisplayName,
                IsElement = item.Element != null,
                UnitsPerRecord = units,
                TempKelvin = tempK,
                Quantity = qty,
            });
            RenderBasket();
            _session.ReportStatus($"Queued {qty}× {item.DisplayName} ({FormatMassOrUnits(units, item.Element != null)} @ {tempK - ElementThermalPhysics.KelvinOffset:0.#} °C) into Spawn Basket.");
        }
    }

    private void RenderSelected()
    {
        ThermalHost.Children.Clear();

        if (_selected == null)
        {
            SelectedTitle.Text = "No matching items";
            SelectedSubtitle.Text = "Change the search or reset the category and subgroup filters.";
            SpawnSummary.Text = "";
            SelectedBadge.Visibility = Visibility.Collapsed;
            if (_stabilityBanner != null) _stabilityBanner.Visibility = Visibility.Collapsed;
            return;
        }

        CatalogItem item = _selected;
        SelectAmountMode(item.Element == null);
        SelectedTitle.Text = item.DisplayName;
        SelectedBadge.Visibility = Visibility.Visible;
        SelectedBadge.Background = item.BadgeBrush;
        SelectedBadgeText.Text = item.BadgeText;

        if (item.Element is ElementMember em)
        {
            string catText = string.IsNullOrEmpty(em.Category) ? em.Kind : $"{em.Kind} • {em.Category}";
            SelectedSubtitle.Text = $"Element: {em.Name}  •  {catText}  •  SHC: {em.SpecificHeatCapacity:0.###}  •  TC: {em.ThermalConductivity:0.###}";
            BuildThermalCard(em);
        }
        else
        {
            SelectedSubtitle.Text = $"{item.Id}  •  {item.Details ?? item.FilterGroup}";
            if (item.Nutrition is { Kcal: > 0 } meal)
            {
                var row = new WrapPanel();
                foreach (int kcal in new[] { 1000, 5000, 10000, 50000 })
                {
                    var portion = new Button { Content = $"{kcal:N0} kcal", Margin = new Thickness(0, 0, 6, 0) };
                    portion.Click += (_, _) => SetAmountAndUnit(kcal, MassUnit.Calories);
                    row.Children.Add(portion);
                }
                ThermalHost.Children.Add(new SectionCard("Calories per stack", $"Quality {meal.Quality:+0;-0;0} · {meal.Kcal:N0} kcal per unit", row));
            }
        }

        var info = _session.Catalog.Prefab(item.Id);
        if (info.Units is { } spec && (info.Equipment != null || info.Bank != null))
        {
            string line = $"{spec.KgPerUnit:g} kg/unit";
            if (info.Bank is { } bank)
            {
                line += $" · {bank.ChargeJ / 1000:g} kJ per object";
                if (bank.LifetimeSeconds is float seconds) line += $" · {seconds:N0} s lifetime · {bank.SelfChargeW:g} W self-charge";
            }
            SelectedSubtitle.Text = $"{item.Id} · {line}";
        }
        foreach (var recipe in info.Recipes ?? [])
        {
            var rows = new StackPanel();
            foreach (var slot in recipe.Inputs)
            {
                var choices = new WrapPanel();
                if (slot.Choices.Length == 0) choices.Children.Add(new TextBlock { Text = "Unresolved recipe input" });
                foreach (string id in slot.Choices)
                {
                    if (choices.Children.Count > 0) choices.Children.Add(new TextBlock { Text = "or ", VerticalAlignment = VerticalAlignment.Center });
                    string unit = _session.Elements.TryGet(id, out _) ? "kg" : "units";
                    choices.Children.Add(Link(id, slot.Amount.HasValue ? $"{slot.Amount:0.###} {unit} " : ""));
                }
                rows.Children.Add(choices);
            }
            ThermalHost.Children.Add(new SectionCard(recipe.Station == null ? "Recipe inputs" : _session.Catalog.LabelOf(recipe.Station),
                recipe.Yield.HasValue ? $"Inputs per batch · {recipe.Yield:0.###} output" : "Inputs per batch", rows));
        }
        if (info.UsedIn is { Length: > 0 } products)
        {
            var links = new WrapPanel();
            foreach (string id in products) links.Children.Add(Link(id, ""));
            ThermalHost.Children.Add(new SectionCard("Used to make", null, links));
        }

        Button Link(string id, string prefix)
        {
            var target = _allItems.FirstOrDefault(i => i.Id == id);
            var button = new Button { Content = prefix + _session.Catalog.LabelOf(id), IsEnabled = target != null,
                ToolTip = id, Margin = new Thickness(0, 0, 6, 5) };
            button.Click += (_, _) => Browse("All", id);
            return button;
        }

        // Only recalculate temperature when user is in an automatic temp mode.
        if (_tempMode == TemperatureMode.Custom)
        {
            UpdateStabilityBanner();
        }
        else
        {
            ApplyTempModeToSelected();
        }

        UpdateTotalSummary();
    }

    private void BuildThermalCard(ElementMember em)
    {
        var grid = new Grid();
        for (int c = 0; c < 4; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        void AddStat(int col, string title, string value, string sub)
        {
            var box = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(col == 0 ? 0 : 8, 0, 0, 0),
            };
            box.SetResourceReference(Border.BackgroundProperty, "App.Inset");
            box.SetResourceReference(Border.BorderBrushProperty, "App.Line");

            var sp = new StackPanel();
            var t = new TextBlock { Text = title, FontSize = 10, FontWeight = FontWeights.Bold };
            t.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            sp.Children.Add(t);
            sp.Children.Add(new TextBlock { Text = value, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 1) });
            var s = new TextBlock { Text = sub, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
            s.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            sp.Children.Add(s);
            box.Child = sp;

            Grid.SetColumn(box, col);
            grid.Children.Add(box);
        }

        bool hasLow = em.LowTemp > 0.5f;
        bool hasHigh = em.HighTemp is > 0.5f and < 9999f;
        (float safeMin, float safeMax) = ElementThermalPhysics.GetSafeWindowK(em);
        float autoC = ElementThermalPhysics.ComputeStableTemperatureK(em) - ElementThermalPhysics.KelvinOffset;

        string lowLabel = em.Kind == "Gas" ? "CONDENSES BELOW" : "FREEZES BELOW";
        string lowVal = hasLow ? $"{em.LowTemp - ElementThermalPhysics.KelvinOffset:0.#} °C" : "None";
        string lowSub = hasLow ? $"→ {(string.IsNullOrEmpty(em.LowTempTransitionTarget) ? "Lower state" : em.LowTempTransitionTarget)}" : "No lower phase";

        string highLabel = em.Kind == "Solid" ? "MELTS ABOVE" : "BOILS ABOVE";
        string highVal = hasHigh ? $"{em.HighTemp - ElementThermalPhysics.KelvinOffset:0.#} °C" : "None";
        string highSub = hasHigh ? $"→ {(string.IsNullOrEmpty(em.HighTempTransitionTarget) ? "Higher state" : em.HighTempTransitionTarget)}" : "No upper phase";

        string safeWindowVal = (hasLow, hasHigh) switch
        {
            (true, true) => $"{safeMin - ElementThermalPhysics.KelvinOffset:0.#} .. {safeMax - ElementThermalPhysics.KelvinOffset:0.#} °C",
            (true, false) => $"≥ {safeMin - ElementThermalPhysics.KelvinOffset:0.#} °C",
            (false, true) => $"≤ {safeMax - ElementThermalPhysics.KelvinOffset:0.#} °C",
            _ => "All temps",
        };

        AddStat(0, lowLabel, lowVal, lowSub);
        AddStat(1, "SAFE SPAWN BAND", safeWindowVal, $"Auto Stable: {autoC:0.#} °C");
        AddStat(2, highLabel, highVal, highSub);
        AddStat(3, "ONI YAML DEFAULT", $"{em.DefaultTemperature - ElementThermalPhysics.KelvinOffset:0.#} °C", $"YAML mass: {em.DefaultMass:0.##} kg");

        ThermalHost.Children.Add(new SectionCard(
            "Phase Transitions & Thermal Properties",
            "Read directly from your ONI install's element YAML files.",
            grid));
    }

    private void ApplyTempModeToSelected()
    {
        if (_tempField == null) return;
        _updatingTemp = true;
        if (_selected?.Element is ElementMember em)
        {
            float targetK = ElementThermalPhysics.ResolveTemperatureK(em, _tempMode, (float)(_tempField.Value + ElementThermalPhysics.KelvinOffset));
            _tempField.Value = Math.Round(targetK - ElementThermalPhysics.KelvinOffset, 1);
        }
        else if (_tempMode != TemperatureMode.Custom)
        {
            _tempField.Value = 21.0;
        }

        _updatingTemp = false;
        UpdateStabilityBanner();
    }

    private void UpdateStabilityBanner()
    {
        if (_stabilityBanner == null || _stabilityText == null || _snapSafeBtn == null || _tempField == null) return;

        if (_selected?.Element is not ElementMember em)
        {
            _stabilityBanner.Visibility = Visibility.Collapsed;
            return;
        }

        float tempK = (float)(_tempField.Value + ElementThermalPhysics.KelvinOffset);
        PhaseStabilityReport report = ElementThermalPhysics.Evaluate(em, tempK);
        _stabilityBanner.Visibility = Visibility.Visible;
        _stabilityText.Text = report.Summary;

        switch (report.Status)
        {
            case PhaseStability.Stable:
                _stabilityBanner.Background = new SolidColorBrush(Color.FromArgb(40, 46, 160, 67));
                _stabilityBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(46, 160, 67));
                _snapSafeBtn.Visibility = Visibility.Collapsed;
                break;
            case PhaseStability.NearTransition:
                _stabilityBanner.Background = new SolidColorBrush(Color.FromArgb(48, 210, 153, 34));
                _stabilityBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(210, 153, 34));
                _snapSafeBtn.Content = $"Snap to Safe ({report.SafeSuggestedK - ElementThermalPhysics.KelvinOffset:0.#} °C)";
                _snapSafeBtn.Visibility = Visibility.Visible;
                break;
            default:
                _stabilityBanner.Background = new SolidColorBrush(Color.FromArgb(56, 218, 54, 51));
                _stabilityBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(218, 54, 51));
                _snapSafeBtn.Content = $"Snap to Safe ({report.SafeSuggestedK - ElementThermalPhysics.KelvinOffset:0.#} °C)";
                _snapSafeBtn.Visibility = Visibility.Visible;
                break;
        }
    }

    private void RefreshDestinationsOnly() => UpdateDestinationControls();

    private void UpdateDestinationControls()
    {
        if (_destEntityPicker == null || _destCoordPanel == null || _destHint == null || _destXField == null || _destYField == null) return;

        ColonySave? save = _session.Save;
        int prevId = _selectedDestInstanceId;
        _destEntityMap.Clear();

        if (save == null)
        {
            _destEntityPicker.Visibility = Visibility.Collapsed;
            _destCoordPanel.Visibility = Visibility.Collapsed;
            SpawnTarget.Text = _destHint.Text = "Open a save file to choose a spawn destination.";
            return;
        }

        (int podX, int podY) = GetPrintingPodCoords(save);

        switch (_targetKind)
        {
            case SpawnTargetKind.PrintingPod:
                _destEntityPicker.Visibility = Visibility.Collapsed;
                _destCoordPanel.Visibility = Visibility.Collapsed;
                _destHint.Text = PodLocation(save);
                break;

            case SpawnTargetKind.DuplicantFeet:
            case SpawnTargetKind.DuplicantPockets:
                _destEntityPicker.Visibility = Visibility.Visible;
                _destCoordPanel.Visibility = Visibility.Collapsed;
                var dupeOpts = new List<PickOption>();
                string? preservedKey = null;
                foreach (GameObjectRecord d in DuplicantService.GetDuplicants(save))
                {
                    int instId = SaveContext.GetInstanceId(d);
                    string key = $"dupe:{instId}";
                    string name = DuplicantService.GetName(d);
                    int pockets = InventoryService.GetPocketItems(save, d).Count;
                    string cat = _targetKind == SpawnTargetKind.DuplicantPockets
                        ? $"{pockets} in pockets"
                        : $"{d.X:0}, {d.Y:0}";
                    _destEntityMap[key] = (instId, d);
                    dupeOpts.Add(new PickOption(name, cat, key));
                    if (instId == prevId && prevId > 0) preservedKey = key;
                }

                string? chosenDupeKey = preservedKey ?? dupeOpts.FirstOrDefault()?.Value;
                if (chosenDupeKey != null && _destEntityMap.TryGetValue(chosenDupeKey, out var chosenDupe))
                {
                    _selectedDestInstanceId = chosenDupe.InstanceId;
                }

                _destEntityPicker.SetOptions(dupeOpts, chosenDupeKey);
                _destHint.Text = _targetKind == SpawnTargetKind.DuplicantPockets
                    ? "Places items directly inside the selected Duplicant's pockets (selection stays pinned after spawning)."
                    : "Drops items on the ground at the selected Duplicant's feet (selection stays pinned after spawning).";
                break;

            case SpawnTargetKind.StorageContainer:
                _destEntityPicker.Visibility = Visibility.Visible;
                _destCoordPanel.Visibility = Visibility.Collapsed;
                List<StorageContainerInfo> containers = InventoryService.GetStorageContainers(save, _session.Catalog);
                var contOpts = new List<PickOption>();
                string? preservedContKey = null;
                foreach (StorageContainerInfo c in containers)
                {
                    int instId = SaveContext.GetInstanceId(c.Object);
                    string key = $"cont:{instId}";
                    _destEntityMap[key] = (instId, c);
                    contOpts.Add(new PickOption(c.DisplayName, $"{c.ItemCount} items • {c.X:0},{c.Y:0}", key));
                    if (instId == prevId && prevId > 0) preservedContKey = key;
                }

                string? chosenContKey = preservedContKey ?? contOpts.FirstOrDefault()?.Value;
                if (chosenContKey != null && _destEntityMap.TryGetValue(chosenContKey, out var chosenCont))
                {
                    _selectedDestInstanceId = chosenCont.InstanceId;
                }

                _destEntityPicker.SetOptions(contOpts, chosenContKey);
                _destHint.Text = containers.Count > 0
                    ? $"Found {containers.Count} storage buildings in this colony (selection stays pinned after spawning)."
                    : "No built storage containers (Ration Box, Storage Bin, Refrigerator, etc.) found in this save yet.";
                break;

            case SpawnTargetKind.CustomCoords:
                _destEntityPicker.Visibility = Visibility.Collapsed;
                _destCoordPanel.Visibility = Visibility.Visible;
                if (!_hasUserEditedCoords)
                {
                    _destXField.Value = podX;
                    _destYField.Value = podY;
                }

                _destHint.Text = "Drops items at exact world coordinates. Click Pick on Map or Locate on Map.";
                break;
        }
        UpdateSpawnTarget();
    }

    private void UpdateSpawnTarget()
    {
        if (_session.Save is not { } save) return;
        var target = _destEntityMap.GetValueOrDefault(_destEntityPicker?.SelectedValueId ?? "").Target;
        SpawnTarget.Text = _targetKind switch
        {
            SpawnTargetKind.PrintingPod => PodLocation(save),
            SpawnTargetKind.CustomCoords => $"World tile ({_destXField?.IntValue}, {_destYField?.IntValue})",
            SpawnTargetKind.StorageContainer when target is StorageContainerInfo box => $"{box.DisplayName} ({box.X:0}, {box.Y:0})",
            SpawnTargetKind.DuplicantPockets when target is GameObjectRecord d => $"{DuplicantService.GetName(d)} · pockets",
            SpawnTargetKind.DuplicantFeet when target is GameObjectRecord d => $"{DuplicantService.GetName(d)} · feet ({Math.Floor(d.X)}, {Math.Floor(d.Y)})",
            _ => "Choose a destination"
        };
    }

    private string PodLocation(ColonySave save)
    {
        var (x, y) = GetPrintingPodCoords(save);
        string where = save.Body.Groups.Any(g => g.Name == "Headquarters" && g.Objects.Any()) ? "Printing Pod"
            : _session.World != null ? "No Printing Pod · world center" : "No Printing Pod or world · fallback tile";
        return $"{where} ({x}, {y})";
    }

    private (int X, int Y) GetPrintingPodCoords(ColonySave save)
    {
        GameObjectRecord? hq = save.Body.Groups.FirstOrDefault(g => g.Name == "Headquarters")?.Objects.FirstOrDefault();
        if (hq != null) return ((int)Math.Floor(hq.X), (int)Math.Floor(hq.Y));

        if (_session.World != null)
        {
            return (ColonyWorlds.WorldOriginX(_session.World) + _session.World.Width / 2,
                    ColonyWorlds.WorldOriginY(_session.World) + _session.World.Height / 2);
        }

        return (128, 150);
    }

    private void SpawnSelectedNow()
    {
        if (_session.Save == null)
        {
            _session.ReportStatus("Open a save file first.", isError: true);
            return;
        }

        if (_selected == null || _amountField == null || _tempField == null || _qtyField == null)
        {
            _session.ReportStatus("Select an item or material from the catalog.", isError: true);
            return;
        }

        var entry = new BasketEntry
        {
            Id = _selected.Id,
            DisplayName = _selected.DisplayName,
            IsElement = _selected.Element != null,
            UnitsPerRecord = GetUnitsPerRecord(),
            TempKelvin = (float)(_tempField.Value + ElementThermalPhysics.KelvinOffset),
            Quantity = CurrentCount,
        };

        if (ExecuteSpawnBatch([entry], out string summary))
        {
            _session.NotifyMutated(summary);
            RenderLog();
        }
    }

    private void AddSelectedToBasket()
    {
        if (_selected == null || _amountField == null || _tempField == null || _qtyField == null)
        {
            _session.ReportStatus("Select an item or material first.", isError: true);
            return;
        }

        float units = GetUnitsPerRecord();
        int qty = CurrentCount;
        _basket.Add(new BasketEntry
        {
            Id = _selected.Id,
            DisplayName = _selected.DisplayName,
            IsElement = _selected.Element != null,
            UnitsPerRecord = units,
            TempKelvin = (float)(_tempField.Value + ElementThermalPhysics.KelvinOffset),
            Quantity = qty,
        });
        RenderBasket();
        _session.ReportStatus($"Added {qty}× {_selected.DisplayName} ({FormatMassOrUnits(units, _selected.Element != null)} @ {_tempField.Value:0.#} °C) to Spawn Basket.");
    }

    private void LoadKitIntoBasket(QuickKit kit)
    {
        int added = 0;
        foreach ((string id, float units, int qty) in kit.Items)
        {
            bool isElem = _session.Elements.TryGet(id, out ElementMember em);
            float tempK = isElem
                ? ElementThermalPhysics.ComputeStableTemperatureK(em)
                : ElementThermalPhysics.RoomTempK;
            string display = _session.Catalog.LabelOf(id);
            _basket.Add(new BasketEntry
            {
                Id = id,
                DisplayName = display,
                IsElement = isElem,
                UnitsPerRecord = units,
                TempKelvin = tempK,
                Quantity = qty,
            });
            added++;
        }

        RenderBasket();
        _session.ReportStatus($"Queued '{kit.Name}' ({added} items, editable inline) into the Spawn Basket.");
    }

    private void SpawnEntireBasket()
    {
        if (_session.Save == null)
        {
            _session.ReportStatus("Open a save file first.", isError: true);
            return;
        }

        if (_basket.Count == 0) return;

        if (ExecuteSpawnBatch(_basket, out string summary))
        {
            _basket.Clear();
            RenderBasket();
            _session.NotifyMutated(summary);
            RenderLog();
        }
    }

    private bool ExecuteSpawnBatch(IReadOnlyList<BasketEntry> entries, out string summary)
    {
        summary = "";
        ColonySave? save = _session.Save;
        if (save == null) return false;

        var inactive = entries.Where(entry =>
        {
            var food = _session.Catalog.Prefab(entry.Id).Food;
            return !GameCatalog.IsDlcAllowed(food?.RequiredDlc, food?.ForbiddenDlc, _session.ActiveDlcs);
        }).Select(e => e.DisplayName).Distinct().ToList();
        if (inactive.Count > 0 && MessageBox.Show($"Inactive DLC for {string.Join(", ", inactive)}. ONI may discard these items or fail to load. Spawn anyway?",
            "DLC mismatch", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return false;
        int totalSpawned = 0;
        int logX = 0, logY = 0;
        string destLabel;
        Func<string, float, float, int, bool> place;

        switch (_targetKind)
        {
            case SpawnTargetKind.PrintingPod:
                (logX, logY) = GetPrintingPodCoords(save);
                destLabel = PodLocation(save);
                place = (id, amount, temp, count) => InventoryService.SpawnToWorld(save, _session.Elements, id, amount, temp, logX + 0.5f, logY, count);

                break;

            case SpawnTargetKind.DuplicantFeet:
                if (_destEntityPicker == null || !_destEntityMap.TryGetValue(_destEntityPicker.SelectedValueId, out var feetEntry) || feetEntry.Target is not GameObjectRecord feetDupe)
                {
                    _session.ReportStatus("Select a Duplicant target first.", isError: true);
                    return false;
                }

                logX = (int)Math.Floor(feetDupe.X);
                logY = (int)Math.Floor(feetDupe.Y);
                destLabel = $"{DuplicantService.GetName(feetDupe)}'s feet ({logX}, {logY})";
                place = (id, amount, temp, count) => InventoryService.SpawnToWorld(save, _session.Elements, id, amount, temp, feetDupe.X, feetDupe.Y, count);

                break;

            case SpawnTargetKind.DuplicantPockets:
                if (_destEntityPicker == null || !_destEntityMap.TryGetValue(_destEntityPicker.SelectedValueId, out var pocketEntry) || pocketEntry.Target is not GameObjectRecord pocketDupe)
                {
                    _session.ReportStatus("Select a Duplicant target first.", isError: true);
                    return false;
                }

                logX = (int)Math.Floor(pocketDupe.X);
                logY = (int)Math.Floor(pocketDupe.Y);
                destLabel = $"{DuplicantService.GetName(pocketDupe)}'s pockets";
                place = (id, amount, temp, count) => InventoryService.SpawnToPockets(save, _session.Elements, pocketDupe, id, amount, temp, count);

                break;

            case SpawnTargetKind.StorageContainer:
                if (_destEntityPicker == null || !_destEntityMap.TryGetValue(_destEntityPicker.SelectedValueId, out var contEntry) || contEntry.Target is not StorageContainerInfo cont)
                {
                    _session.ReportStatus("No storage container selected.", isError: true);
                    return false;
                }

                logX = (int)Math.Floor(cont.X);
                logY = (int)Math.Floor(cont.Y);
                destLabel = $"{cont.DisplayName} ({logX}, {logY})";
                place = (id, amount, temp, count) => InventoryService.SpawnToStorage(save, _session.Elements, cont.Object, id, amount, temp, count);

                break;

            default:
                logX = _destXField?.IntValue ?? 128;
                logY = _destYField?.IntValue ?? 150;
                destLabel = $"({logX}, {logY})";
                place = (id, amount, temp, count) => InventoryService.SpawnToWorld(save, _session.Elements, id, amount, temp, logX + 0.5f, logY, count);

                break;
        }

        try
        {
            foreach (var entry in entries)
            {
                if (place(entry.Id, entry.UnitsPerRecord, entry.TempKelvin, entry.Quantity)) totalSpawned += entry.Quantity;
            }
        }
        catch (Exception ex)
        {
            if (totalSpawned > 0) _session.NotifyMutated();
            _session.ReportStatus($"Placed {totalSpawned} objects. {ex.GetBaseException().Message}", true);
            return false;
        }
        if (totalSpawned != entries.Sum(x => x.Quantity))
        {
            summary = $"Placed {totalSpawned} of {entries.Sum(x => x.Quantity)} objects. Check the destination storage and prefab types.";
            if (totalSpawned > 0) _session.NotifyMutated();
            _session.ReportStatus(summary, isError: true);
            return false;
        }
        string detail = entries.Count == 1
            ? $"{entries[0].Quantity}× {entries[0].DisplayName} ({FormatMassOrUnits(entries[0].UnitsPerRecord, entries[0].IsElement)} @ {entries[0].TempKelvin - ElementThermalPhysics.KelvinOffset:0.#} °C)"
            : $"{totalSpawned} objects ({entries.Count} types)";
        summary = $"Spawned {detail} → {destLabel}.";
        _log.Insert(0, new SpawnLogEntry(DateTime.Now.ToString("HH:mm:ss"), summary, logX, logY));
        if (_log.Count > 30) _log.RemoveRange(30, _log.Count - 30);
        return true;
    }

    private void UpdateBasketSummary()
    {
        if (_spawnBasketBtn == null) return;
        int objects = _basket.Sum(b => b.Quantity);
        _spawnBasketBtn.Content = $"Spawn entire basket ({objects:N0})";
        BasketButton.Content = $"Basket ({objects:N0})";
        BasketButton.ToolTip = $"{_basket.Count} entries · {objects:N0} objects";
        _spawnBasketBtn.IsEnabled = objects > 0;
    }

    private void RenderBasket()
    {
        if (_basketListPanel == null || _spawnBasketBtn == null) return;
        _basketListPanel.Children.Clear();
        UpdateBasketSummary();

        if (_basket.Count == 0)
        {
            var empty = new TextBlock { Text = "Basket is empty. Click '+' on any catalog row, '+ Add to Basket', or a Quick Kit above.", FontSize = 12 };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            _basketListPanel.Children.Add(empty);
            return;
        }

        for (int i = 0; i < _basket.Count; i++)
        {
            int idx = i;
            BasketEntry b = _basket[i];
            var row = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(0, 0, 0, 5),
            };
            row.SetResourceReference(Border.BackgroundProperty, "App.Inset");
            row.SetResourceReference(Border.BorderBrushProperty, "App.Line");

            var dock = new DockPanel();
            var right = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

            var mField = new NumericField(b.UnitsPerRecord, 0.001, 10_000_000, true, null, b.IsElement ? "kg" : "u", 70) { Margin = new Thickness(0, 0, 10, 0) };
            mField.ValueChanged += v => b.UnitsPerRecord = (float)v;
            mField.ValueCommitted += v => b.UnitsPerRecord = (float)v;

            var qField = new NumericField(b.Quantity, 1, 100_000, false, "Objects", null, 60) { Margin = new Thickness(0, 0, 10, 0) };
            qField.ValueChanged += v => { b.Quantity = Math.Max(1, (int)Math.Round(v)); UpdateBasketSummary(); };
            qField.ValueCommitted += v => { b.Quantity = Math.Max(1, (int)Math.Round(v)); UpdateBasketSummary(); };

            var tField = new NumericField(Math.Round(b.TempKelvin - ElementThermalPhysics.KelvinOffset, 1), -273.15, 9726.85, true, null, "°C", 62) { Margin = new Thickness(0, 0, 10, 0) };
            tField.ValueChanged += v => b.TempKelvin = (float)(v + ElementThermalPhysics.KelvinOffset);
            tField.ValueCommitted += v => b.TempKelvin = (float)(v + ElementThermalPhysics.KelvinOffset);

            var rmBtn = new Button { Content = "✕", Padding = new Thickness(7, 1, 7, 1), FontSize = 11, ToolTip = "Remove from basket" };
            rmBtn.Click += (_, _) => { _basket.RemoveAt(idx); RenderBasket(); };

            right.Children.Add(mField);
            right.Children.Add(qField);
            right.Children.Add(tField);
            right.Children.Add(rmBtn);
            DockPanel.SetDock(right, Dock.Bottom);
            dock.Children.Add(right);

            var nameTxt = new TextBlock { Text = b.DisplayName, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            dock.Children.Add(nameTxt);
            row.Child = dock;
            _basketListPanel.Children.Add(row);
        }
    }

    private void RenderLog()
    {
        if (_logListPanel == null) return;
        _logListPanel.Children.Clear();
        if (_log.Count == 0)
        {
            var empty = new TextBlock { Text = "No items spawned yet in this session.", FontSize = 12 };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            _logListPanel.Children.Add(empty);
            return;
        }

        foreach (SpawnLogEntry entry in _log)
        {
            SpawnLogEntry captured = entry;
            var dock = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var locBtn = new Button { Content = "Map", Padding = new Thickness(7, 1, 7, 1), FontSize = 11, Margin = new Thickness(8, 0, 0, 0) };
            locBtn.Click += (_, _) => _session.JumpToMap(captured.WorldX, captured.WorldY);
            DockPanel.SetDock(locBtn, Dock.Right);
            dock.Children.Add(locBtn);

            var txt = new TextBlock { Text = $"[{entry.Time}]  {entry.Summary}", FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            dock.Children.Add(txt);
            _logListPanel.Children.Add(dock);
        }
    }

    private static string FormatMassOrUnits(float units, bool isElement)
    {
        if (!isElement) return $"{units:G7} {(units == 1 ? "unit" : "units")}";
        if (units >= 1000f) return $"{units / 1000f:0.##} t";
        if (units >= 1f) return $"{units:0.##} kg";
        return $"{units * 1000f:0.#} g";
    }
}

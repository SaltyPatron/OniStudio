using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;
using OniSave.Studio;
using OniStudio.Controls;

namespace OniStudio.Views;

public partial class DuplicantsWorkspace : UserControl
{
    private readonly StudioSession _session;
    private GameObjectRecord? _selected;
    private bool _filling;

    public DuplicantsWorkspace(StudioSession session)
    {
        InitializeComponent();
        _session = session;
        _session.SaveChanged += Refresh;
    }

    private int SelectedSpawnQty()
    {
        if (SpawnQtyBox?.SelectedItem is ComboBoxItem item && int.TryParse(item.Content?.ToString(), out int n))
        {
            return Math.Clamp(n, 1, 50);
        }

        return 1;
    }

    public void SelectDuplicant(GameObjectRecord obj)
    {
        _selected = obj;
        Refresh();
        if (RosterList.SelectedItem != null) RosterList.ScrollIntoView(RosterList.SelectedItem);
    }

    public void Refresh()
    {
        RosterList.Items.Clear();
        if (_session.Save == null)
        {
            RosterCountBadge.Text = "0";
            RosterCount.Text = "Open a save file.";
            _selected = null;
            RenderSelected();
            return;
        }

        ColonySave save = _session.Save;
        GameCatalog catalog = _session.Catalog;
        IReadOnlyList<GameObjectRecord> dupes = DuplicantService.GetDuplicants(save);
        int bionics = dupes.Count(d => SaveContext.IsBionic(save, d));
        int organics = dupes.Count - bionics;
        RosterCountBadge.Text = dupes.Count.ToString();
        RosterCount.Text = bionics > 0
            ? $"{organics} Organic  •  {bionics} Bionic"
            : $"{dupes.Count} Duplicants in colony";

        _filling = true;
        int selectIdx = 0;
        for (int i = 0; i < dupes.Count; i++)
        {
            GameObjectRecord d = dupes[i];
            if (ReferenceEquals(d, _selected)) selectIdx = i;

            string model = SaveContext.GetDuplicantModel(save, d);
            bool isBionic = model == SaveContext.BionicModel;
            string name = DuplicantService.GetName(d);
            var valid = catalog.GetSkillsFor(model, _session.ActiveDlcs);
            var owned = DuplicantService.GetMasteredSkills(d);
            int mastered = valid.Count(s => owned.Contains(s.Id));
            int validTotal = valid.Count;
            List<DuplicantAttrRow> attrs = DuplicantService.GetAttributeLevels(d, catalog);
            int maxAttr = attrs.Count > 0 ? attrs.Max(a => a.Level) : 0;

            var row = new DockPanel();
            var numBlock = new TextBlock { Text = $"#{i + 1}", FontSize = 11, Width = 26, VerticalAlignment = VerticalAlignment.Center };
            numBlock.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            DockPanel.SetDock(numBlock, Dock.Left);
            row.Children.Add(numBlock);

            var info = new StackPanel();
            var topLine = new StackPanel { Orientation = Orientation.Horizontal };
            topLine.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            if (isBionic)
            {
                topLine.Children.Add(new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(42, 108, 152)),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(4, 0, 4, 0),
                    Margin = new Thickness(6, 0, 0, 0),
                    Child = new TextBlock { Text = "BIONIC", FontSize = 9, FontWeight = FontWeights.Bold, Foreground = Brushes.White },
                });
            }

            info.Children.Add(topLine);
            var sub = new TextBlock
            {
                Text = $"{DuplicantService.GetPersonality(d, catalog)}  •  {mastered}/{validTotal} skills  •  max stat {maxAttr}",
                FontSize = 11,
            };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            info.Children.Add(sub);
            row.Children.Add(info);

            RosterList.Items.Add(new ListBoxItem { Content = row, Tag = d });
        }

        if (RosterList.Items.Count > 0)
        {
            RosterList.SelectedIndex = selectIdx;
            _selected = (RosterList.SelectedItem as ListBoxItem)?.Tag as GameObjectRecord;
        }
        else
        {
            _selected = null;
        }

        _filling = false;
        RenderSelected();
    }

    private void RosterSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling) return;
        _selected = (RosterList.SelectedItem as ListBoxItem)?.Tag as GameObjectRecord;
        RenderSelected();
    }

    private void RenderSelected()
    {
        DupeQuickActions.Children.Clear();
        ProfilePanel.Children.Clear();
        SuperPanel.Children.Clear();
        StatsPanel.Children.Clear();
        SkillsPanel.Children.Clear();
        TraitsPanel.Children.Clear();
        PocketsPanel.Children.Clear();

        if (_session.Save == null || _selected == null)
        {
            SelectedName.Text = "No Duplicant Selected";
            SelectedSubtitle.Text = "Choose a Duplicant from the roster on the left.";
            ModelBadge.Visibility = Visibility.Collapsed;
            return;
        }

        ColonySave save = _session.Save;
        GameObjectRecord dupe = _selected;
        GameCatalog catalog = _session.Catalog;
        string model = SaveContext.GetDuplicantModel(save, dupe);
        bool isBionic = model == SaveContext.BionicModel;
        string name = DuplicantService.GetName(dupe);
        string personality = DuplicantService.GetPersonality(dupe, catalog);

        List<DuplicantAttrRow> attrs = DuplicantService.GetAttributeLevels(dupe, catalog);
        IReadOnlyList<GameCatalog.SkillInfo> validSkills = catalog.GetSkillsFor(model, _session.ActiveDlcs);
        HashSet<string> mastered = DuplicantService.GetMasteredSkills(dupe);
        List<string> traits = DuplicantService.GetTraits(dupe);
        List<StoredItem> pockets = InventoryService.GetPocketItems(save, dupe);

        // Live counters right on sub-tab headers!
        TabStats.Header = $"Vitals ({attrs.Count})";
        int validOwned = validSkills.Count(s => mastered.Contains(s.Id));
        TabSkills.Header = $"Skills ({validOwned}/{validSkills.Count})";
        TabTraits.Header = $"Traits ({traits.Count})";
        TabPockets.Header = "Gear & pockets";

        SelectedName.Text = name;
        SelectedSubtitle.Text = $"Personality: {personality}  •  Pos ({dupe.X:0.#}, {dupe.Y:0.#})  •  Skills: {validOwned}/{validSkills.Count}  •  Traits: {traits.Count}  •  Pockets: {pockets.Count}";
        ModelBadge.Visibility = Visibility.Visible;
        ModelBadge.Background = new SolidColorBrush(isBionic ? Color.FromRgb(42, 108, 152) : Color.FromRgb(56, 122, 84));
        ModelBadgeText.Text = isBionic ? "BIONIC" : "ORGANIC";

        BuildQuickActions(save, dupe, catalog);
        BuildProfileTab(save, dupe, catalog, model);
        BuildSuperTab(save, dupe, catalog, isBionic);
        BuildStatsTab(save, dupe, catalog, attrs);
        BuildSkillsTab(save, dupe, catalog, model, validSkills, mastered);
        BuildModifiers(save, dupe, catalog);
        BuildTraitsTab(save, dupe, catalog, traits);
        BuildPocketsTab(save, dupe, pockets);
    }

    private void BuildQuickActions(ColonySave save, GameObjectRecord dupe, GameCatalog catalog)
    {
        void AddBtn(string text, Action action, string? styleKey = null, string? tip = null)
        {
            var btn = new Button { Content = text, Margin = new Thickness(6, 0, 0, 0), ToolTip = tip };
            if (styleKey != null) btn.Style = (Style)FindResource(styleKey);
            btn.Click += (_, _) => action();
            DupeQuickActions.Children.Add(btn);
        }

        AddBtn("Configure Super", () => SubTabs.SelectedItem = TabSuper, "AccentButton");

        AddBtn("Survival settings", () =>
        {
            DuplicantService.ApplySurvivalSettings(save, dupe);
            _session.NotifyMutated("Healed vitals and enabled incapacitation. Organic duplicants also get the experimental recovery tag.");
            RenderSelected();
        });

        AddBtn("Heal", () =>
        {
            DuplicantService.HealAndDestress(save, dupe);
            _session.NotifyMutated("Healed vitals, cleared sicknesses & stress.");
            RenderSelected();
        });

        AddBtn("Raw Inspector", () => _session.InspectRaw(dupe));

        if (DuplicantService.GetDuplicants(save).Count > 1)
        {
            AddBtn("Delete", () =>
            {
                if (MessageBox.Show($"Delete '{DuplicantService.GetName(dupe)}'?", "Confirm Delete", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                DuplicantService.DeleteDuplicant(save, dupe);
                _selected = null;
                _session.NotifyMutated("Deleted Duplicant.");
                Refresh();
            }, "DangerButton");
        }
    }

    private void BuildProfileTab(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, string model)
    {
        static Grid CreateFormGrid()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            return g;
        }

        static void AddRow(Grid g, ref int idx, string label, UIElement editor, string? tooltip = null)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var lbl = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 12, 6), ToolTip = tooltip };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            Grid.SetRow(lbl, idx);
            Grid.SetColumn(lbl, 0);
            g.Children.Add(lbl);

            if (editor is FrameworkElement fe)
            {
                fe.Margin = new Thickness(0, 4, 0, 4);
                if (tooltip != null && fe.ToolTip == null) fe.ToolTip = tooltip;
            }

            Grid.SetRow(editor, idx);
            Grid.SetColumn(editor, 1);
            g.Children.Add(editor);
            idx++;
        }

        // 1. Identity & Position + Live KAnim Portrait Preview
        var portraitImg = new Image
        {
            Width = 112,
            Height = 154,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(0, 0, 18, 0),
            VerticalAlignment = VerticalAlignment.Top,
        };
        void UpdatePortrait()
        {
            int head = DuplicantService.GetAccessorySlot(dupe, "headshape");
            int eyes = DuplicantService.GetAccessorySlot(dupe, "eyes");
            int mouth = DuplicantService.GetAccessorySlot(dupe, "mouth");
            int hair = DuplicantService.GetAccessorySlot(dupe, "hair");
            string hat = DuplicantService.GetHat(dupe);
            portraitImg.Source = Rendering.GameAssetAtlas.Current.RenderDuplicantPortrait(head, eyes, mouth, hair, hat,
                DuplicantService.GetAccessorySlot(dupe, "body"), DuplicantService.GetAccessorySlot(dupe, "skin"),
                DuplicantService.GetOutfit(dupe, catalog, "Clothing"));
            portraitImg.Visibility = portraitImg.Source != null ? Visibility.Visible : Visibility.Collapsed;
        }

        Grid idGrid = CreateFormGrid();
        int rowIdx = 0;

        var nameBox = new TextBox { Text = DuplicantService.GetName(dupe), Width = 280, HorizontalAlignment = HorizontalAlignment.Left };
        nameBox.LostFocus += (_, _) =>
        {
            if (nameBox.Text.Trim() != DuplicantService.GetName(dupe))
            {
                DuplicantService.SetName(dupe, nameBox.Text);
                _session.NotifyMutated($"Renamed Duplicant to '{nameBox.Text.Trim()}'.");
                Refresh();
            }
        };
        AddRow(idGrid, ref rowIdx, "Name", nameBox);

        var genderPicker = new SearchablePicker(180) { HorizontalAlignment = HorizontalAlignment.Left };
        genderPicker.SetOptions([new PickOption("MALE", "", "MALE"), new PickOption("FEMALE", "", "FEMALE"), new PickOption("NB", "", "NB")], DuplicantService.GetGender(dupe));
        genderPicker.OptionCommitted += opt => { DuplicantService.SetGender(dupe, opt.Value); _session.MarkDirty(); };
        AddRow(idGrid, ref rowIdx, "Gender", genderPicker);

        IReadOnlyList<GameCatalog.PersonalityInfo> validPersonalities = catalog.GetPersonalitiesFor(model, _session.ActiveDlcs);
        var persPicker = new SearchablePicker(280) { HorizontalAlignment = HorizontalAlignment.Left };
        persPicker.SetOptions(
            validPersonalities.Select(p => new PickOption(p.Name, string.IsNullOrEmpty(p.RequiredDlcId) ? p.Model : p.RequiredDlcId, p.Id)).ToList(),
            DuplicantService.GetPersonality(dupe, catalog));
        persPicker.OptionCommitted += opt =>
        {
            DuplicantService.SetPersonality(dupe, opt.Value, catalog);
            _session.NotifyMutated($"Applied personality '{opt.Display}' with exact game accessories.");
            Refresh();
        };
        AddRow(idGrid, ref rowIdx, "Personality", persPicker, "Replaces the Duplicant's base personality and syncs all head, face, hair, and body slots from ONI's Personalities CSV.");

        IReadOnlyList<GameCatalog.SkillInfo> validSkills = catalog.GetSkillsFor(model, _session.ActiveDlcs);
        var roleOptions = new List<PickOption> { new("No Role", "", "NoRole") };
        roleOptions.AddRange(validSkills.Select(s => new PickOption(catalog.LabelOf(s.Id), s.SkillGroup, s.Id)));
        var rolePicker = new SearchablePicker(280) { HorizontalAlignment = HorizontalAlignment.Left };
        rolePicker.SetOptions(roleOptions, DuplicantService.GetRole(dupe));
        rolePicker.OptionCommitted += opt => { DuplicantService.SetRole(dupe, opt.Value); _session.MarkDirty(); Refresh(); };
        AddRow(idGrid, ref rowIdx, "Role / Job", rolePicker, "Edits MinionResume.currentRole / targetRole (legacy job field kept in ONI saves; skill mastery lives on the Skills tab).");

        var hatSkillLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (GameCatalog.SkillInfo s in catalog.SkillInfos)
        {
            if (!string.IsNullOrWhiteSpace(s.Hat) && !hatSkillLabels.ContainsKey(s.Hat))
            {
                hatSkillLabels[s.Hat] = catalog.LabelOf(s.Id);
            }
        }

        var hatOptions = new List<PickOption> { new("(None)", "", "") };
        hatOptions.AddRange(catalog.Hats.Select(h =>
        {
            string label = hatSkillLabels.TryGetValue(h, out string? skillName) ? $"{skillName} Hat" : catalog.LabelOf(h);
            return new PickOption(label, h, h);
        }));
        var hatPicker = new SearchablePicker(300) { HorizontalAlignment = HorizontalAlignment.Left };
        hatPicker.SetOptions(hatOptions, DuplicantService.GetHat(dupe));
        hatPicker.OptionCommitted += opt =>
        {
            DuplicantService.SetHat(dupe, opt.Value);
            UpdatePortrait();
            _session.NotifyMutated(string.IsNullOrEmpty(opt.Value) ? "Cleared Duplicant hat." : $"Equipped hat '{opt.Display}'.");
        };
        AddRow(idGrid, ref rowIdx, "Hat", hatPicker, "Edits MinionResume.currentHat / targetHat.");

        var xpField = new NumericField(DuplicantService.GetExperience(dupe), 0, 10_000_000, true, unit: "XP", boxWidth: 110) { HorizontalAlignment = HorizontalAlignment.Left };
        xpField.ValueCommitted += v => { DuplicantService.SetExperience(dupe, (float)v); _session.MarkDirty(); };
        AddRow(idGrid, ref rowIdx, "Total Experience", xpField);

        var posRow = new StackPanel { Orientation = Orientation.Horizontal };
        var xField = new NumericField(dupe.X, 0, 2000, true, "X:", boxWidth: 75) { Margin = new Thickness(0, 0, 12, 0) };
        var yField = new NumericField(dupe.Y, 0, 2000, true, "Y:", boxWidth: 75) { Margin = new Thickness(0, 0, 12, 0) };
        xField.ValueCommitted += v => { dupe.X = (float)v; _session.MarkDirty(); };
        yField.ValueCommitted += v => { dupe.Y = (float)v; _session.MarkDirty(); };
        var jumpBtn = new Button { Content = "Locate on Map" };
        jumpBtn.Click += (_, _) => _session.JumpToMap((int)Math.Floor(dupe.X), (int)Math.Floor(dupe.Y));
        posRow.Children.Add(xField);
        posRow.Children.Add(yField);
        posRow.Children.Add(jumpBtn);
        AddRow(idGrid, ref rowIdx, "World Position", posRow);

        UpdatePortrait();
        var idContainer = new DockPanel();
        DockPanel.SetDock(portraitImg, Dock.Left);
        idContainer.Children.Add(portraitImg);
        idContainer.Children.Add(idGrid);

        ProfilePanel.Children.Add(new SectionCard("Identity & Role", "Live portrait rendered directly from your local ONI KAnim swap assets.", idContainer));

        // 2. Appearance Mix & Match (Accessorizer)
        if (catalog.PersonalitySpecs.Count > 0)
        {
            Grid lookGrid = CreateFormGrid();
            int lookIdx = 0;

            List<PickOption> BuildSlotOptions(Func<GameCatalog.PersonalityInfo, int> selector, int currentValue)
            {
                var grouped = catalog.PersonalitySpecs
                    .Where(p => !p.Disabled && selector(p) > 0)
                    .GroupBy(selector)
                    .OrderBy(g => g.Key)
                    .Select(g =>
                    {
                        string names = string.Join(", ", g.Select(p => p.Name).Distinct().Take(3));
                        if (g.Select(p => p.Name).Distinct().Count() > 3) names += "…";
                        return new PickOption($"{names} (#{g.Key:D3})", $"Slot {g.Key:D3}", g.Key.ToString());
                    })
                    .ToList();

                if (currentValue > 0 && !grouped.Any(o => o.Value == currentValue.ToString()))
                {
                    grouped.Insert(0, new PickOption($"Custom (#{currentValue:D3})", $"Slot {currentValue:D3}", currentValue.ToString()));
                }

                return grouped;
            }

            void AddSlotPicker(string label, string slotKey, Func<GameCatalog.PersonalityInfo, int> selector)
            {
                int current = DuplicantService.GetAccessorySlot(dupe, slotKey);
                var picker = new SearchablePicker(300) { HorizontalAlignment = HorizontalAlignment.Left };
                picker.SetOptions(BuildSlotOptions(selector, current), current > 0 ? current.ToString() : "");
                picker.OptionCommitted += opt =>
                {
                    if (int.TryParse(opt.Value, out int num) && num > 0)
                    {
                        DuplicantService.SetAccessorySlot(dupe, slotKey, num);
                        UpdatePortrait();
                        _session.NotifyMutated($"Set {label} to {opt.Display}.");
                    }
                };
                AddRow(lookGrid, ref lookIdx, label, picker);
            }

            AddSlotPicker("Hair Style", "hair", p => p.Hair);
            AddSlotPicker("Head Shape", "headshape", p => p.HeadShape);
            AddSlotPicker("Eyes", "eyes", p => p.Eyes);
            AddSlotPicker("Mouth", "mouth", p => p.Mouth);
            AddSlotPicker("Body / Torso", "body", p => p.Body);
            AddSlotPicker("Skin Tone", "skin", p => p.ArmSkin > 0 ? p.ArmSkin : p.HeadShape);

            ProfilePanel.Children.Add(new SectionCard("Appearance Mix & Match", "Mix any hair, head, eyes, mouth, body, and skin tone across ONI's Personalities CSV (Accessorizer).", lookGrid));
        }

        // 3. Outfit & Cosmetics (WearableAccessorizer)
        if (catalog.ClothingItems.Count > 0)
        {
            Grid outfitGrid = CreateFormGrid();
            int outIdx = 0;

            void AddOutfitPicker(string label, string category)
            {
                List<PickOption> options = catalog.ClothingItems
                    .Where(c => c.Category.Equals(category, StringComparison.OrdinalIgnoreCase))
                    .Select(c => new PickOption(catalog.LabelOf(c.Id), c.Id, c.Id))
                    .OrderBy(o => o.Display, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                string current = DuplicantService.GetOutfitItem(dupe, category, catalog);
                if (!string.IsNullOrEmpty(current) && !options.Any(o => o.Value.Equals(current, StringComparison.OrdinalIgnoreCase)))
                {
                    options.Insert(0, new PickOption(catalog.LabelOf(current), current, current));
                }

                var picker = new SearchablePicker(340) { HorizontalAlignment = HorizontalAlignment.Left };
                picker.SetOptions(options, current);
                picker.OptionCommitted += opt => RunSuper(() =>
                {
                    DuplicantService.SetOutfitItem(save, dupe, category, opt.Value, catalog);
                    UpdatePortrait();
                    _session.NotifyMutated($"Updated {label} skin to {opt.Display}.");
                });
                AddRow(outfitGrid, ref outIdx, label, picker);
            }

            AddOutfitPicker("Top / Shirt", "DupeTops");
            AddOutfitPicker("Bottom / Pants", "DupeBottoms");
            AddOutfitPicker("Gloves", "DupeGloves");
            AddOutfitPicker("Shoes", "DupeShoes");

            ProfilePanel.Children.Add(new SectionCard("Everyday clothes", "The portrait uses available local clothing layers. Equipment can cover these in game.", outfitGrid));
            foreach (var suit in catalog.ClothingItems.Where(c => c.OutfitType != "Clothing").GroupBy(c => c.OutfitType))
            {
                outfitGrid = CreateFormGrid();
                outIdx = 0;
                foreach (string category in suit.Select(c => c.Category).Distinct().Order())
                    AddOutfitPicker(category.Replace(suit.Key, ""), category);
                ProfilePanel.Children.Add(new Expander
                {
                    Header = $"{suit.Key} skins · {suit.Count()} pieces",
                    Content = new SectionCard("Suit cosmetics", "Applies when the matching suit is worn. Keeps the physical equipment and its stats.", outfitGrid),
                    Margin = new Thickness(0, 0, 0, 10)
                });
            }
        }

        // 4. Bionic Boosters (BionicUpgradesMonitor)
        if (model == SaveContext.BionicModel)
        {
            List<(int SlotIndex, string BoosterId)> slots = DuplicantService.GetBionicBoosterSlots(save, dupe);
            var boosterBody = new StackPanel();
            if (slots.Count == 0)
            {
                var info = new TextBlock { Text = "No BionicUpgradesMonitor booster slots found on this Duplicant yet." };
                info.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
                boosterBody.Children.Add(info);
            }
            else
            {
                var boosterOptions = new List<PickOption> { new("(Empty Slot)", "", "") };
                boosterOptions.AddRange(catalog.BionicBoosters.Select(b => new PickOption(catalog.LabelOf(b), b, b)));

                Grid bGrid = CreateFormGrid();
                int bIdx = 0;
                foreach ((int slotIndex, string currentBooster) in slots)
                {
                    int capturedSlot = slotIndex;
                    var picker = new SearchablePicker(320) { HorizontalAlignment = HorizontalAlignment.Left };
                    picker.SetOptions(boosterOptions, currentBooster);
                    picker.OptionCommitted += opt =>
                    {
                        if (DuplicantService.SetBionicBoosterSlot(save, dupe, capturedSlot, opt.Value))
                        {
                            _session.NotifyMutated(string.IsNullOrEmpty(opt.Value)
                                ? $"Cleared Booster Slot #{capturedSlot + 1}."
                                : $"Installed '{opt.Display}' in Booster Slot #{capturedSlot + 1}.");
                        }
                    };
                    AddRow(bGrid, ref bIdx, $"Booster Slot #{slotIndex + 1}", picker);
                }

                boosterBody.Children.Add(bGrid);
            }

            ProfilePanel.Children.Add(new SectionCard(
                $"Bionic Boosters ({slots.Count} slots)",
                $"Swap installed Bionic Booster microchips directly ({catalog.BionicBoosters.Count} boosters harvested from BionicUpgradeComponentConfig).",
                boosterBody));
        }
    }

    private void BuildStatsTab(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, List<DuplicantAttrRow> attrs)
    {
        var vitalsWrap = new WrapPanel();
        KObj? mods = SaveContext.FindComponent(dupe, "MinionModifiers");
        if (mods != null && save.TryBindModifiers(mods, out ModifierTail tail))
        {
            foreach (ModifierEntry entry in tail.Amounts)
            {
                if (entry.Body?.Find("value") is not KReal real) continue;
                bool isCal = entry.Id == "Calories";
                bool isTemp = entry.Id == "Temperature";
                string label = isCal ? "Calories" : isTemp ? "Body Temp" : catalog.LabelOf(entry.Id);
                string unit = isCal ? "kcal" : isTemp ? "°C" : "";
                double shown = isCal ? real.Value / 1000.0 : isTemp ? real.Value - 273.15 : real.Value;

                var field = new NumericField(shown, -273.15, 100_000_000, true, label + ":", unit, 80) { Margin = new Thickness(0, 0, 14, 8) };
                KReal capturedReal = real;
                field.ValueCommitted += v => { capturedReal.Value = isCal ? v * 1000.0 : isTemp ? v + 273.15 : v; _session.MarkDirty(); };
                vitalsWrap.Children.Add(field);
            }
        }

        StatsPanel.Children.Add(new SectionCard("Vitals & Needs", "Supports both organic and Bionic vitals (Oil, Gunk, Oxygen Tank, Internal Battery).", vitalsWrap));

        var attrRoot = new StackPanel();
        var presetBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        var bulkField = new NumericField(1000, 0, 100000, false, $"Set All {attrs.Count} Attributes:", boxWidth: 76) { Margin = new Thickness(0, 0, 8, 4) };
        var applyBulkBtn = new Button { Content = "Apply", Margin = new Thickness(0, 0, 14, 4) };
        applyBulkBtn.Click += (_, _) =>
        {
            DuplicantService.SetAllAttributes(dupe, bulkField.IntValue);
            _session.NotifyMutated($"Set all {attrs.Count} attributes to {bulkField.IntValue}.");
            Refresh();
        };
        presetBar.Children.Add(bulkField);
        presetBar.Children.Add(applyBulkBtn);

        foreach (int preset in new[] { 10, 50, 100, 500, 1000, 5000 })
        {
            int p = preset;
            var btn = new Button { Content = $"All = {p}", Margin = new Thickness(0, 0, 6, 4) };
            btn.Click += (_, _) =>
            {
                DuplicantService.SetAllAttributes(dupe, p);
                _session.NotifyMutated($"Set all attributes to {p}.");
                Refresh();
            };
            presetBar.Children.Add(btn);
        }

        attrRoot.Children.Add(presetBar);

        var attrWrap = new WrapPanel();
        foreach (DuplicantAttrRow attr in attrs)
        {
            DuplicantAttrRow captured = attr;
            var card = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 8, 8), Width = 285 };
            card.SetResourceReference(Border.BackgroundProperty, "App.Inset");
            card.SetResourceReference(Border.BorderBrushProperty, "App.Line");

            var dock = new DockPanel();
            var field = new NumericField(captured.Level, -100, 100000, false, boxWidth: 68);
            field.ValueCommitted += v => { captured.Level = (int)Math.Round(v); _session.MarkDirty(); };

            var btn1k = new Button { Content = "1000", Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(6, 0, 0, 0), ToolTip = "Set to 1000" };
            btn1k.Click += (_, _) => { captured.Level = 1000; field.Value = 1000; _session.MarkDirty(); };

            DockPanel.SetDock(btn1k, Dock.Right);
            DockPanel.SetDock(field, Dock.Right);
            dock.Children.Add(btn1k);
            dock.Children.Add(field);
            dock.Children.Add(new TextBlock { Text = catalog.LabelOf(captured.AttributeId), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            card.Child = dock;
            attrWrap.Children.Add(card);
        }

        attrRoot.Children.Add(attrWrap);
        StatsPanel.Children.Add(new SectionCard($"Attributes ({attrs.Count})", null, attrRoot));
    }

    private void BuildSkillsTab(
        ColonySave save,
        GameObjectRecord dupe,
        GameCatalog catalog,
        string model,
        IReadOnlyList<GameCatalog.SkillInfo> validSkills,
        HashSet<string> mastered)
    {
        var headerBar = new StackPanel { Orientation = Orientation.Horizontal };
        var masterAllBtn = new Button { Content = $"Master All {validSkills.Count} Valid Skills", Style = (Style)FindResource("AccentButton"), Margin = new Thickness(0, 0, 8, 0) };
        masterAllBtn.Click += (_, _) =>
        {
            int count = DuplicantService.MasterAllValidSkills(save, dupe, catalog);
            _session.NotifyMutated($"Mastered {count} model-compatible skills.");
            Refresh();
        };
        var clearSkillsBtn = new Button { Content = "Clear Skills" };
        clearSkillsBtn.Click += (_, _) =>
        {
            foreach (string id in mastered.ToList()) DuplicantService.SetSkillMastered(dupe, id, false);
            _session.MarkDirty();
            Refresh();
        };
        headerBar.Children.Add(masterAllBtn);
        headerBar.Children.Add(clearSkillsBtn);

        var groupsPanel = new WrapPanel();
        foreach (IGrouping<string, GameCatalog.SkillInfo> grp in validSkills.GroupBy(s => string.IsNullOrEmpty(s.SkillGroup) ? "General" : s.SkillGroup).OrderBy(g => g.Key))
        {
            var grpBox = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 10, 10), Width = 250 };
            grpBox.SetResourceReference(Border.BackgroundProperty, "App.Inset");
            grpBox.SetResourceReference(Border.BorderBrushProperty, "App.Line");
            var stack = new StackPanel();
            int grpOwned = grp.Count(s => mastered.Contains(s.Id));
            stack.Children.Add(new TextBlock { Text = $"{catalog.LabelOf(grp.Key)} ({grpOwned}/{grp.Count()})", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
            foreach (GameCatalog.SkillInfo skill in grp.OrderBy(s => s.Tier).ThenBy(s => s.Id))
            {
                string sid = skill.Id;
                var cb = new CheckBox { Content = catalog.LabelOf(sid), IsChecked = mastered.Contains(sid), Margin = new Thickness(0, 2, 0, 2), ToolTip = $"{sid} (Tier {skill.Tier + 1}, {skill.RequiredDuplicantModel})" };
                cb.Checked += (_, _) => { DuplicantService.SetSkillMastered(dupe, sid, true); _session.MarkDirty(); Refresh(); };
                cb.Unchecked += (_, _) => { DuplicantService.SetSkillMastered(dupe, sid, false); _session.MarkDirty(); Refresh(); };
                stack.Children.Add(cb);
            }

            grpBox.Child = stack;
            groupsPanel.Children.Add(grpBox);
        }

        var extra = catalog.SkillInfos.Where(s => !validSkills.Any(v => v.Id == s.Id)).OrderBy(s => s.Id).ToList();
        if (extra.Count > 0)
        {
            var risk = new WrapPanel();
            foreach (var skill in extra)
            {
                var option = new CheckBox { Content = skill.Id, IsChecked = mastered.Contains(skill.Id),
                    ToolTip = $"{skill.RequiredDuplicantModel} {string.Join(", ", skill.RequiredDlcIds)}", Margin = new Thickness(4) };
                option.Click += (_, _) => { DuplicantService.SetSkillMastered(dupe, skill.Id, option.IsChecked == true); _session.MarkDirty(); Refresh(); };
                risk.Children.Add(option);
            }
            var repair = new Button { Content = "Remove known incompatible skills", Margin = new Thickness(4) };
            repair.Click += (_, _) => { DuplicantService.StripIncompatibleSkills(save, dupe, catalog); _session.NotifyMutated(); Refresh(); };
            risk.Children.Add(repair);
            SkillsPanel.Children.Add(new Expander { Header = $"Experimental · Other models, inactive DLC and retired skills ({extra.Count(s => mastered.Contains(s.Id))} mastered) · May prevent loading",
                Content = risk, Margin = new Thickness(0, 0, 0, 8) });
        }
        var unknown = mastered.Where(id => !catalog.TryGetSkill(id, out _)).Order().ToArray();
        if (unknown.Length > 0)
        {
            var entries = new WrapPanel();
            foreach (string id in unknown)
            {
                var remove = new Button { Content = $"{id} ×", Margin = new Thickness(4),
                    ToolTip = "Remove this saved mastery and grant. It may belong to a mod." };
                remove.Click += (_, _) =>
                {
                    DuplicantService.SetSkillMastered(dupe, id, false);
                    _session.NotifyMutated($"Removed saved skill {id}.");
                    Refresh();
                };
                entries.Children.Add(remove);
            }
            SkillsPanel.Children.Add(new Expander { Header = $"Unrecognized saved skills ({unknown.Length}) · excluded from counts", Content = entries });
        }
        int validOwned = validSkills.Count(s => mastered.Contains(s.Id));
        SkillsPanel.Children.Add(new SectionCard($"Skills ({validOwned} / {validSkills.Count} valid for {model})", "Filtered by model and active DLC. Cross-model perks can reference missing attributes on spawn.", groupsPanel, headerBar));

        HashSet<string> interests = DuplicantService.GetInterests(dupe, catalog);
        List<string> validGroups = DuplicantService.InterestGroups(save, dupe, catalog);
        var intWrap = new WrapPanel();
        foreach (string sg in validGroups)
        {
            string captured = sg;
            var cb = new CheckBox { Content = catalog.LabelOf(captured), IsChecked = interests.Contains(captured), Margin = new Thickness(0, 0, 16, 8), MinWidth = 140 };
            cb.Checked += (_, _) => { DuplicantService.SetInterest(dupe, captured, 5f); _session.MarkDirty(); };
            cb.Unchecked += (_, _) => { DuplicantService.SetInterest(dupe, captured, 0f); _session.MarkDirty(); };
            intWrap.Children.Add(cb);
        }

        var grantAllIntBtn = new Button { Content = $"Grant All {validGroups.Count} Interests" };
        grantAllIntBtn.Click += (_, _) => { DuplicantService.GrantAllInterests(save, dupe, catalog, 10f); _session.MarkDirty(); RenderSelected(); };
        SkillsPanel.Children.Add(new SectionCard($"Interests / Passions ({interests.Count}/{validGroups.Count})", "Grants morale bonus when mastering skills in matching branches.", intWrap, grantAllIntBtn));
    }

    private void BuildTraitsTab(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, List<string> traits)
    {
        var traitBody = new StackPanel();
        var addBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        IReadOnlyList<GameCatalog.TraitInfo> allowedTraits = catalog.GetTraitsFor(null, _session.ActiveDlcs);
        var traitPicker = new SearchablePicker(280);
        traitPicker.SetOptions(allowedTraits.OrderBy(t => t.Group).ThenBy(t => t.Label).Select(t => new PickOption(t.Label, t.Group, t.Id)).ToList());
        var addBtn = new Button { Content = "+ Add Trait", Margin = new Thickness(8, 0, 8, 0) };
        addBtn.Click += (_, _) =>
        {
            string id = traitPicker.SelectedValueId;
            if (!string.IsNullOrEmpty(id))
            {
                DuplicantService.AddTrait(dupe, id); _session.MarkDirty();
                RenderSelected();
            }
        };
        var cleanBtn = new Button { Content = "Remove Bad Traits" };
        cleanBtn.Click += (_, _) => { DuplicantService.RemoveBadTraits(dupe, catalog); _session.MarkDirty(); RenderSelected(); };
        addBar.Children.Add(traitPicker);
        addBar.Children.Add(addBtn);
        addBar.Children.Add(cleanBtn);
        traitBody.Children.Add(addBar);

        var pills = new WrapPanel();
        foreach (string tid in traits)
        {
            string captured = tid;
            var pill = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 4, 6, 4), Margin = new Thickness(0, 0, 6, 6) };
            pill.SetResourceReference(Border.BackgroundProperty, "App.Inset");
            pill.SetResourceReference(Border.BorderBrushProperty, "App.Line");
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = catalog.LabelOf(captured), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), ToolTip = captured });
            var xBtn = new Button { Content = "×", Padding = new Thickness(5, 0, 5, 0), FontWeight = FontWeights.Bold };
            xBtn.Click += (_, _) => { DuplicantService.RemoveTrait(dupe, captured); _session.MarkDirty(); RenderSelected(); };
            sp.Children.Add(xBtn);
            pill.Child = sp;
            pills.Children.Add(pill);
        }

        traitBody.Children.Add(pills);
        TraitsPanel.Children.Add(new SectionCard($"Traits ({traits.Count})", "DLC-filtered traits from TUNING.DUPLICANTSTATS.", traitBody));

        // Chore Priorities with All=Very High and Reset=Standard quick actions
        string[] prioLabels = ["✕ Disabled", "↓↓ Very Low", "↓ Low", "— Standard", "↑ High", "↑↑ Very High"];
        List<(string ChoreGroupId, int Priority)> priorities = ScheduleService.GetChorePriorities(dupe, catalog);
        var prioHeader = new StackPanel { Orientation = Orientation.Horizontal };
        var maxPrioBtn = new Button { Content = "All = ↑↑ Very High", Margin = new Thickness(0, 0, 6, 0) };
        maxPrioBtn.Click += (_, _) =>
        {
            foreach ((string cg, _) in priorities) ScheduleService.SetChorePriority(dupe, cg, cg == "Recreation" ? 3 : 5); _session.MarkDirty();
            RenderSelected();
        };
        var stdPrioBtn = new Button { Content = "Reset = — Standard" };
        stdPrioBtn.Click += (_, _) =>
        {
            foreach ((string cg, _) in priorities) ScheduleService.SetChorePriority(dupe, cg, 3); _session.MarkDirty();
            RenderSelected();
        };
        prioHeader.Children.Add(maxPrioBtn);
        prioHeader.Children.Add(stdPrioBtn);

        var prioWrap = new WrapPanel();
        foreach ((string cg, int prio) in priorities)
        {
            string capturedCg = cg;
            var card = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 8, 8), Width = 250 };
            card.SetResourceReference(Border.BackgroundProperty, "App.Inset");
            card.SetResourceReference(Border.BorderBrushProperty, "App.Line");
            var dock = new DockPanel();
            var box = new ComboBox { Width = 115, ItemsSource = prioLabels, SelectedIndex = Math.Clamp(prio, 0, 5) };
            box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) { ScheduleService.SetChorePriority(dupe, capturedCg, box.SelectedIndex); _session.MarkDirty(); } };
            DockPanel.SetDock(box, Dock.Right);
            dock.Children.Add(box);
            dock.Children.Add(new TextBlock { Text = catalog.LabelOf(capturedCg), VerticalAlignment = VerticalAlignment.Center });
            card.Child = dock;
            prioWrap.Children.Add(card);
        }

        TraitsPanel.Children.Add(new SectionCard($"Chore Priorities ({priorities.Count})", null, prioWrap, prioHeader));
    }

    private void BuildPocketsTab(ColonySave save, GameObjectRecord dupe, List<StoredItem> pockets)
    {
        BuildEquipment(save, dupe);
        var body = new StackPanel();

        var spawnBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        var picker = new SearchablePicker(260);
        var category = new ComboBox { Width = 170, Margin = new Thickness(0, 0, 8, 0),
            ItemsSource = _session.Items.Categories.Prepend("All"), SelectedIndex = 0 };
        category.SelectionChanged += (_, _) => picker.SetOptions(_session.BuildSpawnableOptions((string)category.SelectedItem));
        picker.SetOptions(_session.BuildSpawnableOptions());
        var massField = new NumericField(1, 0.001, float.MaxValue, true, "Per object", "units", 75) { Margin = new Thickness(8, 0, 8, 0) };
        var objectCount = new NumericField(1, 1, 100000, false, "Objects", boxWidth: 65);
        var tempField = new NumericField(20, -273.15, 5000, true, "Temp:", "°C", 65) { Margin = new Thickness(0, 0, 8, 0) };
        picker.OptionCommitted += opt =>
        {
            if (_session.Elements.TryGet(opt.Value, out ElementMember em))
            {
                massField.UnitText = "kg";
                (float defM, float safeT) = _session.Elements.StableDefaultsFor(em.Hash);
                if (defM > 0f) massField.Value = defM;
                if (safeT > 0f) tempField.Value = Math.Round(safeT - 273.15, 1);
            }
            else massField.UnitText = "units";
        };

        var addBtn = new Button { Content = "+ Add to Pockets", Style = (Style)FindResource("AccentButton") };
        addBtn.Click += (_, _) => RunSuper(() =>
        {
            string id = picker.SelectedValueId;
            if (string.IsNullOrEmpty(id)) return;
            var food = _session.Catalog.Prefab(id).Food;
            if (!GameCatalog.IsDlcAllowed(food?.RequiredDlc, food?.ForbiddenDlc, _session.ActiveDlcs)
                && MessageBox.Show("This food requires different DLC. Add it anyway?", "DLC mismatch", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            if (InventoryService.SpawnToPockets(save, _session.Elements, dupe, id, massField.FloatValue, (float)(tempField.Value + 273.15), objectCount.IntValue))
            {
                _session.NotifyMutated($"Added {objectCount.IntValue} × {id} at {massField.FloatValue} {massField.UnitText} each.");
                RenderSelected();
            }
            else _session.ReportStatus("Unable to create the item or bind this storage.", true);
        });
        spawnBar.Children.Add(category);
        spawnBar.Children.Add(picker);
        spawnBar.Children.Add(massField);
        spawnBar.Children.Add(objectCount);
        spawnBar.Children.Add(tempField);
        spawnBar.Children.Add(addBtn);
        body.Children.Add(spawnBar);

        if (pockets.Count == 0)
        {
            var empty = new TextBlock { Text = "Pockets are empty." };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            body.Children.Add(empty);
        }
        else
        {
            List<PickOption> elemOptions = _session.BuildElementOptions(includeVacuum: false);
            for (int i = 0; i < pockets.Count; i++)
            {
                int idx = i;
                StoredItem item = pockets[i];
                (int elemHash, float mass, float tempK) = InventoryService.ReadPrimaryElement(item.Object);
                var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
                row.Children.Add(new TextBlock { Text = $"[{idx}] {_session.Catalog.DisplayOf(item.Tag)}", Width = 180, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });

                bool material = _session.Elements.TryGet(item.Tag, out _);
                if (elemHash != 0 && material)
                {
                    var elemPicker = new SearchablePicker(165) { Margin = new Thickness(0, 0, 10, 0) };
                    elemPicker.SetOptions(elemOptions, _session.Elements.NameOf(elemHash));
                    elemPicker.OptionCommitted += opt =>
                    {
                        if (_session.Elements.TryGet(opt.Value, out ElementMember em))
                        {
                            item.Tag = em.Name;
                            InventoryService.WritePrimaryElement(item.Object, em.Hash, null, null, clearDisease: false);
                            _session.NotifyMutated();
                            RenderSelected();
                        }
                    };
                    row.Children.Add(elemPicker);
                }

                var mField = new NumericField(mass, 0.001, 100000, true, "Amount", material ? "kg" : "u", 75) { Margin = new Thickness(0, 0, 10, 0) };
                mField.ValueCommitted += v => { InventoryService.WritePrimaryElement(item.Object, null, (float)v, null, clearDisease: false); _session.MarkDirty(); };
                row.Children.Add(mField);

                var tField = new NumericField(tempK - 273.15, -273.15, 5000, true, "Temp:", "°C", 65) { Margin = new Thickness(0, 0, 10, 0) };
                tField.ValueCommitted += v => { InventoryService.WritePrimaryElement(item.Object, null, null, (float)(v + 273.15), clearDisease: false); _session.MarkDirty(); };
                row.Children.Add(tField);

                var inspectBtn = new Button { Content = "Inspect", Margin = new Thickness(0, 0, 6, 0) };
                inspectBtn.Click += (_, _) => _session.InspectRaw(item.Object);
                var remBtn = new Button { Content = "Remove", Style = (Style)FindResource("DangerButton") };
                remBtn.Click += (_, _) => { pockets.RemoveAt(idx); _session.MarkDirty(); RenderSelected(); };
                row.Children.Add(inspectBtn);
                row.Children.Add(remBtn);
                body.Children.Add(row);
            }
        }

        var clearBtn = new Button { Content = "Clear Pockets", IsEnabled = pockets.Count > 0 };
        clearBtn.Click += (_, _) => { pockets.Clear(); _session.MarkDirty(); RenderSelected(); };
        PocketsPanel.Children.Add(new SectionCard($"Pocket Inventory ({pockets.Count} items)", null, body, clearBtn));
    }

    private void SpawnStandardClick(object sender, RoutedEventArgs e) => SpawnBatch(makeSuper: false, superSaiyan: false);
    private void SpawnSuperClick(object sender, RoutedEventArgs e) => SpawnBatch(makeSuper: true, superSaiyan: false);
    private void SpawnSuperSaiyanClick(object sender, RoutedEventArgs e) => SpawnBatch(makeSuper: true, superSaiyan: true);

    private void SpawnBatch(bool makeSuper, bool superSaiyan) => RunSuper(() => SpawnSelected(makeSuper, superSaiyan));

    private void SpawnSelected(bool makeSuper, bool superSaiyan)
    {
        if (_session.Save == null) return;
        int qty = SelectedSpawnQty();
        int spawned = 0;
        GameObjectRecord? last = null;
        for (int i = 0; i < qty; i++)
        {
            GameObjectRecord? created = superSaiyan
                ? _spawnAsMeep
                    ? DuplicantService.SpawnSuperSaiyanMeep(_session.Save, _session.Catalog, _super)
                    : DuplicantService.SpawnSuperLook(_session.Save, _session.Catalog, _super)
                : DuplicantService.SpawnNewDuplicant(_session.Save, _session.Catalog, makeSuper: makeSuper, config: _super);
            if (created != null)
            {
                last = created;
                spawned++;
            }
        }

        if (last == null) { _session.ReportStatus("No compatible donor in this colony. Super Meep needs an organic duplicant.", true); return; }
        _selected = last;
        string label = superSaiyan ? "Super Meep" : makeSuper ? "Super" : "Standard";
        _session.NotifyMutated(spawned == 1
            ? $"Spawned {DuplicantService.GetName(last)} ({DuplicantService.GetDuplicants(_session.Save).Count} total)."
            : $"Spawned {spawned} {label} Duplicants ({DuplicantService.GetDuplicants(_session.Save).Count} total).");
        Refresh();
    }

    private void MakeAllSuperClick(object sender, RoutedEventArgs e) => ApplyToRoster(false);
    private void MakeAllSuperSaiyanClick(object sender, RoutedEventArgs e) => ApplyToRoster(true);

    private void ApplyToRoster(bool meep) => RunSuper(() =>
    {
        if (_session.Save == null) return;
        var dupes = DuplicantService.GetDuplicants(_session.Save);
        foreach (var d in dupes) ApplyBuild(_session.Save, d, meep);
        _session.NotifyMutated($"Applied {(meep ? "Super Meep" : "Super")} settings to {dupes.Count} duplicants.");
        Refresh();
    });

    private void HealAllClick(object sender, RoutedEventArgs e)
    {
        if (_session.Save == null) return;
        IReadOnlyList<GameObjectRecord> dupes = DuplicantService.GetDuplicants(_session.Save);
        foreach (GameObjectRecord d in dupes) DuplicantService.HealAndDestress(_session.Save, d);
        _session.NotifyMutated($"Healed and destressed all {dupes.Count} Duplicants.");
        Refresh();
    }

    private void MasterAllClick(object sender, RoutedEventArgs e)
    {
        if (_session.Save == null) return;
        IReadOnlyList<GameObjectRecord> dupes = DuplicantService.GetDuplicants(_session.Save);
        foreach (GameObjectRecord d in dupes) DuplicantService.MasterAllValidSkills(_session.Save, d, _session.Catalog);
        _session.NotifyMutated($"Mastered all model- and DLC-valid skills for all {dupes.Count} Duplicants.");
        Refresh();
    }

    private void OptimizePrioritiesClick(object sender, RoutedEventArgs e)
    {
        if (_session.Save == null) return;
        int n = ScheduleService.AutoOptimizePriorities(_session.Save, _session.Catalog);
        _session.NotifyMutated($"Auto-optimized chore priorities for {n} Duplicants.");
        RenderSelected();
    }

    private void StaggerShiftsClick(object sender, RoutedEventArgs e)
    {
        if (_session.Save == null) return;
        int dupes = DuplicantService.GetDuplicants(_session.Save).Count;
        int shifts = dupes >= 16 ? 8 : dupes >= 8 ? 6 : Math.Max(2, dupes);
        int created = ScheduleService.StaggerSchedules(_session.Save, shifts, marathonMode: false);
        _session.NotifyMutated($"Staggered {dupes} Duplicants across {created} shifts.");
    }
}

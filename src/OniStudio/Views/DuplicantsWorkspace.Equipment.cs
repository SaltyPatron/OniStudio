using System.Windows;
using System.Windows.Controls;
using OniSave;
using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Studio;
using OniStudio.Controls;

namespace OniStudio.Views;

public partial class DuplicantsWorkspace
{
    private int? _looseItemId;

    private void BuildEquipment(ColonySave save, GameObjectRecord dupe)
    {
        var catalog = _session.Catalog;
        var equipment = DuplicantEquipment.Read(save, dupe, catalog).OrderBy(a => a.Slot).ThenBy(a => a.InstanceId).ToList();
        var panel = new StackPanel();
        var gear = new ComboBox { MinWidth = 200, HorizontalAlignment = HorizontalAlignment.Left,
            ItemsSource = catalog.Prefabs.Where(p => p.Equipment != null).OrderBy(p => p.Equipment!.Slot)
                .ThenBy(p => p.Id).Select(p => new PickOption($"{p.Equipment!.Slot} · {catalog.LabelOf(p.Id)}", p.Id, p.Id)).ToList() };
        var controls = new WrapPanel();
        controls.Children.Add(gear);
        var create = new Button { Content = "Add one to pockets", Margin = new Thickness(6, 0, 0, 0) };
        var temp = new NumericField(20, -273.14, 9725, true, "Temp", "°C", 58) { Margin = new Thickness(8, 0, 0, 0) };
        controls.Children.Add(temp);
        controls.Children.Add(create);
        var gearDetail = Detail("Choose equipment from the installed definitions.");
        gear.SelectionChanged += (_, _) =>
        {
            if (gear.SelectedItem is PickOption choice && catalog.Prefab(choice.Value).Equipment is { } spec)
                gearDetail.Text = $"{spec.Slot} · {spec.Mass:g} kg per unit · {spec.Element} · new gear starts empty" +
                    (spec.OxygenCapacityKg is float kg ? $" · {kg:g} kg oxygen capacity" : "");
        };
        create.Click += (_, _) => RunSuper(() =>
        {
            if (gear.SelectedItem is not PickOption choice) { _session.ReportStatus("Choose equipment first.", true); return; }
            if (!InventoryService.SpawnToPockets(save, _session.Elements, dupe, choice.Value, 1, temp.FloatValue + 273.15f))
                throw new InvalidOperationException("Cannot create equipment in this storage.");
            _session.NotifyMutated($"Added one {choice.Value} to pockets.");
            RenderSelected();
        });
        panel.Children.Add(controls);
        panel.Children.Add(gearDetail);

        void Move(GearItem item, bool wear)
        {
            RunSuper(() =>
            {
                DuplicantEquipment.Move(save, dupe, catalog, item, wear);
                _session.NotifyMutated(wear ? $"Linked {item.Id} to the {item.Slot} slot." : $"Moved {item.Id} to pockets.");
                RenderSelected();
            });
        }
        void MoveButton(Panel row, GearItem item, bool wear)
        {
            var button = new Button { Content = wear ? "Wear" : "Carry", Margin = new Thickness(6, 0, 0, 0),
                ToolTip = wear ? "Assign the physical item to this duplicant’s equipment proxy." : "Move the physical item into this duplicant’s storage." };
            button.Click += (_, _) => Move(item, wear);
            row.Children.Add(button);
        }
        void OxygenControls(Panel row, GearItem item)
        {
            if (catalog.Prefab(item.Id).Equipment?.OxygenCapacityKg == null) return;
            try
            {
                var level = SuitOxygen.Read(save, item, catalog, _session.Elements);
                var fill = new Button
                {
                    Content = $"Fill O₂ · {level.TotalKg:0.###} / {level.CapacityKg:g} kg",
                    ToolTip = $"Breathable gas in storage {level.StoredKg:g} kg · pending on load {level.PendingKg:g} kg. Leaves fuel, charge and durability unchanged.",
                    IsEnabled = level.TotalKg < level.CapacityKg, Margin = new Thickness(6, 0, 0, 0)
                };
                fill.Click += (_, _) => RunSuper(() =>
                {
                    float added = SuitOxygen.Fill(save, item, catalog, _session.Elements);
                    _session.NotifyMutated($"Added {added:g} kg oxygen to {item.Id} #{item.InstanceId} for next load.");
                    RenderSelected();
                });
                row.Children.Add(fill);
            }
            catch (SaveFormatException error) { row.Children.Add(Detail(error.Message)); }
        }
        foreach (var item in equipment.Where(a => a.State != "Loose"))
        {
            var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
            var inspect = new Button { Content = $"{item.State} · {item.Slot} · {catalog.LabelOf(item.Id)}  #{item.InstanceId}", ToolTip = "Inspect item, tank and durability records" };
            inspect.Click += (_, _) => _session.InspectRaw(item.Record);
            row.Children.Add(inspect);
            if (!item.Worn) MoveButton(row, item, true);
            if (!item.Carried) MoveButton(row, item, false);
            OxygenControls(row, item);
            panel.Children.Add(row);
        }
        var loose = equipment.Where(a => a.State == "Loose").ToArray();
        if (loose.Length > 0)
        {
            var options = new StackPanel();
            var picker = new SearchablePicker(380);
            var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 4) };
            var entries = loose.Select((item, index) => new PickOption(
                $"{catalog.LabelOf(item.Id)}  #{item.InstanceId} · ({item.Record.X:0.#}, {item.Record.Y:0.#})", item.Id, index.ToString())).ToArray();
            void SelectLoose(PickOption option)
            {
                var item = loose[int.Parse(option.Value)];
                _looseItemId = item.InstanceId;
                actions.Children.Clear();
                MoveButton(actions, item, false);
                MoveButton(actions, item, true);
                OxygenControls(actions, item);
            }
            int current = Array.FindIndex(loose, e => e.InstanceId == _looseItemId);
            picker.SetOptions(entries, current >= 0 ? entries[current].Value : null);
            if (current >= 0) SelectLoose(entries[current]);
            picker.OptionCommitted += SelectLoose;
            picker.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_, _) =>
            {
                if (picker.SelectedItem == null) actions.Children.Clear();
            }));
            options.Children.Add(picker);
            options.Children.Add(actions);
            panel.Children.Add(new Expander { Header = $"Loose equipment · all worlds ({loose.Length})", Content = options, IsExpanded = current >= 0 });
        }
        PocketsPanel.Children.Add(new SectionCard("Physical equipment · experimental",
            "Carried items sit in storage. Wear moves the item to the world and links it to a slot for ONI to equip on load. Test on a copy.", panel));
        BuildClothingModifiers(dupe);
    }

    private void BuildClothingModifiers(GameObjectRecord dupe)
    {
        if (SaveContext.FindComponent(dupe, "ClothingWearer")?.Find("currentClothing") is not KObj clothing ||
            clothing.Find("name") is not KText name || clothing.Find("decorMod") is not KNumber decor ||
            clothing.Find("conductivityMod") is not KReal thermal || clothing.Find("homeostasisEfficiencyMultiplier") is not KReal efficiency) return;
        var panel = new StackPanel();
        var label = new TextBox { Text = name.Value };
        label.TextChanged += (_, _) => { name.Value = label.Text; _session.MarkDirty(); };
        panel.Children.Add(label);
        var stats = new WrapPanel { Margin = new Thickness(0, 6, 0, 6) };
        var beauty = new NumericField(decor.Signed, int.MinValue, int.MaxValue, false, "Decor");
        var barrier = new NumericField(thermal.Value, float.MinValue, float.MaxValue, true, "Thermal barrier", boxWidth: 98);
        var homeostasis = new NumericField(efficiency.Value, float.MinValue, float.MaxValue, true, "Homeostasis");
        beauty.ValueCommitted += value => { decor.Bits = unchecked((uint)(int)value); _session.MarkDirty(); };
        barrier.ValueCommitted += value => { thermal.Value = (float)value; _session.MarkDirty(); };
        homeostasis.ValueCommitted += value => { efficiency.Value = (float)value; _session.MarkDirty(); };
        foreach (var field in new[] { beauty, barrier, homeostasis })
        {
            field.Margin = new Thickness(0, 3, 12, 3);
            stats.Children.Add(field);
        }
        panel.Children.Add(stats);
        var templates = new WrapPanel();
        foreach (var f in GameAssemblies.Load().Require("ClothingWearer+ClothingInfo").GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
        {
            if (f.FieldType != f.DeclaringType || f.GetValue(null) is not { } source) continue;
            object Read(string key) => f.FieldType.GetField(key)!.GetValue(source)!;
            var button = new Button { Content = f.Name.Replace("_CLOTHING", "").Replace('_', ' '), Margin = new Thickness(0, 0, 5, 5),
                ToolTip = $"Decor {Read("decorMod")} · barrier {Read("conductivityMod")}" };
            button.Click += (_, _) =>
            {
                name.Value = (string)Read("name");
                decor.Bits = unchecked((uint)(int)Read("decorMod"));
                thermal.Value = (float)Read("conductivityMod");
                efficiency.Value = (float)Read("homeostasisEfficiencyMultiplier");
                _session.NotifyMutated($"Copied {f.Name} clothing modifiers.");
                RenderSelected();
            };
            templates.Children.Add(button);
        }
        panel.Children.Add(new Expander { Header = "Copy installed clothing values", Content = templates });
        PocketsPanel.Children.Add(new SectionCard("Clothing modifiers", "A vest can replace these values on equip. Barrier affects heat transfer. Homeostasis is serialized, but no active use was found in the inspected build.", panel));
    }
}

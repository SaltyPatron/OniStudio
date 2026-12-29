using System.Windows;
using System.Windows.Controls;
using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Studio;
using OniStudio.Controls;

namespace OniStudio.Views;

public partial class DuplicantsWorkspace
{
    private void BuildModifiers(ColonySave save, GameObjectRecord dupe, GameCatalog catalog)
    {
        var panel = new StackPanel();
        var breath = new CheckBox { Content = "RecoveringBreath tag (experimental)",
            IsChecked = DuplicantModifiers.HasTag(dupe, DuplicantModifiers.BreathTag, false) };
        breath.Click += (_, _) =>
        {
            DuplicantModifiers.SetBreathTag(save, dupe, breath.IsChecked == true);
            _session.MarkDirty();
        };
        panel.Children.Add(breath);
        if (SaveContext.FindComponent(dupe, "Health")?.Find("canBeIncapacitated") is KBool health)
        {
            var downed = new CheckBox { Content = "Allow incapacitation at zero HP (disabling can cause immediate death)",
                IsChecked = health.Value, Margin = new Thickness(0, 6, 0, 10) };
            downed.Click += (_, _) => { health.Value = downed.IsChecked == true; _session.MarkDirty(); };
            panel.Children.Add(downed);
        }

        var picker = new SearchablePicker(285);
        var detail = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6) };
        var mods = catalog.EffectModifiers.ToLookup(x => x.Id);
        string Describe(string id) => string.Join(" · ", mods[id].Select(m =>
            $"{m.Attribute} {m.Value} {m.Units}{(m.Multiplier ? " multiplier" : "")}"));
        picker.SetOptions(catalog.Effects.Select(id => new PickOption(catalog.DisplayOf(id), Describe(id), id)).ToList());
        picker.OptionCommitted += option => detail.Text = mods.Contains(option.Value)
            ? Describe(option.Value) : "Assembly effect. No matching modifier table row.";
        var seconds = new NumericField(600, 0.01, float.MaxValue, true, "Duration", "s", 85);
        var actions = new WrapPanel();
        actions.Children.Add(picker);
        actions.Children.Add(seconds);
        panel.Children.Add(actions);
        panel.Children.Add(detail);
        foreach (bool immunity in new[] { false, true })
        {
            var list = DuplicantModifiers.Effects(dupe, immunity);
            if (list == null) continue;
            var add = new Button { Content = immunity ? "+ Immunity" : "Set effect", Margin = new Thickness(5, 0, 0, 0) };
            add.Click += (_, _) =>
            {
                if (!catalog.HasEffect(picker.SelectedValueId)) { _session.ReportStatus("Choose an installed effect first.", true); return; }
                DuplicantModifiers.Apply(save, dupe, catalog, picker.SelectedValueId, immunity, seconds.FloatValue);
                _session.MarkDirty();
                RenderSelected();
            };
            actions.Children.Add(add);
            var pills = new WrapPanel();
            foreach (var entry in list.Items.OfType<KObj>())
            {
                string id = DuplicantModifiers.Id(entry);
                string value = immunity ? $"immune · {(entry.Find("giverID") as KText)?.Value}" : $"{(entry.Find("timeRemaining") as KReal)?.Value:0.#} s";
                var remove = new Button { Content = $"{id} · {value} ×", ToolTip = "Remove this entry. " + Describe(id), Margin = new Thickness(0, 0, 6, 5) };
                remove.Click += (_, _) => { list.Items.Remove(entry); _session.MarkDirty(); RenderSelected(); };
                pills.Children.Add(remove);
            }
            panel.Children.Add(pills);
        }
        TraitsPanel.Children.Add(new SectionCard("Survival, effects and immunities",
            "Breath recovery can bypass the suffocation check while the tag lasts. Oxygen consumption continues. Immunity targets one effect and does not prevent direct damage.", panel));

        if (!DuplicantModifiers.HasDiet(dupe)) return;
        var food = new WrapPanel();
        foreach (var p in catalog.Prefabs.Where(p => p.Food?.Kcal > 0 || p.Medical is { Station: null }).OrderBy(p => catalog.LabelOf(p.Id)))
        {
            var box = new CheckBox { Content = catalog.LabelOf(p.Id), ToolTip = p.Id, MinWidth = 150,
                Margin = new Thickness(0, 0, 6, 6), IsChecked = DuplicantModifiers.HasTag(dupe, p.Id, true) };
            box.Click += (_, _) =>
            {
                DuplicantModifiers.SetTag(save, dupe, p.Id, true, box.IsChecked == true);
                _session.MarkDirty();
            };
            food.Children.Add(box);
        }
        TraitsPanel.Children.Add(new Expander { Header = "Forbidden food and medicine · Checked items are forbidden", Content = food });
    }
}

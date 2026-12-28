using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OniSave.Host;
using OniSave.Save;
using OniSave.Studio;
using OniStudio.Controls;
using static OniSave.Studio.DuplicantService;

namespace OniStudio.Views;

public partial class DuplicantsWorkspace
{
    private void BuildSkillsTab(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, string model,
        IReadOnlyList<GameCatalog.SkillInfo> validSkills, HashSet<string> mastered)
    {
        var grants = GetGrantedSkills(dupe);
        var traits = GetTraits(dupe).ToHashSet(StringComparer.Ordinal);
        var aptitudes = GetAptitudes(dupe, catalog);
        var hearts = new List<(string Group, TextBlock Mark)>();
        var numbers = Detail("");
        var warnings = Detail("");
        void UpdateTotals()
        {
            var totals = SummarizeSkills(save, dupe, catalog);
            numbers.Text = $"{totals.Learned} learned · {totals.Granted} granted · {totals.Learned} points spent" +
                $"    |    Skills add {totals.Morale} morale and require {totals.Expectation}";
            var notes = new List<string>();
            if (totals.MissingPrerequisites.Length > 0) notes.Add("Missing prerequisites · " + string.Join(", ", totals.MissingPrerequisites));
            if (totals.OrphanGrants.Length > 0) notes.Add("Grants without mastery · " + string.Join(", ", totals.OrphanGrants));
            if (totals.OutsideCatalog.Length > 0) notes.Add("Excluded from totals · " + string.Join(", ", totals.OutsideCatalog));
            warnings.Text = string.Join("\n", notes);
            warnings.Visibility = notes.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            foreach (var (group, mark) in hearts)
                mark.Visibility = aptitudes.GetValueOrDefault(group) > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void Edit(Action edit) => RunSuper(() => { edit(); _session.MarkDirty(); Refresh(); });
        var actions = new WrapPanel();
        void ButtonFor(string name, string hint, Action edit)
        {
            var button = new Button { Content = name, ToolTip = hint, Margin = new Thickness(0, 4, 8, 4) };
            button.Click += (_, _) => Edit(edit);
            actions.Children.Add(button);
        }
        ButtonFor("Grant all", "Convert all compatible skills to free grants.",
            () => MasterAllValidSkills(save, dupe, catalog));
        ButtonFor("Learn all", "Convert all compatible skills to learned. Spends points even if the balance goes negative.",
            () => MasterAllValidSkills(save, dupe, catalog, SkillAcquisition.Learned));
        ButtonFor("Clear skills", "Remove all saved masteries and grants, including unrecognized ones. Keep interests.", () =>
        {
            foreach (var id in mastered.Union(grants)) SetSkillState(dupe, id, SkillAcquisition.Unlearned);
        });
        var amount = new NumericField(_super.Aptitude ?? 1, -float.MaxValue, float.MaxValue, label: "Aptitude", boxWidth: 60)
            { Margin = new Thickness(4, 0, 6, 0) };
        actions.Children.Add(amount);
        ButtonFor("Set all groups", "Set every compatible group to this exact value. Zero clears the interest.",
            () => GrantAllInterests(save, dupe, catalog, amount.FloatValue));

        var body = new StackPanel();
        body.Children.Add(numbers);
        body.Children.Add(warnings);
        body.Children.Add(actions);
        SkillsPanel.Children.Add(new SectionCard($"{model} · {validSkills.Count} compatible skills",
            "Learned skills cost one point and their tier in morale. Each adds its group’s aptitude rounded toward zero. " +
            "Grants bypass these costs and bonuses and hide the interest heart. Skills edits leave XP unchanged.", body));

        ComboBox Selector(string id)
        {
            var select = new ComboBox { ItemsSource = Enum.GetValues<SkillAcquisition>(), Width = 116,
                SelectedItem = grants.Contains(id) ? SkillAcquisition.Granted :
                    mastered.Contains(id) ? SkillAcquisition.Learned : SkillAcquisition.Unlearned,
                ToolTip = id, Margin = new Thickness(5, 2, 0, 2) };
            select.SelectionChanged += (_, _) =>
            {
                if (select.SelectedItem is SkillAcquisition state) Edit(() => SetSkillState(dupe, id, state));
            };
            DockPanel.SetDock(select, Dock.Right);
            return select;
        }
        var groups = new WrapPanel();
        foreach (var group in validSkills.GroupBy(s => s.SkillGroup).OrderBy(g => catalog.LabelOf(g.Key)))
        {
            var stack = new StackPanel();
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
            string key = group.Key;
            if (!string.IsNullOrEmpty(key))
            {
                var aptitude = new NumericField(aptitudes.GetValueOrDefault(key), -float.MaxValue, float.MaxValue,
                    label: "Aptitude", boxWidth: 58) { ToolTip = key + " · zero clears this interest" };
                aptitude.ValueChanged += _ => RunSuper(() =>
                {
                    SetInterest(dupe, key, aptitude.FloatValue);
                    aptitudes[key] = aptitude.FloatValue;
                    _session.MarkDirty();
                    UpdateTotals();
                });
                DockPanel.SetDock(aptitude, Dock.Right);
                header.Children.Add(aptitude);
            }
            var title = Detail($"{(string.IsNullOrEmpty(key) ? "General" : catalog.LabelOf(key))}  {group.Count(s => mastered.Contains(s.Id))}/{group.Count()}");
            title.FontWeight = FontWeights.SemiBold;
            header.Children.Add(title);
            stack.Children.Add(header);
            foreach (var skill in group.OrderBy(s => s.Tier).ThenBy(s => s.Id))
            {
                var row = new DockPanel();
                row.Children.Add(Selector(skill.Id));
                if (!grants.Contains(skill.Id))
                {
                    var heart = new TextBlock { Text = "♥ ", Foreground = Brushes.HotPink, VerticalAlignment = VerticalAlignment.Center };
                    hearts.Add((key, heart));
                    row.Children.Add(heart);
                }
                string prior = string.Join(", ", skill.PriorSkills.Select(catalog.DisplayOf));
                var label = Detail(catalog.LabelOf(skill.Id));
                label.ToolTip = $"{skill.Id} · tier {skill.Tier + 1}" + (prior.Length == 0 ? "" : "\nRequires " + prior);
                if (skill.GrantingTraits.Length > 0)
                    label.ToolTip += "\nCan be granted by " + string.Join(", ", skill.GrantingTraits.Select(catalog.DisplayOf));
                var matching = skill.GrantingTraits.Where(traits.Contains).ToArray();
                if (matching.Length != 0)
                    label.Text += "\nTrait · " + string.Join(", ", matching.Select(catalog.LabelOf));
                label.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(label);
                stack.Children.Add(row);
            }
            var box = new Border { Child = stack, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 10, 10), Width = 324 };
            box.SetResourceReference(Border.BackgroundProperty, "App.Inset");
            box.SetResourceReference(Border.BorderBrushProperty, "App.Line");
            groups.Children.Add(box);
        }
        SkillsPanel.Children.Add(groups);
        UpdateTotals();

        var extra = catalog.SkillInfos.Where(s => !validSkills.Any(v => v.Id == s.Id)).OrderBy(s => s.Id).ToList();
        var unknown = mastered.Union(grants).Where(id => !catalog.TryGetSkill(id, out _)).Order().ToArray();
        if (extra.Count == 0 && unknown.Length == 0) return;
        var risk = new WrapPanel();
        foreach (var id in extra.Select(s => s.Id).Concat(unknown))
        {
            var row = new DockPanel { Width = 310, Margin = new Thickness(4) };
            row.Children.Add(Selector(id));
            var label = Detail(id);
            label.ToolTip = catalog.TryGetSkill(id, out var skill)
                ? $"{skill.RequiredDuplicantModel} · {string.Join(", ", skill.RequiredDlcIds)}" : "Unrecognized saved ID, possibly from a mod";
            row.Children.Add(label);
            risk.Children.Add(row);
        }
        var repair = new Button { Content = "Remove known incompatible skills", Margin = new Thickness(4) };
        repair.Click += (_, _) => Edit(() => StripIncompatibleSkills(save, dupe, catalog));
        risk.Children.Add(repair);
        SkillsPanel.Children.Add(new Expander { Header = "Experimental · Other models, inactive DLC, retired and unrecognized skills · May prevent loading",
            Content = risk, Margin = new Thickness(0, 0, 0, 8) });
    }
}

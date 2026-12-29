using System.Windows;
using System.Windows.Controls;
using OniSave.Host;
using OniSave.Save;
using OniSave.Studio;
using OniStudio.Controls;
using OniStudio.Rendering;

namespace OniStudio.Views;

public partial class DuplicantsWorkspace
{
    private SuperConfig _super = new(RemoveDrawbacks: false, Traits: false);
    private bool _spawnAsMeep;
    private static readonly Lazy<GameCatalog.ThermalLimits> Thermal = new(() =>
        GameCatalog.ReadThermalLimits(GameAssemblies.Load()));

    private void RunSuper(Action action)
    {
        try { action(); }
        catch (Exception ex)
        {
            _session.ReportStatus($"Could not finish the edit. {ex.GetBaseException().Message}", true);
        }
    }

    private void ApplyBuild(ColonySave save, GameObjectRecord dupe, bool meep)
    {
        if (meep) DuplicantService.MakeSuperMeep(save, dupe, _session.Catalog, _super);
        else DuplicantService.ApplySuper(save, dupe, _session.Catalog, _super);
    }

    private static TextBlock Detail(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 3, 0, 6)
    };

    private void BuildSuperTab(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, bool bionic)
    {
        var top = new DockPanel();
        var preview = new Image { Width = 112, Height = 150, Margin = new Thickness(0, 0, 18, 0) };
        DockPanel.SetDock(preview, Dock.Left);
        top.Children.Add(preview);
        var controls = new StackPanel();
        top.Children.Add(controls);
        var palette = new ComboBox { HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 235 };
        foreach (var (id, label) in new[]
        {
            (SuperOutfit.Cobalt, "Cobalt · white chest and gloves"), (SuperOutfit.Blue, "Blue · gold collar"),
            (SuperOutfit.Gold, "Gold · black pants"), (SuperOutfit.Keep, "Keep current clothes")
        })
        {
            var choice = new ComboBoxItem { Content = label, Tag = id };
            try { DuplicantService.OutfitPieces(catalog, id); }
            catch (InvalidOperationException ex) { choice.IsEnabled = false; choice.ToolTip = ex.Message; }
            palette.Items.Add(choice);
            if (id == _super.Outfit) palette.SelectedItem = choice;
        }
        var pieces = Detail("");
        var actions = new WrapPanel();
        controls.Children.Add(palette);
        controls.Children.Add(pieces);
        controls.Children.Add(actions);
        void ActionButton(string text, Action apply, string hint, bool accent = false)
        {
            var button = new Button { Content = text, Margin = new Thickness(0, 4, 6, 2), ToolTip = hint };
            if (accent) button.Style = (Style)FindResource("AccentButton");
            button.Click += (_, _) => RunSuper(() =>
            {
                apply();
                _session.NotifyMutated($"{text} applied to {DuplicantService.GetName(dupe)}.");
                Refresh();
            });
            actions.Children.Add(button);
        }
        ActionButton("Super Meep", () => ApplyBuild(save, dupe, true), "Apply the look and checked upgrades. Keep this duplicant’s name and identity.", true);
        ActionButton("Super only", () => ApplyBuild(save, dupe, false), "Apply the checked upgrades and keep identity and clothes.");
        ActionButton("Look only", () => DuplicantService.ApplyMeepLook(save, dupe, catalog, _super.Outfit),
            "Apply Meep’s face, Nikola’s hair and the selected outfit. Keep personality, stats and traits.");
        ActionButton("Clothes only", () => DuplicantService.Dress(save, dupe, catalog, _super.Outfit), "Change just the four everyday clothing slots.");
        ActionButton("Blue atmo skin", () => DuplicantService.Dress(save, dupe, catalog, SuperOutfit.Atmo),
            "Blue suit and helmet, gold belt, white gloves and yellow boots. Requires a physical atmo suit to show in game.");
        void Preview()
        {
            if (palette.SelectedItem is not ComboBoxItem { IsEnabled: true, Tag: SuperOutfit outfit } ||
                !catalog.TryGetPersonality("MEEP", out var m) || !catalog.TryGetPersonality("NIKOLA", out var n))
            {
                pieces.Text = "Unavailable in the installed catalog. Choose an installed style.";
                actions.IsEnabled = false;
                return;
            }
            actions.IsEnabled = true;
            _super = _super with { Outfit = outfit };
            var clothing = outfit == SuperOutfit.Keep ? DuplicantService.GetOutfit(dupe, catalog, "Clothing") : DuplicantService.OutfitPieces(catalog, outfit);
            pieces.Text = string.Join(" · ", clothing.Select(p => catalog.LabelOf(p.Id)));
            pieces.ToolTip = string.Join("\n", clothing.Select(p => $"{p.Category} · {p.Id}"));
            preview.Source = GameAssetAtlas.Current.RenderDuplicantPortrait(m.HeadShape, m.Eyes,
                m.Mouth, n.Hair, null, DuplicantService.GetAccessorySlot(dupe, "body"),
                DuplicantService.GetAccessorySlot(dupe, "skin"), clothing);
        }
        palette.SelectionChanged += (_, _) => Preview();
        Preview();
        SuperPanel.Children.Add(new SectionCard("Super Meep",
            "Meep’s face and Nikola’s hair. Existing duplicants keep their identity and body. New recruits get a random organic personality and inherit the save donor’s traits.", top));

        var config = new StackPanel();
        var numbers = new WrapPanel();
        var toggles = new WrapPanel();
        var summary = Detail("");
        var details = Detail("");
        void Summarize()
        {
            var plan = DuplicantService.PlanSuper(save, dupe, catalog, _super);
            summary.Text = $"{plan.Traits.Length} traits · {plan.Effects.Length} boosts · {plan.Immunities.Length} effect immunities" +
                (plan.Blocked.Length == 0 ? "" : $" · Blocked by existing immunity to {string.Join(", ", plan.Blocked)}");
            details.Text = string.Join("\n", new[] { "Traits · " + string.Join(", ", plan.Traits), "Immunities · " + string.Join(", ", plan.Immunities) }
                .Concat(plan.Effects.Select(id => id + " · " + string.Join(", ", catalog.EffectModifiers.Where(m => m.Id == id)
                    .Select(m => $"{m.Attribute} {m.Value} {m.Units}{(m.Multiplier ? " multiplier" : "")}")))));
        }
        void Option(string name, bool initial, Action<bool> set, bool enabled = true)
        {
            var box = new CheckBox { Content = name, IsChecked = initial && enabled, IsEnabled = enabled, Margin = new Thickness(0, 6, 18, 5) };
            box.Click += (_, _) => { set(box.IsChecked == true); Summarize(); };
            toggles.Children.Add(box);
        }
        var level = new NumericField(_super.Level ?? 1000, 0, int.MaxValue, false, "Level") { Margin = new Thickness(0, 0, 15, 6) };
        var aptitude = new NumericField(_super.Aptitude ?? 10, 0.01, float.MaxValue, true, "Aptitude") { Margin = new Thickness(0, 0, 15, 6) };
        var duration = new NumericField(_super.Seconds, 0.01, float.MaxValue, true, "Duration", "s", 85);
        level.IsEnabled = _super.Level != null;
        aptitude.IsEnabled = _super.Aptitude != null;
        duration.IsEnabled = _super.Buffs;
        level.ValueChanged += _ => _super = _super with { Level = level.IntValue };
        aptitude.ValueChanged += _ => _super = _super with { Aptitude = aptitude.FloatValue };
        duration.ValueChanged += _ => _super = _super with { Seconds = duration.FloatValue };
        numbers.Children.Add(level);
        numbers.Children.Add(aptitude);
        numbers.Children.Add(duration);
        Option("Raise attributes", level.IsEnabled, x => { level.IsEnabled = x; _super = _super with { Level = x ? level.IntValue : null }; });
        Option("Spawn as Meep instead of random", _spawnAsMeep, x => _spawnAsMeep = x);
        Option("All interests", aptitude.IsEnabled, x => { aptitude.IsEnabled = x; _super = _super with { Aptitude = x ? aptitude.FloatValue : null }; });
        var acquisition = new ComboBox { ItemsSource = new[] { "Keep skills", "Grant compatible skills", "Learn compatible skills" },
            SelectedIndex = !_super.Skills ? 0 : _super.Acquisition == SkillAcquisition.Granted ? 1 : 2,
            Margin = new Thickness(0, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Left };
        acquisition.SelectionChanged += (_, _) => _super = _super with
        {
            Skills = acquisition.SelectedIndex != 0,
            Acquisition = acquisition.SelectedIndex == 2 ? SkillAcquisition.Learned : SkillAcquisition.Granted
        };
        Option("Heal and allow rescue", _super.Heal, x => _super = _super with { Heal = x });
        Option("Remove bad traits, stress reactions and bugs", _super.RemoveDrawbacks, x => _super = _super with { RemoveDrawbacks = x });
        Option("Positive traits", _super.Traits, x => _super = _super with { Traits = x }, !bionic);
        Option("RecoveringBreath tag", _super.RecoveryTag, x => _super = _super with { RecoveryTag = x }, !bionic);
        Option("Timed boosts", _super.Buffs, x => { duration.IsEnabled = x; _super = _super with { Buffs = x }; });
        Option("Effect immunities", _super.Immunities, x => _super = _super with { Immunities = x });
        Option("Glow Stick · emits radiation", _super.Glow, x => _super = _super with { Glow = x },
            !bionic && catalog.GetTraitsFor(null, _session.ActiveDlcs).Any(t => t.Id == "GlowStick"));
        config.Children.Add(numbers);
        config.Children.Add(acquisition);
        config.Children.Add(Detail("Grants cost no points or morale and hide hearts. Learning spends points and applies aptitude bonuses and tier costs. XP stays unchanged."));
        config.Children.Add(toggles);
        config.Children.Add(summary);
        config.Children.Add(new Expander { Header = "Inspect traits, effects and modifier values", Content = details });
        Summarize();
        SuperPanel.Children.Add(new SectionCard("Super settings",
            "Used for the selected duplicant, adds and roster actions. Levels and aptitudes are minimums. Unchecked options leave existing values alone.", config));

        var live = new StackPanel();
        void LiveSwitch(string tag, string label)
        {
            var box = new CheckBox { Content = label, Margin = new Thickness(0, 3, 0, 4),
                IsChecked = DuplicantModifiers.HasTag(dupe, tag, false), ToolTip = tag };
            box.Click += (_, _) => RunSuper(() =>
            {
                DuplicantModifiers.SetTag(save, dupe, tag, false, box.IsChecked == true);
                _session.NotifyMutated("Updated the selected duplicant’s mod tag. Reload the edited copy in ONI with OniStudio Live enabled.");
            });
            live.Children.Add(box);
        }
        LiveSwitch(LivePowerTags.Invincible, "Invincible health state on spawn");
        LiveSwitch(LivePowerTags.Breath, "Unlimited breath without consuming gas");
        LiveSwitch(LivePowerTags.LifeSupport, "Full life support · includes breath and resets stress, hunger, fatigue and bladder");
        LiveSwitch(LivePowerTags.Thermal, "Suppress external scalding and extreme cold checks");
        live.Children.Add(Detail("Direct death events, body temperature, bionic tank contents and batteries remain separate."));
        SuperPanel.Children.Add(new SectionCard("Live powers · optional mod",
            "Experimental. Each switch edits this duplicant immediately. Requires OniStudio Live on load. The AI bridge can stay off.", live));
        SuperPanel.Children.Add(new Expander { Header = "Temperature mechanics from this installation", Content = Detail(TemperatureReport()) });
    }

    private static string TemperatureReport()
    {
        try
        {
            var t = Thermal.Value;
            string Range(float cold, float hot) => $"below {cold - 273.15:0.##} °C or above {hot - 273.15:0.##} °C";
            return $"Unmodified external damage checks · {Range(t.ColdK, t.HotK)}.\n" +
                $"Occupied cells use a {t.AverageSeconds:g} s smoothing time and a transition delay over {t.DelaySeconds:g} s. " +
                $"Vacuum and void at the origin skip the check. Damage uses {t.DamageRate:g} HP × update time, gated by over {t.DamageInterval:g} s of engine time.\n" +
                $"Atmo or jet suit · {Range(t.ColdK + t.AtmoCold, t.HotK + t.AtmoHeat)}.\n" +
                $"Lead suit · {Range(t.ColdK + t.LeadCold, t.HotK + t.LeadHeat)}.\n" +
                $"Body temperature · {Range(t.BodyColdK, t.BodyHotK)}.\n" +
                $"Cold and warm surroundings depend on heat exchange, with base thresholds of {t.ColdKw:g} and {t.WarmKw:g} kW. " +
                "FrostProof targets ColdAir. Effect immunity leaves direct temperature damage active.";
        }
        catch (Exception ex) { return $"Cannot read thermal limits. {ex.GetBaseException().Message}"; }
    }
}

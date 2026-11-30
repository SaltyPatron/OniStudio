using System.Windows.Controls;
using OniSave.Host;
using OniSave.Sim;

namespace OniStudio.Views;

public partial class CatalogWorkspace : UserControl
{
    private readonly StudioSession _session;

    public CatalogWorkspace(StudioSession session)
    {
        InitializeComponent();
        _session = session;
        _session.SaveChanged += Refresh;
    }

    public void Refresh()
    {
        if (_session == null || CategoryBox == null || CatalogList == null || QueryBox == null) return;
        string cat = (CategoryBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Elements";
        string q = QueryBox.Text.Trim();
        GameCatalog c = _session.Catalog;

        IEnumerable<string> rows = cat switch
        {
            "Elements" => _session.Elements.Members.OrderBy(m => m.Kind).ThenBy(m => m.Name)
                .Select(m => $"{m.Name}  [{m.Kind}]  •  Safe: {ElementThermalPhysics.ComputeStableTemperatureK(m) - 273.15f:0.#} °C  •  Range: {ElementThermalPhysics.FormatRangeCelsius(m)}  •  SHC {m.SpecificHeatCapacity:0.##}"),
            "Skills (Model & DLC)" => c.SkillInfos
                .Select(s => $"{c.DisplayOf(s.Id)}  •  Group={s.SkillGroup}  •  Model={s.RequiredDuplicantModel}  •  Tier {s.Tier + 1}" +
                             (s.RequiredDlcIds.Count > 0 ? $"  •  ReqDLC=[{string.Join(",", s.RequiredDlcIds)}]" : "") +
                             (s.Deprecated ? "  •  [DEPRECATED]" : "")),
            "Personalities (CSV)" => c.PersonalitySpecs
                .Select(p => $"{p.Name} ({p.Id})  [{p.Model}]  •  Gender={p.Gender}  •  Head={p.HeadShape} Mouth={p.Mouth} Eyes={p.Eyes} Hair={p.Hair} Body={p.Body}" +
                             (string.IsNullOrEmpty(p.RequiredDlcId) ? "" : $"  •  DLC={p.RequiredDlcId}")),
            "Clothing Blueprints" => c.ClothingItems
                .Select(cl => $"{c.LabelOf(cl.Id)} ({cl.Id})  [{cl.Category}]  •  Anim={cl.AnimFile}"),
            "Bionic Boosters" => c.BionicBoosters
                .Select(b => $"{c.LabelOf(b)}  ({b})"),
            "Traits" => c.Traits.OrderBy(t => t.Group).ThenBy(t => t.Label)
                .Select(t => $"{t.Label} ({t.Id})  [{t.Group}]" +
                             (t.RequiredDlcIds?.Count > 0 ? $"  •  DLC=[{string.Join(",", t.RequiredDlcIds)}]" : "")),
            "Geyser Physics" => c.GeyserSpecs.Count > 0
                ? c.GeyserSpecs.Select(g => $"{c.DisplayOf(g.Id)}  •  {_session.Elements.NameOf(g.ElementHash)} @ {g.TemperatureK - 273.15f:0.#} °C  •  Rate {g.MinRatePerCycle:N0}..{g.MaxRatePerCycle:N0} g/s  •  MaxP {g.MaxPressure:0.#} kg")
                : c.Geysers.Select(g => $"{c.DisplayOf(g)}  •  Anim={(c.TryGetPrefabAnim("GeyserGeneric_" + g, out string a) ? a : "-")}"),
            "Techs" => c.Techs.Select(t => c.DisplayOf(t)),
            _ => c.Prefabs.Select(p => $"{c.DisplayOf(p.Id)}  [{p.Category}]  •  Anim={p.AnimName ?? "-"}"),
        };

        if (!string.IsNullOrEmpty(q))
        {
            rows = rows.Where(r => r.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        List<string> list = rows.ToList();
        CatalogList.ItemsSource = list;
        CountText.Text = $"{list.Count:N0} items harvested directly from local ONI install";
    }

    private void FilterChanged(object sender, System.Windows.RoutedEventArgs e) => Refresh();
}

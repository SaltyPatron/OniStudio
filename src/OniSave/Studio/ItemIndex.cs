using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;

namespace OniSave.Studio;

/// <summary>Combine installed definitions with discoveries specific to one colony, without modifying the catalog.</summary>
public sealed class ItemIndex
{
    private readonly Dictionary<string, HashSet<string>> _groups = new(StringComparer.Ordinal);
    public IReadOnlyList<string> Categories { get; }
    public IReadOnlyCollection<string> Groups(string id) => _groups.TryGetValue(id, out var groups) ? groups : [];
    public bool Matches(string id, string category) => category == "All" || Groups(id).Contains(category);

    public ItemIndex(GameCatalog catalog, ElementCatalog elements, ColonySave? save)
    {
        HashSet<string> For(string id)
        {
            if (!_groups.TryGetValue(id, out var set)) _groups[id] = set = new(StringComparer.Ordinal);
            return set;
        }

        void Tag(string id, string tag)
        {
            if (!catalog.ResourceCategories.TryGetValue(tag, out string? label)) return;
            var groups = For(id);
            groups.Add("ONI · " + label);
            switch (tag)
            {
                case "Edible": groups.Add("Food"); break;
                case "CookingIngredient": groups.Add("Ingredients"); break;
                case "Medicine" or "MedicalSupplies": groups.Add("Medical Supplies"); break;
                case "Seed": groups.Add("Plant Seed"); break;
                case "Egg": groups.Add("Critter Egg"); break;
                case "BagableCreature" or "SwimmingCreature": groups.Add("Critter"); break;
            }
        }

        foreach (var prefab in catalog.Prefabs)
        {
            For(prefab.Id).UnionWith(prefab.Groups ?? [prefab.Category]);
            foreach (string tag in prefab.ResourceTags ?? []) Tag(prefab.Id, tag);
        }
        foreach (var material in elements.Members.Where(m => m.Kind is "Gas" or "Liquid" or "Solid"))
        {
            For(material.Name).Add(material.Kind);
            Tag(material.Name, material.Category);
        }
        // DiscoveredCategories also contains diets keyed by specific critter IDs.
        // Only GameTags.AllCategories keys are resource groups.
        if (save != null && SaveContext.GetSaveGameComponent(save, "DiscoveredResources")?.Find("DiscoveredCategories") is KMap discovered)
        {
            foreach (var pair in discovered.Entries)
            {
                if (pair.Key is not KObj key || key.Find("name") is not KText { Value: string tag }
                    || pair.Value is not KSequence items || !catalog.ResourceCategories.ContainsKey(tag)) continue;
                foreach (var item in items.Items.OfType<KObj>())
                    if (item.Find("name") is KText { Value: string id }) Tag(id, tag);
            }
        }
        Categories = catalog.ItemGroups.Concat(_groups.Values.SelectMany(set => set).Order(StringComparer.Ordinal)).Distinct().ToArray();
    }
}

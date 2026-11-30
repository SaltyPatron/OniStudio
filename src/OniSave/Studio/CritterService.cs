using OniSave.Format;
using OniSave.Host;
using OniSave.Save;

namespace OniSave.Studio;

public sealed record CritterRecord(
    string PrefabId,
    string DisplayName,
    bool IsTame,
    float AgeCycles,
    float CaloriesKcal,
    float Happiness,
    int X,
    int Y,
    GameObjectRecord Object,
    PrefabGroup Group);

public sealed record EggRecord(
    string PrefabId,
    string DisplayName,
    float IncubationPercent,
    int X,
    int Y,
    GameObjectRecord Object,
    PrefabGroup Group);

/// <summary>
/// Inspects, tames, rejuvenates, feeds, hatches, and culls colony critters and eggs across all asteroids.
/// </summary>
public static class CritterService
{
    public static List<CritterRecord> GetCritters(ColonySave save, GameCatalog catalog)
    {
        var list = new List<CritterRecord>();
        foreach (PrefabGroup group in save.Body.Groups)
        {
            foreach (GameObjectRecord obj in group.Objects)
            {
                if (SaveContext.FindComponent(obj, "CreatureBrain") == null) continue;

                float wildness = 100f;
                float age = 0f;
                float calories = 0f;
                float happiness = 0f;

                KObj? mods = SaveContext.FindComponent(obj, "Klei.AI.Modifiers");
                if (mods != null && save.TryBindModifiers(mods, out ModifierTail tail))
                {
                    foreach (ModifierEntry a in tail.Amounts)
                    {
                        if (a.Body?.Find("value") is not KReal r) continue;
                        switch (a.Id)
                        {
                            case "Wildness": wildness = (float)r.Value; break;
                            case "Age": age = (float)r.Value; break;
                            case "Calories": calories = (float)(r.Value / 1000.0); break;
                            case "Happiness": happiness = (float)r.Value; break;
                        }
                    }
                }

                list.Add(new CritterRecord(
                    group.Name,
                    catalog.LabelOf(group.Name),
                    wildness <= 0.01f,
                    age,
                    calories,
                    happiness,
                    (int)Math.Floor(obj.X),
                    (int)Math.Floor(obj.Y),
                    obj,
                    group));
            }
        }

        return list.OrderBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.IsTame ? 0 : 1).ToList();
    }

    public static List<EggRecord> GetEggs(ColonySave save, GameCatalog catalog)
    {
        var list = new List<EggRecord>();
        foreach (PrefabGroup group in save.Body.Groups)
        {
            foreach (GameObjectRecord obj in group.Objects)
            {
                bool isEgg = group.Name.EndsWith("Egg", StringComparison.Ordinal)
                    || obj.Components.Any(c => c.TypeName.Contains("Incubation", StringComparison.OrdinalIgnoreCase));
                if (!isEgg) continue;

                float incubation = 0f;
                KObj? mods = SaveContext.FindComponent(obj, "Klei.AI.Modifiers");
                if (mods != null && save.TryBindModifiers(mods, out ModifierTail tail))
                {
                    ModifierEntry? inc = tail.Amounts.FirstOrDefault(a => a.Id == "Incubation");
                    if (inc?.Body?.Find("value") is KReal r) incubation = (float)r.Value;
                }

                list.Add(new EggRecord(
                    group.Name,
                    catalog.LabelOf(group.Name),
                    incubation,
                    (int)Math.Floor(obj.X),
                    (int)Math.Floor(obj.Y),
                    obj,
                    group));
            }
        }

        return list.OrderBy(e => e.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static bool SetEggIncubation(ColonySave save, GameObjectRecord egg, float percent)
    {
        KObj? mods = SaveContext.FindComponent(egg, "Klei.AI.Modifiers");
        if (mods == null || !save.TryBindModifiers(mods, out ModifierTail tail)) return false;

        foreach (ModifierEntry a in tail.Amounts)
        {
            if (a.Id == "Incubation" && a.Body?.Find("value") is KReal r)
            {
                r.Value = Math.Clamp(percent, 0f, 99.5f);
                return true;
            }
        }

        return false;
    }

    public static bool DeleteEgg(EggRecord egg) =>
        egg.Group.Objects.Remove(egg.Object);

    public static bool TameAndFeed(ColonySave save, GameObjectRecord critter)
    {
        KObj? mods = SaveContext.FindComponent(critter, "Klei.AI.Modifiers");
        if (mods == null || !save.TryBindModifiers(mods, out ModifierTail tail)) return false;

        foreach (ModifierEntry a in tail.Amounts)
        {
            if (a.Body?.Find("value") is not KReal r) continue;
            switch (a.Id)
            {
                case "Wildness": r.Value = 0f; break;
                case "Calories": if (r.Value < 1_000_000f) r.Value = 2_000_000f; break;
                case "Happiness": r.Value = Math.Max(r.Value, 10f); break;
                case "HitPoints": r.Value = Math.Max(r.Value, 100f); break;
            }
        }

        return true;
    }

    public static bool ResetAge(ColonySave save, GameObjectRecord critter)
    {
        KObj? mods = SaveContext.FindComponent(critter, "Klei.AI.Modifiers");
        if (mods == null || !save.TryBindModifiers(mods, out ModifierTail tail)) return false;

        foreach (ModifierEntry a in tail.Amounts)
        {
            if (a.Id == "Age" && a.Body?.Find("value") is KReal r)
            {
                r.Value = 0f;
                return true;
            }
        }

        return false;
    }

    public static bool DeleteCritter(CritterRecord critter) =>
        critter.Group.Objects.Remove(critter.Object);

    public static int CullWildCritters(ColonySave save, GameCatalog catalog, string? prefabFilter = null)
    {
        List<CritterRecord> wilds = GetCritters(save, catalog)
            .Where(c => !c.IsTame && (string.IsNullOrEmpty(prefabFilter) || c.PrefabId.Equals(prefabFilter, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        int removed = 0;
        foreach (CritterRecord c in wilds)
        {
            if (c.Group.Objects.Remove(c.Object)) removed++;
        }

        return removed;
    }
}

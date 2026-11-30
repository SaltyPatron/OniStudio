using OniSave.Format;
using OniSave.Host;
using OniSave.Save;

namespace OniSave.Studio;

public sealed record AsteroidSummary(
    int WorldId,
    string DisplayName,
    string WorldTemplate,
    int Width,
    int Height,
    int OffsetX,
    int OffsetY,
    bool IsStartWorld,
    bool IsDiscovered,
    List<string> WorldTraits,
    List<string> StoryTraits,
    int DuplicantCount,
    int GeyserCount,
    int BuildingCount,
    GameObjectRecord AsteroidObject);

public sealed record RocketSummary(
    string Name,
    string PrefabId,
    string Status,
    int X,
    int Y,
    GameObjectRecord Object);

/// <summary>
/// Spaced Out! cluster, asteroid discovery/renaming, world-trait inspection, and rocket/spacecraft queries.
/// </summary>
public static class ClusterService
{
    public static List<AsteroidSummary> GetAsteroids(ColonySave save, GameCatalog catalog)
    {
        var result = new List<AsteroidSummary>();
        PrefabGroup? astGroup = save.Body.Groups.FirstOrDefault(g => g.Name == "Asteroid");
        if (astGroup == null) return result;

        IReadOnlyList<GameObjectRecord> dupes = DuplicantService.GetDuplicants(save);
        List<GeyserRecord> geysers = GeyserService.GetGeysers(save, catalog);
        List<ColonyWorld> worlds = ColonyWorlds.Read(save);
        var worldNameById = worlds.ToDictionary(w => w.Id, w => w.Name);

        foreach (GameObjectRecord ast in astGroup.Objects)
        {
            KObj? wc = SaveContext.FindComponent(ast, "WorldContainer");
            if (wc == null) continue;

            int id = (int)((wc.Find("id") as KNumber)?.Signed ?? -1);
            bool isStart = (wc.Find("isStartWorld") as KBool)?.Value == true;
            bool isDiscovered = (wc.Find("isDiscovered") as KBool)?.Value == true;
            string worldTemplate = (wc.Find("worldName") as KText)?.Value ?? "";
            string overrideName = (wc.Find("overrideName") as KText)?.Value ?? "";

            int ox = 0, oy = 0, w = 0, h = 0;
            if (wc.Find("worldOffset") is KVec off && off.Components.Length >= 2)
            {
                ox = (int)off.Components[0];
                oy = (int)off.Components[1];
            }

            if (wc.Find("worldSize") is KVec sz && sz.Components.Length >= 2)
            {
                w = (int)sz.Components[0];
                h = (int)sz.Components[1];
            }

            var worldTraits = new List<string>();
            if (wc.Find("m_worldTraitIds") is KSequence wtSeq)
            {
                foreach (KText t in wtSeq.Items.OfType<KText>())
                {
                    if (!string.IsNullOrWhiteSpace(t.Value)) worldTraits.Add(ShortTrait(t.Value));
                }
            }

            var storyTraits = new List<string>();
            if (wc.Find("m_storyTraitIds") is KSequence stSeq)
            {
                foreach (KText t in stSeq.Items.OfType<KText>())
                {
                    if (!string.IsNullOrWhiteSpace(t.Value)) storyTraits.Add(ShortTrait(t.Value));
                }
            }

            bool InBounds(float x, float y) => x >= ox && x < ox + w && y >= oy && y < oy + h;
            int dupeCount = dupes.Count(d => InBounds(d.X, d.Y));
            int geyserCount = geysers.Count(g => InBounds(g.X, g.Y));
            int bldCount = 0;
            foreach (PrefabGroup grp in save.Body.Groups)
            {
                foreach (GameObjectRecord o in grp.Objects)
                {
                    if (SaveContext.FindComponent(o, "BuildingComplete") != null && InBounds(o.X, o.Y))
                    {
                        bldCount++;
                    }
                }
            }

            string display = !string.IsNullOrWhiteSpace(overrideName)
                ? overrideName
                : (worldNameById.TryGetValue(id, out string? wn) && !string.IsNullOrWhiteSpace(wn) ? wn : ShortTrait(worldTemplate));

            result.Add(new AsteroidSummary(
                id, display, ShortTrait(worldTemplate), w, h, ox, oy,
                isStart, isDiscovered, worldTraits, storyTraits,
                dupeCount, geyserCount, bldCount, ast));
        }

        return result.OrderBy(a => a.IsStartWorld ? 0 : 1).ThenBy(a => a.WorldId).ToList();
    }

    public static bool SetAsteroidDiscovered(GameObjectRecord asteroid, bool discovered)
    {
        KObj? wc = SaveContext.FindComponent(asteroid, "WorldContainer");
        if (wc?.Find("isDiscovered") is not KBool b) return false;
        b.Value = discovered;
        if (discovered && wc.Find("discoveryTimestamp") is KReal ts && ts.Value <= 0f)
        {
            ts.Value = 1f;
        }

        return true;
    }

    public static int DiscoverAllAsteroids(ColonySave save)
    {
        PrefabGroup? astGroup = save.Body.Groups.FirstOrDefault(g => g.Name == "Asteroid");
        if (astGroup == null) return 0;
        int count = 0;
        foreach (GameObjectRecord ast in astGroup.Objects)
        {
            KObj? wc = SaveContext.FindComponent(ast, "WorldContainer");
            if (wc?.Find("isDiscovered") is KBool b && !b.Value)
            {
                b.Value = true;
                if (wc.Find("discoveryTimestamp") is KReal ts && ts.Value <= 0f) ts.Value = 1f;
                count++;
            }
        }

        return count;
    }

    public static bool RenameAsteroid(GameObjectRecord asteroid, string newName)
    {
        KObj? wc = SaveContext.FindComponent(asteroid, "WorldContainer");
        if (wc?.Find("overrideName") is not KText t) return false;
        t.Value = newName.Trim();
        return true;
    }

    public static List<RocketSummary> GetRockets(ColonySave save, GameCatalog catalog)
    {
        var rockets = new List<RocketSummary>();
        foreach (PrefabGroup group in save.Body.Groups)
        {
            foreach (GameObjectRecord obj in group.Objects)
            {
                KObj? craft = SaveContext.FindComponent(obj, "Clustercraft");
                if (craft == null) continue;
                string name = (craft.Find("m_name") as KText)?.Value
                    ?? (SaveContext.FindComponent(obj, "UserNameable")?.Find("savedName") as KText)?.Value
                    ?? catalog.LabelOf(group.Name);
                string status = (craft.Find("status") as KEnum)?.Summarize() ?? "Docked / Ready";
                rockets.Add(new RocketSummary(name, group.Name, status, (int)Math.Floor(obj.X), (int)Math.Floor(obj.Y), obj));
            }
        }

        return rockets;
    }

    private static string ShortTrait(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        int slash = raw.LastIndexOf('/');
        return slash >= 0 && slash + 1 < raw.Length ? raw[(slash + 1)..] : raw;
    }
}

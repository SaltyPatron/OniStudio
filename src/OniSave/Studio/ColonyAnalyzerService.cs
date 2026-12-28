using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;

namespace OniSave.Studio;

public sealed record ResourceAuditRow(
    int ElementHash,
    string ElementName,
    string DisplayName,
    string Kind,
    double LooseDebrisKg,
    double StoredKg,
    double WorldTilesKg,
    int LooseObjectCount,
    int LargestPileX,
    int LargestPileY)
{
    public double ItemTotalKg => LooseDebrisKg + StoredKg;

    public double GrandTotalKg => LooseDebrisKg + StoredKg + WorldTilesKg;
}

public sealed record BuildingGroupRow(
    string PrefabId,
    string DisplayName,
    int ElementHash,
    string ElementName,
    int Count,
    int DamagedCount,
    int DisabledCount,
    bool SupportsEnableToggle,
    int SampleX,
    int SampleY);

/// <summary>
/// Colony-wide material inventory audit (debris, storage, and world tiles), loose debris cleanup,
/// conduit flushing, and bulk building material swap / repair / enable tools.
/// </summary>
public static class ColonyAnalyzerService
{
    public static List<ResourceAuditRow> GetResourceSummary(
        ColonySave save,
        ElementCatalog elements,
        GameCatalog catalog,
        SimGrid? grid = null,
        ColonyWorld? world = null)
    {
        var looseKg = new Dictionary<int, double>();
        var storedKg = new Dictionary<int, double>();
        var tileKg = new Dictionary<int, double>();
        var looseCount = new Dictionary<int, int>();
        var largest = new Dictionary<int, (double Mass, int X, int Y)>();

        void AddLoose(int hash, float mass, float x, float y)
        {
            if (hash == 0 || mass <= 0f) return;
            looseKg[hash] = looseKg.GetValueOrDefault(hash) + mass;
            looseCount[hash] = looseCount.GetValueOrDefault(hash) + 1;
            if (!largest.TryGetValue(hash, out var cur) || mass > cur.Mass)
            {
                largest[hash] = (mass, (int)Math.Floor(x), (int)Math.Floor(y));
            }
        }

        void AddStored(int hash, float mass, float x, float y)
        {
            if (hash == 0 || mass <= 0f) return;
            storedKg[hash] = storedKg.GetValueOrDefault(hash) + mass;
            if (!largest.ContainsKey(hash))
            {
                largest[hash] = (mass, (int)Math.Floor(x), (int)Math.Floor(y));
            }
        }

        foreach (PrefabGroup group in save.Body.Groups)
        {
            if (group.Objects.Count == 0) continue;
            bool isElementGroup = elements.TryGet(group.Name, out _);

            foreach (GameObjectRecord obj in group.Objects)
            {
                if (isElementGroup && SaveContext.FindComponent(obj, "Pickupable") != null && SaveContext.FindComponent(obj, "BuildingComplete") == null)
                {
                    (int h, float m, _) = InventoryService.ReadPrimaryElement(obj);
                    AddLoose(h, m, obj.X, obj.Y);
                }

                foreach (ComponentRecord comp in obj.Components)
                {
                    if (comp.TypeName == "Storage" && comp.Body is KObj storageObj && save.TryBindStorage(storageObj, out List<StoredItem> items))
                    {
                        foreach (StoredItem item in items)
                        {
                            if (elements.TryGet(item.Tag, out _))
                            {
                                (int h, float m, _) = InventoryService.ReadPrimaryElement(item.Object);
                                AddStored(h, m, obj.X, obj.Y);
                            }
                        }
                    }
                }
            }
        }

        // Aggregate world tile mass on the active asteroid (or full sim grid if world is null)
        if (grid != null)
        {
            int x0 = world?.SimX ?? 0;
            int y0 = world?.SimY ?? 0;
            int w = world?.Width ?? grid.Width;
            int h = world?.Height ?? grid.Height;
            int ox = world != null ? ColonyWorlds.WorldOriginX(world) : 0;
            int oy = world != null ? ColonyWorlds.WorldOriginY(world) : 0;
            for (int cy = 0; cy < h; cy++)
            {
                int sy = y0 + cy;
                if ((uint)sy >= (uint)grid.Height) continue;
                for (int cx = 0; cx < w; cx++)
                {
                    int sx = x0 + cx;
                    if ((uint)sx >= (uint)grid.Width) continue;
                    int idx = grid.Index(sx, sy);
                    int elemHash = grid.Element(idx);
                    float mass = grid.Mass(idx);
                    if (mass <= 0f || elemHash == 0) continue;
                    tileKg[elemHash] = tileKg.GetValueOrDefault(elemHash) + mass;
                    if (!largest.ContainsKey(elemHash))
                    {
                        largest[elemHash] = (mass, ox + cx, oy + cy);
                    }
                }
            }
        }

        var allHashes = new HashSet<int>(looseKg.Keys);
        allHashes.UnionWith(storedKg.Keys);
        allHashes.UnionWith(tileKg.Keys);

        var rows = new List<ResourceAuditRow>(allHashes.Count);
        foreach (int hash in allHashes)
        {
            string name = elements.NameOf(hash);
            string kind = elements.KindOf(hash);
            if (kind is not ("Solid" or "Liquid" or "Gas")) continue;
            string display = catalog.LabelOf(name);
            var pos = largest.GetValueOrDefault(hash);
            rows.Add(new ResourceAuditRow(
                hash,
                name,
                display,
                kind,
                looseKg.GetValueOrDefault(hash),
                storedKg.GetValueOrDefault(hash),
                tileKg.GetValueOrDefault(hash),
                looseCount.GetValueOrDefault(hash),
                pos.X,
                pos.Y));
        }

        return rows.OrderByDescending(r => r.ItemTotalKg > 0 ? 1 : 0)
            .ThenByDescending(r => r.ItemTotalKg)
            .ThenByDescending(r => r.WorldTilesKg)
            .ThenBy(r => r.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static int DeleteLooseDebrisOfElement(ColonySave save, int elementHash)
    {
        int removed = 0;
        var elements = ElementCatalog.Load();
        foreach (PrefabGroup group in save.Body.Groups)
        {
            if (!elements.TryGet(group.Name, out var material) || material.Hash != elementHash) continue;
            for (int i = group.Objects.Count - 1; i >= 0; i--)
            {
                GameObjectRecord obj = group.Objects[i];
                if (SaveContext.FindComponent(obj, "Pickupable") == null
                    || SaveContext.FindComponent(obj, "BuildingComplete") != null
                    || SaveContext.FindComponent(obj, "MinionIdentity") != null
                    || SaveContext.FindComponent(obj, "Edible") != null)
                {
                    continue;
                }

                (int h, _, _) = InventoryService.ReadPrimaryElement(obj);
                if (h == elementHash)
                {
                    group.Objects.RemoveAt(i);
                    removed++;
                }
            }
        }

        return removed;
    }

    public static int EmptyConduitFlow(ColonySave save, bool liquid)
    {
        string fieldName = liquid ? "liquidConduitFlow" : "gasConduitFlow";
        if (save.Body.GameData.Find(fieldName) is not KObj flow) return 0;

        int cleared = 0;
        if (flow.Find("serializedIdx") is KPod idxPod && idxPod.Count > 0)
        {
            cleared = Math.Max(cleared, idxPod.Count);
            idxPod.Count = 0;
            idxPod.Raw = [];
        }

        if (flow.Find("versionedSerializedContents") is KSequence vSeq && vSeq.Items.Count > 0)
        {
            cleared = Math.Max(cleared, vSeq.Items.Count);
            vSeq.Items.Clear();
        }

        if (flow.Find("serializedContents") is KSequence cSeq && cSeq.Items.Count > 0)
        {
            cleared = Math.Max(cleared, cSeq.Items.Count);
            cSeq.Items.Clear();
        }

        return cleared;
    }

    public static List<BuildingGroupRow> GetBuildingGroups(ColonySave save, ElementCatalog elements, GameCatalog catalog)
    {
        var rows = new List<BuildingGroupRow>();
        foreach (PrefabGroup group in save.Body.Groups)
        {
            if (group.Objects.Count == 0) continue;
            var buildings = group.Objects.Where(o => SaveContext.FindComponent(o, "BuildingComplete") != null).ToList();
            if (buildings.Count == 0) continue;

            foreach (var bucket in buildings.GroupBy(b => InventoryService.ReadPrimaryElement(b).ElementHash))
            {
                List<GameObjectRecord> items = bucket.ToList();
                int elemHash = bucket.Key;
                string elemName = elemHash != 0 ? elements.NameOf(elemHash) : "None";
                int damaged = items.Count(IsBuildingDamaged);
                bool hasToggle = items.Any(o => SaveContext.FindComponent(o, "BuildingEnabledButton") != null);
                int disabled = items.Count(o =>
                    SaveContext.FindComponent(o, "BuildingEnabledButton")?.Find("buildingEnabled") is KBool b && !b.Value);
                GameObjectRecord sample = items[0];
                rows.Add(new BuildingGroupRow(
                    group.Name,
                    catalog.LabelOf(group.Name),
                    elemHash,
                    elemName,
                    items.Count,
                    damaged,
                    disabled,
                    hasToggle,
                    (int)Math.Floor(sample.X),
                    (int)Math.Floor(sample.Y)));
            }
        }

        return rows.OrderByDescending(r => r.Count).ThenBy(r => r.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static int SetBuildingGroupEnabled(ColonySave save, string prefabId, int elementHash, bool enabled)
    {
        PrefabGroup? group = save.Body.Groups.FirstOrDefault(g => g.Name.Equals(prefabId, StringComparison.Ordinal));
        if (group == null) return 0;

        int updated = 0;
        foreach (GameObjectRecord obj in group.Objects)
        {
            if (SaveContext.FindComponent(obj, "BuildingComplete") == null) continue;
            if (InventoryService.ReadPrimaryElement(obj).ElementHash != elementHash) continue;
            if (SaveContext.FindComponent(obj, "BuildingEnabledButton") is KObj beb)
            {
                if (beb.Find("buildingEnabled") is KBool be) be.Value = enabled;
                if (beb.Find("queuedToggle") is KBool qt) qt.Value = false;
                updated++;
            }
        }

        return updated;
    }

    public static int SwapBuildingMaterial(ColonySave save, string prefabId, int fromElementHash, int toElementHash)
    {
        if (toElementHash == 0 || fromElementHash == toElementHash) return 0;
        int swapped = 0;
        PrefabGroup? group = save.Body.Groups.FirstOrDefault(g => g.Name.Equals(prefabId, StringComparison.Ordinal));
        if (group == null) return 0;

        foreach (GameObjectRecord obj in group.Objects)
        {
            if (SaveContext.FindComponent(obj, "BuildingComplete") == null) continue;
            if (SaveContext.FindComponent(obj, "PrimaryElement") is KObj pe && pe.Find("ElementID") is KEnum ke && ke.Value == fromElementHash)
            {
                ke.Value = toElementHash;
                swapped++;
            }
        }

        return swapped;
    }

    public static int RepairAllBuildings(ColonySave save)
    {
        int repaired = 0;
        foreach (PrefabGroup group in save.Body.Groups)
        {
            foreach (GameObjectRecord obj in group.Objects)
            {
                if (SaveContext.FindComponent(obj, "BuildingComplete") == null) continue;
                if (SaveContext.FindComponent(obj, "BuildingHP") is KObj hp && hp.Find("hitpoints") is KNumber cur)
                {
                    int current = (int)cur.Signed;
                    if (current is > 0 and < 100)
                    {
                        cur.Bits = 100;
                        repaired++;
                    }
                }
            }
        }

        return repaired;
    }

    private static bool IsBuildingDamaged(GameObjectRecord obj)
    {
        if (SaveContext.FindComponent(obj, "BuildingHP") is KObj hp && hp.Find("hitpoints") is KNumber cur)
        {
            int val = (int)cur.Signed;
            return val is > 0 and < 100;
        }

        return false;
    }
}

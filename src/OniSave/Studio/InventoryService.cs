using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;

namespace OniSave.Studio;

public sealed record StorageContainerInfo(
    string PrefabId,
    string DisplayName,
    int ItemCount,
    float X,
    float Y,
    GameObjectRecord Object);

/// <summary>
/// Pocket and world item synthesis, storage container injection, element read/write, and loose debris consolidation.
/// </summary>
public static class InventoryService
{
    public static List<StorageContainerInfo> GetStorageContainers(ColonySave save, GameCatalog catalog)
    {
        var list = new List<StorageContainerInfo>();
        foreach (PrefabGroup group in save.Body.Groups)
        {
            if (group.Name is SaveContext.OrganicModel or SaveContext.BionicModel
                || group.Name.Contains("Plant", StringComparison.OrdinalIgnoreCase)
                || group.Name.Contains("Flower", StringComparison.OrdinalIgnoreCase)
                || group.Name.Contains("Tree", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (GameObjectRecord obj in group.Objects)
            {
                // Skip non-building entities; only surface real storage containers (RationBox, StorageLocker, Refrigerator, etc.)
                if (SaveContext.FindComponent(obj, "BuildingComplete") == null) continue;
                List<StoredItem> items = GetPocketItems(save, obj);
                if (BoundItems(save, obj) == null) continue;

                string customName = StripRichText((SaveContext.FindComponent(obj, "UserNameable")?.Find("savedName") as KText)?.Value);
                string label = !string.IsNullOrWhiteSpace(customName) ? customName : catalog.LabelOf(group.Name);
                list.Add(new StorageContainerInfo(group.Name, label, items.Count, obj.X, obj.Y, obj));
            }
        }

        return list.OrderBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.X).ToList();
    }

    private static string StripRichText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var sb = new System.Text.StringBuilder(raw.Length);
        bool inTag = false;
        foreach (char ch in raw)
        {
            if (ch == '<') inTag = true;
            else if (ch == '>') inTag = false;
            else if (!inTag) sb.Append(ch);
        }

        return sb.ToString().Trim();
    }

    public static float ResolveSafeTemperatureK(
        ElementCatalog elements,
        string tagOrElement,
        TemperatureMode mode = TemperatureMode.StableRoomTemp,
        float customK = ElementThermalPhysics.RoomTempK)
    {
        if (elements.TryGet(tagOrElement, out ElementMember em))
        {
            return ElementThermalPhysics.ResolveTemperatureK(em, mode, customK);
        }

        return mode == TemperatureMode.Custom ? Math.Clamp(customK, 1f, 9999f) : ElementThermalPhysics.RoomTempK;
    }

    public static List<StoredItem> GetPocketItems(ColonySave save, GameObjectRecord owner)
    {
        return BoundItems(save, owner) ?? [];
    }

    internal static List<StoredItem>? BoundItems(ColonySave save, GameObjectRecord owner)
    {
        foreach (ComponentRecord comp in owner.Components)
        {
            if (comp.TypeName == "Storage" && comp.Body is KObj storageObj && save.TryBindStorage(storageObj, out List<StoredItem> items))
            {
                return items;
            }
        }

        return null;
    }

    public static (int ElementHash, float Units, float Temperature) ReadPrimaryElement(GameObjectRecord record)
    {
        KObj? pe = SaveContext.FindComponent(record, "PrimaryElement");
        if (pe == null) return (0, 1f, 293.15f);

        int elem = (pe.Find("ElementID") as KEnum)?.Value ?? 0;
        float temp = (pe.Find("_Temperature") as KReal)?.Value is double t ? (float)t : 293.15f;
        float units = (pe.Find("Units") as KReal)?.Value is double u ? (float)u : 1f;
        return (elem, units, temp);
    }

    public static void WritePrimaryElement(GameObjectRecord record, int? elementHash, float? mass, float? temperature, bool clearDisease = true)
    {
        KObj? pe = SaveContext.FindComponent(record, "PrimaryElement");
        if (pe == null) return;

        if (elementHash is int eh && eh != 0 && pe.Find("ElementID") is KEnum ke) ke.Value = eh;
        if (mass is float m && pe.Find("Units") is KReal u)
        {
            if (!float.IsFinite(m) || m <= 0) throw new ArgumentOutOfRangeException(nameof(mass), "Enter a positive finite quantity.");
            u.Value = m;
        }
        if (temperature is float t && pe.Find("_Temperature") is KReal tr) tr.Value = Math.Clamp(t, 1f, 9999f);

        if (clearDisease)
        {
            if (pe.Find("diseaseCount") is KNumber dc) dc.Bits = 0;
            if (pe.Find("diseaseID") is KObj dhs && dhs.Find("hash") is KNumber dh) dh.Bits = 0;
        }
    }

    public static IReadOnlyList<string> GetSpawnablePrefabs(ColonySave save, ElementCatalog elements, GameCatalog? catalog = null)
    {
        catalog ??= GameCatalog.Load();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (GameCatalog.PrefabInfo prefab in catalog.Prefabs)
        {
            if (!string.IsNullOrWhiteSpace(prefab.Id)) names.Add(prefab.Id);
        }

        foreach (PrefabGroup group in save.Body.Groups)
        {
            if (group.Objects.Count == 0
                || group.Name is "SaveGame" or "Asteroid" or "MinionAssignablesProxy"
                || group.Name.StartsWith("HarvestableSpacePOI", StringComparison.Ordinal)
                || group.Name.StartsWith("ArtifactSpacePOI", StringComparison.Ordinal))
            {
                continue;
            }

            names.Add(group.Name);
        }

        foreach (StoredItem stored in EnumerateStoredItems(save))
        {
            if (!string.IsNullOrWhiteSpace(stored.Tag)) names.Add(stored.Tag);
        }

        foreach (ElementMember member in elements.Members)
        {
            if (member.Kind is "Solid" or "Liquid" or "Gas" && member.Name is not ("Vacuum" or "Void" or "COMPOSITION"))
            {
                names.Add(member.Name);
            }
        }

        return names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static string ResolveSpawnTag(ColonySave save, ElementCatalog elements, string tagOrElement)
    {
        string clean = tagOrElement.Trim();
        if (elements.TryGet(clean, out ElementMember el)) return el.Name;
        if (save.Body.Groups.FirstOrDefault(g => g.Name.Equals(clean, StringComparison.OrdinalIgnoreCase)) is PrefabGroup grp) return grp.Name;

        GameCatalog catalog = GameCatalog.Load();
        if (catalog.Prefabs.FirstOrDefault(p => p.Id.Equals(clean, StringComparison.OrdinalIgnoreCase)) is { Id.Length: > 0 } pInfo)
        {
            return pInfo.Id;
        }

        return clean;
    }

    public static GameObjectRecord? CreateItemInstance(
        ColonySave save,
        ElementCatalog elements,
        string tagOrElement,
        float mass,
        float temperatureKelvin,
        float x,
        float y)
    {
        if (!float.IsFinite(mass) || mass <= 0 || !float.IsFinite(temperatureKelvin)) return null;
        var info = GameCatalog.Load().Prefab(tagOrElement);
        PrefabGroup? exactGroup = save.Body.Groups.FirstOrDefault(g => g.Name.Equals(tagOrElement, StringComparison.OrdinalIgnoreCase) && g.Objects.Count > 0);
        GameObjectRecord? clone = null;
        int? elementOverride = null;

        if (info.Bank is { } bank)
        {
            if (info.Material == null || !elements.TryGet(info.Material, out var material)) return null;
            InstalledTemplates.Ensure(save.Templates, bank.Component);
            var state = InstalledTemplates.Create(save.Templates, bank.Component);
            void Set(string name, float amount)
            {
                if (state.Find(name) is not KReal value) throw new SaveFormatException($"Missing {bank.Component}.{name}.");
                value.Value = amount;
            }
            Set("charge", bank.ChargeJ);
            Set("currentHealth", bank.Health);
            Set("timeSincePowerDrawn", bank.LastDrawSeconds);
            if (bank.LifetimeSeconds is float lifetime) Set("lifetimeRemaining", lifetime);
            var fresh = CreateSyntheticElementRecord(save, material.Hash, mass, temperatureKelvin, x, y);
            fresh.Components.Add(new ComponentRecord { TypeName = state.TypeName, Body = state });
            return fresh;
        }

        // Equipment is counted in pieces. Copying a donor can duplicate its wearer, tank
        // contents, durability clock and assignment. Start with a new, unassigned record.
        if (info.Equipment is { } gear)
        {
            if (!elements.TryGet(gear.Element, out var material)) return null;
            var equipment = DuplicantEquipment.NewComponent(save);
            var fresh = CreateSyntheticElementRecord(save, material.Hash, mass, temperatureKelvin, x, y);
            fresh.Components.Add(new ComponentRecord { TypeName = equipment.TypeName, Body = equipment });
            return fresh;
        }
        if (info.InGroup("Equipment / Suit")) return null;
        if (exactGroup != null)
        {
            clone = save.CopyObject(exactGroup.Objects[0], newId: true);
            if (elements.TryGet(exactGroup.Name, out ElementMember exactEl)) elementOverride = exactEl.Hash;
        }
        else if (EnumerateStoredItems(save).FirstOrDefault(s => s.Tag.Equals(tagOrElement, StringComparison.OrdinalIgnoreCase)) is StoredItem exactStored)
        {
            clone = save.CopyObject(exactStored.Object, newId: true);
            if (elements.TryGet(exactStored.Tag, out ElementMember exactEl)) elementOverride = exactEl.Hash;
        }
        else if (elements.TryGet(tagOrElement, out ElementMember elementMember))
        {
            bool wantsBottle = elementMember.Kind is "Liquid" or "Gas";
            GameObjectRecord? donorObj = null;
            if (wantsBottle)
            {
                donorObj = save.Body.Groups.FirstOrDefault(g => g.Objects.Count > 0 && IsBottleDonor(g.Objects[0]))?.Objects[0]
                    ?? EnumerateStoredItems(save).FirstOrDefault(s => IsBottleDonor(s.Object))?.Object;
            }

            donorObj ??= save.Body.Groups.FirstOrDefault(g => g.Name is "SandStone" or "Dirt" or "Granite" or "Cuprite" && g.Objects.Count > 0)?.Objects[0]
                ?? save.Body.Groups.FirstOrDefault(g => g.Objects.Count > 0 && IsSimpleOreDonor(g.Objects[0]))?.Objects[0]
                ?? EnumerateStoredItems(save).FirstOrDefault(s => IsSimpleOreDonor(s.Object))?.Object;
            if (donorObj != null)
            {
                clone = save.CopyObject(donorObj, newId: true);
                clone.Components.RemoveAll(c => c.TypeName is "DissolvingAlgae" or "Sublimates");
                elementOverride = elementMember.Hash;
            }
            else
            {
                clone = CreateSyntheticElementRecord(save, elementMember.Hash, mass, temperatureKelvin, x, y);
                elementOverride = elementMember.Hash;
            }
        }
        else if (info.Id != null && elements.TryGet(info.Material ?? "Creature", out var material))
        {
            clone = CreateSyntheticElementRecord(save, material.Hash, mass, temperatureKelvin, x, y);
        }

        if (clone == null) return null;

        clone.X = x;
        clone.Y = y;
        WritePrimaryElement(clone, elementOverride, mass, temperatureKelvin, clearDisease: true);
        return clone;
    }

    // Units belongs to PrimaryElement. Count repeats the record with distinct IDs.
    private static List<GameObjectRecord>? CreateRecords(ColonySave save, ElementCatalog elements,
        string id, float units, float kelvin, float x, float y, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var first = CreateItemInstance(save, elements, id, units, kelvin, x, y);
        if (first == null) return null;
        var objects = new List<GameObjectRecord>(count) { first };
        for (int i = 1; i < count; i++) objects.Add(save.CopyObject(first, newId: true));
        return objects;
    }

    public static bool SpawnToPockets(ColonySave save, ElementCatalog elements, GameObjectRecord owner, string tagOrElement, float mass, float temperatureKelvin, int count = 1) =>
        SpawnToStorage(save, elements, owner, tagOrElement, mass, temperatureKelvin, count);

    public static bool SpawnToStorage(ColonySave save, ElementCatalog elements, GameObjectRecord container, string tagOrElement, float mass, float temperatureKelvin, int count = 1)
    {
        var items = BoundItems(save, container);
        if (items == null) return false;
        string resolvedTag = ResolveSpawnTag(save, elements, tagOrElement);
        var objects = CreateRecords(save, elements, resolvedTag, mass, temperatureKelvin, container.X, container.Y, count);
        if (objects == null) return false;
        foreach (var obj in objects) items.Add(new StoredItem { Tag = resolvedTag, Object = obj });
        return true;
    }

    public static bool SpawnToWorld(ColonySave save, ElementCatalog elements, string tagOrElement, float mass, float temperatureKelvin, float x, float y, int count = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        string resolvedTag = ResolveSpawnTag(save, elements, tagOrElement);
        if (resolvedTag is SaveContext.OrganicModel or SaveContext.BionicModel)
        {
            for (int i = 0; i < count; i++)
            {
                GameObjectRecord? dupe = DuplicantService.SpawnNewDuplicant(save, GameCatalog.Load(), preferredModel: resolvedTag);
                if (dupe == null) return false;
                dupe.X = x;
                dupe.Y = y;
            }
            return true;
        }

        var objects = CreateRecords(save, elements, resolvedTag, mass, temperatureKelvin, x, y, count);
        if (objects == null) return false;

        PrefabGroup? group = save.Body.Groups.FirstOrDefault(g => g.Name == resolvedTag);
        if (group == null)
        {
            group = new PrefabGroup { Name = resolvedTag };
            save.Body.Groups.Add(group);
        }

        group.Objects.AddRange(objects);
        return true;
    }

    public static (int ConsolidatedGroups, int RemovedObjects) ConsolidateWorldDebris(ColonySave save)
    {
        int consolidatedGroups = 0;
        int removedObjects = 0;
        List<ColonyWorld> worlds = ColonyWorlds.Read(save);

        int WorldOf(GameObjectRecord obj)
        {
            int x = (int)Math.Floor(obj.X) + ColonyWorlds.SimBorder;
            int y = (int)Math.Floor(obj.Y) + ColonyWorlds.SimBorder;
            foreach (ColonyWorld w in worlds)
            {
                if (x >= w.SimX && y >= w.SimY && x < w.SimX + w.Width && y < w.SimY + w.Height) return w.Id;
            }

            return -1;
        }

        var elements = ElementCatalog.Load();
        foreach (PrefabGroup group in save.Body.Groups)
        {
            if (group.Objects.Count <= 1 || !elements.TryGet(group.Name, out var material) || material.Kind != "Solid") continue;

            var buckets = group.Objects.Where(o => IsSimpleOreDonor(o) && ReadPrimaryElement(o).ElementHash == material.Hash)
                .GroupBy(obj => (World: WorldOf(obj), Elem: ReadPrimaryElement(obj).ElementHash))
                .Where(g => g.Key.World >= 0 && g.Key.Elem != 0 && g.Count() > 1)
                .ToList();

            foreach (var bucket in buckets)
            {
                List<GameObjectRecord> items = bucket.ToList();
                GameObjectRecord keeper = items[0];
                double totalMass = 0;
                double weightedTemp = 0;

                foreach (GameObjectRecord item in items)
                {
                    (_, float m, float t) = ReadPrimaryElement(item);
                    if (m > 0f)
                    {
                        totalMass += m;
                        weightedTemp += (double)m * t;
                    }
                }

                if (totalMass <= 0 || totalMass > float.MaxValue || !double.IsFinite(weightedTemp)) continue;

                WritePrimaryElement(keeper, null, (float)totalMass, (float)(weightedTemp / totalMass), clearDisease: true);
                for (int i = 1; i < items.Count; i++)
                {
                    group.Objects.Remove(items[i]);
                    removedObjects++;
                }

                consolidatedGroups++;
            }
        }

        return (consolidatedGroups, removedObjects);
    }

    private static IEnumerable<StoredItem> EnumerateStoredItems(ColonySave save)
    {
        foreach (PrefabGroup group in save.Body.Groups)
        {
            foreach (GameObjectRecord obj in group.Objects)
            {
                foreach (ComponentRecord comp in obj.Components)
                {
                    if (comp.TypeName == "Storage" && comp.Body is KObj storage && save.TryBindStorage(storage, out List<StoredItem> items))
                    {
                        foreach (StoredItem item in items) yield return item;
                    }
                }
            }
        }
    }

    private static bool IsBottleDonor(GameObjectRecord record)
    {
        bool hasDumpable = false;
        bool hasPrimary = false;
        foreach (ComponentRecord c in record.Components)
        {
            if (c.TypeName == "Dumpable") hasDumpable = true;
            else if (c.TypeName == "PrimaryElement") hasPrimary = true;
            else if (c.TypeName is "MinionIdentity" or "BuildingComplete" or "Edible" or "Geyser") return false;
        }

        return hasDumpable && hasPrimary && record.Components.Count <= 12;
    }

    private static bool IsSimpleOreDonor(GameObjectRecord record)
    {
        bool hasPickup = false;
        bool hasPrimary = false;
        foreach (ComponentRecord c in record.Components)
        {
            if (c.TypeName == "Pickupable") hasPickup = true;
            else if (c.TypeName == "PrimaryElement") hasPrimary = true;
            else if (c.TypeName is "MinionIdentity" or "BuildingComplete" or "Edible" or "Geyser") return false;
        }

        return hasPickup && hasPrimary && record.Components.Count <= 11;
    }

    private static GameObjectRecord CreateSyntheticElementRecord(ColonySave save, int elementHash, float mass, float temperatureKelvin, float x, float y)
    {
        InstalledTemplates.Ensure(save.Templates, "KPrefabID", "Tag", "PrimaryElement", "HashedString");
        var prefabId = InstalledTemplates.Create(save.Templates, "KPrefabID");
        var primary = InstalledTemplates.Create(save.Templates, "PrimaryElement");
        if (prefabId.Find("InstanceID") is not KNumber id || primary.Find("ElementID") is not KEnum ||
            primary.Find("Units") is not KReal || primary.Find("_Temperature") is not KReal)
            throw new SaveFormatException("Unsupported item schema.");
        id.Bits = unchecked((uint)SaveContext.AllocateInstanceId(save));
        var record = new GameObjectRecord
        {
            X = x,
            Y = y,
            Z = -19.5f,
            RotationW = 1f,
            ScaleX = 1f,
            ScaleY = 1f,
            ScaleZ = 1f,
            Flag = 1,
        };
        record.Components.Add(new ComponentRecord { TypeName = "KPrefabID", Body = prefabId });

        record.Components.Add(new ComponentRecord { TypeName = "PrimaryElement", Body = primary });
        WritePrimaryElement(record, elementHash, mass, temperatureKelvin);
        return record;
    }
}

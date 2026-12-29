using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniStudio.Live;

internal static class StorageReadings
{
    private static IEnumerable<Tag> Choices(TreeFilterable filter)
    {
        var storage = filter.GetFilterStorage();
        if (storage == null || storage.storageFilters == null) return Array.Empty<Tag>();
        return storage.storageFilters.SelectMany(t => DiscoveredResources.Instance.GetDiscoveredResourcesFromTag(t))
            .Where(t => !filter.ForbiddenTags.Contains(t)).Distinct().OrderBy(t => t.Name, StringComparer.Ordinal);
    }

    internal static object Item(GameObject obj)
    {
        var element = obj.GetComponent<PrimaryElement>();
        var rot = obj.GetSMI<Rottable.Instance>();
        var food = obj.GetComponent<Edible>();
        int cell = Grid.PosToCell(obj);
        int above = Grid.IsValidCell(cell) ? Grid.CellAbove(cell) : -1;
        return new
        {
            id = obj.GetComponent<KPrefabID>()?.InstanceID, prefab = obj.PrefabID().Name,
            kg = element?.Mass, kelvin = element?.Temperature, germs = element?.DiseaseCount,
            disease = element != null && element.DiseaseCount > 0 ? Db.Get().Diseases[element.DiseaseIdx].Id : null,
            kcal = food == null ? (float?)null : food.Calories / 1000,
            freshness = rot == null || rot.def.spoilTime <= 0 ? (float?)null : rot.RotConstitutionPercentage,
            freshnessDeltaPerSecond = rot == null || rot.def.spoilTime <= 0 ? (float?)null :
                Db.Get().Amounts.Rot.Lookup(obj)?.GetDelta() / rot.def.spoilTime,
            preserveKelvin = rot?.PreserveTemperature, rotKelvin = rot?.RotTemperature,
            ambientKelvin = Grid.IsValidCell(cell) && Grid.Element[cell].id != SimHashes.Vacuum
                ? (float?)Grid.Temperature[cell] : null,
            cell, ambient = Grid.IsValidCell(cell) ? Grid.Element[cell].id.ToString() : null,
            overhead = Grid.IsValidCell(above) ? Grid.Element[above].id.ToString() : null,
            atmosphere = rot == null ? null : Rottable.AtmosphereQuality(rot).ToString(),
            refrigeration = rot == null ? null : Rottable.RefrigerationLevel(rot).ToString()
        };
    }

    internal static object Inspect(int cell)
    {
        var go = Grid.Objects[cell, (int)ObjectLayer.Building];
        if (go == null || go.GetComponent<BuildingComplete>() == null)
            throw new ArgumentException("Choose a completed building with storage.");
        var stores = go.GetComponents<Storage>();
        if (stores.Length == 0) throw new ArgumentException("No storage at this building.");
        var filter = go.GetComponent<TreeFilterable>();
        return new
        {
            seconds = GameClock.Instance.GetTimeAsDouble(), world = ClusterManager.Instance.activeWorldId,
            id = go.GetComponent<KPrefabID>().InstanceID, prefab = go.PrefabID().Name,
            choices = filter == null ? null : Choices(filter).Select(t => new { tag = t.Name, accepted = filter.ContainsTag(t) }).ToArray(),
            stores = stores.Select(s => new
            {
                filtered = filter != null && filter.GetFilterStorage() == s,
                storedKg = s.MassStored(), capacityKg = s.Capacity(),
                items = s.items.Where(i => i != null).Select(Item).ToArray()
            }).ToArray()
        };
    }

    internal static object Set(int cell, JObject args)
    {
        ScreenState.RequireClear();
        int id = Actions.Int(args, "id", 1, int.MaxValue);
        var go = Grid.Objects[cell, (int)ObjectLayer.Building];
        if (go == null || go.GetComponent<KPrefabID>()?.InstanceID != id || go.GetComponent<BuildingComplete>() == null)
            throw new InvalidOperationException("Storage target changed. Read storage_at again.");
        var filter = go.GetComponent<TreeFilterable>() ?? throw new ArgumentException("No storage filter on this building.");
        string tag = args.Value<string>("tag");
        bool accepted = args.Value<bool?>("accepted") ?? throw new ArgumentException("Specify accepted.");
        var match = Choices(filter).SingleOrDefault(t => t.Name == tag);
        if (!match.IsValid || match.Name != tag) throw new ArgumentException("Choose a discovered tag from storage_at.");
        bool previous = filter.ContainsTag(match);
        if (accepted) filter.AddTagToFilter(match);
        else filter.RemoveTagFromFilter(match);
        if (filter.ContainsTag(match) != accepted) throw new InvalidOperationException("Storage filter change rejected.");
        return new { id, tag, previous, accepted };
    }
}

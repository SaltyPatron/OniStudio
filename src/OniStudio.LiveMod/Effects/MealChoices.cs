using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace OniStudio.Live;

internal static class MealChoices
{
    private static IEnumerable<string> Foods() =>
        DiscoveredResources.Instance.GetDiscoveredResourcesFromTag(GameTags.Edible)
            .Where(t => Assets.TryGetPrefab(t)?.GetComponent<Edible>() != null)
            .Select(t => t.Name).OrderBy(name => name, StringComparer.Ordinal);

    private static ConsumableConsumer Diet(MinionIdentity identity)
    {
        var diet = identity.GetComponent<ConsumableConsumer>();
        if (diet == null || identity.GetSMI<RationMonitor.Instance>() == null)
            throw new ArgumentException("No food monitor for this duplicant.");
        return diet;
    }

    internal static object Read(int dupe)
    {
        var identity = EquipmentOrders.Find(dupe);
        var diet = Diet(identity);
        var food = identity.GetSMI<RationMonitor.Instance>().GetEdible();
        if (food != null && !Actions.Visible(Grid.PosToCell(food)))
            throw new InvalidOperationException("Food target outside visible world.");
        var store = food == null ? null : food.GetComponent<Pickupable>()?.storage;
        var smi = (identity.GetComponent<ChoreDriver>().GetCurrentChore() as EatChore)?.smi;
        var source = smi?.sm.ediblesource.Get(smi);
        var chunk = smi?.sm.ediblechunk.Get(smi);
        return new
        {
            seconds = GameClock.Instance.GetTimeAsDouble(), dupe,
            target = food == null ? null : StorageReadings.Item(food.gameObject),
            storageId = store == null ? (int?)null : store.GetComponent<KPrefabID>()?.InstanceID,
            eating = smi != null,
            sourceId = source == null ? (int?)null : source.GetComponent<KPrefabID>()?.InstanceID,
            chunkId = chunk == null ? (int?)null : chunk.GetComponent<KPrefabID>()?.InstanceID,
            forbidden = diet.forbiddenTagSet.Select(t => t.Name).OrderBy(t => t, StringComparer.Ordinal).ToArray(),
            foods = Foods().Select(id => new { id, allowed = diet.IsPermitted(id), restricted = diet.IsDietRestricted(id) }).ToArray(),
            observed = FeedingObserver.Read(identity)
        };
    }

    internal static object Set(int dupe, string food, bool allowed)
    {
        ScreenState.RequireClear();
        var diet = Diet(EquipmentOrders.Find(dupe));
        if (!Foods().Contains(food, StringComparer.Ordinal)) throw new ArgumentException("Choose a discovered food from meal_target.");
        if (diet.IsDietRestricted(food)) throw new ArgumentException("This food is diet restricted.");
        bool previous = diet.IsPermitted(food);
        if (previous != allowed) diet.SetPermitted(food, allowed);
        if (diet.IsPermitted(food) != allowed) throw new InvalidOperationException("Food permission rejected.");
        return new { dupe, food, previous, allowed };
    }
}

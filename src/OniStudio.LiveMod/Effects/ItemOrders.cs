using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace OniStudio.Live;

internal static class ItemOrders
{
    // The Pickupables grid entry is only the head of the list. An ID from a
    // previous frame must still be present at the same cell when we act.
    internal static IEnumerable<Pickupable> Loose(int cell)
    {
        if (Grid.Solid[cell]) yield break;
        var head = Grid.Objects[cell, (int)ObjectLayer.Pickupables];
        for (var node = head == null ? null : head.GetComponent<Pickupable>()?.objectLayerListItem;
             node != null; node = node.nextItem)
        {
            var p = node.pickupable;
            if (p != null && p.storage == null && p.cachedCell == cell && !p.KPrefabID.HasTag(GameTags.Stored))
                yield return p;
        }
    }

    internal static GameObject FindLoose(int cell, int id)
    {
        var p = Loose(cell).SingleOrDefault(v => v.KPrefabID.InstanceID == id);
        if (p == null) throw new InvalidOperationException("Target changed. Read loose_at again.");
        return p.gameObject;
    }

    // Match the selectable rows in SimpleInfoScreen, including expanded groups.
    internal static GameObject FindStored(int cell, int id)
    {
        var building = Grid.Objects[cell, (int)ObjectLayer.Building];
        if (building != null && building.GetComponent<BuildingComplete>() != null)
            foreach (var store in building.GetComponentsInChildren<IStorage>())
                if (store.ShouldShowInUI())
                    foreach (var item in store.GetItems())
                        if (item != null && item.GetComponent<KPrefabID>()?.InstanceID == id &&
                            item.GetComponent<KSelectable>() != null) return item;
        throw new InvalidOperationException("Target changed or not selectable in this building's contents.");
    }

    internal static object At(int cell)
    {
        return new
        {
            seconds = GameClock.Instance.GetTimeAsDouble(), world = ClusterManager.Instance.activeWorldId, cell,
            loose = Loose(cell).Select(p =>
            {
                var move = p.GetComponent<Movable>();
                var dest = move?.StorageProxy;
                return new
                {
                    item = StorageReadings.Item(p.gameObject), unreserved = p.UnreservedFetchAmount,
                    reserved = p.ReservedAmount, markedForMove = move != null && move.IsMarkedForMove,
                    destination = dest == null ? (int?)null : Grid.PosToCell(dest),
                    status = p.GetComponent<KSelectable>() == null ? null : Tooltips.Inspect(p.GetComponent<KSelectable>())
                };
            }).ToArray()
        };
    }

    internal static object Relocate(Game game, int source, int dest, int id)
    {
        ScreenState.RequireClear();
        if (DebugHandler.InstantBuildMode || game.SandboxModeActive)
            throw new InvalidOperationException("Normal duplicant errands required.");
        var item = FindLoose(source, id);
        var move = item.GetComponent<Movable>();
        if (move == null || !move.HasTagRequiredToMove() || move.IsMarkedForMove ||
            item.GetComponent<Pickupable>().ReservedAmount > 0 ||
            !PlayerOrders.HasMoveAction(game, item))
            throw new InvalidOperationException("Relocate To unavailable, already ordered or item reserved.");
        if (dest == source || !move.CanMoveTo(dest))
            throw new ArgumentException("Choose a different valid, non-solid destination.");
        move.MoveToLocation(dest);
        if (!move.IsMarkedForMove || move.StorageProxy == null || Grid.PosToCell(move.StorageProxy) != dest)
            throw new InvalidOperationException("Move order could not be confirmed. Read loose_at again.");
        return new { ordered = "relocate", id, source, destination = dest };
    }
}

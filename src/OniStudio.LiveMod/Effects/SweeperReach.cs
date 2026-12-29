using System;
using System.Collections.Generic;
using UnityEngine;

namespace OniStudio.Live;

internal static class SweeperReach
{
    internal static object Read(int origin, int target)
    {
        var building = Grid.Objects[origin, (int)ObjectLayer.Building];
        var arm = building == null ? null : building.GetComponent<SolidTransferArm>();
        if (arm != null && Grid.PosToCell(arm) != origin)
            throw new ArgumentException("Choose the center cell of the Auto-Sweeper.");
        if (Grid.Solid[origin]) throw new ArgumentException("Choose a non-solid center cell.");
        var spec = arm != null ? arm : Assets.GetPrefab(new Tag(SolidTransferArmConfig.ID))?.GetComponent<SolidTransferArm>();
        if (spec == null) throw new InvalidOperationException("Auto-Sweeper prefab unavailable.");

        Grid.CellToXY(origin, out int x, out int y);
        Grid.CellToXY(target, out int toX, out int toY);
        int distance = Grid.GetCellRange(origin, target);
        bool inRange = distance <= spec.pickupRange;
        bool? lineOfSight = null;
        if (inRange)
        {
            var route = new List<int>();
            Grid.CollectCellsInLine(origin, target, route);
            if (!route.TrueForAll(Actions.Visible))
                throw new ArgumentException("Line of sight crosses an undiscovered cell.");
            lineOfSight = Grid.IsPhysicallyAccessible(x, y, toX, toY, blocking_tile_visible: true);
        }
        int? armId = arm == null ? null : arm.GetComponent<KPrefabID>().InstanceID;
        var loose = new List<object>();
        foreach (var p in ItemOrders.Loose(target))
        {
            loose.Add(new
            {
                item = StorageReadings.Item(p.gameObject),
                conveyable = Assets.IsTagSolidTransferArmConveyable(p.KPrefabID.PrefabTag),
                unreserved = p.UnreservedFetchAmount,
                eligibleForArm = armId.HasValue ? (bool?)p.CouldBePickedUpByTransferArm(armId.Value) : null
            });
        }
        return new
        {
            seconds = GameClock.Instance.GetTimeAsDouble(), world = ClusterManager.Instance.activeWorldId,
            x, y, toX, toY, armId, preview = arm == null, spec.pickupRange, distance, inRange,
            lineOfSight, geometryReachable = inRange && lineOfSight == true,
            cachedReachable = arm?.IsCellReachable(target),
            operational = arm?.GetComponent<Operational>()?.IsOperational, loose
        };
    }
}

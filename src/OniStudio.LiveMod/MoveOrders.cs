using System;
using System.Collections;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace OniStudio.Live;

internal static class MoveOrders
{
    private sealed class Order
    {
        public int target;
        public string state;
        public int? cell;
        public double? seconds;
    }

    private static readonly ConditionalWeakTable<MinionIdentity, Order> orders = new();

    internal static object Last(MinionIdentity dupe) => orders.TryGetValue(dupe, out var order) ? order : null;

    internal static object Request(int dupe, int cell, bool ordered)
    {
        var identity = EquipmentOrders.Find(dupe);
        var navigator = identity.GetComponent<Navigator>();
        var monitor = navigator?.GetSMI<MoveToLocationMonitor.Instance>();
        string reason = monitor == null ? "Missing move monitor" :
            monitor.HasInvalidTagsToMove() ? "Move unavailable for this duplicant" :
            !navigator.CanReach(cell) ? "Destination unreachable" : null;
        if (ordered)
        {
            if (reason != null) throw new InvalidOperationException(reason);
            var order = new Order { target = cell, state = "ordered" };
            orders.Remove(identity);
            orders.Add(identity, order);
            monitor.MoveToLocation(cell);
            navigator.StartCoroutine(Track(identity, navigator, monitor, order));
        }
        return new { dupe, cell, reachable = reason == null, reason, ordered };
    }

    // A dupe can leave again before the next client observation. Record the cell
    // on ONI's arrival event, ignoring navigation from other chores.
    private static IEnumerator Track(MinionIdentity identity, Navigator navigator, MoveToLocationMonitor.Instance monitor, Order order)
    {
        int subscription = navigator.Subscribe((int)GameHashes.DestinationReached, _ =>
        {
            int cell = Grid.PosToCell(navigator.transform.position);
            if (cell != order.target || order.state != "ordered" || Last(identity) != order) return;
            order.state = "arrived";
            order.cell = cell;
            order.seconds = GameClock.Instance.GetTimeAsDouble();
        });
        try
        {
            while (order.state == "ordered" && Last(identity) == order &&
                monitor.targetCell == order.target && monitor.IsInsideState(monitor.sm.moving))
                yield return null;
            if (order.state == "ordered") order.state = "ended_without_confirmed_arrival";
        }
        finally
        {
            if (navigator != null) navigator.Unsubscribe(subscription);
        }
    }
}

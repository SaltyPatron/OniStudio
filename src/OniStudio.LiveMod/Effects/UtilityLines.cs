using System;
using System.Collections.Generic;
using UnityEngine;

namespace OniStudio.Live;

internal static class UtilityLines
{
    private static (IUtilityNetworkMgr manager, ObjectLayer layer) Resolve(Game game, string kind) => kind switch
    {
        "Electrical" => (game.electricalConduitSystem, ObjectLayer.WireTile),
        "Liquid" => (game.liquidConduitSystem, ObjectLayer.LiquidConduitTile),
        "Gas" => (game.gasConduitSystem, ObjectLayer.GasConduitTile),
        "Solid" => (game.solidConduitSystem, ObjectLayer.SolidConduitTile),
        "Logic" => (game.logicCircuitSystem, ObjectLayer.LogicWireTile),
        "Tube" => (game.travelTubeSystem, ObjectLayer.TravelTubeTile),
        _ => throw new ArgumentException("Specify Electrical, Liquid, Gas, Solid, Logic or Tube.")
    };

    internal static void CheckLayer(Game game, string kind, BuildingDef def)
    {
        if (def.TileLayer != Resolve(game, kind).layer)
            throw new ArgumentException("The connection kind does not match this building.");
    }

    internal static object Connect(Game game, string kind, int start, int end)
    {
        ScreenState.RequireClear();
        Grid.CellToXY(start, out int x, out int y);
        Grid.CellToXY(end, out int tx, out int ty);
        if ((x == tx) == (y == ty)) throw new ArgumentException("Select two distinct ends of one straight run.");
        var nodes = new List<(int cell, KAnimGraphTileVisualizer tile, UtilityConnections directions)>();
        var (network, layer) = Resolve(game, kind);
        int dx = Math.Sign(tx - x), dy = Math.Sign(ty - y);
        for (;; x += dx, y += dy)
        {
            int cell = Grid.XYToCell(x, y);
            if (!Actions.Visible(cell)) throw new InvalidOperationException("Route leaves the visible world.");
            var go = Grid.Objects[cell, (int)layer];
            var tile = go == null ? null : go.GetComponent<KAnimGraphTileVisualizer>();
            // The resolved manager is available before OnSpawn populates the
            // cached field. UpdateConnections stores the mask for OnSpawn.
            if (tile == null || tile.ConnectionManager != network)
                throw new InvalidOperationException("Missing " + kind + " segment at " + x + "," + y + ".");
            var directions = tile.connectionManager == null ? tile.Connections : network.GetConnections(cell, false);
            if (cell != start) directions |= UtilityConnectionsExtensions.DirectionFromToCell(cell, Grid.XYToCell(x - dx, y - dy));
            if (cell != end) directions |= UtilityConnectionsExtensions.DirectionFromToCell(cell, Grid.XYToCell(x + dx, y + dy));
            foreach (var dir in new[] { UtilityConnections.Left, UtilityConnections.Right, UtilityConnections.Up, UtilityConnections.Down })
                if ((directions & dir) != 0 && !network.CanAddConnection(dir, cell, false, out string reason))
                    throw new InvalidOperationException(reason);
            nodes.Add((cell, tile, directions));
            if (cell == end) break;
        }
        foreach (var node in nodes) node.tile.UpdateConnections(node.directions);
        return new { start, end, segments = nodes.Count - 1 };
    }

    private static object Rail(SolidConduitFlow flow, int cell)
    {
        if (!flow.HasConduit(cell)) return null;
        var cargo = flow.GetPickupable(flow.GetContents(cell).pickupableHandle);
        var material = cargo == null ? null : cargo.GetComponent<PrimaryElement>();
        return new { permitted = flow.GetPermittedFlow(cell), prefab = cargo == null ? null : cargo.PrefabID().Name,
            kg = material?.Mass, kelvin = material?.Temperature };
    }

    internal static object At(Game game, int cell)
    {
        var lines = new List<object>();
        foreach (var kind in Enum.GetNames(typeof(KAnimGraphTileVisualizer.ConnectionSource)))
        {
            var (manager, layer) = Resolve(game, kind);
            var go = Grid.Objects[cell, (int)layer];
            var grid = manager.GetNetworkForCell(cell);
            if (go == null && grid == null) continue;
            var logic = grid as LogicCircuitNetwork;
            lines.Add(new
            {
                kind, network = grid?.id, physical = manager.GetConnections(cell, true).ToString(),
                includingPlans = manager.GetConnections(cell, false).ToString(),
                signal = logic?.OutputValue, senders = logic?.Senders.Count, receivers = logic?.Receivers.Count,
                rail = kind == "Solid" ? Rail(game.solidConduitFlow, cell) : null
            });
        }
        return new { seconds = GameClock.Instance.GetTimeAsDouble(), world = ClusterManager.Instance.activeWorldId, cell, lines };
    }
}

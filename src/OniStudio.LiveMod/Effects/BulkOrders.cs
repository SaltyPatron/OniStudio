using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace OniStudio.Live;

// Every action is dispatched through the normal single-target validator. No
// direct terrain edits, spawned buildings or implicit replacement of orders.
internal static class BulkOrders
{
    internal static void Targets(int cell, int x, int y, List<object> rows, HashSet<int> seen)
    {
        for (int layer = 0; layer < (int)ObjectLayer.NumLayers; layer++)
        {
            var go = Grid.Objects[cell, layer];
            if (go == null) continue;
            var obj = go.GetComponent<KPrefabID>();
            if (obj == null || obj.InstanceID <= 0 || !seen.Add(obj.InstanceID)) continue;
            var work = go.GetComponent<Deconstructable>();
            var priority = go.GetComponent<Prioritizable>();
            bool cancel = go.GetComponent<Diggable>() != null || go.GetComponent<Constructable>() != null ||
                go.GetComponent<Moppable>() != null || (work != null && work.IsMarkedForDeconstruction());
            bool deconstruct = work != null && work.allowDeconstruction && !work.IsMarkedForDeconstruction();
            bool prioritize = priority != null && priority.showIcon && priority.IsPrioritizable() && go.GetComponent<MinionIdentity>() == null;
            if (cancel || deconstruct || prioritize)
                rows.Add(new { x, y, layer = ((ObjectLayer)layer).ToString(), id = obj.InstanceID,
                    prefab = obj.PrefabTag.Name, cancel, deconstruct, prioritize });
        }
    }

    internal static object Place(Game game, string name, JObject args, string folder)
    {
        ScreenState.RequireClear();
        if (game.SandboxModeActive || DebugHandler.InstantBuildMode)
            throw new InvalidOperationException("Use ordinary construction and excavation mode.");
        int x = Actions.Int(args, "x", 0, Grid.WidthInCells - 1);
        int y = Actions.Int(args, "y", 0, Grid.HeightInCells - 1);
        int tx, ty;
        string connect = args.Value<string>("connect");
        if (name == "build")
        {
            tx = Actions.Int(args, "toX", 0, Grid.WidthInCells - 1);
            ty = Actions.Int(args, "toY", 0, Grid.HeightInCells - 1);
            if ((x == tx) == (y == ty) || Math.Abs(tx - x) + Math.Abs(ty - y) >= 32)
                throw new ArgumentException("Select 2 to 32 anchors in a straight line.");
            var def = Assets.BuildingDefs.SingleOrDefault(b => b.PrefabID == args.Value<string>("prefab"));
            if (!Actions.Available(def) || def.WidthInCells != 1 || def.HeightInCells != 1)
                throw new ArgumentException("Line placement requires an available 1x1 building.");
            if (connect != null) UtilityLines.CheckLayer(game, connect, def);
        }
        else
        {
            tx = x + Actions.Int(args, "width", 1, Math.Min(32, Grid.WidthInCells - x)) - 1;
            ty = y + Actions.Int(args, "height", 1, Math.Min(32, Grid.HeightInCells - y)) - 1;
        }
        int dx = tx < x ? -1 : 1, dy = ty < y ? -1 : 1;
        var failures = new List<object>();
        int accepted = 0;
        var one = new JObject();
        if (name == "build")
        {
            one["prefab"] = args["prefab"];
            one["materials"] = args["materials"];
        }
        for (int j = y; j != ty + dy; j += dy)
        for (int i = x; i != tx + dx; i += dx)
        {
            one["x"] = i; one["y"] = j;
            try { Actions.Execute(game, name, one, folder); accepted++; }
            catch (Exception e) { failures.Add(new { x = i, y = j, error = e.GetBaseException().Message }); }
        }
        object connection = null;
        if (connect != null)
        {
            if (failures.Count != 0) connection = new { error = "Skipped connection because placement was incomplete." };
            else
            {
                try { connection = UtilityLines.Connect(game, connect, Grid.XYToCell(x, y), Grid.XYToCell(tx, ty)); }
                catch (Exception e) { connection = new { error = e.GetBaseException().Message }; }
            }
        }
        return new { action = name, x, y, toX = tx, toY = ty, accepted, failed = failures.Count, failures, connection };
    }

    internal static object Batch(Game game, JObject args, string folder)
    {
        ScreenState.RequireClear();
        if (game.SandboxModeActive || DebugHandler.InstantBuildMode)
            throw new InvalidOperationException("Batch orders require normal game mode.");
        var orders = args["orders"] as JArray;
        if (orders == null || orders.Count < 1 || orders.Count > 128)
            throw new ArgumentException("Send 1 to 128 orders.");
        var parsed = new List<(string action, JObject fields)>();
        foreach (JObject order in orders)
        {
            string action = order.Value<string>("action");
            if (!(action is "dig" or "build" or "sweep" or "mop" or "order_priority" or "cancel_order"
                or "deconstruct" or "plant" or "harvest" or "set_priority") ||
                order["width"] != null || order["height"] != null || order["toX"] != null || order["toY"] != null || order["connect"] != null)
                throw new ArgumentException("Batch only supports individual player orders.");
            var fields = (JObject)order.DeepClone();
            fields.Remove("action");
            parsed.Add((action, fields));
        }
        var failures = new List<object>();
        for (int i = 0; i < parsed.Count; i++)
        {
            try { Actions.Execute(game, parsed[i].action, parsed[i].fields, folder); }
            catch (Exception e) { failures.Add(new { index = i, error = e.GetBaseException().Message }); }
        }
        return new { accepted = parsed.Count - failures.Count, failed = failures.Count, failures };
    }
}

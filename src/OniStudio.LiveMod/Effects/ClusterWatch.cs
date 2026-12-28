using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Klei.AI;
using Newtonsoft.Json.Linq;

namespace OniStudio.Live;

// Thresholds belong to a client request. Sampling and pausing run on Unity's
// game thread even when the requesting stdio process is no longer running.
internal sealed class ClusterWatch
{
    private sealed class Rule
    {
        public string metric, op;
        public int? world;
        public int? target;
        public List<int> blocked;
        public string statusId;
        public string diagnosticId, machine, state;
        public NotificationType? notificationType;
        public ObjectLayer layer;
        public int? dupe;
        public double value;
        public int index;
        public bool Match(double v) => op switch { "lte" => v <= value, "gte" => v >= value, _ => v == value };
    }

    private readonly Game game;
    private readonly string id = Guid.NewGuid().ToString("N");
    private readonly string signal;
    private readonly string session;
    private readonly double started, interval;
    private readonly Rule[] rules;
    private readonly bool pause;
    private double last = double.NegativeInfinity;
    private int checks;
    private string state = "watching", error;
    private object hit;
    private static ClusterWatch current;

    internal static IEnumerable<WorldContainer> Worlds() =>
        ClusterManager.Instance.WorldContainers.Where(w => w != null && w.IsDiscovered);

    internal static int World(JObject args)
    {
        int id = Actions.Int(args, "world", 0, int.MaxValue);
        if (!Worlds().Any(w => w.id == id)) throw new ArgumentException("Unknown or undiscovered world.");
        return id;
    }

    private static int Destination(JObject args, int world)
    {
        int cell = Grid.XYToCell(Actions.Int(args, "x", 0, Grid.WidthInCells - 1),
            Actions.Int(args, "y", 0, Grid.HeightInCells - 1));
        if (!Grid.IsValidCellInWorld(cell, world) || !Grid.IsVisible(cell))
            throw new ArgumentException("Choose a visible destination on the specified world.");
        return cell;
    }

    private static int Cost(MinionIdentity dupe, int cell) =>
        dupe.GetComponent<Navigator>()?.GetNavigationCost(cell) ?? throw new InvalidOperationException("Crew navigation unavailable.");

    internal static object RoutesTo(JObject args)
    {
        int world = World(args), cell = Destination(args, world);
        return new
        {
            world, cell, seconds = GameClock.Instance.GetTimeAsDouble(),
            routes = Components.LiveMinionIdentities.Items.Where(d => d != null && d.GetMyWorldId() == world).Select(d =>
            {
                Grid.CellToXY(Grid.PosToCell(d.gameObject), out int x, out int y);
                int cost = Cost(d, cell);
                return new { dupe = d.GetComponent<KPrefabID>().InstanceID, x, y, reachable = cost != -1, cost };
            }).ToArray()
        };
    }

    internal static object Summary()
    {
        var crew = Components.LiveMinionIdentities.Items.Where(d => d != null).ToLookup(d => d.GetMyWorldId());
        var storage = Components.Batteries.Items.Where(b => b != null).ToLookup(b => b.GetMyWorldId());
        var a = Db.Get().Amounts;
        return new
        {
            seconds = GameClock.Instance.GetTimeAsDouble(), paused = SpeedControlScreen.Instance.IsPaused,
            active = ClusterManager.Instance.activeWorldId,
            printing = Immigration.Instance.ImmigrantsAvailable, nextPrint = Immigration.Instance.GetTimeRemaining(),
            research = Research.Instance.GetActiveResearch()?.tech.Id,
            worlds = Worlds().Select(w =>
            {
                var residents = crew[w.id].ToArray();
                return new
                {
                    w.id, w.worldName, rocket = w.IsModuleInterior, crew = residents.Length,
                    alerts = ColonyAlerts.ActiveDiagnostics(w.id),
                    foodKcal = RationTracker.Get().CountAmount(null, w.worldInventory) / 1000,
                    minHp = residents.Min(d => a.HitPoints.Lookup(d)?.value),
                    minBreath = residents.Min(d => a.Breath.Lookup(d)?.value),
                    maxStress = residents.Max(d => a.Stress.Lookup(d)?.value),
                    energyJ = storage[w.id].Sum(b => b.JoulesAvailable),
                    capacityJ = storage[w.id].Sum(b => b.Capacity)
                };
            }).ToArray()
        };
    }

    private static double Number(JToken token)
    {
        if (token == null || (token.Type != JTokenType.Float && token.Type != JTokenType.Integer))
            throw new ArgumentException("Expected a number.");
        double value = token.Value<double>();
        if (double.IsNaN(value) || double.IsInfinity(value)) throw new ArgumentException("Expected a finite number.");
        return value;
    }

    private static string Required(JObject row, string name)
    {
        if (row[name]?.Type != JTokenType.String || string.IsNullOrWhiteSpace(row.Value<string>(name)))
            throw new ArgumentException("Specify an exact " + name + ".");
        return row.Value<string>(name);
    }

    private static bool Allowed(string metric, string field) => field switch
    {
        "metric" or "op" or "value" => true,
        "world" => metric is "unreachable" or "cellStatus" or "diagnostic" or "foodKcal" or "energyJ"
            or "crew" or "minHp" or "minBreath" or "maxStress",
        "x" or "y" => metric is "unreachable" or "cellStatus",
        "layer" => metric == "cellStatus",
        "statusId" => metric is "cellStatus" or "dupeStatus",
        "dupe" => metric is "dupeStatus" or "dupeState",
        "machine" or "state" => metric == "dupeState",
        "diagnosticId" => metric == "diagnostic",
        "notificationType" => metric == "notification",
        _ => false
    };

    private ClusterWatch(Game game, JObject args, string folder)
    {
        this.game = game;
        session = Path.GetFileName(folder);
        signal = Path.Combine(folder, "watch.signal");
        started = GameClock.Instance.GetTimeAsDouble();
        interval = Number(args["sampleSeconds"]);
        if (interval < 0) throw new ArgumentException("A sample interval cannot be negative.");
        pause = args.Value<bool?>("pause") ?? throw new ArgumentException("Specify whether to pause on a match.");
        if (!(args["conditions"] is JArray rows) || rows.Count == 0) throw new ArgumentException("Specify watch conditions.");
        rules = rows.Cast<JObject>().Select((row, i) =>
        {
            var r = new Rule { index = i, metric = row.Value<string>("metric"), op = row.Value<string>("op"), value = Number(row["value"]) };
            if (row.Properties().Any(p => !Allowed(r.metric, p.Name)))
                throw new ArgumentException("Unexpected watch condition field.");
            if (r.op != "lte" && r.op != "gte" && r.op != "eq") throw new ArgumentException("Unknown comparison.");
            if (row["world"] != null) r.world = World(row);
            switch (r.metric)
            {
                case "seconds": case "printing": case "researchIdle":
                    break;
                case "diagnostic":
                    r.diagnosticId = Required(row, "diagnosticId");
                    ColonyAlerts.Find(r.world ?? throw new ArgumentException("Specify a diagnostic world."), r.diagnosticId);
                    break;
                case "notification":
                    string type = Required(row, "notificationType");
                    if (!Enum.GetNames(typeof(NotificationType)).Contains(type))
                        throw new ArgumentException("Unknown notificationType. Read notifications first.");
                    r.notificationType = (NotificationType)Enum.Parse(typeof(NotificationType), type);
                    break;
                case "dupeState":
                    r.dupe = Actions.Int(row, "dupe", 1, int.MaxValue);
                    EquipmentOrders.Find(r.dupe.Value);
                    r.machine = Required(row, "machine");
                    r.state = Required(row, "state");
                    break;
                case "foodKcal": case "energyJ": case "crew": case "minHp": case "minBreath": case "maxStress":
                    if (r.world == null) throw new ArgumentException("Specify the world from cluster_status.");
                    break;
                case "unreachable":
                    r.target = Destination(row, r.world ?? throw new ArgumentException("Specify a destination world."));
                    r.blocked = new List<int>();
                    break;
                case "cellStatus": case "dupeStatus":
                    r.statusId = Required(row, "statusId");
                    if (r.metric == "cellStatus")
                    {
                        r.target = Destination(row, r.world ?? throw new ArgumentException("Specify a destination world."));
                        r.layer = Actions.Layer(row);
                    }
                    else
                    {
                        r.dupe = Actions.Int(row, "dupe", 1, int.MaxValue);
                        EquipmentOrders.Find(r.dupe.Value);
                    }
                    break;
                default: throw new ArgumentException("Unknown watch metric.");
            }
            return r;
        }).ToArray();
    }

    private static double? Read(Rule r, double now)
    {
        if (r.metric == "seconds") return now;
        if (r.metric == "printing") return Immigration.Instance.ImmigrantsAvailable ? 1 : 0;
        if (r.metric == "researchIdle") return Research.Instance.GetActiveResearch() == null ? 1 : 0;
        if (r.diagnosticId != null)
        {
            bool? active = ColonyAlerts.Alert(ColonyAlerts.Find(r.world.Value, r.diagnosticId));
            if (!active.HasValue) return null;
            return active.Value ? 1 : 0;
        }
        if (r.notificationType.HasValue) return ColonyAlerts.Count(r.notificationType.Value);
        if (r.dupe.HasValue)
        {
            foreach (var d in Components.LiveMinionIdentities.Items)
            {
                if (d == null || d.GetComponent<KPrefabID>().InstanceID != r.dupe.Value) continue;
                if (r.statusId != null) return HasStatus(d.GetComponent<KSelectable>(), r.statusId);
                foreach (var instance in d.GetComponent<StateMachineController>())
                    if (instance.GetStateMachine().GetType().FullName == r.machine &&
                        instance.GetCurrentState()?.longName == r.state) return 1;
                return 0;
            }
            throw new InvalidOperationException("Watched duplicant is no longer in the live roster.");
        }
        if (r.statusId != null)
        {
            var obj = Grid.Objects[r.target.Value, (int)r.layer];
            return obj == null ? 0 : HasStatus(obj.GetComponent<KSelectable>(), r.statusId);
        }
        int world = r.world.Value;
        if (r.target.HasValue)
        {
            r.blocked.Clear();
            foreach (var d in Components.LiveMinionIdentities.Items)
                if (d != null && d.GetMyWorldId() == world && Cost(d, r.target.Value) == -1)
                    r.blocked.Add(d.GetComponent<KPrefabID>().InstanceID);
            return r.blocked.Count;
        }
        if (r.metric == "foodKcal")
            return RationTracker.Get().CountAmount(null, ClusterManager.Instance.GetWorld(world).worldInventory) / 1000;
        if (r.metric == "energyJ")
        {
            double energy = 0;
            foreach (var battery in Components.Batteries.Items)
                if (battery != null && battery.GetMyWorldId() == world) energy += battery.JoulesAvailable;
            return energy;
        }
        int crew = 0;
        double? extreme = null;
        var amounts = Db.Get().Amounts;
        foreach (var d in Components.LiveMinionIdentities.Items)
        {
            if (d == null || d.GetMyWorldId() != world) continue;
            crew++;
            if (r.metric == "crew") continue;
            var amount = r.metric == "minHp" ? amounts.HitPoints : r.metric == "minBreath" ? amounts.Breath : amounts.Stress;
            var a = amount.Lookup(d);
            if (a != null && (!extreme.HasValue || (r.metric == "maxStress" ? a.value > extreme : a.value < extreme)))
                extreme = a.value;
        }
        return r.metric == "crew" ? crew : extreme;
    }

    private static int HasStatus(KSelectable item, string statusId) =>
        item != null && item.GetStatusItemGroup()?.HasStatusItemID(statusId) == true ? 1 : 0;

    private void Finish(string outcome)
    {
        state = outcome;
        // Wake waiting clients. They re-read the authoritative result from ONI.
        try { File.WriteAllText(signal, id); }
        catch (Exception ex) { error = (error ?? "") + " Watch notification failed. " + ex.Message; }
    }

    private IEnumerator Monitor()
    {
        while (state == "watching")
        {
            try
            {
                if (current != this || !CuePlayer.OwnsSession(session)) { state = "cancelled"; yield break; }
                double now = GameClock.Instance.GetTimeAsDouble();
                // A player or another client can pause between scheduled samples.
                // Evaluate that last advancing frame once, even on a single step.
                if (now != last && (now - last >= interval || SpeedControlScreen.Instance.IsPaused))
                {
                    last = now;
                    checks++;
                    foreach (var rule in rules)
                    {
                        double? measured = Read(rule, now);
                        if (!measured.HasValue || !rule.Match(measured.Value)) continue;
                        if (pause && !SpeedControlScreen.Instance.IsPaused) SpeedControlScreen.Instance.Pause(false);
                        hit = new { rule.index, rule.metric, rule.world, rule.op, rule.value, measured, seconds = now,
                            rule.target, rule.blocked, rule.statusId, rule.dupe,
                            rule.machine, rule.state, notificationType = rule.notificationType?.ToString(),
                            diagnostic = rule.diagnosticId == null ? null :
                                ColonyAlerts.Result(ColonyAlerts.Find(rule.world.Value, rule.diagnosticId)),
                            layer = rule.metric == "cellStatus" ? rule.layer.ToString() : null,
                            paused = SpeedControlScreen.Instance.IsPaused };
                        Finish("triggered");
                        break;
                    }
                }
            }
            catch (Exception ex) { error = ex.GetBaseException().Message; Finish("failed"); }
            if (state == "watching") yield return null;
        }
    }

    internal static object Execute(Game game, string name, JObject args, string folder)
    {
        string session = Path.GetFileName(folder);
        if (current?.session != session || current?.game != game) current = null;
        if (name == "watch_start")
        {
            if (current?.state == "watching") throw new InvalidOperationException("Stop the existing watch first.");
            current = new ClusterWatch(game, args, folder);
            game.StartCoroutine(current.Monitor());
        }
        if (current == null) return new { state = "idle" };
        if (name == "watch_stop" && current.state == "watching") current.Finish("cancelled");
        return new { current.id, current.state, current.error, current.started, current.checks, current.hit, current.pause,
            seconds = GameClock.Instance.GetTimeAsDouble() };
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Context = Chore.Precondition.Context;

namespace OniStudio.Live;

internal static class ChoreEvidence
{
    // StandardChoreBase.GetPreconditions() sorts the live list if dirty. Never call
    // it, any condition delegate, or the chore search when answering a query.
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo Conditions = typeof(StandardChoreBase).GetField("preconditions", Private);
    private static readonly FieldInfo Dirty = typeof(StandardChoreBase).GetField("arePreconditionsDirty", Private);

    private static bool Missing(Chore chore) => chore == null || chore.target == null || chore.isNull;

    private static string ReadConditions(Chore chore, out List<Chore.PreconditionInstance> list)
    {
        list = null;
        if (Missing(chore)) return "missingTarget";
        if (!(chore is StandardChoreBase)) return "unsupportedChore";
        if (Conditions == null || Dirty == null) return "unavailableFields";
        if ((bool)Dirty.GetValue(chore)) return "pendingSort";
        list = Conditions.GetValue(chore) as List<Chore.PreconditionInstance>;
        return list == null ? "unavailableList" : "currentList";
    }

    private static object Target(Chore chore)
    {
        if (Missing(chore)) return null;
        var obj = chore.gameObject;
        if (obj == null) return null;
        int cell = Grid.PosToCell(obj);
        if (!Actions.Visible(cell)) return null;
        Grid.CellToXY(cell, out int x, out int y);
        var prefab = obj.GetComponent<KPrefabID>();
        return new { x, y, id = prefab?.InstanceID, prefab = prefab?.PrefabTag.Name };
    }

    private static object Priority(PrioritySetting p) => new { level = p.priority_value, kind = p.priority_class.ToString() };

    private static object Job(Chore chore)
    {
        if (chore == null) return null;
        var driver = chore.driver;
        return new
        {
            chore.id, type = chore.choreType?.Id, implementation = RuntimeInventory.TypeKey(chore.GetType()),
            chore.isComplete, priority = Priority(chore.masterPriority), target = Target(chore),
            driver = driver == null ? null : driver.GetComponent<KPrefabID>()?.InstanceID
        };
    }

    private static object Record(Context c, string bucket)
    {
        int index = c.failedPreconditionId;
        string resolution = "noFailureRecorded";
        string condition = null;
        if (index >= 0)
        {
            resolution = ReadConditions(c.chore, out var list);
            if (list != null)
            {
                if (index >= list.Count) resolution = "indexOutOfRange";
                else condition = list[index].condition.id;
            }
        }
        return new
        {
            bucket, choreId = c.chore?.id, c.failedPreconditionId, resolution, condition,
            c.skippedPreconditions, c.isAttemptingOverride, c.personalPriority,
            c.priority, c.priorityMod, c.interruptPriority, masterPriority = Priority(c.masterPriority),
            permissionType = c.choreTypeForPermission?.Id, c.cost
        };
    }

    private static ChoreConsumer.PreconditionSnapshot Snapshot(MinionIdentity dupe, string source)
    {
        var consumer = dupe.GetComponent<ChoreConsumer>() ?? throw new InvalidOperationException("No chore consumer.");
        return source switch
        {
            "lastSearch" => consumer.GetLastPreconditionSnapshot(),
            "lastSuccessfulSearch" => consumer.GetLastSuccessfulPreconditionSnapshot(),
            _ => throw new ArgumentException("Choose lastSearch or lastSuccessfulSearch.")
        };
    }

    internal static object Search(JObject args)
    {
        int id = Actions.Int(args, "dupe", 1, int.MaxValue);
        var dupe = EquipmentOrders.Find(id);
        string source = args.Value<string>("source");
        var snapshot = Snapshot(dupe, source);
        int succeeded = snapshot.succeededContexts.Count, failed = snapshot.failedContexts.Count;
        int total = succeeded + failed;
        int offset = Actions.Int(args, "offset", 0, total);
        int count = Math.Min(Actions.Int(args, "count", 1, int.MaxValue), total - offset);
        return new
        {
            dupe = id, source, readSeconds = GameClock.Instance.GetTimeAsDouble(),
            current = Job(dupe.GetComponent<ChoreDriver>().GetCurrentChore()),
            succeeded, failed, total, offset, next = offset + count < total ? offset + count : (int?)null,
            entries = Enumerable.Range(offset, count).Select(i =>
            {
                var context = i < succeeded ? snapshot.succeededContexts[i] : snapshot.failedContexts[i - succeeded];
                return new { job = Job(context.chore), record = Record(context, i < succeeded ? "succeeded" : "failed") };
            }).ToArray()
        };
    }

    internal static object At(int cell, int id)
    {
        var dupe = EquipmentOrders.Find(id);
        var snapshot = Snapshot(dupe, "lastSearch");
        var current = dupe.GetComponent<ChoreDriver>().GetCurrentChore();
        var provider = GlobalChoreProvider.Instance ?? throw new InvalidOperationException("Missing global chore provider.");
        int parent = ClusterManager.Instance.activeWorld.ParentWorldId;
        var building = Grid.Objects[cell, (int)ObjectLayer.Building];
        var jobs = new List<object>();
        void Inspect(Chore chore, string origin)
        {
            if (Missing(chore)) return;
            var obj = chore.gameObject;
            if (obj == null || obj.GetMyWorldId() != ClusterManager.Instance.activeWorldId) return;
            if (obj != building && Grid.PosToCell(obj) != cell) return;
            var records = new List<object>();
            foreach (var c in snapshot.succeededContexts)
                if (ReferenceEquals(c.chore, chore)) records.Add(Record(c, "succeeded"));
            foreach (var c in snapshot.failedContexts)
                if (ReferenceEquals(c.chore, chore)) records.Add(Record(c, "failed"));
            var resolution = ReadConditions(chore, out var list);
            jobs.Add(new
            {
                origin, job = Job(chore), current = ReferenceEquals(current, chore), resolution,
                conditions = list?.Select(item => item.condition.id).ToArray(),
                lastSearch = records
            });
        }
        if (provider.choreWorldMap.TryGetValue(parent, out var work))
            foreach (var job in work) Inspect(job, "global");
        if (provider.fetchMap.TryGetValue(parent, out var fetch))
            foreach (var job in fetch) Inspect(job, "fetch");
        return new { dupe = id, cell, readSeconds = GameClock.Instance.GetTimeAsDouble(), jobs };
    }
}

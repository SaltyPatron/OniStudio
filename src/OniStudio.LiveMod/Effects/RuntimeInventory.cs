using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniStudio.Live;

// Read the objects ONI registered for this process. Never instantiate a config,
// run a state transition, or invoke a property discovered by reflection.
internal static class RuntimeInventory
{
    private static readonly FieldInfo[] Sets = typeof(Db).GetFields(BindingFlags.Instance | BindingFlags.Public)
        .Where(f => typeof(ResourceSet).IsAssignableFrom(f.FieldType))
        .OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();

    internal static string TypeKey(Type type)
    {
        if (type.IsGenericType) type = type.GetGenericTypeDefinition();
        return type.Assembly.GetName().Name + "::" + type.FullName;
    }

    private static object Module(Assembly assembly) => new
    {
        name = assembly.GetName().Name, mvid = assembly.ManifestModule.ModuleVersionId
    };

    internal static object Read()
    {
        var db = Db.Get();
        var active = DlcManager.GetActiveDLCIds();
        var saved = SaveLoader.Instance.GameInfo.dlcIds;
        var machines = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var dupe in Components.LiveMinionIdentities.Items)
        {
            if (dupe == null) continue;
            foreach (var item in dupe.GetComponent<StateMachineController>())
            {
                var key = TypeKey(item.GetStateMachine().GetType());
                if (!machines.TryGetValue(key, out var states))
                    machines.Add(key, states = new SortedSet<string>(StringComparer.Ordinal));
                var name = item.GetCurrentState()?.longName;
                if (name != null) states.Add(name);
            }
        }
        return new
        {
            seconds = GameClock.Instance.GetTimeAsDouble(), paused = SpeedControlScreen.Instance.IsPaused,
            modules = new[] { Module(typeof(Game).Assembly), Module(typeof(KMonoBehaviour).Assembly) },
            host = Module(typeof(Capture).Assembly), handler = Module(typeof(Actions).Assembly),
            activeDlc = active, saveDlc = saved, effectiveDlc = active.Union(saved, StringComparer.Ordinal)
                .Where(Game.IsDlcActiveForCurrentSave).OrderBy(k => k, StringComparer.Ordinal).ToArray(),
            prefabCount = Assets.Prefabs.Count, buildingCount = Assets.BuildingDefs.Count,
            registries = Sets.Select(f =>
            {
                var set = (ResourceSet)f.GetValue(db);
                return new { field = f.Name, type = TypeKey(set?.GetType() ?? f.FieldType), count = set?.Count };
            }).ToArray(),
            worlds = ClusterWatch.Worlds().Select(w => new
            {
                w.id, rocket = w.IsModuleInterior,
                diagnostics = ColonyAlerts.Registered(w.id).Select(d => new { d.id, type = TypeKey(d.GetType()) }).ToArray()
            }).ToArray(),
            machines = machines.Select(p => new { type = p.Key, states = p.Value.ToArray() }).ToArray()
        };
    }

    internal static object Entries(JObject args)
    {
        var field = Sets.SingleOrDefault(f => f.Name == args.Value<string>("field"))
            ?? throw new ArgumentException("Unknown field. Choose an exact registry field from runtime_inventory.");
        var set = (ResourceSet)field.GetValue(Db.Get()) ?? throw new InvalidOperationException("Registry is not initialized.");
        int offset = Actions.Int(args, "offset", 0, set.Count);
        int count = Math.Min(Actions.Int(args, "count", 1, int.MaxValue), set.Count - offset);
        return new
        {
            field = field.Name, total = set.Count, offset, next = offset + count < set.Count ? offset + count : (int?)null,
            entries = Enumerable.Range(offset, count).Select(index =>
            {
                var r = set.GetResource(index);
                return new { index, id = r?.Id, type = r == null ? null : TypeKey(r.GetType()), disabled = r?.Disabled };
            }).ToArray()
        };
    }

    internal static object ComponentsFor(JObject args)
    {
        string id = args.Value<string>("prefab");
        var prefab = Assets.Prefabs.SingleOrDefault(p => p != null && p.PrefabTag.Name == id)
            ?? throw new ArgumentException("Unknown registered prefab.");
        return new
        {
            prefab = id, components = prefab.GetComponents<Component>().Select(c => c == null ? null : TypeKey(c.GetType())).ToArray()
        };
    }
}

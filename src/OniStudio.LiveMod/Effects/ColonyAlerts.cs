using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Opinion = ColonyDiagnostic.DiagnosticResult.Opinion;

namespace OniStudio.Live;

internal static class ColonyAlerts
{
    private static readonly FieldInfo Active = AccessTools.Field(typeof(NotificationManager), "notifications");
    private static readonly FieldInfo Pending = AccessTools.Field(typeof(NotificationManager), "pendingNotifications");
    private static readonly FieldInfo WorldDiagnostics = typeof(ColonyDiagnosticUtility)
        .GetField("worldDiagnostics", BindingFlags.Instance | BindingFlags.NonPublic);

    // Read the game's scheduled results. Evaluate() would re-run criteria and
    // mutate the UI's click-through list. Display preferences are separate.
    internal static ColonyDiagnostic Find(int world, string id) =>
        ColonyDiagnosticUtility.Instance.GetDiagnostic(id, world)
        ?? throw new ArgumentException("Unknown diagnostic for this world. Read diagnostics first.");

    internal static bool? Alert(ColonyDiagnostic d) => Alert(d.LatestResult);

    internal static bool? Alert(ColonyDiagnostic.DiagnosticResult result)
    {
        // ONI initializes diagnostics with a Normal opinion before sampling.
        // A watch for recovery must not fire on this sentinel or disabled criteria.
        if (result.opinion == Opinion.Unset || (result.opinion == Opinion.Normal &&
            (string.IsNullOrEmpty(result.Message) || result.Message == ColonyDiagnosticUtility.NoDataResult.Message)))
            return null;
        return result.opinion < Opinion.Normal;
    }

    internal static IEnumerable<ColonyDiagnostic> Registered(int world)
    {
        var utility = ColonyDiagnosticUtility.Instance;
        if (utility == null || !(WorldDiagnostics?.GetValue(utility) is Dictionary<int, List<ColonyDiagnostic>> worlds))
            throw new InvalidOperationException("ONI diagnostic registry unavailable for this build or scene.");
        if (!worlds.TryGetValue(world, out var list))
            throw new InvalidOperationException("World diagnostics are not initialized.");
        return list;
    }

    private static object Target(GameObject obj)
    {
        if (obj == null) return null;
        var prefab = obj.GetComponent<KPrefabID>();
        var minion = obj.GetComponent<MinionIdentity>();
        int cell = Grid.PosToCell(obj);
        if (!Grid.IsValidCell(cell)) return null;
        Grid.CellToXY(cell, out var x, out var y);
        return new { id = prefab?.InstanceID, prefab = prefab?.PrefabTag.Name,
            dupe = minion == null ? null : minion.GetProperName(), world = Grid.WorldIdx[cell], x, y };
    }

    internal static object Result(ColonyDiagnostic d)
    {
        var result = d.LatestResult;
        return new { world = d.worldID, d.id, d.name, opinion = result.opinion.ToString(), alert = Alert(d),
            message = result.Message, target = Target(result.clickThroughTarget?.second) };
    }

    internal static object[] ActiveDiagnostics(int world) => Registered(world).Where(d => Alert(d) == true).Select(Result).ToArray();

    internal static object Diagnostics(int world)
    {
        var utility = ColonyDiagnosticUtility.Instance;
        return new
        {
            world, seconds = GameClock.Instance.GetTimeAsDouble(),
            diagnostics = Registered(world).Select(d => new
            {
                result = Result(d),
                display = utility.diagnosticDisplaySettings.TryGetValue(world, out var settings) &&
                    settings.TryGetValue(d.id, out var display) ? display.ToString() : null,
                tutorialHidden = utility.IsDiagnosticTutorialDisabled(d.id),
                criteria = d.GetCriteria().Select(c => new { c.id, c.name,
                    enabled = utility.IsCriteriaEnabled(world, d.id, c.id) }).ToArray()
            }).ToArray()
        };
    }

    private static List<Notification> List(FieldInfo field)
    {
        var manager = NotificationManager.Instance;
        if (manager == null || !(field?.GetValue(manager) is List<Notification> list))
            throw new InvalidOperationException("ONI notification list unavailable for this build or scene.");
        return list;
    }

    internal static object Describe(Notification n) => new
    {
        type = n.Type.ToString(), title = n.titleText, source = n.NotifierName, id = n.customNotificationID,
        target = Target(n.clickFocus == null ? null : n.clickFocus.gameObject), n.expires, delay = n.Delay
    };

    internal static object Notifications() => new
    {
        seconds = GameClock.Instance.GetTimeAsDouble(), types = Enum.GetNames(typeof(NotificationType)),
        active = List(Active).Select(Describe).ToArray(), pending = List(Pending).Select(Describe).ToArray()
    };

    internal static int Count(NotificationType type)
    {
        int count = 0;
        foreach (var n in List(Active)) if (n.Type == type) count++;
        return count;
    }
}

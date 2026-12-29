using System;
using HarmonyLib;
using UnityEngine;

namespace OniStudio.Live;

// The notification manager can already contain entries at connect time.
// Snapshots read those directly. Only subsequent transitions become events.
internal static class ColonyEvents
{
    private static NotificationManager manager;

    internal static void Bind(NotificationManager next)
    {
        if (ReferenceEquals(manager, next)) return;
        if (manager != null)
        {
            manager.notificationAdded -= Added;
            manager.notificationRemoved -= Removed;
        }
        manager = next;
        if (manager != null)
        {
            manager.notificationAdded += Added;
            manager.notificationRemoved += Removed;
        }
    }

    private static void Added(Notification n) => Publish("notification_added", n);
    private static void Removed(Notification n) => Publish("notification_removed", n);

    private static void Publish(string kind, Notification n)
    {
        try { LiveEvents.Add(kind, ColonyAlerts.Describe(n)); }
        catch (Exception ex) { Debug.LogWarning("Oni Studio Live notification unavailable. " + ex.Message); }
    }
}

[HarmonyPatch(typeof(ColonyDiagnostic), nameof(ColonyDiagnostic.Sim4000ms))]
internal static class DiagnosticEvents
{
    private static void Prefix(ColonyDiagnostic __instance, out ColonyDiagnostic.DiagnosticResult __state) =>
        __state = __instance.LatestResult;

    private static void Postfix(ColonyDiagnostic __instance, ColonyDiagnostic.DiagnosticResult __state)
    {
        if (!Bridge.Enabled) return;
        try
        {
            var result = __instance.LatestResult;
            if (__state.opinion == result.opinion && __state.clickThroughTarget?.second == result.clickThroughTarget?.second &&
                ColonyAlerts.Alert(__state).HasValue == ColonyAlerts.Alert(result).HasValue)
                return;
            var world = ClusterManager.Instance.GetWorld(__instance.worldID);
            if (world == null || !world.IsDiscovered) return;
            LiveEvents.Add("diagnostic_changed", new
            {
                previous = __state.opinion.ToString(), previousAlert = ColonyAlerts.Alert(__state),
                current = ColonyAlerts.Result(__instance)
            });
        }
        catch (Exception ex) { Debug.LogWarning("Oni Studio Live diagnostic unavailable. " + ex.Message); }
    }
}

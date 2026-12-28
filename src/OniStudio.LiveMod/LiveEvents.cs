using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

namespace OniStudio.Live;

internal static class LiveEvents
{
    private const int Retained = 512;
    private const int Page = 64;
    private static readonly Queue<(long Sequence, object Value)> records = new Queue<(long, object)>();
    private static string file;
    private static int? lastModal;
    internal static bool ScreensChanged;
    internal static long Latest { get; private set; }

    internal static void Start(string folder, bool menu)
    {
        records.Clear();
        lastModal = null;
        ScreensChanged = true;
        Latest = 0;
        file = Path.Combine(folder, "events.jsonl");
        Add("connected", new { scene = menu ? "main_menu" : "colony" });
    }

    // PushScreen happens before the dialog's text and buttons are initialized.
    // Read the completed screen on the game thread after the stack change.
    internal static void FlushScreens()
    {
        if (!ScreensChanged) return;
        ScreensChanged = false;
        try
        {
            var modal = ScreenState.TopModal();
            int? id = modal == null ? (int?)null : modal.GetInstanceID();
            if (id == lastModal) return;
            Add("dialog_changed", new { previous = lastModal, dialog = ScreenState.Read(LiveMenu.AccessPanel) });
            lastModal = id;
        }
        catch (Exception ex) { Debug.LogWarning("Oni Studio Live screen event unavailable. " + ex.Message); }
    }

    internal static void Stop()
    {
        Add("disconnected", null);
        file = null;
        records.Clear();
    }

    internal static void Add(string kind, object data)
    {
        if (file == null) return;
        try
        {
            var clock = Game.Instance == null ? null : GameClock.Instance;
            var row = new
            {
                sequence = ++Latest, utc = System.DateTime.UtcNow, unityFrame = Time.frameCount,
                seconds = clock == null ? (double?)null : clock.GetTimeAsDouble(), kind, data
            };
            records.Enqueue((Latest, row));
            if (records.Count > Retained) records.Dequeue();
            File.AppendAllText(file, JsonConvert.SerializeObject(row) + "\n");
        }
        catch (Exception ex) { Debug.LogWarning("Oni Studio Live event error. " + ex.Message); }
    }

    internal static object Read(long after)
    {
        if (after < 0 || after > Latest) throw new ArgumentOutOfRangeException("after", "Use a sequence from this session or 0.");
        long earliest = records.Count == 0 ? Latest + 1 : records.Peek().Sequence;
        var batch = records.Where(e => e.Sequence > after).Take(Page).ToArray();
        return new
        {
            earliest, latest = Latest, missed = Math.Max(0, earliest - after - 1),
            next = batch.Length == 0 ? after : batch[batch.Length - 1].Sequence,
            events = batch.Select(e => e.Value).ToArray()
        };
    }

    internal static void Gear(string kind, Equippable gear)
    {
        if (file == null || gear == null) return;
        try
        {
            var item = gear.GetComponent<KPrefabID>();
            var proxy = gear.assignee?.GetSoleOwner()?.GetComponent<MinionAssignablesProxy>();
            var owner = proxy?.GetTargetGameObject();
            Add(kind, new
            {
                item = item.InstanceID, prefab = item.PrefabTag.Name, slot = gear.def?.Slot,
                dupe = owner == null ? (int?)null : owner.GetComponent<KPrefabID>()?.InstanceID,
                worn = gear.isEquipped
            });
        }
        catch (Exception ex) { Debug.LogWarning("Oni Studio Live equipment event unavailable. " + ex.Message); }
    }
}

[HarmonyPatch]
internal static class ScreenChanges
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(KScreenManager), nameof(KScreenManager.PushScreen), new[] { typeof(KScreen) });
        yield return AccessTools.Method(typeof(KScreenManager), nameof(KScreenManager.PopScreen), new[] { typeof(KScreen) });
        yield return AccessTools.Method(typeof(KScreenManager), nameof(KScreenManager.PopScreen), Type.EmptyTypes);
        yield return AccessTools.Method(typeof(KScreen), nameof(KScreen.Show), new[] { typeof(bool) });
    }

    private static void Postfix() => LiveEvents.ScreensChanged = true;
}

[HarmonyPatch(typeof(Equippable), nameof(Equippable.Assign))]
internal static class AssignedEvent
{
    private static void Postfix(Equippable __instance) => LiveEvents.Gear("assignment_changed", __instance);
}

[HarmonyPatch(typeof(Equippable), nameof(Equippable.OnEquip))]
internal static class EquippedEvent
{
    private static void Postfix(Equippable __instance) => LiveEvents.Gear("equipped", __instance);
}

[HarmonyPatch(typeof(Equippable), nameof(Equippable.OnUnequip))]
internal static class UnequippedEvent
{
    private static void Postfix(Equippable __instance) => LiveEvents.Gear("unequipped", __instance);
}

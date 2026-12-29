using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace OniStudio.Live;

internal static class ScreenState
{
    private static readonly FieldInfo Stack = AccessTools.Field(typeof(KScreenManager), "screenStack");

    // KScreenManager.Update tests IsModal even for disabled screens. Only an
    // active screen can receive input. Use the game's actual stacking order.
    internal static KScreen TopModal()
    {
        if (KScreenManager.Instance == null) throw new InvalidOperationException("Screen manager unavailable.");
        var stack = Stack?.GetValue(KScreenManager.Instance) as List<KScreen>
            ?? throw new InvalidOperationException("Cannot inspect the ONI screen stack.");
        for (int i = stack.Count - 1; i >= 0; --i)
        {
            var screen = stack[i];
            if (screen != null && screen.isActiveAndEnabled && screen.IsScreenActive() && screen.IsModal())
                return screen;
        }
        var pod = ImmigrantScreen.instance;
        if (pod != null && pod.isActiveAndEnabled && pod.IsScreenActive()) return pod;
        // ONI instantiates the starter crew and welcome alert outside the modal stack.
        if (Game.Instance != null && !Game.Instance.GameStarted())
        {
            var alert = UnityEngine.Object.FindFirstObjectByType<WattsonMessage>();
            if (alert != null && alert.isActiveAndEnabled) return alert;
            var crew = UnityEngine.Object.FindFirstObjectByType<MinionSelectScreen>();
            if (crew != null && crew.isActiveAndEnabled) return crew;
        }
        return null;
    }

    internal static string Obstruction(KButton button)
    {
        var system = UnityEngine.EventSystems.EventSystem.current;
        if (button == null || !button.isActiveAndEnabled || system == null) return "Control not ready";
        if (!button.isInteractable) return "Control disabled";
        var rect = (RectTransform)button.transform;
        var canvas = button.GetComponentInParent<Canvas>()?.rootCanvas;
        var camera = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        var pointer = new PointerEventData(system)
        {
            position = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center))
        };
        var hits = new List<RaycastResult>();
        system.RaycastAll(pointer, hits);
        foreach (var hit in hits)
        {
            if (hit.gameObject == null) continue;
            if (hit.gameObject.transform.IsChildOf(rect)) return null;
            return hit.gameObject.GetComponentInParent<KScreen>()?.GetType().Name ?? hit.gameObject.name;
        }
        return "Control not reachable";
    }

    private static string Label(Component node) => string.Join("\n", node.GetComponentsInChildren<LocText>()
        .Where(t => t.isActiveAndEnabled && !string.IsNullOrWhiteSpace(t.text)).Select(t => t.text));

    private static IEnumerable<KButton> Buttons(KScreen screen) =>
        screen.GetComponentsInChildren<KButton>().Where(b => b.isActiveAndEnabled);

    internal static object Read(ConfirmDialogScreen localPanel = null)
    {
        var screen = TopModal();
        if (screen == null) return null;
        if (screen is ImmigrantScreen)
            return new { id = screen.GetInstanceID(), type = screen.GetType().Name, inspect = "printing_pod" };
        if (screen is NewGameFlowScreen || screen is MinionSelectScreen || screen is WattsonMessage)
            return new { id = screen.GetInstanceID(), type = screen.GetType().Name, inspect = "new_game_status" };
        var confirm = screen as ConfirmDialogScreen;
        return new
        {
            id = screen.GetInstanceID(), type = screen.GetType().Name,
            title = confirm == null ? null : (AccessTools.Field(typeof(ConfirmDialogScreen), "titleText")?.GetValue(confirm) as LocText)?.text,
            message = confirm == null ? Label(screen) : (AccessTools.Field(typeof(ConfirmDialogScreen), "popupMessage")?.GetValue(confirm) as LocText)?.text,
            buttons = Buttons(screen).Select(b => new
            {
                id = b.GetInstanceID(), label = Label(b), selectable = confirm != null && confirm != localPanel && Obstruction(b) == null
            }).ToArray()
        };
    }

    internal static object Choose(int dialog, int button)
    {
        var current = TopModal() as ConfirmDialogScreen;
        if (current == null || current.GetInstanceID() != dialog)
            throw new InvalidOperationException("Dialog changed or unsupported. Inspect the current screen.");
        var target = Buttons(current).SingleOrDefault(b => b.GetInstanceID() == button);
        if (target == null || Obstruction(target) != null)
            throw new InvalidOperationException("The selected button is unavailable.");
        string label = Label(target);
        target.SignalClick(KKeyCode.Mouse0);
        return new { dialog, button, label, remaining = Read() };
    }

    internal static void RequireClear()
    {
        var screen = TopModal();
        if (screen != null)
            throw new InvalidOperationException("Blocked by " + screen.GetType().Name + ". Inspect the dialog with session_status.");
    }
}

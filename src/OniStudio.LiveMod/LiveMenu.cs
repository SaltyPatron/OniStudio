using System;
using HarmonyLib;
using UnityEngine;

namespace OniStudio.Live;

[HarmonyPatch(typeof(MainMenu), "OnPrefabInit")]
internal static class LiveMenu
{
    private const string Preference = "OniStudio.Live.AutoConnect";
    private static LocText label;
    private static KButton button;
    internal static ConfirmDialogScreen AccessPanel { get; private set; }
    private static string lastText;

    internal static bool AutoConnect => KPlayerPrefs.GetInt(Preference, 0) == 1;

    // Use the menu's own prefab, layout and modal input handling.
    private static void Postfix(KButton ___buttonPrefab, GameObject ___buttonParent, ColorStyleSetting ___normalButtonStyle)
    {
        try
        {
            button = Util.KInstantiateUI<KButton>(___buttonPrefab.gameObject, ___buttonParent, true);
            var image = button.GetComponent<KImage>();
            image.colorStyleSetting = ___normalButtonStyle;
            image.ApplyColorStyleSetting();
            button.onClick += Show;
            label = button.GetComponentInChildren<LocText>();
            label.key = "";
            label.fontSize = 14;
            lastText = null;
            Refresh();
        }
        catch (Exception ex) { Debug.LogWarning("Oni Studio Live menu unavailable. " + ex); }
    }

    internal static void Refresh()
    {
        if (label == null) return;
        string status = !Bridge.Enabled ? "Off" : Bridge.Contacted ? "Linked" : "Ready";
        var text = "Oni Studio Live  ·  " + status + (AutoConnect ? "  ·  Auto" : "");
        if (lastText == text) return;
        label.text = lastText = text;
    }

    // KScreenManager includes inactive modals when computing topLevel. Ask
    // Unity which control would actually receive a click, without clicking it.
    internal static string Blocker(bool topLevel)
    {
        var modal = ScreenState.TopModal();
        if (modal != null) return modal.GetType().Name;
        return topLevel ? null : ScreenState.Obstruction(button);
    }

    private static void Show()
    {
        bool active = Bridge.Enabled;
        bool auto = AutoConnect;
        var dialog = Util.KInstantiateUI<ConfirmDialogScreen>(
            ScreenPrefabs.Instance.ConfirmDialogScreen.gameObject, FrontEndManager.Instance.gameObject, true);
        AccessPanel = dialog;
        dialog.PopupConfirmDialog(
            "Ctrl+F8 toggles local MCP access. While enabled, local tools can list saves, load a colony, issue orders and record the game.\n\n" +
            (auto ? "Auto-connect is on. Use manual turns off future automatic connections. Disconnect stops this session."
                  : "Connect & remember enables local access now and at each launch. Your AI client supplies the player."),
            () => Bridge.SetEnabled(!active, true), () => { },
            auto ? "Use manual" : active ? "Remember" : "Connect & remember",
            () =>
            {
                KPlayerPrefs.SetInt(Preference, auto ? 0 : 1);
                if (!auto) Bridge.SetEnabled(true, true);
                Refresh();
            },
            "Oni Studio Live", active ? "Disconnect" : "Connect", "Cancel");
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniStudio.Live;

internal static class PlayerOrders
{
    // Go through the installed tool, including its Harmony patches and the
    // player's priority setting. Never call the mass-removal routine directly.
    internal static object Clean(int cell, bool mop)
    {
        ScreenState.RequireClear();
        if (DebugHandler.InstantBuildMode || Game.Instance.SandboxModeActive)
            throw new InvalidOperationException("Normal duplicant errands required.");
        DragTool tool = mop ? (DragTool)MopTool.Instance : ClearTool.Instance;
        if (tool == null) throw new InvalidOperationException("Player tool unavailable.");
        if (mop && (!Grid.Element[cell].IsLiquid || Grid.Solid[cell] || Grid.Objects[cell, (int)ObjectLayer.MopPlacer] != null))
            throw new ArgumentException("Choose an open liquid cell without a mop order.");
        if (!mop && Grid.Objects[cell, (int)ObjectLayer.Pickupables] == null)
            throw new ArgumentException("No loose items at this cell.");
        var method = tool.GetType().GetMethod("OnDragTool", BindingFlags.NonPublic | BindingFlags.Instance,
            null, new[] { typeof(int), typeof(int) }, null) ?? throw new MissingMethodException("Missing drag action.");
        method.Invoke(tool, new object[] { cell, 0 });
        if (!mop) return new { requested = "sweep", cell };
        var order = Grid.Objects[cell, (int)ObjectLayer.MopPlacer];
        if (order == null) throw new InvalidOperationException("ONI declined the mop order. Check floor and liquid mass.");
        return new { ordered = "mop", cell, id = order.GetComponent<KPrefabID>().InstanceID,
            kg = Grid.Mass[cell], element = Grid.Element[cell].id.ToString() };
    }

    internal static GameObject Target(int cell, JObject args)
    {
        int id = Actions.Int(args, "id", 1, int.MaxValue);
        var layer = Actions.Layer(args);
        if (layer == ObjectLayer.Pickupables) return ItemOrders.FindLoose(cell, id);
        var obj = Grid.Objects[cell, (int)layer];
        if (obj == null || obj.GetComponent<KPrefabID>()?.InstanceID != id)
            throw new InvalidOperationException("Target changed. Read tooltips_at for the current layer and entity ID.");
        return obj;
    }

    // Collect the same contextual actions ONI requests for its details screen.
    // Restore the real menu before invoking any callback. No callbacks are
    // cached across requests, frames, worlds or handler updates.
    private static KIconButtonMenu.ButtonInfo[] Menu(Game game, GameObject obj)
    {
        var original = game.userMenu;
        var scratch = new UserMenu();
        try
        {
            game.userMenu = scratch;
            obj.Trigger((int)GameHashes.RefreshUserMenu);
            var field = typeof(UserMenu).GetField("buttons", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingFieldException("ONI user menu buttons unavailable.");
            var buttons = (List<KeyValuePair<KIconButtonMenu.ButtonInfo, float>>)field.GetValue(scratch);
            return buttons.OrderBy(p => p.Value).Select(p => p.Key).ToArray();
        }
        finally { game.userMenu = original; }
    }

    private static bool Usable(KIconButtonMenu.ButtonInfo b) =>
        b.isInteractable && b.onClick != null && b.onCreate == null &&
        !string.IsNullOrEmpty(b.text) && b.text.Length <= 256 && !string.IsNullOrEmpty(b.iconName) && b.iconName.Length <= 256;

    internal static bool HasMoveAction(Game game, GameObject obj) =>
        Menu(game, obj).Any(b => Usable(b) && b.iconName == "action_control" &&
            b.text == STRINGS.UI.USERMENUACTIONS.PICKUPABLEMOVE.NAME.ToString());

    internal static object Context(Game game, int cell, JObject args, bool click)
    {
        ScreenState.RequireClear();
        var obj = args.Value<string>("layer") == "Contents"
            ? ItemOrders.FindStored(cell, Actions.Int(args, "id", 1, int.MaxValue))
            : Target(cell, args);
        var buttons = Menu(game, obj);
        if (!click) return buttons.Select((b, index) => new
        {
            index, b.iconName, b.text, tooltip = b.GetTooltipText(), b.isInteractable, available = Usable(b)
        }).ToArray();
        int i = Actions.Int(args, "index", 0, buttons.Length - 1);
        var button = buttons[i];
        if (!Usable(button) || button.text != args.Value<string>("text") || button.iconName != args.Value<string>("iconName"))
            throw new InvalidOperationException("Menu action unavailable or changed. Read user_actions again.");
        button.onClick();
        return new { cell, index = i, invoked = button.text };
    }
}

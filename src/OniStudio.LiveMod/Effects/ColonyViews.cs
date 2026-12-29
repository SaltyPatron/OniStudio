using System;
using System.Collections;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace OniStudio.Live;

internal static class ColonyViews
{
    internal static object Overlays(JObject args, bool change)
    {
        var screen = OverlayScreen.Instance;
        var modes = (IDictionary)AccessTools.Field(typeof(OverlayScreen), "modeInfos").GetValue(screen);
        var choices = modes.Values.Cast<object>().Select(info =>
        {
            var mode = (OverlayModes.Mode)AccessTools.Field(info.GetType(), "mode").GetValue(info);
            return new { id = mode.GetType().Name, key = mode.ViewMode() };
        }).ToArray();
        if (change)
        {
            ScreenState.RequireClear();
            var target = choices.SingleOrDefault(m => m.id == args.Value<string>("id"))
                ?? throw new ArgumentException("Choose a registered overlay ID from overlays.");
            if (screen.mode != target.key) screen.ToggleOverlay(target.key, false);
            if (screen.mode != target.key) throw new InvalidOperationException("Game did not apply the overlay.");
        }
        return new { current = choices.Single(m => m.key == screen.mode).id, modes = choices.Select(m => m.id).ToArray() };
    }

    internal static object RoomAt(Game game, JObject args)
    {
        int x = Actions.Int(args, "x", 0, Grid.WidthInCells - 1), y = Actions.Int(args, "y", 0, Grid.HeightInCells - 1);
        int cell = Grid.XYToCell(x, y);
        if (!Actions.Visible(cell)) throw new ArgumentException("Choose a visible room.");
        var room = game.roomProber.GetCavityForCell(cell)?.room;
        if (room == null) return new { x, y, classified = false };
        var cavity = room.cavity;
        return new
        {
            x, y, classified = true, type = room.roomType.Id, room.roomType.effects,
            cavity.NumCells, cavity.minX, cavity.minY, cavity.maxX, cavity.maxY,
            buildings = room.buildings.Select(k => k.PrefabTag.Name).ToArray(),
            candidates = Db.Get().RoomTypes.resources.Where(t => t.primary_constraint != null &&
                    t.primary_constraint.isSatisfied(room)).Select(t => new
            {
                id = t.Id, t.effects, result = t.isSatisfactory(room).ToString(),
                missing = t.additional_constraints?.Where(c => !c.isSatisfied(room)).Select(c => c.name).ToArray()
            }).ToArray()
        };
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniStudio.Live;

// A cue describes one burst. Repeats reuse the plan, but evaluate the world at
// execution time, since previous bursts and the simulation may change terrain.
internal sealed class Cue
{
    internal readonly string Action;
    internal readonly int Index, At, Repeat, Every, Count;
    internal int Done;
    internal long Due => At + (long)Done * Every;
    private readonly int x, y, width, height;
    private readonly int size, durationMs;
    private readonly CastEffects cast;
    private readonly GameObject prefab;
    private readonly BuildingDef def;
    private readonly List<Tag> materials;
    private readonly float? kg, units, kelvin;

    private static float? Quantity(JObject row, string key)
    {
        if (row[key] == null) return null;
        float f = row.Value<float>(key);
        if (!(f > 0) || float.IsInfinity(f)) throw new ArgumentException("Expected finite positive " + key);
        return f;
    }

    private static void Validate(JObject row, string allowed)
    {
        var keys = ("action atMs repeat everyMs " + allowed).Split(' ');
        foreach (var field in row.Properties())
        {
            if (!keys.Contains(field.Name)) throw new ArgumentException("Unexpected cue field " + field.Name);
            JToken value = field.Value;
            bool valid = field.Name switch
            {
                "names" or "outfit" or "materials" => value is JArray list && list.All(t => t.Type == JTokenType.String),
                "ids" => value is JArray ids && ids.All(t => t.Type == JTokenType.Integer),
                "kg" or "units" or "kelvin" => value.Type == JTokenType.Integer || value.Type == JTokenType.Float,
                "action" or "face" or "hair" or "personality" or "prefab" => value.Type == JTokenType.String && !string.IsNullOrWhiteSpace(value.ToString()),
                "powers" or "invincible" or "thermal" or "lifeSupport" or "breath" => value.Type == JTokenType.Boolean,
                _ => value.Type == JTokenType.Integer
            };
            if (!valid) throw new ArgumentException("Invalid cue field " + field.Name);
        }
    }

    internal Cue(JObject row, int index)
    {
        Index = index;
        Action = row.Value<string>("action");
        const string area = "x y width height ";
        const string style = "names level powers invincible thermal lifeSupport breath face hair outfit";
        Validate(row, Action switch
        {
            "transform" => "ids " + style,
            "dupes" => area + "count personality " + style,
            "drop" => area + "count prefab kg units kelvin",
            "creature" => area + "count prefab",
            "excavate" => area,
            "build_now" => "x y prefab materials kelvin",
            "camera" => "x y size durationMs",
            _ => throw new ArgumentException("Unknown cue action.")
        });
        At = Actions.Int(row, "atMs", 0, int.MaxValue);
        Repeat = row["repeat"] == null ? 1 : Actions.Int(row, "repeat", 1, int.MaxValue);
        if (Repeat == 1 && row["everyMs"] != null) throw new ArgumentException("everyMs needs repeat greater than one.");
        Every = Repeat == 1 ? 0 : Actions.Int(row, "everyMs", 1, int.MaxValue);
        Count = row["count"] == null ? 1 : Actions.Int(row, "count", 1, int.MaxValue);
        if (Action == "transform")
        {
            if (!(row["ids"] is JArray ids)) throw new ArgumentException("Missing duplicant ids.");
            Count = ids.Count;
            cast = new CastEffects(row, Count);
            return;
        }
        x = Actions.Int(row, "x", 0, Grid.WidthInCells - 1);
        y = Actions.Int(row, "y", 0, Grid.HeightInCells - 1);
        width = row["width"] == null ? 1 : Actions.Int(row, "width", 1, Grid.WidthInCells - x);
        height = row["height"] == null ? 1 : Actions.Int(row, "height", 1, Grid.HeightInCells - y);
        foreach (int cell in Cells())
            if (!Grid.IsValidCellInWorld(cell, ClusterManager.Instance.activeWorldId))
                throw new ArgumentException("Cue extends outside the active asteroid.");
        if (Action == "excavate") return;
        if (Action == "camera")
        {
            size = Actions.Int(row, "size", 3, 60);
            durationMs = row["durationMs"] == null ? 0 : Actions.Int(row, "durationMs", 0, int.MaxValue);
            return;
        }
        if (Action == "dupes") { cast = new CastEffects(row, Count); return; }
        var id = row.Value<string>("prefab") ?? throw new ArgumentException("Missing prefab ID.");
        kelvin = Quantity(row, "kelvin");
        if (Action == "build_now")
        {
            def = Assets.BuildingDefs.SingleOrDefault(b => b.PrefabID == id);
            if (!Actions.Available(def)) throw new ArgumentException("Unavailable building " + id);
            string[] ids = row["materials"]?.ToObject<string[]>();
            if (!kelvin.HasValue || ids == null || ids.Length != def.MaterialCategory.Length)
                throw new ArgumentException("Specify kelvin and one building material per slot.");
            for (int i = 0; i < ids.Length; i++)
                if (!Actions.Choices(def.MaterialCategory[i]).Contains(ids[i]))
                    throw new ArgumentException("Invalid building material " + ids[i]);
            materials = ids.Select(value => new Tag(value)).ToList();
            return;
        }
        prefab = Assets.GetPrefab(new Tag(id));
        if (prefab == null || prefab.PrefabID().Name != id || prefab.HasTag(GameTags.BaseMinion) || prefab.GetComponent<Building>() != null)
            throw new ArgumentException("Expected an installed item or critter prefab ID.");
        if (Action == "creature")
        {
            if (!prefab.HasTag(GameTags.Creature)) throw new ArgumentException("Not a critter prefab.");
            return;
        }
        if (prefab.GetComponent<Pickupable>() == null || prefab.HasTag(GameTags.Creature))
            throw new ArgumentException("Not a loose item.");
        var primary = prefab.GetComponent<PrimaryElement>();
        kg = Quantity(row, "kg");
        units = Quantity(row, "units");
        if (primary == null || !(primary.MassPerUnit > 0) || kg.HasValue == units.HasValue)
            throw new ArgumentException("Specify either kg or units per stack for a prefab with a valid mass per unit.");
        float amount = units ?? kg.Value / primary.MassPerUnit;
        if (!(amount > 0) || float.IsInfinity(amount) || float.IsInfinity(amount * primary.MassPerUnit))
            throw new ArgumentOutOfRangeException("Item quantity outside the engine's numeric range.");
    }

    private IEnumerable<int> Cells()
    {
        for (int j = y; j < y + height; j++)
        for (int i = x; i < x + width; i++) yield return Grid.XYToCell(i, j);
    }

    private bool Eligible(int cell)
    {
        if (Action == "camera") return Actions.Visible(cell);
        if (Action == "excavate") return Grid.Solid[cell] && !Grid.Foundation[cell] && Grid.Objects[cell, (int)ObjectLayer.Building] == null;
        if (Action == "build_now") return true;
        if (Grid.Solid[cell]) return false;
        int above = Grid.CellAbove(cell);
        return Action != "dupes" || (Grid.IsValidCellInWorld(above, ClusterManager.Instance.activeWorldId) && !Grid.Solid[above]);
    }

    internal object Preview() => new
    {
        index = Index, action = Action, atMs = At, repeat = Repeat, everyMs = Every, count = Count,
        eligibleCellsNow = Action == "transform" ? (int?)null : Cells().Count(Eligible), kg, units, durationMs
    };

    internal object Fire(System.Random random, CameraPan camera)
    {
        if (Action == "transform") { cast.Transform(); return new { changed = Count }; }
        if (Action == "camera") return camera.Begin(Grid.XYToCell(x, y), size, durationMs);
        if (Action == "build_now")
        {
            int cell = Grid.XYToCell(x, y);
            foreach (var offset in def.PlacementOffsets)
                if (!Grid.IsValidCellInWorld(Grid.OffsetCell(cell, offset), ClusterManager.Instance.activeWorldId))
                    throw new InvalidOperationException("Building crosses the world boundary.");
            var building = Actions.Place(def, cell, materials, kelvin);
            return new { built = building.PrefabID().Name, cell };
        }
        var cells = Cells().Where(Eligible).ToArray();
        if (Action == "excavate")
        {
            foreach (var cell in cells) SimMessages.Dig(cell);
            return new { submitted = cells.Length };
        }
        if (cells.Length == 0) throw new InvalidOperationException("No open spawn location in the specified rectangle.");
        int first = -1, last = -1;
        float? stackUnits = null, stackKg = null;
        for (int i = 0; i < Count; i++)
        {
            last = cells[random.Next(cells.Length)];
            if (i == 0) first = last;
            if (cast != null) { cast.Spawn(last, i); continue; }
            var anim = prefab.GetComponent<KBatchedAnimController>();
            var layer = anim == null ? Grid.SceneLayer.Creatures : anim.sceneLayer;
            var position = Grid.CellToPosCBC(last, layer);
            if (Action == "drop") position += Vector3.up * (Grid.CellSizeInMeters / 3f);
            var obj = GameUtil.KInstantiate(prefab, position, layer);
            if (Action == "drop")
            {
                var primary = obj.GetComponent<PrimaryElement>();
                if (kg.HasValue) primary.Mass = kg.Value;
                else primary.Units = units.Value;
                if (kelvin.HasValue) primary.Temperature = kelvin.Value;
            }
            obj.SetActive(true);
            if (Action == "drop")
            {
                var primary = obj.GetComponent<PrimaryElement>();
                stackKg = primary.Mass;
                stackUnits = primary.Units;
            }
        }
        return new { spawned = Count, first, last, stackUnits, stackKg };
    }
}

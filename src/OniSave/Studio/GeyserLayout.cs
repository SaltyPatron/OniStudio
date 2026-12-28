using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;

namespace OniSave.Studio;

public sealed record GeyserMove(string Type, int FromX, int FromY, int X, int Y);

/// <summary>Lay out a row of bays on a separate copy of the current colony.</summary>
public static class GeyserLayout
{
    public static (ColonySave Copy, List<GeyserMove> Moves) CreateCopy(ColonySave source, int worldId,
        int spacing, string? floorMaterial = null, string? backwall = null, int? row = null)
    {
        var catalog = GameCatalog.Load();
        var elements = ElementCatalog.Load();
        var copy = ColonySave.Load(source.Write());
        var world = ColonyWorlds.Read(copy).Single(w => w.Id == worldId);
        if (!SimGrid.TryRead(copy.Body.Sim, out var grid) || grid == null)
            throw new SaveFormatException("This colony has no editable terrain grid.");
        if (spacing < 7 || spacing > world.Width) throw new ArgumentOutOfRangeException(nameof(spacing));
        if (backwall != null && !grid.HasBackwall) throw new SaveFormatException("No backwall layer in this colony.");
        int ox = ColonyWorlds.WorldOriginX(world), oy = ColonyWorlds.WorldOriginY(world);
        var vents = GeyserService.GetGeysers(copy, catalog)
            .Where(g => (uint)(g.X - ox) < world.Width && (uint)(g.Y - oy) < world.Height)
            .OrderBy(g => g.TypeId, StringComparer.Ordinal).ThenBy(g => g.X).ThenBy(g => g.Y).ToList();
        if (vents.Count == 0) throw new InvalidOperationException("No geysers on this asteroid.");

        // Avoid other saved object anchors and queued spawns. Do not remove events to make space.
        var blocked = new HashSet<(int X, int Y)>();
        var live = vents.Select(g => g.LiveObject).OfType<GameObjectRecord>().ToHashSet();
        foreach (var group in copy.Body.Groups)
        foreach (var obj in group.Objects)
            if (!live.Contains(obj)) blocked.Add(((int)Math.Floor(obj.X), (int)Math.Floor(obj.Y)));
        if (SaveContext.GetSaveGameComponent(copy, "WorldGenSpawner")?.Find("spawnInfos") is KSequence pending)
        {
            var moving = vents.Select(g => g.BuriedSpawnInfo).OfType<KObj>().ToHashSet();
            foreach (var obj in pending.Items.OfType<KObj>())
                if (!moving.Contains(obj) && obj.Find("location_x") is KNumber x && obj.Find("location_y") is KNumber y)
                    blocked.Add(((int)x.Signed, (int)y.Signed));
        }

        List<(int X, int Y)> positions = [];
        int minY = oy + 5, maxY = oy + world.Height - 9;
        if (maxY < minY || row < minY || row > maxY) throw new InvalidOperationException("Row is outside the usable asteroid interior.");
        foreach (int y in Enumerable.Range(minY, maxY - minY + 1)
            .Where(y => row == null || row == y).OrderBy(y => Math.Abs(y - (oy + world.Height / 2))))
        {
            positions.Clear();
            for (int x = ox + 7; x <= ox + world.Width - 8 && positions.Count < vents.Count; x++)
            {
                bool free = true;
                for (int dx = -3; dx <= 3 && free; dx++)
                for (int dy = -1; dy <= 4; dy++)
                    if (blocked.Contains((x + dx, y + dy))) { free = false; break; }
                if (!free) continue;
                positions.Add((x, y));
                x += spacing - 1;
            }
            if (positions.Count == vents.Count) break;
        }
        if (positions.Count != vents.Count)
            throw new InvalidOperationException($"No clear row fits {vents.Count} bays at this spacing. Try a smaller gap or automatic row selection.");

        ElementMember? Solid(string? name) => name == null ? null :
            elements.TryGet(name, out var m) && m.Kind == "Solid" ? m : throw new ArgumentException($"Unknown solid {name}.");
        var floor = Solid(floorMaterial);
        var wall = Solid(backwall);
        if (!elements.TryGet("Vacuum", out var vacuum)) throw new InvalidDataException("Missing Vacuum in SimHashes.");
        List<GeyserMove> moves = [];
        for (int i = 0; i < vents.Count; i++)
        {
            var g = vents[i];
            var (x, y) = positions[i];
            moves.Add(new(g.TypeId, g.X, g.Y, x, y));
            if (g.LiveObject is { } obj)
            {
                obj.X += x - g.X;
                obj.Y += y - g.Y;
            }
            else if (g.BuriedSpawnInfo is { } pendingVent && pendingVent.Find("location_x") is KNumber px &&
                     pendingVent.Find("location_y") is KNumber py)
            {
                px.Bits = (uint)x;
                py.Bits = (uint)y;
            }
            else throw new SaveFormatException("Geyser has no editable location.");

            for (int dx = -3; dx <= 3; dx++)
            for (int dy = -1; dy <= 4; dy++)
            {
                int index = grid.Index(world.SimX + x - ox + dx, world.SimY + y - oy + dy);
                if (floor != null)
                {
                    var cell = dy == -1
                        ? new CellBrush(floor.Hash, ElementThermalPhysics.ComputeStableTemperatureK(floor), floor.DefaultMass, 0)
                        : new CellBrush(vacuum.Hash, 0, 0, 0);
                    cell.Apply(grid, index);
                }
                if (wall != null) grid.SetBackwall(index, wall.Hash, wall.DefaultMass, ElementThermalPhysics.ComputeStableTemperatureK(wall));
            }
        }
        copy.SetHeaderString("colonyGuid", Guid.NewGuid().ToString());
        copy.SetHeaderString("baseName", source.HeaderString("baseName") + " - Geyser Row");
        if (source.HeaderFields().Any(f => f.Name == "isAutoSave")) copy.SetHeaderField("isAutoSave", "false");
        return (copy, moves);
    }
}

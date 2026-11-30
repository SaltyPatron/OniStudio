using OniSave.Save;

namespace OniSave.Sim;

/// <summary>
/// The 16-byte terrain record: element hash, temperature, mass, radiation.
/// The per-cell tail and the map bytes stay where they are.
/// </summary>
public readonly record struct CellBrush(int Element, float Temperature, float Mass, float Radiation, int Disease = 0, int DiseaseCount = 0)
{
    public static CellBrush Read(SimGrid grid, int index)
    {
        int disease = 0;
        int count = 0;
        if (grid.HasDisease && grid.TryDisease(index, out int hash, out int stored) && stored > 0)
        {
            disease = hash;
            count = stored;
        }

        return new CellBrush(grid.Element(index), grid.Temperature(index), grid.Mass(index), grid.Radiation(index), disease, count);
    }

    public void Apply(SimGrid grid, int index)
    {
        grid.SetElement(index, Element);
        grid.SetTemperature(index, Temperature);
        grid.SetMass(index, Mass);
        grid.SetRadiation(index, Radiation);
        if (grid.HasDisease)
        {
            grid.SetDisease(index, DiseaseCount > 0 ? Disease : 0, DiseaseCount > 0 ? DiseaseCount : 0);
        }
    }
}

/// <summary>
/// A rectangle of brushes. Index <c>x + y * Width</c> is <c>y</c> cells up from the lower-left.
/// </summary>
public sealed class CellRegion
{
    public CellRegion(int width, int height, CellBrush[] cells)
    {
        if (width <= 0 || height <= 0 || cells.Length != width * height)
        {
            throw new ArgumentException("A region is a rectangle of cells.");
        }

        Width = width;
        Height = height;
        Cells = cells;
    }

    public int Width { get; }

    public int Height { get; }

    public CellBrush[] Cells { get; }
}

/// <summary>
/// Terrain edits in one world's local coordinates. The sim border sits outside that rectangle.
/// </summary>
public static class CellEdit
{
    public static bool TryRead(SimGrid grid, ColonyWorld world, int localX, int localY, out CellBrush brush)
    {
        brush = default;
        if (!TryIndex(grid, world, localX, localY, out int index))
        {
            return false;
        }

        brush = CellBrush.Read(grid, index);
        return true;
    }

    public static bool Apply(SimGrid grid, ColonyWorld world, int localX, int localY, CellBrush brush)
    {
        if (!TryIndex(grid, world, localX, localY, out int index))
        {
            return false;
        }

        brush.Apply(grid, index);
        return true;
    }

    public static int Fill(SimGrid grid, ColonyWorld world, int localX, int localY, CellBrush brush)
    {
        if (!TryIndex(grid, world, localX, localY, out int seed))
        {
            return 0;
        }

        int target = grid.Element(seed);
        int width = world.Width;
        var visited = new bool[width * world.Height];
        var queue = new Queue<int>();
        Enqueue(queue, visited, grid, world, localX, localY, target, width);
        int painted = 0;
        while (queue.Count > 0)
        {
            int key = queue.Dequeue();
            int x = key % width;
            int y = key / width;
            if (Apply(grid, world, x, y, brush))
            {
                painted++;
            }

            Enqueue(queue, visited, grid, world, x - 1, y, target, width);
            Enqueue(queue, visited, grid, world, x + 1, y, target, width);
            Enqueue(queue, visited, grid, world, x, y - 1, target, width);
            Enqueue(queue, visited, grid, world, x, y + 1, target, width);
        }

        return painted;
    }

    public static int Box(SimGrid grid, ColonyWorld world, int x0, int y0, int x1, int y1, CellBrush brush)
    {
        Bounds(world, x0, y0, x1, y1, out int left, out int bottom, out int right, out int top);
        int painted = 0;
        for (int y = bottom; y <= top; y++)
        {
            for (int x = left; x <= right; x++)
            {
                if (Apply(grid, world, x, y, brush))
                {
                    painted++;
                }
            }
        }

        return painted;
    }

    public static CellRegion Copy(SimGrid grid, ColonyWorld world, int x0, int y0, int x1, int y1)
    {
        Bounds(world, x0, y0, x1, y1, out int left, out int bottom, out int right, out int top);
        int width = right - left + 1;
        int height = top - bottom + 1;
        var cells = new CellBrush[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (TryIndex(grid, world, left + x, bottom + y, out int index))
                {
                    cells[x + (y * width)] = CellBrush.Read(grid, index);
                }
            }
        }

        return new CellRegion(width, height, cells);
    }

    public static int Stamp(SimGrid grid, ColonyWorld world, int originX, int originY, CellRegion region)
    {
        int painted = 0;
        for (int y = 0; y < region.Height; y++)
        {
            for (int x = 0; x < region.Width; x++)
            {
                if (Apply(grid, world, originX + x, originY + y, region.Cells[x + (y * region.Width)]))
                {
                    painted++;
                }
            }
        }

        return painted;
    }

    public static int Replace(SimGrid grid, ColonyWorld world, int match, CellBrush brush)
    {
        int painted = 0;
        for (int y = 0; y < world.Height; y++)
        {
            for (int x = 0; x < world.Width; x++)
            {
                if (TryIndex(grid, world, x, y, out int index) && grid.Element(index) == match)
                {
                    brush.Apply(grid, index);
                    painted++;
                }
            }
        }

        return painted;
    }

    public static int PaintRadius(SimGrid grid, ColonyWorld world, int centerX, int centerY, int radius, bool circle, CellBrush brush)
    {
        if (radius <= 0)
        {
            return Apply(grid, world, centerX, centerY, brush) ? 1 : 0;
        }

        int painted = 0;
        int r2 = radius * radius;
        for (int dy = -radius; dy <= radius; dy++)
        {
            for (int dx = -radius; dx <= radius; dx++)
            {
                if (circle && (dx * dx) + (dy * dy) > r2)
                {
                    continue;
                }

                if (Apply(grid, world, centerX + dx, centerY + dy, brush))
                {
                    painted++;
                }
            }
        }

        return painted;
    }

    public static int Line(SimGrid grid, ColonyWorld world, int x0, int y0, int x1, int y1, int radius, bool circle, CellBrush brush)
    {
        int painted = 0;
        int dx = Math.Abs(x1 - x0);
        int dy = Math.Abs(y1 - y0);
        int sx = x0 < x1 ? 1 : -1;
        int sy = y0 < y1 ? 1 : -1;
        int err = dx - dy;

        while (true)
        {
            painted += PaintRadius(grid, world, x0, y0, radius, circle, brush);
            if (x0 == x1 && y0 == y1) break;
            int e2 = err * 2;
            if (e2 > -dy) { err -= dy; x0 += sx; }
            if (e2 < dx) { err += dx; y0 += sy; }
        }

        return painted;
    }

    public static int RoomShell(SimGrid grid, ColonyWorld world, int x0, int y0, int x1, int y1, CellBrush wallBrush, CellBrush interiorBrush)
    {
        Bounds(world, x0, y0, x1, y1, out int left, out int bottom, out int right, out int top);
        int painted = 0;
        for (int y = bottom; y <= top; y++)
        {
            for (int x = left; x <= right; x++)
            {
                bool isWall = x == left || x == right || y == bottom || y == top;
                if (Apply(grid, world, x, y, isWall ? wallBrush : interiorBrush))
                {
                    painted++;
                }
            }
        }

        return painted;
    }

    public static int ExcavateRadius(SimGrid grid, ColonyWorld world, int centerX, int centerY, int radius, bool circle, ElementCatalog elements, CellBrush fillBrush)
    {
        int excavated = 0;
        int r = Math.Max(0, radius);
        int r2 = r * r;
        for (int dy = -r; dy <= r; dy++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                if (circle && r > 0 && (dx * dx) + (dy * dy) > r2) continue;
                if (!TryIndex(grid, world, centerX + dx, centerY + dy, out int idx)) continue;
                int hash = grid.Element(idx);
                if (elements.KindOf(hash).Equals("Solid", StringComparison.OrdinalIgnoreCase))
                {
                    fillBrush.Apply(grid, idx);
                    excavated++;
                }
            }
        }

        return excavated;
    }

    public static int PaintTemperatureRadius(SimGrid grid, ColonyWorld world, int centerX, int centerY, int radius, bool circle, float tempKelvin)
    {
        float clamped = Math.Clamp(tempKelvin, 1f, 9999f);
        int painted = 0;
        int r = Math.Max(0, radius);
        int r2 = r * r;
        int vacHash = ElementNames.Sdbm("Vacuum");
        int voidHash = ElementNames.Sdbm("Void");
        for (int dy = -r; dy <= r; dy++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                if (circle && r > 0 && (dx * dx) + (dy * dy) > r2) continue;
                if (!TryIndex(grid, world, centerX + dx, centerY + dy, out int idx)) continue;
                int el = grid.Element(idx);
                if (el == vacHash || el == voidHash || grid.Mass(idx) <= 0f) continue;
                grid.SetTemperature(idx, clamped);
                painted++;
            }
        }

        return painted;
    }

    public static int PaintMassRadius(SimGrid grid, ColonyWorld world, int centerX, int centerY, int radius, bool circle, float massKg)
    {
        float clamped = Math.Clamp(massKg, 0.001f, 100000f);
        int painted = 0;
        int r = Math.Max(0, radius);
        int r2 = r * r;
        int vacHash = ElementNames.Sdbm("Vacuum");
        int voidHash = ElementNames.Sdbm("Void");
        for (int dy = -r; dy <= r; dy++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                if (circle && r > 0 && (dx * dx) + (dy * dy) > r2) continue;
                if (!TryIndex(grid, world, centerX + dx, centerY + dy, out int idx)) continue;
                int el = grid.Element(idx);
                if (el == vacHash || el == voidHash) continue;
                grid.SetMass(idx, clamped);
                painted++;
            }
        }

        return painted;
    }

    public static CellRegion FlipHorizontal(CellRegion region)
    {
        var cells = new CellBrush[region.Cells.Length];
        for (int y = 0; y < region.Height; y++)
        {
            for (int x = 0; x < region.Width; x++)
            {
                cells[(region.Width - 1 - x) + (y * region.Width)] = region.Cells[x + (y * region.Width)];
            }
        }

        return new CellRegion(region.Width, region.Height, cells);
    }

    public static CellRegion FlipVertical(CellRegion region)
    {
        var cells = new CellBrush[region.Cells.Length];
        for (int y = 0; y < region.Height; y++)
        {
            for (int x = 0; x < region.Width; x++)
            {
                cells[x + ((region.Height - 1 - y) * region.Width)] = region.Cells[x + (y * region.Width)];
            }
        }

        return new CellRegion(region.Width, region.Height, cells);
    }

    public static CellRegion Rotate90Clockwise(CellRegion region)
    {
        int newW = region.Height;
        int newH = region.Width;
        var cells = new CellBrush[region.Cells.Length];
        for (int y = 0; y < region.Height; y++)
        {
            for (int x = 0; x < region.Width; x++)
            {
                int nx = y;
                int ny = newH - 1 - x;
                cells[nx + (ny * newW)] = region.Cells[x + (y * region.Width)];
            }
        }

        return new CellRegion(newW, newH, cells);
    }

    public static int ClearGerms(SimGrid grid, ColonyWorld world)
    {
        if (!grid.HasDisease)
        {
            return 0;
        }

        int cleared = 0;
        for (int y = 0; y < world.Height; y++)
        {
            for (int x = 0; x < world.Width; x++)
            {
                if (TryIndex(grid, world, x, y, out int index) && grid.TryDisease(index, out _, out int count) && count > 0)
                {
                    grid.SetDisease(index, 0, 0);
                    cleared++;
                }
            }
        }

        return cleared;
    }

    public static int ClearRadiation(SimGrid grid, ColonyWorld world)
    {
        int cleared = 0;
        for (int y = 0; y < world.Height; y++)
        {
            for (int x = 0; x < world.Width; x++)
            {
                if (TryIndex(grid, world, x, y, out int index) && grid.Radiation(index) > 0f)
                {
                    grid.SetRadiation(index, 0f);
                    cleared++;
                }
            }
        }

        return cleared;
    }

    private static void Enqueue(Queue<int> queue, bool[] visited, SimGrid grid, ColonyWorld world, int x, int y, int target, int width)
    {
        if ((uint)x >= (uint)world.Width || (uint)y >= (uint)world.Height)
        {
            return;
        }

        int key = x + (y * width);
        if (visited[key])
        {
            return;
        }

        if (!TryIndex(grid, world, x, y, out int index) || grid.Element(index) != target)
        {
            return;
        }

        visited[key] = true;
        queue.Enqueue(key);
    }

    private static void Bounds(ColonyWorld world, int x0, int y0, int x1, int y1, out int left, out int bottom, out int right, out int top)
    {
        int maxX = Math.Max(0, world.Width - 1);
        int maxY = Math.Max(0, world.Height - 1);
        left = Math.Clamp(Math.Min(x0, x1), 0, maxX);
        right = Math.Clamp(Math.Max(x0, x1), 0, maxX);
        bottom = Math.Clamp(Math.Min(y0, y1), 0, maxY);
        top = Math.Clamp(Math.Max(y0, y1), 0, maxY);
    }

    private static bool TryIndex(SimGrid grid, ColonyWorld world, int localX, int localY, out int index)
    {
        index = 0;
        if ((uint)localX >= (uint)world.Width || (uint)localY >= (uint)world.Height)
        {
            return false;
        }

        int simX = world.SimX + localX;
        int simY = world.SimY + localY;
        if (!grid.Contains(simX, simY))
        {
            return false;
        }

        index = grid.Index(simX, simY);
        return true;
    }
}

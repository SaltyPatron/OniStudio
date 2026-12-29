using OniSave.Save;
using OniSave.Sim;

namespace OniSave.Studio;

/// <summary>All coordinates refer to asteroid-local cells. Base is the first cell above a floor.</summary>
public sealed record RoomPlan(int Reference, int ClearHeight, int CenterLeft, int CenterWidth,
    int SideWidth, int ShaftWidth, int DoorWidth)
{
    public int Pitch => ClearHeight + 1;
    public int Gap => ShaftWidth + DoorWidth * 2;

    public static int? FirstOpenRow(ColonyWorld world, SimGrid grid, ElementCatalog elements)
    {
        if (!elements.TryGet("Unobtanium", out var boundary)) return null;
        int depth = world.Height;
        for (int x = 0; x < world.Width; x++)
        {
            int y = 0;
            while (y < depth && grid.Contains(world.SimX + x, world.SimY + y) &&
                   grid.Element(grid.Index(world.SimX + x, world.SimY + y)) == boundary.Hash) y++;
            if (y == 0) return null; // No continuous neutronium. Let the user set a reference.
            depth = Math.Min(y, depth);
        }
        return depth == world.Height ? null : depth;
    }

    public IEnumerable<int> Levels(int height)
    {
        if (ClearHeight < 1 || Reference < 0) throw new ArgumentOutOfRangeException(nameof(Reference));
        for (int y = Reference % Pitch; y <= height - ClearHeight; y += Pitch) yield return y;
    }

    public int? Level(int current, int height, int direction = 0) => Levels(height)
        .Where(y => direction == 0 || Math.Sign(y - current) == direction)
        .OrderBy(y => Math.Abs(y - current)).Cast<int?>().FirstOrDefault();

    public IEnumerable<(int Left, int Width, bool Shaft)> Columns(int width)
    {
        if (CenterWidth < 1 || SideWidth < 1 || ShaftWidth < 1 || DoorWidth < 0 ||
            CenterLeft < 0 || CenterLeft + CenterWidth > width)
            throw new ArgumentOutOfRangeException(nameof(CenterWidth));
        yield return (CenterLeft, CenterWidth, false);
        for (int x = CenterLeft + CenterWidth; x < width; x += Gap + SideWidth)
        {
            yield return (x + DoorWidth, ShaftWidth, true);
            yield return (x + Gap, SideWidth, false);
        }
        for (int x = CenterLeft; x > 0; x -= Gap + SideWidth)
        {
            yield return (x - DoorWidth - ShaftWidth, ShaftWidth, true);
            yield return (x - Gap - SideWidth, SideWidth, false);
        }
    }

    public int? Center(TileBounds box, int width, bool shaft) => Columns(width)
        .Where(c => c.Shaft == shaft && box.Width <= c.Width && c.Left >= 0 && c.Left + c.Width <= width)
        .Select(c => c.Left + (c.Width - box.Width) / 2)
        .OrderBy(x => Math.Abs(x - box.Left)).Cast<int?>().FirstOrDefault();

    public TileBounds AtCenter(TileBounds box, int level)
    {
        if (box.Width > CenterWidth || box.Height > ClearHeight)
            throw new InvalidOperationException("The building does not fit inside the center room.");
        return box.Offset(CenterLeft + (CenterWidth - box.Width) / 2 - box.Left, level - box.Bottom);
    }
}

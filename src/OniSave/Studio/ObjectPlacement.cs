using OniSave.Format;
using OniSave.Host;
using OniSave.Save;

namespace OniSave.Studio;

/// <summary>Inclusive bounds in asteroid-local cells. ONI anchors even widths left of center.</summary>
public readonly record struct TileBounds(int Left, int Bottom, int Right, int Top)
{
    public int Width => Right - Left + 1;
    public int Height => Top - Bottom + 1;
    public bool Contains(int x, int y) => x >= Left && x <= Right && y >= Bottom && y <= Top;
    public TileBounds Offset(int dx, int dy) => new(Left + dx, Bottom + dy, Right + dx, Top + dy);
    public bool Fits(ColonyWorld world) => Left >= 0 && Bottom >= 0 && Right < world.Width && Top < world.Height;
    public bool Intersects(TileBounds other) => Left <= other.Right && Bottom <= other.Top && Right >= other.Left && Top >= other.Bottom;
    public static TileBounds Union(IEnumerable<TileBounds> cells) => cells.Aggregate((a, b) =>
        new(Math.Min(a.Left, b.Left), Math.Min(a.Bottom, b.Bottom), Math.Max(a.Right, b.Right), Math.Max(a.Top, b.Top)));

    public static TileBounds For(GameCatalog catalog, ColonyWorld world, string prefab, GameObjectRecord obj)
    {
        int x = (int)Math.Floor(obj.X) - ColonyWorlds.WorldOriginX(world);
        int y = (int)Math.Floor(obj.Y) - ColonyWorlds.WorldOriginY(world);
        if (!catalog.BuildingSizes.TryGetValue(prefab, out var size)) return new(x, y, x, y);
        int rotation = (SaveContext.FindComponent(obj, "Rotatable")?.Find("orientation") as KEnum)?.Value ?? 0;
        return Relative(size.Width, size.Height, rotation).Offset(x, y);
    }

    public static TileBounds Relative(int width, int height, int rotation)
    {
        int left = width / 2 - width + 1, right = width / 2, top = height - 1;
        return rotation switch
        {
            1 => new(0, -right, top, -left),
            2 => new(-right, -top, -left, 0),
            3 => new(-top, left, 0, right),
            5 => new(-right, 0, -left, top),
            6 => new(left, -top, right, 0),
            _ => new(left, 0, right, top)
        };
    }
}

public static class ObjectPlacement
{
    public static int Align(int size, int start, int length, int percent)
    {
        if (percent is < 0 or > 100 || length < 1 || length > size) throw new ArgumentOutOfRangeException(nameof(percent));
        int target = (int)Math.Round((size - 1) * percent / 100.0 - (length - 1) / 2.0, MidpointRounding.AwayFromZero);
        return Math.Clamp(target, 0, size - length) - start;
    }

    public static MapCheckpoint Move(ColonyWorld world, IReadOnlyCollection<(GameObjectRecord Record, TileBounds Bounds)> objects, int dx, int dy)
    {
        return Arrange(world, objects.Select(o => (o.Record, o.Bounds, dx, dy)).Distinct().ToList());
    }

    public static MapCheckpoint Arrange(ColonyWorld world,
        IReadOnlyList<(GameObjectRecord Record, TileBounds Bounds, int Dx, int Dy)> moves)
    {
        if (moves.Count == 0 || moves.Any(m => !m.Bounds.Offset(m.Dx, m.Dy).Fits(world)))
            throw new InvalidOperationException("The whole selection must fit on this asteroid.");
        var records = moves.Select(m => m.Record).Distinct().ToArray();
        if (records.Length != moves.Count) throw new InvalidOperationException("Conflicting moves for one object.");
        var before = new MapCheckpoint(records);
        foreach (var move in moves)
        {
            move.Record.X += move.Dx;
            move.Record.Y += move.Dy;
        }
        return before;
    }
}

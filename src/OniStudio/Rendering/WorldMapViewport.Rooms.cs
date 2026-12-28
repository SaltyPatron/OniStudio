using System.Windows;
using System.Windows.Media;
using OniSave.Save;
using OniSave.Studio;

namespace OniStudio.Rendering;

public sealed partial class WorldMapViewport
{
    public RoomPlan? Guides { get; set; }
    public bool SnapDrag { get; set; }
    public sealed record Placement(MapEntityVisual Item, TileBounds Target);
    public IReadOnlyList<Placement> LayoutPreview { get; set; } = [];

    private (int X, int Y) DragOffset(int x, int y)
    {
        int dx = x - _dragStartX, dy = y - _dragStartY;
        if ((dx != 0 || dy != 0) && SnapDrag && Guides != null && _world != null && _picked.Count != 0)
        {
            var box = TileBounds.Union(Selection.Select(e => e.Bounds));
            if (Guides.Level(box.Bottom + dy, _world.Height) is int level) dy = level - box.Bottom;
        }
        return (dx, dy);
    }

    public string CheckLayout(IReadOnlyList<Placement> moves)
    {
        if (_world == null || _grid == null) return "No asteroid";
        var problems = new HashSet<string>();
        foreach (var move in moves)
        {
            var b = move.Target;
            if (!b.Fits(_world)) return "Outside asteroid";
            if (_entities.Any(e => e.Layer == EntityLayer.Building && e.Record != null &&
                !moves.Any(m => m.Item.Record == e.Record) && e.Bounds.Intersects(b))) problems.Add("building overlap");
            if (Guides != null && Guides.Columns(_world.Width).Any(c => c.Shaft && b.Left < c.Left + c.Width && b.Right >= c.Left))
                problems.Add("shaft overlap");
            for (int x = b.Left; x <= b.Right; x++)
            for (int y = b.Bottom; y <= b.Top; y++)
            {
                int hash = _grid.Element(_grid.Index(_world.SimX + x, _world.SimY + y));
                if (_elements.NameOf(hash) == "Unobtanium") problems.Add("neutronium");
                else if (IsSolid(hash)) problems.Add("solid terrain");
                else if (_elements.TryGet(hash, out var element) && element.Kind == "Liquid") problems.Add("liquid");
            }
            for (int x = b.Left; x <= b.Right; x++)
                if (b.Bottom == 0 || !IsSolid(_grid.Element(_grid.Index(_world.SimX + x, _world.SimY + b.Bottom - 1))))
                    problems.Add("check support");
        }
        return string.Join(", ", problems);
    }

    public void Arrange(IReadOnlyList<Placement> moves)
    {
        if (_world == null || moves.Count == 0 || moves.All(m => m.Target == m.Item.Bounds)) return;
        if (moves.Any(m => !_entities.Contains(m.Item))) throw new InvalidOperationException("Selection changed. Preview again.");
        string warning = CheckLayout(moves);
        Remember(ObjectPlacement.Arrange(_world, moves.Select(m => (m.Item.Record!, m.Item.Bounds,
            m.Target.Left - m.Item.Bounds.Left, m.Target.Bottom - m.Item.Bounds.Bottom)).ToList()));
        LayoutPreview = [];
        ClearSelection();
        _picked.AddRange(moves.Select(m => m.Item.Record!));
        RebuildEntities();
        FollowSelection(true);
        PositionsEdited?.Invoke();
        StatusChanged?.Invoke($"Aligned {moves.Count} buildings. {warning}  Ctrl+Z to undo.");
    }

    private void DrawRooms(DrawingContext dc, int w, int h)
    {
        if (_world == null || Guides is not { } plan) return;
        var floor = new SolidColorBrush(Color.FromArgb(108, 61, 223, 206));
        var shaft = new SolidColorBrush(Color.FromArgb(55, 255, 182, 48));
        var wall = new Pen(new SolidColorBrush(Color.FromArgb(144, 255, 211, 110)), 1);
        var edge = new Pen(new SolidColorBrush(Color.FromArgb(180, 147, 255, 230)), 1);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Rect Region(int x, int y, int width, int height) =>
            new(WorldToScreen(x, y + height, w, h), WorldToScreen(x + width, y, w, h));
        dc.PushClip(new RectangleGeometry(Region(0, 0, _world.Width, _world.Height)));
        foreach (var col in plan.Columns(_world.Width))
        {
            var band = Region(col.Left, 0, col.Width, _world.Height);
            if (col.Shaft)
            {
                dc.DrawRectangle(shaft, null, band);
                dc.DrawLine(wall, new Point(band.Left + band.Width / 2, 0), new Point(band.Left + band.Width / 2, h));
            }
            else dc.DrawRectangle(null, wall, band);
        }
        foreach (int y in plan.Levels(_world.Height))
        {
            var band = Region(0, y - 1, _world.Width, 1);
            if (band.Bottom < 0 || band.Top > h) continue;
            dc.DrawRectangle(floor, null, band);
            dc.DrawLine(edge, band.TopLeft, band.TopRight);
            if (_pixelsPerCell * plan.Pitch > 46)
                DrawHudPill(dc, dpi, Math.Max(5, band.Left + 5), band.Top - 20, $"Floor {y - 1}  ·  Base {y}");
        }
        dc.Pop();
        foreach (var move in LayoutPreview)
        {
            var b = move.Target;
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(88, 60, 247, 204)), new Pen(Brushes.Aquamarine, 2),
                Region(b.Left, b.Bottom, b.Width, b.Height));
        }
    }
}

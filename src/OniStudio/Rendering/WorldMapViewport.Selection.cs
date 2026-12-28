using System.Windows;
using System.Windows.Media;
using OniSave.Save;
using OniSave.Studio;

namespace OniStudio.Rendering;

public sealed partial class WorldMapViewport
{
    private readonly List<GameObjectRecord> _picked = [];
    private bool _dragSelection;
    private (int X, int Y)? PreviewMove { get; set; }
    private bool _previewWarning;
    public event Action<string>? MovePreviewChanged;
    public bool PickingCoordinates { get; set; }
    public IReadOnlyList<GameObjectRecord> Picked => _picked;
    public IReadOnlyList<MapEntityVisual> Objects => _entities;
    public List<MapEntityVisual> At(int x, int y) => _entities.Where(e => e.Record != null && e.Bounds.Contains(x, y))
        .OrderByDescending(e => _catalog.BuildingSizes.ContainsKey(e.Prefab)).ToList();

    public List<MapEntityVisual> Selection => _picked.Select(obj => _entities.First(e => e.Record == obj)).ToList();

    protected override void OnLostMouseCapture(System.Windows.Input.MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_leftDown && _dragSelection)
        {
            _leftDown = _dragSelection = false;
            SetPreview();
        }
    }

    public void ClearSelection()
    {
        _picked.Clear();
        _dragSelection = false;
        SetPreview();
    }

    public void ToggleObject(GameObjectRecord obj)
    {
        if (!_picked.Remove(obj)) _picked.Add(obj);
        InvalidateVisual();
    }

    public void SelectObject(GameObjectRecord obj)
    {
        ClearSelection();
        _picked.Add(obj);
        FollowSelection(true);
        Focus();
    }

    public void SetPreview(int? x = null, int? y = null)
    {
        (int X, int Y)? next = x.HasValue && y.HasValue ? (x.Value, y.Value) : null;
        if (next.HasValue && PreviewMove == next) return;
        PreviewMove = next;
        string message = "";
        _previewWarning = false;
        if (next is { } offset && _picked.Count != 0)
        {
            string warning = CheckMove(Selection, offset.X, offset.Y);
            _previewWarning = warning.Length != 0;
            message = $"Move ({offset.X:+0;-0;0}, {offset.Y:+0;-0;0})" +
                (_previewWarning ? "   ·   " + warning : "");
        }
        MovePreviewChanged?.Invoke(message);
        InvalidateVisual();
    }

    private void RestoreSelection(MapCheckpoint checkpoint)
    {
        RebuildEntities();
        if (checkpoint.Moved == null) return;
        ClearSelection();
        _picked.AddRange(checkpoint.Moved);
        FollowSelection(false);
    }

    private void FollowSelection(bool center)
    {
        if (_world == null || _picked.Count == 0) return;
        int x = (int)Math.Floor(_picked[0].X) - ColonyWorlds.WorldOriginX(_world);
        int y = (int)Math.Floor(_picked[0].Y) - ColonyWorlds.WorldOriginY(_world);
        if (center || Math.Abs(_camX - x) * _pixelsPerCell >= ActualWidth / 2 - 30 ||
            Math.Abs(_camY - y) * _pixelsPerCell >= ActualHeight / 2 - 30) CenterOn(x, y);
        else
        {
            _selectedX = x;
            _selectedY = y;
            InvalidateVisual();
            CellSelected?.Invoke(x, y);
        }
    }

    private string CheckMove(List<MapEntityVisual> selected, int dx, int dy)
    {
        if (_world == null || selected.Any(e => !e.Bounds.Offset(dx, dy).Fits(_world))) return "Outside asteroid";
        var buildings = selected.Where(e => e.Layer == EntityLayer.Building)
            .Select(e => new Placement(e, e.Bounds.Offset(dx, dy))).ToArray();
        return buildings.Length == 0 ? "" : CheckLayout(buildings);
    }

    public void MovePicked(int dx, int dy)
    {
        SetPreview();
        if (_world == null || _picked.Count == 0 || (dx == 0 && dy == 0)) return;
        var selected = Selection;
        if (selected.Any(e => !e.Bounds.Offset(dx, dy).Fits(_world)))
        {
            StatusChanged?.Invoke("The selection would cross the asteroid boundary.");
            return;
        }
        string warning = CheckMove(selected, dx, dy);
        Remember(ObjectPlacement.Move(_world, selected.Select(e => (e.Record!, e.Bounds)).ToList(), dx, dy));
        RebuildEntities();
        FollowSelection(false);
        PositionsEdited?.Invoke();
        StatusChanged?.Invoke($"Moved {_picked.Count} object(s) by ({dx}, {dy}). " +
            (warning.Length > 0 ? $"Check placement · {warning}. Ctrl+Z to undo." : "Undo with Ctrl+Z."));
    }

    private void DrawSelection(DrawingContext dc, int w, int h)
    {
        if (Tool != MapToolMode.Pick || _picked.Count == 0 || _world == null) return;
        void Outline(TileBounds bounds, Color color)
        {
            var rect = new Rect(WorldToScreen(bounds.Left, bounds.Top + 1, w, h), WorldToScreen(bounds.Right + 1, bounds.Bottom, w, h));
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(39, color.R, color.G, color.B)), new Pen(new SolidColorBrush(color), 2), rect);
        }
        foreach (var entity in Selection)
        {
            Outline(entity.Bounds, Colors.Gold);
            if (PreviewMove is { } move)
            {
                var dest = entity.Bounds.Offset(move.X, move.Y);
                Outline(dest, _previewWarning ? Colors.Tomato : Colors.Aquamarine);
            }
        }
    }
}

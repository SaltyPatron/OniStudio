using System.Windows;
using System.Windows.Controls;
using OniSave.Save;
using OniSave.Studio;
using OniStudio.Controls;
using OniStudio.Rendering;
using Placement = OniStudio.Rendering.WorldMapViewport.Placement;

namespace OniStudio.Views;

public partial class MapWorkspace
{
    private readonly Dictionary<int, RoomPlan> _plans = [];
    private ColonySave? _planSave;
    private StackPanel? _roomActions;
    private bool _guidesEnabled;
    private bool _snap;

    private static TextBlock Note(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6)
    };

    private static Button ActionButton(string label, Action action)
    {
        var b = new Button { Content = label, Margin = new Thickness(0, 2, 5, 3), Padding = new Thickness(8, 5, 8, 5) };
        b.Click += (_, _) => action();
        return b;
    }

    private void BindRooms()
    {
        RoomPanel.Children.Clear();
        Viewport.Guides = null;
        Viewport.LayoutPreview = [];
        _roomActions = null;
        if (_session.World is not { } world || _session.Grid is not { } grid) return;
        if (!ReferenceEquals(_planSave, _session.Save))
        {
            _planSave = _session.Save;
            _plans.Clear();
        }
        int? start = RoomPlan.FirstOpenRow(world, grid, _session.Elements);
        int w = world.Width, h = world.Height;
        var plan = _plans.GetValueOrDefault(world.Id) ??
            new RoomPlan(start ?? Viewport.SelectedY, 4, (w - Math.Min(16, w)) / 2, Math.Min(w, 16), 24, 3, 1);
        var root = new StackPanel();
        var show = new CheckBox { Content = "Show floor and shaft guides", IsChecked = _guidesEnabled };
        var snap = new CheckBox { Content = "Snap vertical drag to levels", IsChecked = _snap, Margin = new Thickness(0, 7, 0, 0) };
        root.Children.Add(show);
        root.Children.Add(snap);
        var description = Note("");
        root.Children.Add(description);

        NumericField Field(string label, int value, int min, int max) =>
            new(value, min, max, false, label, boxWidth: 53) { Margin = new Thickness(0, 3, 8, 3) };
        var reference = Field("Base Y", plan.Reference, 0, h - 1);
        var clear = Field("Clear height", plan.ClearHeight, 1, h - 1);
        var middle = Field("Center width", plan.CenterWidth, 1, w);
        var side = Field("Side width", plan.SideWidth, 1, w);
        var shaft = Field("Shaft", plan.ShaftWidth, 1, w);
        var doors = Field("Door each side", plan.DoorWidth, 0, w);
        var offset = Field("Center offset", plan.CenterLeft - (w - plan.CenterWidth) / 2, -w, w);
        var controls = new StackPanel();
        controls.Children.Add(Note(start.HasValue
            ? $"Minimum neutronium depth {start} cells. Y is the local standing tile, one above the floor."
            : "No continuous bottom neutronium. Pick a reference tile or set a local base Y."));
        var fields = new WrapPanel();
        foreach (var f in new[] { reference, clear, middle, side, shaft, doors, offset }) fields.Children.Add(f);
        controls.Children.Add(fields);
        var buttons = new WrapPanel();
        buttons.Children.Add(ActionButton("Apply guides", () => { show.IsChecked = true; Update(); }));
        buttons.Children.Add(ActionButton("Use picked base", () => { reference.Value = Viewport.SelectedY; Update(); }));
        buttons.Children.Add(ActionButton("Use picked floor", () =>
        {
            if (Viewport.SelectedY + 1 >= h) { _session.ReportStatus("No room above this floor.", true); return; }
            reference.Value = Viewport.SelectedY + 1;
            Update();
        }));
        buttons.Children.Add(ActionButton("Center on picked object", () =>
        {
            var chosen = Viewport.Selection;
            if (chosen.Count == 0) { _session.ReportStatus("Pick a building or group on the map first.", true); return; }
            var bounds = TileBounds.Union(chosen.Select(e => e.Bounds));
            reference.Value = bounds.Bottom;
            offset.Value = bounds.Left - (middle.IntValue - bounds.Width) / 2 - (w - middle.IntValue) / 2;
            Update();
        }));
        buttons.Children.Add(ActionButton("Reset", () => { _plans.Remove(world.Id); BindRooms(); }));
        controls.Children.Add(buttons);
        root.Children.Add(new Expander { Header = "Size and reference tile", Content = controls, IsExpanded = !start.HasValue });
        RoomPanel.Children.Add(new SectionCard("Room grid", null, root));
        _roomActions = new StackPanel();
        RoomPanel.Children.Add(_roomActions);
        show.Checked += (_, _) => Update();
        show.Unchecked += (_, _) => Update();
        snap.Checked += (_, _) => { show.IsChecked = true; Update(); };
        snap.Unchecked += (_, _) => Update();
        Update();

        void Update()
        {
            int left = (w - middle.IntValue) / 2 + offset.IntValue;
            Viewport.LayoutPreview = [];
            _guidesEnabled = show.IsChecked == true;
            _snap = snap.IsChecked == true;
            Viewport.SnapDrag = _snap && _guidesEnabled;
            if (left < 0 || left + middle.IntValue > w || reference.IntValue + clear.IntValue > h)
            {
                Viewport.Guides = null;
                description.Text = "The reference room must fit inside this asteroid. Adjust its offset, size or base Y.";
            }
            else
            {
                var p = new RoomPlan(reference.IntValue, clear.IntValue, left, middle.IntValue, side.IntValue, shaft.IntValue, doors.IntValue);
                _plans[world.Id] = p;
                Viewport.Guides = _guidesEnabled ? p : null;
                var levels = p.Levels(h).Where(y => y >= p.Reference).Take(4);
                description.Text = $"Base Y {string.Join(", ", levels)} … every {p.Pitch} cells.\n" +
                    $"Center {p.CenterWidth} × {p.ClearHeight} = {p.CenterWidth * p.ClearHeight} tiles. " +
                    $"Sides {p.SideWidth} × {p.ClearHeight} = {p.SideWidth * p.ClearHeight}.\n" +
                    $"Gold shafts leave {p.ShaftWidth} cells between doors. Teal marks the floor.";
            }
            Viewport.InvalidateVisual();
            RefreshRoomActions();
            RenderInspector(Viewport.SelectedX, Viewport.SelectedY);
        }
    }

    private void RefreshRoomActions()
    {
        if (_roomActions == null || _session.World is not { } world) return;
        _roomActions.Children.Clear();
        Viewport.LayoutPreview = [];
        Viewport.InvalidateVisual();
        if (Viewport.Guides is not { } p) return;
        var selected = Viewport.Selection;
        var tools = new StackPanel();
        if (selected.Count > 0)
        {
            var group = TileBounds.Union(selected.Select(e => e.Bounds));
            var row = new WrapPanel();
            void Move(string label, int dx, int dy)
            {
                var b = ActionButton(label, () => { Viewport.Focus(); Viewport.MovePicked(dx, dy); });
                b.MouseEnter += (_, _) => Viewport.SetPreview(dx, dy);
                b.MouseLeave += (_, _) => Viewport.SetPreview();
                b.IsEnabled = group.Offset(dx, dy).Fits(world) && (dx != 0 || dy != 0);
                row.Children.Add(b);
            }
            foreach (var direction in new[] { -1, 0, 1 })
                if (p.Level(group.Bottom, world.Height, direction) is int level)
                    Move((direction switch { -1 => "↓ ", 1 => "↑ ", _ => "Nearest " }) + level, 0, level - group.Bottom);
            if (p.Center(group, world.Width, false) is int room) Move("Room center", room - group.Left, 0);
            if (p.Center(group, world.Width, true) is int shaft) Move("Shaft", shaft - group.Left, 0);
            tools.Children.Add(row);
            _roomActions.Children.Add(new SectionCard(selected.Count == 1 ? selected[0].Label : $"{selected.Count} objects",
                $"Base {group.Bottom} · PgUp / PgDn to change level", tools));
        }

        MapEntityVisual? Pick(string id)
        {
            var items = Viewport.Objects.Where(o => o.Record != null && o.Prefab == id).ToList();
            if (items.Count == 1) return items[0];
            var picked = items.Where(selected.Contains).ToList();
            return picked.Count == 1 ? picked[0] : null;
        }

        var pod = Pick("Headquarters");
        var box = Pick("RationBox");
        var pair = new StackPanel();
        pair.Children.Add(Note("Moves buildings only. Terrain, support and pipes stay in place."));
        if (pod == null) pair.Children.Add(Note("Select one Printing Pod on this asteroid."));
        else if (p.Level(pod.Bounds.Bottom, world.Height) is int y)
        {
            if (pod.Bounds.Height > p.ClearHeight || pod.Bounds.Width > p.CenterWidth)
                pair.Children.Add(Note("The Printing Pod does not fit in this room."));
            else
            {
                var target = p.AtCenter(pod.Bounds, y);
                pair.Children.Add(Note($"Pod at local Y {pod.Bounds.Bottom} → {y} on floor {y - 1}. Center room X {p.CenterLeft}–{p.CenterLeft + p.CenterWidth - 1}."));
                var actions = new WrapPanel();
                var status = Note("");
                void Place(string caption, List<Placement> moves)
                {
                    var b = ActionButton(caption, () =>
                    {
                        try { Viewport.Arrange(moves); Viewport.Focus(); }
                        catch (InvalidOperationException ex) { _session.ReportStatus(ex.Message, true); }
                    });
                    b.IsEnabled = moves.Any(m => m.Target != m.Item.Bounds) && moves.All(m => m.Target.Fits(world));
                    b.MouseEnter += (_, _) =>
                    {
                        Viewport.LayoutPreview = moves;
                        Viewport.InvalidateVisual();
                        status.Text = Viewport.CheckLayout(moves);
                    };
                    b.MouseLeave += (_, _) => { Viewport.LayoutPreview = []; Viewport.InvalidateVisual(); status.Text = ""; };
                    actions.Children.Add(b);
                }
                Place("Pod only", [new(pod, target)]);
                if (box != null && box.Bounds.Width <= p.CenterWidth && box.Bounds.Height <= p.ClearHeight)
                    foreach (int d in new[] { -1, 1 })
                    {
                        int by = y + d * p.Pitch;
                        Place($"Box {(d > 0 ? "above" : "below")} · {by}", [new(pod, target), new(box, p.AtCenter(box.Bounds, by))]);
                    }
                else pair.Children.Add(Note("Select one Ration Box that fits to move it with the Pod."));
                pair.Children.Add(actions);
                pair.Children.Add(status);
            }
        }
        _roomActions.Children.Add(new SectionCard("Colony center", "Hover to preview. Ctrl+Z undoes both moves.", pair));
    }
}

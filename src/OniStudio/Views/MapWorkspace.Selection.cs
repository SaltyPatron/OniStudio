using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OniSave.Save;
using OniSave.Studio;
using OniStudio.Controls;
using OniStudio.Rendering;

namespace OniStudio.Views;

public partial class MapWorkspace
{
    public IReadOnlyList<MapEntityVisual> MapObjects => Viewport.Objects;

    private GridLength _panelWidth = new(385);
    private int _nudge = 1;

    private void SetPanelVisible(bool visible)
    {
        if (visible == (Inspector.Visibility == Visibility.Visible)) return;
        if (!visible) _panelWidth = InspectorColumn.Width;
        Inspector.Visibility = PanelSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        InspectorColumn.MinWidth = visible ? 310 : 0;
        InspectorColumn.Width = visible ? _panelWidth : new GridLength(0);
        SplitterColumn.Width = new GridLength(visible ? 5 : 0);
        PanelButton.Content = visible ? "Hide panel" : "Show panel";
    }

    internal void TogglePanel(object sender, RoutedEventArgs e)
    {
        SetPanelVisible(Inspector.Visibility != Visibility.Visible);
        Viewport.Focus();
    }

    private void ZoomIn(object sender, RoutedEventArgs e) { Viewport.Zoom(true); Viewport.Focus(); }
    private void ZoomOut(object sender, RoutedEventArgs e) { Viewport.Zoom(false); Viewport.Focus(); }

    public void ShowRooms() { SetPanelVisible(true); RightTabs.SelectedItem = RoomsTab; }

    public void ShowBlueprints() { SetPanelVisible(true); RightTabs.SelectedItem = BlueprintsTabItem; }

    public void ShowObject(GameObjectRecord obj)
    {
        SetPanelVisible(true);
        SelectTool(MapToolMode.Pick);
        RightTabs.SelectedIndex = 0;
        Viewport.SelectObject(obj);
        Viewport.Focus();
    }

    private bool HandleMovement(KeyEventArgs e)
    {
        if (Viewport.Tool != MapToolMode.Pick || Viewport.Picked.Count == 0) return false;
        if (e.Key == Key.Escape)
        {
            Viewport.ClearSelection();
            RenderInspector(Viewport.SelectedX, Viewport.SelectedY);
            return true;
        }
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) return false;
        int step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 5 : _nudge;
        if (Viewport.Guides is { } plan && _session.World is { } world && e.Key is Key.PageUp or Key.PageDown)
        {
            var bounds = TileBounds.Union(Viewport.Selection.Select(e => e.Bounds));
            if (plan.Level(bounds.Bottom, world.Height, e.Key == Key.PageUp ? 1 : -1) is int level)
                Viewport.MovePicked(0, level - bounds.Bottom);
            return true;
        }
        switch (e.Key)
        {
            case Key.Left: Viewport.MovePicked(-step, 0); break;
            case Key.Right: Viewport.MovePicked(step, 0); break;
            case Key.Up: Viewport.MovePicked(0, step); break;
            case Key.Down: Viewport.MovePicked(0, -step); break;
            default: return false;
        }
        return true;
    }

    private void BuildSelection(int cx, int cy)
    {
        if (_session.World is not { } world || Viewport.Tool != MapToolMode.Pick) return;
        var here = Viewport.At(cx, cy);
        var selected = Viewport.Selection;
        if (here.Count == 0 && selected.Count == 0) return;
        var panel = new StackPanel();
        if (here.Count > 1 || selected.Count == 0)
        {
            var stack = new WrapPanel();
            foreach (var item in here)
            {
                var choose = new Button { Content = item.Label, ToolTip = item.Prefab, Margin = new Thickness(0, 0, 4, 5) };
                choose.Click += (_, _) => Viewport.SelectObject(item.Record!);
                stack.Children.Add(choose);
            }
            if (here.Count > 3) panel.Children.Add(new Expander { Header = $"{here.Count} objects here", Content = stack });
            else panel.Children.Add(stack);
        }
        if (selected.Count == 0)
        {
            InspectorPanel.Children.Add(new SectionCard("Select an object", "Click a name to move or inspect.", panel));
            return;
        }

        var first = selected[0];
        var record = first.Record!;
        var group = TileBounds.Union(selected.Select(e => e.Bounds));
        var title = selected.Count == 1 ? first.Label : $"{selected.Count} objects";
        var inspect = new Button { Content = "Inspect", ToolTip = first.Prefab, Margin = new Thickness(6, 0, 0, 0) };
        inspect.Click += (_, _) => _session.InspectRaw(record);
        int px = (int)Math.Floor(record.X), py = (int)Math.Floor(record.Y);
        var moves = new WrapPanel();
        _nudge = Math.Min(_nudge, Math.Max(world.Width, world.Height));
        var step = new NumericField(_nudge, 1, Math.Max(world.Width, world.Height), false, "Step", boxWidth: 42)
        {
            Margin = new Thickness(0, 0, 5, 0),
            ToolTip = "Tiles per arrow press or movement click. Shift+arrow always moves five."
        };
        step.ValueChanged += value => _nudge = (int)value;
        Button MoveButton(string caption, int x, int y, bool nudge = false)
        {
            var button = new Button { Content = caption, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 2, 4, 2),
                VerticalAlignment = VerticalAlignment.Center };
            int dx = x, dy = y;
            ToolTipService.SetShowOnDisabled(button, true);
            void UpdateMove()
            {
                dx = nudge ? x * _nudge : x;
                dy = nudge ? y * _nudge : y;
                button.IsEnabled = group.Offset(dx, dy).Fits(world);
                button.ToolTip = (button.IsEnabled ? "" : "Outside asteroid · ") + $"To ({px + dx}, {py + dy}) · offset ({dx:+0;-0;0}, {dy:+0;-0;0})";
            }
            UpdateMove();
            if (nudge) step.ValueChanged += _ => UpdateMove();
            button.MouseEnter += (_, _) => Viewport.SetPreview(dx, dy);
            button.MouseLeave += (_, _) => Viewport.SetPreview();
            button.Click += (_, _) => { Viewport.Focus(); Viewport.MovePicked(dx, dy); };
            return button;
        }

        moves.Children.Add(step);
        moves.Children.Add(MoveButton("←", -1, 0, true));
        moves.Children.Add(MoveButton("↑", 0, 1, true));
        moves.Children.Add(MoveButton("↓", 0, -1, true));
        moves.Children.Add(MoveButton("→", 1, 0, true));
        var clear = new Button { Content = "Deselect", Margin = new Thickness(6, 2, 0, 2) };
        clear.Click += (_, _) => { Viewport.ClearSelection(); RenderInspector(cx, cy); Viewport.Focus(); };
        moves.Children.Add(clear);
        panel.Children.Add(moves);

        if (Viewport.Guides is { } plan)
        {
            var row = new WrapPanel();
            foreach (int direction in new[] { -1, 0, 1 })
                if (plan.Level(group.Bottom, world.Height, direction) is int level)
                    row.Children.Add(MoveButton((direction switch { -1 => "↓ ", 1 => "↑ ", _ => "Level " }) + level, 0, level - group.Bottom));
            if (plan.Center(group, world.Width, false) is int room)
                row.Children.Add(MoveButton("Room", room - group.Left, 0));
            if (plan.Center(group, world.Width, true) is int shaft)
                row.Children.Add(MoveButton("Shaft", shaft - group.Left, 0));
            panel.Children.Add(row);
        }

        var align = new StackPanel();
        foreach (bool horizontal in new[] { true, false })
        {
            var row = new WrapPanel();
            row.Children.Add(new TextBlock { Text = horizontal ? "X" : "Y", Width = 19, VerticalAlignment = VerticalAlignment.Center });
            foreach (int percent in new[] { 10, 25, 50, 75, 90 })
            {
                int dx = horizontal ? ObjectPlacement.Align(world.Width, group.Left, group.Width, percent) : 0;
                int dy = horizontal ? 0 : ObjectPlacement.Align(world.Height, group.Bottom, group.Height, percent);
                row.Children.Add(MoveButton(percent == 50 ? "Center" : $"{percent}%", dx, dy));
            }
            align.Children.Add(row);
        }
        var coords = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var xField = new NumericField(px, ColonyWorlds.WorldOriginX(world), ColonyWorlds.WorldOriginX(world) + world.Width - 1, false, "X", boxWidth: 50);
        var yField = new NumericField(py, ColonyWorlds.WorldOriginY(world), ColonyWorlds.WorldOriginY(world) + world.Height - 1, false, "Y", boxWidth: 50);
        var place = new Button { Content = "Move", Margin = new Thickness(4, 0, 0, 0) };
        place.Click += (_, _) => { Viewport.Focus(); Viewport.MovePicked(xField.IntValue - px, yField.IntValue - py); };
        coords.Children.Add(xField);
        coords.Children.Add(yField);
        coords.Children.Add(place);
        align.Children.Add(coords);
        align.Children.Add(new TextBlock { Text = "Percentages align the group center. Coordinates use the first object's world tile. Terrain, support and utility networks stay in place.",
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 5, 0, 0) });
        var advanced = new Expander { Header = "Align or enter coordinates", Content = align, IsExpanded = _alignOpen, Margin = new Thickness(0, 7, 0, 0) };
        advanced.Expanded += (_, _) => _alignOpen = true;
        advanced.Collapsed += (_, _) => _alignOpen = false;
        panel.Children.Add(advanced);
        InspectorPanel.Children.Add(new SectionCard(title, $"({px}, {py}) · {group.Width}×{group.Height} · Drag or use arrows. Shift moves 5.", panel, inspect));
    }

    private bool _alignOpen = true;
}

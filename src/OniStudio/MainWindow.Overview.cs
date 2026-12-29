using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OniSave.Save;
using OniSave.Studio;
using OniStudio.Rendering;
using OniStudio.Views;

namespace OniStudio;

public partial class MainWindow
{
    private sealed record Route(string Label, RadioButton Workspace, Action? Follow = null, string? Unavailable = null)
    {
        public void Open()
        {
            if (Unavailable != null) return;
            Workspace.IsChecked = true;
            Follow?.Invoke();
        }
    }

    private IEnumerable<(string Title, RadioButton Tab, Route[] Links)> Tasks()
    {
        string? save = _save == null ? "Open a save to use this tool." : null;
        string? map = _session.World == null || _session.Grid == null ? "Open a save with readable terrain." : null;
        string? crew = _save == null || DuplicantService.GetDuplicants(_save).Count == 0 ? "This save has no duplicants." : null;
        Route Select(string prefab, string label)
        {
            var targets = _mapView.MapObjects.Where(o => o.Record != null && o.Prefab == prefab).ToList();
            return new Route(label, NavMap, () =>
            {
                if (targets.Count == 1) _mapView.ShowObject(targets[0].Record!);
                else { FindClick(this, new()); FindText.Text = $"Map {prefab}"; }
            }, map ?? (targets.Count == 0 ? "No matching object on this asteroid." : null));
        }
        Route Dupe(string name, TabItem tab) => new(name, NavDuplicants, () =>
        {
            if (_duplicantsView.RosterList.Items.Count == 0) _duplicantsView.RosterSearch.Clear();
            tab.IsSelected = true;
        }, crew);
        Route Items(string group) => new(group, NavSpawner, () => _spawnerView.Browse(group),
            save ?? (_session.Items.Categories.Contains(group) ? null : "No matching category in the installed catalog."));
        yield return ("Plan the base", NavMap, [
            Select("Headquarters", "Move the Printing Pod"), Select("RationBox", "Move a Ration Box"),
            new("Room guides & alignment", NavMap, _mapView.ShowRooms, map),
            new("Blueprints & stamps", NavMap, _mapView.ShowBlueprints, map)]);
        yield return ("Edit duplicants", NavDuplicants, [
            Dupe("Skills & interests", _duplicantsView.TabSkills), Dupe("Super presets", _duplicantsView.TabSuper),
            Dupe("Gear, suits & pockets", _duplicantsView.TabPockets), Dupe("Traits & effects", _duplicantsView.TabTraits)]);
        yield return ("Manage supplies", NavSpawner, [
            Items("Food"), Items("Ingredients"), Items("Medical Supplies"),
            new("Edit existing stacks", NavResources, () => _resourcesView.TabItems.IsSelected = true, save)]);
        yield return ("Colony life", NavSchedules, [
            new("Work schedules", NavSchedules, null, save), Dupe("Work priorities", _duplicantsView.TabPriorities),
            Dupe("Identity & appearance", _duplicantsView.TabProfile),
            Dupe("Vitals & attributes", _duplicantsView.TabStats),
            new("Critters", NavResources, () => _resourcesView.TabCritters.IsSelected = true, save)]);
        yield return ("World & utilities", NavWorld, [
            new("Colony settings", NavWorld, null, save), new("Geysers & vents", NavGeysers, null, save),
            new("Buildings & pipes", NavResources, () => _resourcesView.TabBuildings.IsSelected = true, save),
            new("Materials & debris", NavResources, () => _resourcesView.TabMaterials.IsSelected = true, save)]);
        yield return ("Inspect & compare", NavHistory, [
            new("Review edits against disk", NavHistory, _historyView.Review, save),
            new("Save history", NavHistory), new("Installed game catalog", NavCatalog), new("Raw data & templates", NavRaw, null, save)]);
    }

    private static TextBlock Line(string text, double size, string color = "App.Text", bool strong = false)
    {
        var line = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap,
            FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
        line.SetResourceReference(TextBlock.ForegroundProperty, color);
        return line;
    }

    private static Border Surface(UIElement child)
    {
        var box = new Border { CornerRadius = new(9), BorderThickness = new(1),
            Padding = new(16, 14, 16, 14), Margin = new(6), Child = child };
        box.SetResourceReference(Border.BackgroundProperty, "App.Panel");
        box.SetResourceReference(Border.BorderBrushProperty, "App.Line");
        return box;
    }

    private void ShowOverview()
    {
        var page = new StackPanel { MaxWidth = 1250, Margin = new(18, 16, 18, 24) };
        var overview = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = page };
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.45, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition());
        var info = new StackPanel { Margin = new(8, 6, 18, 6), VerticalAlignment = VerticalAlignment.Center };
        top.Children.Add(info);
        page.Children.Add(Surface(top));
        if (_save is { } save)
        {
            string cycles = save.HeaderFields().FirstOrDefault(f => f.Name == "numberOfCycles").Text ?? "—";
            info.Children.Add(Line($"COLONY    /    CYCLE {cycles}", 11, "App.Accent", true));
            var name = Line(save.HeaderString("baseName") ?? Path.GetFileNameWithoutExtension(_path) ?? "Colony", 27, strong: true);
            name.Margin = new(0, 4, 0, 6);
            info.Children.Add(name);
            int crew = DuplicantService.GetDuplicants(save).Count;
            int geysers = GeyserService.GetGeysers(save, _session.Catalog).Count;
            info.Children.Add(Line($"{crew} {(crew == 1 ? "duplicant" : "duplicants")}     ·     {WorldPicker.Items.Count} {(WorldPicker.Items.Count == 1 ? "world" : "worlds")}     ·     {geysers} geysers and vents", 14));
            var file = Line(Path.GetFileName(_path) ?? "", 12, "App.Muted");
            file.ToolTip = _path;
            file.Margin = new(0, 18, 0, 4);
            info.Children.Add(file);
            if (_path != null)
            {
                var target = ResolveQuickSavePath(_path);
                string state = _session.IsDirty ? "Unsaved edits" : "No pending edits";
                info.Children.Add(Line($"{state}   ·   Ctrl+S {(PathsEqual(target, _path) ? "updates this file" : "creates " + Path.GetFileName(target))}",
                    12, _session.IsDirty ? "App.Accent" : "App.Success"));
            }
            if (_session.World is { } world && _session.Grid != null)
            {
                var (x, y) = MapWorkspace.FindHomeCell(save, world);
                var preview = new WorldMapViewport { IsHitTestVisible = false, Focusable = false, Height = 138, ClipToBounds = true };
                preview.Bind(save, world, _session.Grid, x, y);
                preview.CenterOn(x, y, 13);
                var region = new DockPanel();
                var caption = Line($"{world.Name}    ·    {world.Width} × {world.Height}     /     Open map   →", 12, strong: true);
                caption.Margin = new(10, 7, 10, 8);
                DockPanel.SetDock(caption, Dock.Bottom);
                region.Children.Add(caption);
                region.Children.Add(preview);
                var jump = new Button { Content = region, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    ToolTip = "Open this asteroid in the map editor", Padding = new(0), Margin = new(3) };
                System.Windows.Automation.AutomationProperties.SetName(jump, $"Open map of {world.Name}");
                jump.Click += (_, _) => NavMap.IsChecked = true;
                Grid.SetColumn(jump, 1);
                top.Children.Add(jump);
            }
        }
        else
        {
            info.Children.Add(Line("Oni Studio", 27, strong: true));
            info.Children.Add(Line("Open a colony save or browse your installed game catalog.", 14, "App.Muted"));
            var open = new Button { Content = "Open save…", HorizontalAlignment = HorizontalAlignment.Left,
                Style = (Style)FindResource("AccentButton"), Margin = new(0, 12, 0, 0) };
            open.Click += OpenClick;
            info.Children.Add(open);
        }
        var tasks = new UniformGrid { Columns = 3 };
        foreach (var (title, tab, links) in Tasks())
        {
            var card = new StackPanel();
            var heading = new DockPanel { Margin = new(5, 0, 0, 10) };
            var glyph = Line((string)tab.Tag, 17, "App.Accent");
            glyph.FontFamily = new("Segoe MDL2 Assets");
            glyph.Margin = new(0, 0, 10, 0);
            heading.Children.Add(glyph);
            heading.Children.Add(Line(title, 16, strong: true));
            card.Children.Add(heading);
            foreach (var link in links)
            {
                var button = new Button { Content = link.Label, HorizontalContentAlignment = HorizontalAlignment.Left,
                    ToolTip = link.Unavailable ?? link.Workspace.Content, IsEnabled = link.Unavailable == null,
                    Background = System.Windows.Media.Brushes.Transparent, BorderBrush = System.Windows.Media.Brushes.Transparent,
                    Padding = new(5, 6, 5, 6) };
                ToolTipService.SetShowOnDisabled(button, true);
                button.Click += (_, _) => link.Open();
                card.Children.Add(button);
            }
            tasks.Children.Add(Surface(card));
        }
        page.Children.Add(tasks);
        var foot = Line("Ctrl+K   Find an item, duplicant or tool         Alt+Home   Overview         F1   Shortcuts", 12, "App.Muted");
        foot.Margin = new(8, 8, 0, 0);
        page.Children.Add(foot);
        WorkspaceHost.Content = overview;
    }
}

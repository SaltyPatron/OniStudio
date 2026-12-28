using System.Windows;
using System.Windows.Controls;
using OniSave.Save;
using OniSave.Sim;
using OniSave.Studio;
using OniStudio.Controls;

namespace OniStudio.Views;

public partial class WorldWorkspace : UserControl
{
    private readonly StudioSession _session;

    public WorldWorkspace(StudioSession session)
    {
        InitializeComponent();
        _session = session;
        _session.SaveChanged += Refresh;
    }

    private void ReturnToTop(object sender, RoutedEventArgs e) => Page.ScrollToTop();

    private void JumpToSection(object sender, SelectionChangedEventArgs e)
    {
        if (Sections.SelectedItem is not SectionCard card) return;
        if (card.Child is Expander expander) expander.IsExpanded = true;
        Page.UpdateLayout();
        Page.ScrollToVerticalOffset(card.TranslatePoint(new Point(), RootPanel).Y);
        Sections.SelectedIndex = -1;
    }

    public void Refresh()
    {
        Sections.ItemsSource = null;
        Scope.Text = _session.World is { } current ? $"Active asteroid · {current.Name}   /   {current.Width} × {current.Height}" : "";
        RootPanel.Children.Clear();
        if (_session.Save == null)
        {
            var empty = new TextBlock { Text = "Open a save file to manage colony maintenance, spawner, terraforming, and difficulty." };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            RootPanel.Children.Add(empty);
            return;
        }

        ColonySave save = _session.Save;

        // 1. Colony Quick Actions & Maintenance
        var maintWrap = new WrapPanel();
        var sandboxCb = new CheckBox
        {
            Content = "Enable Sandbox Mode",
            IsChecked = WorldMaintenanceService.GetSandboxEnabled(save),
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 16, 8),
        };
        sandboxCb.Checked += (_, _) => { WorldMaintenanceService.SetSandboxEnabled(save, true); _session.NotifyMutated("Sandbox Mode enabled."); };
        sandboxCb.Unchecked += (_, _) => { WorldMaintenanceService.SetSandboxEnabled(save, false); _session.NotifyMutated("Sandbox Mode disabled."); };
        maintWrap.Children.Add(sandboxCb);

        void AddAction(string label, Func<string> run, bool accent = false)
        {
            var btn = new Button { Content = label, Margin = new Thickness(0, 0, 8, 8) };
            if (accent) btn.Style = (Style)FindResource("AccentButton");
            btn.Click += (_, _) => _session.NotifyMutated(run());
            maintWrap.Children.Add(btn);
        }

        AddAction("Unlock All Research (DLC-Safe)", () =>
        {
            int n = WorldMaintenanceService.UnlockAllResearch(save, _session.Catalog);
            return $"Unlocked {n} technologies compatible with this save's DLCs.";
        }, accent: true);

        AddAction("Ready Printing Pod Now", () =>
            WorldMaintenanceService.ReadyPrintingPod(save) ? "Printing Pod timer reset to 0s!" : "No Immigration component found.");

        AddAction("Reveal Discovered Asteroids", () =>
            $"Revealed {WorldMaintenanceService.RevealMap(save, 255):N0} cells on discovered asteroids (undiscovered planets left fogged so geysers & critters spawn normally).");

        AddAction("Repair Unvisited Planet Spawns", () =>
        {
            WorldMaintenanceService.UndiscoveredSpawnRepairResult r = WorldMaintenanceService.RepairUndiscoveredPlanetSpawns(save);
            return r.CellsReset > 0
                ? $"Repaired {r.AsteroidsRepaired} unvisited asteroid(s) ({r.CellsReset:N0} cells reset) — rescued {r.PendingSpawnsRescued:N0} pending geysers, critters, plants & POIs!"
                : $"All unvisited asteroids are healthy ({r.PendingSpawnsRescued:N0} pending spawns ready).";
        });

        AddAction("Cool & Disinfect Buildings (20 °C)", () =>
            $"Cooled & disinfected {WorldMaintenanceService.CoolAndRepairAllBuildings(save, 293.15f):N0} warm buildings.");

        AddAction("Charge All Batteries", () =>
            $"Charged {WorldMaintenanceService.ChargeAllBatteries(save):N0} batteries.");

        AddAction("Tame & Refresh All Critters", () =>
            $"Tamed, fed, and refreshed {WorldMaintenanceService.TameAndCareAllCritters(save):N0} critters.");

        AddAction("Consolidate Loose Debris (FPS Boost)", () =>
        {
            (int groups, int removed) = InventoryService.ConsolidateWorldDebris(save);
            return $"Merged {groups:N0} element stacks and removed {removed:N0} duplicate debris objects.";
        });

        RootPanel.Children.Add(new SectionCard("Colony actions and cheats", null, maintWrap, collapsed: true));

        var endpoints = TeleportNetwork.Read(save);
        if (endpoints.Count > 0)
        {
            var network = new StackPanel();
            foreach (var endpoint in endpoints)
            {
                var targets = TeleportNetwork.Candidates(endpoint, endpoints).ToList();
                string detail = endpoint.Prefab == "TeleportalPad" ? " · logic-controlled pad" :
                    TeleportNetwork.Receiver(endpoint.Prefab) == null ? "" : targets.Count switch
                    {
                        0 => " · no off-world receiver found",
                        1 => $" → {targets[0].WorldName} ({targets[0].X}, {targets[0].Y})",
                        _ => $" · {targets.Count} possible receivers, ambiguous route"
                    };
                var button = new Button
                {
                    Content = $"{endpoint.WorldName} · {_session.Catalog.LabelOf(endpoint.Prefab)} ({endpoint.X}, {endpoint.Y})" +
                        (endpoint.Queued ? " · queued" : " · spawned") + detail,
                    HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 2),
                    IsEnabled = endpoint.WorldId.HasValue, ToolTip = endpoint.Prefab + " · Show location on map"
                };
                button.Click += (_, _) => _session.JumpToMap(endpoint.X, endpoint.Y);
                network.Children.Add(button);
            }
            RootPanel.Children.Add(new SectionCard($"Teleporters ({endpoints.Count})",
                "Possible routes include queued spawns. The game selects the receiver when it runs.", network, collapsed: true));
        }

        // 2. Asteroids & Spaced Out! Cluster
        List<AsteroidSummary> asteroids = ClusterService.GetAsteroids(save, _session.Catalog);
        if (asteroids.Count > 0)
        {
            var clusterHeader = new StackPanel { Orientation = Orientation.Horizontal };
            int undiscovered = asteroids.Count(a => !a.IsDiscovered);
            if (undiscovered > 0)
            {
                var discAllBtn = new Button { Content = $"Discover All {undiscovered} Hidden Asteroids", Style = (Style)FindResource("AccentButton") };
                discAllBtn.Click += (_, _) =>
                {
                    int n = ClusterService.DiscoverAllAsteroids(save);
                    _session.NotifyMutated($"Discovered {n} hidden asteroids in the starmap cluster.");
                    Refresh();
                };
                clusterHeader.Children.Add(discAllBtn);
            }

            var astStack = new StackPanel();
            foreach (AsteroidSummary ast in asteroids)
            {
                AsteroidSummary a = ast;
                var row = new DockPanel();
                var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

                if (!a.IsDiscovered)
                {
                    var discBtn = new Button { Content = "Discover", Padding = new Thickness(8, 2, 8, 2), FontSize = 11, Margin = new Thickness(0, 0, 6, 0) };
                    discBtn.Click += (_, _) =>
                    {
                        ClusterService.SetAsteroidDiscovered(a.AsteroidObject, true);
                        _session.NotifyMutated($"Discovered asteroid '{a.DisplayName}'.");
                        Refresh();
                    };
                    actions.Children.Add(discBtn);
                }

                var openMapBtn = new Button { Content = "Open Map", Padding = new Thickness(8, 2, 8, 2), FontSize = 11 };
                openMapBtn.Click += (_, _) => _session.SwitchWorldAndOpenMap(a.WorldId);
                actions.Children.Add(openMapBtn);

                DockPanel.SetDock(actions, Dock.Right);
                row.Children.Add(actions);

                var left = new StackPanel();
                var top = new StackPanel { Orientation = Orientation.Horizontal };
                var nameBox = new TextBox { Text = a.DisplayName, Width = 175, FontWeight = FontWeights.SemiBold, Padding = new Thickness(5, 1, 5, 1) };
                nameBox.LostFocus += (_, _) =>
                {
                    if (!string.IsNullOrWhiteSpace(nameBox.Text) && nameBox.Text.Trim() != a.DisplayName)
                    {
                        ClusterService.RenameAsteroid(a.AsteroidObject, nameBox.Text);
                        _session.NotifyMutated($"Renamed asteroid to '{nameBox.Text.Trim()}'.");
                    }
                };
                top.Children.Add(nameBox);

                string badgeText = a.IsStartWorld ? "HOME" : (a.IsDiscovered ? "DISCOVERED" : "HIDDEN");
                var badgeColor = a.IsStartWorld
                    ? System.Windows.Media.Color.FromRgb(46, 134, 72)
                    : (a.IsDiscovered ? System.Windows.Media.Color.FromRgb(42, 108, 152) : System.Windows.Media.Color.FromRgb(110, 114, 126));
                top.Children.Add(new Border
                {
                    Background = new System.Windows.Media.SolidColorBrush(badgeColor),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = badgeText, FontSize = 9, FontWeight = FontWeights.Bold, Foreground = System.Windows.Media.Brushes.White },
                });
                left.Children.Add(top);

                string traits = a.WorldTraits.Count > 0 ? $"  •  Traits: {string.Join(", ", a.WorldTraits)}" : "";
                string stories = a.StoryTraits.Count > 0 ? $"  •  Story: {string.Join(", ", a.StoryTraits)}" : "";
                var sub = new TextBlock
                {
                    Text = $"{a.WorldTemplate} ({a.Width}×{a.Height})  •  {a.DuplicantCount} Dupes  •  {a.GeyserCount} Geysers  •  {a.BuildingCount:N0} Buildings{traits}{stories}",
                    FontSize = 11,
                    Margin = new Thickness(0, 3, 0, 0),
                    TextWrapping = TextWrapping.Wrap,
                };
                sub.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
                left.Children.Add(sub);
                row.Children.Add(left);

                var card = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 6), Child = row };
                card.SetResourceReference(Border.BackgroundProperty, "App.Inset");
                card.SetResourceReference(Border.BorderBrushProperty, "App.Line");
                astStack.Children.Add(card);
            }

            List<RocketSummary> rockets = ClusterService.GetRockets(save, _session.Catalog);
            if (rockets.Count > 0)
            {
                astStack.Children.Add(new TextBlock { Text = $"Active Rockets & Spacecraft ({rockets.Count})", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 4) });
                foreach (RocketSummary r in rockets)
                {
                    var rLine = new TextBlock { Text = $"• {r.Name} ({r.PrefabId}) — {r.Status} at ({r.X}, {r.Y})", Margin = new Thickness(4, 2, 0, 2) };
                    astStack.Children.Add(rLine);
                }
            }

            RootPanel.Children.Add(new SectionCard($"Asteroids & Starmap Cluster ({asteroids.Count})", "Rename asteroids, discover hidden worlds, inspect world/story traits, and jump directly to any asteroid map.", astStack, clusterHeader));
        }

        // 3. Asteroid Terraformer
        if (_session.World != null && _session.Grid != null)
        {
            var terraWrap = new WrapPanel();
            var terraPicker = new SearchablePicker(210) { Margin = new Thickness(0, 0, 10, 6) };
            terraPicker.SetOptions(_session.BuildElementOptions(includeVacuum: true), "Oxygen");
            var terraMass = new NumericField(2, 0, 100000, true, "Mass:", "kg", 70) { Margin = new Thickness(0, 0, 10, 6) };
            var terraTemp = new NumericField(21, -273.15, 5000, true, "Temp:", "°C", 65) { Margin = new Thickness(0, 0, 10, 6) };

            terraPicker.OptionCommitted += opt =>
            {
                if (_session.Elements.TryGet(opt.Value, out ElementMember em))
                {
                    (float defM, float safeT) = _session.Elements.StableDefaultsFor(em.Hash);
                    terraMass.Value = defM;
                    terraTemp.Value = safeT <= 0.1f ? -273.15 : Math.Round(safeT - 273.15, 1);
                }
            };

            var flattenBtn = new Button { Content = "Flatten Asteroid Interior", Style = (Style)FindResource("DangerButton"), Margin = new Thickness(0, 0, 0, 6) };
            flattenBtn.Click += (_, _) =>
            {
                string elemName = terraPicker.SelectedValueId;
                if (!_session.Elements.TryGet(elemName, out ElementMember em))
                {
                    _session.ReportStatus($"Unknown element '{elemName}'.", isError: true);
                    return;
                }

                if (MessageBox.Show($"Replace the entire interior of {_session.World.Name} ({_session.World.Width}×{_session.World.Height}) with {em.Name}?", "Confirm Terraform", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                {
                    return;
                }

                float tempK = em.Kind == "Vacuum" ? 0f : (float)(terraTemp.Value + 273.15);
                int painted = WorldMaintenanceService.SandboxFlattenWorld(_session.Grid, _session.World, new CellBrush(em.Hash, tempK, terraMass.FloatValue, 0f), 3);
                _session.NotifyMutated($"Flattened {painted:N0} interior cells on {_session.World.Name} to {em.Name}.");
            };

            terraWrap.Children.Add(terraPicker);
            terraWrap.Children.Add(terraMass);
            terraWrap.Children.Add(terraTemp);
            terraWrap.Children.Add(flattenBtn);
            RootPanel.Children.Add(new SectionCard($"Asteroid Sandbox Terraformer ({_session.World.Name})", "Preserves Neutronium perimeter and geyser foundation pads.", terraWrap, collapsed: true));
        }

        // 4. Colony Difficulty & Custom Game Settings
        List<(string Key, string Value)> settings = WorldMaintenanceService.GetCustomGameSettings(save);
        if (settings.Count > 0)
        {
            var grid = new WrapPanel();
            foreach ((string key, string val) in settings)
            {
                string capturedKey = key;
                var card = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 8, 8), Width = 310 };
                card.SetResourceReference(Border.BackgroundProperty, "App.Inset");
                card.SetResourceReference(Border.BorderBrushProperty, "App.Line");
                var dock = new DockPanel();
                var box = new TextBox { Text = val, Width = 120 };
                box.LostFocus += (_, _) => { WorldMaintenanceService.SetCustomGameSetting(save, capturedKey, box.Text.Trim()); _session.MarkDirty(); };
                DockPanel.SetDock(box, Dock.Right);
                dock.Children.Add(box);
                dock.Children.Add(new TextBlock { Text = capturedKey, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0) });
                card.Child = dock;
                grid.Children.Add(card);
            }

            RootPanel.Children.Add(new SectionCard("Colony Difficulty & Custom Game Settings", "Includes the debugWasUsed setting.", grid, collapsed: true));
        }
        Sections.ItemsSource = RootPanel.Children.OfType<SectionCard>().ToArray();
    }
}

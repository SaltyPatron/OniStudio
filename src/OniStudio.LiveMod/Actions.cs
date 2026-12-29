using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniStudio.Live;

internal static class Actions
{
    internal static int Int(JObject args, string key, int min, int max)
    {
        if (args[key]?.Type != JTokenType.Integer) throw new ArgumentException("Missing integer " + key);
        int value = args.Value<int>(key);
        if (value < min || value > max) throw new ArgumentOutOfRangeException(key);
        return value;
    }

    internal static bool Visible(int cell) => Grid.IsValidCellInWorld(cell, ClusterManager.Instance.activeWorldId) && Grid.IsVisible(cell);
    internal static bool Available(BuildingDef def) => def != null && !def.DebugOnly && !def.Deprecated &&
        def.ShowInBuildMenu && def.IsAvailable() && Game.IsCorrectDlcActiveForCurrentSave(def);

    internal static string[] Choices(string slot) => MaterialSelector.GetValidMaterials(new Tag(slot), true)
        .Select(t => t.Name).Distinct().OrderBy(t => t, StringComparer.Ordinal).ToArray();

    internal static object Execute(Game game, string name, JObject args, string folder)
    {
        if (name == "new_game" || name == "new_game_status" || name == "choose_setup" || name == "name_colony")
            return NewGameOrders.Execute(game, name, args);
        var speed = SpeedControlScreen.Instance;
        var clock = GameClock.Instance;
        var cluster = ClusterManager.Instance;
        if ((name is "dig" or "mop" or "sweep") && (args["width"] != null || args["height"] != null)
            || name == "build" && (args["toX"] != null || args["toY"] != null || args["connect"] != null))
            return BulkOrders.Place(game, name, args, folder);
        if (name == "resume" || name == "speed" || name == "assign_equipment" || name == "dig" || name == "build" || name == "move_to")
            ScreenState.RequireClear();
        switch (name)
        {
            case "batch_orders": return BulkOrders.Batch(game, args, folder);
            case "cluster_status": return ClusterWatch.Summary();
            case "runtime_inventory": return RuntimeInventory.Read();
            case "registry_entries": return RuntimeInventory.Entries(args);
            case "prefab_components": return RuntimeInventory.ComponentsFor(args);
            case "chore_evidence": return ChoreEvidence.Search(args);
            case "chores_at": return ChoreEvidence.At(Cell(args), Int(args, "dupe", 1, int.MaxValue));
            case "diagnostics": return ColonyAlerts.Diagnostics(ClusterWatch.World(args));
            case "diagnostic": return ColonyAlerts.Result(ColonyAlerts.Find(ClusterWatch.World(args), args.Value<string>("id")));
            case "notifications": return ColonyAlerts.Notifications();
            case "hover_text": return Tooltips.Hover();
            case "tooltips_at": return Tooltips.At(Cell(args));
            case "dupe_tooltips": return Tooltips.ForDupe(Int(args, "dupe", 1, int.MaxValue));
            case "critters": return CritterNutrition.List();
            case "plant_status": return PlantNutrition.Read(Int(args, "plant", 1, int.MaxValue));
            case "circuit_at": return UtilityReadings.Circuit(game, Cell(args));
            case "critter_diet": return CritterNutrition.Read(Int(args, "critter", 1, int.MaxValue));
            case "track_feeding": return FeedingObserver.Set(game, folder, Int(args, "critter", 1, int.MaxValue),
                args.Value<bool?>("enabled") ?? throw new ArgumentException("Specify enabled."));
            case "routes_to": return ClusterWatch.RoutesTo(args);
            case "watch_start":
            case "watch_stop":
            case "watch_status":
            case "watch_create":
            case "watch_read":
            case "watch_cancel":
            case "watch_forget":
            case "watch_list":
                return ClusterWatch.Execute(game, name, args, folder);
            case "overlays":
            case "set_overlay":
                return ColonyViews.Overlays(args, name == "set_overlay");
            case "room_at": return ColonyViews.RoomAt(game, args);
            case "crops":
            case "harvest":
                return ColonyChoices.Plants(name, args);
            case "printing_pod":
            case "open_pod":
            case "choose_print":
                return ColonyChoices.Pod(name, args);
            case "colony_status":
            case "supplies":
            case "day_reports":
            case "ultra_speed":
            case "research":
            case "tech_tree":
            case "recipes":
            case "queue_recipe":
            case "plot":
            case "plant":
                return ColonyPlay.Execute(name, args);
            case "achievement_status": return CuePlayer.Achievements(game);
            case "cast": return CastEffects.Inspect();
            case "schedules": return ShiftOrders.Read();
            case "set_schedule_alarms": return ShiftOrders.SetAlarms(args);
            case "behavior":
            case "skill_tree":
            case "booster_slots":
            case "attribute_sources":
            case "set_interest":
            case "set_skill_points":
            case "set_skill_experience":
            case "learn_skill":
            case "grant_skill":
            case "unlearn_skill":
            case "training":
            case "set_attribute":
            case "set_priority":
            case "set_amount":
                return Behavior.Execute(name, args);
            case "preview_cues":
            case "play_cues":
            case "cue_status":
            case "stop_cues":
                return CuePlayer.Execute(game, name, args, folder);
            case "save_checkpoint":
            case "save_and_quit":
                return ColonyFiles.Save(game, args, name == "save_and_quit");
            case "ui_state":
                return new { dialog = ScreenState.Read(), gameStarted = game.GameStarted(), paused = speed.IsPaused };
            case "choose_dialog":
                return ScreenState.Choose(Int(args, "dialog", int.MinValue, int.MaxValue), Int(args, "button", int.MinValue, int.MaxValue));
            case "observe":
                var active = cluster.activeWorld;
                return new
                {
                    world = cluster.activeWorldId, cycle = clock.GetCycle(), frame = clock.GetFrame(),
                    grid = new { width = Grid.WidthInCells, height = Grid.HeightInCells },
                    worldBounds = new
                    {
                        minX = (int)active.minimumBounds.x, minY = (int)active.minimumBounds.y,
                        maxX = (int)active.maximumBounds.x, maxY = (int)active.maximumBounds.y
                    },
                    gameStarted = game.GameStarted(),
                    dialog = ScreenState.Read(),
                    seconds = clock.GetTimeAsDouble(), paused = speed.IsPaused, speed = speed.GetSpeed(),
                    screenshotMode = DebugHandler.ScreenshotMode, recording = Capture.Status(),
                    duplicants = Components.LiveMinionIdentities.Items.Select(d => new
                    {
                        id = d.GetComponent<KPrefabID>().InstanceID, name = d.GetProperName(), world = d.GetMyWorldId(),
                        move = MoveOrders.Last(d),
                        x = Mathf.FloorToInt(d.transform.position.x), y = Mathf.FloorToInt(d.transform.position.y)
                    }).ToArray()
                };
            case "equipment":
                return EquipmentOrders.Inspect(Int(args, "dupe", 1, int.MaxValue), args.Value<string>("prefab"));
            case "can_move_to":
            case "move_to":
            {
                return MoveOrders.Request(Int(args, "dupe", 1, int.MaxValue), Cell(args), name == "move_to");
            }
            case "assign_equipment":
                return EquipmentOrders.Assign(Int(args, "dupe", 1, int.MaxValue), Int(args, "item", 1, int.MaxValue));
            case "pause": if (!speed.IsPaused) speed.Pause(false); break;
            case "resume": if (speed.IsPaused) speed.Unpause(false); break;
            case "speed": speed.SetSpeed(Int(args, "value", 0, 2)); break;
            case "record": return Capture.Begin(game, folder, Int(args, "seconds", 1, 120), Int(args, "fps", 1, int.MaxValue));
            case "stop_recording": return Capture.Stop();
            case "buildings":
            {
                string category = args.Value<string>("category");
                var menu = category == null ? null : TUNING.BUILDINGS.PLANORDER
                    .Where(p => p.category == new HashedString(category))
                    .SelectMany(p => p.buildingAndSubcategoryData).Select(p => p.Key).ToArray();
                if (menu != null && menu.Length == 0) throw new ArgumentException("Unknown or empty build menu category.");
                return Assets.BuildingDefs.Where(b => Available(b) && (menu == null || menu.Contains(b.PrefabID)))
                    .Select(b => new
                {
                    id = b.PrefabID, b.WidthInCells, b.HeightInCells, slots = b.MaterialCategory,
                    researched = Db.Get().TechItems.IsTechItemComplete(b.PrefabID)
                }).Where(b => !args.Value<bool>("researchedOnly") || b.researched).ToArray();
            }
            case "materials":
            case "build":
            case "replace_tile":
            {
                var def = Assets.BuildingDefs.SingleOrDefault(d => d.PrefabID == args.Value<string>("prefab"));
                if (!Available(def)) throw new ArgumentException("Unknown, hidden or unavailable building.");
                if (name == "materials") return new
                {
                    id = def.PrefabID, def.Mass, slots = def.MaterialCategory.Select(slot => new { slot, choices = Choices(slot) }).ToArray(),
                    requirements = PlanScreen.Instance.GetBuildableState(def).ToString()
                };
                int cell = Cell(args);
                if (game.SandboxModeActive || DebugHandler.InstantBuildMode || !Db.Get().TechItems.IsTechItemComplete(def.PrefabID)
                    || PlanScreen.Instance.GetBuildableState(def) != PlanScreen.RequirementsState.Complete)
                    throw new InvalidOperationException("Normal researched construction with available materials required.");
                string[] ids = args.Value<string>("materials").Split(',');
                if (ids.Length != def.MaterialCategory.Length) throw new ArgumentException("Wrong number of materials.");
                for (int i = 0; i < ids.Length; i++)
                    if (!Choices(def.MaterialCategory[i]).Contains(ids[i])) throw new ArgumentException("Material not allowed in slot " + i);
                var tags = ids.Select(id => new Tag(id)).ToList();
                if (tags.Count == 0 || ElementLoader.GetElement(tags[0]) == null)
                    throw new InvalidOperationException("The primary construction material must be an element.");
                if (!def.MaterialsAvailable(tags, cluster.activeWorld)) throw new InvalidOperationException("Materials unavailable.");
                foreach (var offset in def.PlacementOffsets)
                    if (!Visible(Grid.OffsetCell(cell, offset))) throw new InvalidOperationException("Footprint outside visible world.");
                if (name == "replace_tile")
                {
                    ScreenState.RequireClear();
                    int id = Int(args, "id", 1, int.MaxValue);
                    var plan = Place(def, cell, tags, null, id);
                    return new { ordered = def.PrefabID, cell, replacing = id,
                        id = plan.GetComponent<KPrefabID>().InstanceID, layer = def.ReplacementLayer.ToString() };
                }
                Place(def, cell, tags, null);
                return new { ordered = def.PrefabID, cell };
            }
            case "utilities_at": return UtilityLines.At(game, Cell(args));
            case "sweeper_reach": return SweeperReach.Read(Cell(args),
                Cell(new JObject { ["x"] = args["toX"], ["y"] = args["toY"] }));
            case "thermal_at": return UtilityReadings.Thermal(Cell(args));
            case "storage_at": return StorageReadings.Inspect(Cell(args));
            case "loose_at": return ItemOrders.At(Cell(args));
            case "meal_target": return MealChoices.Read(Int(args, "dupe", 1, int.MaxValue));
            case "food_permission": return MealChoices.Set(Int(args, "dupe", 1, int.MaxValue), args.Value<string>("food"),
                args.Value<bool?>("allowed") ?? throw new ArgumentException("Specify allowed."));
            case "track_meals": return FeedingObserver.Set(game, folder, Int(args, "dupe", 1, int.MaxValue),
                args.Value<bool?>("enabled") ?? throw new ArgumentException("Specify enabled."), resident: true);
            case "relocate": return ItemOrders.Relocate(game, Cell(args),
                Cell(new JObject { ["x"] = args["toX"], ["y"] = args["toY"] }), Int(args, "id", 1, int.MaxValue));
            case "storage_filter": return StorageReadings.Set(Cell(args), args);
            case "connect_utility":
            case "connect_wire":
                return UtilityLines.Connect(game, name == "connect_wire" ? "Electrical" : args.Value<string>("kind"),
                    Cell(args), Cell(new JObject { ["x"] = args["toX"], ["y"] = args["toY"] }));
            case "dig":
            {
                int cell = Cell(args);
                if (HasDigOrder(cell)) throw new InvalidOperationException("Dig already ordered.");
                if (!Grid.Solid[cell] || Grid.Foundation[cell])
                    throw new InvalidOperationException("Select a natural solid.");
                if (DigTool.PlaceDig(cell) == null) throw new InvalidOperationException("Dig order rejected. Check dig filters.");
                return new { ordered = "dig", cell };
            }
            case "mop": case "sweep": return PlayerOrders.Clean(Cell(args), name == "mop");
            case "user_actions": case "invoke_action": return PlayerOrders.Context(game, Cell(args), args, name == "invoke_action");
            case "cancel_order":
            case "order_priority":
            case "deconstruct":
            {
                ScreenState.RequireClear();
                int cell = Cell(args);
                int id = Int(args, "id", 1, int.MaxValue);
                var obj = PlayerOrders.Target(cell, args);
                var work = obj.GetComponent<Deconstructable>();
                if (name != "deconstruct")
                {
                    if (name == "cancel_order")
                    {
                        if (obj.GetComponent<Diggable>() == null && obj.GetComponent<Constructable>() == null &&
                            obj.GetComponent<Moppable>() == null &&
                            (work == null || !work.IsMarkedForDeconstruction()))
                            throw new InvalidOperationException("Select a pending mop, dig, construction or deconstruction order.");
                        obj.Trigger((int)GameHashes.Cancel);
                        return new { requested = "cancel", cell, id };
                    }
                    var target = obj.GetComponent<Prioritizable>();
                    if (target == null || !target.showIcon || !target.IsPrioritizable() || obj.GetComponent<MinionIdentity>() != null)
                        throw new InvalidOperationException("This order cannot be prioritized.");
                    int level = Int(args, "priority", 1, 9);
                    var setting = new PrioritySetting(PriorityScreen.PriorityClass.basic, level);
                    var previous = target.GetMasterPriority();
                    target.SetMasterPriority(setting);
                    if (target.GetMasterPriority() != setting) throw new InvalidOperationException("Priority change rejected.");
                    return new { cell, id, previous, priority = level };
                }
                if (work == null || !work.allowDeconstruction)
                    throw new InvalidOperationException("Deconstruction unavailable.");
                if (work.IsMarkedForDeconstruction()) throw new InvalidOperationException("Deconstruction already ordered.");
                work.QueueDeconstruction(false);
                if (!work.IsMarkedForDeconstruction()) throw new InvalidOperationException("Game rejected deconstruction.");
                return new { ordered = "deconstruct", cell, id };
            }
            case "camera": return Frame(Cell(args), Int(args, "size", 3, 60));
            case "order_targets":
            case "fluids":
            case "worksite":
            case "region":
            {
                int x = Int(args, "x", 0, Grid.WidthInCells - 1), y = Int(args, "y", 0, Grid.HeightInCells - 1);
                int w = Int(args, "width", 1, Math.Min(32, Grid.WidthInCells - x));
                int h = Int(args, "height", 1, Math.Min(32, Grid.HeightInCells - y));
                var cells = new List<object>();
                var seen = new HashSet<int>();
                string mode = args.Value<string>("mode") ?? "full";
                if (mode != "full" && (mode != "layout" || (name != "region" && name != "fluids")))
                    throw new ArgumentException("Choose full or layout on a region or fluids query.");
                var layout = mode == "layout" ? new Layout(x, y, w, h) : null;
                var markers = name == "region" ? game.GetComponent<EntombedItemVisualizer>() : null;
                if (name == "region" && markers == null)
                    throw new InvalidOperationException("Buried item markers are unavailable.");
                for (int j = y; j < y + h; j++)
                for (int i = x; i < x + w; i++)
                {
                    int cell = Grid.XYToCell(i, j);
                    if (!Visible(cell)) continue;
                    if (name == "order_targets")
                    {
                        BulkOrders.Targets(cell, i, j, cells, seen);
                        continue;
                    }
                    if (name == "fluids")
                    {
                        if (layout != null) { layout.Add(i, j, UtilityReadings.FluidLayout(game, cell)); continue; }
                        var fluid = UtilityReadings.Fluids(game, cell, i, j);
                        if (fluid != null) cells.Add(fluid);
                        continue;
                    }
                    var building = Grid.Objects[cell, (int)ObjectLayer.Building];
                    if (layout != null)
                    {
                        layout.Add(i, j, new { element = Grid.Element[cell].id.ToString(), solid = Grid.Solid[cell],
                            foundation = Grid.Foundation[cell], digOrdered = HasDigOrder(cell),
                            buriedItem = markers.IsEntombedItem(cell),
                            building = building == null ? null : building.GetComponent<KPrefabID>()?.PrefabTag.Name });
                        continue;
                    }
                    if (name == "worksite")
                    {
                        if (building == null || !seen.Add(building.GetInstanceID())) continue;
                        var built = building.GetComponent<BuildingComplete>();
                        var construction = building.GetComponent<BuildingUnderConstruction>();
                        if (built == null && construction == null) continue;
                        var definition = built == null ? construction.Def : built.Def;
                        if (args.Value<bool>("excludeStructural"))
                        {
                            var prefab = definition.BuildingComplete;
                            if (prefab.GetComponent<Ladder>() != null ||
                                (prefab.GetComponent<SimCellOccupier>() != null && prefab.GetComponent<PlantablePlot>() == null &&
                                 prefab.GetComponent<Storage>() == null)) continue;
                        }
                        var storage = building.GetComponent<Storage>();
                        var room = built == null ? null : game.roomProber.GetRoomOfGameObject(building);
                        int anchor = Grid.PosToCell(building);
                        Grid.CellToXY(anchor, out var bx, out var by);
                        ushort network = game.circuitManager.GetCircuitID(anchor);
                        cells.Add(new
                        {
                            x = bx, y = by, prefab = definition.PrefabID,
                            complete = built != null, room = room?.GetProperName(),
                            operational = built?.GetComponent<Operational>()?.IsOperational,
                            circuitAtAnchor = network == ushort.MaxValue ? (int?)null : network,
                            batteryJoules = built?.GetComponent<Battery>()?.JoulesAvailable,
                            algaeKg = storage?.GetMassAvailable(SimHashes.Algae),
                            toiletUsable = built?.GetComponent<Toilet>()?.IsUsable(),
                            waterKg = storage?.GetMassAvailable(SimHashes.Water),
                            dirtKg = storage?.GetMassAvailable(SimHashes.Dirt)
                        });
                        continue;
                    }
                    cells.Add(new
                    {
                        x = i, y = j, element = Grid.Element[cell].id.ToString(), kg = Grid.Mass[cell],
                        kelvin = Grid.Temperature[cell], solid = Grid.Solid[cell], foundation = Grid.Foundation[cell],
                        digOrdered = HasDigOrder(cell), damage = Grid.Damage[cell],
                        buriedItem = markers.IsEntombedItem(cell),
                        elementStrength = Grid.Element[cell].strength,
                        germs = Grid.DiseaseCount[cell],
                        disease = Grid.DiseaseCount[cell] > 0 ? Db.Get().Diseases[Grid.DiseaseIdx[cell]].Id : null,
                        light = Grid.LightIntensity[cell], decor = Grid.Decor[cell],
                        building = building == null ? null : building.GetComponent<KPrefabID>()?.PrefabTag.Name
                    });
                }
                if (layout != null) return new { seconds = clock.GetTimeAsDouble(), world = cluster.activeWorldId, layout = layout.Encode() };
                if (name == "fluids") return new { seconds = clock.GetTimeAsDouble(), world = cluster.activeWorldId, cells };
                return cells;
            }
            default: throw new ArgumentException("Unsupported live action.");
        }
        return new { paused = speed.IsPaused, speed = speed.GetSpeed() };
    }

    internal static object Frame(int cell, int size)
    {
        if (!Visible(cell)) throw new InvalidOperationException("Camera target is outside the visible world.");
        CameraController.Instance.SnapTo(Grid.CellToPos(cell), size);
        return new { cell, size = CameraController.Instance.OrthographicSize };
    }

    internal static GameObject Place(BuildingDef def, int cell, List<Tag> tags, float? kelvin, int? replaceId = null)
    {
        // Port conflict checks inspect the actual preview transform, not
        // just the cell argument. Keep the shared prefab unmodified.
        var position = Grid.CellToPosCBC(cell, def.SceneLayer);
        var preview = GameUtil.KInstantiate(def.BuildingPreview, position, Grid.SceneLayer.Ore, null, LayerMask.NameToLayer("Place"));
        try
        {
            preview.GetComponent<Rotatable>()?.SetOrientation(Orientation.Neutral);
            preview.SetActive(true);
            preview.transform.SetPosition(position);
            if (replaceId.HasValue)
                return TileReplacement.Order(preview, def, cell, tags, replaceId.Value);
            if (!def.IsValidPlaceLocation(preview, cell, Orientation.Neutral, out string why))
                throw new InvalidOperationException("Invalid build site. " + why);
            var order = kelvin.HasValue
                ? def.Build(cell, Orientation.Neutral, null, tags, kelvin.Value)
                : def.TryPlace(preview, position, Orientation.Neutral, tags);
            if (order == null) throw new InvalidOperationException("Game rejected construction.");
            return order;
        }
        finally { UnityEngine.Object.Destroy(preview); }
    }

    private static bool HasDigOrder(int cell) => Grid.Objects[cell, (int)ObjectLayer.DigPlacer] != null;

    internal static ObjectLayer Layer(JObject args)
    {
        if (args["layer"]?.Type != JTokenType.String || !Enum.TryParse(args.Value<string>("layer"), out ObjectLayer layer) ||
            layer < 0 || layer >= ObjectLayer.NumLayers || layer.ToString() != args.Value<string>("layer"))
            throw new ArgumentException("Specify an exact layer from tooltips_at.");
        return layer;
    }

    private static int Cell(JObject args)
    {
        int cell = Grid.XYToCell(Int(args, "x", 0, Grid.WidthInCells - 1), Int(args, "y", 0, Grid.HeightInCells - 1));
        if (!Visible(cell)) throw new ArgumentException("Choose a visible cell on the active asteroid.");
        return cell;
    }
}

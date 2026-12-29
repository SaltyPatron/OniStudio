using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;
using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;

namespace OniSave.Studio;

public enum BlueprintElementRole
{
    Fixed,
    Metal,
    Insulation,
    Fluid,
    TargetGas,
    TargetLiquid,
    RoomGas,
}

public sealed class BlueprintCell
{
    public int X { get; set; }

    public int Y { get; set; }

    public BlueprintElementRole Role { get; set; } = BlueprintElementRole.Fixed;

    public string Element { get; set; } = "Oxygen";

    public float MassKg { get; set; } = 2f;

    /// <summary>When null or &lt;= 0, uses ElementThermalPhysics.ComputeStableTemperatureK automatically.</summary>
    public float? FixedTempK { get; set; }

    public bool HasBackwall { get; set; }
    public string? BackwallElement { get; set; }
    public float? BackwallMass { get; set; }
    public float? BackwallTemperature { get; set; }
}

public sealed class BlueprintBuilding
{
    public string PrefabId { get; set; } = "";

    public int X { get; set; }

    public int Y { get; set; }

    public int Width { get; set; } = 1;

    public int Height { get; set; } = 1;

    public BlueprintElementRole MaterialRole { get; set; } = BlueprintElementRole.Metal;

    public string FixedMaterial { get; set; } = "Steel";

    public float MassKg { get; set; } = 200f;

    /// <summary>ONI Orientation enum: 0=Neutral, 1=R90, 2=R180, 3=R270, 5=FlipH, 6=FlipV.</summary>
    public int Orientation { get; set; }

    /// <summary>UtilityConnections bitmask for pipes/wires: 1=Left, 2=Right, 4=Up, 8=Down.</summary>
    public int Connections { get; set; }

    /// <summary>Optional sensor threshold (e.g. AtmoSensor grams or ThermoSensor Kelvin).</summary>
    public float? Threshold { get; set; }

    public bool? ActivateAboveThreshold { get; set; }

    /// <summary>Optional valve flow in kg/s (e.g. 0.001 kg/s = 1 g/s for powerless mechanical filters).</summary>
    public float? ValveFlowKgPerSec { get; set; }

    /// <summary>Whether this building occupies a solid SimGrid cell (Tile, InsulationTile).</summary>
    public bool WriteSolidCell { get; set; }
}

public sealed class BlueprintConduitPacket
{
    public int X { get; set; }

    public int Y { get; set; }

    public bool IsLiquid { get; set; }

    public BlueprintElementRole ElementRole { get; set; } = BlueprintElementRole.TargetGas;

    public string FixedElement { get; set; } = "Hydrogen";

    public float MassKg { get; set; } = 0.001f;

    public float? FixedTempK { get; set; }
}

public sealed class ColonyBlueprint
{
    public int SchemaVersion { get; set; } = 1;

    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    public string Category { get; set; } = "Custom";

    public string Description { get; set; } = "";

    public string Notes { get; set; } = "";

    public int Width { get; set; }

    public int Height { get; set; }

    public List<BlueprintCell> Cells { get; set; } = [];

    public List<BlueprintBuilding> Buildings { get; set; } = [];

    public List<BlueprintConduitPacket> ConduitPackets { get; set; } = [];
}

public sealed class BlueprintMaterialProfile
{
    public string Metal { get; set; } = "Steel";

    public string Insulation { get; set; } = "Ceramic";

    public string Fluid { get; set; } = "Petroleum";

    public string TargetGas { get; set; } = "Hydrogen";

    public string TargetLiquid { get; set; } = "Water";

    public string RoomGas { get; set; } = "Oxygen";

    public static BlueprintMaterialProfile EarlyGame() => new()
    {
        Metal = "GoldAmalgam",
        Insulation = "IgneousRock",
        Fluid = "CrudeOil",
        TargetGas = "Hydrogen",
        TargetLiquid = "Water",
        RoomGas = "Oxygen",
    };

    public static BlueprintMaterialProfile MidGame() => new()
    {
        Metal = "Steel",
        Insulation = "Ceramic",
        Fluid = "Petroleum",
        TargetGas = "Hydrogen",
        TargetLiquid = "Water",
        RoomGas = "Oxygen",
    };

    public static BlueprintMaterialProfile Endgame() => new()
    {
        Metal = "TempConductorSolid",
        Insulation = "SuperInsulator",
        Fluid = "SuperCoolant",
        TargetGas = "Hydrogen",
        TargetLiquid = "SuperCoolant",
        RoomGas = "Oxygen",
    };
}

public readonly record struct BlueprintStampResult(
    int CellsWritten,
    int BuildingsPlaced,
    int ConduitPacketsPrimed);

/// <summary>
/// Multi-layer blueprint capture, transform (flip H/V), JSON export/import (<c>.onibp.json</c>),
/// parameterized material/fluid substitution, and schema-safe save stamping.
/// </summary>
public static class BlueprintEngine
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string SerializeJson(ColonyBlueprint bp) =>
        JsonSerializer.Serialize(bp, JsonOptions);

    public static ColonyBlueprint? DeserializeJson(string json) =>
        JsonSerializer.Deserialize<ColonyBlueprint>(json, JsonOptions);

    public static string ResolveElementName(BlueprintElementRole role, string fixedName, BlueprintMaterialProfile profile) => role switch
    {
        BlueprintElementRole.Metal => profile.Metal,
        BlueprintElementRole.Insulation => profile.Insulation,
        BlueprintElementRole.Fluid => profile.Fluid,
        BlueprintElementRole.TargetGas => profile.TargetGas,
        BlueprintElementRole.TargetLiquid => profile.TargetLiquid,
        BlueprintElementRole.RoomGas => profile.RoomGas,
        _ => fixedName,
    };

    public static ColonyBlueprint Transform(ColonyBlueprint src, bool flipX, bool flipY)
    {
        if (!flipX && !flipY) return src;

        static int FlipConnections(int c, bool fx, bool fy)
        {
            int res = c;
            if (fx)
            {
                bool l = (res & 1) != 0;
                bool r = (res & 2) != 0;
                res = (res & ~3) | (l ? 2 : 0) | (r ? 1 : 0);
            }

            if (fy)
            {
                bool u = (res & 4) != 0;
                bool d = (res & 8) != 0;
                res = (res & ~12) | (u ? 8 : 0) | (d ? 4 : 0);
            }

            return res;
        }

        var copy = new ColonyBlueprint
        {
            SchemaVersion = src.SchemaVersion,
            Id = src.Id,
            Name = src.Name,
            Category = src.Category,
            Description = src.Description,
            Notes = src.Notes,
            Width = src.Width,
            Height = src.Height,
        };

        foreach (BlueprintCell c in src.Cells)
        {
            copy.Cells.Add(new BlueprintCell
            {
                X = flipX ? src.Width - 1 - c.X : c.X,
                Y = flipY ? src.Height - 1 - c.Y : c.Y,
                Role = c.Role,
                Element = c.Element,
                MassKg = c.MassKg,
                FixedTempK = c.FixedTempK,
                HasBackwall = c.HasBackwall,
                BackwallElement = c.BackwallElement,
                BackwallMass = c.BackwallMass,
                BackwallTemperature = c.BackwallTemperature,
            });
        }

        foreach (BlueprintBuilding b in src.Buildings)
        {
            int bx = flipX ? Math.Clamp(src.Width - b.Width - b.X, 0, Math.Max(0, src.Width - 1)) : b.X;
            int by = flipY ? Math.Clamp(src.Height - b.Height - b.Y, 0, Math.Max(0, src.Height - 1)) : b.Y;
            int orient = b.Orientation;
            if (flipX) orient = orient switch { 0 => 5, 5 => 0, 6 => 2, 2 => 6, 1 => 3, 3 => 1, _ => orient };
            if (flipY) orient = orient switch { 0 => 6, 6 => 0, 5 => 2, 2 => 5, 1 => 3, 3 => 1, _ => orient };

            copy.Buildings.Add(new BlueprintBuilding
            {
                PrefabId = b.PrefabId,
                X = bx,
                Y = by,
                Width = b.Width,
                Height = b.Height,
                MaterialRole = b.MaterialRole,
                FixedMaterial = b.FixedMaterial,
                MassKg = b.MassKg,
                Orientation = orient,
                Connections = FlipConnections(b.Connections, flipX, flipY),
                Threshold = b.Threshold,
                ActivateAboveThreshold = b.ActivateAboveThreshold,
                ValveFlowKgPerSec = b.ValveFlowKgPerSec,
                WriteSolidCell = b.WriteSolidCell,
            });
        }

        foreach (BlueprintConduitPacket p in src.ConduitPackets)
        {
            copy.ConduitPackets.Add(new BlueprintConduitPacket
            {
                X = flipX ? src.Width - 1 - p.X : p.X,
                Y = flipY ? src.Height - 1 - p.Y : p.Y,
                IsLiquid = p.IsLiquid,
                ElementRole = p.ElementRole,
                FixedElement = p.FixedElement,
                MassKg = p.MassKg,
                FixedTempK = p.FixedTempK,
            });
        }

        return copy;
    }

    public static ColonyBlueprint CaptureFromSave(
        ColonySave save,
        ColonyWorld world,
        SimGrid grid,
        ElementCatalog elements,
        int x0,
        int y0,
        int x1,
        int y1,
        string name)
    {
        int maxX = Math.Max(0, world.Width - 1);
        int maxY = Math.Max(0, world.Height - 1);
        int left = Math.Clamp(Math.Min(x0, x1), 0, maxX);
        int right = Math.Clamp(Math.Max(x0, x1), 0, maxX);
        int bottom = Math.Clamp(Math.Min(y0, y1), 0, maxY);
        int top = Math.Clamp(Math.Max(y0, y1), 0, maxY);
        int width = right - left + 1;
        int height = top - bottom + 1;
        int ox = ColonyWorlds.WorldOriginX(world);
        int oy = ColonyWorlds.WorldOriginY(world);

        var bp = new ColonyBlueprint
        {
            Id = "custom_" + Guid.NewGuid().ToString("N")[..8],
            Name = string.IsNullOrWhiteSpace(name) ? $"Captured {width}×{height}" : name.Trim(),
            Category = "My Saved Blueprints",
            Description = $"Captured from {world.Name} ({width}×{height}).",
            Width = width,
            Height = height,
        };

        for (int ly = 0; ly < height; ly++)
        {
            for (int lx = 0; lx < width; lx++)
            {
                if (!CellEdit.TryRead(grid, world, left + lx, bottom + ly, out CellBrush b)) continue;
                int simIdx = grid.Index(world.SimX + left + lx, world.SimY + bottom + ly);
                bool bw = grid.HasBackwall && grid.Tail(simIdx, 0) != 0;
                bp.Cells.Add(new BlueprintCell
                {
                    X = lx,
                    Y = ly,
                    Role = BlueprintElementRole.Fixed,
                    Element = elements.NameOf(b.Element),
                    MassKg = b.Mass,
                    FixedTempK = b.Temperature > 0.1f ? b.Temperature : null,
                    HasBackwall = bw,
                    BackwallElement = bw ? elements.NameOf(grid.Tail(simIdx, 0)) : null,
                    BackwallMass = bw ? grid.TailSingle(simIdx, 1) : null,
                    BackwallTemperature = bw ? grid.TailSingle(simIdx, 2) : null,
                });
            }
        }

        var catalog = GameCatalog.Load();

        foreach (PrefabGroup group in save.Body.Groups)
        {
            foreach (GameObjectRecord obj in group.Objects)
            {
                if (SaveContext.FindComponent(obj, "BuildingComplete") == null) continue;
                var box = TileBounds.For(catalog, world, group.Name, obj);
                // Include complete footprints only. Clipping a building changes its anchor on paste.
                if (box.Left < left || box.Right > right || box.Bottom < bottom || box.Top > top) continue;

                (int elemHash, float mass, _) = InventoryService.ReadPrimaryElement(obj);
                int orient = (SaveContext.FindComponent(obj, "Rotatable")?.Find("orientation") as KEnum)?.Value ?? 0;
                int conn = (SaveContext.FindComponent(obj, "KAnimGraphTileVisualizer")?.Find("_connections") as KEnum)?.Value ?? 0;
                bool isSolidTile = group.Name is "Tile" or "InsulationTile" or "BunkerTile" or "GlassTile" or "CarpetTile" or "MetalTile" or "PlasticTile";

                var valve = SaveContext.FindComponent(obj, "ValveBase");
                string? sensor = group.Name switch
                {
                    "LogicPressureSensorGas" or "LogicPressureSensorLiquid" or "LogicTemperatureSensor"
                        or "LiquidConduitTemperatureSensor" or "GasConduitTemperatureSensor" => Sensor(group.Name),
                    _ => null
                };
                var settings = sensor == null ? null : SaveContext.FindComponent(obj, sensor);
                bool thermo = sensor == "LogicTemperatureSensor";
                var threshold = settings?.Find(thermo ? "thresholdTemperature" : "threshold") as KReal;
                var direction = settings?.Find(thermo ? "activateOnWarmerThan" : "activateAboveThreshold") as KBool;
                bp.Buildings.Add(new BlueprintBuilding
                {
                    PrefabId = group.Name,
                    X = box.Left - left,
                    Y = box.Bottom - bottom,
                    Width = box.Width,
                    Height = box.Height,
                    MaterialRole = BlueprintElementRole.Fixed,
                    FixedMaterial = elements.NameOf(elemHash),
                    ValveFlowKgPerSec = (float?)(valve?.Find("desiredFlow") as KReal)?.Value,
                    Threshold = (float?)threshold?.Value * (sensor == "LogicPressureSensor" ? 1000f : 1f),
                    ActivateAboveThreshold = direction?.Value,
                    MassKg = Math.Max(1f, mass),
                    Orientation = orient,
                    Connections = conn,
                    WriteSolidCell = isSolidTile,
                });
            }
        }

        return bp;
    }

    public static BlueprintStampResult StampIntoSave(
        ColonySave save,
        ColonyWorld world,
        SimGrid grid,
        ElementCatalog elements,
        ColonyBlueprint blueprint,
        int originLocalX,
        int originLocalY,
        BlueprintMaterialProfile profile,
        bool flipX = false,
        bool flipY = false,
        Action<MapCheckpoint>? remember = null)
    {
        if (blueprint.SchemaVersion != 1 || blueprint.Width <= 0 || blueprint.Height <= 0 ||
            originLocalX < 0 || originLocalY < 0 || originLocalX > world.Width - blueprint.Width ||
            originLocalY > world.Height - blueprint.Height)
            throw new InvalidDataException("The entire blueprint must fit inside this asteroid and use schema 1.");
        void Check(int x, int y, int w = 1, int h = 1)
        {
            if (w <= 0 || h <= 0 || x < 0 || y < 0 || x > blueprint.Width - w || y > blueprint.Height - h)
                throw new InvalidDataException($"Out-of-bounds blueprint part at ({x}, {y}).");
        }
        var required = new HashSet<string> { "KPrefabID", "Tag", "PrimaryElement", "HashedString", "BuildingComplete" };
        foreach (var c in blueprint.Cells)
        {
            Check(c.X, c.Y);
            if (c.HasBackwall && !grid.HasBackwall) throw new InvalidDataException("This world has no backwall layer.");
        }
        foreach (var b in blueprint.Buildings)
        {
            Check(b.X, b.Y, b.Width, b.Height);
            if (b.PrefabId == "LogicPressureSensor")
                throw new InvalidDataException("Choose LogicPressureSensorGas or LogicPressureSensorLiquid for this legacy blueprint.");
            if (string.IsNullOrWhiteSpace(b.PrefabId) || b.Orientation is < 0 or 4 or > 6 || b.Connections is < 0 or > 15)
                throw new InvalidDataException("Invalid building ID, rotation or connections.");
        }
        foreach (var packet in blueprint.ConduitPackets) Check(packet.X, packet.Y);
        var bp = Transform(blueprint, flipX, flipY);
        foreach (var b in bp.Buildings)
        {
            if (b.Orientation != 0) required.Add("Rotatable");
            if (b.Connections != 0) required.Add("KAnimGraphTileVisualizer");
            if (b.ValveFlowKgPerSec.HasValue) required.Add("ValveBase");
            if (b.Threshold.HasValue) required.Add(Sensor(b.PrefabId));
        }
        if (bp.ConduitPackets.Count > 0) required.Add("ConduitFlow+SerializedContents");
        var before = new MapCheckpoint(grid, save);
        try
        {
            InstalledTemplates.Ensure(save.Templates, required);
            var result = StampCore(save, world, grid, elements, bp, originLocalX, originLocalY, profile);
            if (result.BuildingsPlaced != bp.Buildings.Count || result.ConduitPacketsPrimed != bp.ConduitPackets.Count)
                throw new InvalidDataException("Incomplete blueprint placement. Check the conduit schema.");
            remember?.Invoke(before);
            return result;
        }
        catch
        {
            before.Restore();
            throw;
        }
    }

    private static string Sensor(string id) => id switch
    {
        "LogicPressureSensorGas" or "LogicPressureSensorLiquid" => "LogicPressureSensor",
        "LogicTemperatureSensor" => "LogicTemperatureSensor",
        "LiquidConduitTemperatureSensor" or "GasConduitTemperatureSensor" => "ConduitTemperatureSensor",
        _ => throw new InvalidDataException($"Unknown threshold schema for {id}.")
    };

    private static BlueprintStampResult StampCore(ColonySave save, ColonyWorld world, SimGrid grid,
        ElementCatalog elements, ColonyBlueprint bp, int originLocalX, int originLocalY, BlueprintMaterialProfile profile)
    {
        static int Unknown(string id) => throw new InvalidDataException($"Unknown ONI material {id}.");
        int worldOriginX = ColonyWorlds.WorldOriginX(world);
        int worldOriginY = ColonyWorlds.WorldOriginY(world);
        int cellsWritten = 0;
        int buildingsPlaced = 0;
        int packetsPrimed = 0;

        // 1. Write terrain / atmosphere / fluid / vacuum cells
        foreach (BlueprintCell cell in bp.Cells)
        {
            int lx = originLocalX + cell.X;
            int ly = originLocalY + cell.Y;
            if ((uint)lx >= (uint)world.Width || (uint)ly >= (uint)world.Height) continue;

            string elemName = ResolveElementName(cell.Role, cell.Element, profile);
            int hash = elements.TryGet(elemName, out ElementMember em) ? em.Hash : Unknown(elemName);
            bool isVac = elemName.Equals("Vacuum", StringComparison.OrdinalIgnoreCase) || elemName.Equals("Void", StringComparison.OrdinalIgnoreCase);
            float tempK = isVac
                ? 0f
                : cell.FixedTempK is > 0.1f
                    ? cell.FixedTempK.Value
                    : (em != null ? ElementThermalPhysics.ComputeStableTemperatureK(em) : ElementThermalPhysics.RoomTempK);
            float mass = isVac ? 0f : Math.Max(0.001f, cell.MassKg);

            if (CellEdit.Apply(grid, world, lx, ly, new CellBrush(hash, tempK, mass, 0f)))
            {
                cellsWritten++;
                if (cell.HasBackwall && grid.HasBackwall)
                {
                    int simIdx = grid.Index(world.SimX + lx, world.SimY + ly);
                    string wall = cell.BackwallElement ?? profile.Insulation;
                    int bwHash = elements.TryGet(wall, out ElementMember bwEm) ? bwEm.Hash : Unknown(wall);
                    grid.SetBackwall(simIdx, bwHash, cell.BackwallMass ?? 100f,
                        cell.BackwallTemperature ?? ElementThermalPhysics.RoomTempK);
                }
            }
        }

        // 2. Place buildings (Tile, InsulationTile, Electrolyzer, GasPump, Valves, Conduits, Wires, Sensors, etc.)
        foreach (BlueprintBuilding b in bp.Buildings)
        {
            if (string.IsNullOrWhiteSpace(b.PrefabId)) continue;
            int lx = originLocalX + b.X;
            int ly = originLocalY + b.Y;
            if ((uint)lx >= (uint)world.Width || (uint)ly >= (uint)world.Height) continue;

            string matName = ResolveElementName(b.MaterialRole, b.FixedMaterial, profile);
            int matHash = elements.TryGet(matName, out ElementMember matEm) ? matEm.Hash : Unknown(matName);
            float tempK = matEm != null ? ElementThermalPhysics.ComputeStableTemperatureK(matEm) : ElementThermalPhysics.RoomTempK;

            // Blueprint coordinates describe the lower-left footprint, ONI stores the anchor.
            bool turned = b.Orientation is 1 or 3;
            var bounds = TileBounds.Relative(turned ? b.Height : b.Width, turned ? b.Width : b.Height, b.Orientation);
            int anchorX = worldOriginX + lx - bounds.Left;
            int anchorY = worldOriginY + ly - bounds.Bottom;
            float wx = anchorX + 0.5f;
            float wy = anchorY + 0.01f;

            if (b.WriteSolidCell)
            {
                CellEdit.Apply(grid, world, lx, ly, new CellBrush(matHash, tempK, Math.Max(100f, b.MassKg), 0f));
                cellsWritten++;
            }

            GameObjectRecord? obj = CreateBuildingInstance(save, b, matHash, tempK, wx, wy);
            if (obj == null) continue;

            PrefabGroup? group = save.Body.Groups.FirstOrDefault(g => g.Name.Equals(b.PrefabId, StringComparison.Ordinal));
            if (group == null)
            {
                group = new PrefabGroup { Name = b.PrefabId };
                save.Body.Groups.Add(group);
            }

            if (group.Objects.Any(existing => (int)Math.Floor(existing.X) == anchorX
                && (int)Math.Floor(existing.Y) == anchorY))
                throw new InvalidDataException($"{group.Name} already occupies ({lx}, {ly}).");
            group.Objects.Add(obj);
            buildingsPlaced++;
        }

        // 3. Pre-prime conduit packets (e.g. 1 g/s powerless mechanical filter loops or coolant loops)
        int fullWorldWidth = ColonyWorlds.WorldWidth(save);
        if (fullWorldWidth > 0 && bp.ConduitPackets.Count > 0)
        {
            foreach (BlueprintConduitPacket pkt in bp.ConduitPackets)
            {
                int lx = originLocalX + pkt.X;
                int ly = originLocalY + pkt.Y;
                if ((uint)lx >= (uint)world.Width || (uint)ly >= (uint)world.Height) continue;

                string elemName = ResolveElementName(pkt.ElementRole, pkt.FixedElement, profile);
                int elemHash = elements.TryGet(elemName, out ElementMember em) ? em.Hash : Unknown(elemName);
                float tempK = pkt.FixedTempK is > 0.1f
                    ? pkt.FixedTempK.Value
                    : (em != null ? ElementThermalPhysics.ComputeStableTemperatureK(em) : ElementThermalPhysics.RoomTempK);
                int cellIdx = (worldOriginX + lx) + ((worldOriginY + ly) * fullWorldWidth);

                if (InjectConduitPacket(save, pkt.IsLiquid, cellIdx, elemHash, pkt.MassKg, tempK))
                {
                    packetsPrimed++;
                }
            }
        }

        return new BlueprintStampResult(cellsWritten, buildingsPlaced, packetsPrimed);
    }

    private static GameObjectRecord? CreateBuildingInstance(
        ColonySave save,
        BlueprintBuilding spec,
        int materialHash,
        float tempK,
        float worldX,
        float worldY)
    {
        var record = new GameObjectRecord
        {
            X = worldX,
            Y = worldY,
            Z = -20f,
            RotationW = 1f,
            ScaleX = 1f,
            ScaleY = 1f,
            ScaleZ = 1f,
            Flag = 1,
        };

        AddTemplateComponent(save, record, "KPrefabID", obj =>
        {
            if (obj.Find("InstanceID") is KNumber idNum) idNum.Bits = unchecked((uint)SaveContext.AllocateInstanceId(save));
        });
        AddTemplateComponent(save, record, "PrimaryElement");
        AddTemplateComponent(save, record, "BuildingComplete", obj =>
        {
            if (obj.Find("creationTime") is KReal ct) ct.Value = 1f;
        });
        if (spec.Orientation != 0)
        {
            AddTemplateComponent(save, record, "Rotatable");
        }

        if (spec.Connections != 0)
        {
            AddTemplateComponent(save, record, "KAnimGraphTileVisualizer");
        }

        if (spec.ValveFlowKgPerSec.HasValue)
        {
            AddTemplateComponent(save, record, "ValveBase");
        }

        if (spec.Threshold.HasValue) AddTemplateComponent(save, record, Sensor(spec.PrefabId));

        InventoryService.WritePrimaryElement(record, materialHash, Math.Max(1f, spec.MassKg), tempK, clearDisease: true);

        if (SaveContext.FindComponent(record, "Rotatable") is KObj rot && rot.Find("orientation") is KEnum rotEnum)
        {
            rotEnum.Value = spec.Orientation;
        }

        if (spec.Connections != 0 && SaveContext.FindComponent(record, "KAnimGraphTileVisualizer") is KObj vis && vis.Find("_connections") is KEnum connEnum)
        {
            connEnum.Value = spec.Connections;
        }

        if (spec.ValveFlowKgPerSec is float flow && SaveContext.FindComponent(record, "ValveBase") is KObj valve)
        {
            if (valve.Find("currentFlow") is KReal cf) cf.Value = flow;
            if (valve.Find("desiredFlow") is KReal df) df.Value = flow;
        }

        if (spec.Threshold is float thr)
        {
            string sensor = Sensor(spec.PrefabId);
            var component = SaveContext.FindComponent(record, sensor)!;
            bool thermo = sensor == "LogicTemperatureSensor";
            var value = (KReal)component.Find(thermo ? "thresholdTemperature" : "threshold")!;
            value.Value = sensor == "LogicPressureSensor" ? thr / 1000f : thr;
            if (spec.ActivateAboveThreshold is bool above)
                ((KBool)component.Find(thermo ? "activateOnWarmerThan" : "activateAboveThreshold")!).Value = above;
        }

        return record;
    }

    private static void AddTemplateComponent(ColonySave save, GameObjectRecord record, string templateName, Action<KObj>? configure = null)
    {
        var obj = InstalledTemplates.Create(save.Templates, templateName);
        configure?.Invoke(obj);
        record.Components.Add(new ComponentRecord { TypeName = templateName, Body = obj });
    }

    private static bool InjectConduitPacket(ColonySave save, bool isLiquid, int cellIndex, int elementHash, float massKg, float tempK)
    {
        string fieldName = isLiquid ? "liquidConduitFlow" : "gasConduitFlow";
        if (save.Body.GameData.Find(fieldName) is not KObj flow) return false;
        if (!save.Templates.TryGet("ConduitFlow+SerializedContents", out _)) return false;

        // Ensure serializedIdx KPod exists and append cellIndex
        KMember? idxMember = flow.Members.FirstOrDefault(m => m.Name == "serializedIdx");
        KMember? verMember = flow.Members.FirstOrDefault(m => m.Name == "versionedSerializedContents");
        if (idxMember == null || verMember == null) return false;

        var contentNode = new TypeNode { Info = (byte)SerializationKind.UserDefined, Name = "ConduitFlow+SerializedContents" };
        if (!ValueBlank.TryCreate(contentNode, save.Templates, out KValue blankContent) || blankContent is not KObj contentObj)
        {
            return false;
        }

        if (contentObj.Find("element") is KEnum elEnum) elEnum.Value = elementHash;
        if (contentObj.Find("mass") is KReal massReal) massReal.Value = Math.Max(0.0001f, massKg);
        if (contentObj.Find("temperature") is KReal tempReal) tempReal.Value = Math.Clamp(tempK, 1f, 9999f);
        if (contentObj.Find("diseaseHash") is KNumber dh) dh.Bits = 0;
        if (contentObj.Find("diseaseCount") is KNumber dc) dc.Bits = 0;

        // Read existing indices
        var indices = new List<int>();
        if (idxMember.Value is KPod existingPod && existingPod.Count > 0 && existingPod.Raw.Length >= existingPod.Count * 4)
        {
            for (int i = 0; i < existingPod.Count; i++)
            {
                indices.Add(BinaryPrimitives.ReadInt32LittleEndian(existingPod.Raw.AsSpan(i * 4, 4)));
            }
        }

        KSequence seq;
        if (verMember.Value is KSequence existingSeq)
        {
            seq = existingSeq;
        }
        else
        {
            seq = new KSequence { Kind = SerializationKind.Array, ItemType = contentNode };
            verMember.Value = seq;
        }

        if (indices.Count != seq.Items.Count) throw new SaveFormatException("Mismatched conduit indices and contents.");
        // Replace existing packet on the same cell if present, otherwise append
        int existingAt = indices.IndexOf(cellIndex);
        if (existingAt >= 0 && existingAt < seq.Items.Count)
        {
            seq.Items[existingAt] = contentObj;
        }
        else
        {
            indices.Add(cellIndex);
            seq.Items.Add(contentObj);
            var raw = new byte[indices.Count * 4];
            for (int i = 0; i < indices.Count; i++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(i * 4, 4), indices[i]);
            }

            idxMember.Value = new KPod
            {
                Collection = SerializationKind.Array,
                Element = SerializationKind.Int32,
                Count = indices.Count,
                Raw = raw,
            };
        }

        return true;
    }
}

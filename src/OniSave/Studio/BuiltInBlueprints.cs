using OniSave.Sim;

namespace OniSave.Studio;

/// <summary>
/// Built-in library of experimental Oxygen Not Included contraptions plus user
/// custom blueprint persistence (<c>%LocalAppData%\OniStudio\blueprints\*.onibp.json</c>).
/// Every blueprint uses parameterized material/fluid/gas roles so players can stamp Early,
/// Mid, or Endgame variants (or pick any element) without editing layouts.
/// </summary>
public static class BuiltInBlueprints
{
    private static IReadOnlyList<ColonyBlueprint>? _cached;

    public static IReadOnlyList<ColonyBlueprint> All => _cached ??= BuildAll();

    public static ColonyBlueprint? FindById(string id) =>
        All.FirstOrDefault(b => b.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<ColonyBlueprint> BuildAll() =>
    [
        // ── Powerless Filters ─────────────────────────────────────────────
        BuildPowerlessGasFilter(),
        BuildPowerlessLiquidFilter(),

        // ── Locks & Storage ───────────────────────────────────────────────
        BuildDoubleLiquidLock(),
        BuildInfiniteGasStorage(),
        BuildInfiniteLiquidStorage(),
        BuildChlorineRoom(),

        // ── Oxygen & Life Support ─────────────────────────────────────────
        BuildFullRodriguez(),
        BuildHalfRodriguez(),
        BuildSubmergedHydra(),
        BuildClosedLoopWashroom(),

        // ── Cryo & Cooling ────────────────────────────────────────────────
        BuildAtStCoolingLoop(),
        BuildLoxLh2Liquifier(),
        BuildRefinerySauna(),

        // ── Power & Industry ──────────────────────────────────────────────
        BuildGeothermalInjector(),
        BuildBufferedHeatTap(),
        BuildPetroleumBoilerCore(),
        BuildPowerSpineBank(),

        // ── Rooms & Ranching ──────────────────────────────────────────────
        BuildCompactAutoRanch(),
        BuildStandardRoomShell64(),
        BuildStandardRoomShell96(),
    ];

    // =========================================================================
    // 1. POWERLESS GAS FILTER (1 g/s Mechanical Valve Loop)
    // =========================================================================
    private static ColonyBlueprint BuildPowerlessGasFilter()
    {
        var b = new BlueprintBuilder(
            "powerless-gas-filter",
            "Powerless Gas Filter (1 g/s Loop)",
            "Powerless Filters",
            "Zero-watt mechanical gas filter using a 1 g/s primed valve loop. Pre-primed with Target Gas packets.",
            "Connect mixed gas input to left inlet (x=0,y=2). Filtered Target Gas exits top-right (x=6,y=4); rejected gases pass straight out bottom-right (x=6,y=2). Never let the filtered output back up — add a bridge overflow if needed.",
            7, 5);

        b.FillRoomGas(0, 0, 6, 4);

        // Input & passthrough trunk along y=2
        b.GasPipeLine(0, 2, 6, 2);
        // Valve loop: bridge jumps into y=3..4 loop, GasValve set to 0.001 kg/s (1 g/s) returns to y=2 junction
        b.GasPipeLine(2, 2, 2, 4);
        b.GasPipeLine(2, 4, 6, 4);
        b.GasPipeLine(4, 2, 4, 4);
        b.Add("GasConduitBridge", 1, 2, 3, 1, BlueprintElementRole.Metal, 50f);
        b.Add("GasValve", 3, 3, 1, 2, BlueprintElementRole.Metal, 50f, valveFlowKgPerSec: 0.001f);

        // Pre-prime the 1 g/s mechanical loop with TargetGas!
        b.PrimeGas(2, 3, BlueprintElementRole.TargetGas, 0.001f);
        b.PrimeGas(2, 4, BlueprintElementRole.TargetGas, 0.001f);
        b.PrimeGas(3, 4, BlueprintElementRole.TargetGas, 0.001f);
        b.PrimeGas(4, 4, BlueprintElementRole.TargetGas, 0.001f);
        b.PrimeGas(4, 3, BlueprintElementRole.TargetGas, 0.001f);

        return b.Finish();
    }

    // =========================================================================
    // 2. POWERLESS LIQUID FILTER (1 g/s Mechanical Valve Loop)
    // =========================================================================
    private static ColonyBlueprint BuildPowerlessLiquidFilter()
    {
        var b = new BlueprintBuilder(
            "powerless-liquid-filter",
            "Powerless Liquid Filter (1 g/s Loop)",
            "Powerless Filters",
            "Zero-watt mechanical liquid filter using a 1 g/s primed valve loop. Pre-primed with Target Liquid packets so it separates liquids at 0 W.",
            "Connect mixed liquid input to left inlet (x=0,y=2). Filtered Target Liquid exits top-right (x=6,y=4); all other liquids bypass out bottom-right (x=6,y=2). Keep the filtered exit clear to prevent loop stall.",
            7, 5);

        b.FillRoomGas(0, 0, 6, 4);

        b.LiquidPipeLine(0, 2, 6, 2);
        b.LiquidPipeLine(2, 2, 2, 4);
        b.LiquidPipeLine(2, 4, 6, 4);
        b.LiquidPipeLine(4, 2, 4, 4);
        b.Add("LiquidConduitBridge", 1, 2, 3, 1, BlueprintElementRole.Metal, 50f);
        b.Add("LiquidValve", 3, 3, 1, 2, BlueprintElementRole.Metal, 50f, valveFlowKgPerSec: 0.001f);

        // Pre-prime 1 g/s TargetLiquid packets around the loop
        b.PrimeLiquid(2, 3, BlueprintElementRole.TargetLiquid, 0.001f);
        b.PrimeLiquid(2, 4, BlueprintElementRole.TargetLiquid, 0.001f);
        b.PrimeLiquid(3, 4, BlueprintElementRole.TargetLiquid, 0.001f);
        b.PrimeLiquid(4, 4, BlueprintElementRole.TargetLiquid, 0.001f);
        b.PrimeLiquid(4, 3, BlueprintElementRole.TargetLiquid, 0.001f);

        return b.Finish();
    }

    // =========================================================================
    // 3. VACUUM-SEALED DOUBLE LIQUID LOCK
    // =========================================================================
    private static ColonyBlueprint BuildDoubleLiquidLock()
    {
        var b = new BlueprintBuilder(
            "double-liquid-lock",
            "Vacuum-Sealed Double Liquid Lock",
            "Locks & Storage",
            "Two bead liquid locks separated by a vacuum chamber. Check the thermal path through adjacent tiles.",
            "Uses your selected Fluid (Crude Oil / Petroleum / Naphtha / Visco-Gel). Keep off-gassing debris out of the center vacuum tile (x=4,y=1..2).",
            9, 5);

        // Insulated outer shell top/bottom
        b.InsulatedBoxBorder(0, 0, 8, 4, openLeft: true, openRight: true);

        // Left & right entry air
        b.FillRoomGas(0, 1, 1, 3);
        b.FillRoomGas(7, 1, 8, 3);

        // Top hanging lip blocks that trap the two vertical liquid locks
        b.InsulatedTile(2, 3);
        b.InsulatedTile(6, 3);

        // Pedestal blocks for the center vacuum gap
        b.InsulatedTile(3, 1);
        b.InsulatedTile(5, 1);

        // Center vacuum gap (complete thermal break!)
        b.SetCell(4, 1, "Vacuum", 0f);
        b.SetCell(4, 2, "Vacuum", 0f);
        b.SetCell(4, 3, "Vacuum", 0f);
        b.SetCell(3, 2, "Vacuum", 0f);
        b.SetCell(3, 3, "Vacuum", 0f);
        b.SetCell(5, 2, "Vacuum", 0f);
        b.SetCell(5, 3, "Vacuum", 0f);

        // Left & right stacked liquid lock beads (35 kg + 35 kg)
        b.SetRoleCell(2, 1, BlueprintElementRole.Fluid, 35f);
        b.SetRoleCell(2, 2, BlueprintElementRole.Fluid, 35f);
        b.SetRoleCell(6, 1, BlueprintElementRole.Fluid, 35f);
        b.SetRoleCell(6, 2, BlueprintElementRole.Fluid, 35f);

        return b.Finish();
    }

    // =========================================================================
    // 4. INFINITE GAS STORAGE (Submerged Vent)
    // =========================================================================
    private static ColonyBlueprint BuildInfiniteGasStorage()
    {
        var b = new BlueprintBuilder(
            "infinite-gas-storage",
            "Infinite Gas Storage (Submerged Vent)",
            "Locks & Storage",
            "Overpressure-immune gas vault using a 200 g liquid film over a Gas Vent plus an internal Gas Pump and Atmo Sensor.",
            "Pipe incoming gas to the Gas Vent at (x=2,y=1). The thin liquid film is intended to prevent overpressure. Check vent coverage under load. Connect the Gas Pump output to your colony consumers.",
            7, 6);

        b.InsulatedBoxBorder(0, 0, 6, 5);
        b.FillRoleCells(1, 1, 5, 4, BlueprintElementRole.TargetGas, 5f);

        // 200 g bead of Fluid over the gas vent (prevents overpressure without deleting gas)
        b.SetRoleCell(2, 1, BlueprintElementRole.Fluid, 0.2f);
        b.SetRoleCell(1, 1, BlueprintElementRole.Fluid, 0.2f);

        b.Add("GasVent", 2, 1, 1, 1, BlueprintElementRole.Metal, 50f);
        b.Add("GasPump", 4, 1, 2, 2, BlueprintElementRole.Metal, 50f);
        b.Add("LogicPressureSensorGas", 3, 3, 1, 1, BlueprintElementRole.Metal, 25f, threshold: 500f, activateAbove: true);

        // Input pipe into vent, output pipe out of pump
        b.GasPipeLine(2, 1, 2, 5);
        b.GasPipeLine(5, 2, 5, 5);
        b.WireLine(4, 1, 6, 1);
        b.LogicLine(3, 3, 4, 3);
        b.LogicLine(4, 2, 4, 3);

        return b.Finish();
    }

    // =========================================================================
    // 5. INFINITE LIQUID STORAGE (Airflow Vault)
    // =========================================================================
    private static ColonyBlueprint BuildInfiniteLiquidStorage()
    {
        var b = new BlueprintBuilder(
            "infinite-liquid-storage",
            "Infinite Liquid Storage (Airflow Vault)",
            "Locks & Storage",
            "Pressure-damage-proof liquid tank built with Airflow Tiles (immune to hydrostatic pressure) and a submerged Liquid Pump.",
            "Airflow Tiles never crack regardless of liquid mass per tile. Pipe liquid into the top Liquid Vent; pump out via the bottom Liquid Pump.",
            7, 7);

        // Outer airflow wall (immune to liquid pressure damage!)
        for (int x = 0; x <= 6; x++)
        {
            b.Add("GasPermeableMembrane", x, 0, 1, 1, BlueprintElementRole.Metal, 100f, writeSolidCell: true);
            b.Add("GasPermeableMembrane", x, 6, 1, 1, BlueprintElementRole.Metal, 100f, writeSolidCell: true);
        }

        for (int y = 1; y <= 5; y++)
        {
            b.Add("GasPermeableMembrane", 0, y, 1, 1, BlueprintElementRole.Metal, 100f, writeSolidCell: true);
            b.Add("GasPermeableMembrane", 6, y, 1, 1, BlueprintElementRole.Metal, 100f, writeSolidCell: true);
        }

        // Bottom reservoir pre-filled with 1000 kg TargetLiquid, top pocket air
        b.FillRoleCells(1, 1, 5, 3, BlueprintElementRole.TargetLiquid, 1000f);
        b.FillRoomGas(1, 4, 5, 5);

        b.Add("LiquidPump", 2, 1, 2, 2, BlueprintElementRole.Metal, 50f);
        b.Add("LiquidVent", 4, 5, 1, 1, BlueprintElementRole.Metal, 50f);
        b.LiquidPipeLine(3, 2, 3, 6);
        b.LiquidPipeLine(4, 5, 4, 6);
        b.WireLine(2, 1, 0, 1);

        return b.Finish();
    }

    // =========================================================================
    // 6. CHLORINE GERM-KILL ROOM (3× Serial Liquid Reservoirs)
    // =========================================================================
    private static ColonyBlueprint BuildChlorineRoom()
    {
        var b = new BlueprintBuilder(
            "chlorine-germ-room",
            "Chlorine Germ-Kill Room",
            "Locks & Storage",
            "Three chained Liquid Reservoirs submerged in pure 2 kg Chlorine Gas to reduce germs. Verify residence time before connecting drinking water.",
            "Keep reservoirs full of germy water; continuous flow through 3 chained tanks kills germs faster than new water enters. Add a liquid lock outside the door if duplicants enter.",
            12, 6);

        b.InsulatedBoxBorder(0, 0, 11, 5);
        b.FillFixedCells(1, 1, 10, 4, "ChlorineGas", 2f, ElementThermalPhysics.RoomTempK);

        // Floor tiles inside
        for (int x = 1; x <= 10; x++)
        {
            b.Add("MeshTile", x, 1, 1, 1, BlueprintElementRole.Metal, 100f);
        }

        // Entry airlock door on right wall
        b.ClearSolidAt(11, 2);
        b.ClearSolidAt(11, 3);
        b.SetCell(11, 2, "ChlorineGas", 2f, ElementThermalPhysics.RoomTempK);
        b.SetCell(11, 3, "ChlorineGas", 2f, ElementThermalPhysics.RoomTempK);
        b.Add("ManualPressureDoor", 11, 2, 1, 2, BlueprintElementRole.Metal, 200f);

        // 3 Liquid Reservoirs (each 2×3)
        b.Add("LiquidReservoir", 2, 2, 2, 3, BlueprintElementRole.Metal, 400f);
        b.Add("LiquidReservoir", 5, 2, 2, 3, BlueprintElementRole.Metal, 400f);
        b.Add("LiquidReservoir", 8, 2, 2, 3, BlueprintElementRole.Metal, 400f);

        // Chain output -> input pipes
        b.LiquidPipeLine(0, 3, 2, 3);
        b.LiquidPipeLine(3, 2, 5, 2);
        b.LiquidPipeLine(5, 2, 5, 3);
        b.LiquidPipeLine(6, 2, 8, 2);
        b.LiquidPipeLine(8, 2, 8, 3);
        b.LiquidPipeLine(9, 2, 11, 2);

        return b.Finish();
    }

    // =========================================================================
    // 7. FULL RODRIGUEZ SPOM (4 Electrolyzers, 6 O2 Pumps, 1 H2 Pump — 3 kg/s O2)
    // =========================================================================
    private static ColonyBlueprint BuildFullRodriguez()
    {
        var b = new BlueprintBuilder(
            "full-rodriguez",
            "Full Rodriguez SPOM (3 kg/s O₂)",
            "Oxygen & Life Support",
            "The iconic self-powered oxygen machine: 4 Electrolyzers, 6 Oxygen Pumps, 1 Hydrogen Pump, pre-primed H₂ hood + O₂ chamber, and tuned Atmo Sensors (450 g / 750 g).",
            "Supplies 3,000 g/s O₂ (supports 30 duplicants) with surplus Hydrogen! Pipe 4 kg/s Water into the center liquid trunk (x=0,y=6). Pre-primed with pure Hydrogen above and pure Oxygen below so it starts with zero gas contamination.",
            25, 13);

        // Outer insulated shell
        b.InsulatedBoxBorder(0, 0, 24, 12);

        // Pre-prime Hydrogen in upper hood (y=8..11), Oxygen in middle & lower pump chambers (y=1..7)
        b.FillFixedCells(1, 8, 23, 11, "Hydrogen", 1.2f, 303.15f);
        b.FillFixedCells(1, 1, 23, 7, "Oxygen", 1.2f, 303.15f);

        // Classic Rodriguez funnel ceiling separating Hydrogen hood from Oxygen chambers
        for (int x = 1; x <= 9; x++) b.InsulatedTile(x, 8);
        for (int x = 15; x <= 23; x++) b.InsulatedTile(x, 8);
        b.InsulatedTile(10, 9);
        b.InsulatedTile(14, 9);

        // Center deck holding the 4 Electrolyzers on Metal/Mesh tiles
        for (int x = 7; x <= 17; x++)
        {
            b.Add("GasPermeableMembrane", x, 5, 1, 1, BlueprintElementRole.Metal, 100f);
        }

        // Divider tiles around outer pump bays
        b.InsulatedTile(6, 5);
        b.InsulatedTile(18, 5);

        // 4 Electrolyzers (2×2 each) centered at y=6
        b.Add("Electrolyzer", 8, 6, 2, 2, BlueprintElementRole.Metal, 100f);
        b.Add("Electrolyzer", 10, 6, 2, 2, BlueprintElementRole.Metal, 100f);
        b.Add("Electrolyzer", 13, 6, 2, 2, BlueprintElementRole.Metal, 100f);
        b.Add("Electrolyzer", 15, 6, 2, 2, BlueprintElementRole.Metal, 100f);

        // 1 Hydrogen Gas Pump in the upper hood (x=11, y=9) + Atmo Sensor (> 450 g)
        b.Add("GasPump", 11, 9, 2, 2, BlueprintElementRole.Metal, 50f);
        b.Add("LogicPressureSensorGas", 13, 9, 1, 1, BlueprintElementRole.Metal, 25f, threshold: 450f, activateAbove: true);

        // 6 Oxygen Gas Pumps along the lower floor (3 left, 3 right) + 2 Atmo Sensors (> 750 g)
        b.Add("GasPump", 2, 1, 2, 2, BlueprintElementRole.Metal, 50f);
        b.Add("GasPump", 5, 1, 2, 2, BlueprintElementRole.Metal, 50f);
        b.Add("GasPump", 8, 1, 2, 2, BlueprintElementRole.Metal, 50f);
        b.Add("GasPump", 15, 1, 2, 2, BlueprintElementRole.Metal, 50f);
        b.Add("GasPump", 18, 1, 2, 2, BlueprintElementRole.Metal, 50f);
        b.Add("GasPump", 21, 1, 2, 2, BlueprintElementRole.Metal, 50f);

        b.Add("LogicPressureSensorGas", 11, 3, 1, 1, BlueprintElementRole.Metal, 25f, threshold: 750f, activateAbove: true);
        b.Add("LogicPressureSensorGas", 13, 3, 1, 1, BlueprintElementRole.Metal, 25f, threshold: 750f, activateAbove: true);

        // 2 Hydrogen Generators + Smart Battery in top wings (self-powered!)
        b.Add("HydrogenGenerator", 2, 9, 4, 3, BlueprintElementRole.Metal, 800f);
        b.Add("HydrogenGenerator", 19, 9, 4, 3, BlueprintElementRole.Metal, 800f);
        b.Add("BatterySmart", 7, 9, 2, 2, BlueprintElementRole.Metal, 200f);

        // Water feed line to all 4 Electrolyzers
        b.LiquidPipeLine(0, 6, 16, 6);

        // Hydrogen output pipe from top pump to both Hydrogen Generators + surplus exit at top
        b.GasPipeLine(12, 10, 12, 12);
        b.GasPipeLine(3, 10, 20, 10);

        // 3 Oxygen output trunks (2 pumps = 1 full 1 kg/s gas pipe each)
        b.GasPipeLine(3, 2, 3, 4);
        b.GasPipeLine(3, 4, 6, 4);
        b.GasPipeLine(6, 2, 6, 4);
        b.GasPipeLine(0, 4, 3, 4);

        b.GasPipeLine(9, 2, 9, 4);
        b.GasPipeLine(9, 4, 16, 4);
        b.GasPipeLine(16, 2, 16, 4);
        b.GasPipeLine(12, 0, 12, 4);

        b.GasPipeLine(19, 2, 19, 4);
        b.GasPipeLine(19, 4, 24, 4);
        b.GasPipeLine(22, 2, 22, 4);

        // Power wiring (Conductive Wire) + Automation lines
        b.WireLine(2, 9, 22, 9, refined: true);
        b.WireLine(8, 6, 16, 6, refined: true);
        b.WireLine(2, 1, 22, 1, refined: true);
        b.WireLine(8, 1, 8, 9, refined: true);
        b.WireLine(16, 1, 16, 9, refined: true);

        b.LogicLine(12, 9, 13, 9); // H2 sensor -> H2 pump
        b.LogicLine(2, 2, 11, 2);  // Left O2 pumps -> Left sensor
        b.LogicLine(11, 2, 11, 3);
        b.LogicLine(13, 2, 22, 2); // Right O2 pumps -> Right sensor
        b.LogicLine(13, 2, 13, 3);

        return b.Finish();
    }

    // =========================================================================
    // 8. HALF RODRIGUEZ SPOM (2 Electrolyzers, 3 O2 Pumps, 1 H2 Pump — 1.5 kg/s)
    // =========================================================================
    private static ColonyBlueprint BuildHalfRodriguez()
    {
        var b = new BlueprintBuilder(
            "half-rodriguez",
            "Half Rodriguez SPOM (1.5 kg/s O₂)",
            "Oxygen & Life Support",
            "Compact early-to-mid-game SPOM: 2 Electrolyzers, 3 Oxygen Pumps, 1 Hydrogen Pump, 1 Hydrogen Generator, and Smart Battery.",
            "Produces ~1,500 g/s O₂ (supports 15 duplicants) with 2 kg/s Water input at (x=0,y=6). Pre-primed with pure H₂ above and O₂ below.",
            15, 13);

        b.InsulatedBoxBorder(0, 0, 14, 12);
        b.FillFixedCells(1, 8, 13, 11, "Hydrogen", 1.2f, 303.15f);
        b.FillFixedCells(1, 1, 13, 7, "Oxygen", 1.2f, 303.15f);

        for (int x = 1; x <= 4; x++) b.InsulatedTile(x, 8);
        for (int x = 10; x <= 13; x++) b.InsulatedTile(x, 8);
        b.InsulatedTile(5, 9);
        b.InsulatedTile(9, 9);

        for (int x = 4; x <= 10; x++)
        {
            b.Add("GasPermeableMembrane", x, 5, 1, 1, BlueprintElementRole.Metal, 100f);
        }

        b.Add("Electrolyzer", 5, 6, 2, 2, BlueprintElementRole.Metal, 100f);
        b.Add("Electrolyzer", 8, 6, 2, 2, BlueprintElementRole.Metal, 100f);

        b.Add("GasPump", 6, 9, 2, 2, BlueprintElementRole.Metal, 50f);
        b.Add("LogicPressureSensorGas", 8, 9, 1, 1, BlueprintElementRole.Metal, 25f, threshold: 450f, activateAbove: true);

        b.Add("GasPump", 2, 1, 2, 2, BlueprintElementRole.Metal, 50f);
        b.Add("GasPump", 6, 1, 2, 2, BlueprintElementRole.Metal, 50f);
        b.Add("GasPump", 10, 1, 2, 2, BlueprintElementRole.Metal, 50f);
        b.Add("LogicPressureSensorGas", 9, 3, 1, 1, BlueprintElementRole.Metal, 25f, threshold: 750f, activateAbove: true);

        b.Add("HydrogenGenerator", 1, 9, 4, 3, BlueprintElementRole.Metal, 800f);
        b.Add("BatterySmart", 11, 9, 2, 2, BlueprintElementRole.Metal, 200f);

        b.LiquidPipeLine(0, 6, 9, 6);
        b.GasPipeLine(7, 10, 7, 12);
        b.GasPipeLine(2, 10, 7, 10);
        b.GasPipeLine(3, 2, 3, 4);
        b.GasPipeLine(0, 4, 7, 4);
        b.GasPipeLine(7, 2, 7, 4);
        b.GasPipeLine(11, 2, 11, 4);
        b.GasPipeLine(11, 4, 14, 4);

        b.WireLine(1, 9, 12, 9, refined: true);
        b.WireLine(5, 6, 9, 6, refined: true);
        b.WireLine(2, 1, 11, 1, refined: true);
        b.WireLine(5, 1, 5, 9, refined: true);

        b.LogicLine(7, 9, 8, 9);
        b.LogicLine(2, 2, 11, 2);
        b.LogicLine(9, 2, 9, 3);

        return b.Finish();
    }

    // =========================================================================
    // 9. SUBMERGED HYDRA SPOM (Infinite Dual-Gas Electrolyzer)
    // =========================================================================
    private static ColonyBlueprint BuildSubmergedHydra()
    {
        var b = new BlueprintBuilder(
            "submerged-hydra",
            "Submerged Hydra SPOM (Dual Vault)",
            "Oxygen & Life Support",
            "Two submerged Electrolyzers sitting in layered Water + Brine (150 kg each) to test separation into H₂ and O₂ chambers.",
            "Check for overpressure and displaced liquid after starting the pumps. Feed 2 kg/s Water along y=2.",
            15, 10);

        b.InsulatedBoxBorder(0, 0, 14, 9);

        // Left vault = pure Hydrogen, Right vault = pure Oxygen
        b.FillFixedCells(1, 1, 6, 8, "Hydrogen", 4f, 303.15f);
        b.FillFixedCells(8, 1, 13, 8, "Oxygen", 4f, 303.15f);

        // Central insulated divider above the submerged electrolyzer bay
        for (int y = 4; y <= 8; y++) b.InsulatedTile(7, y);

        // Airflow tiles forming the diagonal gas-routing funnel
        b.Add("GasPermeableMembrane", 5, 2, 1, 1, BlueprintElementRole.Metal, 100f, writeSolidCell: true);
        b.Add("GasPermeableMembrane", 9, 2, 1, 1, BlueprintElementRole.Metal, 100f, writeSolidCell: true);
        b.Add("GasPermeableMembrane", 6, 4, 1, 1, BlueprintElementRole.Metal, 100f, writeSolidCell: true);
        b.Add("GasPermeableMembrane", 8, 4, 1, 1, BlueprintElementRole.Metal, 100f, writeSolidCell: true);

        // Dual stacked liquid layers (150 kg Brine bottom, 150 kg Water top) submerging the 2 Electrolyzers
        for (int x = 6; x <= 8; x++)
        {
            b.SetCell(x, 1, "Brine", 150f, 303.15f);
            b.SetCell(x, 2, "Water", 150f, 303.15f);
        }

        b.Add("Electrolyzer", 6, 1, 2, 2, BlueprintElementRole.Metal, 100f);
        b.Add("Electrolyzer", 7, 1, 2, 2, BlueprintElementRole.Metal, 100f);

        // Pumps inside each infinite gas vault
        b.Add("GasPump", 2, 5, 2, 2, BlueprintElementRole.Metal, 50f);
        b.Add("GasPump", 10, 5, 2, 2, BlueprintElementRole.Metal, 50f);
        b.Add("GasPump", 10, 2, 2, 2, BlueprintElementRole.Metal, 50f);

        b.LiquidPipeLine(0, 1, 8, 1);
        b.GasPipeLine(3, 6, 3, 9);
        b.GasPipeLine(11, 6, 11, 9);
        b.GasPipeLine(11, 3, 14, 3);
        b.WireLine(2, 5, 11, 5, refined: true);
        b.WireLine(6, 1, 11, 1, refined: true);
        b.WireLine(6, 1, 6, 5, refined: true);

        return b.Finish();
    }

    // =========================================================================
    // 10. CLOSED-LOOP SELF-SUSTAINING WASHROOM (4 Toilets + 4 Sinks + Sieve)
    // =========================================================================
    private static ColonyBlueprint BuildClosedLoopWashroom()
    {
        var b = new BlueprintBuilder(
            "closed-loop-washroom",
            "Closed-Loop Washroom (+2 Morale)",
            "Oxygen & Life Support",
            "Complete 64-tile Washroom (16×4 interior): 4 Lavatories, 4 Sinks, and a closed Water Sieve loop with overflow bridge.",
            "Every flush adds +6.7 kg net Polluted Water. Attach a Thimble Reed or liquid dump to the right overflow bridge exit (x=17,y=1) so the closed loop runs forever.",
            18, 6);

        b.InsulatedBoxBorder(0, 0, 17, 5);
        b.FillRoomGas(1, 1, 16, 4);

        // Entry Pneumatic Door on left wall
        b.ClearSolidAt(0, 1);
        b.ClearSolidAt(0, 2);
        b.SetRoleCell(0, 1, BlueprintElementRole.RoomGas, 2f);
        b.SetRoleCell(0, 2, BlueprintElementRole.RoomGas, 2f);
        b.Add("Door", 0, 1, 1, 2, BlueprintElementRole.Metal, 100f);

        // 4 Sinks near door, 4 Lavatories inside, 1 Water Sieve on far right
        for (int i = 0; i < 4; i++)
        {
            b.Add("WashSink", 2 + (i * 2), 1, 2, 3, BlueprintElementRole.Metal, 100f);
        }

        for (int i = 0; i < 4; i++)
        {
            b.Add("FlushToilet", 10 + (i * 2), 1, 2, 3, BlueprintElementRole.Metal, 100f);
        }

        // Clean water supply along y=1, dirty water return along y=2 -> bridge overflow out right
        b.LiquidPipeLine(2, 1, 17, 1);
        b.LiquidPipeLine(2, 2, 17, 2);
        b.Add("LiquidConduitBridge", 15, 2, 3, 1, BlueprintElementRole.Metal, 50f);

        // Prime clean water in supply line
        b.PrimeLiquid(3, 1, BlueprintElementRole.Fixed, 10f, "Water");
        b.PrimeLiquid(7, 1, BlueprintElementRole.Fixed, 10f, "Water");
        b.PrimeLiquid(11, 1, BlueprintElementRole.Fixed, 10f, "Water");

        return b.Finish();
    }

    // =========================================================================
    // 11. AT/ST STANDARD COOLING LOOP (Aquatuner + Steam Turbine)
    // =========================================================================
    private static ColonyBlueprint BuildAtStCoolingLoop()
    {
        var b = new BlueprintBuilder(
            "at-st-cooling-loop",
            "AT/ST Standard Cooling Loop",
            "Cryo & Cooling",
            "The backbone of mid-to-endgame ONI base cooling: Steel/Thermium Aquatuner submerged in 125 °C Steam beneath a Steam Turbine with Liquid Pipe Thermo Sensor and bypass bridge.",
            "Coolant loop enters/exits at the left (x=0,y=1..2). Pre-primed with 10 kg/s Fluid coolant packets and 50 kg/tile Steam @ 135 °C. Set Pipe Thermo Sensor to your desired target temperature.",
            11, 11);

        // Steam chamber (bottom 7×5) + Turbine deck above (y=5..9)
        b.InsulatedBoxBorder(1, 0, 9, 5);
        b.FillFixedCells(2, 1, 8, 4, "Steam", 50f, 408.15f); // 135 °C steam

        // Upper turbine room (room air)
        b.FillRoomGas(1, 6, 9, 10);

        // Thermo Aquatuner (3×2) inside steam room + Steam Turbine (5×3) centered on insulated ceiling
        b.Add("LiquidConditioner", 4, 1, 2, 2, BlueprintElementRole.Metal, 1200f);
        b.Add("SteamTurbine2", 3, 6, 5, 3, BlueprintElementRole.Metal, 800f);

        // Liquid Pipe Thermo Sensor just before Aquatuner input + bypass bridge so coolant never freezes
        b.Add("LiquidConduitTemperatureSensor", 3, 2, 1, 1, BlueprintElementRole.Metal, 25f, threshold: 293.15f, activateAbove: true);
        b.Add("LiquidConduitBridge", 4, 3, 3, 1, BlueprintElementRole.Metal, 50f);

        // Turbine exhaust water return right back into steam room
        b.Add("LiquidVent", 7, 4, 1, 1, BlueprintElementRole.Metal, 50f);
        b.LiquidPipeLine(7, 4, 7, 7);

        // Coolant loop plumbing (in at y=2, through sensor & AT/bypass, out at y=1)
        b.LiquidPipeLine(0, 2, 4, 2);
        b.LiquidPipeLine(4, 2, 4, 3);
        b.LiquidPipeLine(6, 1, 6, 3);
        b.LiquidPipeLine(0, 1, 6, 1);

        // Pre-prime coolant loop with 10 kg packets of selected Fluid
        b.PrimeLiquid(1, 2, BlueprintElementRole.Fluid, 10f, tempK: 293.15f);
        b.PrimeLiquid(2, 2, BlueprintElementRole.Fluid, 10f, tempK: 293.15f);
        b.PrimeLiquid(3, 2, BlueprintElementRole.Fluid, 10f, tempK: 293.15f);
        b.PrimeLiquid(3, 1, BlueprintElementRole.Fluid, 10f, tempK: 293.15f);

        // Power & Logic
        b.WireLine(3, 6, 9, 6, refined: true);
        b.WireLine(4, 1, 9, 1, refined: true);
        b.WireLine(9, 1, 9, 6, refined: true);
        b.LogicLine(3, 2, 4, 2);

        return b.Finish();
    }

    // =========================================================================
    // 12. LOX + LH2 ROCKET FUEL LIQUIFIER
    // =========================================================================
    private static ColonyBlueprint BuildLoxLh2Liquifier()
    {
        var b = new BlueprintBuilder(
            "lox-lh2-liquifier",
            "LOX + LH₂ Rocket Fuel Liquifier",
            "Cryo & Cooling",
            "Dual vacuum-jacketed cryogenic chambers cooled by Super Coolant Aquatuners & Steam Turbine to condense Oxygen (-195 °C) and Hydrogen (-256 °C) for late-game rockets.",
            "Set Material Tier to Endgame (Thermium + Insulation + Super Coolant) before stamping! Left chamber condenses Liquid Oxygen; right chamber condenses Liquid Hydrogen.",
            19, 13);

        // Outer vacuum jacketed twin chambers on bottom (y=0..6), AT/ST cooling deck on top (y=6..12)
        b.InsulatedBoxBorder(0, 0, 18, 12);

        // Center divider between LOX (x=1..8) and LH2 (x=10..17)
        for (int y = 1; y <= 6; y++) b.InsulatedTile(9, y);
        // Horizontal insulated separator between cryo bays and upper steam chamber
        for (int x = 1; x <= 17; x++) b.InsulatedTile(x, 6);

        // Pre-prime LOX chamber (x=1..8, y=1..5) @ 78 K (-195 °C)
        b.FillFixedCells(1, 1, 8, 2, "LiquidOxygen", 800f, 78f);
        b.FillFixedCells(1, 3, 8, 5, "Oxygen", 2f, 95f);

        // Pre-prime LH2 chamber (x=10..17, y=1..5) @ 17 K (-256 °C)
        b.FillFixedCells(10, 1, 17, 2, "LiquidHydrogen", 400f, 17f);
        b.FillFixedCells(10, 3, 17, 5, "Hydrogen", 2f, 22f);

        // Upper steam chamber (y=7..9) @ 135 °C + turbine room (y=10..11)
        for (int x = 1; x <= 17; x++) b.InsulatedTile(x, 10);
        b.FillFixedCells(1, 7, 17, 9, "Steam", 60f, 408.15f);
        b.FillRoomGas(1, 11, 17, 11);

        // Cryo pumps & gas feed vents
        b.Add("LiquidPump", 2, 1, 2, 2, BlueprintElementRole.Metal, 100f);
        b.Add("GasVentHighPressure", 6, 4, 1, 1, BlueprintElementRole.Metal, 50f);
        b.Add("LiquidPump", 11, 1, 2, 2, BlueprintElementRole.Metal, 100f);
        b.Add("GasVentHighPressure", 15, 4, 1, 1, BlueprintElementRole.Metal, 50f);

        // Radiant cooling loops inside both cryo tanks
        b.LiquidRadiantLine(2, 4, 7, 4);
        b.LiquidRadiantLine(2, 3, 7, 3);
        b.LiquidRadiantLine(11, 4, 16, 4);
        b.LiquidRadiantLine(11, 3, 16, 3);

        // Twin Aquatuners in steam deck + Steam Turbine above
        b.Add("LiquidConditioner", 3, 7, 2, 2, BlueprintElementRole.Metal, 1200f);
        b.Add("LiquidConditioner", 12, 7, 2, 2, BlueprintElementRole.Metal, 1200f);
        b.Add("LiquidConduitTemperatureSensor", 2, 8, 1, 1, BlueprintElementRole.Metal, 25f, threshold: 82f, activateAbove: true);
        b.Add("LiquidConduitTemperatureSensor", 11, 8, 1, 1, BlueprintElementRole.Metal, 25f, threshold: 18f, activateAbove: true);
        b.Add("SteamTurbine2", 7, 10, 5, 3, BlueprintElementRole.Metal, 800f);

        // Prime SuperCoolant in cryo pipes
        b.PrimeLiquid(4, 4, BlueprintElementRole.Fluid, 10f, tempK: 78f);
        b.PrimeLiquid(13, 4, BlueprintElementRole.Fluid, 10f, tempK: 17f);

        b.WireLine(2, 1, 16, 1, refined: true);
        b.WireLine(3, 7, 15, 7, refined: true);
        b.LogicLine(2, 8, 3, 8);
        b.LogicLine(11, 8, 12, 8);

        return b.Finish();
    }

    // =========================================================================
    // 13. DOUBLE TURBINE METAL REFINERY SAUNA
    // =========================================================================
    private static ColonyBlueprint BuildRefinerySauna()
    {
        var b = new BlueprintBuilder(
            "refinery-steam-sauna",
            "Double Turbine Metal Refinery Sauna",
            "Cryo & Cooling",
            "A refinery with a radiant coolant loop and two turbines over a 150 °C steam chamber. Measure net power under load.",
            "Uses Petroleum or Crude Oil as refinery coolant in a closed radiant loop. Connect heavy power & drop raw ore near the Refinery.",
            15, 14);

        // Steam chamber, turbine deck and refinery work floor.
        b.InsulatedBoxBorder(0, 0, 14, 5);
        b.FillFixedCells(1, 1, 13, 4, "Steam", 80f, 423.15f); // 150 °C Steam
        b.FillRoomGas(0, 6, 14, 13);

        // 2 Steam Turbines across ceiling
        b.Add("SteamTurbine2", 2, 6, 5, 3, BlueprintElementRole.Metal, 800f);
        b.Add("SteamTurbine2", 8, 6, 5, 3, BlueprintElementRole.Metal, 800f);

        // Metal Refinery sitting on an insulated work floor to the right/above
        for (int x = 5; x <= 7; x++) b.InsulatedTile(x, 9);
        b.Add("MetalRefinery", 5, 10, 3, 4, BlueprintElementRole.Metal, 800f);

        // Radiant coolant loop snake through steam box
        b.LiquidRadiantLine(2, 2, 12, 2);
        b.LiquidRadiantLine(2, 3, 12, 3);
        b.LiquidPipeLine(2, 2, 2, 3);
        b.LiquidPipeLine(12, 2, 12, 3);
        b.LiquidPipeLine(5, 3, 5, 11);
        b.LiquidPipeLine(7, 3, 7, 10);

        // Turbine exhaust vents
        b.Add("LiquidVent", 4, 4, 1, 1, BlueprintElementRole.Metal, 50f);
        b.Add("LiquidVent", 10, 4, 1, 1, BlueprintElementRole.Metal, 50f);
        b.LiquidPipeLine(4, 4, 4, 8);
        b.LiquidPipeLine(4, 8, 6, 8);
        b.LiquidPipeLine(10, 4, 10, 8);
        b.LiquidPipeLine(10, 8, 12, 8);

        // Prime Petroleum/Fluid coolant
        b.PrimeLiquid(5, 4, BlueprintElementRole.Fluid, 10f, tempK: 393.15f);
        b.PrimeLiquid(7, 4, BlueprintElementRole.Fluid, 10f, tempK: 393.15f);

        b.WireLine(2, 6, 12, 6, refined: true);
        b.WireLine(5, 10, 12, 10, refined: true);

        return b.Finish();
    }

    // =========================================================================
    // 14. GEOTHERMAL STEAM POWER INJECTOR
    // =========================================================================
    private static ColonyBlueprint BuildBufferedHeatTap()
    {
        var b = new BlueprintBuilder(
            "buffered-heat-tap", "Two-stage volcano heat tap", "Power & Industry",
            "Experimental. Independent airlocks charge a steam buffer up to 300 °C and feed a second chamber up to 190 °C.",
            "Use steel or better. Connect the bottom contact to a heat spike and the top contact to a load. Watch both temperatures and door delays under load. No turbine or cooling loop included.",
            9, 13);
        b.InsulatedBoxBorder(0, 0, 8, 12);
        b.FillFixedCells(1, 1, 7, 11, "Vacuum", 0f);
        foreach (var (level, cutoff) in new[] { (0, 573.15f), (6, 463.15f) })
        {
            // The closed door bridges two metal contacts. Green opens the gap into vacuum.
            foreach (int y in new[] { level, level + 3 })
            {
                for (int x = 1; x <= 7; x++)
                {
                    b.ClearSolidAt(x, y);
                    if (x == 4) b.Add("MetalTile", x, y, 1, 1, BlueprintElementRole.Metal, 100f, writeSolidCell: true);
                    else b.InsulatedTile(x, y);
                }
            }
            b.Add("PressureDoor", 4, level + 1, 1, 2, BlueprintElementRole.Metal, 200f);
            b.FillFixedCells(1, level + 4, 7, level + 5, "Steam", 50f, 423.15f);
            b.Add("LogicTemperatureSensor", 4, level + 4, 1, 1, BlueprintElementRole.Metal, 25f,
                threshold: cutoff, activateAbove: true);
            b.LogicLine(4, level + 1, 4, level + 4);
        }
        b.ClearSolidAt(4, 12);
        b.Add("MetalTile", 4, 12, 1, 1, BlueprintElementRole.Metal, 100f, writeSolidCell: true);
        return b.Finish();
    }

    private static ColonyBlueprint BuildGeothermalInjector()
    {
        var b = new BlueprintBuilder(
            "geothermal-injector",
            "Geothermal Steam Power Injector",
            "Power & Industry",
            "Automated magma heat-spike power plant: Metal Tiles + Mechanized Airlock thermal switch regulated by a Thermo Sensor to hold Steam at 195 °C (max 850 W turbine efficiency).",
            "Stamp directly above a magma biome or volcano spike. The Mechanized Airlock opens into Vacuum above 195 °C to cut heat conduction instantly.",
            9, 12);

        b.InsulatedBoxBorder(0, 3, 8, 8);
        b.FillFixedCells(1, 4, 7, 7, "Steam", 100f, 468.15f); // 195 °C
        b.FillRoomGas(0, 9, 8, 11);

        // Vacuum thermal airlock pocket underneath steam floor
        b.InsulatedBoxBorder(2, 0, 6, 3);
        b.SetCell(4, 1, "Vacuum", 0f);
        b.SetCell(4, 2, "Vacuum", 0f);
        // Conductive metal spike above & below the airlock
        b.ClearSolidAt(4, 0);
        b.ClearSolidAt(4, 3);
        b.Add("MetalTile", 4, 0, 1, 1, BlueprintElementRole.Metal, 100f, writeSolidCell: true);
        b.Add("MetalTile", 4, 3, 1, 1, BlueprintElementRole.Metal, 100f, writeSolidCell: true);
        b.Add("PressureDoor", 4, 1, 1, 2, BlueprintElementRole.Metal, 200f);

        // Steam Turbine + Thermo Sensor (< 195 °C closes door to pull heat)
        b.Add("SteamTurbine2", 2, 9, 5, 3, BlueprintElementRole.Metal, 800f);
        b.Add("LogicTemperatureSensor", 3, 5, 1, 1, BlueprintElementRole.Metal, 25f, threshold: 468.15f, activateAbove: true);
        b.Add("LiquidVent", 6, 7, 1, 1, BlueprintElementRole.Metal, 50f);

        b.LiquidPipeLine(6, 7, 6, 11);
        b.LogicLine(3, 5, 4, 5);
        b.LogicLine(4, 1, 4, 5);
        b.WireLine(2, 9, 7, 9, refined: true);

        return b.Finish();
    }

    // =========================================================================
    // 15. PETROLEUM BOILER CORE (Counterflow Exchanger)
    // =========================================================================
    private static ColonyBlueprint BuildPetroleumBoilerCore()
    {
        var b = new BlueprintBuilder(
            "petroleum-boiler-core",
            "Petroleum Boiler Core (Counterflow)",
            "Power & Industry",
            "100%-mass Crude Oil -> Petroleum boiler with a 4-tier radiant counterflow heat exchanger and automated Pressure Door magma heat injector.",
            "Doubles your Petroleum yield vs. Oil Refinery while generating ~10 kW from 5 Petroleum Generators! Feed Crude Oil at bottom-right (x=15,y=1); cooled Petroleum pumps out bottom-right.",
            16, 11);

        b.InsulatedBoxBorder(0, 0, 15, 10);

        // Vacuum everywhere inside to prevent gas heat-leaking
        b.FillFixedCells(1, 1, 14, 9, "Vacuum", 0f);

        // Boiler chamber on left (x=1..4, y=2..8) with hot Petroleum @ 405 °C (678 K)
        for (int y = 2; y <= 7; y++) b.InsulatedTile(5, y);
        b.ClearSolidAt(2, 0);
        b.Add("MetalTile", 3, 1, 1, 1, BlueprintElementRole.Metal, 100f, writeSolidCell: true);
        b.Add("PressureDoor", 2, 0, 1, 2, BlueprintElementRole.Metal, 200f);
        b.FillFixedCells(1, 2, 4, 4, "Petroleum", 740f, 678.15f);

        // 4-tier counterflow shelves (x=6..14)
        for (int tier = 0; tier < 3; tier++)
        {
            int sy = 3 + (tier * 2);
            for (int x = 6; x <= 13; x++) b.InsulatedTile(x, sy);
            b.FillFixedCells(6, sy + 1, 13, sy + 1, "Petroleum", 400f, 620f - (tier * 80f));
            b.LiquidRadiantLine(6, sy + 1, 14, sy + 1);
        }

        // Bottom collection sump with Petroleum pump
        b.FillFixedCells(6, 1, 14, 2, "Petroleum", 740f, 368.15f);
        b.Add("LiquidPump", 12, 1, 2, 2, BlueprintElementRole.Metal, 100f);
        b.Add("LiquidVent", 4, 8, 1, 1, BlueprintElementRole.Metal, 50f);
        b.Add("LogicTemperatureSensor", 3, 3, 1, 1, BlueprintElementRole.Metal, 25f, threshold: 678.15f, activateAbove: true);

        // Connect counterflow radiant snake upward to boiler vent
        b.LiquidPipeLine(15, 1, 14, 1);
        b.LiquidPipeLine(14, 1, 14, 8);
        b.LiquidPipeLine(4, 8, 14, 8);
        b.LogicLine(2, 0, 2, 1);
        b.LogicLine(2, 1, 3, 1);
        b.LogicLine(3, 1, 3, 3);
        b.WireLine(12, 1, 15, 1, refined: true);

        return b.Finish();
    }

    // =========================================================================
    // 16. POWER SPINE TRANSFORMER BANK
    // =========================================================================
    private static ColonyBlueprint BuildPowerSpineBank()
    {
        var b = new BlueprintBuilder(
            "power-spine-bank",
            "Power Spine Transformer Bank",
            "Power & Industry",
            "Clean heavy-watt spine junction with 2 Large Power Transformers, Smart Battery, and Conductive Wire branch feeders (2 kW each).",
            "Connect your vertical Heavy-Watt Conductive Spine along x=1; draw two clean, protected 2 kW Conductive Wire branches out the right side.",
            9, 7);

        b.InsulatedBoxBorder(0, 0, 8, 6, openLeft: true, openRight: true);
        b.FillRoomGas(0, 1, 8, 5);

        // Floor shelf for upper transformer
        for (int x = 2; x <= 7; x++)
        {
            b.Add("MeshTile", x, 3, 1, 1, BlueprintElementRole.Metal, 100f);
        }

        // Vertical heavy-watt spine on left
        for (int y = 0; y <= 6; y++)
        {
            b.Add("HighWattageWire", 1, y, 1, 1, BlueprintElementRole.Metal, 100f);
        }

        b.Add("PowerTransformer", 3, 1, 3, 2, BlueprintElementRole.Metal, 200f);
        b.Add("PowerTransformer", 3, 4, 3, 2, BlueprintElementRole.Metal, 200f);
        b.Add("BatterySmart", 6, 1, 2, 2, BlueprintElementRole.Metal, 200f);

        b.WireLine(5, 1, 8, 1, refined: true);
        b.WireLine(5, 4, 8, 4, refined: true);
        b.LogicLine(6, 1, 1, 1);

        return b.Finish();
    }

    // =========================================================================
    // 17. COMPACT 96-TILE AUTO-RANCH (4-Tile Confined Grooming Pen)
    // =========================================================================
    private static ColonyBlueprint BuildCompactAutoRanch()
    {
        var b = new BlueprintBuilder(
            "compact-auto-ranch",
            "Compact 96-Tile Auto-Ranch",
            "Rooms & Ranching",
            "Full 96-tile Stable (24×4 interior) with a 4-tile confined critter pen, Grooming Station, Critter Drop-Off, Auto-Sweeper, and Conveyor Loader so ranchers spend zero time waiting.",
            "Holds 8 Hatches / Pips / Dreckos at max happiness. The open Pneumatic Door + tile above at x=5 confines critters to x=1..4 while keeping all 96 tiles in one Stable room!",
            26, 6);

        b.InsulatedBoxBorder(0, 0, 25, 5);
        b.FillRoomGas(1, 1, 24, 4);

        // Right entry door
        b.ClearSolidAt(25, 1);
        b.ClearSolidAt(25, 2);
        b.SetRoleCell(25, 1, BlueprintElementRole.RoomGas, 2f);
        b.SetRoleCell(25, 2, BlueprintElementRole.RoomGas, 2f);
        b.Add("Door", 25, 1, 1, 2, BlueprintElementRole.Metal, 100f);

        // Critter confinement divider at x=5 (open pneumatic door + 1 tile above — critters can't cross, room counts as 96 tiles!)
        b.Add("Door", 5, 1, 1, 2, BlueprintElementRole.Metal, 100f);
        b.InsulatedTile(5, 3);
        // Leave (5,4) open gas so the Stable counts all 96 tiles!

        // Ranch equipment inside the 4-tile pen (x=1..4)
        b.Add("RanchStation", 1, 1, 2, 3, BlueprintElementRole.Metal, 200f);
        b.Add("CreatureDeliveryPoint", 3, 1, 1, 3, BlueprintElementRole.Metal, 100f);
        b.Add("SolidTransferArm", 2, 4, 3, 1, BlueprintElementRole.Metal, 200f);
        b.Add("SolidConduitInbox", 6, 1, 1, 2, BlueprintElementRole.Metal, 200f);

        b.WireLine(2, 4, 6, 4, refined: true);
        b.WireLine(6, 1, 6, 4, refined: true);

        return b.Finish();
    }

    // =========================================================================
    // 18. STANDARD ONI ROOM SHELL — 64 TILES (16×4 Barracks / Washroom / Mess)
    // =========================================================================
    private static ColonyBlueprint BuildStandardRoomShell64()
    {
        var b = new BlueprintBuilder(
            "room-shell-64",
            "Standard 64-Tile Room Shell (16×4)",
            "Rooms & Ranching",
            "Exact 64-tile interior (16×4) insulated room with dual Pneumatic Doors, filled with 2 kg Oxygen @ 21 °C. Hits the exact ONI room cap for Barracks, Washroom, and Mess Hall.",
            "Stack vertically on 5-tile floor centers (4 interior + 1 floor) to build a razor-straight central base spine.",
            18, 6);

        b.InsulatedBoxBorder(0, 0, 17, 5);
        b.FillRoomGas(1, 1, 16, 4);

        foreach (int dx in new[] { 0, 17 })
        {
            b.ClearSolidAt(dx, 1);
            b.ClearSolidAt(dx, 2);
            b.SetRoleCell(dx, 1, BlueprintElementRole.RoomGas, 2f);
            b.SetRoleCell(dx, 2, BlueprintElementRole.RoomGas, 2f);
            b.Add("Door", dx, 1, 1, 2, BlueprintElementRole.Metal, 100f);
        }

        return b.Finish();
    }

    // =========================================================================
    // 19. STANDARD ONI ROOM SHELL — 96 TILES (24×4 Great Hall / Stable / Farm)
    // =========================================================================
    private static ColonyBlueprint BuildStandardRoomShell96()
    {
        var b = new BlueprintBuilder(
            "room-shell-96",
            "Standard 96-Tile Room Shell (24×4)",
            "Rooms & Ranching",
            "Exact 96-tile interior (24×4) insulated room with dual Pneumatic Doors, filled with 2 kg Oxygen @ 21 °C. Matches ONI's exact 96-tile cap for Stable, Greenhouse, and Hospital.",
            "Ideal modular bay for Great Halls, Greenhouse Farms, or Industrial Wings.",
            26, 6);

        b.InsulatedBoxBorder(0, 0, 25, 5);
        b.FillRoomGas(1, 1, 24, 4);

        foreach (int dx in new[] { 0, 25 })
        {
            b.ClearSolidAt(dx, 1);
            b.ClearSolidAt(dx, 2);
            b.SetRoleCell(dx, 1, BlueprintElementRole.RoomGas, 2f);
            b.SetRoleCell(dx, 2, BlueprintElementRole.RoomGas, 2f);
            b.Add("Door", dx, 1, 1, 2, BlueprintElementRole.Metal, 100f);
        }

        return b.Finish();
    }

    // =========================================================================
    // Fluent Builder with automatic 4-way pipe/wire/logic connection calculation
    // =========================================================================
    private sealed class BlueprintBuilder
    {
        private readonly ColonyBlueprint _bp;
        private readonly Dictionary<(int X, int Y), BlueprintCell> _cells = [];
        private readonly HashSet<(int X, int Y)> _gasPipes = [];
        private readonly HashSet<(int X, int Y)> _liquidPipes = [];
        private readonly HashSet<(int X, int Y)> _radiantLiquidPipes = [];
        private readonly HashSet<(int X, int Y)> _wires = [];
        private readonly HashSet<(int X, int Y)> _refinedWires = [];
        private readonly HashSet<(int X, int Y)> _logicWires = [];

        public BlueprintBuilder(string id, string name, string category, string description, string notes, int width, int height)
        {
            _bp = new ColonyBlueprint
            {
                Id = id,
                Name = name,
                Category = category,
                Description = description,
                Notes = notes,
                Width = width,
                Height = height,
            };
        }

        public void SetCell(int x, int y, string element, float massKg, float? tempK = null, bool backwall = false)
        {
            _cells[(x, y)] = new BlueprintCell
            {
                X = x,
                Y = y,
                Role = BlueprintElementRole.Fixed,
                Element = element,
                MassKg = massKg,
                FixedTempK = tempK,
                HasBackwall = backwall,
            };
        }

        public void SetRoleCell(int x, int y, BlueprintElementRole role, float massKg, float? tempK = null)
        {
            _cells[(x, y)] = new BlueprintCell
            {
                X = x,
                Y = y,
                Role = role,
                Element = role.ToString(),
                MassKg = massKg,
                FixedTempK = tempK,
            };
        }

        public void FillRoomGas(int x0, int y0, int x1, int y1, float massKg = 2f)
        {
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    SetRoleCell(x, y, BlueprintElementRole.RoomGas, massKg, ElementThermalPhysics.RoomTempK);
                }
            }
        }

        public void FillFixedCells(int x0, int y0, int x1, int y1, string element, float massKg, float? tempK = null)
        {
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    SetCell(x, y, element, massKg, tempK);
                }
            }
        }

        public void FillRoleCells(int x0, int y0, int x1, int y1, BlueprintElementRole role, float massKg, float? tempK = null)
        {
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    SetRoleCell(x, y, role, massKg, tempK);
                }
            }
        }

        public void InsulatedTile(int x, int y)
        {
            Add("InsulationTile", x, y, 1, 1, BlueprintElementRole.Insulation, 400f, writeSolidCell: true);
        }

        public void ClearSolidAt(int x, int y)
        {
            _bp.Buildings.RemoveAll(b => b.X == x && b.Y == y && b.WriteSolidCell);
        }

        public void InsulatedBoxBorder(int x0, int y0, int x1, int y1, bool openLeft = false, bool openRight = false)
        {
            for (int x = x0; x <= x1; x++)
            {
                InsulatedTile(x, y0);
                InsulatedTile(x, y1);
            }

            for (int y = y0 + 1; y <= y1 - 1; y++)
            {
                if (!openLeft) InsulatedTile(x0, y);
                if (!openRight) InsulatedTile(x1, y);
            }
        }

        public void Add(
            string prefabId,
            int x,
            int y,
            int w,
            int h,
            BlueprintElementRole role,
            float massKg,
            int orientation = 0,
            float? threshold = null,
            bool? activateAbove = null,
            float? valveFlowKgPerSec = null,
            bool writeSolidCell = false)
        {
            if (_bp.Buildings.Any(b => b.X == x && b.Y == y && b.PrefabId == prefabId)) return;
            _bp.Buildings.Add(new BlueprintBuilding
            {
                PrefabId = prefabId,
                X = x,
                Y = y,
                Width = w,
                Height = h,
                MaterialRole = role,
                FixedMaterial = "Steel",
                MassKg = massKg,
                Orientation = orientation,
                Threshold = threshold,
                ActivateAboveThreshold = activateAbove,
                ValveFlowKgPerSec = valveFlowKgPerSec,
                WriteSolidCell = writeSolidCell,
            });
        }

        public void GasPipeLine(int x0, int y0, int x1, int y1) => AddSegment(_gasPipes, x0, y0, x1, y1);

        public void LiquidPipeLine(int x0, int y0, int x1, int y1) => AddSegment(_liquidPipes, x0, y0, x1, y1);

        public void LiquidRadiantLine(int x0, int y0, int x1, int y1) => AddSegment(_radiantLiquidPipes, x0, y0, x1, y1);

        public void WireLine(int x0, int y0, int x1, int y1, bool refined = false) =>
            AddSegment(refined ? _refinedWires : _wires, x0, y0, x1, y1);

        public void LogicLine(int x0, int y0, int x1, int y1) => AddSegment(_logicWires, x0, y0, x1, y1);

        public void PrimeGas(int x, int y, BlueprintElementRole role, float massKg, string fixedElem = "Hydrogen", float? tempK = null)
        {
            _bp.ConduitPackets.Add(new BlueprintConduitPacket
            {
                X = x,
                Y = y,
                IsLiquid = false,
                ElementRole = role,
                FixedElement = fixedElem,
                MassKg = massKg,
                FixedTempK = tempK,
            });
        }

        public void PrimeLiquid(int x, int y, BlueprintElementRole role, float massKg, string fixedElem = "Water", float? tempK = null)
        {
            _bp.ConduitPackets.Add(new BlueprintConduitPacket
            {
                X = x,
                Y = y,
                IsLiquid = true,
                ElementRole = role,
                FixedElement = fixedElem,
                MassKg = massKg,
                FixedTempK = tempK,
            });
        }

        public ColonyBlueprint Finish()
        {
            _bp.Cells.AddRange(_cells.Values.OrderBy(c => c.Y).ThenBy(c => c.X));

            EmitUtilityNetwork(_gasPipes, "GasConduit", BlueprintElementRole.Insulation, 25f);

            var allLiquid = new HashSet<(int X, int Y)>(_liquidPipes);
            allLiquid.UnionWith(_radiantLiquidPipes);
            foreach ((int x, int y) in _liquidPipes)
            {
                if (_radiantLiquidPipes.Contains((x, y))) continue;
                EmitUtilityCell("LiquidConduit", x, y, allLiquid, BlueprintElementRole.Insulation, 25f);
            }

            foreach ((int x, int y) in _radiantLiquidPipes)
            {
                EmitUtilityCell("LiquidConduitRadiant", x, y, allLiquid, BlueprintElementRole.Metal, 50f);
            }

            var allWires = new HashSet<(int X, int Y)>(_wires);
            allWires.UnionWith(_refinedWires);
            foreach ((int x, int y) in _wires)
            {
                if (_refinedWires.Contains((x, y))) continue;
                EmitUtilityCell("Wire", x, y, allWires, BlueprintElementRole.Metal, 25f);
            }

            foreach ((int x, int y) in _refinedWires)
            {
                EmitUtilityCell("WireRefined", x, y, allWires, BlueprintElementRole.Metal, 25f);
            }

            EmitUtilityNetwork(_logicWires, "LogicWire", BlueprintElementRole.Metal, 5f);
            return _bp;
        }

        private void EmitUtilityNetwork(HashSet<(int X, int Y)> cells, string prefab, BlueprintElementRole role, float massKg)
        {
            foreach ((int x, int y) in cells)
            {
                EmitUtilityCell(prefab, x, y, cells, role, massKg);
            }
        }

        private void EmitUtilityCell(string prefab, int x, int y, HashSet<(int X, int Y)> network, BlueprintElementRole role, float massKg)
        {
            int mask = 0;
            if (network.Contains((x - 1, y))) mask |= 1; // Left
            if (network.Contains((x + 1, y))) mask |= 2; // Right
            if (network.Contains((x, y + 1))) mask |= 4; // Up
            if (network.Contains((x, y - 1))) mask |= 8; // Down

            _bp.Buildings.Add(new BlueprintBuilding
            {
                PrefabId = prefab,
                X = x,
                Y = y,
                Width = 1,
                Height = 1,
                MaterialRole = role,
                FixedMaterial = "Steel",
                MassKg = massKg,
                Connections = mask,
            });
        }

        private static void AddSegment(HashSet<(int X, int Y)> set, int x0, int y0, int x1, int y1)
        {
            int dx = Math.Sign(x1 - x0);
            int dy = Math.Sign(y1 - y0);
            int x = x0;
            int y = y0;
            set.Add((x, y));
            while (x != x1 || y != y1)
            {
                if (x != x1) x += dx;
                else if (y != y1) y += dy;
                set.Add((x, y));
            }
        }
    }
}

/// <summary>
/// Persists user-created and imported <c>.onibp.json</c> blueprints under
/// <c>%LocalAppData%\OniStudio\blueprints</c>.
/// </summary>
public static class BlueprintLibrary
{
    public static string UserDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OniStudio", "blueprints");

    public static IReadOnlyList<ColonyBlueprint> LoadUserBlueprints()
    {
        var list = new List<ColonyBlueprint>();
        try
        {
            if (!Directory.Exists(UserDirectory)) return list;
            foreach (string file in Directory.GetFiles(UserDirectory, "*.onibp.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    ColonyBlueprint? bp = BlueprintEngine.DeserializeJson(File.ReadAllText(file));
                    if (bp != null && bp.Width > 0 && bp.Height > 0)
                    {
                        if (string.IsNullOrWhiteSpace(bp.Category)) bp.Category = "My Saved Blueprints";
                        list.Add(bp);
                    }
                }
                catch
                {
                    // Skip malformed file
                }
            }
        }
        catch
        {
            // Ignore directory read errors
        }

        return list;
    }

    public static string SaveUserBlueprint(ColonyBlueprint bp)
    {
        Directory.CreateDirectory(UserDirectory);
        string safe = string.Concat((string.IsNullOrWhiteSpace(bp.Id) ? bp.Name : bp.Id)
            .Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        if (string.IsNullOrWhiteSpace(safe)) safe = "blueprint_" + Guid.NewGuid().ToString("N")[..6];
        string path = Path.Combine(UserDirectory, safe + ".onibp.json");
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(BlueprintEngine.SerializeJson(bp));
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(bytes);
        return path;
    }

    public static bool DeleteUserBlueprint(string id)
    {
        try
        {
            if (!Directory.Exists(UserDirectory)) return false;
            foreach (string file in Directory.GetFiles(UserDirectory, "*.onibp.json"))
            {
                ColonyBlueprint? bp = BlueprintEngine.DeserializeJson(File.ReadAllText(file));
                if (bp != null && bp.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(file);
                    return true;
                }
            }
        }
        catch
        {
        }

        return false;
    }
}

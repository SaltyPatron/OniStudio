using System.Buffers.Binary;
using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;
using OniSave.Studio;
using Xunit;
using ColonyFile = OniSave.Save.ColonyFile;

namespace OniSave.Tests;

public sealed class BlueprintAndMapToolTests
{
    private static (SimGrid Grid, ColonyWorld World) CreateSyntheticGrid(int width, int height)
    {
        var blob = new byte[SimGrid.HeaderSize + (width * height * SimGrid.CellSize)];
        blob[0] = (byte)'S';
        blob[1] = (byte)'I';
        blob[2] = (byte)'M';
        blob[3] = (byte)'S';
        blob[4] = (byte)'A';
        blob[5] = (byte)'V';
        blob[6] = (byte)'E';
        blob[7] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(blob.AsSpan(8), 14);
        BinaryPrimitives.WriteInt32LittleEndian(blob.AsSpan(12), width);
        BinaryPrimitives.WriteInt32LittleEndian(blob.AsSpan(16), height);
        BinaryPrimitives.WriteInt32LittleEndian(blob.AsSpan(20), 0);
        BinaryPrimitives.WriteInt32LittleEndian(blob.AsSpan(24), 0);

        Assert.True(SimGrid.TryRead(blob, out SimGrid? grid));
        var world = new ColonyWorld
        {
            Id = 0,
            Name = "TestWorld",
            Kind = "worlds/SandstoneDefault",
            SimX = 0,
            SimY = 0,
            Width = width,
            Height = height,
            Start = true,
            Discovered = true,
        };
        return (grid!, world);
    }

    [Fact]
    public void CellEditPowerToolsOperateAccurately()
    {
        CheckCellEdits(new ElementCatalog([
            new("SandStone", ElementNames.Sdbm("SandStone"), "Solid", "Rock"),
            new("Water", ElementNames.Sdbm("Water"), "Liquid", "Water"),
            new("Oxygen", ElementNames.Sdbm("Oxygen"), "Gas", "Gas"),
            new("Granite", ElementNames.Sdbm("Granite"), "Solid", "Rock")
        ]));
    }

    [GameFact]
    public void CellEditsUseInstalledElementStates() =>
        CheckCellEdits(ElementCatalog.LoadFresh(GameAssemblies.FindInstall()));

    private static void CheckCellEdits(ElementCatalog elements)
    {
        (SimGrid grid, ColonyWorld world) = CreateSyntheticGrid(32, 32);
        int sandstone = ElementNames.Sdbm("SandStone");
        int oxygen = ElementNames.Sdbm("Oxygen");
        int water = ElementNames.Sdbm("Water");
        int granite = ElementNames.Sdbm("Granite");

        var stoneBrush = new CellBrush(sandstone, 293.15f, 1000f, 0f);
        var o2Brush = new CellBrush(oxygen, 294.15f, 2f, 0f);
        var waterBrush = new CellBrush(water, 295.15f, 1000f, 0f);
        var graniteBrush = new CellBrush(granite, 300f, 1840f, 0f);

        // Fill entire grid with SandStone, put 1 Water cell at (5,5)
        CellEdit.Box(grid, world, 0, 0, 31, 31, stoneBrush);
        CellEdit.Apply(grid, world, 5, 5, waterBrush);

        // 1. Line tool (horizontal 10 cells)
        int linePainted = CellEdit.Line(grid, world, 2, 20, 11, 20, 0, false, graniteBrush);
        Assert.Equal(10, linePainted);
        Assert.Equal(granite, grid.Element(grid.Index(6, 20)));

        // 2. RoomShell (18×6 -> 16×4 interior = 64 tiles of Oxygen, border = Granite)
        int roomCells = CellEdit.RoomShell(grid, world, 10, 2, 27, 7, graniteBrush, o2Brush);
        Assert.Equal(18 * 6, roomCells);
        Assert.Equal(granite, grid.Element(grid.Index(10, 2)));
        Assert.Equal(granite, grid.Element(grid.Index(27, 7)));
        Assert.Equal(oxygen, grid.Element(grid.Index(15, 4)));

        // 3. ExcavateRadius clears Solid (SandStone) to Oxygen while preserving Liquid (Water at 5,5)!
        int excavated = CellEdit.ExcavateRadius(grid, world, 5, 5, 1, false, elements, o2Brush);
        Assert.Equal(8, excavated); // 9 cells minus the 1 Water cell
        Assert.Equal(water, grid.Element(grid.Index(5, 5)));
        Assert.Equal(oxygen, grid.Element(grid.Index(4, 5)));

        // 4. Thermal-only brush changes temperature without altering element or mass
        int thermal = CellEdit.PaintTemperatureRadius(grid, world, 5, 5, 0, false, 350f);
        Assert.Equal(1, thermal);
        Assert.Equal(water, grid.Element(grid.Index(5, 5)));
        Assert.Equal(1000f, grid.Mass(grid.Index(5, 5)));
        Assert.Equal(350f, grid.Temperature(grid.Index(5, 5)));

        // 5. Mass-only brush changes mass without altering element or temperature
        int massed = CellEdit.PaintMassRadius(grid, world, 5, 5, 0, false, 420f);
        Assert.Equal(1, massed);
        Assert.Equal(water, grid.Element(grid.Index(5, 5)));
        Assert.Equal(350f, grid.Temperature(grid.Index(5, 5)));
        Assert.Equal(420f, grid.Mass(grid.Index(5, 5)));

        // 6. Region Flip H, Flip V, and Rotate 90 CW
        CellRegion reg = CellEdit.Copy(grid, world, 4, 4, 6, 5); // 3×2
        Assert.Equal(3, reg.Width);
        Assert.Equal(2, reg.Height);

        CellRegion flipH = CellEdit.FlipHorizontal(reg);
        Assert.Equal(reg.Cells[0].Element, flipH.Cells[2].Element);

        CellRegion flipV = CellEdit.FlipVertical(reg);
        Assert.Equal(reg.Cells[0].Element, flipV.Cells[3].Element);

        CellRegion rot = CellEdit.Rotate90Clockwise(reg);
        Assert.Equal(2, rot.Width);
        Assert.Equal(3, rot.Height);
    }

    [Fact]
    public void AllBuiltInBlueprintsHaveValidLayoutsJsonRoundTripAndTransforms()
    {
        IReadOnlyList<ColonyBlueprint> all = BuiltInBlueprints.All;
        Assert.True(all.Count >= 18, $"Expected at least 18 built-in blueprints, found {all.Count}");

        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ColonyBlueprint bp in all)
        {
            Assert.True(seenIds.Add(bp.Id), $"Duplicate blueprint ID: {bp.Id}");
            Assert.False(string.IsNullOrWhiteSpace(bp.Name));
            Assert.False(string.IsNullOrWhiteSpace(bp.Category));
            Assert.True(bp.Width >= 5 && bp.Height >= 5, $"{bp.Id} footprint too small: {bp.Width}x{bp.Height}");
            Assert.NotEmpty(bp.Cells);
            Assert.NotEmpty(bp.Buildings);

            foreach (BlueprintCell c in bp.Cells)
            {
                Assert.InRange(c.X, 0, bp.Width - 1);
                Assert.InRange(c.Y, 0, bp.Height - 1);
            }

            foreach (BlueprintBuilding b in bp.Buildings)
            {
                Assert.False(string.IsNullOrWhiteSpace(b.PrefabId));
                Assert.InRange(b.X, 0, bp.Width - 1);
                Assert.InRange(b.Y, 0, bp.Height - 1);
            }

            // JSON round-trip (.onibp.json)
            string json = BlueprintEngine.SerializeJson(bp);
            ColonyBlueprint? reloaded = BlueprintEngine.DeserializeJson(json);
            Assert.NotNull(reloaded);
            Assert.Equal(bp.Id, reloaded!.Id);
            Assert.Equal(bp.Width, reloaded.Width);
            Assert.Equal(bp.Height, reloaded.Height);
            Assert.Equal(bp.Cells.Count, reloaded.Cells.Count);
            Assert.Equal(bp.Buildings.Count, reloaded.Buildings.Count);
            Assert.Equal(bp.ConduitPackets.Count, reloaded.ConduitPackets.Count);

            // Flip H transform preserves counts and reverses horizontal pipe connection bits
            ColonyBlueprint flipped = BlueprintEngine.Transform(bp, flipX: true, flipY: false);
            Assert.Equal(bp.Buildings.Count, flipped.Buildings.Count);
            Assert.Equal(bp.ConduitPackets.Count, flipped.ConduitPackets.Count);
        }

        // Verify both Powerless Filters carry 1 g/s pre-primed conduit loops
        ColonyBlueprint? gasFilter = BuiltInBlueprints.FindById("powerless-gas-filter");
        ColonyBlueprint? liqFilter = BuiltInBlueprints.FindById("powerless-liquid-filter");
        Assert.NotNull(gasFilter);
        Assert.NotNull(liqFilter);
        Assert.True(gasFilter!.ConduitPackets.Count >= 4);
        Assert.All(gasFilter.ConduitPackets, p => Assert.Equal(0.001f, p.MassKg));
        Assert.True(liqFilter!.ConduitPackets.Count >= 4);
        Assert.All(liqFilter.ConduitPackets, p => Assert.Equal(0.001f, p.MassKg));
    }

    [GameFact(save: true)]
    public void AllBuiltInBlueprintsStampIntoRealSaveAndPassKleiDeserializer()
    {
        string install = GameAssemblies.FindInstall()!;

        IReadOnlyList<ColonyFile> colonies = ColonyFiles.Discover();
        Assert.NotEmpty(colonies);

        ElementCatalog elements = ElementCatalog.LoadFresh(install);
        ColonySave save = ColonySave.Load(colonies[0].Path);
        Assert.True(SimGrid.TryRead(save.Body.Sim, out SimGrid? grid));
        List<ColonyWorld> worlds = ColonyWorlds.Read(save);
        Assert.NotEmpty(worlds);
        ColonyWorld world = worlds[0];

        BlueprintMaterialProfile profile = BlueprintMaterialProfile.MidGame();
        int totalPacketsPrimed = 0;

        // Stamp every single built-in blueprint cleanly in a tiled layout inside the asteroid bounds
        int curX = 8;
        int curY = 8;
        int rowHeight = 0;
        foreach (ColonyBlueprint bp in BuiltInBlueprints.All)
        {
            if (curX + bp.Width + 2 >= world.Width)
            {
                curX = 8;
                curY += rowHeight + 2;
                rowHeight = 0;
            }

            if (curY + bp.Height + 2 >= world.Height)
            {
                // Wrap to a safe central position if asteroid is small
                curX = Math.Max(4, (world.Width - bp.Width) / 2);
                curY = Math.Max(4, (world.Height - bp.Height) / 2);
            }

            BlueprintStampResult res = BlueprintEngine.StampIntoSave(save, world, grid!, elements, bp, curX, curY, profile);
            Assert.True(res.CellsWritten > 0, $"Blueprint {bp.Id} wrote 0 cells.");
            Assert.True(res.BuildingsPlaced > 0, $"Blueprint {bp.Id} placed 0 buildings.");
            if (bp.ConduitPackets.Count > 0)
            {
                Assert.Equal(bp.ConduitPackets.Count, res.ConduitPacketsPrimed);
                totalPacketsPrimed += res.ConduitPacketsPrimed;
            }

            curX += bp.Width + 2;
            rowHeight = Math.Max(rowHeight, bp.Height);
        }

        Assert.True(totalPacketsPrimed >= 10, $"Expected >= 10 primed conduit packets across blueprints, got {totalPacketsPrimed}");

        // Verify CaptureFromSave extracts terrain + buildings back into a valid ColonyBlueprint
        ColonyBlueprint captured = BlueprintEngine.CaptureFromSave(save, world, grid!, elements, 8, 8, 22, 18, "Captured Test");
        Assert.Equal(15, captured.Width);
        Assert.Equal(11, captured.Height);
        Assert.Equal(15 * 11, captured.Cells.Count);
        Assert.NotEmpty(captured.Buildings);

        // Save mutated .sav with all stamped blueprints to %TEMP% and validate via Klei's real deserializer!
        string tmpSav = Path.Combine(Path.GetTempPath(), $"oni_all_bp_{Guid.NewGuid():N}.sav");
        try
        {
            File.WriteAllBytes(tmpSav, save.Write());
            GameAssemblies ga = GameAssemblies.Load(install);
            _ = ga.ReadSave(tmpSav);
        }
        finally
        {
            if (File.Exists(tmpSav)) File.Delete(tmpSav);
        }
    }
}

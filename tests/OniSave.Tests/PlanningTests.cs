using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;
using OniSave.Studio;
using Xunit;

namespace OniSave.Tests;

public class PlanningTests
{
    [Fact]
    public void RoutesExcludeSameWorldAndExposeAmbiguity()
    {
        var sender = new WarpEndpoint("WarpConduitSender", 0, "A", 2, 4, false);
        var local = sender with { Prefab = "WarpConduitReceiver" };
        var remote = local with { WorldId = 1, Queued = true };
        var third = local with { WorldId = 2 };
        Assert.Empty(TeleportNetwork.Candidates(sender, [local, third with { Prefab = "WarpReceiver" }]));
        Assert.Equal(new[] { remote, third }, TeleportNetwork.Candidates(sender, [local, remote, third]));
    }

    [Fact]
    public void RoomsAreAnchoredAtTheFirstWalkableRowAndExpandSymmetrically()
    {
        var plan = new RoomPlan(4, 4, 112, 16, 24, 3, 1);
        Assert.Equal(new[] { 4, 9, 14 }, plan.Levels(22));
        Assert.Equal(209, plan.Level(207, 380));
        Assert.Equal(209, plan.Level(211, 380));
        Assert.Equal(204, plan.Level(209, 380, -1));
        Assert.Equal(214, plan.Level(209, 380, 1));
        Assert.Null(plan.Level(4, 380, -1));
        var columns = plan.Columns(240).ToList();
        Assert.Contains((83, 24, false), columns);
        Assert.Contains((108, 3, true), columns);
        Assert.Contains((129, 3, true), columns);
        Assert.Contains((133, 24, false), columns);
        Assert.Equal(109, plan.Center(new(105, 8, 105, 8), 240, true));
        Assert.Null(plan.Center(new(118, 207, 121, 210), 240, true));
        Assert.Equal(new TileBounds(118, 209, 121, 212), plan.AtCenter(new(121, 207, 124, 210), 209));
        Assert.Equal(new TileBounds(119, 204, 120, 205), plan.AtCenter(new(113, 203, 114, 204), 204));
        Assert.Equal(-2, ObjectPlacement.Align(240, 120, 4, 50));
        Assert.Equal(22, ObjectPlacement.Align(240, 0, 4, 10));
        Assert.Equal(58, ObjectPlacement.Align(240, 0, 4, 25));
    }

    [GameFact(save: true)]
    public void OffGridPairMovesAndUndoesTogether()
    {
        var save = ColonySave.Load(ColonyFiles.Discover().First().Path);
        var catalog = GameCatalog.Load();
        var world = ColonyWorlds.Read(save)[0];
        var pod = save.Body.Groups.First(g => g.Name == "Headquarters").Objects[0];
        var box = save.Body.Groups.First(g => g.Name == "RationBox").Objects[0];
        pod.X = ColonyWorlds.WorldOriginX(world) + 21.5f;
        pod.Y = ColonyWorlds.WorldOriginY(world) + 32.01f;
        box.X = pod.X + 6;
        box.Y = pod.Y - 2;
        var initial = save.WriteBody();
        var a = TileBounds.For(catalog, world, "Headquarters", pod);
        var b = TileBounds.For(catalog, world, "RationBox", box);
        Assert.Equal(new TileBounds(20, 32, 23, 35), a);
        Assert.Equal(new TileBounds(27, 30, 28, 31), b);
        var plan = new RoomPlan(4, 4, (world.Width - 16) / 2, 16, 24, 3, 1);
        int y = plan.Level(a.Bottom, world.Height)!.Value;
        var ta = plan.AtCenter(a, y);
        var tb = plan.AtCenter(b, y - plan.Pitch);
        Assert.Throws<InvalidOperationException>(() => ObjectPlacement.Arrange(world, [(pod, a, 1, 1), (box, b, -28, 0)]));
        Assert.True(initial.AsSpan().SequenceEqual(save.WriteBody()));
        var undo = ObjectPlacement.Arrange(world, [(pod, a, ta.Left - a.Left, y - a.Bottom),
            (box, b, tb.Left - b.Left, tb.Bottom - b.Bottom)]);
        Assert.Equal(34, TileBounds.For(catalog, world, "Headquarters", pod).Bottom);
        Assert.Equal(29, TileBounds.For(catalog, world, "RationBox", box).Bottom);
        Assert.Equal(pod.X, box.X);
        var changed = save.WriteBody();
        var redo = undo.CaptureCurrent();
        undo.Restore();
        Assert.True(initial.AsSpan().SequenceEqual(save.WriteBody()));
        redo.Restore();
        Assert.True(changed.AsSpan().SequenceEqual(save.WriteBody()));
    }

    [GameFact]
    public void BlueprintDimensionsMatchDecodedBuildingDefinitions()
    {
        var sizes = GameCatalog.Load().BuildingSizes;
        Assert.Equal(new GameCatalog.BuildingSize(5, 3), sizes["SteamTurbine2"]);
        foreach (var b in BuiltInBlueprints.All.SelectMany(bp => bp.Buildings))
            if (sizes.TryGetValue(b.PrefabId, out var size))
                Assert.Equal((size.Width, size.Height), (b.Width, b.Height));
    }

    [GameFact(save: true)]
    public void BlueprintCaptureKeepsTemperatureAndWallState()
    {
        var save = ColonySave.Load(ColonyFiles.Discover().First().Path);
        Assert.True(SimGrid.TryRead(save.Body.Sim, out var grid));
        var world = ColonyWorlds.Read(save)[0];
        var bp = BuiltInBlueprints.FindById("buffered-heat-tap")!;
        var elements = ElementCatalog.Load();
        BlueprintEngine.StampIntoSave(save, world, grid!, elements, bp, 8, 8, BlueprintMaterialProfile.MidGame());
        Assert.True(elements.TryGet("Granite", out var stone));
        grid!.SetBackwall(grid.Index(world.SimX + 10, world.SimY + 11), stone.Hash, 37, 385);
        var reread = ColonySave.Load(save.Write());
        Assert.True(SimGrid.TryRead(reread.Body.Sim, out var after));
        var captured = BlueprintEngine.CaptureFromSave(reread, world, after!, elements, 8, 8, 16, 20, "Buffered");
        var wall = Assert.Single(captured.Cells, c => c.X == 2 && c.Y == 3);
        Assert.Equal("Granite", wall.BackwallElement);
        Assert.Equal(37f, wall.BackwallMass);
        Assert.Equal(385f, wall.BackwallTemperature);
        var sensors = captured.Buildings.Where(b => b.PrefabId == "LogicTemperatureSensor").OrderBy(b => b.Y).ToList();
        Assert.Equal(2, sensors.Count);
        Assert.Equal(573.15f, sensors[0].Threshold);
        Assert.Equal(463.15f, sensors[1].Threshold);
        Assert.All(sensors, sensor => Assert.True(sensor.ActivateAboveThreshold));
    }

    [GameFact(save: true)]
    public void DiffReportsAllGridLayersAcrossPartitionBoundaries()
    {
        var file = ColonyFiles.Discover().First().Path;
        var before = ColonySave.Load(file);
        var after = ColonySave.Load(file);
        Assert.True(SimGrid.TryRead(after.Body.Sim, out var g));
        Assert.DoesNotContain(ColonyDiff.Compare(before, after), line => line.Contains("backwalls changed"));
        foreach (var i in new[] { 0, 255, 256, 32767, 32768, g!.CellCount - 1 })
        {
            g.SetElement(i, g.Element(i) ^ 1);
            g.SetTail(i, 0, g.Tail(i, 0) ^ 1);
            g.TryDisease(i, out int hash, out int count);
            g.SetDisease(i, hash, count + 1);
        }
        var diff = ColonyDiff.Compare(before, after);
        Assert.Contains(diff, line => line.StartsWith("6 cells changed element."));
        Assert.Contains("6 backwalls changed.", diff);
        Assert.Contains("6 cells changed germs.", diff);
        Assert.Equal(diff.ToArray(), ColonyDiff.Compare(before, after).ToArray());
    }

    [GameFact(save: true)]
    public void RowCopyAndPublicationPreserveSourceAndUnrelatedFiles()
    {
        var save = ColonySave.Load(ColonyFiles.Discover().First().Path);
        var world = ColonyWorlds.Read(save)[0];
        var (copy, moves) = GeyserLayout.CreateCopy(save, world.Id, 7, "Unobtanium", "Granite");
        Assert.Single(moves.Select(m => m.Y).Distinct());
        Assert.All(moves.Zip(moves.Skip(1)), p => Assert.True(p.Second.X - p.First.X >= 7));
        Assert.NotEqual(save.HeaderString("colonyGuid"), copy.HeaderString("colonyGuid"));
        Assert.True(save.OriginalBody.AsSpan().SequenceEqual(save.WriteBody()));
        var folder = Directory.CreateTempSubdirectory("OniStudio-test-");
        try
        {
            var path = Path.Combine(folder.FullName, "Test.sav");
            string unrelated = Path.Combine(folder.FullName, "Test.onistudio_manual.sav");
            File.WriteAllText(unrelated, "retain");
            SavePublication.Publish(copy, path, null, createOnly: true);
            Assert.Throws<IOException>(() => SavePublication.Publish(save, path, null, createOnly: true));
            var read = ColonySave.Load(path);
            Assert.True(SimGrid.TryRead(read.Body.Sim, out var grid));
            var elements = ElementCatalog.Load();
            foreach (var move in moves)
            {
                int x = world.SimX + move.X - ColonyWorlds.WorldOriginX(world);
                int y = world.SimY + move.Y - ColonyWorlds.WorldOriginY(world);
                Assert.Equal("Vacuum", elements.NameOf(grid!.Element(grid.Index(x, y))));
                Assert.Equal("Unobtanium", elements.NameOf(grid.Element(grid.Index(x, y - 1))));
                Assert.Equal("Granite", elements.NameOf(grid.Tail(grid.Index(x, y), 0)));
            }
            SavePublication.Publish(save, path, folder.FullName, keep: 1);
            SavePublication.Publish(copy, path, folder.FullName, keep: 1);
            Assert.Equal("retain", File.ReadAllText(unrelated));
            var backup = Assert.Single(folder.GetFiles("Test.onistudio_*.sav"), f => f.FullName != unrelated);
            Assert.True(save.OriginalBody.AsSpan().SequenceEqual(ColonySave.Load(backup.FullName).OriginalBody));
        }
        finally { foreach (var file in folder.GetFiles()) file.Delete(); folder.Delete(); }
    }
}

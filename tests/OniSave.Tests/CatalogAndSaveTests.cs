using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;
using OniSave.Studio;
using Xunit;
using ColonyFile = OniSave.Save.ColonyFile;

namespace OniSave.Tests;

public sealed class CatalogAndSaveTests
{
    [GameFact()]
    public void CatalogHarvestsSkillsClothingGeysersAndBoostersAndCachesCleanly()
    {
        string install = GameAssemblies.FindInstall()!;

        GameCatalog catalog = GameCatalog.LoadFresh(install);
        ElementCatalog elements = ElementCatalog.LoadFresh(install);

        Assert.True(catalog.PersonalitySpecs.Count >= 40);
        Assert.True(catalog.SkillInfos.Count >= 40);
        Assert.True(catalog.ClothingItems.Count >= 400);
        Assert.True(catalog.GeyserSpecs.Count >= 15, $"Expected 15+ geyser specs, got {catalog.GeyserSpecs.Count}");
        Assert.True(catalog.BionicBoosters.Count >= 15, $"Expected 15+ bionic boosters, got {catalog.BionicBoosters.Count}");

        // Organic Minion must NEVER receive Bionic-only skills
        IReadOnlyList<GameCatalog.SkillInfo> organicSkills = catalog.GetSkillsFor(SaveContext.OrganicModel, null);
        Assert.DoesNotContain(organicSkills, s => s.Id.StartsWith("Bionics", StringComparison.OrdinalIgnoreCase));

        // BionicMinion gets Bionic skills
        IReadOnlyList<GameCatalog.SkillInfo> bionicSkills = catalog.GetSkillsFor(SaveContext.BionicModel, null);
        Assert.Contains(bionicSkills, s => s.Id.StartsWith("Bionics", StringComparison.OrdinalIgnoreCase));

        // Geyser output calculation sanity check
        var sampleGeyser = new GeyserRecord
        {
            TypeId = "steam",
            RateRoll = 0.5f,
            IterationLengthRoll = 0.5f,
            IterationPercentRoll = 0.5f,
            YearLengthRoll = 0.5f,
            YearPercentRoll = 0.5f,
        };
        Assert.True(GeyserService.TryComputeOutput(sampleGeyser, catalog, elements, out GeyserOutputStats stats));
        Assert.Equal("Steam", stats.ElementName);
        Assert.True(catalog.TryGetGeyserSpec("steam", out var steam));
        float active = (steam.MinRatePerCycle + steam.MaxRatePerCycle) / 2;
        Assert.Equal(active * 1000 / (600 * (steam.MinIterationPercent + steam.MaxIterationPercent) / 2), stats.EruptionGramsPerSec, 2);
        Assert.Equal(active * (steam.MinYearPercent + steam.MaxYearPercent) / 2, stats.AverageKgPerCycle, 2);

        // Cache round-trip
        string tmp = Path.Combine(Path.GetTempPath(), $"oni_cat_test_{Guid.NewGuid():N}.json");
        try
        {
            catalog.WriteCache(tmp);
            GameCatalog? reloaded = GameCatalog.ReadCache(tmp);
            Assert.NotNull(reloaded);
            Assert.Equal(catalog.ClothingItems.Count, reloaded!.ClothingItems.Count);
            Assert.Equal(catalog.GeyserSpecs.Count, reloaded.GeyserSpecs.Count);
            Assert.Equal(catalog.BionicBoosters.Count, reloaded.BionicBoosters.Count);
            foreach (var source in new[] { catalog, reloaded })
            {
                var dlcs = new HashSet<string> { "EXPANSION1_ID" };
                var expansion = source.GetSkillsFor(SaveContext.OrganicModel, dlcs).ToDictionary(s => s.Id);
                var basic = source.GetSkillsFor(SaveContext.OrganicModel, new HashSet<string>()).ToDictionary(s => s.Id);
                Assert.DoesNotContain("NAME", expansion.Keys);
                Assert.NotEqual("Farming1", source.LabelOf("Farming1"));
                Assert.Equal("Farming", expansion["Farming1"].SkillGroup);
                Assert.Contains("GrantSkill_Farming1", expansion["Farming1"].GrantingTraits);
                Assert.True(source.TryGetSkill("Swimming", out var swim));
                Assert.Contains("GrantSkill_Swimming2", swim.GrantingTraits);
                Assert.True(source.TryGetSkill("Swimming2", out var swimTwo));
                Assert.Contains("GrantSkill_Swimming2", swimTwo.GrantingTraits);
                Assert.Empty(expansion["Farming1"].PriorSkills);
                Assert.Equal(["Farming1"], expansion["Farming2"].PriorSkills);
                Assert.Equal(["Farming2"], expansion["Farming3"].PriorSkills);
                Assert.DoesNotContain("Researching3", expansion.Keys);
                Assert.Contains("Researching3", basic.Keys);
                Assert.Equal(["Hauling1"], basic["ThermalSuits"].PriorSkills);
                Assert.Equal(["Hauling1", "RocketPiloting1"], expansion["ThermalSuits"].PriorSkills);
                foreach (var tree in new[] { basic, expansion })
                    Assert.All(tree.Values.SelectMany(s => s.PriorSkills), id => Assert.Contains(id, tree.Keys));
            }
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    [GameFact(save: true)]
    public void SaveMutationsRoundTripThroughKleiDeserializer()
    {
        string install = GameAssemblies.FindInstall()!;

        IReadOnlyList<ColonyFile> colonies = ColonyFiles.Discover();
        Assert.NotEmpty(colonies);

        GameCatalog catalog = GameCatalog.LoadFresh(install);
        ElementCatalog elements = ElementCatalog.LoadFresh(install);
        ColonySave save = ColonySave.Load(colonies[0].Path);

        IReadOnlyList<GameObjectRecord> dupes = DuplicantService.GetDuplicants(save);
        Assert.NotEmpty(dupes);

        // 1. Super Saiyan Meep appearance + model-safe skills
        GameObjectRecord d = dupes[0];
        DuplicantService.MakeSuperSaiyanMeep(save, d, catalog, 1000);
        Assert.Equal(21, DuplicantService.GetAccessorySlot(d, "hair"));
        Assert.Equal(3, DuplicantService.GetAccessorySlot(d, "headshape"));
        Assert.Equal(5, DuplicantService.GetAccessorySlot(d, "eyes"));
        Assert.Equal("TopStandardYellow", DuplicantService.GetOutfitItem(d, "DupeTops", catalog));

        if (!SaveContext.IsBionic(save, d))
        {
            Assert.DoesNotContain(DuplicantService.GetMasteredSkills(d), s => s.StartsWith("Bionics", StringComparison.OrdinalIgnoreCase));
        }

        // 2. Interactive schedule block painting
        List<ScheduleSummary> schedules = ScheduleService.GetSchedules(save);
        if (schedules.Count > 0)
        {
            ScheduleService.SetScheduleBlock(schedules[0].RawSchedule, 0, "Recreation");
            Assert.Equal("Recreation", ScheduleService.GetSchedules(save)[0].Blocks[0]);
        }

        // 3. State-stable material spawning
        float safeLo2 = InventoryService.ResolveSafeTemperatureK(elements, "LiquidOxygen");
        Assert.True(InventoryService.SpawnToWorld(save, elements, "LiquidOxygen", 5000f, safeLo2, 120.5f, 150f));

        // 4. Colony analysis (debris + storage + world tiles), conduit flush, and cluster inspection
        SimGrid.TryRead(save.Body.Sim, out SimGrid? grid);
        List<ColonyWorld> worlds = ColonyWorlds.Read(save);
        List<ResourceAuditRow> audit = ColonyAnalyzerService.GetResourceSummary(save, elements, catalog, grid, worlds.FirstOrDefault());
        Assert.NotEmpty(audit);
        Assert.Contains(audit, r => r.WorldTilesKg > 0);

        List<AsteroidSummary> asteroids = ClusterService.GetAsteroids(save, catalog);
        Assert.NotEmpty(asteroids);
        _ = ColonyAnalyzerService.EmptyConduitFlow(save, liquid: false);
        _ = ColonyAnalyzerService.EmptyConduitFlow(save, liquid: true);

        // 5. Write & validate with Klei's real deserializer
        string tmpSav = Path.Combine(Path.GetTempPath(), $"oni_roundtrip_{Guid.NewGuid():N}.sav");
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

    [GameFact(save: true, mixedWorlds: true)]
    public void RevealMapNeverPoisonsUndiscoveredAsteroidsAndRepairsAffectedSaves()
    {
        string install = GameAssemblies.FindInstall()!;

        IReadOnlyList<ColonyFile> colonies = ColonyFiles.Discover();
        Assert.NotEmpty(colonies);

        ColonySave save = ColonySave.Load(colonies[0].Path);
        List<ColonyWorld> worlds = ColonyWorlds.Read(save);
        ColonyWorld? undiscovered = worlds.FirstOrDefault(w => !w.Discovered);
        ColonyWorld? discovered = worlds.FirstOrDefault(w => w.Discovered);
        Assert.NotNull(undiscovered);
        Assert.NotNull(discovered);

        int width = ColonyWorlds.WorldWidth(save);

        // Simulate a v1.0.0 poisoned save where every cell on every planet had GridVisible=255 & GridSpawnable=255
        if (ColonyWorlds.Streamed(save, "GridVisible") is Format.KPod visPod) Array.Fill(visPod.Raw, (byte)255);
        if (ColonyWorlds.Streamed(save, "GridSpawnable") is Format.KPod spwPod) Array.Fill(spwPod.Raw, (byte)255);

        // Repair must reset every cell on undiscovered planets back to 0
        WorldMaintenanceService.UndiscoveredSpawnRepairResult repair = WorldMaintenanceService.RepairUndiscoveredPlanetSpawns(save);
        Assert.True(repair.AsteroidsRepaired >= 1);
        Assert.True(repair.CellsReset > 0);

        // Calling RevealMap(save, 255) + save.Write() must reveal discovered worlds and NEVER poison undiscovered worlds!
        int revealed = WorldMaintenanceService.RevealMap(save, 255);
        Assert.True(revealed > 0);

        // Also ensure RevealCellsAround on an undiscovered planet is a safe no-op
        int ux = ColonyWorlds.WorldOriginX(undiscovered) + (undiscovered.Width / 2);
        int uy = ColonyWorlds.WorldOriginY(undiscovered) + (undiscovered.Height / 2);
        WorldMaintenanceService.RevealCellsAround(save, ux, uy, 4);

        byte[] written = save.Write();
        ColonySave reloaded = ColonySave.Load(written);
        byte[]? reVis = ColonyWorlds.Streamed(reloaded, "GridVisible")?.Raw;
        byte[]? reSpw = ColonyWorlds.Streamed(reloaded, "GridSpawnable")?.Raw;
        Assert.NotNull(reVis);
        Assert.NotNull(reSpw);

        // Verify ZERO cells on ANY undiscovered asteroid have GridVisible > 0 or GridSpawnable > 0
        foreach (ColonyWorld w in ColonyWorlds.Read(reloaded).Where(w => !w.Discovered))
        {
            int ox = ColonyWorlds.WorldOriginX(w);
            int oy = ColonyWorlds.WorldOriginY(w);
            for (int ly = 0; ly < w.Height; ly++)
            {
                for (int lx = 0; lx < w.Width; lx++)
                {
                    int idx = ox + lx + ((oy + ly) * width);
                    Assert.Equal(0, reVis![idx]);
                    Assert.Equal(0, reSpw![idx]);
                }
            }
        }

        // Verify discovered world IS revealed and synced
        int dx = ColonyWorlds.WorldOriginX(discovered) + (discovered.Width / 2);
        int dy = ColonyWorlds.WorldOriginY(discovered) + (discovered.Height / 2);
        int dIdx = dx + (dy * width);
        Assert.Equal(255, reVis![dIdx]);
        Assert.Equal(255, reSpw![dIdx]);

        // Validate written save through Klei's real deserializer
        string tmpSav = Path.Combine(Path.GetTempPath(), $"oni_reveal_safe_{Guid.NewGuid():N}.sav");
        try
        {
            File.WriteAllBytes(tmpSav, written);
            GameAssemblies ga = GameAssemblies.Load(install);
            _ = ga.ReadSave(tmpSav);
        }
        finally
        {
            if (File.Exists(tmpSav)) File.Delete(tmpSav);
        }
    }
}

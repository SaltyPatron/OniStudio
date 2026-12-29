using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;
using OniSave.Studio;
using Xunit;

namespace OniSave.Tests;

public sealed class ItemAndEditingTests
{
    private static ColonySave Latest() => ColonySave.Load(ColonyFiles.Discover().First().Path);

    [GameFact]
    public void InstalledAndCachedClassificationsKeepAlternativesAndMaterialIdentity()
    {
        var catalog = GameCatalog.Load();
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            catalog.WriteCache(path);
            var cached = GameCatalog.ReadCache(path);
            Assert.NotNull(cached);
            foreach (var c in new[] { catalog, cached })
            {
                var index = new ItemIndex(c, ElementCatalog.Load(), null);
                Assert.True(index.Matches("MushBar", "Food"));
                Assert.True(index.Matches("MushBar", "Ingredients"));
                Assert.True(index.Matches("Dirt", "Ingredients"));
                Assert.True(index.Matches("Water", "Ingredients"));
                Assert.False(index.Matches("Dirt", "Food"));
                Assert.False(index.Matches("FieldRation", "Ingredients"));
                Assert.True(index.Matches("ColdWheatSeed", "Plant Seed"));
                Assert.True(index.Matches("ColdWheatSeed", "Ingredients"));
                Assert.False(index.Matches("ColdWheatSeed", "Food"));
                Assert.True(index.Matches("BasicCure", "Medical Supplies"));
                Assert.True(index.Matches("BasicCure", "ONI · Medicine"));
                Assert.True(index.Matches("AdvancedCure", "ONI · Medical Supplies"));
                Assert.False(index.Matches("AdvancedCure", "ONI · Medicine"));
                Assert.False(index.Matches("MushBar", "Medical Supplies"));
                Assert.Equal("Creature", c.Prefab("FieldRation").Material);
                Assert.Equal("Creature", c.Prefab("CookedMeat").Material);
                Assert.Equal(800, c.Prefab("FieldRation").Food!.Kcal);
                Assert.Equal(4000, c.Prefab("CookedMeat").Food!.Kcal);
                Assert.Contains("FriedMushBar", c.Prefab("MushBar").UsedIn!);
                var recipe = Assert.Single(c.Prefab("MushBar").Recipes!);
                Assert.Equal("MicrobeMusher", recipe.Station);
                Assert.Equal(2, recipe.Inputs.Length);
                Assert.All(recipe.Inputs, slot => Assert.Equal(75, slot.Amount));
                var liquid = Assert.Single(recipe.Inputs, slot => slot.Choices.Contains("Water"));
                Assert.Contains(recipe.Inputs, slot => slot.Choices.SequenceEqual(["Dirt"]));
                if (c.Prefab("Mucus").UsedIn?.Contains("MushBar") == true) Assert.Contains("Mucus", liquid.Choices);
                Assert.True(c.TryGetSkill("Farming1", out _));
                Assert.Contains(c.EffectModifiers, m => m.Id == "MedicalCot" && m.Attribute == "BreathDelta");
                Assert.True(c.HasEffect("SoreBack"));
            }
        }
        finally { File.Delete(path); }
    }

    [GameFact(save: true)]
    public void BrowsingAndWritingPreserveHeaderBodyAndUnknownOrIncompatibleSkills()
    {
        var originalFile = File.ReadAllBytes(ColonyFiles.Discover().First().Path);
        var save = ColonySave.Load(originalFile);
        var catalog = GameCatalog.Load();
        _ = new ItemIndex(catalog, ElementCatalog.Load(), save);
        _ = ColonyItem.Read(save, catalog).ToArray();
        _ = InventoryService.GetSpawnablePrefabs(save, ElementCatalog.Load(), catalog);
        var written = save.Write();
        Assert.True(originalFile.AsSpan().SequenceEqual(written));
        var roundtrip = ColonySave.Load(written);
        Assert.True(save.HeaderJson.AsSpan().SequenceEqual(roundtrip.HeaderJson));
        Assert.True(save.OriginalBody.AsSpan().SequenceEqual(roundtrip.OriginalBody));

        var dupe = DuplicantService.GetDuplicants(save)[0];
        var model = SaveContext.GetDuplicantModel(save, dupe);
        var skill = catalog.SkillInfos.First(s => s.RequiredDuplicantModel.Length > 0 && s.RequiredDuplicantModel != model);
        DuplicantService.SetSkillMastered(dupe, skill.Id, true);
        DuplicantService.SetSkillMastered(dupe, "TestModSkill", true);
        var read = ColonySave.Load(save.Write());
        var d = DuplicantService.GetDuplicants(read)[0];
        Assert.Contains(skill.Id, DuplicantService.GetMasteredSkills(d));
        DuplicantService.StripIncompatibleSkills(read, d, catalog);
        Assert.DoesNotContain(skill.Id, DuplicantService.GetMasteredSkills(d));
        Assert.Contains("TestModSkill", DuplicantService.GetMasteredSkills(d));
    }

    [GameFact(save: true)]
    public void StoredAndLooseStacksChangeIdentityWhileKeepingUnitsAndInstanceIds()
    {
        var save = Latest();
        var catalog = GameCatalog.Load();
        var elements = ElementCatalog.Load();
        var dupe = DuplicantService.GetDuplicants(save)[0];
        Assert.False(InventoryService.SpawnToStorage(save, elements, new GameObjectRecord(), "FieldRation", 1, 280));
        Assert.False(InventoryService.SpawnToWorld(save, elements, "UnknownTestPrefab", 1, 280, 1, 2));
        Assert.True(InventoryService.SpawnToWorld(save, elements, "FieldRation", 13.25f, 281, 31, 38));
        Assert.True(InventoryService.SpawnToPockets(save, elements, dupe, "FieldRation", 14.25f, 282));
        var stacks = ColonyItem.Read(save, catalog).Where(x => x.Id == "FieldRation" &&
            InventoryService.ReadPrimaryElement(x.Record).Units is 13.25f or 14.25f).ToArray();
        Assert.Equal(2, stacks.Length);
        var expected = stacks.ToDictionary(x => SaveContext.GetInstanceId(x.Record), x => (x.Location, InventoryService.ReadPrimaryElement(x.Record)));
        foreach (var item in stacks) item.Retag(save, catalog, "CookedMeat");
        var read = ColonySave.Load(save.Write());
        var diff = ColonyDiff.Compare(Latest(), read);
        Assert.Contains(diff, line => line.Contains("CookedMeat"));
        var changed = ColonyItem.Read(read, catalog).Where(x => expected.ContainsKey(SaveContext.GetInstanceId(x.Record))).ToArray();
        Assert.Equal(2, changed.Length);
        foreach (var stack in changed)
        {
            Assert.Equal("CookedMeat", stack.Id);
            Assert.Equal(expected[SaveContext.GetInstanceId(stack.Record)], (stack.Location, InventoryService.ReadPrimaryElement(stack.Record)));
        }
    }

    [GameFact(save: true)]
    public void DietBreathEffectAndImmunityAreIndependent()
    {
        var save = Latest();
        var d = DuplicantService.GetDuplicants(save)[0];
        var catalog = GameCatalog.Load();
        DuplicantModifiers.SetTag(save, d, "MushBar", true, true);
        DuplicantModifiers.SetBreathTag(save, d, true);
        DuplicantModifiers.Apply(save, d, catalog, "MedicalCot", false, 300);
        DuplicantModifiers.Apply(save, d, catalog, "WetFeet", true, 0);
        Assert.Throws<ArgumentException>(() => DuplicantModifiers.Apply(save, d, catalog, "UnknownTestEffect", true, 0));
        var read = ColonySave.Load(save.Write());
        var dupe = DuplicantService.GetDuplicants(read)[0];
        Assert.True(DuplicantModifiers.HasTag(dupe, "MushBar", true));
        Assert.True(DuplicantModifiers.HasTag(dupe, DuplicantModifiers.BreathTag, false));
        Assert.Contains(DuplicantModifiers.Effects(dupe, true)!.Items.OfType<KObj>(), row => DuplicantModifiers.Id(row) == "WetFeet");
        Assert.Contains(DuplicantModifiers.Effects(dupe, false)!.Items.OfType<KObj>(), row =>
            DuplicantModifiers.Id(row) == "MedicalCot" && ((KReal)row.Find("timeRemaining")!).Value == 300);
        DuplicantModifiers.SetBreathTag(read, dupe, false);
        Assert.False(DuplicantModifiers.HasTag(dupe, DuplicantModifiers.BreathTag, false));
        Assert.True(DuplicantModifiers.HasTag(dupe, "MushBar", true));
    }

    [GameFact(save: true)]
    public void StampUndoRedoAndFailureRestoreWholeBody()
    {
        var save = Latest();
        var bp = BuiltInBlueprints.FindById("powerless-gas-filter")!;
        Assert.True(SimGrid.TryRead(save.Body.Sim, out var grid));
        var world = ColonyWorlds.Read(save)[0];
        MapCheckpoint? undo = null;
        void Stamp() => BlueprintEngine.StampIntoSave(save, world, grid!, ElementCatalog.Load(), bp, 8, 8,
            BlueprintMaterialProfile.MidGame(), remember: state => undo = state);
        Stamp();
        var stamped = save.WriteBody();
        Assert.NotNull(undo);
        var redo = undo.CaptureCurrent();
        undo.Restore();
        Assert.True(save.OriginalBody.AsSpan().SequenceEqual(save.WriteBody()));
        redo.Restore();
        Assert.True(stamped.AsSpan().SequenceEqual(save.WriteBody()));
        Assert.Throws<InvalidDataException>(Stamp);
        Assert.True(stamped.AsSpan().SequenceEqual(save.WriteBody()));
    }
}

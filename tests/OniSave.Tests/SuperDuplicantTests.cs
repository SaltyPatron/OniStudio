using System.Runtime.CompilerServices;
using System.Reflection;
using OniSave.Assets;
using OniSave.Format;
using OniSave.Host;
using OniSave.IO;
using OniSave.Save;
using OniSave.Sim;
using OniSave.Studio;
using Xunit;
using static OniSave.Studio.DuplicantService;

namespace OniSave.Tests;

public sealed class SuperDuplicantTests
{
    private static ColonySave Latest() => ColonySave.Load(ColonyFiles.Discover()[0].Path);
    private static GameObjectRecord Organic(ColonySave save) => GetDuplicants(save).First(d => !SaveContext.IsBionic(save, d));
    private static string[] Ids(GameObjectRecord d, bool immunity) =>
        DuplicantModifiers.Effects(d, immunity)!.Items.OfType<KObj>().Select(DuplicantModifiers.Id).ToArray();

    [GameFact]
    public void InstalledTemperatureLimitsAndIdlePoseAreReadable()
    {
        var game = GameAssemblies.Load();
        var limits = GameCatalog.ReadThermalLimits(game);
        var def = game.Require("ScaldingMonitor+Def");
        var instance = Activator.CreateInstance(def);
        Assert.Equal(def.GetField("defaultScaldingTreshold")!.GetValue(instance), limits.HotK);
        Assert.Equal(def.GetField("defaultScoldingTreshold")!.GetValue(instance), limits.ColdK);
        Assert.True(limits.ColdK < limits.BodyColdK && limits.BodyColdK < limits.BodyHotK && limits.BodyHotK < limits.HotK);
        Assert.True(limits.AtmoCold < 0 && limits.AtmoHeat > 0);
        using var archive = UnityAssetArchive.OpenDefault()!;
        var bytes = archive.ReadTextAssetBytes("anim_idles_default_anim")!;
        var frame = KAnimPose.ReadFirstFrame(bytes);
        foreach (var part in new[] { "snapto_headshape", "snapto_eyes", "snapto_mouth", "snapto_hair", "torso", "leg", "foot" })
            Assert.Contains(frame, f => f.SymbolHash == ElementNames.Sdbm(part));
        Assert.Empty(KAnimPose.ReadFirstFrame(bytes.AsSpan(0, 72)));
        Assert.Empty(KAnimPose.ReadFirstFrame("BILD"u8));
    }

    [GameFact(save: true)]
    public void InterestLearnedAndGrantedSkillsRemainIndependentAcrossWrites()
    {
        var save = Latest();
        var catalog = GameCatalog.Load();
        var d = Organic(save);
        var xp = GetExperience(d);
        var id = SaveContext.GetInstanceId(d);
        foreach (var skill in GetMasteredSkills(d).Union(GetGrantedSkills(d)))
            SetSkillState(d, skill, SkillAcquisition.Unlearned);
        SetSkillState(d, "Farming2", SkillAcquisition.Learned);
        SetInterest(d, "Farming", 1.99f);
        var partial = SummarizeSkills(save, d, catalog);
        Assert.Equal(["Farming1"], partial.MissingPrerequisites);
        Assert.Equal((1, 0, 1, 2), (partial.Learned, partial.Granted, partial.Morale, partial.Expectation));
        SetSkillState(d, "Farming1", SkillAcquisition.Learned);
        SetInterest(d, "Farming", 10);
        var learned = SummarizeSkills(save, d, catalog);
        Assert.Empty(learned.MissingPrerequisites);
        Assert.Equal((2, 0, 20, 3), (learned.Learned, learned.Granted, learned.Morale, learned.Expectation));
        SetSkillState(d, "Farming2", SkillAcquisition.Granted);
        SetSkillState(d, "Farming2", SkillAcquisition.Granted);
        SetSkillState(d, "UnknownModSkill", SkillAcquisition.Granted);
        var copy = ColonySave.Load(save.Write());
        var dupe = GetDuplicants(copy).Single(x => SaveContext.GetInstanceId(x) == id);
        var actual = SummarizeSkills(copy, dupe, catalog);
        Assert.Equal((1, 1, 10, 1), (actual.Learned, actual.Granted, actual.Morale, actual.Expectation));
        Assert.Equal(["UnknownModSkill"], actual.OutsideCatalog);
        Assert.Equal(10f, GetAptitudes(dupe, catalog)["Farming"]);
        Assert.Equal(xp, GetExperience(dupe));
        var grants = (KSequence)SaveContext.FindComponent(dupe, "MinionResume")!.Find("GrantedSkillIDs")!;
        Assert.Single(grants.Items.OfType<KText>(), t => t.Value == "Farming2");
        SetSkillState(dupe, "Farming2", SkillAcquisition.Learned);
        Assert.DoesNotContain("Farming2", GetGrantedSkills(dupe));
        Assert.Contains("Farming2", GetMasteredSkills(dupe));
        SetInterest(dupe, "Farming", 0);
        Assert.DoesNotContain("Farming", GetAptitudes(dupe, catalog).Keys);
        Assert.Equal(0, SummarizeSkills(copy, dupe, catalog).Morale);
        Assert.Throws<SaveFormatException>(() => SetSkillState(new(), "Farming1", SkillAcquisition.Granted));
    }

    [GameFact(save: true)]
    public void ClothingAndSuitAreSeparateAndPersistWithoutTouchingUnknownLayers()
    {
        var save = Latest();
        var catalog = GameCatalog.Load();
        var d = Organic(save);
        var wardrobe = SaveContext.FindComponent(d, "WearableAccessorizer")!;
        var wearables = (KMap)wardrobe.Find("wearables")!;
        var custom = wearables.Entries.Single(p => p.Key is KEnum k && k.Value ==
            Convert.ToInt32(Enum.Parse(GameAssemblies.Load().Require(k.TypeName), "CustomClothing")));
        var anims = (KSequence)((KObj)custom.Value).Find("animNames")!;
        var unknown = new KText { Value = "top_unrecognized_kanim" };
        anims.Items.Add(unknown);
        string name = GetName(d);
        var levels = GetAttributeLevels(d, catalog).Select(a => a.Level).ToArray();
        var original = anims.Items.OfType<KText>().Select(a => a.Value).ToArray();
        Dress(save, d, catalog, SuperOutfit.Atmo);
        Assert.Equal(original, anims.Items.OfType<KText>().Select(a => a.Value));
        Dress(save, d, catalog, SuperOutfit.Cobalt);
        Dress(save, d, catalog, SuperOutfit.Cobalt);
        Assert.Equal("top_unrecognized_kanim", unknown.Value);
        Assert.Throws<ArgumentException>(() => SetOutfitItem(save, d, "DupeShoes", "AtmoGlovesWhite", catalog));
        var restored = Organic(ColonySave.Load(save.Write()));
        Assert.Equal(name, GetName(restored));
        Assert.Equal(levels, GetAttributeLevels(restored, catalog).Select(a => a.Level));
        foreach (var outfit in new[] { SuperOutfit.Cobalt, SuperOutfit.Atmo })
        foreach (var item in OutfitPieces(catalog, outfit))
        {
            Assert.Equal(item.Id, GetOutfitItem(restored, item.Category, catalog));
            if (outfit == SuperOutfit.Cobalt)
                Assert.Single(anims.Items.OfType<KText>(), t => t.Value == item.AnimFile);
        }
    }

    [GameFact(save: true)]
    public void SuperMeepPreservesStrongerValuesAndDoesNotDuplicateEntries()
    {
        var save = Latest();
        var d = Organic(save);
        var catalog = GameCatalog.Load();
        Assert.True(catalog.TryGetPersonality("MEEP", out var meep));
        Assert.True(catalog.TryGetPersonality("NIKOLA", out var nikola));
        var settings = new SuperConfig(Level: 250, Seconds: 1200);
        var identity = GetPersonality(d, catalog);
        var originalName = GetName(d);
        int body = GetAccessorySlot(d, "body"), skin = GetAccessorySlot(d, "skin");
        var attr = GetAttributeLevels(d, catalog).First();
        attr.Level = 1500;
        attr.Experience = 321;
        SetExperience(d, 123);
        DuplicantModifiers.Apply(save, d, catalog, "MedicalCotDoctored", false, 7200);
        DuplicantModifiers.Apply(save, d, catalog, "RoomGreatHall", true, 0);
        var plan = PlanSuper(save, d, catalog, settings);
        Assert.Contains("RoomGreatHall", plan.Blocked);
        Assert.DoesNotContain("RoomGreatHall", plan.Effects);
        Assert.Contains("Regeneration", plan.Traits);
        Assert.Contains("ColdAir", plan.Immunities);
        Assert.DoesNotContain("LightWoundsCritter", plan.Immunities);
        MakeSuperMeep(save, d, catalog, settings);
        var once = save.WriteBody();
        MakeSuperMeep(save, d, catalog, settings);
        Assert.True(once.AsSpan().SequenceEqual(save.WriteBody()));
        var restored = ColonySave.Load(save.Write());
        var copy = Organic(restored);
        Assert.Equal(identity, GetPersonality(copy, catalog));
        Assert.Equal(originalName, GetName(copy));
        Assert.Equal(body, GetAccessorySlot(copy, "body"));
        Assert.Equal(skin, GetAccessorySlot(copy, "skin"));
        Assert.Equal(meep.HeadShape, GetAccessorySlot(copy, "headshape"));
        Assert.Equal(meep.Eyes, GetAccessorySlot(copy, "eyes"));
        Assert.Equal(meep.Mouth, GetAccessorySlot(copy, "mouth"));
        Assert.Equal(nikola.Hair, GetAccessorySlot(copy, "hair"));
        Assert.Equal(nikola.Hair, GetAccessorySlot(copy, "hat_hair"));
        Assert.Equal(123, GetExperience(copy));
        var stronger = GetAttributeLevels(copy, catalog).First();
        Assert.Equal(1500, stronger.Level);
        Assert.Equal(321, stronger.Experience);
        foreach (var id in plan.Immunities) Assert.Single(Ids(copy, true), x => x == id);
        foreach (var id in plan.Effects) Assert.Single(Ids(copy, false), x => x == id);
        var boosted = DuplicantModifiers.Effects(copy, false)!.Items.OfType<KObj>().Single(o => DuplicantModifiers.Id(o) == "MedicalCotDoctored");
        Assert.Equal(7200, ((KReal)boosted.Find("timeRemaining")!).Value);
        Assert.DoesNotContain("State", restored.Templates.Get("Health").Members.Select(m => m.Name));
        CheckGameReader(restored, copy, plan);
    }

    // Deserialize the actual modified effects component, independently of the editor's reader.
    private static void CheckGameReader(ColonySave save, GameObjectRecord d, SuperPlan plan)
    {
        var game = GameAssemblies.Load();
        lock (game.RuntimeSyncRoot)
        {
            var manager = game.Require("KSerialization.Manager");
            game.Call(manager, "Initialize");
            game.Call(manager, "Clear");
            try
            {
                var header = new KleiWriter();
                save.Templates.Write(header);
                object Reader(byte[] bytes) => Activator.CreateInstance(game.Require("FastReader"), bytes)!;
                game.Call(manager, "DeserializeDirectory", Reader(header.ToArray()));
                var type = game.Require("Klei.AI.Effects");
                var target = RuntimeHelpers.GetUninitializedObject(type);
                var payload = new KleiWriter();
                new ValueCodec(save.Templates).WriteObjectBody(payload, SaveContext.FindComponent(d, type.FullName!)!);
                var reader = Reader(payload.ToArray());
                Assert.True((bool)game.Call(game.Require("KSerialization.Deserializer"), "DeserializeTypeless", type, target, reader));
                Assert.Equal(payload.Position, (int)reader.GetType().GetProperty("Position")!.GetValue(reader)!);
                string[] Read(string field, string id) => ((Array)type.GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!
                    .GetValue(target)!).Cast<object>().Select(r => (string)r.GetType().GetField(id)!.GetValue(r)!).ToArray();
                Assert.Subset(Read("saveLoadImmunities", "effectID").ToHashSet(), plan.Immunities.ToHashSet());
                Assert.Subset(Read("saveLoadEffects", "id").ToHashSet(), plan.Effects.ToHashSet());
            }
            finally { game.Call(manager, "Clear"); }
        }
    }

    [GameFact(save: true)]
    public void CosmeticChangesPreserveTheSavedIdentityAndBehavior()
    {
        var save = Latest();
        var catalog = GameCatalog.Load();
        var d = Organic(save);
        SetPersonality(d, "NIKOLA", catalog);
        string name = GetName(d);
        var traits = GetTraits(d);
        var interests = GetInterests(d, catalog);
        var skills = GetMasteredSkills(d).ToArray();
        int body = GetAccessorySlot(d, "body");
        Assert.True(catalog.TryGetPersonality("MEEP", out var meep));
        Assert.True(catalog.TryGetPersonality("NIKOLA", out var nikola));
        ApplyMeepLook(save, d, catalog, SuperOutfit.Cobalt);
        var copy = Organic(ColonySave.Load(save.Write()));
        Assert.Equal("NIKOLA", GetPersonality(copy, catalog));
        Assert.Equal(name, GetName(copy));
        Assert.Equal(traits, GetTraits(copy));
        Assert.True(interests.SetEquals(GetInterests(copy, catalog)));
        Assert.Equal(skills, GetMasteredSkills(copy).ToArray());
        Assert.Equal(body, GetAccessorySlot(copy, "body"));
        Assert.Equal(meep.HeadShape, GetAccessorySlot(copy, "headshape"));
        Assert.Equal(meep.Eyes, GetAccessorySlot(copy, "eyes"));
        Assert.Equal(meep.Mouth, GetAccessorySlot(copy, "mouth"));
        Assert.Equal(nikola.Hair, GetAccessorySlot(copy, "hair"));
    }

    [GameFact(save: true)]
    public void PowerTagsArePerMinionAndNeverInheritedBySpawn()
    {
        var save = Latest();
        var catalog = GameCatalog.Load();
        var d = Organic(save);
        foreach (var tag in DuplicantModifiers.LiveTags) DuplicantModifiers.SetTag(save, d, tag, false, true);
        var spawned = SpawnSuperSaiyanMeep(save, catalog, new SuperConfig());
        Assert.NotNull(spawned);
        Assert.StartsWith("Super Meep", GetName(spawned));
        Assert.Equal("MEEP", GetPersonality(spawned, catalog));
        var copy = ColonySave.Load(save.Write());
        var donor = Organic(copy);
        var added = GetDuplicants(copy).Single(item => SaveContext.GetInstanceId(item) == SaveContext.GetInstanceId(spawned));
        foreach (var tag in DuplicantModifiers.LiveTags)
        {
            Assert.True(DuplicantModifiers.HasTag(donor, tag, false));
            Assert.False(DuplicantModifiers.HasTag(added, tag, false));
            DuplicantModifiers.SetTag(copy, donor, tag, false, false);
            Assert.False(DuplicantModifiers.HasTag(donor, tag, false));
        }
        Assert.Null(SpawnNewDuplicant(copy, catalog, preferredModel: "UnsupportedModel"));
    }
}

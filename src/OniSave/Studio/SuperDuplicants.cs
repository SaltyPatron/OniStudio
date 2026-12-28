using OniSave.Format;
using OniSave.Host;
using OniSave.Save;

namespace OniSave.Studio;

public sealed record SuperConfig(int? Level = 1000, bool Skills = true, float? Aptitude = 10,
    bool Heal = true, bool RemoveDrawbacks = true, bool Traits = true, bool RecoveryTag = true,
    bool Buffs = true, float Seconds = 60000, bool Immunities = true, bool Glow = false,
    SuperOutfit Outfit = SuperOutfit.Cobalt, SkillAcquisition Acquisition = SkillAcquisition.Granted);

public sealed record SuperPlan(string[] Traits, string[] Effects, string[] Immunities, string[] Blocked);

public static partial class DuplicantService
{
    public static SuperPlan PlanSuper(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, SuperConfig config)
    {
        bool organic = !SaveContext.IsBionic(save, dupe);
        var dlcs = SaveContext.GetActiveDlcIds(save);
        bool radiation = dlcs.Contains("EXPANSION1_ID");
        List<string> traits = [], buffs = [], blocks = [];
        if (config.Traits && organic)
            traits.AddRange(["DiversLung", "DeeperDiversLungs", "IronGut", "StrongImmuneSystem", "Regeneration",
                "FrostProof", "SunnyDisposition", "MoleHands", "RockCrusher", "Twinkletoes", "StrongArm",
                "Greasemonkey", "FastLearner", "GreenThumb", "ConstructionUp", "RanchingUp", "StarryEyed"]);
        if (config.Glow && organic && radiation) traits.Add("GlowStick");
        var installed = catalog.GetTraitsFor(null, dlcs).Select(t => t.Id).ToHashSet();
        traits.RemoveAll(id => !installed.Contains(id));

        if (config.Buffs)
        {
            buffs.AddRange(["AnewHope", "RoomGreatHall", "RoomNatureReserve"]);
            if (organic)
            {
                buffs.AddRange(["MedicalCotDoctored", "RejuvenatorDoctored", "PeacefulSleep"]);
                if (radiation) buffs.AddRange(["Medicine_IntermediateRadPill", "SeafoodRadiationResistance"]);
            }
        }
        if (config.Immunities)
        {
            blocks.AddRange(["WetFeet", "SoakingWet", "ColdAir", "WarmAir", "Hypothermia", "Hyperthermia",
                "UnderWater", "PoppedEarDrums", "NoiseMinor", "NoiseMajor", "SoreBack", "SoiledSuit", "Sunlight_Burning"]);
            if (organic) blocks.AddRange(["LowOxygen", "NoOxygen", "ContaminatedLungs", "MinorIrritation", "MajorIrritation"]);
            if (radiation)
                foreach (string tier in new[] { "Minor", "Major", "Extreme" })
                    blocks.Add((organic ? "" : "Bionic") + "RadiationExposure" + tier);
        }
        // A selected ID must still be defined with the expected polarity in this install.
        var rows = catalog.EffectModifiers.ToLookup(row => row.Id);
        buffs.RemoveAll(id => !catalog.HasEffect(id) || !rows[id].Any() || rows[id].Any(r => r.IsBad));
        blocks.RemoveAll(id => !catalog.HasEffect(id) || !rows[id].Any(r => r.IsBad));
        var immune = DuplicantModifiers.Effects(dupe, true)?.Items.OfType<KObj>().Select(DuplicantModifiers.Id).ToHashSet() ?? [];
        var blocked = buffs.Where(immune.Contains).ToArray();
        return new([.. traits], [.. buffs.Except(blocked)], [.. blocks], blocked);
    }

    public static void ApplySuper(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, SuperConfig config)
    {
        if (config.Level < 0 || (config.Aptitude is float a && (!float.IsFinite(a) || a <= 0)) ||
            (config.Buffs && (!float.IsFinite(config.Seconds) || config.Seconds <= 0)))
            throw new ArgumentOutOfRangeException(nameof(config));
        var plan = PlanSuper(save, dupe, catalog, config);
        var effects = DuplicantModifiers.Effects(dupe, false);
        if ((plan.Effects.Length > 0 && effects == null) ||
            (plan.Immunities.Length > 0 && DuplicantModifiers.Effects(dupe, true) == null))
            throw new SaveFormatException("This duplicant lacks saved effects or immunities. Disable that option to continue.");
        if (config.Skills) MasterAllValidSkills(save, dupe, catalog, config.Acquisition);
        if (config.Level is int level)
            foreach (var row in GetAttributeLevels(dupe, catalog))
                if (catalog.Attributes.Contains(row.AttributeId) && row.Level < level) row.Level = level;
        if (config.Aptitude is float aptitude)
            foreach (var group in InterestGroups(save, dupe, catalog)) SetInterest(dupe, group, aptitude, minimum: true);
        if (config.RemoveDrawbacks) RemoveBadTraits(dupe, catalog);
        foreach (var id in plan.Traits) AddTrait(dupe, id);
        if (config.Heal)
        {
            HealAndDestress(save, dupe);
            if (SaveContext.FindComponent(dupe, "Health")?.Find("canBeIncapacitated") is KBool flag) flag.Value = true;
        }
        if (config.RecoveryTag && !SaveContext.IsBionic(save, dupe)) DuplicantModifiers.SetBreathTag(save, dupe, true);
        foreach (var id in plan.Effects)
        {
            var current = effects!.Items.OfType<KObj>().FirstOrDefault(e => DuplicantModifiers.Id(e) == id);
            if (current?.Find("timeRemaining") is KReal duration && duration.Value >= config.Seconds) continue;
            DuplicantModifiers.Apply(save, dupe, catalog, id, false, config.Seconds);
        }
        foreach (var id in plan.Immunities) DuplicantModifiers.Apply(save, dupe, catalog, id, true, 0);
    }

    public static void MakeSuperDuplicant(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, int attributeLevel = 1000) =>
        ApplySuper(save, dupe, catalog, new(Level: attributeLevel));

    private static GameCatalog.PersonalityInfo MeepSpec(GameCatalog catalog, string id) =>
        catalog.TryGetPersonality(id, out var spec) ? spec : throw new InvalidOperationException($"Missing installed personality {id}.");

    public static void ApplyMeepLook(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, SuperOutfit outfit)
    {
        var meep = MeepSpec(catalog, "MEEP");
        var nikola = MeepSpec(catalog, "NIKOLA");
        Dress(save, dupe, catalog, outfit);
        SetAccessorySlot(dupe, "headshape", meep.HeadShape);
        SetAccessorySlot(dupe, "eyes", meep.Eyes);
        SetAccessorySlot(dupe, "mouth", meep.Mouth);
        SetAccessorySlot(dupe, "hair", nikola.Hair);
    }

    public static void ApplySuperSaiyanMeepAppearance(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, bool glowAura = true)
    {
        ApplyMeepLook(save, dupe, catalog, SuperOutfit.Gold);
        if (glowAura && !SaveContext.IsBionic(save, dupe) &&
            catalog.GetTraitsFor(null, SaveContext.GetActiveDlcIds(save)).Any(t => t.Id == "GlowStick"))
            AddTrait(dupe, "GlowStick");
    }

    public static void MakeSuperSaiyanMeep(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, int attributeLevel = 1000) =>
        MakeSuperMeep(save, dupe, catalog, new(Level: attributeLevel, Outfit: SuperOutfit.Gold, Glow: true));

    public static void MakeSuperMeep(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, SuperConfig config)
    {
        ApplyMeepLook(save, dupe, catalog, config.Outfit);
        ApplySuper(save, dupe, catalog, config);
    }

    public static GameObjectRecord? SpawnSuperLook(ColonySave save, GameCatalog catalog, SuperConfig config)
    {
        var pool = catalog.GetPersonalitiesFor(SaveContext.OrganicModel, SaveContext.GetActiveDlcIds(save));
        if (pool.Count == 0) throw new InvalidOperationException("No organic personalities available for this save.");
        var chosen = pool[Random.Shared.Next(pool.Count)];
        var dupe = SpawnNewDuplicant(save, catalog, chosen.Id, preferredModel: SaveContext.OrganicModel);
        if (dupe != null) MakeSuperMeep(save, dupe, catalog, config);
        return dupe;
    }

    private static void NameSuperMeep(ColonySave save, GameObjectRecord dupe, GameCatalog catalog)
    {
        string name = $"Super {MeepSpec(catalog, "MEEP").Name}";
        var used = GetDuplicants(save).Where(d => d != dupe).Select(GetName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string candidate = name;
        for (int i = 2; used.Contains(candidate); i++) candidate = $"{name} {i}";
        SetName(dupe, candidate);
    }

    public static GameObjectRecord? SpawnSuperSaiyanMeep(ColonySave save, GameCatalog catalog, SuperConfig? config = null)
    {
        config ??= new(Outfit: SuperOutfit.Gold, Glow: true);
        MeepSpec(catalog, "MEEP");
        MeepSpec(catalog, "NIKOLA");
        OutfitPieces(catalog, config.Outfit);
        var dupe = SpawnNewDuplicant(save, catalog, "MEEP", preferredModel: SaveContext.OrganicModel);
        if (dupe != null)
        {
            MakeSuperMeep(save, dupe, catalog, config);
            NameSuperMeep(save, dupe, catalog);
        }
        return dupe;
    }
}

using System.Text.Json;

namespace OniSave.Host;

public sealed partial class GameCatalog
{
    private const int CacheVersion = 26;

    private static readonly JsonSerializerOptions CacheOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private static GameCatalog? _current;

    public void WriteCache(string path)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var file = new CacheFile
        {
            Version = CacheVersion,
            Amounts = Amounts.ToList(),
            Sicknesses = Sicknesses.ToList(),
            Skills = Skills.ToList(),
            SkillInfos = SkillInfos.Select(s => new SkillFile
            {
                Id = s.Id,
                SkillGroup = s.SkillGroup,
                Hat = s.Hat,
                Tier = s.Tier,
                RequiredDuplicantModel = s.RequiredDuplicantModel,
                RequiredDlcIds = s.RequiredDlcIds.ToList(),
                ForbiddenDlcIds = s.ForbiddenDlcIds.ToList(),
                Deprecated = s.Deprecated,
                PriorSkills = s.PriorSkills,
                GrantingTraits = s.GrantingTraits,
                BaseGamePriorSkills = s.BaseGamePriorSkills,
            }).ToList(),
            SkillGroups = SkillGroups.ToList(),
            Diseases = Diseases.ToList(),
            Tags = Tags.ToList(),
            Personalities = Personalities.ToList(),
            PersonalitySpecs = PersonalitySpecs.Select(p => new PersonalityFile
            {
                Id = p.Id,
                Name = p.Name,
                Gender = p.Gender,
                Model = p.Model,
                RequiredDlcId = p.RequiredDlcId,
                StressTrait = p.StressTrait,
                JoyTrait = p.JoyTrait,
                CongenitalTrait = p.CongenitalTrait,
                HeadShape = p.HeadShape,
                Mouth = p.Mouth,
                SpeechMouth = p.SpeechMouth,
                Neck = p.Neck,
                Eyes = p.Eyes,
                Hair = p.Hair,
                Body = p.Body,
                Belt = p.Belt,
                Cuff = p.Cuff,
                Foot = p.Foot,
                Hand = p.Hand,
                Pelvis = p.Pelvis,
                Leg = p.Leg,
                LegSkin = p.LegSkin,
                ArmSkin = p.ArmSkin,
                ValidStarter = p.ValidStarter,
                Disabled = p.Disabled,
            }).ToList(),
            ChoreGroups = ChoreDefinitions.Values.ToList(),
            Hats = Hats.ToList(),
            Traits = Traits.Select(t => new TraitFile
            {
                Id = t.Id,
                Group = t.Group,
                Label = t.Label,
                RequiredDlcIds = t.RequiredDlcIds?.ToList(),
                ForbiddenDlcIds = t.ForbiddenDlcIds?.ToList(),
            }).ToList(),
            Attributes = Attributes.ToList(),
            Effects = Effects.ToList(),
            Geysers = Geysers.ToList(),
            Techs = Techs.ToList(),
            Prefabs = Prefabs.ToList(),
            Clothing = ClothingItems.Select(c => new ClothingFile { Id = c.Id, AnimFile = c.AnimFile, OutfitType = c.OutfitType, Category = c.Category }).ToList(),
            GeyserSpecs = GeyserSpecs.Select(g => new GeyserSpecFile
            {
                Id = g.Id,
                ElementHash = g.ElementHash,
                TemperatureK = g.TemperatureK,
                MinRatePerCycle = g.MinRatePerCycle,
                MaxRatePerCycle = g.MaxRatePerCycle,
                MaxPressure = g.MaxPressure,
                MinIterationLength = g.MinIterationLength,
                MaxIterationLength = g.MaxIterationLength,
                MinIterationPercent = g.MinIterationPercent,
                MaxIterationPercent = g.MaxIterationPercent,
                MinYearLength = g.MinYearLength,
                MaxYearLength = g.MaxYearLength,
                MinYearPercent = g.MinYearPercent,
                MaxYearPercent = g.MaxYearPercent,
            }).ToList(),
            BionicBoosters = BionicBoosters.ToList(),
            ResourceCategories = new(ResourceCategories),
            EffectModifiers = EffectModifiers.ToList(),
            BuildingSizes = new(BuildingSizes),
            PrefabAnims = _prefabAnims.Select(pair => new LabelFile { Key = pair.Key, Value = pair.Value }).ToList(),
            Machines = Machines.Select(machine => new MachineFile
            {
                TypeName = machine.TypeName,
                Label = machine.Label,
                States = machine.States.ToList(),
            }).ToList(),
            Enums = _enums.Select(pair => new EnumFile
            {
                Name = pair.Key,
                Members = pair.Value.Select(member => new MemberFile { Name = member.Name, Value = member.Value }).ToList(),
            }).ToList(),
            States = _states.Select(pair => new StateFile { Name = pair.Key, Paths = pair.Value.ToList() }).ToList(),
            Labels = _labels.Select(pair => new LabelFile { Key = pair.Key, Value = pair.Value }).ToList(),
        };
        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(file, CacheOptions));
    }

    public static GameCatalog? ReadCache(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            CacheFile? file = JsonSerializer.Deserialize<CacheFile>(File.ReadAllBytes(path), CacheOptions);
            if (file == null || file.Version != CacheVersion
                || file.Amounts == null || file.Amounts.Count == 0
                || file.PersonalitySpecs == null || file.PersonalitySpecs.Count == 0
                || file.SkillInfos == null || file.SkillInfos.Count == 0
                || file.ChoreGroups == null || file.ChoreGroups.Count == 0
                || file.Hats == null || file.Hats.Count == 0)
            {
                return null;
            }

            var enums = new Dictionary<string, EnumMember[]>(StringComparer.Ordinal);
            var shortLists = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (EnumFile entry in file.Enums ?? [])
            {
                if (entry.Name.Length == 0 || entry.Members == null)
                {
                    continue;
                }

                enums[entry.Name] = entry.Members.Select(member => new EnumMember(member.Name, member.Value)).ToArray();
                string shortName = Short(entry.Name);
                if (!shortLists.TryGetValue(shortName, out List<string>? fulls))
                {
                    fulls = [];
                    shortLists[shortName] = fulls;
                }

                fulls.Add(entry.Name);
            }

            var shortEnums = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach ((string shortName, List<string> fulls) in shortLists)
            {
                if (fulls.Count == 1)
                {
                    shortEnums[shortName] = fulls[0];
                }
            }

            var states = new Dictionary<string, string[]>(StringComparer.Ordinal);
            foreach (StateFile entry in file.States ?? [])
            {
                if (entry.Name.Length > 0 && entry.Paths != null)
                {
                    states[entry.Name] = entry.Paths.ToArray();
                }
            }

            var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (LabelFile entry in file.Labels ?? [])
            {
                if (entry.Key.Length > 0 && entry.Value.Length > 0)
                {
                    labels[entry.Key] = entry.Value;
                }
            }

            var prefabAnims = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (LabelFile entry in file.PrefabAnims ?? [])
            {
                if (entry.Key.Length > 0 && entry.Value.Length > 0)
                {
                    prefabAnims[entry.Key] = entry.Value;
                }
            }

            List<SkillInfo> skillInfos = file.SkillInfos.Select(s => new SkillInfo(
                s.Id,
                s.SkillGroup,
                s.Hat,
                s.Tier,
                s.RequiredDuplicantModel,
                s.RequiredDlcIds ?? [],
                s.ForbiddenDlcIds ?? [],
                s.Deprecated) { PriorSkills = s.PriorSkills, BaseGamePriorSkills = s.BaseGamePriorSkills, GrantingTraits = s.GrantingTraits }).ToList();

            List<PersonalityInfo> personalitySpecs = file.PersonalitySpecs.Select(p => new PersonalityInfo(
                p.Id,
                p.Name,
                p.Gender,
                p.Model,
                p.RequiredDlcId,
                p.StressTrait,
                p.JoyTrait,
                p.CongenitalTrait,
                p.HeadShape,
                p.Mouth,
                p.SpeechMouth,
                p.Neck,
                p.Eyes,
                p.Hair,
                p.Body,
                p.Belt,
                p.Cuff,
                p.Foot,
                p.Hand,
                p.Pelvis,
                p.Leg,
                p.LegSkin,
                p.ArmSkin,
                p.ValidStarter,
                p.Disabled)).ToList();

            List<ClothingInfo> clothing = (file.Clothing ?? [])
                .Select(c => new ClothingInfo(c.Id, c.AnimFile, c.OutfitType, c.Category))
                .ToList();

            List<GeyserTypeSpec> geyserSpecs = (file.GeyserSpecs ?? [])
                .Select(g => new GeyserTypeSpec(
                    g.Id,
                    g.ElementHash,
                    g.TemperatureK,
                    g.MinRatePerCycle,
                    g.MaxRatePerCycle,
                    g.MaxPressure,
                    g.MinIterationLength,
                    g.MaxIterationLength,
                    g.MinIterationPercent,
                    g.MaxIterationPercent,
                    g.MinYearLength,
                    g.MaxYearLength,
                    g.MinYearPercent,
                    g.MaxYearPercent))
                .ToList();

            return new GameCatalog(
                file.Amounts,
                file.Sicknesses ?? [],
                file.Skills ?? [],
                file.SkillGroups ?? [],
                file.Diseases ?? [],
                file.Tags ?? [],
                file.Personalities ?? [],
                file.ChoreGroups,
                file.Hats,
                (file.Traits ?? []).Select(t => new TraitInfo(t.Id, t.Group, t.Label, t.RequiredDlcIds, t.ForbiddenDlcIds)).ToList(),
                file.Attributes ?? [],
                file.Effects ?? [],
                file.Geysers ?? [],
                file.Techs ?? [],
                file.Prefabs ?? [],
                (file.Machines ?? []).Select(machine => new MachineInfo(machine.TypeName, machine.Label, machine.States ?? [])).ToList(),
                enums,
                shortEnums,
                states,
                labels,
                skillInfos,
                personalitySpecs,
                clothing,
                prefabAnims,
                geyserSpecs,
                file.BionicBoosters ?? [], file.ResourceCategories, file.EffectModifiers, file.BuildingSizes);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private sealed class CacheFile
    {
        public int Version { get; set; }
        public List<string>? Amounts { get; set; }
        public List<string>? Sicknesses { get; set; }
        public List<string>? Skills { get; set; }
        public List<SkillFile>? SkillInfos { get; set; }
        public List<string>? SkillGroups { get; set; }
        public List<string>? Diseases { get; set; }
        public List<string>? Tags { get; set; }
        public List<string>? Personalities { get; set; }
        public List<PersonalityFile>? PersonalitySpecs { get; set; }
        public List<ChoreInfo>? ChoreGroups { get; set; }
        public List<string>? Hats { get; set; }
        public List<TraitFile>? Traits { get; set; }
        public List<string>? Attributes { get; set; }
        public List<string>? Effects { get; set; }
        public List<string>? Geysers { get; set; }
        public List<string>? Techs { get; set; }
        public List<PrefabInfo>? Prefabs { get; set; }
        public List<ClothingFile>? Clothing { get; set; }
        public List<GeyserSpecFile>? GeyserSpecs { get; set; }
        public Dictionary<string, BuildingSize>? BuildingSizes { get; set; }
        public List<EffectModifier>? EffectModifiers { get; set; }
        public Dictionary<string, string>? ResourceCategories { get; set; }
        public List<string>? BionicBoosters { get; set; }
        public List<LabelFile>? PrefabAnims { get; set; }
        public List<MachineFile>? Machines { get; set; }
        public List<EnumFile>? Enums { get; set; }
        public List<StateFile>? States { get; set; }
        public List<LabelFile>? Labels { get; set; }
    }

    private sealed class SkillFile
    {
        public string[] PriorSkills { get; set; } = [];
        public string[] GrantingTraits { get; set; } = [];
        public string[]? BaseGamePriorSkills { get; set; }
        public string Id { get; set; } = "";
        public string SkillGroup { get; set; } = "";
        public string Hat { get; set; } = "";
        public int Tier { get; set; }
        public string RequiredDuplicantModel { get; set; } = "Minion";
        public List<string>? RequiredDlcIds { get; set; }
        public List<string>? ForbiddenDlcIds { get; set; }
        public bool Deprecated { get; set; }
    }

    private sealed class PersonalityFile
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Gender { get; set; } = "";
        public string Model { get; set; } = "Minion";
        public string RequiredDlcId { get; set; } = "";
        public string StressTrait { get; set; } = "";
        public string JoyTrait { get; set; } = "";
        public string CongenitalTrait { get; set; } = "";
        public int HeadShape { get; set; }
        public int Mouth { get; set; }
        public int SpeechMouth { get; set; }
        public int Neck { get; set; }
        public int Eyes { get; set; }
        public int Hair { get; set; }
        public int Body { get; set; }
        public int Belt { get; set; }
        public int Cuff { get; set; }
        public int Foot { get; set; }
        public int Hand { get; set; }
        public int Pelvis { get; set; }
        public int Leg { get; set; }
        public int LegSkin { get; set; }
        public int ArmSkin { get; set; }
        public bool ValidStarter { get; set; }
        public bool Disabled { get; set; }
    }

    private sealed class ClothingFile
    {
        public string Id { get; set; } = "";
        public string AnimFile { get; set; } = "";
        public string OutfitType { get; set; } = "";
        public string Category { get; set; } = "";
    }

    private sealed class GeyserSpecFile
    {
        public string Id { get; set; } = "";
        public int ElementHash { get; set; }
        public float TemperatureK { get; set; }
        public float MinRatePerCycle { get; set; }
        public float MaxRatePerCycle { get; set; }
        public float MaxPressure { get; set; }
        public float MinIterationLength { get; set; }
        public float MaxIterationLength { get; set; }
        public float MinIterationPercent { get; set; }
        public float MaxIterationPercent { get; set; }
        public float MinYearLength { get; set; }
        public float MaxYearLength { get; set; }
        public float MinYearPercent { get; set; }
        public float MaxYearPercent { get; set; }
    }

    private sealed class TraitFile
    {
        public string Id { get; set; } = "";
        public string Group { get; set; } = "";
        public string Label { get; set; } = "";
        public List<string>? RequiredDlcIds { get; set; }
        public List<string>? ForbiddenDlcIds { get; set; }
    }

    private sealed class LabelFile
    {
        public string Key { get; set; } = "";
        public string Value { get; set; } = "";
    }

    private sealed class MachineFile
    {
        public string TypeName { get; set; } = "";
        public string Label { get; set; } = "";
        public List<string>? States { get; set; }
    }

    private sealed class EnumFile
    {
        public string Name { get; set; } = "";
        public List<MemberFile>? Members { get; set; }
    }

    private sealed class MemberFile
    {
        public string Name { get; set; } = "";
        public int Value { get; set; }
    }

    private sealed class StateFile
    {
        public string Name { get; set; } = "";
        public List<string>? Paths { get; set; }
    }
}

using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace OniSave.Host;

/// <summary>
/// The closed sets this install actually defines: amount ids, sickness ids, skills,
/// enums, tags, and state-machine states. Read from the managed assemblies.
/// Metadata scans are supplemented by selected static tuning fields from the local install.
/// </summary>
public sealed partial class GameCatalog
{
    private readonly Dictionary<string, EnumMember[]> _enums;
    private readonly Dictionary<string, string> _enumShort;
    private readonly Dictionary<string, string[]> _states;
    private readonly Dictionary<string, string> _labels;
    private readonly Dictionary<string, SkillInfo> _skillsById;
    private readonly Dictionary<string, PersonalityInfo> _personalitiesById;
    private readonly Dictionary<string, ClothingInfo> _clothingById;
    private readonly Dictionary<string, GeyserTypeSpec> _geyserSpecsById;
    private readonly Dictionary<string, string> _prefabAnims;
    private readonly HashSet<string> _effectSet;

    private GameCatalog(
        IReadOnlyList<string> amounts,
        IReadOnlyList<string> sicknesses,
        IReadOnlyList<string> skills,
        IReadOnlyList<string> skillGroups,
        IReadOnlyList<string> diseases,
        IReadOnlyList<string> tags,
        IReadOnlyList<string> personalities,
        IReadOnlyList<string> choreGroups,
        IReadOnlyList<string> hats,
        IReadOnlyList<TraitInfo> traits,
        IReadOnlyList<string> attributes,
        IReadOnlyList<string> effects,
        IReadOnlyList<string> geysers,
        IReadOnlyList<string> techs,
        IReadOnlyList<PrefabInfo> prefabs,
        IReadOnlyList<MachineInfo> machines,
        Dictionary<string, EnumMember[]> enums,
        Dictionary<string, string> enumShort,
        Dictionary<string, string[]> states,
        Dictionary<string, string> labels,
        IReadOnlyList<SkillInfo>? skillInfos = null,
        IReadOnlyList<PersonalityInfo>? personalitySpecs = null,
        IReadOnlyList<ClothingInfo>? clothingItems = null,
        Dictionary<string, string>? prefabAnims = null,
        IReadOnlyList<GeyserTypeSpec>? geyserSpecs = null,
        IReadOnlyList<string>? bionicBoosters = null, Dictionary<string, string>? resourceCategories = null,
        List<EffectModifier>? modifiers = null, Dictionary<string, BuildingSize>? sizes = null)
    {
        Amounts = amounts;
        Sicknesses = sicknesses;
        SkillInfos = skillInfos ?? [];
        _skillsById = SkillInfos.ToDictionary(s => s.Id, StringComparer.Ordinal);
        Skills = skills;
        SkillGroups = skillGroups;
        Diseases = diseases;
        Tags = tags;
        PersonalitySpecs = personalitySpecs ?? [];
        _personalitiesById = PersonalitySpecs.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
        Personalities = PersonalitySpecs.Count > 0
            ? PersonalitySpecs.Where(p => !p.Disabled).Select(p => p.Id).OrderBy(id => id, StringComparer.Ordinal).ToArray()
            : personalities;
        ChoreGroups = choreGroups;
        Hats = hats;
        Traits = traits;
        TraitIds = traits.Select(t => t.Id).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        GoodTraits = traits.Where(t => t.Group == "Good").Select(t => t.Id).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        BadTraits = traits.Where(t => t.Group == "Bad").Select(t => t.Id).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        JoyTraits = traits.Where(t => t.Group == "Joy").Select(t => t.Id).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        StressTraits = traits.Where(t => t.Group == "Stress").Select(t => t.Id).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        GeneTraits = traits.Where(t => t.Group is "Gene" or "Need" or "Special").Select(t => t.Id).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        BionicBugTraits = traits.Where(t => t.Group == "BionicBug").Select(t => t.Id).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        Attributes = attributes;
        EffectModifiers = modifiers ?? [];
        Effects = effects.Concat(EffectModifiers.Select(m => m.Id)).Distinct().Order(StringComparer.Ordinal).ToArray();
        _effectSet = new HashSet<string>(Effects, StringComparer.Ordinal);
        Geysers = geysers;
        Techs = techs;
        Prefabs = prefabs;
        _byPrefab = prefabs.ToDictionary(p => p.Id, StringComparer.Ordinal);
        ResourceCategories = resourceCategories ?? [];
        BuildingSizes = sizes ?? [];
        ItemGroups = prefabs.SelectMany(p => p.Groups ?? [p.Category]).Distinct()
            .OrderBy(g => g switch { "Food" => 0, "Ingredients" => 1, "Medical Supplies" => 2, _ => 3 })
            .ThenBy(g => g, StringComparer.Ordinal).ToArray();
        ClothingItems = clothingItems ?? [];
        _clothingById = ClothingItems.ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);
        GeyserSpecs = geyserSpecs ?? [];
        _geyserSpecsById = GeyserSpecs.ToDictionary(g => g.Id, StringComparer.OrdinalIgnoreCase);
        BionicBoosters = bionicBoosters ?? [];
        _prefabAnims = prefabAnims ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var roles = new List<string>();
        if (!skills.Contains("NoRole", StringComparer.Ordinal))
        {
            roles.Add("NoRole");
        }

        roles.AddRange(skills);
        Roles = roles;
        Machines = machines;
        _enums = enums;
        _enumShort = enumShort;
        _states = states;
        _labels = labels;
    }

    public IReadOnlyList<string> Amounts { get; }

    public IReadOnlyList<string> Sicknesses { get; }

    public IReadOnlyList<string> Skills { get; }

    public IReadOnlyList<SkillInfo> SkillInfos { get; }

    public IReadOnlyList<string> SkillGroups { get; }

    public IReadOnlyList<string> Diseases { get; }

    public IReadOnlyList<string> Tags { get; }

    public IReadOnlyList<string> Personalities { get; }

    public IReadOnlyList<PersonalityInfo> PersonalitySpecs { get; }

    public IReadOnlyList<string> ChoreGroups { get; }

    public IReadOnlyList<string> Hats { get; }

    public IReadOnlyList<TraitInfo> Traits { get; }

    public IReadOnlyList<string> TraitIds { get; }

    public IReadOnlyList<string> GoodTraits { get; }

    public IReadOnlyList<string> BadTraits { get; }

    public IReadOnlyList<string> JoyTraits { get; }

    public IReadOnlyList<string> StressTraits { get; }

    public IReadOnlyList<string> GeneTraits { get; }

    public IReadOnlyList<string> BionicBugTraits { get; }

    public IReadOnlyList<string> Attributes { get; }

    public IReadOnlyList<string> Effects { get; }

    public IReadOnlyList<string> Geysers { get; }

    public IReadOnlyList<string> Techs { get; }

    public IReadOnlyList<PrefabInfo> Prefabs { get; }
    private readonly Dictionary<string, PrefabInfo> _byPrefab;
    public PrefabInfo Prefab(string id) => _byPrefab.GetValueOrDefault(id);
    public IReadOnlyDictionary<string, BuildingSize> BuildingSizes { get; }
    public IReadOnlyDictionary<string, string> ResourceCategories { get; }
    public IReadOnlyList<string> ItemGroups { get; }

    public IReadOnlyList<ClothingInfo> ClothingItems { get; }

    public IReadOnlyList<GeyserTypeSpec> GeyserSpecs { get; }

    public IReadOnlyList<string> BionicBoosters { get; }

    public IReadOnlyDictionary<string, string> PrefabAnims => _prefabAnims;

    /// <summary>Skill ids, with <c>NoRole</c> first. That string is the save's empty job.</summary>
    public IReadOnlyList<string> Roles { get; }

    public IReadOnlyList<MachineInfo> Machines { get; }

    public IReadOnlyDictionary<string, string> Labels => _labels;

    public bool HasEffect(string effectId) => _effectSet.Contains(effectId);

    public bool TryGetSkill(string id, out SkillInfo info) => _skillsById.TryGetValue(id, out info);

    public bool TryGetPersonality(string id, out PersonalityInfo info) => _personalitiesById.TryGetValue(id, out info);

    public bool TryGetClothing(string id, out ClothingInfo info) => _clothingById.TryGetValue(id, out info);

    public bool TryGetGeyserSpec(string id, out GeyserTypeSpec spec) => _geyserSpecsById.TryGetValue(id, out spec);

    public bool TryGetPrefabAnim(string prefabId, out string animStem) => _prefabAnims.TryGetValue(prefabId, out animStem!);

    public static bool IsDlcAllowed(
        IReadOnlyList<string>? requiredDlcIds,
        IReadOnlyList<string>? forbiddenDlcIds,
        IReadOnlySet<string>? activeDlcs)
    {
        if (activeDlcs == null)
        {
            return true;
        }

        if (requiredDlcIds != null)
        {
            foreach (string req in requiredDlcIds)
            {
                if (!string.IsNullOrEmpty(req) && !activeDlcs.Contains(req))
                {
                    return false;
                }
            }
        }

        if (forbiddenDlcIds != null)
        {
            foreach (string forbid in forbiddenDlcIds)
            {
                if (!string.IsNullOrEmpty(forbid) && activeDlcs.Contains(forbid))
                {
                    return false;
                }
            }
        }

        return true;
    }

    public IReadOnlyList<SkillInfo> GetSkillsFor(string duplicantModel, IReadOnlySet<string>? activeDlcs)
    {
        string model = string.IsNullOrWhiteSpace(duplicantModel) ? "Minion" : duplicantModel;
        if (SkillInfos.Count > 0)
        {
            return SkillInfos
                .Where(s => !s.Deprecated
                    && (string.IsNullOrEmpty(s.RequiredDuplicantModel) || s.RequiredDuplicantModel.Equals(model, StringComparison.OrdinalIgnoreCase))
                    && IsDlcAllowed(s.RequiredDlcIds, s.ForbiddenDlcIds, activeDlcs))
                .Select(s => s.BaseGamePriorSkills != null && activeDlcs != null && !activeDlcs.Contains("EXPANSION1_ID")
                    ? s with { PriorSkills = s.BaseGamePriorSkills } : s)
                .ToList();
        }

        return Skills
            .Where(id => model.Equals("BionicMinion", StringComparison.OrdinalIgnoreCase) || !id.StartsWith("Bionics", StringComparison.OrdinalIgnoreCase))
            .Select(id => new SkillInfo(id, "", "", 0, model, [], [], false))
            .ToList();
    }

    public IReadOnlyList<PersonalityInfo> GetPersonalitiesFor(string duplicantModel, IReadOnlySet<string>? activeDlcs)
    {
        string model = string.IsNullOrWhiteSpace(duplicantModel) ? "Minion" : duplicantModel;
        return PersonalitySpecs
            .Where(p => !p.Disabled
                && p.Model.Equals(model, StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrEmpty(p.RequiredDlcId) || activeDlcs == null || activeDlcs.Contains(p.RequiredDlcId)))
            .ToList();
    }

    public IReadOnlyList<TraitInfo> GetTraitsFor(string? group, IReadOnlySet<string>? activeDlcs)
    {
        return Traits
            .Where(t => (group == null || t.Group.Equals(group, StringComparison.OrdinalIgnoreCase))
                && IsDlcAllowed(t.RequiredDlcIds, t.ForbiddenDlcIds, activeDlcs))
            .ToList();
    }

    public string LabelOf(string id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return "";
        }

        if (_labels.TryGetValue(id, out string? label) && !string.IsNullOrWhiteSpace(label))
        {
            return label;
        }

        if (_labels.TryGetValue(id.ToUpperInvariant(), out label) && !string.IsNullOrWhiteSpace(label))
        {
            return label;
        }

        return id;
    }

    public string DisplayOf(string id)
    {
        string label = LabelOf(id);
        return string.Equals(label, id, StringComparison.OrdinalIgnoreCase) ? id : $"{label} ({id})";
    }

    public static GameCatalog Load(string? install = null)
    {
        if (_current != null && install == null)
        {
            return _current;
        }

        GameCatalog catalog = ReadInstall(install);
        if (install == null)
        {
            _current = catalog;
        }

        return catalog;
    }

    /// <summary>
    /// Reads the assemblies again and keeps the result for later <see cref="Load()"/> calls.
    /// </summary>
    public static GameCatalog LoadFresh(string install)
    {
        GameCatalog catalog = ReadInstall(install);
        _current = catalog;
        return catalog;
    }

    public static void Use(GameCatalog catalog)
    {
        _current = catalog;
    }

    private static GameCatalog ReadInstall(string? install)
    {
        install ??= GameAssemblies.FindInstall();
        if (install == null)
        {
            return Empty();
        }

        string managed = Path.Combine(install, "OxygenNotIncluded_Data", "Managed");
        if (!File.Exists(Path.Combine(managed, "Assembly-CSharp.dll"))) return Empty();
        var scan = new Scan();
        foreach (string file in new[] { "Assembly-CSharp.dll", "Assembly-CSharp-firstpass.dll" })
        {
            string path = Path.Combine(managed, file);
            if (File.Exists(path))
            {
                scan.Read(path);
            }
        }

        var (personalities, labels, fullStrings) = ReadStrings(install);
        List<TraitInfo> reflectionTraits = ReadReflectionTraits(install, labels);
        List<PrefabInfo> reflectionPrefabs = ReadReflectionPrefabs(install);
        var sizes = new Dictionary<string, BuildingSize>(StringComparer.Ordinal);
        var resourceCategories = ReadItemMetadata(install, reflectionPrefabs, fullStrings, labels, sizes);
        List<PersonalityInfo> personalitySpecs = ReadPersonalitiesFromAssets(install);
        var (skillInfos, clothingItems, prefabAnims, geyserSpecs, bionicBoosters) = ReadStructuredMetadata(install, labels, fullStrings);
        return scan.Finish(personalities, labels, reflectionTraits, reflectionPrefabs, skillInfos, personalitySpecs, clothingItems, prefabAnims, geyserSpecs, bionicBoosters, resourceCategories, ReadEffectModifiers(install), sizes);
    }

    private static List<PrefabInfo> ReadReflectionPrefabs(string install)
    {
        var results = new List<PrefabInfo>();
        try
        {
            GameAssemblies assemblies = GameAssemblies.Load(install);
            Type? iEntity = assemblies.Game.GetType("IEntityConfig");
            Type? iMulti = assemblies.Game.GetType("IMultiEntityConfig");
            Type? iEquip = assemblies.Game.GetType("IEquipmentConfig");
            var seen = new HashSet<string>(StringComparer.Ordinal);

            void AddPrefab(string? id, string category)
            {
                if (!string.IsNullOrWhiteSpace(id)
                    && id.Length <= 64
                    && !id.EndsWith("BaseTrait", StringComparison.Ordinal)
                    && !id.StartsWith("ClusterMap", StringComparison.Ordinal)
                    && !id.StartsWith("HarvestableSpacePOI", StringComparison.Ordinal)
                    && !id.StartsWith("ArtifactSpacePOI", StringComparison.Ordinal)
                    && id is not ("SaveGame" or "Asteroid" or "MinionAssignablesProxy")
                    && seen.Add(id))
                {
                    results.Add(new PrefabInfo(id, category));
                }
            }

            foreach (Type t in assemblies.Game.GetTypes())
            {
                if (t.IsAbstract || t.IsInterface)
                {
                    continue;
                }

                bool isEnt = iEntity?.IsAssignableFrom(t) == true;
                bool isMul = iMulti?.IsAssignableFrom(t) == true;
                bool isEq = iEquip?.IsAssignableFrom(t) == true;
                if (!isEnt && !isMul && !isEq)
                {
                    continue;
                }

                System.Reflection.FieldInfo[] fields = t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                bool hasEgg = fields.Any(f => f.Name.Contains("EGG_ID", StringComparison.OrdinalIgnoreCase));
                bool hasSeed = fields.Any(f => f.Name.Contains("SEED_ID", StringComparison.OrdinalIgnoreCase));
                bool hasFood = fields.Any(f => f.FieldType.Name.Contains("FoodInfo", StringComparison.Ordinal));
                bool hasMed = fields.Any(f => f.FieldType.Name.Contains("MedicineInfo", StringComparison.Ordinal));

                string baseCat = isEq ? "Equipment / Suit"
                    : hasFood ? "Food"
                    : hasMed ? "Medicine"
                    : (hasEgg || t.Name.StartsWith("Baby", StringComparison.Ordinal)) ? "Critter"
                    : hasSeed ? "Plant"
                    : t.Name.EndsWith("CometConfig", StringComparison.Ordinal) ? "Comet / Meteor"
                    : t.Name.Contains("Artifact", StringComparison.Ordinal) || t.Name.Contains("Keepsake", StringComparison.Ordinal) ? "Artifact"
                    : "Item / Entity";

                foreach (System.Reflection.FieldInfo f in fields)
                {
                    if (f.FieldType != typeof(string))
                    {
                        continue;
                    }

                    if (!f.Name.Equals("ID", StringComparison.OrdinalIgnoreCase)
                        && !f.Name.EndsWith("_ID", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (f.Name.Contains("TRAIT", StringComparison.OrdinalIgnoreCase)
                        || f.Name.Contains("ANIM", StringComparison.OrdinalIgnoreCase)
                        || f.Name.Contains("DESC", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string? val = null;
                    if (f.IsLiteral)
                    {
                        val = f.GetRawConstantValue() as string;
                    }
                    else
                    {
                        try
                        {
                            val = f.GetValue(null) as string;
                        }
                        catch
                        {
                        }
                    }

                    string cat = f.Name.Contains("EGG", StringComparison.OrdinalIgnoreCase) ? "Critter Egg"
                        : f.Name.Contains("SEED", StringComparison.OrdinalIgnoreCase) ? "Plant Seed"
                        : baseCat;
                    AddPrefab(val, cat);
                }
            }
        }
        catch (Exception)
        {
        }

        return results
            .OrderBy(p => p.Category, StringComparer.Ordinal)
            .ThenBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<TraitInfo> ReadReflectionTraits(string install, Dictionary<string, string> labels)
    {
        var results = new List<TraitInfo>();
        try
        {
            GameAssemblies assemblies = GameAssemblies.Load(install);
            Type? dupStats = assemblies.Game.GetType("TUNING.DUPLICANTSTATS");
            if (dupStats == null)
            {
                return results;
            }

            (string Field, string Group)[] groups =
            [
                ("GOODTRAITS", "Good"),
                ("BADTRAITS", "Bad"),
                ("JOYTRAITS", "Joy"),
                ("STRESSTRAITS", "Stress"),
                ("GENESHUFFLERTRAITS", "Gene"),
                ("NEEDTRAITS", "Need"),
                ("CONGENITALTRAITS", "Congenital"),
                ("SPECIALTRAITS", "Special"),
                ("BIONICBUGTRAITS", "BionicBug"),
                ("BIONICUPGRADETRAITS", "BionicUpgrade"),
            ];

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach ((string fieldName, string group) in groups)
            {
                System.Reflection.FieldInfo? field = dupStats.GetField(fieldName, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (field?.GetValue(null) is not System.Collections.IEnumerable list)
                {
                    continue;
                }

                foreach (object? item in list)
                {
                    if (item == null)
                    {
                        continue;
                    }

                    System.Reflection.FieldInfo? idField = item.GetType().GetField("id", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                    if (idField?.GetValue(item) is string id && id.Length > 0 && id != "None" && seen.Add(id))
                    {
                        string label = labels.TryGetValue(id.ToUpperInvariant(), out string? found) ? found : id;
                        string[]? reqDlc = item.GetType().GetField("requiredDlcIds", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)?.GetValue(item) as string[];
                        string[]? forbidDlc = item.GetType().GetField("forbiddenDlcIds", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)?.GetValue(item) as string[];
                        results.Add(new TraitInfo(id, group, label, reqDlc, forbidDlc));
                    }
                }
            }
        }
        catch (Exception)
        {
        }

        return results;
    }

    /// <summary>
    /// Reads personality ids and human-readable display names from the install's string table.
    /// </summary>
    private static (IReadOnlyList<string> Personalities, Dictionary<string, string> Labels, Dictionary<string, string> FullStrings) ReadStrings(string install)
    {
        string path = Path.Combine(install, "OxygenNotIncluded_Data", "StreamingAssets", "strings", "strings_template.pot");
        var fullStrings = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!File.Exists(path))
        {
            return ([], new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), fullStrings);
        }

        const string personalityPrefix = "STRINGS.DUPLICANTS.PERSONALITIES.";
        const string nameSuffix = ".NAME\"";
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        string[] prefixes =
        [
            "STRINGS.DUPLICANTS.TRAITS.",
            "STRINGS.DUPLICANTS.ROLES.",
            "STRINGS.DUPLICANTS.ATTRIBUTES.",
            "STRINGS.DUPLICANTS.DISEASES.",
            "STRINGS.DUPLICANTS.MODIFIERS.",
            "STRINGS.CREATURES.SPECIES.GEYSER.",
            "STRINGS.CREATURES.SPECIES.SEEDS.",
            "STRINGS.CREATURES.SPECIES.",
            "STRINGS.ITEMS.FOOD.",
            "STRINGS.ITEMS.INGREDIENTS.",
            "STRINGS.ITEMS.INDUSTRIAL_PRODUCTS.",
            "STRINGS.ITEMS.PILLS.",
            "STRINGS.ITEMS.RADIATION.",
            "STRINGS.ITEMS.BIONIC_BOOSTERS.",
            "STRINGS.ITEMS.",
            "STRINGS.EQUIPMENT.PREFABS.",
            "STRINGS.BUILDINGS.PREFABS.",
            "STRINGS.RESEARCH.TECHS.",
            "STRINGS.ELEMENTS.",
        ];

        string? pendingKey = null;
        string? pendingFullKey = null;
        foreach (string line in File.ReadLines(path))
        {
            int pAt = line.IndexOf(personalityPrefix, StringComparison.Ordinal);
            if (pAt >= 0)
            {
                int start = pAt + personalityPrefix.Length;
                int end = line.IndexOf(".NAME", start, StringComparison.Ordinal);
                if (end > start)
                {
                    string id = line[start..end];
                    if (id.Length is > 0 and <= 40
                        && id.All(ch => char.IsLetterOrDigit(ch) || ch == '_')
                        && id is not ("HIGBY" or "MAYA" or "KAI" or "MINNOW" or "SENA" or "JORGE"
                            or "CHIP" or "EDWIREDO" or "GIZMO" or "SONYAR" or "STEELA" or "ULTI"))
                    {
                        ids.Add(id);
                    }
                }
            }

            if (line.StartsWith("msgctxt \"STRINGS.MISC.TAGS.", StringComparison.Ordinal))
            {
                pendingFullKey = line[9..^1];
            }
            else if (line.StartsWith("msgctxt \"", StringComparison.Ordinal) && line.EndsWith(nameSuffix, StringComparison.Ordinal))
            {
                string ctx = line[9..^1];
                if (ctx.StartsWith("STRINGS.ITEMS.FOOD.", StringComparison.Ordinal)
                    || ctx.StartsWith("STRINGS.BLUEPRINTS.", StringComparison.Ordinal)
                    || ctx.StartsWith("STRINGS.EQUIPMENT.PREFABS.CLOTHING_", StringComparison.Ordinal)
                    || ctx.StartsWith("STRINGS.EQUIPMENT.PREFABS.ATMO_SUIT", StringComparison.Ordinal)
                    || ctx.StartsWith("STRINGS.EQUIPMENT.PREFABS.JET_SUIT", StringComparison.Ordinal))
                {
                    pendingFullKey = ctx;
                }

                foreach (string prefix in prefixes)
                {
                    int idx = line.IndexOf(prefix, StringComparison.Ordinal);
                    if (idx >= 0)
                    {
                        int start = idx + prefix.Length;
                        int end = line.Length - nameSuffix.Length;
                        if (end > start)
                        {
                            string token = line[start..end];
                            if (!token.Contains('.'))
                            {
                                pendingKey = token;
                            }
                        }

                        break;
                    }
                }
            }
            else if ((pendingKey != null || pendingFullKey != null) && line.StartsWith("msgid \"", StringComparison.Ordinal) && line.EndsWith("\"", StringComparison.Ordinal))
            {
                string raw = line[7..^1];
                string clean = StripMarkup(raw);
                if (clean.Length > 0)
                {
                    if (pendingKey != null && !labels.ContainsKey(pendingKey))
                    {
                        labels[pendingKey] = clean;
                    }

                    if (pendingFullKey != null && !fullStrings.ContainsKey(pendingFullKey))
                    {
                        fullStrings[pendingFullKey] = clean;
                    }
                }

                pendingKey = null;
                pendingFullKey = null;
            }
        }

        return (ids.OrderBy(id => id, StringComparer.Ordinal).ToArray(), labels, fullStrings);
    }

    private static string StripMarkup(string text)
    {
        text = text.Replace("\\\"", "\"", StringComparison.Ordinal);
        var sb = new System.Text.StringBuilder(text.Length);
        bool inTag = false;
        foreach (char ch in text)
        {
            if (ch == '<')
            {
                inTag = true;
            }
            else if (ch == '>')
            {
                inTag = false;
            }
            else if (!inTag)
            {
                sb.Append(ch);
            }
        }

        return sb.ToString().Trim();
    }

    public bool TryGetEnum(string typeName, out IReadOnlyList<EnumMember> members)
    {
        members = [];
        string key = Normalize(typeName);
        if (key.Length == 0)
        {
            return false;
        }

        if (_enums.TryGetValue(key, out EnumMember[]? found))
        {
            members = found;
            return true;
        }

        string shortName = Short(key);
        if (_enumShort.TryGetValue(shortName, out string? full) && _enums.TryGetValue(full, out found))
        {
            members = found;
            return true;
        }

        return false;
    }

    public bool TryGetStates(string typeName, out IReadOnlyList<string> states)
    {
        states = [];
        string key = Normalize(typeName);
        if (key.Length == 0)
        {
            return false;
        }

        if (_states.TryGetValue(key, out string[]? found))
        {
            states = found;
            return true;
        }

        string shortName = Short(key);
        foreach ((string name, string[] paths) in _states)
        {
            if (Short(name) == shortName)
            {
                states = paths;
                return true;
            }
        }

        return false;
    }

    private static GameCatalog Empty()
    {
        return new GameCatalog([], [], [], [], [], [], [], [], [], [], [], [], [], [], [], [], [], [], [], []);
    }

    private static string Normalize(string typeName)
    {
        string key = typeName.Trim();
        int comma = key.IndexOf(',');
        if (comma > 0)
        {
            key = key[..comma].Trim();
        }

        return key;
    }

    private static string Short(string name)
    {
        int cut = Math.Max(name.LastIndexOf('+'), name.LastIndexOf('.'));
        return cut >= 0 && cut < name.Length - 1 ? name[(cut + 1)..] : name;
    }

    private sealed class Scan
    {
        private readonly HashSet<string> _amounts = new(StringComparer.Ordinal);
        private readonly HashSet<string> _sicknesses = new(StringComparer.Ordinal);
        private readonly HashSet<string> _skills = new(StringComparer.Ordinal);
        private readonly HashSet<string> _skillGroups = new(StringComparer.Ordinal);
        private readonly HashSet<string> _diseases = new(StringComparer.Ordinal);
        private readonly HashSet<string> _tags = new(StringComparer.Ordinal);
        private readonly HashSet<string> _choreGroups = new(StringComparer.Ordinal);
        private readonly HashSet<string> _hats = new(StringComparer.Ordinal);
        private readonly HashSet<string> _traits = new(StringComparer.Ordinal);
        private readonly HashSet<string> _attributes = new(StringComparer.Ordinal);
        private readonly HashSet<string> _effects = new(StringComparer.Ordinal);
        private readonly HashSet<string> _geysers = new(StringComparer.Ordinal);
        private readonly HashSet<string> _techs = new(StringComparer.Ordinal);
        private readonly Dictionary<string, EnumMember[]> _enums = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _enumShort = new(StringComparer.Ordinal);
        private readonly List<MachineInfo> _machines = [];
        private readonly Dictionary<string, string[]> _states = new(StringComparer.Ordinal);

        public void Read(string path)
        {
            using var stream = File.OpenRead(path);
            using var pe = new PEReader(stream);
            MetadataReader reader = pe.GetMetadataReader();
            var types = new Dictionary<TypeDefinitionHandle, TypeFacts>();
            foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
            {
                types[handle] = TypeFacts.Read(reader, handle);
            }

            foreach (TypeDefinitionHandle handle in types.Keys.ToArray())
            {
                TypeFacts facts = types[handle];
                string? baseName = TypeHandleName(reader, reader.GetTypeDefinition(handle).BaseType, types);
                if (baseName != facts.BaseName)
                {
                    types[handle] = facts with { BaseName = baseName };
                }
            }

            ReadEnums(reader, types);
            ReadConstants(reader, types);
            ReadMachines(reader, types);
            ReadCalls(reader, pe, types);
        }

        public GameCatalog Finish(
            IReadOnlyList<string> personalities,
            Dictionary<string, string> labels,
            List<TraitInfo> reflectionTraits,
            List<PrefabInfo> reflectionPrefabs,
            List<SkillInfo> skillInfos,
            List<PersonalityInfo> personalitySpecs,
            List<ClothingInfo> clothingItems,
            Dictionary<string, string> prefabAnims,
            List<GeyserTypeSpec> geyserSpecs,
            List<string> bionicBoosters, Dictionary<string, string> resourceCategories, List<EffectModifier> modifiers, Dictionary<string, BuildingSize> sizes)
        {
            var shortEnums = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach ((string shortName, List<string> fulls) in _enumShort)
            {
                if (fulls.Count == 1)
                {
                    shortEnums[shortName] = fulls[0];
                }
            }

            var traits = new List<TraitInfo>(reflectionTraits);
            var seenTraits = new HashSet<string>(traits.Select(t => t.Id), StringComparer.Ordinal);
            foreach (string id in Sorted(_traits))
            {
                if (id != "None" && seenTraits.Add(id))
                {
                    string label = labels.TryGetValue(id.ToUpperInvariant(), out string? found) ? found : id;
                    traits.Add(new TraitInfo(id, "Other", label));
                }
            }

            List<PrefabInfo> enrichedPrefabs = reflectionPrefabs
                .Select(p => prefabAnims.TryGetValue(p.Id, out string? anim) ? p with { AnimName = anim } : p)
                .ToList();

            return new GameCatalog(
                Sorted(_amounts),
                Sorted(_sicknesses),
                Sorted(_skills),
                Sorted(_skillGroups),
                Sorted(_diseases),
                Sorted(_tags),
                personalities,
                Sorted(_choreGroups),
                Sorted(_hats),
                traits,
                Sorted(_attributes),
                Sorted(_effects),
                Sorted(_geysers),
                Sorted(_techs),
                enrichedPrefabs,
                _machines.OrderBy(machine => machine.Label, StringComparer.Ordinal).ToList(),
                _enums,
                shortEnums,
                _states,
                labels,
                skillInfos,
                personalitySpecs,
                clothingItems,
                prefabAnims,
                geyserSpecs,
                bionicBoosters, resourceCategories, modifiers, sizes);
        }

        private void ReadEnums(MetadataReader reader, Dictionary<TypeDefinitionHandle, TypeFacts> types)
        {
            foreach ((TypeDefinitionHandle handle, TypeFacts facts) in types)
            {
                if (facts.BaseName != "System.Enum" || _enums.ContainsKey(facts.FullName))
                {
                    continue;
                }

                TypeDefinition type = reader.GetTypeDefinition(handle);
                var members = new List<EnumMember>();
                foreach (FieldDefinitionHandle fieldHandle in type.GetFields())
                {
                    FieldDefinition field = reader.GetFieldDefinition(fieldHandle);
                    string name = reader.GetString(field.Name);
                    if (name == "value__" || field.GetDefaultValue().IsNil)
                    {
                        continue;
                    }

                    Constant constant = reader.GetConstant(field.GetDefaultValue());
                    if (!TryConstantInt(reader, constant, out int value))
                    {
                        continue;
                    }

                    members.Add(new EnumMember(name, value));
                }

                if (members.Count == 0)
                {
                    continue;
                }

                members.Sort((left, right) => left.Value != right.Value ? left.Value.CompareTo(right.Value) : string.CompareOrdinal(left.Name, right.Name));
                _enums[facts.FullName] = members.ToArray();
                if (!_enumShort.TryGetValue(facts.ShortName, out List<string>? fulls))
                {
                    fulls = [];
                    _enumShort[facts.ShortName] = fulls;
                }

                fulls.Add(facts.FullName);
            }
        }

        private void ReadConstants(MetadataReader reader, Dictionary<TypeDefinitionHandle, TypeFacts> types)
        {
            foreach ((TypeDefinitionHandle handle, TypeFacts facts) in types)
            {
                string? kind = ResourceKind(facts, types);
                if (kind == null)
                {
                    continue;
                }

                TypeDefinition type = reader.GetTypeDefinition(handle);
                foreach (FieldDefinitionHandle fieldHandle in type.GetFields())
                {
                    FieldDefinition field = reader.GetFieldDefinition(fieldHandle);
                    if (reader.GetString(field.Name) != "ID" || field.GetDefaultValue().IsNil)
                    {
                        continue;
                    }

                    Constant constant = reader.GetConstant(field.GetDefaultValue());
                    if (constant.TypeCode != ConstantTypeCode.String || !TryConstantString(reader, constant, out string id) || !IsIdentifier(id))
                    {
                        continue;
                    }

                    if (kind == "Sickness")
                    {
                        _sicknesses.Add(id);
                    }
                    else
                    {
                        _diseases.Add(id);
                        _amounts.Add(id);
                    }
                }
            }
        }

        private static string? ResourceKind(TypeFacts facts, Dictionary<TypeDefinitionHandle, TypeFacts> types)
        {
            var seen = new HashSet<TypeDefinitionHandle>();
            TypeDefinitionHandle? next = facts.BaseHandle;
            while (next is TypeDefinitionHandle handle && seen.Add(handle) && types.TryGetValue(handle, out TypeFacts baseFacts))
            {
                if (baseFacts.ShortName is "Sickness" or "Disease")
                {
                    return baseFacts.ShortName;
                }

                next = baseFacts.BaseHandle;
            }

            if (facts.BaseName != null)
            {
                string shortName = Short(facts.BaseName);
                if (shortName is "Sickness" or "Disease")
                {
                    return shortName;
                }
            }

            return null;
        }

        private void ReadMachines(MetadataReader reader, Dictionary<TypeDefinitionHandle, TypeFacts> types)
        {
            var stateTypes = new HashSet<string>(StringComparer.Ordinal);
            foreach (TypeFacts facts in types.Values)
            {
                if (facts.ShortName == "State" && facts.FullName.Contains("StateMachine", StringComparison.Ordinal))
                {
                    stateTypes.Add(facts.FullName);
                }
            }

            bool grew = true;
            while (grew)
            {
                grew = false;
                foreach (TypeFacts facts in types.Values)
                {
                    if (stateTypes.Contains(facts.FullName) || facts.BaseName == null || !IsStateName(facts.BaseName, stateTypes))
                    {
                        continue;
                    }

                    stateTypes.Add(facts.FullName);
                    grew = true;
                }
            }

            var fields = new Dictionary<string, List<(string Name, string Type)>>(StringComparer.Ordinal);
            foreach ((TypeDefinitionHandle handle, TypeFacts facts) in types)
            {
                TypeDefinition type = reader.GetTypeDefinition(handle);
                foreach (FieldDefinitionHandle fieldHandle in type.GetFields())
                {
                    FieldDefinition field = reader.GetFieldDefinition(fieldHandle);
                    if ((field.Attributes & System.Reflection.FieldAttributes.Static) != 0)
                    {
                        continue;
                    }

                    string name = reader.GetString(field.Name);
                    if (name.Length == 0 || name[0] == '<')
                    {
                        continue;
                    }

                    BlobReader signature = reader.GetBlobReader(field.Signature);
                    if (signature.RemainingBytes == 0 || signature.ReadByte() != 0x06)
                    {
                        continue;
                    }

                    string? fieldType = ReadSignatureType(reader, ref signature, types);
                    if (fieldType == null || !IsStateName(fieldType, stateTypes))
                    {
                        continue;
                    }

                    if (!fields.TryGetValue(facts.FullName, out List<(string, string)>? list))
                    {
                        list = [];
                        fields[facts.FullName] = list;
                    }

                    list.Add((name, fieldType));
                }
            }

            foreach ((TypeDefinitionHandle handle, TypeFacts facts) in types)
            {
                if (facts.ShortName != "Instance")
                {
                    continue;
                }

                TypeDefinition type = reader.GetTypeDefinition(handle);
                if (!type.IsNested || !types.TryGetValue(type.GetDeclaringType(), out TypeFacts machine))
                {
                    continue;
                }

                var paths = new List<string>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                CollectStates(machine.FullName, "root", fields, seen, paths);
                if (paths.Count == 0 && fields.TryGetValue(machine.FullName + "+States", out _))
                {
                    CollectStates(machine.FullName + "+States", "root", fields, seen, paths);
                }

                if (paths.Count == 0 || _states.ContainsKey(facts.FullName))
                {
                    continue;
                }

                string[] states = paths.Distinct(StringComparer.Ordinal).OrderBy(path => path, StringComparer.Ordinal).ToArray();
                _states[facts.FullName] = states;
                _machines.Add(new MachineInfo(facts.FullName, MachineLabel(machine.FullName), states));
            }
        }

        private static void CollectStates(string typeName, string prefix, Dictionary<string, List<(string Name, string Type)>> fields, HashSet<string> seen, List<string> paths)
        {
            if (!seen.Add(typeName) || !fields.TryGetValue(typeName, out List<(string Name, string Type)>? list))
            {
                return;
            }

            foreach ((string name, string type) in list)
            {
                string path = prefix + "." + name;
                paths.Add(path);
                CollectStates(type, path, fields, seen, paths);
            }
        }

        private static bool IsStateName(string name, HashSet<string> stateTypes)
        {
            if (stateTypes.Contains(name) || name.EndsWith("+State", StringComparison.Ordinal))
            {
                return true;
            }

            int tick = name.IndexOf('`');
            if (tick > 0)
            {
                string open = name[..tick];
                int plus = name.LastIndexOf('+');
                if (plus > tick)
                {
                    open += name[plus..];
                }

                return stateTypes.Contains(open) || open.EndsWith("+State", StringComparison.Ordinal);
            }

            return false;
        }

        private static string MachineLabel(string machineType)
        {
            int split = Math.Max(machineType.LastIndexOf('+'), machineType.LastIndexOf('.'));
            string head = split > 0 ? machineType[..split] : machineType;
            int cut = Math.Max(head.LastIndexOf('+'), head.LastIndexOf('.'));
            return cut >= 0 && cut < head.Length - 1 ? head[(cut + 1)..] : head;
        }

        private void ReadCalls(MetadataReader reader, PEReader pe, Dictionary<TypeDefinitionHandle, TypeFacts> types)
        {
            var targets = new HashSet<int>();
            foreach (MethodDefinitionHandle handle in reader.MethodDefinitions)
            {
                MethodDefinition method = reader.GetMethodDefinition(handle);
                if (!types.TryGetValue(method.GetDeclaringType(), out TypeFacts facts))
                {
                    continue;
                }

                string name = reader.GetString(method.Name);
                if (IsTarget(name, facts.ShortName))
                {
                    targets.Add(MetadataTokens.GetToken(handle));
                }
            }

            foreach (MemberReferenceHandle handle in reader.MemberReferences)
            {
                MemberReference member = reader.GetMemberReference(handle);
                string name = reader.GetString(member.Name);
                string? declaring = TypeHandleName(reader, member.Parent, types);
                if (declaring != null && IsTarget(name, Short(declaring)))
                {
                    targets.Add(MetadataTokens.GetToken(handle));
                }
            }

            if (targets.Count == 0)
            {
                return;
            }

            byte[] needles = new byte[targets.Count * 4];
            int needle = 0;
            foreach (int token in targets)
            {
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(needles.AsSpan(needle), token);
                needle += 4;
            }

            var resolver = new CallResolver(reader, types);
            foreach (MethodDefinitionHandle handle in reader.MethodDefinitions)
            {
                MethodDefinition method = reader.GetMethodDefinition(handle);
                if (method.RelativeVirtualAddress == 0)
                {
                    continue;
                }

                MethodBodyBlock body;
                try
                {
                    body = pe.GetMethodBody(method.RelativeVirtualAddress);
                }
                catch (BadImageFormatException)
                {
                    continue;
                }

                BlobReader raw = body.GetILReader();
                int start = raw.Offset;
                byte[] bytes = raw.ReadBytes(raw.RemainingBytes);
                if (!ContainsToken(bytes, needles))
                {
                    continue;
                }

                raw.Offset = start;
                try
                {
                    Simulate(reader, resolver, targets, raw);
                }
                catch (BadImageFormatException)
                {
                    // One odd method does not change the sets the other methods already recorded.
                }
            }
        }

        private void Simulate(MetadataReader reader, CallResolver resolver, HashSet<int> targets, BlobReader il)
        {
            Instruction[]? code = Decode(reader, il);
            if (code == null)
            {
                return;
            }

            var stack = new Stack<string?>();
            var locals = new Dictionary<int, string?>();
            for (int index = 0; index < code.Length; index++)
            {
                Instruction instruction = code[index];
                switch (instruction.Kind)
                {
                    case OpKind.PushString:
                        stack.Push(instruction.Text);
                        break;
                    case OpKind.PushUnknown:
                        stack.Push(null);
                        break;
                    case OpKind.Pop:
                        Pop(stack);
                        break;
                    case OpKind.Dup:
                        string? top = stack.Count == 0 ? null : stack.Peek();
                        stack.Push(top);
                        break;
                    case OpKind.LoadLocal:
                        stack.Push(locals.GetValueOrDefault(instruction.Operand));
                        break;
                    case OpKind.StoreLocal:
                        locals[instruction.Operand] = Pop(stack);
                        break;
                    case OpKind.Plain:
                    case OpKind.Boundary:
                        ApplyStack(stack, instruction);
                        break;
                    case OpKind.Call:
                        if (!resolver.TryResolve(instruction.Operand, instruction.IsNewObj, out CallInfo call))
                        {
                            stack.Clear();
                            break;
                        }

                        var args = new string?[call.ParamCount];
                        for (int i = call.ParamCount - 1; i >= 0; i--)
                        {
                            args[i] = Pop(stack);
                        }

                        if (call.PopsThis)
                        {
                            Pop(stack);
                        }

                        if (call.ReturnsValue)
                        {
                            stack.Push(null);
                        }

                        if (!targets.Contains(instruction.Operand))
                        {
                            break;
                        }

                        // Nested list constructors sit between the id literal and this call, and
                        // earlier branches leave the value stack unaligned. Walk the stack
                        // effect backward from this call; argument 0 is that literal.
                        Func<string, bool> accept = call.Bucket == Bucket.Tag ? IsTag : IsId;
                        string? id = ArgumentZero(code, index, resolver, call, accept);
                        if (id == null && call.ParamCount > 0 && args[0] is string fallback && accept(fallback))
                        {
                            id = fallback;
                        }

                        if (id != null)
                        {
                            Record(call, id);
                        }

                        if (call.Bucket == Bucket.Skill
                            && call.ParamCount > 4
                            && args[4] is string hat
                            && hat.StartsWith("hat_", StringComparison.Ordinal))
                        {
                            _hats.Add(hat);
                        }

                        if (call.Bucket == Bucket.ChoreGroup)
                        {
                            foreach (string? argument in args)
                            {
                                if (argument != null
                                    && IsIdentifier(argument)
                                    && !argument.StartsWith("icon_", StringComparison.Ordinal)
                                    && argument != "ChoreGroups")
                                {
                                    _choreGroups.Add(argument);
                                }
                            }
                        }

                        break;
                }
            }
        }

        private static int EffectPop(Instruction instruction)
        {
            return instruction.Kind switch
            {
                OpKind.Pop or OpKind.StoreLocal => 1,
                OpKind.Plain or OpKind.Boundary => instruction.Pop,
                _ => 0,
            };
        }

        private static int EffectPush(Instruction instruction)
        {
            return instruction.Kind switch
            {
                OpKind.PushString or OpKind.PushUnknown or OpKind.LoadLocal or OpKind.Dup => 1,
                OpKind.Plain or OpKind.Boundary => instruction.Push,
                _ => 0,
            };
        }

        private static void ApplyStack(Stack<string?> stack, Instruction instruction)
        {
            for (int i = 0; i < instruction.Pop; i++)
            {
                Pop(stack);
            }

            for (int i = 0; i < instruction.Push; i++)
            {
                stack.Push(null);
            }
        }

        private static string? ArgumentZero(
            Instruction[] code,
            int index,
            CallResolver resolver,
            CallInfo call,
            Func<string, bool> accept)
        {
            if (call.ParamCount <= 0)
            {
                return null;
            }

            int pending = call.ParamCount;
            for (int i = index - 1; i >= 0 && pending is > 0 and <= 64; i--)
            {
                Instruction step = code[i];
                if (!TryEffect(step, resolver, out int pop, out int push))
                {
                    return null;
                }

                if (push > 0 && pending <= push)
                {
                    if (pending == 1 && step.Kind == OpKind.PushString && step.Text is string text && accept(text))
                    {
                        return text;
                    }

                    return null;
                }

                pending = pending - push + pop;
            }

            return null;
        }

        private static bool TryEffect(Instruction step, CallResolver resolver, out int pop, out int push)
        {
            if (step.Kind == OpKind.Call)
            {
                if (!resolver.TryResolve(step.Operand, step.IsNewObj, out CallInfo resolved))
                {
                    pop = 0;
                    push = 0;
                    return false;
                }

                pop = resolved.ParamCount + (resolved.PopsThis ? 1 : 0);
                push = resolved.ReturnsValue ? 1 : 0;
                return true;
            }

            pop = EffectPop(step);
            push = EffectPush(step);
            return true;
        }

        private static bool IsId(string text)
        {
            if (!IsIdentifier(text))
            {
                return false;
            }

            return !text.StartsWith("hat_", StringComparison.Ordinal)
                && !text.StartsWith("skillbadge_", StringComparison.Ordinal)
                && !text.StartsWith("ui_icon", StringComparison.Ordinal)
                && !text.StartsWith("attribute_", StringComparison.Ordinal)
                && !text.StartsWith("mod_", StringComparison.Ordinal);
        }

        private void Record(CallInfo call, string id)
        {
            switch (call.Bucket)
            {
                case Bucket.Amount when IsIdentifier(id):
                    _amounts.Add(id);
                    break;
                case Bucket.Sickness when IsIdentifier(id):
                    _sicknesses.Add(id);
                    break;
                case Bucket.Skill when IsIdentifier(id):
                    _skills.Add(id);
                    break;
                case Bucket.SkillGroup when IsIdentifier(id):
                    _skillGroups.Add(id);
                    break;
                case Bucket.Disease when IsIdentifier(id):
                    _diseases.Add(id);
                    _amounts.Add(id);
                    break;
                case Bucket.Tag when IsTag(id):
                    _tags.Add(id);
                    break;
                case Bucket.Trait when IsIdentifier(id):
                    _traits.Add(id);
                    break;
                case Bucket.Attribute when IsIdentifier(id):
                    _attributes.Add(id);
                    break;
                case Bucket.Effect when IsIdentifier(id):
                    _effects.Add(id);
                    break;
                case Bucket.Geyser when IsIdentifier(id):
                    _geysers.Add(id);
                    break;
                case Bucket.Tech when IsIdentifier(id):
                    _techs.Add(id);
                    break;
            }
        }

        private static bool IsTarget(string method, string declaringShort)
        {
            if (declaringShort == "TraitUtil" && method.StartsWith("Create", StringComparison.Ordinal))
            {
                return true;
            }

            return method switch
            {
                "CreateAmount" => declaringShort == "Amounts",
                ".ctor" => declaringShort is "Skill" or "SkillGroup" or "Sickness" or "Disease" or "Amount" or "Tag" or "ChoreGroup" or "Trait" or "TraitVal" or "Attribute" or "Effect" or "GeyserType" or "Tech",
                "Add" => declaringShort == "ChoreGroups",
                "op_Implicit" => declaringShort == "Tag",
                _ => false,
            };
        }

        private static bool IsIdentifier(string text)
        {
            if (text.Length == 0 || text.Length > 80 || !char.IsLetter(text[0]))
            {
                return false;
            }

            foreach (char ch in text)
            {
                if (!char.IsLetterOrDigit(ch) && ch != '_')
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsTag(string text)
        {
            if (text.Length == 0 || text.Length > 80 || char.IsWhiteSpace(text[0]))
            {
                return false;
            }

            foreach (char ch in text)
            {
                if (char.IsWhiteSpace(ch) || ch is '"' or '\'' or '{' or '}')
                {
                    return false;
                }
            }

            return true;
        }

        private static string? Pop(Stack<string?> stack)
        {
            return stack.Count == 0 ? null : stack.Pop();
        }

        private static bool ContainsToken(ReadOnlySpan<byte> bytes, byte[] needles)
        {
            if (bytes.Length < 4 || needles.Length == 0)
            {
                return false;
            }

            for (int i = 0; i <= bytes.Length - 4; i++)
            {
                for (int n = 0; n < needles.Length; n += 4)
                {
                    if (bytes[i] == needles[n]
                        && bytes[i + 1] == needles[n + 1]
                        && bytes[i + 2] == needles[n + 2]
                        && bytes[i + 3] == needles[n + 3])
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static readonly sbyte[] PopByOp = [0,0,0,0,0,0,0,0,0,0,1,1,1,1,0,0,1,0,0,1,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,-2,1,1,0,-1,-1,-1,0,1,1,2,2,2,2,2,2,2,2,2,2,0,1,1,2,2,2,2,2,2,2,2,2,2,1,1,1,1,1,1,1,1,1,1,1,1,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,1,1,1,1,1,1,1,1,1,1,-1,2,1,0,-1,1,1,1,-2,-2,1,1,1,1,2,0,0,1,2,1,1,1,1,1,1,1,1,1,1,1,1,1,2,2,2,2,2,2,2,2,2,2,2,2,3,3,3,3,3,3,3,3,2,3,1,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,1,1,1,1,1,1,1,1,-2,-2,-2,-2,-2,-2,-2,1,1,-2,-2,1,-2,-2,-2,-2,-2,-2,-2,-2,-2,0,1,1,1,1,1,2,2,2,2,2,2,0,0,0,2,1,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,0,0,0,0,0,0,0,0];
        private static readonly sbyte[] PushByOp = [0,0,1,1,1,1,1,1,1,1,0,0,0,0,1,1,0,1,1,0,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,-2,2,0,0,-1,-1,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,1,1,1,1,1,1,1,1,1,1,1,0,0,0,0,0,0,0,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,-1,0,1,1,1,1,1,1,-2,-2,1,0,1,1,0,1,1,0,0,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,0,0,0,0,0,0,0,0,1,0,1,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,1,1,1,1,1,1,1,1,-2,-2,-2,-2,-2,-2,-2,1,1,-2,-2,1,-2,-2,-2,-2,-2,-2,-2,-2,-2,1,1,1,1,1,1,1,1,1,1,1,1,0,0,0,0,1,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,0,0,0,0,0,0,0,0];
        private static readonly sbyte[] LenByOp = [0,0,0,0,0,0,0,0,0,0,0,0,0,0,1,1,1,1,1,1,0,0,0,0,0,0,0,0,0,0,0,1,4,8,4,8,-2,0,0,4,4,4,0,1,1,1,1,1,1,1,1,1,1,1,1,1,4,4,4,4,4,4,4,4,4,4,4,4,4,-1,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,4,4,4,4,4,4,4,0,-2,-2,4,0,4,4,4,4,4,4,4,0,0,0,0,0,0,0,0,0,0,4,4,0,4,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,4,4,4,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,0,0,0,0,0,0,0,0,-2,-2,-2,-2,-2,-2,-2,4,0,-2,-2,4,-2,-2,-2,-2,-2,-2,-2,-2,-2,4,0,0,0,0,0,0,0,0,0,0,0,0,4,1,0,0,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,-2,0,0,0,0,0,0,0,0];

        private static Instruction[]? Decode(MetadataReader reader, BlobReader il)
        {
            var code = new List<Instruction>();
            while (il.RemainingBytes > 0)
            {
                int op = il.ReadByte();
                if (op == 0xFE)
                {
                    if (!TryPrefix(ref il, out Instruction prefixed))
                    {
                        return null;
                    }

                    code.Add(prefixed);
                    continue;
                }

                if (LenByOp[op] < -1)
                {
                    return null;
                }

                int length = LenByOp[op];
                if (length == -1)
                {
                    if (il.RemainingBytes < 4)
                    {
                        return null;
                    }

                    uint count = il.ReadUInt32();
                    if (il.RemainingBytes < count * 4)
                    {
                        return null;
                    }

                    il.Offset += (int)count * 4;
                    code.Add(new Instruction(OpKind.Plain, 0, null, false, 1, 0));
                    continue;
                }

                if (il.RemainingBytes < length)
                {
                    return null;
                }

                int operand = length switch
                {
                    1 => il.ReadByte(),
                    2 => il.ReadUInt16(),
                    4 => il.ReadInt32(),
                    8 => Skip8(ref il),
                    _ => 0,
                };
                switch (op)
                {
                    case 0x2A:
                        code.Add(new Instruction(OpKind.Boundary, 0, null, false));
                        break;
                    case 0x72:
                        string? text = (operand & unchecked((int)0xFF000000)) == 0x70000000
                            ? reader.GetUserString(MetadataTokens.UserStringHandle(operand))
                            : null;
                        code.Add(new Instruction(OpKind.PushString, 0, text, false));
                        break;
                    case 0x11:
                        code.Add(new Instruction(OpKind.LoadLocal, operand, null, false));
                        break;
                    case 0x13:
                        code.Add(new Instruction(OpKind.StoreLocal, operand, null, false));
                        break;
                    case 0x25:
                        code.Add(new Instruction(OpKind.Dup, 0, null, false));
                        break;
                    case 0x28:
                    case 0x6F:
                        code.Add(new Instruction(OpKind.Call, operand, null, false));
                        break;
                    case 0x73:
                        code.Add(new Instruction(OpKind.Call, operand, null, true));
                        break;
                    case 0x29:
                        return null;
                    default:
                        if (op is >= 0x06 and <= 0x09)
                        {
                            code.Add(new Instruction(OpKind.LoadLocal, op - 0x06, null, false));
                            break;
                        }

                        if (op is >= 0x0A and <= 0x0D)
                        {
                            code.Add(new Instruction(OpKind.StoreLocal, op - 0x0A, null, false));
                            break;
                        }

                        int pop = PopByOp[op];
                        int push = PushByOp[op];
                        if (pop < 0 || push < 0)
                        {
                            return null;
                        }

                        bool boundary = op is 0x7D or 0x80 or 0xDD or 0xDE or (>= 0x2B and <= 0x44);
                        code.Add(new Instruction(boundary ? OpKind.Boundary : OpKind.Plain, 0, null, false, pop, push));
                        break;
                }
            }

            return code.ToArray();
        }

        private static int Skip8(ref BlobReader il)
        {
            il.Offset += 8;
            return 0;
        }

        private static bool TryPrefix(ref BlobReader il, out Instruction instruction)
        {
            instruction = default;
            if (il.RemainingBytes == 0)
            {
                return false;
            }

            int op = il.ReadByte();
            switch (op)
            {
                case 0x00:
                    instruction = new Instruction(OpKind.Plain, 0, null, false, 0, 1);
                    return true;
                case 0x01:
                case 0x02:
                case 0x03:
                case 0x04:
                case 0x05:
                    instruction = new Instruction(OpKind.Plain, 0, null, false, 2, 1);
                    return true;
                case 0x06:
                case 0x1C:
                    if (il.RemainingBytes < 4)
                    {
                        return false;
                    }

                    il.Offset += 4;
                    instruction = new Instruction(OpKind.Plain, 0, null, false, 0, 1);
                    return true;
                case 0x07:
                    if (il.RemainingBytes < 4)
                    {
                        return false;
                    }

                    il.Offset += 4;
                    instruction = new Instruction(OpKind.Plain, 0, null, false, 1, 1);
                    return true;
                case 0x09:
                case 0x0A:
                case 0x0D:
                    if (il.RemainingBytes < 2)
                    {
                        return false;
                    }

                    il.Offset += 2;
                    instruction = new Instruction(OpKind.Plain, 0, null, false, 0, 1);
                    return true;
                case 0x0B:
                    if (il.RemainingBytes < 2)
                    {
                        return false;
                    }

                    il.Offset += 2;
                    instruction = new Instruction(OpKind.Plain, 0, null, false, 1, 0);
                    return true;
                case 0x0C:
                    if (il.RemainingBytes < 2)
                    {
                        return false;
                    }

                    instruction = new Instruction(OpKind.LoadLocal, il.ReadUInt16(), null, false);
                    return true;
                case 0x0E:
                    if (il.RemainingBytes < 2)
                    {
                        return false;
                    }

                    instruction = new Instruction(OpKind.StoreLocal, il.ReadUInt16(), null, false);
                    return true;
                case 0x0F:
                case 0x1D:
                    instruction = new Instruction(OpKind.Plain, 0, null, false, 1, 1);
                    return true;
                case 0x11:
                    instruction = new Instruction(OpKind.Plain, 0, null, false, 1, 0);
                    return true;
                case 0x12:
                    if (il.RemainingBytes < 1)
                    {
                        return false;
                    }

                    il.Offset += 1;
                    instruction = new Instruction(OpKind.Plain, 0, null, false);
                    return true;
                case 0x13:
                case 0x14:
                case 0x16:
                case 0x1A:
                case 0x1E:
                    if (op == 0x16)
                    {
                        if (il.RemainingBytes < 4)
                        {
                            return false;
                        }

                        il.Offset += 4;
                    }

                    instruction = new Instruction(OpKind.Plain, 0, null, false);
                    return true;
                case 0x15:
                    if (il.RemainingBytes < 4)
                    {
                        return false;
                    }

                    il.Offset += 4;
                    instruction = new Instruction(OpKind.Plain, 0, null, false, 1, 0);
                    return true;
                case 0x17:
                case 0x18:
                    instruction = new Instruction(OpKind.Plain, 0, null, false, 3, 0);
                    return true;
                default:
                    return false;
            }
        }
        private static string? ReadSignatureType(MetadataReader reader, ref BlobReader signature, Dictionary<TypeDefinitionHandle, TypeFacts> types)
        {
            if (signature.RemainingBytes == 0)
            {
                return null;
            }

            byte element = signature.ReadByte();
            switch (element)
            {
                case 0x01:
                case 0x02:
                case 0x03:
                case 0x04:
                case 0x05:
                case 0x06:
                case 0x07:
                case 0x08:
                case 0x09:
                case 0x0A:
                case 0x0B:
                case 0x0C:
                case 0x0D:
                case 0x0E:
                case 0x16:
                case 0x18:
                case 0x19:
                case 0x1C:
                    if (element is 0x1B or 0x1C)
                    {
                        ReadCompressed(ref signature);
                    }

                    return null;
                case 0x0F:
                case 0x10:
                    return ReadSignatureType(reader, ref signature, types);
                case 0x11:
                case 0x12:
                    return TypeHandleName(reader, DecodeTypeHandle(ReadCompressed(ref signature)), types);
                case 0x13:
                    return null;
                case 0x14:
                    ReadCompressed(ref signature);
                    ReadSignatureType(reader, ref signature, types);
                    return null;
                case 0x15:
                    string? open = ReadSignatureType(reader, ref signature, types);
                    int count = ReadCompressed(ref signature);
                    for (int i = 0; i < count; i++)
                    {
                        ReadSignatureType(reader, ref signature, types);
                    }

                    return open;
                case 0x1B:
                    ReadCompressed(ref signature);
                    return null;
                case 0x1D:
                    ReadSignatureType(reader, ref signature, types);
                    return null;
                case 0x1F:
                case 0x20:
                    ReadCompressed(ref signature);
                    return ReadSignatureType(reader, ref signature, types);
                default:
                    return null;
            }
        }

        private static EntityHandle DecodeTypeHandle(int coded)
        {
            int row = coded >> 2;
            return (coded & 3) switch
            {
                0 => MetadataTokens.TypeDefinitionHandle(row),
                1 => MetadataTokens.TypeReferenceHandle(row),
                _ => MetadataTokens.TypeSpecificationHandle(row),
            };
        }

        private static string? TypeHandleName(MetadataReader reader, EntityHandle handle, Dictionary<TypeDefinitionHandle, TypeFacts> types)
        {
            switch (handle.Kind)
            {
                case HandleKind.TypeDefinition:
                    return types.TryGetValue((TypeDefinitionHandle)handle, out TypeFacts facts) ? facts.FullName : null;
                case HandleKind.TypeReference:
                    TypeReference reference = reader.GetTypeReference((TypeReferenceHandle)handle);
                    string name = reader.GetString(reference.Name);
                    if (reference.ResolutionScope.Kind is HandleKind.TypeReference or HandleKind.TypeDefinition)
                    {
                        string? parent = TypeHandleName(reader, reference.ResolutionScope, types);
                        return parent == null ? name : parent + "+" + name;
                    }

                    string ns = reader.GetString(reference.Namespace);
                    return ns.Length == 0 ? name : ns + "." + name;
                case HandleKind.TypeSpecification:
                    BlobReader signature = reader.GetBlobReader(reader.GetTypeSpecification((TypeSpecificationHandle)handle).Signature);
                    return ReadSignatureType(reader, ref signature, types);
                default:
                    return null;
            }
        }

        private static int ReadCompressed(ref BlobReader reader)
        {
            if (reader.RemainingBytes == 0)
            {
                return 0;
            }

            byte first = reader.ReadByte();
            if ((first & 0x80) == 0)
            {
                return first;
            }

            if ((first & 0xC0) == 0x80 && reader.RemainingBytes > 0)
            {
                return ((first & 0x3F) << 8) | reader.ReadByte();
            }

            if (reader.RemainingBytes < 3)
            {
                return 0;
            }

            return ((first & 0x1F) << 24) | (reader.ReadByte() << 16) | (reader.ReadByte() << 8) | reader.ReadByte();
        }

        private static bool TryConstantInt(MetadataReader reader, Constant constant, out int value)
        {
            BlobReader blob = reader.GetBlobReader(constant.Value);
            switch (constant.TypeCode)
            {
                case ConstantTypeCode.Int32:
                    value = blob.ReadInt32();
                    return true;
                case ConstantTypeCode.UInt32:
                    value = unchecked((int)blob.ReadUInt32());
                    return true;
                case ConstantTypeCode.Int16:
                    value = blob.ReadInt16();
                    return true;
                case ConstantTypeCode.UInt16:
                    value = blob.ReadUInt16();
                    return true;
                case ConstantTypeCode.Byte:
                    value = blob.ReadByte();
                    return true;
                case ConstantTypeCode.SByte:
                    value = blob.ReadSByte();
                    return true;
                case ConstantTypeCode.Int64:
                    value = unchecked((int)blob.ReadInt64());
                    return true;
                default:
                    value = 0;
                    return false;
            }
        }

        private static bool TryConstantString(MetadataReader reader, Constant constant, out string value)
        {
            BlobReader blob = reader.GetBlobReader(constant.Value);
            value = blob.ReadUTF16(blob.Length);
            return value.Length > 0;
        }

        private static IReadOnlyList<string> Sorted(HashSet<string> values)
        {
            return values.OrderBy(value => value, StringComparer.Ordinal).ToArray();
        }

    private enum Bucket
    {
        None,
        Amount,
        Sickness,
        Skill,
        SkillGroup,
        Disease,
        Tag,
        ChoreGroup,
        Trait,
        Attribute,
        Effect,
        Geyser,
        Tech,
    }

    private readonly record struct CallInfo(Bucket Bucket, int ParamCount, bool PopsThis, bool ReturnsValue);

    private enum OpKind
    {
        None,
        PushString,
        PushUnknown,
        Pop,
        Dup,
        LoadLocal,
        StoreLocal,
        LoadArg,
        Replace,
        BinaryPop,
        Call,
        Plain,
        Boundary,
    }

    private readonly record struct Instruction(OpKind Kind, int Operand, string? Text, bool IsNewObj, int Pop = 0, int Push = 0);

    private sealed class CallResolver
    {
        private readonly MetadataReader _reader;
        private readonly Dictionary<TypeDefinitionHandle, TypeFacts> _types;

        public CallResolver(MetadataReader reader, Dictionary<TypeDefinitionHandle, TypeFacts> types)
        {
            _reader = reader;
            _types = types;
        }

        public bool TryResolve(int token, bool isNewObj, out CallInfo info)
        {
            info = default;
            EntityHandle handle;
            try
            {
                handle = MetadataTokens.EntityHandle(token);
            }
            catch (ArgumentException)
            {
                return false;
            }

            string? name;
            string? declaring;
            BlobHandle signature;
            switch (handle.Kind)
            {
                case HandleKind.MethodDefinition:
                    MethodDefinition method = _reader.GetMethodDefinition((MethodDefinitionHandle)handle);
                    name = _reader.GetString(method.Name);
                    declaring = _types.TryGetValue(method.GetDeclaringType(), out TypeFacts facts) ? facts.ShortName : null;
                    signature = method.Signature;
                    break;
                case HandleKind.MemberReference:
                    MemberReference member = _reader.GetMemberReference((MemberReferenceHandle)handle);
                    name = _reader.GetString(member.Name);
                    string? parent = TypeHandleName(_reader, member.Parent, _types);
                    declaring = parent == null ? null : Short(parent);
                    signature = member.Signature;
                    break;
                case HandleKind.MethodSpecification:
                    MethodSpecification spec = _reader.GetMethodSpecification((MethodSpecificationHandle)handle);
                    return TryResolve(MetadataTokens.GetToken(spec.Method), isNewObj, out info);
                default:
                    return false;
            }

            if (!TrySignature(_reader, signature, out int paramCount, out bool hasThis, out bool returnsValue))
            {
                return false;
            }

            Bucket bucket = BucketOf(name, declaring);
            info = new CallInfo(bucket, paramCount, hasThis && !isNewObj, isNewObj || returnsValue);
            return true;
        }

        private static Bucket BucketOf(string? name, string? declaring)
        {
            if (name == null || declaring == null)
            {
                return Bucket.None;
            }

            if (name == "CreateAmount" && declaring == "Amounts")
            {
                return Bucket.Amount;
            }

            if (name == "op_Implicit" && declaring == "Tag")
            {
                return Bucket.Tag;
            }

            if (name == "Add" && declaring == "ChoreGroups")
            {
                return Bucket.ChoreGroup;
            }

            if (declaring == "TraitUtil" && name.StartsWith("Create", StringComparison.Ordinal))
            {
                return Bucket.Trait;
            }

            if (name != ".ctor")
            {
                return Bucket.None;
            }

            return declaring switch
            {
                "Skill" => Bucket.Skill,
                "SkillGroup" => Bucket.SkillGroup,
                "Sickness" => Bucket.Sickness,
                "Disease" => Bucket.Disease,
                "Amount" => Bucket.Amount,
                "Tag" => Bucket.Tag,
                "ChoreGroup" => Bucket.ChoreGroup,
                "Trait" or "TraitVal" => Bucket.Trait,
                "Attribute" => Bucket.Attribute,
                "Effect" => Bucket.Effect,
                "GeyserType" => Bucket.Geyser,
                "Tech" => Bucket.Tech,
                _ => Bucket.None,
            };
        }

        private static bool TrySignature(MetadataReader reader, BlobHandle handle, out int paramCount, out bool hasThis, out bool returnsValue)
        {
            paramCount = 0;
            hasThis = false;
            returnsValue = false;
            BlobReader signature = reader.GetBlobReader(handle);
            if (signature.RemainingBytes == 0)
            {
                return false;
            }

            byte calling = signature.ReadByte();
            if ((calling & 0x20) != 0)
            {
                hasThis = true;
            }

            if ((calling & 0x10) != 0)
            {
                ReadCompressed(ref signature);
            }

            paramCount = ReadCompressed(ref signature);
            returnsValue = HasReturnValue(ref signature);
            return true;
        }

        private static bool HasReturnValue(ref BlobReader signature)
        {
            while (signature.RemainingBytes > 0)
            {
                byte element = signature.ReadByte();
                if (element is 0x1F or 0x20)
                {
                    ReadCompressed(ref signature);
                    continue;
                }

                return element != 0x01;
            }

            return false;
        }
    }

    private readonly record struct TypeFacts(string FullName, string ShortName, string? BaseName, TypeDefinitionHandle? BaseHandle)
    {
        public static TypeFacts Read(MetadataReader reader, TypeDefinitionHandle handle)
        {
            TypeDefinition type = reader.GetTypeDefinition(handle);
            string name = reader.GetString(type.Name);
            string full;
            if (type.IsNested)
            {
                full = NestedName(reader, type.GetDeclaringType()) + "+" + name;
            }
            else
            {
                string ns = reader.GetString(type.Namespace);
                full = ns.Length == 0 ? name : ns + "." + name;
            }

            string? baseName = null;
            TypeDefinitionHandle? baseHandle = null;
            EntityHandle baseType = type.BaseType;
            if (baseType.Kind == HandleKind.TypeDefinition)
            {
                baseHandle = (TypeDefinitionHandle)baseType;
            }

            baseName = TypeHandleName(reader, baseType, EmptyTypes(reader, baseType));
            return new TypeFacts(full, Short(full), baseName, baseHandle);
        }

        private static Dictionary<TypeDefinitionHandle, TypeFacts> EmptyTypes(MetadataReader reader, EntityHandle handle)
        {
            _ = reader;
            _ = handle;
            return [];
        }

        private static string NestedName(MetadataReader reader, TypeDefinitionHandle handle)
        {
            TypeDefinition type = reader.GetTypeDefinition(handle);
            string name = reader.GetString(type.Name);
            if (!type.IsNested)
            {
                string ns = reader.GetString(type.Namespace);
                return ns.Length == 0 ? name : ns + "." + name;
            }

            return NestedName(reader, type.GetDeclaringType()) + "+" + name;
        }
    }
    }
}

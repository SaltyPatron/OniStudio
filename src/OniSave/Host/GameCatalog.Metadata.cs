using System.Globalization;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using OniSave.Assets;

namespace OniSave.Host;

public sealed partial class GameCatalog
{
    /// <summary>
    /// Reads Klei's exact <c>Personalities</c> CSV TextAsset straight out of <c>sharedassets0.assets</c>.
    /// Zero hardcoded personality tables or guessed accessory indices.
    /// </summary>
    private static List<PersonalityInfo> ReadPersonalitiesFromAssets(string install)
    {
        var result = new List<PersonalityInfo>();
        try
        {
            var filter = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Personalities" };
            using UnityAssetArchive? archive = UnityAssetArchive.Open(install, filter);
            string? csv = archive?.ReadTextAssetString("Personalities");
            if (string.IsNullOrWhiteSpace(csv))
            {
                return result;
            }

            string[] lines = csv.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length < 2)
            {
                return result;
            }

            string[] header = SplitCsvLine(lines[0]);
            var col = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < header.Length; i++)
            {
                string key = header[i].Trim().TrimStart('\uFEFF');
                if (key.Length > 0)
                {
                    col[key] = i;
                }
            }

            string Col(string[] row, string name, string fallback = "") =>
                col.TryGetValue(name, out int idx) && idx < row.Length ? row[idx].Trim() : fallback;

            int IntCol(string[] row, string name, int fallback = 0) =>
                int.TryParse(Col(row, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;

            for (int i = 1; i < lines.Length; i++)
            {
                string[] row = SplitCsvLine(lines[i]);
                if (row.Length < 10)
                {
                    continue;
                }

                string name = Col(row, "Name");
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                string id = name.ToUpperInvariant();
                string gender = Col(row, "Gender", "NB").ToUpperInvariant();
                string model = Col(row, "Model", "Minion");
                if (string.IsNullOrWhiteSpace(model))
                {
                    model = "Minion";
                }

                bool disabled = IntCol(row, "Disabled", 0) != 0;
                bool starter = IntCol(row, "ValidStarter", 0) != 0;

                result.Add(new PersonalityInfo(
                    Id: id,
                    Name: name,
                    Gender: gender,
                    Model: model,
                    RequiredDlcId: Col(row, "RequiredDlcId"),
                    StressTrait: Col(row, "StressTrait"),
                    JoyTrait: Col(row, "JoyTrait"),
                    CongenitalTrait: Col(row, "CongenitalTrait"),
                    HeadShape: IntCol(row, "HeadShape"),
                    Mouth: IntCol(row, "Mouth"),
                    SpeechMouth: IntCol(row, "SpeechMouth"),
                    Neck: IntCol(row, "Neck"),
                    Eyes: IntCol(row, "Eyes"),
                    Hair: IntCol(row, "Hair"),
                    Body: IntCol(row, "Body"),
                    Belt: IntCol(row, "Belt"),
                    Cuff: IntCol(row, "Cuff"),
                    Foot: IntCol(row, "Foot"),
                    Hand: IntCol(row, "Hand"),
                    Pelvis: IntCol(row, "Pelvis"),
                    Leg: IntCol(row, "Leg"),
                    LegSkin: IntCol(row, "Leg_Skin"),
                    ArmSkin: IntCol(row, "Arm_Skin"),
                    ValidStarter: starter,
                    Disabled: disabled));
            }
        }
        catch (Exception)
        {
        }

        return result.OrderBy(p => p.Id, StringComparer.Ordinal).ToList();
    }

    private static string[] SplitCsvLine(string line)
    {
        var cells = new List<string>();
        var current = new System.Text.StringBuilder();
        bool inQuotes = false;
        for (int i = 0; i < line.Length; i++)
        {
            char ch = line[i];
            if (ch == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (ch == ',' && !inQuotes)
            {
                cells.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        cells.Add(current.ToString());
        return cells.ToArray();
    }

    /// <summary>
    /// Extracts full structured <see cref="SkillInfo"/> records (including <c>RequiredDuplicantModel</c>,
    /// <c>RequiredDlcIds</c>, <c>ForbiddenDlcIds</c>, <c>SkillGroup</c>, <c>Hat</c>, <c>Tier</c>, <c>Deprecated</c>),
    /// <see cref="ClothingInfo"/> records, and prefab-to-KAnim sprite mappings straight from <c>Assembly-CSharp.dll</c> IL.
    /// </summary>
    private static (List<SkillInfo> Skills, List<ClothingInfo> Clothing, Dictionary<string, string> PrefabAnims,
        List<GeyserTypeSpec> GeyserSpecs, List<string> BionicBoosters, List<ChoreInfo> Chores) ReadStructuredMetadata(
        string install,
        Dictionary<string, string> labels,
        Dictionary<string, string> fullStrings)
    {
        var skills = new List<SkillInfo>();
        var grants = new List<(string Trait, string Skill)>();
        var chores = new ChoreMetadata();
        var clothing = new List<ClothingInfo>();
        var prefabAnims = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var geyserSpecs = new List<GeyserTypeSpec>();
        var bionicBoosters = new List<string>();

        try
        {
            GameAssemblies assemblies = GameAssemblies.Load(install);
            Dictionary<string, object?> staticValues = BuildStaticConstantLookup(assemblies);
            HarvestBlueprintClothing(assemblies, clothing, labels, fullStrings);
            HarvestBionicBoosters(assemblies, bionicBoosters);

            string asmPath = Path.Combine(install, "OxygenNotIncluded_Data", "Managed", "Assembly-CSharp.dll");
            if (!File.Exists(asmPath))
            {
                throw new FileNotFoundException("Cannot read ONI definitions.", asmPath);
            }

            using var stream = File.OpenRead(asmPath);
            using var pe = new PEReader(stream);
            MetadataReader reader = pe.GetMetadataReader();

            var types = new Dictionary<TypeDefinitionHandle, TypeMetadata>();
            foreach (TypeDefinitionHandle h in reader.TypeDefinitions)
            {
                TypeDefinition td = reader.GetTypeDefinition(h);
                string ns = reader.GetString(td.Namespace);
                string name = reader.GetString(td.Name);
                string full = string.IsNullOrEmpty(ns) ? name : ns + "." + name;
                types[h] = new TypeMetadata(full, name);
            }

            foreach (TypeDefinitionHandle h in reader.TypeDefinitions)
            {
                TypeMetadata meta = types[h];
                TypeDefinition td = reader.GetTypeDefinition(h);

                if (meta.FullName == "Database.Skills")
                {
                    var expansion = new List<SkillInfo>();
                    var vanilla = new List<SkillInfo>();
                    ExtractSkills(reader, pe, td, staticValues, expansion, true, labels);
                    ExtractSkills(reader, pe, td, staticValues, vanilla, false, labels);
                    skills.AddRange(MergeSkillBranches(expansion, vanilla));
                }
                else if (meta.FullName is "Database.ChoreGroups" or "Database.SkillGroups")
                {
                    foreach (var mh in td.GetMethods())
                    {
                        var method = reader.GetMethodDefinition(mh);
                        if (reader.GetString(method.Name) != ".ctor") continue;
                        var body = pe.GetMethodBody(method.RelativeVirtualAddress);
                        var ops = DecodeRichIL(reader, body.GetILReader(), staticValues);
                        if (meta.FullName == "Database.ChoreGroups") chores.ReadGroups(ops);
                        else chores.ReadInterests(ops);
                    }
                }
                else if (meta.FullName == "TUNING.TRAITS")
                {
                    foreach (var mh in td.GetMethods())
                    {
                        var method = reader.GetMethodDefinition(mh);
                        if (reader.GetString(method.Name) != ".cctor") continue;
                        var body = pe.GetMethodBody(method.RelativeVirtualAddress);
                        var ops = DecodeRichIL(reader, body.GetILReader(), staticValues);
                        grants.AddRange(ReadTraitTargets(ops, "CreateSkillGrantingTrait"));
                        chores.ReadRestrictions(ops);
                    }
                }
                else if (meta.FullName == "Database.ClothingItems")
                {
                    ExtractClothing(reader, pe, td, clothing);
                }
                else if (meta.ShortName == "ClothingItems" || meta.FullName.Contains("ClothingItem", StringComparison.Ordinal))
                {
                    ExtractClothing(reader, pe, td, clothing);
                }
                else if (meta.FullName == "GeyserGenericConfig")
                {
                    ExtractGeyserMetadata(reader, pe, td, staticValues, prefabAnims, geyserSpecs);
                }
                else if (meta.ShortName.EndsWith("Config", StringComparison.Ordinal))
                {
                    ExtractConfigAnim(reader, pe, td, assemblies, prefabAnims);
                }
            }
        }
        catch (Exception ex)
        {
            throw new InvalidDataException("Could not read installed ONI metadata.", ex);
        }

        var bySkill = grants.ToLookup(g => g.Skill, g => g.Trait, StringComparer.Ordinal);
        return (
            skills.DistinctBy(s => s.Id, StringComparer.Ordinal).Select(s => s with { GrantingTraits = [.. bySkill[s.Id].Distinct()] })
                .OrderBy(s => s.SkillGroup, StringComparer.Ordinal).ThenBy(s => s.Tier).ThenBy(s => s.Id, StringComparer.Ordinal).ToList(),
            clothing.DistinctBy(c => c.Id, StringComparer.Ordinal).OrderBy(c => c.Category, StringComparer.Ordinal).ThenBy(c => c.Id, StringComparer.Ordinal).ToList(),
            prefabAnims,
            geyserSpecs.DistinctBy(g => g.Id, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Id, StringComparer.OrdinalIgnoreCase).ToList(),
            bionicBoosters.Distinct(StringComparer.Ordinal).OrderBy(b => b, StringComparer.OrdinalIgnoreCase).ToList(),
            chores.Finish(fullStrings));
    }

    // TraitUtil factories take a literal trait ID, localized name and description,
    // then a skill or chore ID (or an array of them). Ignore callback arguments.
    private static IEnumerable<(string Trait, string Target)> ReadTraitTargets(List<RichOp> ops, string factory)
    {
        int start = 0;
        for (int i = 0; i < ops.Count; i++)
        {
            if (ops[i] is not { Kind: RichKind.Call, DeclaringName: "TraitUtil" } || ops[i].MemberName != factory) continue;
            // Only the attribute-delta overload of CreateTrait ends in a string[] of disabled chores.
            if (factory == "CreateTrait" && (ops[i].ParamCount != 7 || ops[i - 2].Kind != RichKind.Stelem)) continue;
            int name = ops.FindLastIndex(i, i - start + 1, op => op.MemberName == "NAME");
            if (name <= start || ops[name - 1] is not { Kind: RichKind.PushConst, DeclaringName: null, Value: string trait })
                throw new InvalidDataException("Unrecognized " + factory + " constructor.");
            int from = factory == "CreateTrait" ? ops.FindLastIndex(i, i - name, op => op.Kind == RichKind.NewArr) : name;
            if (from < name) throw new InvalidDataException("Missing chore array for " + trait);
            var targets = ops.GetRange(from + 1, i - from - 1)
                .Where(op => op.Kind == RichKind.PushConst && op.DeclaringName == null)
                .Select(op => op.Value).OfType<string>().ToList();
            if (targets.Count == 0) throw new InvalidDataException("Missing " + factory + " targets for " + trait);
            foreach (var id in targets) yield return (trait, id);
            start = i + 1;
        }
    }

    private static void HarvestBionicBoosters(GameAssemblies assemblies, List<string> output)
    {
        try
        {
            Type? cfg = assemblies.Game.GetType("BionicUpgradeComponentConfig");
            if (cfg == null) return;
            foreach (FieldInfo f in cfg.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (f.FieldType == typeof(string) && f.Name.StartsWith("Booster_", StringComparison.Ordinal))
                {
                    string? val = f.IsLiteral ? f.GetRawConstantValue() as string : f.GetValue(null) as string;
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        output.Add(val);
                    }
                }
            }
        }
        catch
        {
        }
    }

    private readonly record struct TypeMetadata(string FullName, string ShortName);

    private static void HarvestBlueprintClothing(
        GameAssemblies assemblies,
        List<ClothingInfo> output,
        Dictionary<string, string> labels,
        Dictionary<string, string> fullStrings)
    {
        static object? ReadMember(Type t, object instance, string name) =>
            t.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(instance)
            ?? t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(instance);

        lock (assemblies.RuntimeSyncRoot)
        try
        {
            Type? providerBase = assemblies.Game.GetType("BlueprintProvider");
            Type? collectionType = assemblies.Game.GetType("BlueprintCollection");
            if (providerBase == null || collectionType == null) return;

            object? collection = Activator.CreateInstance(collectionType);
            if (collection == null) return;

            FieldInfo? colField = providerBase.GetField("blueprintCollection", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            MethodInfo? setupMethod = providerBase.GetMethod("SetupBlueprints", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (colField == null || setupMethod == null) return;

            foreach (Type t in assemblies.Game.GetTypes())
            {
                if (t.IsAbstract || !providerBase.IsAssignableFrom(t)) continue;
                try
                {
                    object? provider = Activator.CreateInstance(t);
                    if (provider == null) continue;
                    colField.SetValue(provider, collection);
                    setupMethod.Invoke(provider, null);
                }
                catch
                {
                }
            }

            if (collectionType.GetField("clothingItems", BindingFlags.Public | BindingFlags.Instance)?.GetValue(collection) is not System.Collections.IEnumerable items)
            {
                return;
            }

            foreach (object? item in items)
            {
                if (item == null) continue;
                Type it = item.GetType();
                string? id = ReadMember(it, item, "id") as string;
                string? anim = ReadMember(it, item, "animFile") as string;
                string outfitType = ReadMember(it, item, "outfitType")?.ToString() ?? "Clothing";
                string cat = ReadMember(it, item, "category")?.ToString() ?? "";
                string? rawName = ReadMember(it, item, "name")?.ToString();
                if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(anim))
                {
                    output.Add(new ClothingInfo(id, anim, outfitType, cat));
                    if (!string.IsNullOrWhiteSpace(rawName) && !labels.ContainsKey(id))
                    {
                        string? resolved = null;
                        if (rawName.StartsWith("MISSING.", StringComparison.Ordinal))
                        {
                            fullStrings.TryGetValue(rawName["MISSING.".Length..], out resolved);
                        }
                        else
                        {
                            resolved = StripMarkup(rawName);
                        }

                        if (!string.IsNullOrWhiteSpace(resolved))
                        {
                            labels[id] = resolved;
                        }
                    }
                }
            }
        }
        catch
        {
        }
    }

    private static Dictionary<string, object?> BuildStaticConstantLookup(GameAssemblies assemblies)
    {
        var map = new Dictionary<string, object?>(StringComparer.Ordinal);
        void Harvest(Type? type)
        {
            if (type == null)
            {
                return;
            }

            foreach (FieldInfo f in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                try
                {
                    object? val = f.IsLiteral ? f.GetRawConstantValue() : f.GetValue(null);
                    string key = $"{type.FullName}.{f.Name}";
                    map[key] = val;
                    map[$"{type.Name}.{f.Name}"] = val;
                }
                catch
                {
                }
            }
        }

        Harvest(assemblies.Serialization.GetType("DlcManager"));
        Harvest(assemblies.Game.GetType("MinionConfig"));
        Harvest(assemblies.Game.GetType("BionicMinionConfig"));
        foreach (var type in assemblies.Require("TUNING.EQUIPMENT").GetNestedTypes()) Harvest(type);
        Harvest(assemblies.Game.GetType("GameTags"));
        Harvest(assemblies.Game.GetType("GameTags+Minions+Models"));
        return map;
    }

    // ONI constructs different resources, prerequisites and deprecation flags
    // in the two IsExpansion1Active paths. Keep both until the save is known.
    private static IEnumerable<SkillInfo> MergeSkillBranches(List<SkillInfo> expansion, List<SkillInfo> vanilla)
    {
        const string dlc = "EXPANSION1_ID";
        var expanded = expansion.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var basic = vanilla.ToDictionary(s => s.Id, StringComparer.Ordinal);
        foreach (string id in expanded.Keys.Union(basic.Keys, StringComparer.Ordinal))
        {
            bool haveExpanded = expanded.TryGetValue(id, out var a);
            bool haveBasic = basic.TryGetValue(id, out var b);
            if (!haveExpanded || a.Deprecated && haveBasic && !b.Deprecated)
                yield return b with { ForbiddenDlcIds = [.. b.ForbiddenDlcIds.Append(dlc).Distinct()] };
            else if (!haveBasic || b.Deprecated && !a.Deprecated)
                yield return a with { RequiredDlcIds = [.. a.RequiredDlcIds.Append(dlc).Distinct()] };
            else
                yield return a with
                {
                    RequiredDlcIds = [.. a.RequiredDlcIds.Intersect(b.RequiredDlcIds)],
                    BaseGamePriorSkills = a.PriorSkills.SequenceEqual(b.PriorSkills) ? null : b.PriorSkills
                };
        }
    }

    private static void ExtractSkills(
        MetadataReader reader,
        PEReader pe,
        TypeDefinition skillsType,
        Dictionary<string, object?> staticValues,
        List<SkillInfo> output, bool expansion, Dictionary<string, string> labels)
    {
        foreach (MethodDefinitionHandle mh in skillsType.GetMethods())
        {
            MethodDefinition md = reader.GetMethodDefinition(mh);
            if (reader.GetString(md.Name) != ".ctor" || md.RelativeVirtualAddress == 0)
            {
                continue;
            }

            MethodBodyBlock body = pe.GetMethodBody(md.RelativeVirtualAddress);
            List<RichOp> ops = DecodeRichIL(reader, body.GetILReader(), staticValues, expansion);

            var stack = new Stack<object?>();
            var deprecatedIds = new HashSet<string>(StringComparer.Ordinal);
            var byField = new Dictionary<string, SkillInfo>(StringComparer.Ordinal);

            for (int i = 0; i < ops.Count; i++)
            {
                RichOp op = ops[i];
                switch (op.Kind)
                {
                    case RichKind.PushConst:
                        stack.Push(op.MemberName == "NAME" ? op.DeclaringName : op.Value);
                        break;
                    case RichKind.PushNull:
                        stack.Push(null);
                        break;
                    case RichKind.Dup:
                        stack.Push(stack.Count > 0 ? stack.Peek() : null);
                        break;
                    case RichKind.Pop:
                        if (stack.Count > 0) stack.Pop();
                        break;
                    case RichKind.NewArr:
                        {
                            int len = stack.Count > 0 && stack.Pop() is int n ? Math.Clamp(n, 0, 64) : 0;
                            stack.Push(new object?[len]);
                            break;
                        }
                    case RichKind.Stelem:
                        {
                            object? val = stack.Count > 0 ? stack.Pop() : null;
                            int idx = stack.Count > 0 && stack.Pop() is int k ? k : -1;
                            object? arr = stack.Count > 0 ? stack.Pop() : null;
                            if (arr is object?[] array && (uint)idx < (uint)array.Length)
                            {
                                array[idx] = val;
                            }

                            break;
                        }
                    case RichKind.Ldfld:
                        {
                            object? target = stack.Count > 0 ? stack.Pop() : null;
                            // Capture SkillGroups.<GroupName>.Id
                            if (op.DeclaringName == "Skills" && op.MemberName != null && byField.TryGetValue(op.MemberName, out var referenced))
                            {
                                stack.Push(referenced);
                            }
                            else if (op.MemberName == "Id" && target is SkillInfo prior)
                            {
                                stack.Push(prior.Id);
                            }
                            else if (op.MemberName == "Id" && target is string groupName)
                            {
                                stack.Push(groupName);
                            }
                            else if (op.DeclaringName == "SkillGroups" && !string.IsNullOrEmpty(op.MemberName))
                            {
                                stack.Push(op.MemberName);
                            }
                            else if (op.MemberName == "Name" && target is string tagName)
                            {
                                stack.Push(tagName);
                            }
                            else
                            {
                                stack.Push(op.Value);
                            }

                            break;
                        }
                    case RichKind.Stfld:
                        {
                            object? val = stack.Count > 0 ? stack.Pop() : null;
                            object? target = stack.Count > 0 ? stack.Pop() : null;
                            if (op.MemberName == "deprecated" && val is int b && b != 0)
                            {
                                if (target is SkillInfo sk)
                                {
                                    deprecatedIds.Add(sk.Id);
                                }
                                else throw new InvalidDataException("Unable to resolve a deprecated skill field.");
                            }
                            else if (val is SkillInfo storedSkill && !string.IsNullOrEmpty(op.MemberName))
                            {
                                byField[op.MemberName] = storedSkill;
                            }

                            break;
                        }
                    case RichKind.Call:
                        {
                            var args = new object?[op.ParamCount];
                            for (int a = op.ParamCount - 1; a >= 0; a--)
                            {
                                args[a] = stack.Count > 0 ? stack.Pop() : null;
                            }

                            object? receiver = op.PopsThis && stack.Count > 0 ? stack.Pop() : null;

                            if (op.DeclaringName == "DlcManager" && op.MemberName == "IsExpansion1Active")
                                stack.Push(expansion ? 1 : 0);
                            else if (op.IsNewObj && op.DeclaringName == "List`1")
                                stack.Push(new List<string>());
                            else if (op.MemberName == "Add" && receiver is List<string> values && args.Length == 1)
                            {
                                if (args[0] is string value) values.Add(value);
                            }
                            else if (op.MemberName == "get_Id" && receiver is SkillInfo prior)
                                stack.Push(prior.Id);
                            else if (op.IsNewObj && op.DeclaringName == "Skill")
                            {
                                SkillInfo? parsed = ParseSkillCtor(args);
                                if (parsed != null)
                                {
                                    // The constructor references the localized role field.
                                    // The role's string key often differs from the skill ID.
                                    if (args[1] is string role && labels.TryGetValue(role, out var label))
                                        labels.TryAdd(parsed.Value.Id, label);
                                    output.Add(parsed.Value);
                                    stack.Push(parsed.Value);
                                }
                                else
                                {
                                    throw new InvalidDataException("Cannot resolve an installed skill constructor.");
                                }
                            }
                            else if (op.MemberName == "AddSkill" && args.Length >= 1 && args[0] is SkillInfo added)
                            {
                                if (op.ReturnsValue) stack.Push(added);
                            }
                            else if (op.MemberName is "ToString" or "get_Name" && receiver != null)
                            {
                                stack.Push(receiver.ToString());
                            }
                            else if (op.MemberName == "op_Implicit" && args.Length == 1)
                            {
                                stack.Push(args[0]?.ToString());
                            }
                            else if (op.ReturnsValue)
                            {
                                stack.Push(null);
                            }

                            break;
                        }
                    case RichKind.Other:
                        for (int p = 0; p < op.PopCount && stack.Count > 0; p++) stack.Pop();
                        for (int p = 0; p < op.PushCount; p++) stack.Push(null);
                        break;
                }
            }

            if (deprecatedIds.Count > 0)
            {
                for (int i = 0; i < output.Count; i++)
                {
                    if (deprecatedIds.Contains(output[i].Id))
                    {
                        output[i] = output[i] with { Deprecated = true };
                    }
                }
            }
        }
    }

    private static SkillInfo? ParseSkillCtor(object?[] args)
    {
        if (args.Length < 11)
        {
            return null;
        }

        string? id = args[0] as string;
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        // ctor(12): (id, name, desc, int tier, hat, badge, skillGroup, perks, priorSkills, requiredDuplicantModel, requiredDlcIds, forbiddenDlcIds)
        // ctor(11): (id, name, desc, string dlcId, int tier, hat, badge, skillGroup, perks, priorSkills, requiredDuplicantModel)
        if (args.Length >= 12)
        {
            int tier = args[3] is int t ? t : 0;
            string hat = args[4] as string ?? "";
            string skillGroup = args[6] as string ?? "";
            string model = NormalizeModel(args[9], skillGroup);
            string[] req = ToStringArray(args[10]);
            string[] forbid = ToStringArray(args[11]);
            return new SkillInfo(id, skillGroup, hat, tier, model, req, forbid, Deprecated: false)
                { PriorSkills = args[8] is List<string> prior ? [.. prior] : [] };
        }
        else
        {
            string dlcId = args[3] as string ?? "";
            int tier = args[4] is int t ? t : 0;
            string hat = args[5] as string ?? "";
            string skillGroup = args[7] as string ?? "";
            string model = NormalizeModel(args[10], skillGroup);
            string[] req = string.IsNullOrEmpty(dlcId) ? [] : [dlcId];
            return new SkillInfo(id, skillGroup, hat, tier, model, req, [], Deprecated: false)
                { PriorSkills = args[9] is List<string> prior ? [.. prior] : [] };
        }
    }

    private static string NormalizeModel(object? value, string skillGroup)
    {
        string? raw = value?.ToString()?.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return skillGroup.Contains("Bionic", StringComparison.OrdinalIgnoreCase) ? "BionicMinion" : "Minion";
        }

        if (raw.Contains("Bionic", StringComparison.OrdinalIgnoreCase))
        {
            return "BionicMinion";
        }

        return raw;
    }

    private static string[] ToStringArray(object? value)
    {
        if (value is string[] arr)
        {
            return arr.Where(s => !string.IsNullOrEmpty(s)).ToArray();
        }

        if (value is object?[] objs)
        {
            return objs.OfType<string>().Where(s => !string.IsNullOrEmpty(s)).ToArray();
        }

        if (value is string s && !string.IsNullOrEmpty(s))
        {
            return [s];
        }

        return [];
    }

    private static void ExtractClothing(
        MetadataReader reader,
        PEReader pe,
        TypeDefinition clothingType,
        List<ClothingInfo> output)
    {
        var empty = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (MethodDefinitionHandle mh in clothingType.GetMethods())
        {
            MethodDefinition md = reader.GetMethodDefinition(mh);
            string mName = reader.GetString(md.Name);
            if ((mName is not (".ctor" or ".cctor")) || md.RelativeVirtualAddress == 0)
            {
                continue;
            }

            MethodBodyBlock body = pe.GetMethodBody(md.RelativeVirtualAddress);
            List<RichOp> ops = DecodeRichIL(reader, body.GetILReader(), empty);
            var stack = new Stack<object?>();
            foreach (RichOp op in ops)
            {
                switch (op.Kind)
                {
                    case RichKind.PushConst:
                        stack.Push(op.Value);
                        break;
                    case RichKind.PushNull:
                        stack.Push(null);
                        break;
                    case RichKind.Dup:
                        stack.Push(stack.Count > 0 ? stack.Peek() : null);
                        break;
                    case RichKind.Pop:
                        if (stack.Count > 0) stack.Pop();
                        break;
                    case RichKind.Call:
                        {
                            var args = new object?[op.ParamCount];
                            for (int a = op.ParamCount - 1; a >= 0; a--)
                            {
                                args[a] = stack.Count > 0 ? stack.Pop() : null;
                            }

                            if (op.PopsThis && stack.Count > 0) stack.Pop();
                            if (op.ReturnsValue) stack.Push(null);

                            // ClothingItems.Add(id, name, desc, outfitType, category, rarity, animFile, ...)
                            if (op.MemberName == "Add" && args.Length >= 7 && args[0] is string id && args[6] is string animFile && animFile.EndsWith("_kanim", StringComparison.OrdinalIgnoreCase))
                            {
                                string outfitType = args[3]?.ToString() ?? "0";
                                string cat = args[4]?.ToString() ?? "";
                                output.Add(new ClothingInfo(id, animFile, outfitType, cat));
                            }
                            else if (op.IsNewObj && op.DeclaringName == "ClothingItemInfo" && args.Length >= 6 && args[0] is string cid && args[5] is string canim && canim.EndsWith("_kanim", StringComparison.OrdinalIgnoreCase))
                            {
                                string cat = args[3]?.ToString() ?? "";
                                output.Add(new ClothingInfo(cid, canim, "Clothing", cat));
                            }

                            break;
                        }
                    default:
                        for (int p = 0; p < op.PopCount && stack.Count > 0; p++) stack.Pop();
                        for (int p = 0; p < op.PushCount; p++) stack.Push(null);
                        break;
                }
            }
        }
    }

    private static void ExtractGeyserMetadata(
        MetadataReader reader,
        PEReader pe,
        TypeDefinition geyserConfigType,
        Dictionary<string, object?> staticValues,
        Dictionary<string, string> prefabAnims,
        List<GeyserTypeSpec> geyserSpecs)
    {
        static float AsFloat(object? v, float fallback) => v switch
        {
            float f => f,
            double d => (float)d,
            int i => i,
            long l => l,
            _ => fallback,
        };

        static int AsInt(object? v, int fallback) => v switch
        {
            int i => i,
            long l => (int)l,
            float f => (int)f,
            _ => fallback,
        };

        foreach (MethodDefinitionHandle mh in geyserConfigType.GetMethods())
        {
            MethodDefinition md = reader.GetMethodDefinition(mh);
            if (md.RelativeVirtualAddress == 0)
            {
                continue;
            }

            MethodBodyBlock body = pe.GetMethodBody(md.RelativeVirtualAddress);
            List<RichOp> ops = DecodeRichIL(reader, body.GetILReader(), staticValues);

            // 1. Extract KAnim stem mappings
            string? pendingAnim = null;
            foreach (RichOp op in ops)
            {
                if (op.Kind != RichKind.PushConst || op.Value is not string s) continue;
                if (s.EndsWith("_kanim", StringComparison.OrdinalIgnoreCase))
                {
                    pendingAnim = s[..^6];
                }
                else if (pendingAnim != null && s.Length is >= 3 and <= 32 && s.All(ch => char.IsLower(ch) || char.IsDigit(ch) || ch == '_'))
                {
                    prefabAnims.TryAdd("GeyserGeneric_" + s, pendingAnim);
                    prefabAnims.TryAdd(s, pendingAnim);
                    pendingAnim = null;
                }
            }

            // 2. Stack-simulate new GeyserType(...) calls for exact eruption/dormancy physics
            var stack = new Stack<object?>();
            foreach (RichOp op in ops)
            {
                switch (op.Kind)
                {
                    case RichKind.PushConst:
                        stack.Push(op.Value);
                        break;
                    case RichKind.PushNull:
                        stack.Push(null);
                        break;
                    case RichKind.Dup:
                        stack.Push(stack.Count > 0 ? stack.Peek() : null);
                        break;
                    case RichKind.Pop:
                        if (stack.Count > 0) stack.Pop();
                        break;
                    case RichKind.NewArr:
                        {
                            int len = stack.Count > 0 && stack.Pop() is int n ? Math.Clamp(n, 0, 32) : 0;
                            stack.Push(new object?[len]);
                            break;
                        }
                    case RichKind.Stelem:
                        {
                            object? val = stack.Count > 0 ? stack.Pop() : null;
                            int idx = stack.Count > 0 && stack.Pop() is int i ? i : -1;
                            if (stack.Count > 0 && stack.Pop() is object?[] arr && idx >= 0 && idx < arr.Length)
                            {
                                arr[idx] = val;
                            }

                            break;
                        }
                    case RichKind.Call:
                        {
                            var args = new object?[op.ParamCount];
                            for (int a = op.ParamCount - 1; a >= 0; a--)
                            {
                                args[a] = stack.Count > 0 ? stack.Pop() : null;
                            }

                            if (op.PopsThis && stack.Count > 0) stack.Pop();
                            if (op.ReturnsValue) stack.Push(null);

                            if (op.IsNewObj && op.DeclaringName == "GeyserType" && args.Length >= 17 && args[0] is string gid)
                            {
                                // 18-param has requiredDlcIds/forbiddenDlcIds at [7],[8]; 17-param starts iteration bounds at [7]
                                int off = args.Length >= 18 ? 9 : 7;
                                int elemHash = AsInt(args[1], 0);
                                float tempK = AsFloat(args[3], 300f);
                                float minRate = AsFloat(args[4], 1000f);
                                float maxRate = AsFloat(args[5], 2000f);
                                float maxPress = AsFloat(args[6], 5f);
                                float minIterLen = AsFloat(args[off], 60f);
                                float maxIterLen = AsFloat(args[off + 1], 1140f);
                                float minIterPct = AsFloat(args[off + 2], 0.1f);
                                float maxIterPct = AsFloat(args[off + 3], 0.9f);
                                float minYearLen = AsFloat(args[off + 4], 15000f);
                                float maxYearLen = AsFloat(args[off + 5], 135000f);
                                float minYearPct = AsFloat(args[off + 6], 0.4f);
                                float maxYearPct = AsFloat(args[off + 7], 0.8f);

                                geyserSpecs.Add(new GeyserTypeSpec(
                                    gid, elemHash, tempK, minRate, maxRate, maxPress,
                                    minIterLen, maxIterLen, minIterPct, maxIterPct,
                                    minYearLen, maxYearLen, minYearPct, maxYearPct));
                            }

                            break;
                        }
                    default:
                        for (int p = 0; p < op.PopCount && stack.Count > 0; p++) stack.Pop();
                        for (int p = 0; p < op.PushCount; p++) stack.Push(null);
                        break;
                }
            }
        }
    }

    private static void ExtractConfigAnim(
        MetadataReader reader,
        PEReader pe,
        TypeDefinition configType,
        GameAssemblies assemblies,
        Dictionary<string, string> prefabAnims)
    {
        string typeName = reader.GetString(configType.Name);
        string ns = reader.GetString(configType.Namespace);
        string full = string.IsNullOrEmpty(ns) ? typeName : ns + "." + typeName;

        string? id = null;
        try
        {
            Type? runtime = assemblies.Game.GetType(full);
            FieldInfo? idField = runtime?.GetField("ID", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (idField?.FieldType == typeof(string))
            {
                id = idField.IsLiteral ? idField.GetRawConstantValue() as string : idField.GetValue(null) as string;
            }
        }
        catch
        {
        }

        if (string.IsNullOrWhiteSpace(id) || prefabAnims.ContainsKey(id))
        {
            return;
        }

        var empty = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (MethodDefinitionHandle mh in configType.GetMethods())
        {
            MethodDefinition md = reader.GetMethodDefinition(mh);
            string mName = reader.GetString(md.Name);
            if (md.RelativeVirtualAddress == 0 || mName is not ("CreateBuildingDef" or "CreatePrefab" or "CreatePlacedEntity" or "ConfigureBuildingTemplate"))
            {
                continue;
            }

            MethodBodyBlock body = pe.GetMethodBody(md.RelativeVirtualAddress);
            List<RichOp> ops = DecodeRichIL(reader, body.GetILReader(), empty);
            foreach (RichOp op in ops)
            {
                if (op.Kind == RichKind.PushConst && op.Value is string s && s.EndsWith("_kanim", StringComparison.OrdinalIgnoreCase) && !s.StartsWith("anim_interacts_", StringComparison.OrdinalIgnoreCase))
                {
                    prefabAnims[id] = s[..^6];
                    return;
                }
            }
        }
    }

    private enum RichKind
    {
        PushConst,
        PushNull,
        Dup,
        Pop,
        NewArr,
        Stelem,
        Ldfld,
        Stfld,
        Call,
        Other,
    }

    private readonly record struct RichOp(
        RichKind Kind,
        object? Value = null,
        string? DeclaringName = null,
        string? MemberName = null,
        int ParamCount = 0,
        bool PopsThis = false,
        bool ReturnsValue = false,
        bool IsNewObj = false,
        int PopCount = 0,
        int PushCount = 0);

    private static List<RichOp> DecodeRichIL(MetadataReader reader, BlobReader il, Dictionary<string, object?> staticValues, bool? expansion = null)
    {
        var list = new List<RichOp>();
        while (il.RemainingBytes > 0)
        {
            byte op = il.ReadByte();
            if (op == 0xFE)
            {
                if (il.RemainingBytes == 0) break;
                byte ext = il.ReadByte();
                switch (ext)
                {
                    case 0x01: case 0x02: case 0x03: case 0x04: case 0x05:
                        list.Add(new RichOp(RichKind.Other, PopCount: 2, PushCount: 1));
                        break;
                    case 0x06: case 0x07: case 0x15: case 0x16: case 0x18:
                        il.ReadInt32();
                        list.Add(new RichOp(RichKind.Other, PopCount: 0, PushCount: 1));
                        break;
                    case 0x09: case 0x0A: case 0x0C: case 0x0D:
                        il.ReadInt16();
                        list.Add(new RichOp(RichKind.PushNull));
                        break;
                    case 0x0B: case 0x0E:
                        il.ReadInt16();
                        list.Add(new RichOp(RichKind.Pop));
                        break;
                    case 0x12:
                        il.ReadByte();
                        break;
                    case 0x14:
                        break;
                    default:
                        break;
                }

                continue;
            }

            switch (op)
            {
                // A conditional expression creates one argument. Follow one arm of the
                // perk-list expression to its join instead of pushing both lists.
                case 0x2C or 0x2D or 0x39 or 0x3A when expansion.HasValue &&
                    list.LastOrDefault() is { DeclaringName: "DlcManager", MemberName: "IsExpansion1Active" }:
                    int jump = op is 0x2C or 0x2D ? il.ReadSByte() : il.ReadInt32();
                    list.Add(new RichOp(RichKind.Pop));
                    if (expansion.Value == (op is 0x2D or 0x3A))
                    {
                        if (jump < 0 || jump > il.RemainingBytes) throw new InvalidDataException("Invalid skill branch.");
                        il.Offset += jump;
                    }
                    break;
                case 0x2B or 0x38 when expansion.HasValue:
                    int displacement = op == 0x2B ? il.ReadSByte() : il.ReadInt32();
                    if (displacement > 0 && displacement <= il.RemainingBytes) il.Offset += displacement;
                    break;
                case 0x14: // ldnull
                    list.Add(new RichOp(RichKind.PushNull));
                    break;
                case >= 0x15 and <= 0x1E: // ldc.i4.m1 .. ldc.i4.8
                    list.Add(new RichOp(RichKind.PushConst, Value: op - 0x16));
                    break;
                case 0x1F: // ldc.i4.s
                    list.Add(new RichOp(RichKind.PushConst, Value: (int)il.ReadSByte()));
                    break;
                case 0x20: // ldc.i4
                    list.Add(new RichOp(RichKind.PushConst, Value: il.ReadInt32()));
                    break;
                case 0x21: // ldc.i8
                    list.Add(new RichOp(RichKind.PushConst, Value: il.ReadInt64()));
                    break;
                case 0x22: // ldc.r4
                    list.Add(new RichOp(RichKind.PushConst, Value: il.ReadSingle()));
                    break;
                case 0x23: // ldc.r8
                    list.Add(new RichOp(RichKind.PushConst, Value: il.ReadDouble()));
                    break;
                case 0x25: // dup
                    list.Add(new RichOp(RichKind.Dup));
                    break;
                case 0x26: // pop
                    list.Add(new RichOp(RichKind.Pop));
                    break;
                case 0x72: // ldstr
                    {
                        int token = il.ReadInt32();
                        string text = reader.GetUserString(MetadataTokens.UserStringHandle(token & 0x00FFFFFF));
                        list.Add(new RichOp(RichKind.PushConst, Value: text));
                        break;
                    }
                case 0x7B: // ldfld
                case 0x7E: // ldsfld
                case 0x7F: // ldsflda
                    {
                        int token = il.ReadInt32();
                        (string decl, string name) = ResolveFieldName(reader, token);
                        if (op is 0x7E or 0x7F)
                        {
                            if (staticValues.TryGetValue($"{decl}.{name}", out object? val) || staticValues.TryGetValue($"{Short(decl)}.{name}", out val))
                            {
                                list.Add(new RichOp(RichKind.PushConst, Value: val, DeclaringName: Short(decl), MemberName: name));
                            }
                            else
                            {
                                list.Add(new RichOp(RichKind.PushConst, Value: name, DeclaringName: Short(decl), MemberName: name));
                            }
                        }
                        else
                        {
                            list.Add(new RichOp(RichKind.Ldfld, DeclaringName: Short(decl), MemberName: name));
                        }

                        break;
                    }
                case 0x7D: // stfld
                    {
                        int token = il.ReadInt32();
                        (string decl, string name) = ResolveFieldName(reader, token);
                        list.Add(new RichOp(RichKind.Stfld, DeclaringName: Short(decl), MemberName: name));
                        break;
                    }
                case 0x80: // stsfld
                    var field = ResolveFieldName(reader, il.ReadInt32());
                    list.Add(new RichOp(RichKind.Pop, DeclaringName: Short(field.Item1), MemberName: field.Item2));
                    break;
                case 0x8D: // newarr
                    var arrayType = ParentName(reader, MetadataTokens.EntityHandle(il.ReadInt32()));
                    list.Add(new RichOp(RichKind.NewArr, DeclaringName: arrayType));
                    break;
                case 0xA2: // stelem.ref
                    list.Add(new RichOp(RichKind.Stelem));
                    break;
                case 0x28: // call
                case 0x6F: // callvirt
                case 0x73: // newobj
                    {
                        int token = il.ReadInt32();
                        bool isNewObj = op == 0x73;
                        (string decl, string name, int paramCount, bool hasThis, bool retVal) = ResolveCallMeta(reader, token, isNewObj);
                        list.Add(new RichOp(
                            RichKind.Call,
                            DeclaringName: Short(decl),
                            MemberName: name,
                            ParamCount: paramCount,
                            PopsThis: hasThis && !isNewObj,
                            ReturnsValue: isNewObj || retVal,
                            IsNewObj: isNewObj));
                        break;
                    }
                case 0x45: // switch
                    {
                        int count = il.ReadInt32();
                        il.Offset += count * 4;
                        list.Add(new RichOp(RichKind.Pop));
                        break;
                    }
                default:
                    {
                        int len = GetOpLen(op);
                        if (len > 0 && il.RemainingBytes >= len)
                        {
                            il.Offset += len;
                        }

                        int pop = GetOpPop(op);
                        int push = GetOpPush(op);
                        list.Add(new RichOp(RichKind.Other, Value: op, PopCount: Math.Max(0, pop), PushCount: Math.Max(0, push)));
                        break;
                    }
            }
        }

        return list;
    }

    private static (string Decl, string Name) ResolveFieldName(MetadataReader reader, int token)
    {
        try
        {
            EntityHandle handle = MetadataTokens.EntityHandle(token);
            if (handle.Kind == HandleKind.FieldDefinition)
            {
                FieldDefinition fd = reader.GetFieldDefinition((FieldDefinitionHandle)handle);
                TypeDefinition td = reader.GetTypeDefinition(fd.GetDeclaringType());
                string ns = reader.GetString(td.Namespace);
                string tname = reader.GetString(td.Name);
                return (string.IsNullOrEmpty(ns) ? tname : ns + "." + tname, reader.GetString(fd.Name));
            }

            if (handle.Kind == HandleKind.MemberReference)
            {
                MemberReference mr = reader.GetMemberReference((MemberReferenceHandle)handle);
                string decl = ParentName(reader, mr.Parent);
                return (decl, reader.GetString(mr.Name));
            }
        }
        catch
        {
        }

        return ("", "");
    }

    private static (string Decl, string Name, int ParamCount, bool HasThis, bool ReturnsValue) ResolveCallMeta(MetadataReader reader, int token, bool isNewObj)
    {
        try
        {
            EntityHandle handle = MetadataTokens.EntityHandle(token);
            BlobHandle sigHandle = default;
            string decl = "";
            string name = "";
            if (handle.Kind == HandleKind.MethodDefinition)
            {
                MethodDefinition md = reader.GetMethodDefinition((MethodDefinitionHandle)handle);
                TypeDefinition td = reader.GetTypeDefinition(md.GetDeclaringType());
                decl = reader.GetString(td.Name);
                name = reader.GetString(md.Name);
                sigHandle = md.Signature;
            }
            else if (handle.Kind == HandleKind.MemberReference)
            {
                MemberReference mr = reader.GetMemberReference((MemberReferenceHandle)handle);
                decl = ParentName(reader, mr.Parent);
                if (mr.Parent.Kind == HandleKind.TypeSpecification)
                {
                    var spec = reader.GetBlobReader(reader.GetTypeSpecification((TypeSpecificationHandle)mr.Parent).Signature);
                    if (spec.ReadSignatureTypeCode() == SignatureTypeCode.GenericTypeInstance &&
                        spec.ReadSignatureTypeCode() == SignatureTypeCode.TypeHandle)
                        decl = ParentName(reader, spec.ReadTypeHandle());
                }
                name = reader.GetString(mr.Name);
                sigHandle = mr.Signature;
            }
            else if (handle.Kind == HandleKind.MethodSpecification)
            {
                MethodSpecification ms = reader.GetMethodSpecification((MethodSpecificationHandle)handle);
                return ResolveCallMeta(reader, MetadataTokens.GetToken(ms.Method), isNewObj);
            }

            if (!sigHandle.IsNil)
            {
                BlobReader sig = reader.GetBlobReader(sigHandle);
                byte header = sig.ReadByte();
                bool hasThis = (header & 0x20) != 0;
                if ((header & 0x10) != 0)
                {
                    sig.ReadCompressedInteger();
                }

                int paramCount = sig.ReadCompressedInteger();
                byte retType = sig.ReadByte();
                bool returnsValue = retType != 0x01; // ELEMENT_TYPE_VOID
                return (decl, name, paramCount, hasThis, returnsValue);
            }
        }
        catch
        {
        }

        return ("", "", 0, false, isNewObj);
    }

    private static string ParentName(MetadataReader reader, EntityHandle parent)
    {
        return parent.Kind switch
        {
            HandleKind.TypeDefinition => reader.GetString(reader.GetTypeDefinition((TypeDefinitionHandle)parent).Name),
            HandleKind.TypeReference => reader.GetString(reader.GetTypeReference((TypeReferenceHandle)parent).Name),
            _ => "",
        };
    }

    private static int GetOpLen(byte op) => op switch
    {
        >= 0x0E and <= 0x13 => 1,
        >= 0x2B and <= 0x37 => 1,
        0x29 or 0x2A => 0,
        >= 0x38 and <= 0x44 => 4,
        0x70 or 0x71 or 0x74 or 0x75 or 0x79 or 0x7A or 0x7C or 0x7F or 0x81 or 0x8C or 0x8F or 0xA3 or 0xA4 or 0xA5 or 0xC2 or 0xC6 or 0xD0 => 4,
        0xDD => 4,
        0xDE => 1,
        _ => 0,
    };

    private static int GetOpPop(byte op) => op switch
    {
        >= 0x0A and <= 0x0D => 1,
        0x13 => 1,
        0x26 => 1,
        >= 0x2C and <= 0x2D => 1,
        >= 0x2E and <= 0x37 => 2,
        >= 0x39 and <= 0x3A => 1,
        >= 0x3B and <= 0x44 => 2,
        >= 0x58 and <= 0x64 => 2,
        0x65 or 0x66 => 1,
        >= 0x67 and <= 0x6E => 1,
        >= 0x8F and <= 0x9A => 2,
        >= 0x9C and <= 0xA2 => 3,
        _ => 0,
    };

    private static int GetOpPush(byte op) => op switch
    {
        >= 0x02 and <= 0x09 => 1,
        >= 0x0E and <= 0x12 => 1,
        >= 0x58 and <= 0x6E => 1,
        0x74 or 0x75 or 0x79 or 0x7C or 0x7F or 0x8C or 0x8E or 0xD0 => 1,
        >= 0x8F and <= 0x9A => 1,
        _ => 0,
    };
}

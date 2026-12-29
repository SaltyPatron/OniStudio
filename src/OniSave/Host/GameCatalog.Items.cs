using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace OniSave.Host;

public sealed partial class GameCatalog
{
    // FOOD_TYPES runs platform subscription checks in its static initializer. Read the
    // constructors without executing that initializer or pretending to own any DLC.
    private static Dictionary<string, string> ReadItemMetadata(string install, List<PrefabInfo> prefabs, Dictionary<string, string> strings, Dictionary<string, string> labels, Dictionary<string, BuildingSize> sizes)
    {
        var game = GameAssemblies.Load(install);
        var constants = BuildStaticConstantLookup(game);
        var supplies = new Dictionary<string, MedicalUse>(StringComparer.Ordinal);
        var food = new Dictionary<string, Nutrition>(StringComparer.Ordinal);
        var recipes = new Dictionary<string, List<ItemRecipe>>(StringComparer.Ordinal);
        var categories = new Dictionary<string, string>(StringComparer.Ordinal);
        if (game.Require("GameTags").GetField("AllCategories")?.GetValue(null) is not System.Collections.IEnumerable resourceTags)
            throw new InvalidDataException("Missing ONI resource categories.");
        foreach (var tag in resourceTags)
        {
            if (tag.ToString() is not { Length: > 0 } name) continue;
            categories[name] = strings.GetValueOrDefault("STRINGS.MISC.TAGS." + name.ToUpperInvariant(), name);
        }
        var materials = new Dictionary<string, string>(StringComparer.Ordinal);
        var equipment = new Dictionary<string, EquipmentSpec>(StringComparer.Ordinal);
        var units = new Dictionary<string, UnitSpec>(StringComparer.Ordinal);
        var capacities = new Dictionary<string, float>(StringComparer.Ordinal);
        var slots = game.Require("TUNING.EQUIPMENT").GetNestedTypes().Select(t => t.GetField("SLOT")?.GetValue(null))
            .OfType<string>().ToHashSet();
        var sim = game.Require("SimHashes");
        var elements = Enum.GetNames(sim).ToDictionary(n => Convert.ToInt32(Enum.Parse(sim, n)), n => n);
        var tags = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var f in game.Require("TUNING.MEDICINE").GetFields(BindingFlags.Static | BindingFlags.Public))
        {
            if (f.FieldType.Name != "MedicineInfo" || f.GetValue(null) is not object data) continue;
            object? Read(string key) => f.FieldType.GetField(key)?.GetValue(data);
            if (Read("id") is not string id) continue;
            var cures = new[] { "curedSicknesses", "curedEffects" }
                .SelectMany(k => Read(k) as IEnumerable<string> ?? []).ToArray();
            supplies[id] = new MedicalUse(Read("doctorStationId") as string, Read("effect") as string, cures);
        }

        using var stream = File.OpenRead(Path.Combine(game.ManagedDirectory, "Assembly-CSharp.dll"));
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var configs = new List<(TypeDefinition Type, string? Id)>();
        UnitSpec? seedUnits = null;
        var seedTemplate = game.Require("EntityTemplates").GetMethod("CreateAndRegisterSeedForPlantAsFood");
        if (seedTemplate != null)
        {
            var seedMethod = reader.GetMethodDefinition((MethodDefinitionHandle)System.Reflection.Metadata.Ecma335.MetadataTokens.EntityHandle(seedTemplate.MetadataToken));
            var seedOps = DecodeRichIL(reader, pe.GetMethodBody(seedMethod.RelativeVirtualAddress).GetILReader(), constants);
            int index = seedOps.FindIndex(o => o.MemberName == "CreateLooseEntity");
            if (index >= 0) seedUnits = LooseUnits(seedOps, index);
        }
        var entityConfig = game.Require("IEntityConfig");
        var bankType = game.Require("Electrobank");
        var banks = new Dictionary<string, BankSpec>(StringComparer.Ordinal);
        var buildingConfig = game.Require("IBuildingConfig");
        TypeDefinitionHandle foods = default;
        foreach (var handle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(handle);
            string name = reader.GetString(type.Name);
            if (name == "FOOD_TYPES") foods = handle;
            if (!name.EndsWith("Config", StringComparison.Ordinal) &&
                !buildingConfig.IsAssignableFrom(game.Game.GetType(name)) && !entityConfig.IsAssignableFrom(game.Game.GetType(name))) continue;
            string? id = null;
            var field = game.Game.GetType(name)?.GetField("ID", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (field?.FieldType == typeof(string) && (field.IsLiteral || field.DeclaringType!.GetInterfaces().Any(t => t.Name == "IEntityConfig")))
            {
                try { id = (field.IsLiteral ? field.GetRawConstantValue() : field.GetValue(null)) as string; }
                catch (Exception ex) when (ex is TypeInitializationException or TargetInvocationException) { /* Needs a running game scene. */ }
                if (id != null) constants[name + ".ID"] = id;
            }
            // Static building IDs are often assigned literals in the type initializer.
            // Read the instruction pair without running a Unity-dependent initializer.
            if (id == null && field?.FieldType == typeof(string))
            {
                foreach (var methodHandle in type.GetMethods())
                {
                    var initializer = reader.GetMethodDefinition(methodHandle);
                    if (initializer.RelativeVirtualAddress == 0 || reader.GetString(initializer.Name) != ".cctor") continue;
                    var ops = DecodeRichIL(reader, pe.GetMethodBody(initializer.RelativeVirtualAddress).GetILReader(), constants);
                    for (int i = 1; i < ops.Count; i++)
                        if (ops[i].MemberName == "ID" && ops[i].DeclaringName == name && ops[i].Kind == RichKind.Pop &&
                            ops[i - 1].Value is string literal)
                            constants[name + ".ID"] = id = literal;
                }
            }
            configs.Add((type, id));
        }
        if (foods.IsNil) throw new InvalidDataException("Missing ONI food tuning. Check the installed game version.");
        foreach (var handle in reader.GetTypeDefinition(foods).GetMethods())
        {
            var method = reader.GetMethodDefinition(handle);
            if (reader.GetString(method.Name) != ".cctor") continue;
            var ops = DecodeRichIL(reader, pe.GetMethodBody(method.RelativeVirtualAddress).GetILReader(), constants);
            ReadNutrition(ops, food, constants);
        }
        if (food.Count == 0) throw new InvalidDataException("Unable to read the installed game's food definitions.");

        foreach (var (type, id) in configs)
        {
            foreach (var handle in type.GetMethods())
            {
                var method = reader.GetMethodDefinition(handle);
                if (method.RelativeVirtualAddress == 0) continue;
                string name = reader.GetString(method.Name);
                if (name == "DoPostConfigure" && id != null)
                {
                    var post = DecodeRichIL(reader, pe.GetMethodBody(method.RelativeVirtualAddress).GetILReader(), constants);
                    if (ReadOxygenCapacity(post, game) is float capacity) capacities.Add(id, capacity);
                    continue;
                }
                if (name is not ("CreateBuildingDef" or "CreateEquipmentDef" or "CreatePrefab" or "CreatePrefabs" or "ConfigureBuildingTemplate" or "DoPostConfigureComplete")
                    && !name.Contains("Recipe", StringComparison.Ordinal)) continue;
                var ops = DecodeRichIL(reader, pe.GetMethodBody(method.RelativeVirtualAddress).GetILReader(), constants);
                if (name == "CreateEquipmentDef")
                {
                    // EquipmentTemplates.CreateEquipmentDef starts with ID, slot, output SimHash and mass.
                    int call = ops.FindIndex(op => op.MemberName == "CreateEquipmentDef" && op.DeclaringName == "EquipmentTemplates");
                    for (int i = 0; i + 3 < call; i++)
                    {
                        if (ops[i].Value is not string key || ops[i + 1].Value is not string slot || !slots.Contains(slot)
                            || ops[i + 2].Value is not int hash || !elements.TryGetValue(hash, out var material)
                            || ops[i + 3].Value is not (int or float)) continue;
                        float mass = Convert.ToSingle(ops[i + 3].Value);
                        if (mass <= 0 || !float.IsFinite(mass)) continue;
                        equipment[key] = new(slot, material, mass);
                        units[key] = new(mass, true);
                        materials[key] = material;
                        break;
                    }
                    continue;
                }
                if (name == "CreateBuildingDef")
                {
                    // BuildingTemplates.CreateBuildingDef begins with prefab ID, width, height, animation.
                    var call = ops.FindIndex(o => o.MemberName == "CreateBuildingDef");
                    for (int i = 0; i + 3 < call; i++)
                    {
                        if (ops[i].Value is string prefab && (id == null || id == prefab)
                            && ops[i + 1].Value is int w && w > 0 && ops[i + 2].Value is int h && h > 0
                            && (ops[i + 3].Value is string ||
                                (i + 4 < call && ops[i + 3].Value is int && ops[i + 4].Value is string)))
                        {
                            sizes[prefab] = new(w, h);
                            break;
                        }
                    }
                    continue;
                }
                if (id != null && name == "CreatePrefab")
                {
                    if (ops.Any(op => op.MemberName is "CreateAndRegisterSeedForPlant" or "CreateAndRegisterSeedForPlantAsFood") &&
                        game.Game.GetType(reader.GetString(type.Name))?.GetField("SEED_ID") is { IsLiteral: true } seed &&
                        seed.GetRawConstantValue() is string seedId)
                    {
                        if (seedUnits != null) units[seedId] = seedUnits;
                    }
                    // The SimHashes argument to CreateLooseEntity is emitted even for optional defaults.
                    int create = ops.FindIndex(o => o.MemberName == "CreateLooseEntity");
                    if (create >= 0)
                    {
                        if (LooseUnits(ops, create) is { } spec) units[id] = spec;
                        var args = ops.Take(create);
                        string? labelKey = args.FirstOrDefault(o => o.MemberName == "NAME").DeclaringName;
                        if (labelKey != null && labels.TryGetValue(labelKey, out var label)) labels.TryAdd(id, label);
                        var material = args.LastOrDefault(o => o.Kind == RichKind.PushConst &&
                            o.Value is int hash && hash != 0 && elements.ContainsKey(hash));
                        if (material.Value is int value) materials[id] = elements[value];
                    }
                    if (game.Game.GetType(id) is Type component && bankType.IsAssignableFrom(component) &&
                        ops.Any(op => op.MemberName == "ChargedPortableBattery"))
                    {
                        var config = game.Require(reader.GetString(type.Name));
                        float Field(string key) => (float)bankType.GetField(key, BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
                        float? Tuning(string key) => config.GetField(key)?.GetRawConstantValue() as float?;
                        float? massOnLoad = null;
                        var restore = component.GetMethod("OnDeserialized", BindingFlags.Instance | BindingFlags.NonPublic);
                        if (restore != null)
                        {
                            var restoreMethod = reader.GetMethodDefinition((MethodDefinitionHandle)System.Reflection.Metadata.Ecma335.MetadataTokens.EntityHandle(restore.MetadataToken));
                            var restoreOps = DecodeRichIL(reader, pe.GetMethodBody(restoreMethod.RelativeVirtualAddress).GetILReader(), constants);
                            int setter = restoreOps.FindIndex(o => o.DeclaringName == "PrimaryElement" && o.MemberName == "set_Mass");
                            if (setter > 0 && restoreOps[setter - 1].Value is float kg) massOnLoad = kg;
                        }
                        banks[id] = new(component.Name, Field("capacity"), Field("MAX_HEALTH"), Field("RADIATION_EMITTER_TIMEOUT"),
                            Tuning("POWER_DURATION"), Tuning("SELF_CHARGE_WATTAGE"), massOnLoad);
                    }
                    tags[id] = ops.Where(o => o.Kind == RichKind.PushConst && o.DeclaringName == "GameTags")
                        .Select(o => o.MemberName!).ToHashSet(StringComparer.Ordinal);
                }
                ReadRecipes(ops, elements, recipes, food, supplies);
            }
        }

        var ingredients = recipes.SelectMany(pair => pair.Value.SelectMany(recipe => recipe.Inputs)
                .SelectMany(slot => slot.Choices).Distinct().Select(input => (input, pair.Key)))
            .ToLookup(pair => pair.input, pair => pair.Key, StringComparer.Ordinal);
        var seen = prefabs.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        foreach (string id in food.Keys.Concat(supplies.Keys).Concat(equipment.Keys).Concat(elements.Values.Where(ingredients.Contains)))
            if (seen.Add(id)) prefabs.Add(new PrefabInfo(id, "Item / Entity"));
        for (int i = 0; i < prefabs.Count; i++)
        {
            var item = prefabs[i];
            var groups = new List<string>();
            bool Has(string tag) => tags.TryGetValue(item.Id, out var set) && set.Contains(tag);
            food.TryGetValue(item.Id, out var meal);
            supplies.TryGetValue(item.Id, out var medicine);
            var resources = tags.GetValueOrDefault(item.Id)?.Where(categories.ContainsKey).ToHashSet() ?? [];
            if (equipment.TryGetValue(item.Id, out var gear))
            {
                groups.Add("Equipment / Suit");
                if (capacities.TryGetValue(item.Id, out float capacity)) gear = gear with { OxygenCapacityKg = capacity };
            }
            if (meal != null) resources.Add(meal.Kcal > 0 ? "Edible" : "CookingIngredient");
            if (medicine != null) resources.Add(medicine.Station == null ? "Medicine" : "MedicalSupplies");
            if (item.Category == "Critter Egg") resources.Add("Egg");
            if (item.Category == "Plant Seed") resources.Add("Seed");
            if (resources.Contains("Edible")) groups.Add("Food");
            if (resources.Contains("CookingIngredient") || ingredients[item.Id].Any(food.ContainsKey)) groups.Add("Ingredients");
            if (ingredients[item.Id].Any(supplies.ContainsKey)) groups.Add("Medicine ingredients");
            if (resources.Contains("MedicalSupplies") || resources.Contains("Medicine")) groups.Add("Medical Supplies");
            if (medicine != null)
            {
                groups.Add(medicine.Station == null ? "Medicine" : "Doctor required");
            }
            if (Has("Creature") || Has("Baby") || Has("WildCreature")) groups.Add("Critter");
            if (Has("IndustrialProduct") || Has("IndustrialIngredient")) groups.Add("Industrial");
            if (Has("Artifact") || Has("TerrestrialArtifact")) groups.Add("Artifact");
            if (Has("Dehydrated")) groups.Add("Dehydrated");
            if (item.Category is not ("Item / Entity" or "Food" or "Medicine")) groups.Add(item.Category);
            if (groups.Count == 0) groups.Add("Item / Entity");
            prefabs[i] = item with { Category = groups[0], Groups = groups.Distinct().ToArray(), Food = meal, Medical = medicine,
                UsedIn = ingredients[item.Id].Order(StringComparer.Ordinal).ToArray(),
                Recipes = recipes.GetValueOrDefault(item.Id)?.ToArray(), Material = materials.GetValueOrDefault(item.Id), Equipment = gear, Units = units.GetValueOrDefault(item.Id), Bank = banks.GetValueOrDefault(item.Id), ResourceTags = resources.Order(StringComparer.Ordinal).ToArray() };
        }
        return categories;
    }

    // EntityTemplates.ConfigBasicEntity sets MassPerUnit only when unitMass is true.
    // Walk back from the call so other numbers, e.g. collision widths, cannot match.
    private static UnitSpec? LooseUnits(List<RichOp> ops, int call)
    {
        if (ops[call].DeclaringName != "EntityTemplates") return null;
        int pending = ops[call].ParamCount - 5;
        int index = call - 1;
        while (pending > 0 && index >= 0)
        {
            var op = ops[index--];
            switch (op.Kind)
            {
                case RichKind.PushConst: case RichKind.PushNull: case RichKind.Dup: pending--; break;
                case RichKind.Ldfld: break;
                case RichKind.Call: pending += op.ParamCount + (op.PopsThis ? 1 : 0) - (op.ReturnsValue ? 1 : 0); break;
                case RichKind.Other when op.PushCount > 0: pending += op.PopCount - op.PushCount; break;
                default: return null;
            }
        }
        if (index < 1 || pending != 0 || ops[index] is not { Kind: RichKind.PushConst, Value: int counted }) return null;
        if (counted == 0) return new(1, false);
        if (counted == 1 && ops[index - 1] is { Kind: RichKind.PushConst, Value: float kg } && kg > 0 && float.IsFinite(kg))
            return new(kg, true);
        return null;
    }

    // SuitTank.OnSpawn converts its saved amount to oxygen. Accept only verified
    // oxygen tanks and constant or rate × duration × ... capacity expressions.
    private static float? ReadOxygenCapacity(List<RichOp> ops, GameAssemblies game)
    {
        int Store(string field) => ops.FindIndex(o => o.Kind == RichKind.Stfld && o.DeclaringName == "SuitTank" && o.MemberName == field);
        int element = Store("element"), tag = Store("elementTag"), i = Store("capacity") - 1;
        if (element < 1 || ops[element - 1].Value is not "Oxygen" || tag < 1 ||
            ops[tag - 1] is not { DeclaringName: "GameTags", MemberName: "Breathable" } || i < 0) return null;
        var factors = new Stack<float>();
        while (i >= 2 && ops[i] is { Kind: RichKind.Other, Value: (byte)0x5a } &&
               ops[i - 1] is { Kind: RichKind.PushConst, Value: float factor })
        {
            factors.Push(factor);
            i -= 2;
        }
        float capacity;
        if (ops[i] is { Kind: RichKind.PushConst, Value: float literal }) capacity = literal;
        else if (i >= 2 && ops[i] is { Kind: RichKind.Ldfld, MemberName: "OXYGEN_USED_PER_SECOND" } &&
                 ops[i - 1].MemberName == "BaseStats" && ops[i - 2] is { DeclaringName: "DUPLICANTSTATS", MemberName: "STANDARD" })
        {
            var standard = game.Require("TUNING.DUPLICANTSTATS").GetField("STANDARD")?.GetValue(null);
            var stats = standard?.GetType().GetField("BaseStats")?.GetValue(standard);
            if (stats?.GetType().GetField("OXYGEN_USED_PER_SECOND")?.GetValue(stats) is not float rate) return null;
            capacity = rate;
        }
        else return null;
        foreach (float factor in factors) capacity *= factor;
        return float.IsFinite(capacity) && capacity > 0 ? capacity : null;
    }

    // Each RecipeElement is one slot. A Tag[] inside that slot offers alternatives.
    // Only literal quantities are displayed. Never choose an alternative for the player.
    private static void ReadRecipes(List<RichOp> ops, Dictionary<int, string> elements,
        Dictionary<string, List<ItemRecipe>> recipes, Dictionary<string, Nutrition> food, Dictionary<string, MedicalUse> supplies)
    {
        List<List<RecipeSlot>> arrays = [];
        var choices = new List<string>();
        float? amount = null;
        string? station = null;
        foreach (var op in ops)
        {
            if (op.Kind == RichKind.NewArr && op.DeclaringName == "RecipeElement")
            {
                arrays.Add([]);
                choices.Clear();
                amount = null;
            }
            if (arrays.Count == 0) continue;
            if (op.Kind == RichKind.PushConst)
            {
                if (op.Value is string { Length: > 0 } value) choices.Add(value);
                else if (op.Value is int hash && elements.TryGetValue(hash, out var element) && hash != 0)
                    choices.Add(element);
                else if (op.Value is float quantity) amount = quantity;
            }
            if (op.IsNewObj && op.DeclaringName == "RecipeElement")
            {
                arrays[^1].Add(new RecipeSlot(choices.Distinct().ToArray(), amount));
                choices.Clear();
                amount = null;
            }
            if (op.MemberName == "MakeRecipeID" && choices.Count == 1) station = choices[0];
            if (!op.IsNewObj || op.DeclaringName != "ComplexRecipe") continue;
            if (arrays.Count == 2)
            {
                foreach (var result in arrays[1])
                foreach (string product in result.Choices.Where(x => food.ContainsKey(x) || supplies.ContainsKey(x)))
                {
                    if (!recipes.TryGetValue(product, out var list)) recipes[product] = list = [];
                    list.Add(new ItemRecipe(station, arrays[0].ToArray(), result.Amount));
                }
            }
            arrays.Clear();
            choices.Clear();
            station = null;
        }
    }

    private static void ReadNutrition(List<RichOp> ops, Dictionary<string, Nutrition> output, Dictionary<string, object?> constants)
    {
        List<object?> values = [];
        string? last = null;
        foreach (var op in ops)
        {
            switch (op.Kind)
            {
                case RichKind.PushConst:
                    values.Add(op.DeclaringName == "FOOD_TYPES" && op.MemberName != null
                        ? constants.GetValueOrDefault("FOOD_TYPES." + op.MemberName) : op.Value);
                    break;
                case RichKind.PushNull: values.Add(null); break;
                case RichKind.Ldfld when op.MemberName == "CaloriesPerUnit" && values.LastOrDefault() is string source:
                    values[^1] = output[source].Kcal * 1000f;
                    break;
                case RichKind.Other when op.Value is byte code && code is 0x58 or 0x59 or 0x5A or 0x5B:
                    float x = Convert.ToSingle(values[^2]), y = Convert.ToSingle(values[^1]);
                    values.RemoveAt(values.Count - 1);
                    values[^1] = code switch { 0x58 => x + y, 0x59 => x - y, 0x5A => x * y, _ => x / y };
                    break;
                case RichKind.Call when op.IsNewObj && op.DeclaringName == "FoodInfo":
                    var args = values.TakeLast(op.ParamCount).ToArray();
                    if (args.Length != op.ParamCount || args[0] is not string id || id == "ID" || args.Length is < 8 or > 10)
                        throw new InvalidDataException("Unsupported FoodInfo constructor in local ONI installation.");
                    int start = args.Length == 8 ? 2 : 1;
                    string[] dlcs = start == 2 ? ToStringArray(args[1]) : ToStringArray(args[^2]);
                    output[id] = new Nutrition(Convert.ToSingle(args[start]) / 1000f, Convert.ToInt32(args[start + 1]),
                        args.Length == 10 && Convert.ToBoolean(args[7]), Convert.ToBoolean(args[start + 5]),
                        Convert.ToSingle(args[start + 4]), Convert.ToSingle(args[start + 2]), Convert.ToSingle(args[start + 3]), dlcs, start == 2 ? [] : ToStringArray(args[^1]));
                    last = id;
                    values.Clear();
                    break;
                case RichKind.Pop when op.DeclaringName == "FOOD_TYPES":
                    constants["FOOD_TYPES." + op.MemberName] = last;
                    values.Clear();
                    break;
            }
        }
    }
}

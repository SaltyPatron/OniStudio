using System.Globalization;
using System.Text.Json;
using OniSave.Host;

namespace OniSave.Sim;

/// <summary>
/// One member of <c>SimHashes</c>. The cell stores <see cref="Hash"/>.
/// Dirt and Tungsten are two members. <see cref="Kind"/> is that member's state.
/// </summary>
public sealed record ElementMember(
    string Name,
    int Hash,
    string Kind,
    string Category,
    float DefaultTemperature = 293.15f,
    float DefaultMass = 1000f,
    float MaxMass = 1000f,
    float LowTemp = 0f,
    float HighTemp = 10000f,
    string LowTempTransitionTarget = "",
    string HighTempTransitionTarget = "",
    float SpecificHeatCapacity = 0f,
    float ThermalConductivity = 0f);

/// <summary>
/// The element set from the installed game's element files.
/// Identity is <see cref="ElementNames.Sdbm"/> of <c>elementId</c>, the same hash <c>SimHashes</c> stores.
/// </summary>
public sealed class ElementCatalog
{
    private static readonly JsonSerializerOptions CacheOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private static ElementCatalog? _current;

    private readonly Dictionary<int, ElementMember> _byHash;
    private readonly Dictionary<string, ElementMember> _byName;

    internal ElementCatalog(IEnumerable<ElementMember> members)
    {
        _byHash = members.ToDictionary(member => member.Hash);
        _byName = _byHash.Values.ToDictionary(member => member.Name, StringComparer.OrdinalIgnoreCase);
    }

    public static ElementCatalog Load()
    {
        if (_current != null)
        {
            return _current;
        }

        return Load(GameAssemblies.FindInstall());
    }

    public static ElementCatalog LoadFresh(string? install)
    {
        ElementCatalog catalog = ReadInstall(install);
        _current = catalog;
        return catalog;
    }

    public static void Use(ElementCatalog catalog)
    {
        _current = catalog;
    }

    public void WriteCache(string path)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        List<MemberFile> members = Members
            .OrderBy(member => member.Name, StringComparer.Ordinal)
            .Select(member => new MemberFile
            {
                Name = member.Name,
                Hash = member.Hash,
                Kind = member.Kind,
                Category = member.Category,
                DefaultTemperature = member.DefaultTemperature,
                DefaultMass = member.DefaultMass,
                MaxMass = member.MaxMass,
                LowTemp = member.LowTemp,
                HighTemp = member.HighTemp,
                LowTempTransitionTarget = member.LowTempTransitionTarget,
                HighTempTransitionTarget = member.HighTempTransitionTarget,
                SpecificHeatCapacity = member.SpecificHeatCapacity,
                ThermalConductivity = member.ThermalConductivity,
            })
            .ToList();
        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(members, CacheOptions));
    }

    public static ElementCatalog? ReadCache(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            List<MemberFile>? members = JsonSerializer.Deserialize<List<MemberFile>>(File.ReadAllBytes(path), CacheOptions);
            if (members == null || members.Count == 0
                || members.All(m => m.DefaultTemperature == 0f && m.DefaultMass == 0f)
                || members.All(m => string.IsNullOrEmpty(m.HighTempTransitionTarget) && string.IsNullOrEmpty(m.LowTempTransitionTarget)))
            {
                return null;
            }

            return new ElementCatalog(members
                .Where(member => member.Name.Length > 0)
                .Select(member => new ElementMember(
                    member.Name,
                    member.Hash,
                    member.Kind,
                    member.Category,
                    member.DefaultTemperature,
                    member.DefaultMass,
                    member.MaxMass,
                    member.LowTemp,
                    member.HighTemp,
                    member.LowTempTransitionTarget ?? "",
                    member.HighTempTransitionTarget ?? "",
                    member.SpecificHeatCapacity,
                    member.ThermalConductivity)));
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static ElementCatalog Load(string? install)
    {
        ElementCatalog catalog = ReadInstall(install);
        _current ??= catalog;
        return catalog;
    }

    private static ElementCatalog ReadInstall(string? install)
    {
        var members = new Dictionary<int, ElementMember>();
        var hashes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (install != null)
        {
            Type simHashes = GameAssemblies.Load(install).Require("SimHashes");
            foreach (string name in Enum.GetNames(simHashes))
                hashes[name] = Convert.ToInt32(Enum.Parse(simHashes, name));

            string directory = Path.Combine(install, "OxygenNotIncluded_Data", "StreamingAssets", "elements");
            foreach (string file in new[] { "solid.yaml", "liquid.yaml", "gas.yaml", "special.yaml" })
            {
                string path = Path.Combine(directory, file);
                if (File.Exists(path))
                {
                    ReadFile(path, members, hashes);
                }
            }
        }

        foreach ((string name, int hash) in hashes)
        {
            if (!members.ContainsKey(hash))
            {
                bool isVac = name is "Vacuum" or "Void" or "COMPOSITION";
                members[hash] = new ElementMember(name, hash, isVac ? "Vacuum" : "", "", isVac ? 0f : 293.15f, isVac ? 0f : 1000f, isVac ? 0f : 1000f, 0f, 10000f);
            }
        }

        return new ElementCatalog(members.Values);
    }

    private sealed class MemberFile
    {
        public string Name { get; set; } = "";

        public int Hash { get; set; }

        public string Kind { get; set; } = "";

        public string Category { get; set; } = "";

        public float DefaultTemperature { get; set; }

        public float DefaultMass { get; set; }

        public float MaxMass { get; set; }

        public float LowTemp { get; set; }

        public float HighTemp { get; set; }

        public string? LowTempTransitionTarget { get; set; }

        public string? HighTempTransitionTarget { get; set; }

        public float SpecificHeatCapacity { get; set; }

        public float ThermalConductivity { get; set; }
    }

    public IReadOnlyCollection<ElementMember> Members => _byHash.Values;

    public string NameOf(int hash)
    {
        return _byHash.TryGetValue(hash, out ElementMember? member) ? member.Name : hash.ToString("X8");
    }

    public string KindOf(int hash)
    {
        return _byHash.TryGetValue(hash, out ElementMember? member) ? member.Kind : "";
    }

    public string CategoryOf(int hash)
    {
        return _byHash.TryGetValue(hash, out ElementMember? member) ? member.Category : "";
    }

    public (float Mass, float Temperature) DefaultsFor(int hash)
    {
        if (_byHash.TryGetValue(hash, out ElementMember? member))
        {
            return (member.DefaultMass, member.DefaultTemperature);
        }

        if (hash == ElementNames.Sdbm("Vacuum") || hash == ElementNames.Sdbm("Void"))
        {
            return (0f, 0f);
        }

        return (1000f, 293.15f);
    }

    public (float Mass, float Temperature) DefaultsFor(string name)
    {
        if (TryGet(name, out ElementMember member))
        {
            return (member.DefaultMass, member.DefaultTemperature);
        }

        if (name.Equals("Vacuum", StringComparison.OrdinalIgnoreCase) || name.Equals("Void", StringComparison.OrdinalIgnoreCase))
        {
            return (0f, 0f);
        }

        return (1000f, 293.15f);
    }

    public (float Mass, float StableTemperatureK) StableDefaultsFor(int hash, float preferredK = ElementThermalPhysics.RoomTempK)
    {
        if (_byHash.TryGetValue(hash, out ElementMember? member))
        {
            return (member.DefaultMass, ElementThermalPhysics.ComputeStableTemperatureK(member, preferredK));
        }

        return DefaultsFor(hash);
    }

    public (float Mass, float StableTemperatureK) StableDefaultsFor(string name, float preferredK = ElementThermalPhysics.RoomTempK)
    {
        if (TryGet(name, out ElementMember member))
        {
            return (member.DefaultMass, ElementThermalPhysics.ComputeStableTemperatureK(member, preferredK));
        }

        return DefaultsFor(name);
    }

    public bool TryGet(int hash, out ElementMember member)
    {
        return _byHash.TryGetValue(hash, out member!);
    }

    public bool TryGet(string name, out ElementMember member)
    {
        return _byName.TryGetValue(name, out member!);
    }

    /// <summary>
    /// True when the installed id's SDBM hash is the <c>SimHashes</c> value.
    /// </summary>
    public static bool HashMatchesEnum(string name)
    {
        return ElementNames.TryGetHash(name, out int hash) && hash == ElementNames.Sdbm(name);
    }

    private static void ReadFile(string path, Dictionary<int, ElementMember> members, Dictionary<string, int> hashes)
    {
        string? name = null;
        string category = "";
        float defaultTemp = -1f;
        float defaultMass = -1f;
        float defaultPressure = -1f;
        float maxMass = -1f;
        float lowTemp = 0f;
        float highTemp = 10000f;
        string lowTarget = "";
        string highTarget = "";
        float shc = 0f;
        float tc = 0f;
        foreach (string raw in File.ReadLines(path))
        {
            string line = raw.Trim();
            if (line.StartsWith("- elementId:", StringComparison.Ordinal) || line.StartsWith("elementId:", StringComparison.Ordinal))
            {
                name = Token(line);
                category = "";
                defaultTemp = -1f;
                defaultMass = -1f;
                defaultPressure = -1f;
                maxMass = -1f;
                lowTemp = 0f;
                highTemp = 10000f;
                lowTarget = "";
                highTarget = "";
                shc = 0f;
                tc = 0f;
            }
            else if (name != null && line.StartsWith("materialCategory:", StringComparison.Ordinal))
            {
                category = Token(line);
            }
            else if (name != null && line.StartsWith("specificHeatCapacity:", StringComparison.Ordinal) && TryFloat(line, out float s))
            {
                shc = s;
            }
            else if (name != null && line.StartsWith("thermalConductivity:", StringComparison.Ordinal) && TryFloat(line, out float k))
            {
                tc = k;
            }
            else if (name != null && line.StartsWith("defaultTemperature:", StringComparison.Ordinal) && TryFloat(line, out float dt))
            {
                defaultTemp = dt;
            }
            else if (name != null && line.StartsWith("defaultMass:", StringComparison.Ordinal) && TryFloat(line, out float dm))
            {
                defaultMass = dm;
            }
            else if (name != null && line.StartsWith("defaultPressure:", StringComparison.Ordinal) && TryFloat(line, out float dp))
            {
                defaultPressure = dp;
            }
            else if (name != null && line.StartsWith("maxMass:", StringComparison.Ordinal) && TryFloat(line, out float mm))
            {
                maxMass = mm;
            }
            else if (name != null && line.StartsWith("lowTemp:", StringComparison.Ordinal) && TryFloat(line, out float lt))
            {
                lowTemp = lt;
            }
            else if (name != null && line.StartsWith("highTemp:", StringComparison.Ordinal) && TryFloat(line, out float ht))
            {
                highTemp = ht;
            }
            else if (name != null && line.StartsWith("lowTempTransitionTarget:", StringComparison.Ordinal))
            {
                lowTarget = Token(line);
            }
            else if (name != null && line.StartsWith("highTempTransitionTarget:", StringComparison.Ordinal))
            {
                highTarget = Token(line);
            }
            else if (name != null && line.StartsWith("state:", StringComparison.Ordinal))
            {
                string state = Token(line);
                int hash = hashes.TryGetValue(name, out int known) ? known : ElementNames.Sdbm(name);
                bool isVac = state == "Vacuum" || name is "Vacuum" or "Void" or "COMPOSITION";
                float resolvedMass;
                if (isVac)
                {
                    resolvedMass = 0f;
                }
                else if (defaultMass > 0f)
                {
                    resolvedMass = defaultMass;
                }
                else if (state == "Gas")
                {
                    resolvedMass = defaultPressure > 0f ? MathF.Round(Math.Clamp(defaultPressure / 50f, 0.5f, 20f), 2) : 2f;
                }
                else
                {
                    resolvedMass = maxMass > 0f ? maxMass : 1000f;
                }

                float resolvedTemp;
                if (isVac)
                {
                    resolvedTemp = 0f;
                }
                else if (defaultTemp > 0f)
                {
                    resolvedTemp = defaultTemp;
                }
                else if (lowTemp > 0f && highTemp < 10000f && highTemp > lowTemp)
                {
                    resolvedTemp = MathF.Round((lowTemp + highTemp) * 0.5f, 2);
                }
                else if (lowTemp > 293.15f)
                {
                    resolvedTemp = lowTemp + 50f;
                }
                else if (highTemp is > 0f and < 293.15f)
                {
                    resolvedTemp = Math.Max(10f, highTemp - 20f);
                }
                else
                {
                    resolvedTemp = 293.15f;
                }

                float resolvedMax = isVac ? 0f : (maxMass > 0f ? maxMass : resolvedMass);
                members[hash] = new ElementMember(name, hash, state, category, resolvedTemp, resolvedMass, resolvedMax, lowTemp, highTemp, lowTarget, highTarget, shc, tc);
                name = null;
            }
        }
    }

    private static bool TryFloat(string line, out float value)
    {
        return float.TryParse(Token(line), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static string Token(string line)
    {
        int colon = line.IndexOf(':');
        string value = line[(colon + 1)..].Trim();
        int comment = value.IndexOf('#');
        if (comment >= 0)
        {
            value = value[..comment].Trim();
        }

        return value.Trim('"');
    }
}

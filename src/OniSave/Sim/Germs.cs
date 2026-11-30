using OniSave.Host;

namespace OniSave.Sim;

/// <summary>
/// One member of <c>Database.Diseases</c>. The id is the content the hash is taken from.
/// A cell's germ count for that member is a scalar. Blank means none of this type.
/// </summary>
public sealed record GermType(string Id, string Name, int Hash);

/// <summary>
/// The germ set the installed game registers, in <c>Database.Diseases</c> order.
/// The germ overlay lists this set. A live cell holds one index into it and one count.
/// </summary>
public static class Germs
{
    public static readonly string[] Ids = ["FoodPoisoning", "SlimeLung", "PollenGerms", "ZombieSpores", "RadiationSickness"];

    public static IReadOnlyList<GermType> Load()
    {
        return Load(GameAssemblies.FindInstall());
    }

    public static IReadOnlyList<GermType> Load(string? install)
    {
        return Load(install, Ids);
    }

    /// <summary>
    /// Uses the disease ids read from this install. An empty list keeps the known five.
    /// </summary>
    public static IReadOnlyList<GermType> Load(IReadOnlyList<string> ids)
    {
        return Load(GameAssemblies.FindInstall(), ids);
    }

    public static IReadOnlyList<GermType> Load(string? install, IReadOnlyList<string> ids)
    {
        IReadOnlyList<string> use = ids.Count > 0 ? ids : Ids;
        Dictionary<string, string> names = ReadNames(install, use);
        var types = new List<GermType>(use.Count);
        foreach (string id in use)
        {
            types.Add(new GermType(id, names.GetValueOrDefault(id, id), ElementNames.Sdbm(id)));
        }

        return types;
    }

    public static bool TryGet(IReadOnlyList<GermType> types, string text, out GermType type)
    {
        foreach (GermType candidate in types)
        {
            if (candidate.Id.Equals(text, StringComparison.OrdinalIgnoreCase) || candidate.Name.Equals(text, StringComparison.OrdinalIgnoreCase))
            {
                type = candidate;
                return true;
            }
        }

        type = null!;
        return false;
    }

    private static Dictionary<string, string> ReadNames(string? install, IReadOnlyList<string> ids)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (install == null)
        {
            return names;
        }

        string path = Path.Combine(install, "OxygenNotIncluded_Data", "StreamingAssets", "strings", "strings_template.pot");
        if (!File.Exists(path))
        {
            return names;
        }

        string? key = null;
        foreach (string raw in File.ReadLines(path))
        {
            string line = raw.Trim();
            if (line.StartsWith("msgctxt \"STRINGS.DUPLICANTS.DISEASES.", StringComparison.Ordinal) && line.EndsWith(".NAME\"", StringComparison.Ordinal))
            {
                key = line["msgctxt \"STRINGS.DUPLICANTS.DISEASES.".Length..^".NAME\"".Length];
            }
            else if (key != null && line.StartsWith("msgid \"", StringComparison.Ordinal))
            {
                string id = ids.FirstOrDefault(candidate => candidate.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? "";
                if (id.Length > 0)
                {
                    names[id] = Plain(line["msgid \"".Length..].TrimEnd('"'));
                }

                key = null;
            }
        }

        return names;
    }

    private static string Plain(string msgid)
    {
        int start = msgid.IndexOf('>');
        int end = msgid.LastIndexOf('<');
        if (start >= 0 && end > start)
        {
            return msgid[(start + 1)..end];
        }

        return msgid;
    }
}

using System.Buffers.Binary;
using System.Text.Json;

namespace OniSave.Save;

/// <summary>
/// One colony file under the user's Klei folder. Autosaves are included.
/// </summary>
public sealed class ColonyFile
{
    public required string Path { get; init; }
    public string FileName => System.IO.Path.GetFileName(Path);

    public required string Label { get; init; }

    public DateTime Written { get; init; }

    public bool AutoSave { get; init; }

    /// <summary>The game's preview beside the save, when that png exists.</summary>
    public string? Preview { get; init; }

    /// <summary>Header colonyGuid. Empty when the header could not be read.</summary>
    public string ColonyId { get; init; } = "";

    /// <summary>Header baseName.</summary>
    public string BaseName { get; init; } = "";

    /// <summary>Header originalSaveName. The game writes the file it saved from.</summary>
    public string OriginalSave { get; init; } = "";

    /// <summary>Header numberOfCycles.</summary>
    public int Cycles { get; init; }

    /// <summary>Header numberOfDuplicants.</summary>
    public int Duplicants { get; init; }

    public override string ToString() => Label;
}

/// <summary>
/// Finds every Oxygen Not Included save the user already has.
/// The header is read. The body is not.
/// </summary>
public static class ColonyFiles
{
    public static IReadOnlyList<ColonyFile> Discover()
    {
        var found = new List<ColonyFile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in Roots())
        {
            foreach (string path in Directory.EnumerateFiles(root, "*.sav", SearchOption.AllDirectories))
            {
                string full = Path.GetFullPath(path);
                if (seen.Add(full))
                {
                    found.Add(Describe(full));
                }
            }
        }

        return found
            .OrderByDescending(file => file.Written)
            .ThenBy(file => file.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static ColonyFile Describe(string path)
    {
        var info = new FileInfo(path);
        bool auto = info.FullName.Contains($"{Path.DirectorySeparatorChar}auto_save{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);
        string label = info.Name;
        Header header = default;
        try
        {
            if (TryHeader(info.FullName, out header))
            {
                auto |= header.Auto;
                label = Label(info.Name, header, auto);
            }
        }
        catch (IOException)
        {
            label = info.Name;
            header = default;
        }
        catch (JsonException)
        {
            label = info.Name;
            header = default;
        }

        string preview = Path.ChangeExtension(info.FullName, ".png");
        return new ColonyFile
        {
            Path = info.FullName,
            Label = label,
            Written = info.Exists ? info.LastWriteTime : DateTime.MinValue,
            AutoSave = auto,
            Preview = File.Exists(preview) ? preview : null,
            ColonyId = header.ColonyId ?? "",
            BaseName = header.Name ?? "",
            OriginalSave = header.OriginalSave ?? "",
            Cycles = header.Cycles,
            Duplicants = header.Duplicants,
        };
    }

    private static IEnumerable<string> Roots()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] candidates =
        [
            Path.Combine(documents, "Klei", "OxygenNotIncluded"),
            Path.Combine(profile, "OneDrive", "Documents", "Klei", "OxygenNotIncluded"),
            Path.Combine(profile, "Documents", "Klei", "OxygenNotIncluded"),
        ];
        foreach (string candidate in candidates)
        {
            string full;
            try
            {
                full = Path.GetFullPath(candidate);
            }
            catch (Exception)
            {
                continue;
            }

            if (Directory.Exists(full) && seen.Add(full))
            {
                yield return full;
            }
        }
    }

    private static string Label(string fileName, Header header, bool auto)
    {
        string stem = Path.GetFileNameWithoutExtension(fileName);
        bool namedCycle = stem.Contains("Cycle ", StringComparison.OrdinalIgnoreCase);
        string title = namedCycle || header.Name.Length == 0 ? stem : header.Name;
        var parts = new List<string> { title };
        if (!namedCycle && !stem.Equals(title, StringComparison.OrdinalIgnoreCase))
        {
            parts.Add(fileName);
        }

        if (!namedCycle)
        {
            parts.Add("cycle " + header.Cycles);
        }
        if (header.Major > 0)
        {
            parts.Add(header.Major + "." + header.Minor);
        }

        if (auto)
        {
            parts.Add("autosave");
        }

        string cluster = Cluster(header.Cluster);
        if (cluster.Length > 0)
        {
            parts.Add(cluster);
        }

        return string.Join("    ", parts);
    }

    private static string Cluster(string id)
    {
        if (id.Length == 0)
        {
            return "";
        }

        int cut = Math.Max(id.LastIndexOf('/'), id.LastIndexOf(':'));
        string name = cut >= 0 && cut < id.Length - 1 ? id[(cut + 1)..] : id;
        const string suffix = "Cluster";
        if (name.EndsWith(suffix, StringComparison.Ordinal) && name.Length > suffix.Length)
        {
            name = name[..^suffix.Length];
        }

        return name;
    }

    private static bool TryHeader(string path, out Header header)
    {
        header = default;
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        Span<byte> prefix = stackalloc byte[16];
        if (stream.Read(prefix) < 16)
        {
            return false;
        }

        int headerSize = BinaryPrimitives.ReadInt32LittleEndian(prefix[4..]);
        uint headerVersion = BinaryPrimitives.ReadUInt32LittleEndian(prefix[8..]);
        int jsonAt = headerVersion >= 1 ? 16 : 12;
        if (headerSize <= 1 || headerSize > 1_048_576)
        {
            return false;
        }

        stream.Position = jsonAt;
        byte[] json = new byte[headerSize];
        if (stream.Read(json, 0, json.Length) != json.Length)
        {
            return false;
        }

        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        header = new Header(
            Text(root, "baseName"),
            Text(root, "colonyGuid"),
            Text(root, "originalSaveName"),
            Number(root, "numberOfCycles"),
            Number(root, "numberOfDuplicants"),
            Number(root, "saveMajorVersion"),
            Number(root, "saveMinorVersion"),
            Text(root, "clusterId"),
            root.TryGetProperty("isAutoSave", out JsonElement auto) && auto.ValueKind == JsonValueKind.True);
        return true;
    }

    private static string Text(JsonElement root, string name)
    {
        return root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";
    }

    private static int Number(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out JsonElement value))
        {
            return 0;
        }

        if (value.TryGetInt32(out int number))
        {
            return number;
        }

        return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long wide) ? (int)wide : 0;
    }

    private readonly record struct Header(
        string Name,
        string ColonyId,
        string OriginalSave,
        int Cycles,
        int Duplicants,
        int Major,
        int Minor,
        string Cluster,
        bool Auto);
}

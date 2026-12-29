using System.Globalization;
using System.Text;

namespace OniSave.Workshop;

// ONI stores Workshop version timestamps in mods.json. The Steam legacy ZIP filename
// uses the unsigned representation of the handle in appworkshop_457140.acf.
internal sealed record SteamPackage(string File, long Version, long Size);

internal sealed class SteamWorkshop
{
    private const string AppId = "457140";
    private readonly string _root;
    private readonly Section _installed;
    private readonly Section _details;

    private sealed class Section
    {
        internal readonly Dictionary<string, string> Values = new(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string, Section> Sections = new(StringComparer.OrdinalIgnoreCase);

        internal string Field(string key) => Values.TryGetValue(key, out var value)
            ? value : throw new InvalidDataException($"Steam metadata lacks {key}.");
        internal Section Child(string key) => Sections.TryGetValue(key, out var child)
            ? child : throw new InvalidDataException($"No Steam metadata for {key}.");
        internal long Number(string key) => long.Parse(Field(key), CultureInfo.InvariantCulture);
        internal ulong Handle()
        {
            var text = Field("ugchandle");
            return ulong.TryParse(text, CultureInfo.InvariantCulture, out var n) ? n : unchecked((ulong)Number("ugchandle"));
        }
    }

    public SteamWorkshop(string root)
    {
        _root = root;
        var manifest = Path.Combine(root, $"appworkshop_{AppId}.acf");
        using var reader = File.OpenText(manifest);
        var app = Parse(reader, 0).Child("AppWorkshop");
        if (app.Field("appid") != AppId) throw new InvalidDataException("Wrong Steam application.");
        _installed = app.Child("WorkshopItemsInstalled");
        _details = app.Child("WorkshopItemDetails");
    }

    public SteamPackage Get(string id)
    {
        var item = _installed.Child(id);
        var detail = _details.Child(id);
        long version = item.Number("timeupdated");
        long size = item.Number("size");
        ulong handle = item.Handle();
        if (version <= 0 || size <= 0 || handle is 0 or ulong.MaxValue ||
            detail.Number("latest_timeupdated") != version || detail.Number("timeupdated") != version ||
            handle != detail.Handle())
            throw new InvalidDataException("Steam has not finished updating this item.");
        var path = Path.Combine(_root, "content", AppId, id, $"{handle}_legacy.bin");
        var file = new FileInfo(path);
        if (!file.Exists || file.Length != size || file.LinkTarget != null)
            throw new InvalidDataException("The matching Steam archive is missing or incomplete.");
        return new(path, version, size);
    }

    // Parse nested KeyValues sections so a similarly named field in another
    // subscription or the pending downloads section cannot supply the version.
    private static Section Parse(TextReader input, int depth)
    {
        if (depth > 32) throw new InvalidDataException("Invalid Steam manifest nesting.");
        var result = new Section();
        while (true)
        {
            int next = Next(input);
            if (next == (depth == 0 ? -1 : '}')) return result;
            string name = Quoted(input, next);
            int value = Next(input);
            if (value == '{') result.Sections.Add(name, Parse(input, depth + 1));
            else result.Values.Add(name, Quoted(input, value));
        }
    }

    private static int Next(TextReader input)
    {
        int c;
        do c = input.Read(); while (c >= 0 && char.IsWhiteSpace((char)c));
        return c;
    }

    private static string Quoted(TextReader input, int first)
    {
        if (first != '"') throw new InvalidDataException("Invalid Steam manifest.");
        var value = new StringBuilder();
        for (int c; (c = input.Read()) >= 0;)
        {
            if (c == '"') return value.ToString();
            if (c == '\\') c = input.Read();
            if (c < 0) break;
            value.Append((char)c);
        }
        throw new InvalidDataException("Incomplete Steam manifest.");
    }
}

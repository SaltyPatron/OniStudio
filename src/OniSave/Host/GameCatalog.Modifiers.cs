using OniSave.Assets;

namespace OniSave.Host;

public sealed partial class GameCatalog
{
    public sealed record EffectModifier(string Id, string Attribute, string Value, string Units,
        bool Multiplier, bool IsBad, string DurationCycles);

    public IReadOnlyList<EffectModifier> EffectModifiers { get; }

    private static List<EffectModifier> ReadEffectModifiers(string install)
    {
        using var archive = UnityAssetArchive.OpenArchive(install, "resources.assets", ["MinionModifiers"]);
        string? csv = archive?.ReadTextAssetString("MinionModifiers");
        if (string.IsNullOrWhiteSpace(csv)) throw new InvalidDataException("Missing MinionModifiers in ONI resources.assets.");
        var lines = csv.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var columns = SplitCsvLine(lines[0]).Select((s, i) => (Name: s.TrimStart('\uFEFF'), i)).ToDictionary(p => p.Name, p => p.i);
        List<EffectModifier> rows = [];
        foreach (var line in lines.Skip(1))
        {
            var fields = SplitCsvLine(line);
            string Field(string key) => fields.ElementAtOrDefault(columns[key]) ?? "";
            if (Field("Type") is not ("Effect" or "Base" or "Need") || Field("Disabled") == "1" || Field("Id").Length == 0) continue;
            rows.Add(new(Field("Id"), Field("Attribute"), Field("Value"), Field("Units"),
                Field("Multiplier") == "1", Field("IsBad") == "1", Field("Duration")));
        }
        if (rows.Count == 0) throw new InvalidDataException("No active modifier definitions found in the game.");
        return rows;
    }
}

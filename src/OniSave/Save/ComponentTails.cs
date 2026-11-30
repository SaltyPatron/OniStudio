using OniSave.Format;
using OniSave.IO;

namespace OniSave.Save;

/// <summary>
/// One travelled distance from <c>Navigator.Serialize</c>: a <c>NavType</c> byte and an int.
/// </summary>
public sealed class NavDistance
{
    public byte Nav { get; set; }

    public int Distance { get; set; }
}

/// <summary>The custom tail of a <c>Navigator</c>.</summary>
public sealed class NavigatorTail
{
    public static readonly string[] Names = ["Floor", "LeftWall", "RightWall", "Ceiling", "Ladder", "Hover", "Swim", "Pole", "Tube", "Solid", "Teleport"];

    public byte Current { get; set; }

    public List<NavDistance> Travelled { get; } = [];

    public static string NameOf(byte nav)
    {
        return nav < Names.Length ? Names[nav] : nav.ToString();
    }

    public static byte Parse(string text)
    {
        text = text.Trim();
        for (int i = 0; i < Names.Length; i++)
        {
            if (Names[i].Equals(text, StringComparison.OrdinalIgnoreCase))
            {
                return (byte)i;
            }
        }

        return byte.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
    }
}

/// <summary>One amount or sickness inside a <c>Klei.AI.Modifiers</c> tail.</summary>
public sealed class ModifierEntry
{
    public required string Id { get; set; }

    /// <summary>The instance body, when this save's template directory can parse it.</summary>
    public KObj? Body { get; set; }

    public byte[] Raw { get; set; } = [];
}

/// <summary>
/// Amounts first, then sicknesses. Each record is the modifier id and a typeless instance body.
/// </summary>
public sealed class ModifierTail
{
    public const string AmountType = "Klei.AI.AmountInstance";

    public const string SicknessType = "Klei.AI.SicknessInstance";

    public List<ModifierEntry> Amounts { get; } = [];

    public List<ModifierEntry> Sicknesses { get; } = [];
}

/// <summary>One running state machine inside a <c>StateMachineController</c> tail.</summary>
public sealed class StateMachineEntry
{
    public int Marker { get; set; }

    public required string TypeName { get; set; }

    public string? Suffix { get; set; }

    public required string State { get; set; }

    public KObj? Body { get; set; }

    public byte[] Raw { get; set; } = [];
}

/// <summary>
/// Serializer version 12 and later. The current game writes version 20, which includes the type suffix.
/// Older than 12 stays a raw tail.
/// </summary>
public sealed class StateMachineTail
{
    public int Version { get; set; }

    public bool HasSuffix { get; set; }

    public List<StateMachineEntry> Entries { get; } = [];
}

/// <summary>
/// Readers and writers for the three custom tails that carry behavior.
/// A rewrite of an unmodified tail matches the bytes the game wrote.
/// </summary>
public static class ComponentTails
{
    public static bool TryReadNavigator(byte[] tail, out NavigatorTail value)
    {
        value = new NavigatorTail();
        if (tail.Length < 5)
        {
            return false;
        }

        try
        {
            var reader = new KleiReader(tail);
            value.Current = reader.U8();
            int count = reader.I32();
            if (count < 0 || count > 64)
            {
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                value.Travelled.Add(new NavDistance { Nav = reader.U8(), Distance = reader.I32() });
            }

            return reader.Remaining == 0;
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or ArgumentException)
        {
            return false;
        }
    }

    public static byte[] WriteNavigator(NavigatorTail value)
    {
        var writer = new KleiWriter();
        writer.U8(value.Current);
        writer.I32(value.Travelled.Count);
        foreach (NavDistance item in value.Travelled)
        {
            writer.U8(item.Nav);
            writer.I32(item.Distance);
        }

        return writer.ToArray();
    }

    public static bool TryReadModifiers(byte[] tail, TemplateDirectory templates, out ModifierTail value)
    {
        value = new ModifierTail();
        if (tail.Length < 8)
        {
            return false;
        }

        try
        {
            var reader = new KleiReader(tail);
            var codec = new ValueCodec(templates);
            if (!ReadModifierList(reader, codec, value.Amounts, ModifierTail.AmountType)
                || !ReadModifierList(reader, codec, value.Sicknesses, ModifierTail.SicknessType))
            {
                return false;
            }

            return reader.Remaining == 0;
        }
        catch (Exception ex) when (ex is SaveFormatException or ArgumentOutOfRangeException or ArgumentException)
        {
            return false;
        }
    }

    public static byte[] WriteModifiers(ModifierTail value, TemplateDirectory templates)
    {
        var writer = new KleiWriter();
        var codec = new ValueCodec(templates);
        WriteModifierList(writer, codec, value.Amounts);
        WriteModifierList(writer, codec, value.Sicknesses);
        return writer.ToArray();
    }

    public static bool TryReadStateMachines(byte[] tail, TemplateDirectory templates, out StateMachineTail value)
    {
        value = new StateMachineTail();
        if (tail.Length < 12)
        {
            return false;
        }

        try
        {
            var reader = new KleiReader(tail);
            value.Version = reader.I32();
            int payload = reader.I32();
            if (value.Version < 12 || payload < 4 || reader.Remaining != payload)
            {
                return false;
            }

            value.HasSuffix = value.Version >= 20 || value.Version == 11;
            int count = reader.I32();
            if (count < 0 || count > 4096)
            {
                return false;
            }

            var codec = new ValueCodec(templates);
            for (int i = 0; i < count; i++)
            {
                int marker = reader.I32();
                string? typeName = reader.String();
                if (string.IsNullOrEmpty(typeName))
                {
                    return false;
                }

                string? suffix = value.HasSuffix ? reader.String() : null;
                string? state = reader.String();
                if (state == null)
                {
                    return false;
                }

                int length = reader.I32();
                if (length < 0 || length > reader.Remaining)
                {
                    return false;
                }

                byte[] raw = length == 0 ? [] : reader.Bytes(length);
                var entry = new StateMachineEntry
                {
                    Marker = marker,
                    TypeName = typeName,
                    Suffix = suffix,
                    State = state,
                    Raw = raw,
                    Body = ParsedBody(codec, typeName, raw),
                };
                value.Entries.Add(entry);
            }

            return reader.Remaining == 0;
        }
        catch (Exception ex) when (ex is SaveFormatException or ArgumentOutOfRangeException or ArgumentException)
        {
            return false;
        }
    }

    public static byte[] WriteStateMachines(StateMachineTail value, TemplateDirectory templates)
    {
        var writer = new KleiWriter();
        var codec = new ValueCodec(templates);
        writer.I32(value.Version);
        long at = writer.PlaceLength();
        long start = writer.Position;
        writer.I32(value.Entries.Count);
        foreach (StateMachineEntry entry in value.Entries)
        {
            writer.I32(entry.Marker);
            writer.String(entry.TypeName);
            if (value.HasSuffix)
            {
                writer.String(entry.Suffix);
            }

            writer.String(entry.State);
            byte[] raw = entry.Body == null ? entry.Raw : BodyBytes(codec, entry.Body);
            writer.I32(raw.Length);
            writer.Bytes(raw);
        }

        writer.PatchLength(at, start);
        return writer.ToArray();
    }

    private static bool ReadModifierList(KleiReader reader, ValueCodec codec, List<ModifierEntry> entries, string typeName)
    {
        int count = reader.I32();
        if (count < 0 || count > 4096)
        {
            return false;
        }

        for (int i = 0; i < count; i++)
        {
            string? id = reader.String();
            int length = reader.I32();
            if (string.IsNullOrEmpty(id) || length < 0 || length > reader.Remaining)
            {
                return false;
            }

            byte[] raw = length == 0 ? [] : reader.Bytes(length);
            entries.Add(new ModifierEntry
            {
                Id = id,
                Raw = raw,
                Body = ParsedBody(codec, typeName, raw),
            });
        }

        return true;
    }

    private static void WriteModifierList(KleiWriter writer, ValueCodec codec, List<ModifierEntry> entries)
    {
        writer.I32(entries.Count);
        foreach (ModifierEntry entry in entries)
        {
            writer.String(entry.Id);
            byte[] raw = entry.Body == null ? entry.Raw : BodyBytes(codec, entry.Body);
            writer.I32(raw.Length);
            writer.Bytes(raw);
        }
    }

    private static KObj? ParsedBody(ValueCodec codec, string typeName, byte[] raw)
    {
        if (typeName.Length == 0 || raw.Length == 0 || !codec.Owns(typeName))
        {
            return null;
        }

        try
        {
            KObj body = codec.ReadObjectBody(new KleiReader(raw), typeName, raw.Length);
            return BodyBytes(codec, body).AsSpan().SequenceEqual(raw) ? body : null;
        }
        catch (Exception ex) when (ex is SaveFormatException or ArgumentOutOfRangeException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static byte[] BodyBytes(ValueCodec codec, KObj body)
    {
        var writer = new KleiWriter();
        codec.WriteObjectBody(writer, body);
        return writer.ToArray();
    }
}

namespace OniSave.Format;

public abstract class KValue
{
    public abstract string Summarize();
}

public sealed class KNull : KValue
{
    public override string Summarize() => "null";
}

public sealed class KBool : KValue
{
    public bool Value { get; set; }

    public override string Summarize() => Value ? "true" : "false";
}

public sealed class KNumber : KValue
{
    public required SerializationKind Kind { get; init; }

    public ulong Bits { get; set; }

    public long Signed => Kind switch
    {
        SerializationKind.SByte => (sbyte)Bits,
        SerializationKind.Int16 => (short)Bits,
        SerializationKind.Int32 or SerializationKind.Enumeration => (int)Bits,
        SerializationKind.Int64 => (long)Bits,
        _ => (long)Bits,
    };

    public override string Summarize()
    {
        return Kind is SerializationKind.UInt32 or SerializationKind.UInt64 or SerializationKind.UInt16 or SerializationKind.Byte
            ? Bits.ToString()
            : Signed.ToString();
    }
}

public sealed class KReal : KValue
{
    public bool IsDouble { get; init; }

    public double Value { get; set; }

    public override string Summarize() => IsDouble ? Value.ToString("R") : ((float)Value).ToString("R");
}

public sealed class KText : KValue
{
    public string? Value { get; set; }

    public override string Summarize() => Value == null ? "null" : $"\"{Value}\"";
}

public sealed class KEnum : KValue
{
    public required string TypeName { get; init; }

    public int Value { get; set; }

    public override string Summarize() => $"{TypeName} ({Value})";
}

public sealed class KVec : KValue
{
    public required SerializationKind Kind { get; init; }

    public double[] Components { get; set; } = [];

    public override string Summarize()
    {
        return Kind == SerializationKind.Vector2I
            ? $"({(int)Components[0]}, {(int)Components[1]})"
            : "(" + string.Join(", ", Components.Select(c => ((float)c).ToString("R"))) + ")";
    }
}

public sealed class KColor : KValue
{
    public byte R { get; set; }
    public byte G { get; set; }
    public byte B { get; set; }
    public byte A { get; set; }

    public override string Summarize() => $"#{R:X2}{G:X2}{B:X2}{A:X2}";
}

/// <summary>
/// A list, array, or queue of a primitive, stored as the raw little-endian bytes the game wrote.
/// </summary>
public sealed class KPod : KValue
{
    public required SerializationKind Collection { get; init; }

    public required SerializationKind Element { get; init; }

    public int Count { get; set; }

    public byte[] Raw { get; set; } = [];

    public override string Summarize() => $"{Collection}<{Element}>[{Count}]";
}

public sealed class KSequence : KValue
{
    public required SerializationKind Kind { get; init; }

    /// <summary>The template element type. Present so an empty list can grow a real entry.</summary>
    public TypeNode? ItemType { get; init; }

    public List<KValue> Items { get; } = [];

    public override string Summarize()
    {
        return ItemType == null ? $"{Kind}[{Items.Count}]" : $"{Kind}<{ItemType.Describe()}>[{Items.Count}]";
    }
}

public sealed class KMap : KValue
{
    public TypeNode? KeyType { get; init; }

    public TypeNode? ValueType { get; init; }

    public List<KPair> Entries { get; } = [];

    public override string Summarize()
    {
        return KeyType == null || ValueType == null
            ? $"Dictionary[{Entries.Count}]"
            : $"Dictionary<{KeyType.Describe()}, {ValueType.Describe()}>[{Entries.Count}]";
    }
}

public sealed class KPair : KValue
{
    public KValue Key { get; set; } = new KNull();

    public KValue Value { get; set; } = new KNull();

    public void Deconstruct(out KValue key, out KValue value)
    {
        key = Key;
        value = Value;
    }

    public override string Summarize() => $"{Key.Summarize()} = {Value.Summarize()}";
}

public sealed class KMember
{
    public required string Name { get; init; }

    public required KValue Value { get; set; }
}

/// <summary>
/// One object. <see cref="Tail"/> is the extra bytes a <c>[CustomSerialize]</c> method
/// appended after the members. The game frames those bytes inside the object's length.
/// </summary>
public sealed class KObj : KValue
{
    public required string TypeName { get; init; }

    public List<KMember> Members { get; } = [];

    public byte[] Tail { get; set; } = [];

    public KValue? Find(string name)
    {
        return Members.FirstOrDefault(member => member.Name == name)?.Value;
    }

    public override string Summarize()
    {
        return Tail.Length == 0 ? TypeName : $"{TypeName} +{Tail.Length} tail";
    }
}

/// <summary>
/// A length-framed payload whose type is not in the template directory, kept byte for byte.
/// </summary>
public sealed class KBlob : KValue
{
    public string? TypeName { get; init; }

    public byte[] Data { get; set; } = [];

    public override string Summarize() => $"{TypeName ?? "blob"} ({Data.Length} bytes)";
}

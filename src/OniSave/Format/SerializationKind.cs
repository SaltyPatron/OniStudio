namespace OniSave.Format;

/// <summary>
/// The low 6 bits of a KSerialization type byte. Bit 6 marks a value type.
/// Bit 7 marks a generic type. Matches <c>KSerialization.SerializationTypeInfo</c>.
/// </summary>
public enum SerializationKind : byte
{
    UserDefined = 0,
    SByte = 1,
    Byte = 2,
    Boolean = 3,
    Int16 = 4,
    UInt16 = 5,
    Int32 = 6,
    UInt32 = 7,
    Int64 = 8,
    UInt64 = 9,
    Single = 10,
    Double = 11,
    String = 12,
    Enumeration = 13,
    Vector2I = 14,
    Vector2 = 15,
    Vector3 = 16,
    Array = 17,
    Pair = 18,
    Dictionary = 19,
    List = 20,
    HashSet = 21,
    Queue = 22,
    Colour = 23,
}

public static class SerializationKindExtensions
{
    public const byte ValueMask = 63;
    public const byte ValueTypeFlag = 64;
    public const byte GenericFlag = 128;

    public static bool IsPod(SerializationKind kind)
    {
        return kind is >= SerializationKind.SByte and <= SerializationKind.Byte
            or >= SerializationKind.Int16 and <= SerializationKind.Double;
    }

    public static int PodSize(SerializationKind kind)
    {
        return kind switch
        {
            SerializationKind.SByte or SerializationKind.Byte => 1,
            SerializationKind.Int16 or SerializationKind.UInt16 => 2,
            SerializationKind.Int32 or SerializationKind.UInt32 or SerializationKind.Single => 4,
            SerializationKind.Int64 or SerializationKind.UInt64 or SerializationKind.Double => 8,
            _ => throw new InvalidOperationException($"Not a packed primitive: {kind}"),
        };
    }
}

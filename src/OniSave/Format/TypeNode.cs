namespace OniSave.Format;

/// <summary>
/// One node of a type as the template directory stores it.
/// The info byte is kept whole so a rewritten file emits the same flags the game wrote.
/// </summary>
public sealed class TypeNode
{
    public byte Info { get; set; }

    public string? Name { get; set; }

    public List<TypeNode> Arguments { get; } = [];

    public SerializationKind Kind => (SerializationKind)(Info & SerializationKindExtensions.ValueMask);

    public bool IsGeneric => (Info & SerializationKindExtensions.GenericFlag) != 0;

    public bool IsValueType => (Info & SerializationKindExtensions.ValueTypeFlag) != 0;

    public string Describe()
    {
        string core = Kind switch
        {
            SerializationKind.UserDefined or SerializationKind.Enumeration => Name ?? Kind.ToString(),
            SerializationKind.Array => $"{Arguments[0].Describe()}[]",
            SerializationKind.List => $"List<{Arguments[0].Describe()}>",
            SerializationKind.HashSet => $"HashSet<{Arguments[0].Describe()}>",
            SerializationKind.Queue => $"Queue<{Arguments[0].Describe()}>",
            SerializationKind.Dictionary => $"Dictionary<{Arguments[0].Describe()}, {Arguments[1].Describe()}>",
            SerializationKind.Pair => $"Pair<{Arguments[0].Describe()}, {Arguments[1].Describe()}>",
            _ => Kind.ToString(),
        };
        if (IsGeneric && Kind == SerializationKind.UserDefined && Name != null)
        {
            core = Name;
        }

        return IsValueType && Kind == SerializationKind.UserDefined ? $"{core} (struct)" : core;
    }
}

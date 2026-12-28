namespace OniSave.Sim;

/// <summary>
/// Element ids from this install's SimHashes enum. The sim stores these integers, not the table index.
/// </summary>
public static class ElementNames
{
    public static IReadOnlyDictionary<int, string> Hashes =>
        ElementCatalog.Load().Members.ToDictionary(m => m.Hash, m => m.Name);

    public static string NameOf(int hash) => ElementCatalog.Load().NameOf(hash);

    public static bool TryGetHash(string name, out int hash)
    {
        if (ElementCatalog.Load().TryGet(name, out var member))
        {
            hash = member.Hash;
            return true;
        }
        hash = 0;
        return false;
    }

    /// <summary>
    /// Klei's SDBM hash over the lowercased name. SimHashes members are this hash of their identifier.
    /// </summary>
    public static int Sdbm(string name)
    {
        uint hash = 0;
        foreach (char ch in name)
        {
            uint letter = char.ToLowerInvariant(ch);
            hash = letter + (hash << 6) + (hash << 16) - hash;
        }

        return (int)hash;
    }
}

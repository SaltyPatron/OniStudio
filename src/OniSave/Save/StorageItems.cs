using OniSave.Format;
using OniSave.IO;

namespace OniSave.Save;

/// <summary>
/// One prefab nested in a <c>Storage</c> tail. The game writes a count, then each item's
/// save tag and the same transform-plus-components record a world object uses.
/// </summary>
public sealed class StoredItem
{
    public required string Tag { get; set; }

    public required GameObjectRecord Object { get; init; }
}

public static class StorageItems
{
    public static bool TryRead(byte[] tail, TemplateDirectory templates, out List<StoredItem> items)
    {
        items = [];
        if (tail.Length < 4)
        {
            return false;
        }

        try
        {
            var reader = new KleiReader(tail);
            int count = reader.I32();
            // Nonempty tag, ten transform floats, flag and component count at minimum.
            const int minimumRecordBytes = sizeof(int) + 1 + 10 * sizeof(float) + 1 + sizeof(int);
            if (count < 0 || count > reader.Remaining / minimumRecordBytes)
            {
                return false;
            }

            var codec = new ValueCodec(templates);
            var parsed = new List<StoredItem>(count);
            for (int i = 0; i < count; i++)
            {
                string? tag = reader.String();
                if (string.IsNullOrEmpty(tag))
                {
                    return false;
                }

                parsed.Add(new StoredItem
                {
                    Tag = tag,
                    Object = ColonySave.ReadGameObject(reader, codec),
                });
            }

            if (reader.Remaining != 0)
            {
                return false;
            }

            items = parsed;
            return true;
        }
        catch (Exception ex) when (ex is SaveFormatException or ArgumentOutOfRangeException or ArgumentException)
        {
            return false;
        }
    }

    public static byte[] Write(IReadOnlyList<StoredItem> items, TemplateDirectory templates)
    {
        var codec = new ValueCodec(templates);
        var writer = new KleiWriter();
        writer.I32(items.Count);
        foreach (StoredItem item in items)
        {
            writer.String(item.Tag);
            ColonySave.WriteGameObject(writer, codec, item.Object);
        }

        return writer.ToArray();
    }
}

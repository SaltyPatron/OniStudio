using System.Text;

namespace OniSave.Assets;

public readonly record struct KAnimFrame(
    int ImageIndex,
    float BboxX,
    float BboxY,
    float BboxWidth,
    float BboxHeight,
    float U0,
    float V0,
    float U1,
    float V1)
{
    public int SourceFrame { get; init; }
    public int Duration { get; init; }
}

public sealed class KAnimSymbol
{
    public int Hash { get; init; }

    public string Name { get; set; } = "";

    public List<KAnimFrame> Frames { get; } = [];
}

/// <summary>
/// Parses Klei KAnim <c>BILD</c> binary build files extracted from Unity <c>TextAsset</c> entries.
/// </summary>
public sealed class KAnimBuild
{
    public string Name { get; init; } = "";

    public List<KAnimSymbol> Symbols { get; } = [];

    public Dictionary<int, string> Names { get; } = [];

    public static bool TryRead(byte[] data, out KAnimBuild? build)
    {
        build = null;
        if (data.Length < 16 || Encoding.ASCII.GetString(data, 0, 4) != "BILD")
        {
            return false;
        }

        try
        {
            using var reader = new BinaryReader(new MemoryStream(data));
            reader.ReadInt32(); // "BILD"
            int version = reader.ReadInt32();
            int symbolCount = reader.ReadInt32();
            reader.ReadInt32(); // frameCount
            string buildName = ReadKleiString(reader);
            var parsed = new KAnimBuild { Name = buildName };
            for (int i = 0; i < symbolCount; i++)
            {
                var symbol = new KAnimSymbol { Hash = reader.ReadInt32() };
                if (version > 9)
                {
                    reader.ReadInt32(); // path hash
                }

                reader.ReadInt32(); // colour
                reader.ReadInt32(); // flags
                int frameCount = reader.ReadInt32();
                for (int f = 0; f < frameCount; f++)
                {
                    int sourceFrame = reader.ReadInt32();
                    int duration = reader.ReadInt32();
                    int imageIdx = reader.ReadInt32();
                    float bx = reader.ReadSingle();
                    float by = reader.ReadSingle();
                    float bw = reader.ReadSingle();
                    float bh = reader.ReadSingle();
                    float u0 = reader.ReadSingle();
                    float v0 = reader.ReadSingle();
                    float u1 = reader.ReadSingle();
                    float v1 = reader.ReadSingle();
                    symbol.Frames.Add(new KAnimFrame(imageIdx, bx, by, bw, bh, u0, v0, u1, v1)
                    { SourceFrame = sourceFrame, Duration = duration });
                }

                parsed.Symbols.Add(symbol);
            }

            int nameCount = reader.ReadInt32();
            for (int i = 0; i < nameCount; i++)
            {
                int hash = reader.ReadInt32();
                parsed.Names[hash] = ReadKleiString(reader);
            }

            foreach (KAnimSymbol symbol in parsed.Symbols)
            {
                if (parsed.Names.TryGetValue(symbol.Hash, out string? name))
                {
                    symbol.Name = name;
                }
            }

            build = parsed;
            return true;
        }
        catch (Exception ex) when (ex is EndOfStreamException or ArgumentException or IOException)
        {
            return false;
        }
    }

    private static string ReadKleiString(BinaryReader reader)
    {
        int count = reader.ReadInt32();
        if (count <= 0)
        {
            return "";
        }

        return Encoding.UTF8.GetString(reader.ReadBytes(count));
    }
}

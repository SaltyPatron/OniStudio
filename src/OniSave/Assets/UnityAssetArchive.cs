using System.Text;
using OniSave.Host;

namespace OniSave.Assets;

public readonly record struct AssetObjectRef(long Start, uint Size, int ClassId);

public readonly record struct UnityTextureInfo(int Width, int Height, int Format, long StreamOffset, int Mip0Bytes, string ResourceFile);

/// <summary>
/// Reusable reader for Unity's serialized <c>sharedassets0.assets</c> + <c>.resS</c> pair in the player's
/// local Oxygen Not Included install. Extracts <c>TextAsset</c> (CSV/KAnim builds) and <c>Texture2D</c>
/// (seamless terrain textures and KAnim sprite sheets) without copying any game assets into this repo.
/// </summary>
public sealed class UnityAssetArchive : IDisposable
{
    public const int ClassIdTexture2D = 28;
    public const int ClassIdTextAsset = 49;

    private readonly string _dataDir;
    private readonly FileStream _assetsStream;
    private readonly Dictionary<string, FileStream> _resStreams = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, AssetObjectRef> TextAssets { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, AssetObjectRef> Textures { get; } = new(StringComparer.OrdinalIgnoreCase);

    private UnityAssetArchive(string dataDir, FileStream assetsStream)
    {
        _dataDir = dataDir;
        _assetsStream = assetsStream;
    }

    public static UnityAssetArchive? OpenDefault(HashSet<string>? filter = null)
    {
        string? install = GameAssemblies.FindInstall();
        return install == null ? null : Open(install, filter);
    }

    public static UnityAssetArchive? Open(string installDirectory, HashSet<string>? filter = null)
        => OpenArchive(installDirectory, "sharedassets0.assets", filter);

    internal static UnityAssetArchive? OpenArchive(string installDirectory, string name, HashSet<string>? filter)
    {
        string dataDir = Path.Combine(installDirectory, "OxygenNotIncluded_Data");
        string assetsPath = Path.Combine(dataDir, name);
        if (!File.Exists(assetsPath))
        {
            return null;
        }

        FileStream stream = File.Open(assetsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var archive = new UnityAssetArchive(dataDir, stream);
        try
        {
            archive.ReadIndex(filter);
            return archive;
        }
        catch
        {
            archive.Dispose();
            return null;
        }
    }

    public void Dispose()
    {
        _assetsStream.Dispose();
        foreach (FileStream fs in _resStreams.Values)
        {
            fs.Dispose();
        }

        _resStreams.Clear();
    }

    public byte[]? ReadTextAssetBytes(string name)
    {
        if (!TextAssets.TryGetValue(name, out AssetObjectRef obj))
        {
            return null;
        }

        return ReadTextAssetBytes(obj);
    }

    public string? ReadTextAssetString(string name)
    {
        byte[]? bytes = ReadTextAssetBytes(name);
        return bytes == null ? null : Encoding.UTF8.GetString(bytes);
    }

    public byte[] ReadTextAssetBytes(AssetObjectRef obj)
    {
        int take = (int)Math.Min(obj.Size, 16 * 1024 * 1024);
        byte[] data = ReadRaw(obj.Start, take);
        int at = 0;
        if (!ReadAlignedString(data, ref at, out _))
        {
            return [];
        }

        if (at + 4 > data.Length)
        {
            return [];
        }

        int size = BitConverter.ToInt32(data, at);
        if (size < 0 || at + 4 + size > data.Length)
        {
            return [];
        }

        return data[(at + 4)..(at + 4 + size)];
    }

    public bool TryGetTextureInfo(string name, out UnityTextureInfo info)
    {
        info = default;
        return Textures.TryGetValue(name, out AssetObjectRef obj) && TryGetTextureInfo(obj, out info);
    }

    public bool TryGetTextureInfo(AssetObjectRef obj, out UnityTextureInfo info)
    {
        info = default;
        byte[] data = ReadRaw(obj.Start, (int)Math.Min(obj.Size, 512));
        int at = 0;
        if (!ReadAlignedString(data, ref at, out _))
        {
            return false;
        }

        at += 4; // m_ForcedFallbackFormat / m_DownscaleFallback
        if (at + 20 > data.Length)
        {
            return false;
        }

        int width = BitConverter.ToInt32(data, at);
        int height = BitConverter.ToInt32(data, at + 4);
        int format = BitConverter.ToInt32(data, at + 16);
        if (width <= 0 || height <= 0 || !DxtDecoder.IsSupported(format))
        {
            return false;
        }

        int found = IndexOf(data, ".resS"u8);
        if (found < 20)
        {
            return false;
        }

        // Walk back to the start of the Unity resource filename string (e.g. "sharedassets0.assets.resS")
        int nameStart = found;
        while (nameStart > 0 && data[nameStart - 1] >= 0x20 && data[nameStart - 1] < 0x7F)
        {
            nameStart--;
        }

        int strLenAt = nameStart - 4;
        if (strLenAt < 12)
        {
            return false;
        }

        int strLen = BitConverter.ToInt32(data, strLenAt);
        if (strLen <= 5 || strLen > 128 || nameStart + strLen > data.Length)
        {
            return false;
        }

        string resourceFile = Encoding.UTF8.GetString(data, nameStart, strLen);
        long streamOffset = BitConverter.ToInt64(data, strLenAt - 12);
        int mip0 = DxtDecoder.Mip0ByteLength(width, height, format);
        if (mip0 <= 0 || streamOffset < 0)
        {
            return false;
        }

        info = new UnityTextureInfo(width, height, format, streamOffset, mip0, resourceFile);
        return true;
    }

    public bool TryDecodeTexture(string name, out byte[]? bgraPixels, out int width, out int height)
    {
        bgraPixels = null;
        width = 0;
        height = 0;
        if (!TryGetTextureInfo(name, out UnityTextureInfo info))
        {
            return false;
        }

        return TryDecodeTexture(info, out bgraPixels, out width, out height);
    }

    public bool TryDecodeTexture(UnityTextureInfo info, out byte[]? bgraPixels, out int width, out int height)
    {
        bgraPixels = null;
        width = info.Width;
        height = info.Height;
        FileStream? res = GetResourceStream(info.ResourceFile);
        if (res == null || info.StreamOffset + info.Mip0Bytes > res.Length)
        {
            return false;
        }

        var compressed = new byte[info.Mip0Bytes];
        res.Position = info.StreamOffset;
        if (res.Read(compressed, 0, compressed.Length) != compressed.Length)
        {
            return false;
        }

        bgraPixels = DxtDecoder.Decode(compressed, info.Width, info.Height, info.Format);
        return true;
    }

    private FileStream? GetResourceStream(string resourceFile)
    {
        if (_resStreams.TryGetValue(resourceFile, out FileStream? cached))
        {
            return cached;
        }

        string clean = resourceFile.StartsWith("archive:/", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileName(resourceFile)
            : resourceFile;
        string full = Path.Combine(_dataDir, clean);
        if (!File.Exists(full))
        {
            return null;
        }

        var opened = File.Open(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        _resStreams[resourceFile] = opened;
        return opened;
    }

    private void ReadIndex(HashSet<string>? filter)
    {
        Span<byte> head = stackalloc byte[48];
        _assetsStream.ReadExactly(head);
        int metadataSize = Be32(head[0x14..]);
        long dataOffset = Be64(head[0x20..]);
        _assetsStream.Position = 48;
        byte[] meta = new byte[metadataSize];
        _assetsStream.ReadExactly(meta);

        int pos = 0;
        while (pos < meta.Length && meta[pos] != 0)
        {
            pos++;
        }

        pos++; // null terminator of Unity version string
        pos += 5; // targetPlatform (int32) + enableTypeTree (byte)
        int typeCount = BitConverter.ToInt32(meta, pos);
        pos += 4;

        var types = new int[typeCount];
        for (int i = 0; i < typeCount; i++)
        {
            int classId = BitConverter.ToInt32(meta, pos);
            pos += 4;
            types[i] = classId;
            pos += 3; // isStripped (byte) + scriptTypeIndex (int16)
            if (classId == 114)
            {
                pos += 16; // scriptId hash
            }

            pos += 16; // oldTypeHash
        }

        int objectCount = BitConverter.ToInt32(meta, pos);
        pos += 4;
        byte[] nameBuf = new byte[160];

        for (int i = 0; i < objectCount; i++)
        {
            pos = (pos + 3) & ~3;
            pos += 8; // pathID
            long start = dataOffset + BitConverter.ToInt64(meta, pos);
            pos += 8;
            uint size = BitConverter.ToUInt32(meta, pos);
            pos += 4;
            int typeIndex = BitConverter.ToInt32(meta, pos);
            pos += 4;

            if ((uint)typeIndex >= (uint)types.Length)
            {
                continue;
            }

            int classId = types[typeIndex];
            if (classId is not (ClassIdTexture2D or ClassIdTextAsset) || size < 8)
            {
                continue;
            }

            int peek = (int)Math.Min(size, (uint)nameBuf.Length);
            _assetsStream.Position = start;
            int read = _assetsStream.Read(nameBuf, 0, peek);
            int at = 0;
            if (read < 4 || !ReadAlignedString(nameBuf, ref at, out string name) || name.Length == 0)
            {
                continue;
            }

            if (filter != null && !filter.Contains(name))
            {
                continue;
            }

            var objRef = new AssetObjectRef(start, size, classId);
            if (classId == ClassIdTextAsset)
            {
                TextAssets.TryAdd(name, objRef);
            }
            else
            {
                Textures.TryAdd(name, objRef);
            }
        }
    }

    private byte[] ReadRaw(long start, int count)
    {
        var data = new byte[count];
        _assetsStream.Position = start;
        _assetsStream.ReadExactly(data);
        return data;
    }

    private static bool ReadAlignedString(byte[] data, ref int at, out string text)
    {
        text = "";
        if (at + 4 > data.Length)
        {
            return false;
        }

        int size = BitConverter.ToInt32(data, at);
        if (size < 0 || size > 200 || at + 4 + size > data.Length)
        {
            return false;
        }

        text = Encoding.UTF8.GetString(data, at + 4, size);
        at += 4 + size;
        at = (at + 3) & ~3;
        return true;
    }

    private static int IndexOf(byte[] data, ReadOnlySpan<byte> needle)
    {
        for (int i = 0; i + needle.Length <= data.Length; i++)
        {
            if (data.AsSpan(i, needle.Length).SequenceEqual(needle))
            {
                return i;
            }
        }

        return -1;
    }

    private static int Be32(ReadOnlySpan<byte> bytes) => (bytes[0] << 24) | (bytes[1] << 16) | (bytes[2] << 8) | bytes[3];

    private static long Be64(ReadOnlySpan<byte> bytes)
    {
        long value = 0;
        for (int i = 0; i < 8; i++)
        {
            value = (value << 8) | bytes[i];
        }

        return value;
    }
}

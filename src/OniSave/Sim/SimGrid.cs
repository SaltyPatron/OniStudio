using System.Buffers.Binary;

namespace OniSave.Sim;

/// <summary>
/// The native sim image <c>Sim.Save</c> copies out of SimDLL.
/// Version 14, measured on a colony blob: a 29-byte header, then one 16-byte cell
/// (element hash, temperature, mass, radiation). Later images add an 8-byte disease
/// record (germ hash, count). Bytes after the cells are preserved. They are not the
/// germ set unless that 8-byte record is present.
/// </summary>
public sealed class SimGrid
{
    public const int HeaderSize = 29;
    public const int CellSize = 16;
    public const int DiseaseSize = 8;
    public const int TailSize = 12;

    private readonly byte[] _blob;
    private readonly int _diseaseAt;
    private readonly int _tailAt;

    private SimGrid(byte[] blob, int version, int width, int height, int originX, int originY, byte flags, bool disease, bool backwall, bool rawTail, int diseaseAt, int tailAt)
    {
        _blob = blob;
        Version = version;
        Width = width;
        Height = height;
        OriginX = originX;
        OriginY = originY;
        Flags = flags;
        HasDisease = disease;
        HasBackwall = backwall;
        HasRawTail = rawTail;
        _diseaseAt = diseaseAt;
        _tailAt = tailAt;
    }

    public int Version { get; }

    public int Width { get; }

    public int Height { get; }

    public int OriginX { get; }

    public int OriginY { get; }

    public byte Flags { get; }

    public bool HasDisease { get; }

    public bool HasBackwall { get; }

    public bool HasRawTail { get; }

    public int CellCount => Width * Height;

    public byte[] Bytes => _blob;

    public static bool TryRead(byte[] blob, out SimGrid? grid)
    {
        grid = null;
        if (blob.Length < HeaderSize)
        {
            return false;
        }

        if (blob[0] != (byte)'S' || blob[1] != (byte)'I' || blob[2] != (byte)'M' || blob[3] != (byte)'S' ||
            blob[4] != (byte)'A' || blob[5] != (byte)'V' || blob[6] != (byte)'E' || blob[7] != 0)
        {
            return false;
        }

        int version = BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(8));
        int width = BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(12));
        int height = BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(16));
        int originX = BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(20));
        int originY = BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(24));
        if (width <= 0 || height <= 0)
        {
            return false;
        }

        long cellsBytes = (long)width * height * CellSize;
        if (HeaderSize + cellsBytes > blob.Length)
        {
            return false;
        }

        int count = width * height;
        int rest = blob.Length - (HeaderSize + (count * CellSize));
        bool disease = false;
        bool backwall = false;
        bool rawTail = false;
        int diseaseAt = 0;
        int tailAt = 0;
        if (rest == count * (DiseaseSize + TailSize))
        {
            disease = true;
            backwall = true;
            diseaseAt = HeaderSize + (count * CellSize);
            tailAt = diseaseAt + (count * DiseaseSize);
        }
        else if (rest == count * TailSize)
        {
            if (version <= 14)
            {
                disease = true;
                diseaseAt = HeaderSize + (count * CellSize) + (count * 4);
            }
            else
            {
                rawTail = true;
                tailAt = HeaderSize + (count * CellSize);
            }
        }
        else if (rest == count * DiseaseSize)
        {
            disease = true;
            diseaseAt = HeaderSize + (count * CellSize);
        }

        grid = new SimGrid(blob, version, width, height, originX, originY, blob[28], disease, backwall, rawTail, diseaseAt, tailAt);
        return true;
    }

    public int Index(int x, int y)
    {
        return x + (y * Width);
    }

    public bool Contains(int x, int y)
    {
        return (uint)x < (uint)Width && (uint)y < (uint)Height;
    }

    // SequenceEqual uses the runtime's vectorized byte comparison on supported CPUs.
    // Check contiguous ranges without reinterpreting floats or touching other layers.
    internal bool EqualRange(SimGrid other, int start, int length) =>
        _blob.AsSpan(CellAt(start), length * CellSize).SequenceEqual(other._blob.AsSpan(other.CellAt(start), length * CellSize))
        && (!HasDisease || !other.HasDisease || _blob.AsSpan(DiseaseAt(start), length * DiseaseSize)
            .SequenceEqual(other._blob.AsSpan(other.DiseaseAt(start), length * DiseaseSize)))
        && (!HasBackwall || !other.HasBackwall || _blob.AsSpan(TailAt(start), length * TailSize)
            .SequenceEqual(other._blob.AsSpan(other.TailAt(start), length * TailSize)));

    public int Element(int index)
    {
        return BinaryPrimitives.ReadInt32LittleEndian(_blob.AsSpan(CellAt(index)));
    }

    public float Temperature(int index)
    {
        return ReadSingle(CellAt(index) + 4);
    }

    public float Mass(int index)
    {
        return ReadSingle(CellAt(index) + 8);
    }

    public float Radiation(int index)
    {
        return ReadSingle(CellAt(index) + 12);
    }

    public void SetElement(int index, int elementHash)
    {
        BinaryPrimitives.WriteInt32LittleEndian(_blob.AsSpan(CellAt(index)), elementHash);
    }

    public void SetTemperature(int index, float temperature)
    {
        WriteSingle(CellAt(index) + 4, temperature);
    }

    public void SetMass(int index, float mass)
    {
        WriteSingle(CellAt(index) + 8, mass);
    }

    public void SetRadiation(int index, float radiation)
    {
        WriteSingle(CellAt(index) + 12, radiation);
    }

    public byte[] Snapshot()
    {
        return (byte[])_blob.Clone();
    }

    public void Restore(ReadOnlySpan<byte> snapshot)
    {
        if (snapshot.Length != _blob.Length)
        {
            throw new ArgumentException("The snapshot is a different sim image.", nameof(snapshot));
        }

        snapshot.CopyTo(_blob);
    }

    public void Paint(int index, int elementHash, float temperature, float mass)
    {
        SetElement(index, elementHash);
        SetTemperature(index, temperature);
        SetMass(index, mass);
        SetRadiation(index, 0f);
    }

    public bool TryDisease(int index, out int hash, out int count)
    {
        hash = 0;
        count = 0;
        if (!HasDisease)
        {
            return false;
        }

        int at = DiseaseAt(index);
        hash = BinaryPrimitives.ReadInt32LittleEndian(_blob.AsSpan(at));
        count = BinaryPrimitives.ReadInt32LittleEndian(_blob.AsSpan(at + 4));
        return true;
    }

    public void SetDisease(int index, int hash, int count)
    {
        if (!HasDisease)
        {
            throw new InvalidOperationException("This sim image has no disease grid.");
        }

        int at = DiseaseAt(index);
        BinaryPrimitives.WriteInt32LittleEndian(_blob.AsSpan(at), hash);
        BinaryPrimitives.WriteInt32LittleEndian(_blob.AsSpan(at + 4), count);
    }

    public int Tail(int index, int slot)
    {
        if (!HasRawTail && !HasBackwall)
        {
            throw new InvalidOperationException("This sim image has no per-cell tail.");
        }

        if ((uint)slot > 2)
        {
            throw new ArgumentOutOfRangeException(nameof(slot));
        }

        return BinaryPrimitives.ReadInt32LittleEndian(_blob.AsSpan(TailAt(index) + (slot * 4)));
    }

    public void SetTail(int index, int slot, int value)
    {
        if (!HasRawTail && !HasBackwall)
        {
            throw new InvalidOperationException("This sim image has no per-cell tail.");
        }

        if ((uint)slot > 2)
        {
            throw new ArgumentOutOfRangeException(nameof(slot));
        }

        BinaryPrimitives.WriteInt32LittleEndian(_blob.AsSpan(TailAt(index) + (slot * 4)), value);
    }

    public float TailSingle(int index, int slot)
    {
        return BitConverter.Int32BitsToSingle(Tail(index, slot));
    }

    public void SetBackwall(int index, int elementHash, float mass, float temperature)
    {
        if (!HasBackwall)
        {
            throw new InvalidOperationException("This sim image has no backwall grid.");
        }

        int at = TailAt(index);
        BinaryPrimitives.WriteInt32LittleEndian(_blob.AsSpan(at), elementHash);
        WriteSingle(at + 4, mass);
        WriteSingle(at + 8, temperature);
    }

    private int CellAt(int index)
    {
        if ((uint)index >= (uint)CellCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        return HeaderSize + (index * CellSize);
    }

    private int DiseaseAt(int index)
    {
        CellAt(index);
        return _diseaseAt + (index * DiseaseSize);
    }

    private int TailAt(int index)
    {
        CellAt(index);
        return _tailAt + (index * TailSize);
    }

    private float ReadSingle(int at)
    {
        return BinaryPrimitives.ReadSingleLittleEndian(_blob.AsSpan(at));
    }

    private void WriteSingle(int at, float value)
    {
        BinaryPrimitives.WriteSingleLittleEndian(_blob.AsSpan(at), value);
    }
}

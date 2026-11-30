using System.Buffers.Binary;
using System.Text;

namespace OniSave.IO;

/// <summary>
/// Little-endian reader matching the game's <c>FastReader</c> and <c>IOHelper</c>.
/// A Klei string is an int32 byte count followed by UTF-8. A count of -1 is null.
/// </summary>
public sealed class KleiReader
{
    private readonly byte[] _bytes;

    public KleiReader(byte[] bytes)
    {
        _bytes = bytes;
    }

    public int Position { get; set; }

    public int Length => _bytes.Length;

    public int Remaining => _bytes.Length - Position;

    public byte U8()
    {
        return _bytes[Position++];
    }

    public sbyte I8()
    {
        return (sbyte)U8();
    }

    public short I16()
    {
        short value = BinaryPrimitives.ReadInt16LittleEndian(_bytes.AsSpan(Position));
        Position += 2;
        return value;
    }

    public ushort U16()
    {
        ushort value = BinaryPrimitives.ReadUInt16LittleEndian(_bytes.AsSpan(Position));
        Position += 2;
        return value;
    }

    public int I32()
    {
        int value = BinaryPrimitives.ReadInt32LittleEndian(_bytes.AsSpan(Position));
        Position += 4;
        return value;
    }

    public uint U32()
    {
        uint value = BinaryPrimitives.ReadUInt32LittleEndian(_bytes.AsSpan(Position));
        Position += 4;
        return value;
    }

    public long I64()
    {
        long value = BinaryPrimitives.ReadInt64LittleEndian(_bytes.AsSpan(Position));
        Position += 8;
        return value;
    }

    public ulong U64()
    {
        ulong value = BinaryPrimitives.ReadUInt64LittleEndian(_bytes.AsSpan(Position));
        Position += 8;
        return value;
    }

    public float F32()
    {
        float value = BinaryPrimitives.ReadSingleLittleEndian(_bytes.AsSpan(Position));
        Position += 4;
        return value;
    }

    public double F64()
    {
        double value = BinaryPrimitives.ReadDoubleLittleEndian(_bytes.AsSpan(Position));
        Position += 8;
        return value;
    }

    public string? String()
    {
        int count = I32();
        if (count < 0)
        {
            return null;
        }

        string value = Encoding.UTF8.GetString(_bytes, Position, count);
        Position += count;
        return value;
    }

    public byte[] Bytes(int count)
    {
        var value = new byte[count];
        Buffer.BlockCopy(_bytes, Position, value, 0, count);
        Position += count;
        return value;
    }

    public void Skip(int count)
    {
        Position += count;
    }
}

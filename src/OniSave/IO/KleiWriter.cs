using System.Text;

namespace OniSave.IO;

/// <summary>
/// Little-endian writer matching <c>BinaryWriter</c> plus <c>WriteKleiString</c>.
/// The game's Mono <c>BinaryWriter.Write(char[])</c> writes raw encoded bytes with no length prefix.
/// </summary>
public sealed class KleiWriter
{
    private readonly MemoryStream _stream = new();
    private readonly BinaryWriter _writer;

    public KleiWriter()
    {
        _writer = new BinaryWriter(_stream, Encoding.UTF8, leaveOpen: true);
    }

    public long Position
    {
        get => _stream.Position;
        set => _stream.Position = value;
    }

    public void U8(byte value) => _writer.Write(value);

    public void I8(sbyte value) => _writer.Write(value);

    public void I16(short value) => _writer.Write(value);

    public void U16(ushort value) => _writer.Write(value);

    public void I32(int value) => _writer.Write(value);

    public void U32(uint value) => _writer.Write(value);

    public void I64(long value) => _writer.Write(value);

    public void U64(ulong value) => _writer.Write(value);

    public void F32(float value) => _writer.Write(value);

    public void F64(double value) => _writer.Write(value);

    public void Bool(bool value) => _writer.Write(value ? (byte)1 : (byte)0);

    public void Bytes(ReadOnlySpan<byte> value)
    {
        _writer.Write(value);
    }

    public void String(string? value)
    {
        if (value == null)
        {
            _writer.Write(-1);
            return;
        }

        byte[] encoded = Encoding.UTF8.GetBytes(value);
        _writer.Write(encoded.Length);
        _writer.Write(encoded);
    }

    public void Raw(string ascii)
    {
        _writer.Write(Encoding.UTF8.GetBytes(ascii));
    }

    public long PlaceLength()
    {
        long at = _stream.Position;
        _writer.Write(0);
        return at;
    }

    public void PatchLength(long at, long contentStart)
    {
        long end = _stream.Position;
        _stream.Position = at;
        _writer.Write((int)(end - contentStart));
        _stream.Position = end;
    }

    public byte[] ToArray()
    {
        _writer.Flush();
        return _stream.ToArray();
    }
}

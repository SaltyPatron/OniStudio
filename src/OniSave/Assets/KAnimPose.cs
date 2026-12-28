using System.Buffers.Binary;
using System.Numerics;

namespace OniSave.Assets;

/// <summary>The first frame of a Klei ANIM v5 clip, in front-to-back draw order.</summary>
public readonly record struct KAnimPose(int SymbolHash, int Frame, Matrix3x2 Transform)
{
    public static KAnimPose[] ReadFirstFrame(ReadOnlySpan<byte> data)
    {
        if (data.Length < 24 || !data[..4].SequenceEqual("ANIM"u8) || BinaryPrimitives.ReadInt32LittleEndian(data[4..]) != 5
            || BinaryPrimitives.ReadInt32LittleEndian(data[16..]) <= 0) return [];
        int nameLength = BinaryPrimitives.ReadInt32LittleEndian(data[20..]);
        if (nameLength < 0 || nameLength > data.Length - 56) return [];
        data = data[(24 + nameLength)..];
        if (BinaryPrimitives.ReadInt32LittleEndian(data[8..]) <= 0) return [];
        int count = BinaryPrimitives.ReadInt32LittleEndian(data[28..]);
        data = data[32..];
        const int stride = 60;
        if (count <= 0 || count > data.Length / stride) return [];
        var parts = new KAnimPose[count];
        for (int i = 0; i < count; i++, data = data[stride..])
        {
            var m = new Matrix3x2(BinaryPrimitives.ReadSingleLittleEndian(data[32..]), BinaryPrimitives.ReadSingleLittleEndian(data[36..]),
                BinaryPrimitives.ReadSingleLittleEndian(data[40..]), BinaryPrimitives.ReadSingleLittleEndian(data[44..]),
                BinaryPrimitives.ReadSingleLittleEndian(data[48..]), BinaryPrimitives.ReadSingleLittleEndian(data[52..]));
            if (!float.IsFinite(m.GetDeterminant()) || !float.IsFinite(m.M31) || !float.IsFinite(m.M32)) return [];
            parts[i] = new(BinaryPrimitives.ReadInt32LittleEndian(data), BinaryPrimitives.ReadInt32LittleEndian(data[4..]), m);
        }
        return parts;
    }
}

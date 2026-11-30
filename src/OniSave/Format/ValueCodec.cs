using OniSave.IO;

namespace OniSave.Format;

/// <summary>
/// Reads and writes values the way <c>Helper.WriteValue</c> and <c>DeserializationMapping.ReadValue</c> do.
/// Packed primitives stay packed. Value-type elements of a list or array are written without their own length.
/// Every other user-defined value is length-framed, and bytes left inside that frame are kept as the object's tail.
/// </summary>
public sealed class ValueCodec
{
    private readonly TemplateDirectory _templates;

    public ValueCodec(TemplateDirectory templates)
    {
        _templates = templates;
    }

    public KValue ReadValue(KleiReader reader, TypeNode type)
    {
        switch (type.Kind)
        {
            case SerializationKind.SByte:
                return Number(type.Kind, (ulong)(byte)reader.I8());
            case SerializationKind.Byte:
                return Number(type.Kind, reader.U8());
            case SerializationKind.Boolean:
                return new KBool { Value = reader.U8() == 1 };
            case SerializationKind.Int16:
                return Number(type.Kind, (ulong)(ushort)reader.I16());
            case SerializationKind.UInt16:
                return Number(type.Kind, reader.U16());
            case SerializationKind.Int32:
                return Number(type.Kind, (ulong)(uint)reader.I32());
            case SerializationKind.UInt32:
                return Number(type.Kind, reader.U32());
            case SerializationKind.Int64:
                return Number(type.Kind, (ulong)reader.I64());
            case SerializationKind.UInt64:
                return Number(type.Kind, reader.U64());
            case SerializationKind.Single:
                return new KReal { Value = reader.F32() };
            case SerializationKind.Double:
                return new KReal { IsDouble = true, Value = reader.F64() };
            case SerializationKind.String:
                return new KText { Value = reader.String() };
            case SerializationKind.Enumeration:
                return new KEnum { TypeName = type.Name ?? "enum", Value = reader.I32() };
            case SerializationKind.Vector2I:
                return new KVec { Kind = type.Kind, Components = [reader.I32(), reader.I32()] };
            case SerializationKind.Vector2:
                return new KVec { Kind = type.Kind, Components = [reader.F32(), reader.F32()] };
            case SerializationKind.Vector3:
                return new KVec { Kind = type.Kind, Components = [reader.F32(), reader.F32(), reader.F32()] };
            case SerializationKind.Colour:
                return new KColor { R = reader.U8(), G = reader.U8(), B = reader.U8(), A = reader.U8() };
            case SerializationKind.Array:
            case SerializationKind.List:
            case SerializationKind.HashSet:
            case SerializationKind.Queue:
                return ReadCollection(reader, type);
            case SerializationKind.Dictionary:
                return ReadDictionary(reader, type);
            case SerializationKind.Pair:
                return ReadPair(reader, type);
            case SerializationKind.UserDefined:
                return ReadUserDefined(reader, type);
            default:
                throw new SaveFormatException($"Cannot read kind {type.Kind} at {reader.Position}.");
        }
    }

    public KObj ReadTypedObject(KleiReader reader)
    {
        string? name = reader.String() ?? throw new SaveFormatException($"Object type name is null at {reader.Position}.");
        return ReadBare(reader, _templates.Get(name), bound: null);
    }

    public void WriteValue(KleiWriter writer, TypeNode type, KValue value)
    {
        if (value is KNull)
        {
            WriteNull(writer, type);
            return;
        }

        switch (type.Kind)
        {
            case SerializationKind.SByte:
                writer.I8((sbyte)((KNumber)value).Bits);
                break;
            case SerializationKind.Byte:
                writer.U8((byte)((KNumber)value).Bits);
                break;
            case SerializationKind.Boolean:
                writer.Bool(((KBool)value).Value);
                break;
            case SerializationKind.Int16:
                writer.I16((short)((KNumber)value).Bits);
                break;
            case SerializationKind.UInt16:
                writer.U16((ushort)((KNumber)value).Bits);
                break;
            case SerializationKind.Int32:
                writer.I32((int)((KNumber)value).Bits);
                break;
            case SerializationKind.UInt32:
                writer.U32((uint)((KNumber)value).Bits);
                break;
            case SerializationKind.Int64:
                writer.I64((long)((KNumber)value).Bits);
                break;
            case SerializationKind.UInt64:
                writer.U64(((KNumber)value).Bits);
                break;
            case SerializationKind.Single:
                writer.F32((float)((KReal)value).Value);
                break;
            case SerializationKind.Double:
                writer.F64(((KReal)value).Value);
                break;
            case SerializationKind.String:
                writer.String(((KText)value).Value);
                break;
            case SerializationKind.Enumeration:
                writer.I32(((KEnum)value).Value);
                break;
            case SerializationKind.Vector2I:
                WriteInts(writer, (KVec)value, 2);
                break;
            case SerializationKind.Vector2:
                WriteFloats(writer, (KVec)value, 2);
                break;
            case SerializationKind.Vector3:
                WriteFloats(writer, (KVec)value, 3);
                break;
            case SerializationKind.Colour:
                var color = (KColor)value;
                writer.U8(color.R);
                writer.U8(color.G);
                writer.U8(color.B);
                writer.U8(color.A);
                break;
            case SerializationKind.Array:
            case SerializationKind.List:
            case SerializationKind.HashSet:
            case SerializationKind.Queue:
                WriteCollection(writer, type, value);
                break;
            case SerializationKind.Dictionary:
                WriteDictionary(writer, type, (KMap)value);
                break;
            case SerializationKind.Pair:
                WritePair(writer, type, (KPair)value);
                break;
            case SerializationKind.UserDefined:
                WriteUserDefined(writer, value);
                break;
            default:
                throw new SaveFormatException($"Cannot write kind {type.Kind}.");
        }
    }

    public void WriteTypedObject(KleiWriter writer, KObj value)
    {
        writer.String(value.TypeName);
        WriteObjectBody(writer, value);
    }

    public void WriteObjectBody(KleiWriter writer, KObj value)
    {
        WriteBare(writer, value);
    }

    public bool Owns(string typeName)
    {
        return _templates.TryGet(typeName, out _);
    }

    public KObj ReadObjectBody(KleiReader reader, string typeName, int bound)
    {
        return ReadBare(reader, _templates.Get(typeName), bound);
    }

    private KValue ReadCollection(KleiReader reader, TypeNode type)
    {
        int byteLength = reader.I32();
        int count = reader.I32();
        if (count < 0)
        {
            return new KNull();
        }

        TypeNode element = type.Arguments[0];
        int start = reader.Position;
        if (type.Kind != SerializationKind.HashSet && SerializationKindExtensions.IsPod(element.Kind))
        {
            int size = SerializationKindExtensions.PodSize(element.Kind);
            var pod = new KPod
            {
                Collection = type.Kind,
                Element = element.Kind,
                Count = count,
                Raw = reader.Bytes(count * size),
            };
            Expect(reader, start, byteLength, type.Describe());
            return pod;
        }

        bool bare = element.IsValueType;
        var sequence = new KSequence { Kind = type.Kind, ItemType = element };
        for (int i = 0; i < count; i++)
        {
            sequence.Items.Add(bare ? ReadBare(reader, _templates.Get(element.Name!), bound: null) : ReadValue(reader, element));
        }

        Expect(reader, start, byteLength, type.Describe());
        return sequence;
    }

    private KValue ReadDictionary(KleiReader reader, TypeNode type)
    {
        int byteLength = reader.I32();
        int count = reader.I32();
        if (count < 0)
        {
            return new KNull();
        }

        int start = reader.Position;
        var values = new KValue[count];
        for (int i = 0; i < count; i++)
        {
            values[i] = ReadValue(reader, type.Arguments[1]);
        }

        var map = new KMap { KeyType = type.Arguments[0], ValueType = type.Arguments[1] };
        for (int i = 0; i < count; i++)
        {
            map.Entries.Add(new KPair { Key = ReadValue(reader, type.Arguments[0]), Value = values[i] });
        }

        Expect(reader, start, byteLength, "dictionary");
        return map;
    }

    private KValue ReadPair(KleiReader reader, TypeNode type)
    {
        int byteLength = reader.I32();
        if (byteLength < 0)
        {
            return new KNull();
        }

        int start = reader.Position;
        var pair = new KPair
        {
            Key = ReadValue(reader, type.Arguments[0]),
            Value = ReadValue(reader, type.Arguments[1]),
        };
        Expect(reader, start, byteLength, "pair");
        return pair;
    }

    private KValue ReadUserDefined(KleiReader reader, TypeNode type)
    {
        int byteLength = reader.I32();
        if (byteLength < 0)
        {
            return new KNull();
        }

        string name = type.Name ?? throw new SaveFormatException($"User-defined type has no name at {reader.Position}.");
        if (!_templates.TryGet(name, out ObjectTemplate? template))
        {
            return new KBlob { TypeName = name, Data = reader.Bytes(byteLength) };
        }

        return ReadBare(reader, template, byteLength);
    }

    private KObj ReadBare(KleiReader reader, ObjectTemplate template, int? bound)
    {
        int start = reader.Position;
        var obj = new KObj { TypeName = template.Name };
        foreach (TemplateMember member in template.Members)
        {
            obj.Members.Add(new KMember
            {
                Name = member.Name,
                Value = ReadValue(reader, member.Type),
            });
        }

        if (bound is int limit)
        {
            int used = reader.Position - start;
            if (used > limit)
            {
                throw new SaveFormatException(
                    $"'{template.Name}' consumed {used} bytes of a {limit}-byte frame at {start}.");
            }

            if (used < limit)
            {
                obj.Tail = reader.Bytes(limit - used);
            }
        }

        return obj;
    }

    private void WriteCollection(KleiWriter writer, TypeNode type, KValue value)
    {
        if (value is KPod pod)
        {
            writer.I32(pod.Raw.Length);
            writer.I32(pod.Count);
            writer.Bytes(pod.Raw);
            return;
        }

        var sequence = (KSequence)value;
        TypeNode element = type.Arguments[0];
        bool bare = element.IsValueType;
        long at = writer.PlaceLength();
        writer.I32(sequence.Items.Count);
        long start = writer.Position;
        foreach (KValue item in sequence.Items)
        {
            if (bare)
            {
                WriteBare(writer, (KObj)item);
            }
            else
            {
                WriteValue(writer, element, item);
            }
        }

        writer.PatchLength(at, start);
    }

    private void WriteDictionary(KleiWriter writer, TypeNode type, KMap map)
    {
        long at = writer.PlaceLength();
        writer.I32(map.Entries.Count);
        long start = writer.Position;
        foreach ((KValue _, KValue entryValue) in map.Entries)
        {
            WriteValue(writer, type.Arguments[1], entryValue);
        }

        foreach ((KValue entryKey, KValue _) in map.Entries)
        {
            WriteValue(writer, type.Arguments[0], entryKey);
        }

        writer.PatchLength(at, start);
    }

    private void WritePair(KleiWriter writer, TypeNode type, KPair pair)
    {
        long at = writer.PlaceLength();
        long start = writer.Position;
        WriteValue(writer, type.Arguments[0], pair.Key);
        WriteValue(writer, type.Arguments[1], pair.Value);
        writer.PatchLength(at, start);
    }

    private void WriteUserDefined(KleiWriter writer, KValue value)
    {
        if (value is KBlob blob)
        {
            writer.I32(blob.Data.Length);
            writer.Bytes(blob.Data);
            return;
        }

        long at = writer.PlaceLength();
        long start = writer.Position;
        WriteBare(writer, (KObj)value);
        writer.PatchLength(at, start);
    }

    private void WriteBare(KleiWriter writer, KObj value)
    {
        ObjectTemplate template = _templates.Get(value.TypeName);
        if (value.Members.Count != template.Members.Count)
        {
            throw new SaveFormatException(
                $"'{value.TypeName}' has {value.Members.Count} members and its template has {template.Members.Count}.");
        }

        for (int i = 0; i < template.Members.Count; i++)
        {
            WriteValue(writer, template.Members[i].Type, value.Members[i].Value);
        }

        if (value.Tail.Length > 0)
        {
            writer.Bytes(value.Tail);
        }
    }

    private static void WriteNull(KleiWriter writer, TypeNode type)
    {
        switch (type.Kind)
        {
            case SerializationKind.UserDefined:
                writer.I32(-1);
                break;
            case SerializationKind.String:
                writer.String(null);
                break;
            case SerializationKind.Array:
            case SerializationKind.List:
            case SerializationKind.HashSet:
            case SerializationKind.Queue:
            case SerializationKind.Dictionary:
            case SerializationKind.Pair:
                writer.I32(0);
                writer.I32(-1);
                break;
            default:
                throw new SaveFormatException($"Kind {type.Kind} cannot be null.");
        }
    }

    private static void WriteInts(KleiWriter writer, KVec vec, int count)
    {
        for (int i = 0; i < count; i++)
        {
            writer.I32((int)vec.Components[i]);
        }
    }

    private static void WriteFloats(KleiWriter writer, KVec vec, int count)
    {
        for (int i = 0; i < count; i++)
        {
            writer.F32((float)vec.Components[i]);
        }
    }

    private static KNumber Number(SerializationKind kind, ulong bits)
    {
        return new KNumber { Kind = kind, Bits = bits };
    }

    private static void Expect(KleiReader reader, int start, int byteLength, string what)
    {
        int used = reader.Position - start;
        if (used != byteLength)
        {
            throw new SaveFormatException($"{what} used {used} bytes and its frame declared {byteLength} at {start}.");
        }
    }
}

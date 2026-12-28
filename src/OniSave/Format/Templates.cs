using OniSave.IO;

namespace OniSave.Format;

public sealed class TemplateMember
{
    public required string Name { get; init; }

    public required TypeNode Type { get; init; }
}

/// <summary>
/// The schema of one type. Fields are stored first, then properties, which is the order
/// <c>SerializationTemplate.SerializeData</c> writes them.
/// </summary>
public sealed class ObjectTemplate
{
    public required string Name { get; init; }

    public int FieldCount { get; set; }

    public List<TemplateMember> Members { get; } = [];
}

/// <summary>
/// The template directory the game writes with <c>Manager.SerializeDirectory</c> before the compressed body.
/// </summary>
public sealed class TemplateDirectory
{
    private readonly Dictionary<string, ObjectTemplate> _byName = new(StringComparer.Ordinal);

    public List<ObjectTemplate> Templates { get; } = [];

    public ObjectTemplate Get(string name)
    {
        if (!_byName.TryGetValue(name, out ObjectTemplate? template))
        {
            throw new SaveFormatException($"The save has no serialization template for '{name}'.");
        }

        return template;
    }

    public bool TryGet(string name, out ObjectTemplate template)
    {
        return _byName.TryGetValue(name, out template!);
    }

    internal void Append(ObjectTemplate template)
    {
        _byName.Add(template.Name, template);
        Templates.Add(template);
    }

    internal void Restore(IReadOnlyList<ObjectTemplate> templates)
    {
        _byName.Clear();
        Templates.Clear();
        foreach (var item in templates) Append(item);
    }

    public static TemplateDirectory Read(KleiReader reader)
    {
        var directory = new TemplateDirectory();
        int count = reader.I32();
        for (int i = 0; i < count; i++)
        {
            string? name = reader.String() ?? throw new SaveFormatException($"Template {i} has a null name at {reader.Position}.");
            var template = new ObjectTemplate { Name = name };
            int fields = reader.I32();
            int properties = reader.I32();
            template.FieldCount = fields;
            for (int f = 0; f < fields + properties; f++)
            {
                string? member = reader.String() ?? throw new SaveFormatException($"Template '{name}' has a null member name.");
                template.Members.Add(new TemplateMember
                {
                    Name = member,
                    Type = ReadType(reader),
                });
            }

            directory.Append(template);
        }

        return directory;
    }

    public void Write(KleiWriter writer)
    {
        writer.I32(Templates.Count);
        foreach (ObjectTemplate template in Templates)
        {
            writer.String(template.Name);
            writer.I32(template.FieldCount);
            writer.I32(template.Members.Count - template.FieldCount);
            foreach (TemplateMember member in template.Members)
            {
                writer.String(member.Name);
                WriteType(writer, member.Type);
            }
        }
    }

    public static TypeNode ReadType(KleiReader reader)
    {
        var node = new TypeNode { Info = reader.U8() };
        if (node.IsGeneric)
        {
            if (node.Kind == SerializationKind.UserDefined)
            {
                node.Name = reader.String();
            }
            else if (node.Kind is not (
                SerializationKind.Dictionary
                or SerializationKind.HashSet
                or SerializationKind.List
                or SerializationKind.Pair
                or SerializationKind.Queue))
            {
                throw new SaveFormatException($"Unknown generic kind {(byte)node.Kind} at {reader.Position}.");
            }

            int argc = reader.U8();
            for (int i = 0; i < argc; i++)
            {
                node.Arguments.Add(ReadType(reader));
            }

            return node;
        }

        switch (node.Kind)
        {
            case SerializationKind.UserDefined:
            case SerializationKind.Enumeration:
                node.Name = reader.String();
                break;
            case SerializationKind.Array:
                node.Arguments.Add(ReadType(reader));
                break;
            case SerializationKind.SByte:
            case SerializationKind.Byte:
            case SerializationKind.Boolean:
            case SerializationKind.Int16:
            case SerializationKind.UInt16:
            case SerializationKind.Int32:
            case SerializationKind.UInt32:
            case SerializationKind.Int64:
            case SerializationKind.UInt64:
            case SerializationKind.Single:
            case SerializationKind.Double:
            case SerializationKind.String:
            case SerializationKind.Vector2I:
            case SerializationKind.Vector2:
            case SerializationKind.Vector3:
            case SerializationKind.Colour:
                break;
            default:
                throw new SaveFormatException($"Unknown type kind {(byte)node.Kind} at {reader.Position}.");
        }

        return node;
    }

    public static void WriteType(KleiWriter writer, TypeNode node)
    {
        writer.U8(node.Info);
        if (node.IsGeneric)
        {
            if (node.Kind == SerializationKind.UserDefined)
            {
                writer.String(node.Name);
            }

            writer.U8((byte)node.Arguments.Count);
            foreach (TypeNode argument in node.Arguments)
            {
                WriteType(writer, argument);
            }

            return;
        }

        switch (node.Kind)
        {
            case SerializationKind.UserDefined:
            case SerializationKind.Enumeration:
                writer.String(node.Name);
                break;
            case SerializationKind.Array:
                WriteType(writer, node.Arguments[0]);
                break;
        }
    }
}

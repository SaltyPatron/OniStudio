namespace OniSave.Format;

/// <summary>
/// A zero value for a template type, so an empty list or dictionary can grow
/// an entry the writer already knows how to emit.
/// </summary>
public static class ValueBlank
{
    public static bool TryCreate(TypeNode type, TemplateDirectory templates, out KValue value)
    {
        KValue? created = Create(type, templates);
        value = created ?? new KNull();
        return created != null;
    }

    private static KValue? Create(TypeNode type, TemplateDirectory templates)
    {
        switch (type.Kind)
        {
            case SerializationKind.SByte:
            case SerializationKind.Byte:
            case SerializationKind.Int16:
            case SerializationKind.UInt16:
            case SerializationKind.Int32:
            case SerializationKind.UInt32:
            case SerializationKind.Int64:
            case SerializationKind.UInt64:
                return new KNumber { Kind = type.Kind, Bits = 0 };
            case SerializationKind.Boolean:
                return new KBool { Value = false };
            case SerializationKind.Single:
                return new KReal { IsDouble = false, Value = 0 };
            case SerializationKind.Double:
                return new KReal { IsDouble = true, Value = 0 };
            case SerializationKind.String:
                return new KText { Value = "" };
            case SerializationKind.Enumeration:
                return new KEnum { TypeName = type.Name ?? "", Value = 0 };
            case SerializationKind.Vector2I:
                return new KVec { Kind = type.Kind, Components = [0, 0] };
            case SerializationKind.Vector2:
                return new KVec { Kind = type.Kind, Components = [0, 0] };
            case SerializationKind.Vector3:
                return new KVec { Kind = type.Kind, Components = [0, 0, 0] };
            case SerializationKind.Colour:
                return new KColor();
            case SerializationKind.Array:
            case SerializationKind.List:
            case SerializationKind.HashSet:
            case SerializationKind.Queue:
                TypeNode element = type.Arguments[0];
                if (type.Kind != SerializationKind.HashSet && SerializationKindExtensions.IsPod(element.Kind))
                {
                    return new KPod
                    {
                        Collection = type.Kind,
                        Element = element.Kind,
                        Count = 0,
                        Raw = [],
                    };
                }

                return new KSequence { Kind = type.Kind, ItemType = element };
            case SerializationKind.Dictionary:
                return new KMap { KeyType = type.Arguments[0], ValueType = type.Arguments[1] };
            case SerializationKind.Pair:
                if (!TryCreate(type.Arguments[0], templates, out KValue key) || !TryCreate(type.Arguments[1], templates, out KValue entry))
                {
                    return null;
                }

                return new KPair { Key = key, Value = entry };
            case SerializationKind.UserDefined:
                if (type.Name == null || !templates.TryGet(type.Name, out ObjectTemplate? template))
                {
                    return null;
                }

                var obj = new KObj { TypeName = template.Name };
                foreach (TemplateMember member in template.Members)
                {
                    if (!TryCreate(member.Type, templates, out KValue memberValue))
                    {
                        return null;
                    }

                    obj.Members.Add(new KMember { Name = member.Name, Value = memberValue });
                }

                return obj;
            default:
                return null;
        }
    }
}

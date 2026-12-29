using System.Collections.Immutable;
using System.Reflection.Metadata;

namespace OniSave.Host;

// Match definitions across modules without loading Unity or executing initializers.
// A derived class often has a constructed generic base. Its definition, including
// arity, is the identity needed for inheritance and interface traversal.
internal sealed class AssemblyTypes(MetadataReader reader, string assembly)
    : ISignatureTypeProvider<string, object?>
{
    public string Name(EntityHandle handle) => handle.Kind switch
    {
        HandleKind.TypeDefinition => GetTypeFromDefinition(reader, (TypeDefinitionHandle)handle, 0),
        HandleKind.TypeReference => GetTypeFromReference(reader, (TypeReferenceHandle)handle, 0),
        HandleKind.TypeSpecification => GetTypeFromSpecification(reader, null, (TypeSpecificationHandle)handle, 0),
        _ => throw new BadImageFormatException($"Expected a type, got {handle.Kind}.")
    };

    private string Qualified(string scope, StringHandle ns, string name) =>
        scope + "::" + (ns.IsNil ? "" : reader.GetString(ns) + ".") + name;

    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle handle, byte kind)
    {
        var type = r.GetTypeDefinition(handle);
        string name = r.GetString(type.Name);
        return type.IsNested ? Name(type.GetDeclaringType()) + "+" + name : Qualified(assembly, type.Namespace, name);
    }

    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle handle, byte kind)
    {
        var type = r.GetTypeReference(handle);
        string name = r.GetString(type.Name);
        var scope = type.ResolutionScope;
        if (scope.Kind == HandleKind.TypeReference) return Name(scope) + "+" + name;
        string owner = scope.Kind == HandleKind.AssemblyReference
            ? r.GetString(r.GetAssemblyReference((AssemblyReferenceHandle)scope).Name) : assembly;
        return Qualified(owner, type.Namespace, name);
    }

    public string GetTypeFromSpecification(MetadataReader r, object? context, TypeSpecificationHandle handle, byte kind) =>
        r.GetTypeSpecification(handle).DecodeSignature(this, context);
    public string GetGenericInstantiation(string type, ImmutableArray<string> arguments) => type;
    public string GetArrayType(string element, ArrayShape shape) => element + "[" + new string(',', shape.Rank - 1) + "]";
    public string GetSZArrayType(string element) => element + "[]";
    public string GetByReferenceType(string element) => element + "&";
    public string GetPointerType(string element) => element + "*";
    public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";
    public string GetGenericMethodParameter(object? context, int index) => "!!" + index;
    public string GetGenericTypeParameter(object? context, int index) => "!" + index;
    public string GetModifiedType(string modifier, string type, bool required) => type;
    public string GetPinnedType(string element) => element;
    public string GetPrimitiveType(PrimitiveTypeCode type) => type.ToString();
}

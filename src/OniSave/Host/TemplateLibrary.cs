using System.Reflection;
using OniSave.Format;

namespace OniSave.Host;

/// <summary>Compare saved contracts to Klei's installed writer. Reading never changes the colony.</summary>
public static class TemplateLibrary
{
    public sealed record Reference(string Name, ObjectTemplate? Saved, IReadOnlyList<string> UsedBy);

    public static IReadOnlyList<Reference> Inspect(TemplateDirectory directory)
    {
        var uses = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var template in directory.Templates)
        {
            uses.TryAdd(template.Name, []);
            foreach (var member in template.Members) Visit(member.Type, $"{template.Name}.{member.Name}");
        }
        return uses.Select(pair => new Reference(pair.Key, directory.TryGet(pair.Key, out var saved) ? saved : null, pair.Value))
            .OrderBy(row => row.Saved != null).ThenBy(row => row.Name, StringComparer.Ordinal).ToArray();

        void Visit(TypeNode node, string owner)
        {
            if (node.Kind == SerializationKind.UserDefined && node.Name is { } name)
            {
                if (!uses.TryGetValue(name, out var list)) uses[name] = list = [];
                list.Add(owner);
                // Generic arguments are metadata. A ResourceRef stores its Guid, not a copy of the resource.
                return;
            }
            foreach (var arg in node.Arguments) Visit(arg, owner);
        }
    }

    public static ObjectTemplate ReadInstalled(string name)
    {
        var game = GameAssemblies.Load();
        // Never load an arbitrary assembly named by a save. Resolve constructed types
        // exclusively against assemblies already used by the installed serializer.
        Assembly[] allowed = [game.Game, game.Serialization, typeof(string).Assembly];
        Assembly? ResolveAssembly(AssemblyName id) => allowed.FirstOrDefault(a => a.GetName().Name == id.Name);
        Type? ResolveType(Assembly? assembly, string typeName, bool ignoreCase) =>
            assembly == null ? allowed.Select(a => a.GetType(typeName)).FirstOrDefault(t => t != null) : assembly.GetType(typeName);
        var type = Type.GetType(name, ResolveAssembly, ResolveType, throwOnError: false);
        if (type == null || (type.Assembly != game.Game && type.Assembly != game.Serialization) ||
            type.FullName != name || type.ContainsGenericParameters || type.IsArray || type.IsPointer || type.IsByRef)
            throw new SaveFormatException($"Cannot resolve {name} in the installed game.");
        return InstalledTemplates.Read(game, [type]).Get(name);
    }

    /// <summary>Construct a list item or both halves of a map entry atomically.
    /// Existing schemas win. Only import missing dependencies actually needed by this value.</summary>
    public static KValue[] CreateValues(TemplateDirectory directory, params TypeNode[] types)
    {
        var staging = new TemplateDirectory();
        staging.Restore(directory.Templates);
        var active = new HashSet<string>(StringComparer.Ordinal);
        var ready = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in types) Prepare(type);
        var values = types.Select(type => ValueBlank.TryCreate(type, staging, out var value) ? value :
            throw new SaveFormatException($"Cannot create {type.Describe()}.")).ToArray();
        foreach (var addition in staging.Templates.Skip(directory.Templates.Count)) directory.Append(addition);
        return values;

        void Prepare(TypeNode node)
        {
            if (node.Kind == SerializationKind.Pair)
                foreach (var arg in node.Arguments) Prepare(arg);
            if (node.Kind != SerializationKind.UserDefined || node.Name is not { } name || ready.Contains(name)) return;
            if (!active.Add(name)) throw new SaveFormatException($"Cannot create a recursive blank {name}.");
            if (!staging.TryGet(name, out var template))
            {
                template = ReadInstalled(name);
                staging.Append(template);
            }
            foreach (var member in template.Members) Prepare(member.Type);
            active.Remove(name);
            ready.Add(name);
        }
    }
}

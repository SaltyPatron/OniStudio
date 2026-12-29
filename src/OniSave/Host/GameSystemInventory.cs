using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace OniSave.Host;

public sealed record SystemModule(string Name, Guid Mvid);
public sealed record SystemDeclaration(string Key, string? BaseType, string[] Interfaces, bool Abstract,
    string[] Events, string[] Categories, string[]? BridgeMembers);
public sealed record GameSystemInventory(SystemModule[] Modules, SystemModule? Bridge, SystemDeclaration[] Types,
    SortedDictionary<string, int> GameHashes)
{
    // These are ONI/Unity contracts. Implementations are discovered from metadata,
    // including inherited interfaces and subclasses of generic base classes.
    private static readonly Dictionary<string, string> Contracts = new(StringComparer.Ordinal)
    {
        ["Assembly-CSharp::StateMachine"] = "stateMachine", ["Assembly-CSharp::Chore"] = "chore",
        ["Assembly-CSharp::Workable"] = "workable", ["Assembly-CSharp::ColonyDiagnostic"] = "diagnostic",
        ["Assembly-CSharp::IBuildingConfig"] = "buildingConfig", ["Assembly-CSharp::IEntityConfig"] = "entityConfig",
        ["Assembly-CSharp::IMultiEntityConfig"] = "entityConfig", ["Assembly-CSharp::IEquipmentConfig"] = "equipmentConfig",
        ["Assembly-CSharp::IOreConfig"] = "oreConfig", ["Assembly-CSharp-firstpass::ResourceSet"] = "resourceSet",
        ["UnityEngine.CoreModule::UnityEngine.MonoBehaviour"] = "component",
        ["UnityEngine.CoreModule::UnityEngine.Component"] = "component",
        ["UnityEngine.CoreModule::UnityEngine.Behaviour"] = "component"
    };

    public static GameSystemInventory Read(string managedDirectory, string? bridgePath = null)
    {
        var types = new SortedDictionary<string, SystemDeclaration>(StringComparer.Ordinal);
        var hashes = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var modules = new List<SystemModule>();
        var contracts = new Dictionary<string, string>(Contracts, StringComparer.Ordinal);
        foreach (string name in new[] { "Assembly-CSharp", "Assembly-CSharp-firstpass" })
        {
            using var file = File.OpenRead(Path.Combine(managedDirectory, name + ".dll"));
            using var pe = new PEReader(file);
            var reader = pe.GetMetadataReader();
            var module = Module(reader);
            if (module.Name != name) throw new InvalidDataException($"Expected {name}, found {module.Name}.");
            modules.Add(module);
            var symbols = new AssemblyTypes(reader, name);
            foreach (var handle in reader.TypeDefinitions)
            {
                var t = reader.GetTypeDefinition(handle);
                if (reader.GetString(t.Name) == "<Module>") continue;
                string key = symbols.Name(handle);
                string? parent = t.BaseType.IsNil ? null : symbols.Name(t.BaseType);
                var interfaces = t.GetInterfaceImplementations().Select(i =>
                    symbols.Name(reader.GetInterfaceImplementation(i).Interface)).Order(StringComparer.Ordinal).ToArray();
                var events = t.GetEvents().Select(e => reader.GetString(reader.GetEventDefinition(e).Name))
                    .Order(StringComparer.Ordinal).ToArray();
                types.Add(key, new(key, parent, interfaces, t.Attributes.HasFlag(TypeAttributes.Abstract), events, [], null));
                if (parent == "Assembly-CSharp-firstpass::SimAndRenderScheduler+UpdaterManager`1")
                {
                    // Follow the scheduler's actual Update(T, dt) contracts, including new tick rates.
                    foreach (var method in t.GetMethods().Select(reader.GetMethodDefinition))
                    {
                        if (reader.GetString(method.Name) != "Update") continue;
                        string first = method.DecodeSignature(symbols, null).ParameterTypes[0];
                        if (first.StartsWith("Assembly-CSharp-firstpass::ISim", StringComparison.Ordinal))
                            contracts[first] = "simulation";
                        else if (first.StartsWith("Assembly-CSharp-firstpass::IRender", StringComparison.Ordinal))
                            contracts[first] = "render";
                        else throw new InvalidDataException($"Unknown scheduler update interface {first}.");
                    }
                }
                if (key != "Assembly-CSharp::GameHashes") continue;
                foreach (var field in t.GetFields().Select(reader.GetFieldDefinition))
                {
                    if (!field.Attributes.HasFlag(FieldAttributes.Literal)) continue;
                    var constant = reader.GetConstant(field.GetDefaultValue());
                    if (constant.TypeCode != ConstantTypeCode.Int32)
                        throw new InvalidDataException($"Unexpected GameHashes constant type {constant.TypeCode}.");
                    hashes.Add(reader.GetString(field.Name), reader.GetBlobReader(constant.Value).ReadInt32());
                }
            }
        }
        if (hashes.Count == 0 || !contracts.ContainsValue("simulation"))
            throw new InvalidDataException("GameHashes or simulation update contracts were not found in this build.");
        SystemModule? bridge = null;
        var references = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        if (bridgePath != null)
        {
            using var file = File.OpenRead(bridgePath);
            using var pe = new PEReader(file);
            var reader = pe.GetMetadataReader();
            bridge = Module(reader);
            if (bridge.Name != "OniStudioLive") throw new InvalidDataException("Expected the compiled OniStudioLive assembly.");
            var symbols = new AssemblyTypes(reader, bridge.Name);
            foreach (var member in reader.MemberReferences.Select(reader.GetMemberReference))
            {
                if (member.Parent.Kind is not (HandleKind.TypeReference or HandleKind.TypeSpecification)) continue;
                string key = symbols.Name(member.Parent);
                if (!types.ContainsKey(key)) continue;
                if (!references.TryGetValue(key, out var names)) references.Add(key, names = new(StringComparer.Ordinal));
                names.Add(reader.GetString(member.Name));
            }
        }

        string[] Classify(SystemDeclaration type)
        {
            var categories = new SortedSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            void Visit(string key)
            {
                if (!seen.Add(key)) return;
                if (contracts.TryGetValue(key, out var role)) categories.Add(role);
                if (!types.TryGetValue(key, out var item)) return;
                if (item.BaseType != null) Visit(item.BaseType);
                foreach (var parent in item.Interfaces) Visit(parent);
            }
            if (type.BaseType != null) Visit(type.BaseType);
            foreach (var contract in type.Interfaces) Visit(contract);
            if (type.Events.Length > 0) categories.Add("eventPublisher");
            return [.. categories];
        }

        return new([.. modules], bridge, types.Values.Select(t => t with
        {
            Categories = Classify(t),
            BridgeMembers = bridge == null ? null : references.TryGetValue(t.Key, out var names) ? [.. names] : []
        }).ToArray(), hashes);
    }

    private static SystemModule Module(MetadataReader reader) =>
        new(reader.GetString(reader.GetAssemblyDefinition().Name), reader.GetGuid(reader.GetModuleDefinition().Mvid));
}

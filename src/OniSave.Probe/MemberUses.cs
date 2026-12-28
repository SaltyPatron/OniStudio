using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using OniSave.Host;

// Trace runtime checks and prefab registrations without executing game code.
// Matches direct field and method operands in the installed game's main assembly.
internal static class MemberUses
{
    private static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Static | BindingFlags.Public)
        .Select(field => (OpCode)field.GetValue(null)!).ToDictionary(code => code.Value);

    public static void Run(IEnumerable<string> queries)
    {
        var game = GameAssemblies.Load();
        using var stream = File.OpenRead(game.Game.Location);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        var targets = new Dictionary<int, string>();
        foreach (string query in queries)
        {
            int separator = query.LastIndexOf('.');
            if (separator <= 0) throw new ArgumentException("Supply Type.Member for each query.");
            var type = game.Require(query[..separator]);
            if (type.Assembly != game.Game) throw new ArgumentException($"{type} is outside the main assembly.");
            var members = type.GetMember(query[(separator + 1)..], BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (members.Length == 0) throw new MissingMemberException(query);
            foreach (var member in members)
            {
                if (member is PropertyInfo p)
                    foreach (var accessor in p.GetAccessors(true)) targets[accessor.MetadataToken] = query;
                else if (member is MethodBase or FieldInfo) targets[member.MetadataToken] = query;
                else throw new NotSupportedException(query);
            }
        }
        var counts = targets.Values.Distinct().ToDictionary(name => name, _ => 0);
        foreach (var handle in metadata.MethodDefinitions)
        {
            var def = metadata.GetMethodDefinition(handle);
            if (def.RelativeVirtualAddress == 0) continue;
            var il = pe.GetMethodBody(def.RelativeVirtualAddress).GetILReader();
            while (il.RemainingBytes > 0)
            {
                int offset = il.Offset;
                byte code = il.ReadByte();
                var op = Codes[code == 0xfe ? unchecked((short)(0xfe00 | il.ReadByte())) : code];
                if (op.OperandType is OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineTok)
                {
                    int token = il.ReadInt32();
                    var reference = MetadataTokens.EntityHandle(token);
                    bool generic = reference.Kind == HandleKind.MethodSpecification;
                    if (generic) reference = metadata.GetMethodSpecification((MethodSpecificationHandle)reference).Method;
                    if (!targets.TryGetValue(MetadataTokens.GetToken(reference), out var name)) continue;
                    var owner = game.Game.ManifestModule.ResolveMethod(MetadataTokens.GetToken(handle))!;
                    string arguments = generic ? "<" + string.Join(", ", game.Game.ManifestModule.ResolveMethod(token)!
                        .GetGenericArguments().Select(t => t.FullName)) + ">" : "";
                    Console.WriteLine($"{name}{arguments}  {owner.DeclaringType}.{owner.Name}  IL_{offset:x4} {op.Name}");
                    counts[name]++;
                    continue;
                }
                int length = op.OperandType switch
                {
                    OperandType.InlineNone => 0,
                    OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                    OperandType.InlineVar => 2,
                    OperandType.InlineI8 or OperandType.InlineR => 8,
                    OperandType.InlineSwitch => checked(il.ReadInt32() * 4),
                    _ => 4
                };
                il.Offset += length;
            }
        }
        foreach (var (name, count) in counts) Console.WriteLine($"{name} direct references = {count}");
    }
}

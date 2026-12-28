using OniSave.Format;
using OniSave.IO;

namespace OniSave.Host;

/// <summary>Use the game's own schema writer when the colony hasn't encountered a component yet.</summary>
internal static class InstalledTemplates
{
    public static void Ensure(TemplateDirectory directory, params IEnumerable<string> required)
    {
        var missing = required.Distinct(StringComparer.Ordinal).Where(x => !directory.TryGet(x, out _)).ToArray();
        if (missing.Length == 0) return;
        var game = GameAssemblies.Load();
        var schema = Read(game, missing.Select(game.Require));
        var additions = missing.Select(schema.Get).ToArray();
        foreach (var template in additions) directory.Append(template);
    }

    internal static TemplateDirectory Read(GameAssemblies game, IEnumerable<Type> types)
    {
        lock (game.RuntimeSyncRoot)
        {
            Type manager = game.Require("KSerialization.Manager");
            var resolve = manager.GetMethod("GetSerializationTemplate", [typeof(Type)])
                ?? throw new SaveFormatException("Klei serialization template API unavailable.");
            game.Call(manager, "Initialize");
            game.Call(manager, "Clear");
            try
            {
                foreach (Type type in types)
                    resolve.Invoke(null, [type]);
                using var buffer = new MemoryStream();
                using var writer = new BinaryWriter(buffer);
                game.Call(manager, "SerializeDirectory", writer);
                writer.Flush();
                return TemplateDirectory.Read(new KleiReader(buffer.ToArray()));
            }
            finally
            {
                game.Call(manager, "Clear");
            }
        }
    }

    public static KObj Create(TemplateDirectory templates, string name)
    {
        var node = new TypeNode { Info = (byte)SerializationKind.UserDefined, Name = name };
        if (ValueBlank.TryCreate(node, templates, out var value) && value is KObj obj) return obj;
        throw new SaveFormatException($"Cannot build {name} from the colony schema.");
    }
}

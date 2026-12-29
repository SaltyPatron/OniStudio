using System.Runtime.CompilerServices;
using OniSave.Format;
using OniSave.Host;
using OniSave.IO;

// Exercise the actual game's component reader without constructing a Unity scene.
// Only the in-memory Health directory and payload are modified. No colony is written.
internal static class HealthStateProbe
{
    public static void Run()
    {
        var game = GameAssemblies.Load();
        var manager = game.Require("KSerialization.Manager");
        var health = game.Require("Health");
        var state = health.GetProperty("State") ?? throw new MissingMemberException("Health.State");
        var invincible = Enum.Parse(state.PropertyType, "Invincible");
        var control = health.GetField("canBeIncapacitated") ?? throw new MissingFieldException("Health.canBeIncapacitated");
        object Reader(byte[] bytes) => Activator.CreateInstance(game.Require("FastReader"), bytes)!;
        lock (game.RuntimeSyncRoot)
        {
            game.Call(manager, "Initialize");
            game.Call(manager, "Clear");
            try
            {
                manager.GetMethod("GetSerializationTemplate", [typeof(Type)])!.Invoke(null, [health]);
                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
                game.Call(manager, "SerializeDirectory", writer);
                writer.Flush();
                var directory = TemplateDirectory.Read(new KleiReader(stream.ToArray()));
                var template = directory.Get("Health");
                var info = game.Call(manager, "GetTypeInfo", state.PropertyType);
                var encoded = Convert.ToByte(info.GetType().GetField("info")!.GetValue(info));
                Console.WriteLine($"Installed Health members = {string.Join(", ", template.Members.Select(m => m.Name))}");
                Console.WriteLine($"State = {invincible} ({Convert.ToInt32(invincible)}), public setter = {state.GetSetMethod() != null}");
                if (template.Members.Any(m => m.Name == state.Name))
                {
                    Read("native");
                    return;
                }

                var member = new TemplateMember { Name = state.Name, Type = new TypeNode { Info = encoded, Name = state.PropertyType.FullName } };
                template.Members.Add(member);
                Read("appended property");
                template.Members.Remove(member);
                template.Members.Insert(0, member);
                template.FieldCount++;
                Read("prepended field");

                void Read(string variant)
                {
                    var header = new KleiWriter();
                    directory.Write(header);
                    game.Call(manager, "DeserializeDirectory", Reader(header.ToArray()));
                    if (!ValueBlank.TryCreate(new TypeNode { Info = (byte)SerializationKind.UserDefined, Name = "Health" },
                        directory, out var blank) || blank is not KObj obj) throw new InvalidDataException("Cannot construct Health.");
                    ((KBool)obj.Find(control.Name)!).Value = true;
                    ((KEnum)obj.Find(state.Name)!).Value = Convert.ToInt32(invincible);
                    var payload = new KleiWriter();
                    new ValueCodec(directory).WriteObjectBody(payload, obj);
                    var bytes = payload.ToArray();
                    object reader = Reader(bytes);
                    object target = RuntimeHelpers.GetUninitializedObject(health);
                    var before = state.GetValue(target);
                    bool ok = (bool)game.Call(game.Require("KSerialization.Deserializer"), "DeserializeTypeless", health, target, reader);
                    int position = (int)reader.GetType().GetProperty("Position")!.GetValue(reader)!;
                    if (!ok || position != bytes.Length || control.GetValue(target) is not true)
                        throw new InvalidDataException("Game failed to consume the payload or read the control field.");
                    Console.WriteLine($"{variant} = {position}/{bytes.Length} bytes, {control.Name} = true, State {before} -> {state.GetValue(target)}");
                }
            }
            finally { game.Call(manager, "Clear"); }
        }
    }
}

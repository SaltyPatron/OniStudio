using System.IO.Compression;
using System.Text.Json;
using OniSave.Format;
using OniSave.IO;

namespace OniSave.Save;

public sealed class ComponentRecord
{
    public required string TypeName { get; init; }

    public required KValue Body { get; set; }
}

public sealed class GameObjectRecord
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public float RotationX { get; set; }
    public float RotationY { get; set; }
    public float RotationZ { get; set; }
    public float RotationW { get; set; }
    public float ScaleX { get; set; }
    public float ScaleY { get; set; }
    public float ScaleZ { get; set; }
    public byte Flag { get; set; }
    public List<ComponentRecord> Components { get; } = [];

    public string Caption => $"{X:0.#}, {Y:0.#}";
}

public sealed class PrefabGroup
{
    public required string Name { get; init; }

    public List<GameObjectRecord> Objects { get; } = [];
}

/// <summary>
/// The uncompressed body, in the order <c>SaveLoader.Save</c> writes it.
/// </summary>
public sealed class WorldBody
{
    public required string WorldToken { get; init; }

    public required KObj Root { get; init; }

    public required KObj Settings { get; init; }

    /// <summary>
    /// True when the sim image lives in <c>SaveFileRoot.streamed["Sim"]</c> instead of its own section.
    /// </summary>
    public bool SimInStream { get; init; }

    public byte[] Sim { get; set; } = [];

    public int EntityMajor { get; set; }

    public int EntityMinor { get; set; }

    public List<PrefabGroup> Groups { get; } = [];

    public required KObj GameData { get; set; }

    public byte[] Trailing { get; set; } = [];
}

/// <summary>
/// One Oxygen Not Included save. The layout is the one <c>SaveLoader</c> writes:
/// a fixed header, the JSON game-info record, the KSerialization template directory,
/// then a zlib stream of the world root, settings, sim image, entity table, and game data.
/// </summary>
public sealed class ColonySave
{
    public uint BuildVersion { get; set; }

    public uint HeaderVersion { get; set; }

    public int Compression { get; set; }

    public byte[] HeaderJson { get; set; } = [];

    public required TemplateDirectory Templates { get; init; }

    public required WorldBody Body { get; init; }

    /// <summary>The body bytes exactly as decompressed, used to prove a rewrite.</summary>
    public byte[] OriginalBody { get; init; } = [];

    public JsonDocument HeaderDocument => JsonDocument.Parse(HeaderJson);

    public string? HeaderString(string name)
    {
        using JsonDocument document = HeaderDocument;
        return document.RootElement.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    public static ColonySave Load(string path)
    {
        return Load(File.ReadAllBytes(path));
    }

    public static ColonySave Load(byte[] file)
    {
        var reader = new KleiReader(file);
        uint build = reader.U32();
        int headerSize = reader.I32();
        uint headerVersion = reader.U32();
        int compression = headerVersion >= 1 ? reader.I32() : 0;
        byte[] json = reader.Bytes(headerSize);
        TemplateDirectory templates = TemplateDirectory.Read(reader);
        byte[] stored = reader.Bytes(reader.Remaining);
        byte[] bodyBytes = compression != 0 ? Inflate(stored) : stored;
        WorldBody body = ReadBody(new KleiReader(bodyBytes), templates);
        return new ColonySave
        {
            BuildVersion = build,
            HeaderVersion = headerVersion,
            Compression = compression,
            HeaderJson = json,
            Templates = templates,
            Body = body,
            OriginalBody = bodyBytes,
        };
    }

    public byte[] Write()
    {
        byte[] body = WriteBody();
        var writer = new KleiWriter();
        writer.U32(BuildVersion);
        writer.I32(HeaderJson.Length);
        writer.U32(HeaderVersion);
        if (HeaderVersion >= 1)
        {
            writer.I32(Compression);
        }

        writer.Bytes(HeaderJson);
        Templates.Write(writer);
        writer.Bytes(Compression != 0 ? Deflate(body) : body);
        return writer.ToArray();
    }

    private readonly Dictionary<KObj, List<StoredItem>> _storage = new();

    /// <summary>
    /// Parses a Storage tail into editable prefabs. Later saves write those prefabs back
    /// into the tail. A tail that is not the game's item list stays untouched.
    /// </summary>
    public bool TryBindStorage(KObj obj, out List<StoredItem> items)
    {
        if (_storage.TryGetValue(obj, out List<StoredItem>? bound))
        {
            items = bound;
            return true;
        }

        if (!StorageItems.TryRead(obj.Tail, Templates, out items!))
        {
            return false;
        }

        _storage[obj] = items;
        return true;
    }

    private readonly Dictionary<KObj, NavigatorTail> _navigators = new();

    private readonly Dictionary<KObj, ModifierTail> _modifiers = new();

    private readonly Dictionary<KObj, StateMachineTail> _machines = new();

    public bool TryBindNavigator(KObj obj, out NavigatorTail tail)
    {
        if (_navigators.TryGetValue(obj, out tail!))
        {
            return true;
        }

        if (obj.TypeName != "Navigator" || !ComponentTails.TryReadNavigator(obj.Tail, out tail!))
        {
            tail = null!;
            return false;
        }

        _navigators[obj] = tail;
        return true;
    }

    public bool TryBindModifiers(KObj obj, out ModifierTail tail)
    {
        if (_modifiers.TryGetValue(obj, out tail!))
        {
            return true;
        }

        if (!obj.TypeName.EndsWith("Modifiers", StringComparison.Ordinal) || !ComponentTails.TryReadModifiers(obj.Tail, Templates, out tail!))
        {
            tail = null!;
            return false;
        }

        _modifiers[obj] = tail;
        return true;
    }

    public bool TryBindStateMachines(KObj obj, out StateMachineTail tail)
    {
        if (_machines.TryGetValue(obj, out tail!))
        {
            return true;
        }

        if (obj.TypeName != "StateMachineController" || !ComponentTails.TryReadStateMachines(obj.Tail, Templates, out tail!))
        {
            tail = null!;
            return false;
        }

        _machines[obj] = tail;
        return true;
    }

    /// <summary>
    /// A deep copy of a prefab record. A new id takes the next <c>KPrefabID.InstanceID</c>.
    /// </summary>
    public GameObjectRecord CopyObject(GameObjectRecord source, bool newId = false)
    {
        var codec = new ValueCodec(Templates);
        var writer = new KleiWriter();
        WriteGameObject(writer, codec, source);
        GameObjectRecord copy = ReadGameObject(new KleiReader(writer.ToArray()), codec);
        if (newId)
        {
            AssignInstance(copy);
        }

        return copy;
    }

    private void AssignInstance(GameObjectRecord record)
    {
        if (Body.Settings.Find("nextUniqueID") is not KNumber next)
        {
            return;
        }

        foreach (ComponentRecord component in record.Components)
        {
            if (!component.TypeName.Contains("KPrefabID", StringComparison.Ordinal) || component.Body is not KObj obj || obj.Find("InstanceID") is not KNumber id)
            {
                continue;
            }

            int oldId = (int)id.Signed;
            int allocated = (int)next.Signed;
            next.Bits = unchecked((uint)(allocated + 1));
            id.Bits = unchecked((uint)allocated);
            ColonyStudio.RetargetObjectStateMachines(this, record, oldId, allocated);
            return;
        }
    }

    public byte[] WriteBody()
    {
        SyncSpawnableWithVisible();
        ColonyStudio.HealInvalidPersonalities(this);

        foreach ((KObj obj, List<StoredItem> items) in _storage)
        {
            obj.Tail = StorageItems.Write(items, Templates);
        }

        foreach ((KObj obj, NavigatorTail tail) in _navigators)
        {
            obj.Tail = ComponentTails.WriteNavigator(tail);
        }

        foreach ((KObj obj, ModifierTail tail) in _modifiers)
        {
            obj.Tail = ComponentTails.WriteModifiers(tail, Templates);
        }

        foreach ((KObj obj, StateMachineTail tail) in _machines)
        {
            obj.Tail = ComponentTails.WriteStateMachines(tail, Templates);
        }

        var codec = new ValueCodec(Templates);
        var writer = new KleiWriter();
        writer.String(Body.WorldToken);
        codec.WriteTypedObject(writer, Body.Root);
        codec.WriteTypedObject(writer, Body.Settings);
        if (!Body.SimInStream)
        {
            writer.I32(Body.Sim.Length);
            writer.Bytes(Body.Sim);
        }

        writer.Raw("KSAV");
        writer.I32(Body.EntityMajor);
        writer.I32(Body.EntityMinor);
        writer.I32(Body.Groups.Count);
        foreach (PrefabGroup group in Body.Groups)
        {
            writer.String(group.Name);
            writer.I32(group.Objects.Count);
            long at = writer.PlaceLength();
            long start = writer.Position;
            foreach (GameObjectRecord record in group.Objects)
            {
                WriteGameObject(writer, codec, record);
            }

            writer.PatchLength(at, start);
        }

        codec.WriteTypedObject(writer, Body.GameData);
        if (Body.Trailing.Length > 0)
        {
            writer.Bytes(Body.Trailing);
        }

        return writer.ToArray();
    }

    /// <summary>
    /// Enforces ONI's <c>WorldGenSpawner</c> visibility/spawnable invariant per asteroid:
    /// <list type="bullet">
    /// <item>On <b>discovered</b> asteroids, ensures any cell marked visible in <c>GridVisible</c> is also
    /// marked spawnable in <c>GridSpawnable</c> so buried geysers/plants/POIs spawn on load.</item>
    /// <item>On <b>undiscovered</b> asteroids, keeps <c>GridSpawnable</c> and <c>GridVisible</c> at <c>0</c>.
    /// Setting <c>GridSpawnable &gt; 0</c> on an undiscovered asteroid causes <c>WorldGenSpawner+Spawnable..ctor</c>
    /// to skip registering its <c>fogOfWarChangedLayer</c> listener and return early from <c>TrySpawn()</c>,
    /// permanently preventing all geysers, critters, plants, and POIs from spawning when the player later
    /// lands a rocket or teleports there.</item>
    /// </list>
    /// </summary>
    private void SyncSpawnableWithVisible()
    {
        if (Body.Root.Find("streamed") is not KMap streamed)
        {
            return;
        }

        byte[]? visible = null;
        byte[]? spawnable = null;
        foreach (KPair pair in streamed.Entries)
        {
            if (pair.Key is KText key && pair.Value is KPod pod)
            {
                if (key.Value == "GridVisible")
                {
                    visible = pod.Raw;
                }
                else if (key.Value == "GridSpawnable")
                {
                    spawnable = pod.Raw;
                }
            }
        }

        if (visible == null || spawnable == null || visible.Length != spawnable.Length)
        {
            return;
        }

        int worldWidth = ColonyWorlds.WorldWidth(this);
        List<ColonyWorld> worlds = ColonyWorlds.Read(this);
        if (worldWidth <= 0 || worlds.Count == 0)
        {
            // Base-game / single-world fallback when no WorldContainer asteroids exist
            for (int i = 0; i < visible.Length; i++)
            {
                if (visible[i] > 0 && spawnable[i] == 0)
                {
                    spawnable[i] = visible[i];
                }
            }

            return;
        }

        foreach (ColonyWorld world in worlds)
        {
            int ox = ColonyWorlds.WorldOriginX(world);
            int oy = ColonyWorlds.WorldOriginY(world);
            for (int ly = 0; ly < world.Height; ly++)
            {
                int rowOffset = (oy + ly) * worldWidth;
                for (int lx = 0; lx < world.Width; lx++)
                {
                    int idx = ox + lx + rowOffset;
                    if ((uint)idx >= (uint)visible.Length) continue;

                    if (world.Discovered)
                    {
                        if (visible[idx] > 0 && spawnable[idx] == 0)
                        {
                            spawnable[idx] = visible[idx];
                        }
                    }
                    else
                    {
                        // CRITICAL: Never leave GridSpawnable or GridVisible > 0 on undiscovered planets!
                        spawnable[idx] = 0;
                        visible[idx] = 0;
                    }
                }
            }
        }
    }

    public readonly record struct HeaderField(string Name, string Text, string Kind);

    public List<HeaderField> HeaderFields()
    {
        using JsonDocument document = JsonDocument.Parse(HeaderJson);
        var fields = new List<HeaderField>();
        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            string text = property.Value.ValueKind == JsonValueKind.String
                ? property.Value.GetString() ?? ""
                : property.Value.GetRawText();
            fields.Add(new HeaderField(property.Name, text, property.Value.ValueKind.ToString()));
        }

        return fields;
    }

    public void SetHeaderField(string name, string text)
    {
        using JsonDocument document = JsonDocument.Parse(HeaderJson);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            bool found = false;
            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                if (!property.NameEquals(name))
                {
                    property.WriteTo(writer);
                    continue;
                }

                found = true;
                WriteHeaderValue(writer, property.Name, property.Value.ValueKind, text);
            }

            if (!found)
            {
                throw new SaveFormatException($"The header has no '{name}' field.");
            }

            writer.WriteEndObject();
        }

        HeaderJson = stream.ToArray();
    }

    private static void WriteHeaderValue(Utf8JsonWriter writer, string name, JsonValueKind kind, string text)
    {
        switch (kind)
        {
            case JsonValueKind.String:
                writer.WriteString(name, text);
                return;
            case JsonValueKind.Number:
                if (long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long whole))
                {
                    writer.WriteNumber(name, whole);
                    return;
                }

                if (double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double real))
                {
                    writer.WriteNumber(name, real);
                    return;
                }

                throw new FormatException($"'{name}' is a number.");
            case JsonValueKind.True:
            case JsonValueKind.False:
                if (!bool.TryParse(text, out bool flag))
                {
                    throw new FormatException($"'{name}' is true or false.");
                }

                writer.WriteBoolean(name, flag);
                return;
            case JsonValueKind.Array:
            case JsonValueKind.Object:
                using (JsonDocument replacement = JsonDocument.Parse(text))
                {
                    writer.WritePropertyName(name);
                    replacement.RootElement.WriteTo(writer);
                }

                return;
            default:
                throw new FormatException($"'{name}' cannot be edited.");
        }
    }

    public void SetHeaderString(string name, string value)
    {
        using JsonDocument document = JsonDocument.Parse(HeaderJson);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            bool written = false;
            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                if (property.NameEquals(name))
                {
                    writer.WriteString(property.Name, value);
                    written = true;
                }
                else
                {
                    property.WriteTo(writer);
                }
            }

            if (!written)
            {
                writer.WriteString(name, value);
            }

            writer.WriteEndObject();
        }

        HeaderJson = stream.ToArray();
    }

    private static WorldBody ReadBody(KleiReader reader, TemplateDirectory templates)
    {
        var codec = new ValueCodec(templates);
        string? token = reader.String() ?? throw new SaveFormatException("The body does not start with a section name.");
        KObj root = codec.ReadTypedObject(reader);
        KObj settings = codec.ReadTypedObject(reader);
        bool simInStream = HasStreamKey(root, "Sim");
        byte[] sim = [];
        if (!simInStream)
        {
            int simLength = reader.I32();
            if (simLength < 0 || simLength > reader.Remaining)
            {
                throw new SaveFormatException($"Sim section length {simLength} at {reader.Position} is outside the body ({reader.Remaining} bytes left).");
            }

            sim = reader.Bytes(simLength);
        }

        byte[] magic = reader.Bytes(4);
        if (magic is not [0x4B, 0x53, 0x41, 0x56])
        {
            throw new SaveFormatException(
                $"Expected the entity table 'KSAV' at {reader.Position - 4}, found {Convert.ToHexString(magic)}.");
        }

        var body = new WorldBody
        {
            WorldToken = token,
            Root = root,
            Settings = settings,
            SimInStream = simInStream,
            Sim = sim,
            EntityMajor = reader.I32(),
            EntityMinor = reader.I32(),
            GameData = new KObj { TypeName = "" },
        };
        int groups = reader.I32();
        for (int i = 0; i < groups; i++)
        {
            string? name = reader.String() ?? throw new SaveFormatException($"Entity group {i} has a null prefab name.");
            int count = reader.I32();
            int length = reader.I32();
            int start = reader.Position;
            var group = new PrefabGroup { Name = name };
            for (int n = 0; n < count; n++)
            {
                group.Objects.Add(ReadGameObject(reader, codec));
            }

            if (reader.Position != start + length)
            {
                throw new SaveFormatException(
                    $"Prefab '{name}' used {reader.Position - start} of {length} bytes at {start}.");
            }

            body.Groups.Add(group);
        }

        KObj gameData = codec.ReadTypedObject(reader);
        body.GameData = gameData;
        if (reader.Remaining > 0)
        {
            body.Trailing = reader.Bytes(reader.Remaining);
        }

        return body;
    }

    internal static GameObjectRecord ReadGameObject(KleiReader reader, ValueCodec codec)
    {
        var record = new GameObjectRecord
        {
            X = reader.F32(),
            Y = reader.F32(),
            Z = reader.F32(),
            RotationX = reader.F32(),
            RotationY = reader.F32(),
            RotationZ = reader.F32(),
            RotationW = reader.F32(),
            ScaleX = reader.F32(),
            ScaleY = reader.F32(),
            ScaleZ = reader.F32(),
            Flag = reader.U8(),
        };
        int components = reader.I32();
        for (int i = 0; i < components; i++)
        {
            string? typeName = reader.String() ?? throw new SaveFormatException($"Component name is null at {reader.Position}.");
            int length = reader.I32();
            int start = reader.Position;
            KValue payload = ReadComponent(reader, codec, typeName, length);
            if (reader.Position != start + length)
            {
                throw new SaveFormatException(
                    $"Component '{typeName}' used {reader.Position - start} of {length} bytes at {start}.");
            }

            record.Components.Add(new ComponentRecord { TypeName = typeName, Body = payload });
        }

        return record;
    }

    private static KValue ReadComponent(KleiReader reader, ValueCodec codec, string typeName, int length)
    {
        if (!codec.Owns(typeName))
        {
            return new KBlob { TypeName = typeName, Data = reader.Bytes(length) };
        }

        return codec.ReadObjectBody(reader, typeName, length);
    }

    internal static void WriteGameObject(KleiWriter writer, ValueCodec codec, GameObjectRecord record)
    {
        writer.F32(record.X);
        writer.F32(record.Y);
        writer.F32(record.Z);
        writer.F32(record.RotationX);
        writer.F32(record.RotationY);
        writer.F32(record.RotationZ);
        writer.F32(record.RotationW);
        writer.F32(record.ScaleX);
        writer.F32(record.ScaleY);
        writer.F32(record.ScaleZ);
        writer.U8(record.Flag);
        writer.I32(record.Components.Count);
        foreach (ComponentRecord component in record.Components)
        {
            writer.String(component.TypeName);
            long at = writer.PlaceLength();
            long start = writer.Position;
            switch (component.Body)
            {
                case KObj obj:
                    codec.WriteObjectBody(writer, obj);
                    break;
                case KBlob blob:
                    writer.Bytes(blob.Data);
                    break;
                default:
                    throw new SaveFormatException($"Component '{component.TypeName}' has no payload to write.");
            }

            writer.PatchLength(at, start);
        }
    }

    private static bool HasStreamKey(KObj root, string key)
    {
        if (root.Find("streamed") is not KMap map)
        {
            return false;
        }

        return map.Entries.Any(entry => entry.Key is KText text && text.Value == key);
    }

    private static byte[] Inflate(byte[] data)
    {
        using var input = new MemoryStream(data);
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        zlib.CopyTo(output);
        return output.ToArray();
    }

    private static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(data);
        }

        return output.ToArray();
    }
}

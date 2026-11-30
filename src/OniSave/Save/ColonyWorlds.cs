using OniSave.Format;

namespace OniSave.Save;

public sealed class ColonyWorld
{
    public required string Name { get; init; }

    public required string Kind { get; init; }

    public int Id { get; init; }

    public int SimX { get; init; }

    public int SimY { get; init; }

    public int Width { get; init; }

    public int Height { get; init; }

    public bool Start { get; init; }

    public bool Discovered { get; init; }
}

public sealed class PlacedObject
{
    public required string Prefab { get; init; }

    public int SimX { get; init; }

    public int SimY { get; init; }
}

public static class ColonyWorlds
{
    public const int SimBorder = 1;

    public static List<ColonyWorld> Read(ColonySave save)
    {
        var worlds = new List<ColonyWorld>();
        foreach (PrefabGroup group in save.Body.Groups)
        {
            if (group.Name != "Asteroid")
            {
                continue;
            }

            foreach (GameObjectRecord obj in group.Objects)
            {
                if (Component(obj, "WorldContainer") is not KObj container)
                {
                    continue;
                }

                KObj? grid = Component(obj, "AsteroidGridEntity");
                string name = Text(grid?.Find("m_name"));
                if (name.Length == 0)
                {
                    name = Text(container.Find("worldName"));
                }

                if (Bool(container.Find("isModuleInterior")))
                {
                    continue;
                }

                (int originX, int originY) = Pair(container.Find("worldOffset"));
                (int width, int height) = Pair(container.Find("worldSize"));
                worlds.Add(new ColonyWorld
                {
                    Name = name,
                    Kind = Text(container.Find("worldName")),
                    Id = Number(container.Find("id")),
                    SimX = originX + SimBorder,
                    SimY = originY + SimBorder,
                    Width = width,
                    Height = height,
                    Start = Bool(container.Find("isStartWorld")),
                    Discovered = Bool(container.Find("isDiscovered")),
                });
            }
        }

        worlds.Sort((left, right) => left.Id.CompareTo(right.Id));
        return worlds;
    }

    public static List<PlacedObject> Placed(ColonySave save)
    {
        var placed = new List<PlacedObject>();
        foreach (PrefabGroup group in save.Body.Groups)
        {
            if (group.Name == "Asteroid")
            {
                continue;
            }

            foreach (GameObjectRecord obj in group.Objects)
            {
                if (obj.X < 0 || obj.Y < 0)
                {
                    continue;
                }

                placed.Add(new PlacedObject
                {
                    Prefab = group.Name,
                    SimX = (int)Math.Floor(obj.X) + SimBorder,
                    SimY = (int)Math.Floor(obj.Y) + SimBorder,
                });
            }
        }

        return placed;
    }

    public static int WorldWidth(ColonySave save)
    {
        return save.Body.Root.Find("WidthInCells") is KNumber number ? (int)number.Signed : 0;
    }

    public static byte[]? Visibility(ColonySave save)
    {
        return Streamed(save, "GridVisible")?.Raw;
    }

    public static int WorldOriginX(ColonyWorld world)
    {
        return world.SimX - SimBorder;
    }

    public static int WorldOriginY(ColonyWorld world)
    {
        return world.SimY - SimBorder;
    }

    public static int WorldIndex(ColonySave save, ColonyWorld world, int localX, int localY)
    {
        int width = WorldWidth(save);
        int x = WorldOriginX(world) + localX;
        int y = WorldOriginY(world) + localY;
        return x + (y * width);
    }

    public static KPod? Streamed(ColonySave save, string name)
    {
        if (save.Body.Root.Find("streamed") is not KMap map)
        {
            return null;
        }

        foreach ((KValue key, KValue value) in map.Entries)
        {
            if (key is KText text && text.Value == name && value is KPod pod)
            {
                return pod;
            }
        }

        return null;
    }

    public static bool TryStreamByte(ColonySave save, string name, int index, out byte value)
    {
        value = 0;
        KPod? pod = Streamed(save, name);
        if (pod == null || (uint)index >= (uint)pod.Raw.Length)
        {
            return false;
        }

        value = pod.Raw[index];
        return true;
    }

    public static void SetStreamByte(ColonySave save, string name, int index, byte value)
    {
        KPod pod = Streamed(save, name) ?? throw new InvalidOperationException($"The save has no {name} grid.");
        if ((uint)index >= (uint)pod.Raw.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        pod.Raw[index] = value;
    }

    public static bool TryStreamSingle(ColonySave save, string name, int index, out float value)
    {
        value = 0f;
        KPod? pod = Streamed(save, name);
        int at = index * 4;
        if (pod == null || at < 0 || at + 4 > pod.Raw.Length)
        {
            return false;
        }

        value = System.Buffers.Binary.BinaryPrimitives.ReadSingleLittleEndian(pod.Raw.AsSpan(at));
        return true;
    }

    public static void SetStreamSingle(ColonySave save, string name, int index, float value)
    {
        KPod pod = Streamed(save, name) ?? throw new InvalidOperationException($"The save has no {name} grid.");
        int at = index * 4;
        if (at < 0 || at + 4 > pod.Raw.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(pod.Raw.AsSpan(at), value);
    }

    private static KObj? Component(GameObjectRecord obj, string typeName)
    {
        return obj.Components.FirstOrDefault(component => component.TypeName == typeName)?.Body as KObj;
    }

    private static string Text(KValue? value)
    {
        return value is KText text ? text.Value ?? "" : "";
    }

    private static int Number(KValue? value)
    {
        return value is KNumber number ? (int)number.Signed : 0;
    }

    private static bool Bool(KValue? value)
    {
        return value is KBool flag && flag.Value;
    }

    private static (int X, int Y) Pair(KValue? value)
    {
        if (value is not KVec vec || vec.Components.Length < 2)
        {
            return (0, 0);
        }

        return ((int)vec.Components[0], (int)vec.Components[1]);
    }
}

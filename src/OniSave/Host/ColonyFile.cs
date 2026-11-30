using OniSave.Sim;

namespace OniSave.Host;

/// <summary>
/// One colony file. The header and world object come from the installed game.
/// The sim image is the native blob those bytes wrap, and saving writes it back
/// with the game's own compressor.
/// </summary>
public sealed class ColonyFile
{
    private readonly GameAssemblies _game;
    private readonly byte[] _prefix;
    private readonly byte[] _body;
    private readonly bool _compressed;
    private readonly int _simAt;

    private ColonyFile(GameAssemblies game, string sourcePath, GameRead read, SimGrid grid)
    {
        _game = game;
        SourcePath = sourcePath;
        _prefix = read.Prefix;
        _body = read.Body;
        _compressed = (bool)read.Header.GetType().GetProperty("IsCompressed")!.GetValue(read.Header)!;
        _simAt = read.SimAt;
        Grid = grid;
        object info = read.GameInfo;
        BaseName = Text(info, "baseName");
        Cycles = Int(info, "numberOfCycles");
        Duplicants = Int(info, "numberOfDuplicants");
        SaveVersion = Int(info, "saveMajorVersion") + "." + Int(info, "saveMinorVersion");
        WorldWidth = Int(read.Root, "WidthInCells");
        WorldHeight = Int(read.Root, "HeightInCells");
    }

    public string SourcePath { get; }

    public string BaseName { get; }

    public int Cycles { get; }

    public int Duplicants { get; }

    public string SaveVersion { get; }

    public int WorldWidth { get; }

    public int WorldHeight { get; }

    public SimGrid Grid { get; }

    public static ColonyFile Open(GameAssemblies game, string path)
    {
        GameRead read = game.ReadSave(path);
        if (read.SimAt < 0)
        {
            throw new InvalidOperationException("The save has no SIMSAVE image.");
        }

        byte[] image = read.Body.AsSpan(read.SimAt, read.SimLength).ToArray();
        if (!SimGrid.TryRead(image, out SimGrid? grid) || grid == null)
        {
            throw new InvalidOperationException("The sim image is not version 14.");
        }

        return new ColonyFile(game, path, read, grid);
    }

    public void Write(string destination)
    {
        Grid.Bytes.CopyTo(_body, _simAt);
        _game.WriteBody(destination, _prefix, _body, _compressed);
    }

    private static string Text(object source, string name)
    {
        return source.GetType().GetField(name)?.GetValue(source)?.ToString() ?? "";
    }

    private static int Int(object source, string name)
    {
        object? value = source.GetType().GetField(name)?.GetValue(source);
        return value is int number ? number : 0;
    }
}

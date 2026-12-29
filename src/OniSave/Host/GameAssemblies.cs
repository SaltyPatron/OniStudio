using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace OniSave.Host;

/// <summary>
/// Loads the Oxygen Not Included install the player already has and exposes Klei's assemblies.
/// Nothing from the game is copied into this project. A different install is a different set of types.
/// </summary>
public sealed class GameAssemblies
{
    private static readonly HashSet<string> HostRuntime = new(StringComparer.Ordinal)
    {
        "mscorlib",
        "netstandard",
        "System",
        "System.Core",
        "System.Runtime",
        "System.Private.CoreLib",
    };

    private readonly OniLoadContext _context;

    public string InstallDirectory { get; }

    public string ManagedDirectory { get; }

    public Assembly Game { get; }

    public Assembly Serialization { get; }

    private GameAssemblies(string installDirectory, string managedDirectory, Assembly game, Assembly serialization, OniLoadContext context)
    {
        InstallDirectory = installDirectory;
        ManagedDirectory = managedDirectory;
        Game = game;
        Serialization = serialization;
        _context = context;
    }

    public static string? FindInstall()
    {
        var candidates = new List<string>();

        string? env = Environment.GetEnvironmentVariable("ONI_INSTALL");
        if (!string.IsNullOrWhiteSpace(env))
        {
            candidates.Add(env.Trim());
        }

        string savedConfig = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OniStudio",
            "install.txt");
        if (File.Exists(savedConfig))
        {
            string saved = File.ReadAllText(savedConfig).Trim();
            if (saved.Length > 0)
            {
                candidates.Add(saved);
            }
        }

        candidates.Add(@"D:\SteamLibrary\steamapps\common\OxygenNotIncluded");
        candidates.Add(@"C:\Program Files (x86)\Steam\steamapps\common\OxygenNotIncluded");
        candidates.Add(@"C:\Program Files\Steam\steamapps\common\OxygenNotIncluded");
        candidates.Add(@"C:\Program Files\Epic Games\OxygenNotIncluded");

        foreach (string steamRoot in FindSteamRoots())
        {
            candidates.Add(Path.Combine(steamRoot, "steamapps", "common", "OxygenNotIncluded"));
            string vdf = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
            {
                try
                {
                    foreach (string line in File.ReadLines(vdf))
                    {
                        int idx = line.IndexOf("\"path\"", StringComparison.OrdinalIgnoreCase);
                        if (idx < 0)
                        {
                            continue;
                        }

                        int firstQuote = line.IndexOf('"', idx + 6);
                        int lastQuote = line.LastIndexOf('"');
                        if (firstQuote >= 0 && lastQuote > firstQuote)
                        {
                            string libPath = line[(firstQuote + 1)..lastQuote].Replace(@"\\", @"\");
                            candidates.Add(Path.Combine(libPath, "steamapps", "common", "OxygenNotIncluded"));
                        }
                    }
                }
                catch (Exception)
                {
                }
            }
        }

        try
        {
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady || drive.DriveType != DriveType.Fixed)
                {
                    continue;
                }

                string root = drive.RootDirectory.FullName;
                candidates.Add(Path.Combine(root, "SteamLibrary", "steamapps", "common", "OxygenNotIncluded"));
                candidates.Add(Path.Combine(root, "Steam", "steamapps", "common", "OxygenNotIncluded"));
                candidates.Add(Path.Combine(root, "Games", "Steam", "steamapps", "common", "OxygenNotIncluded"));
                candidates.Add(Path.Combine(root, "Epic Games", "OxygenNotIncluded"));
            }
        }
        catch (Exception)
        {
        }

        return candidates.FirstOrDefault(path => File.Exists(Path.Combine(path, "OxygenNotIncluded.exe")));
    }

    internal static IEnumerable<string> FindSteamRoots()
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"C:\Program Files (x86)\Steam",
            @"C:\Program Files\Steam",
        };
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using Microsoft.Win32.RegistryKey? hkcu = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                if (hkcu?.GetValue("SteamPath") is string p1 && !string.IsNullOrWhiteSpace(p1))
                {
                    roots.Add(p1.Replace('/', '\\'));
                }

                using Microsoft.Win32.RegistryKey? hklm = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam");
                if (hklm?.GetValue("InstallPath") is string p2 && !string.IsNullOrWhiteSpace(p2))
                {
                    roots.Add(p2.Replace('/', '\\'));
                }
            }
            catch (Exception)
            {
            }
        }

        return roots;
    }

    private static readonly Dictionary<string, GameAssemblies> LoadedByInstall = new(StringComparer.OrdinalIgnoreCase);

    public static GameAssemblies Load(string? installDirectory = null)
    {
        string install = installDirectory ?? FindInstall()
            ?? throw new InvalidOperationException("Oxygen Not Included is not installed in a known Steam library.");
        lock (LoadedByInstall)
        {
            if (LoadedByInstall.TryGetValue(install, out GameAssemblies? cached))
            {
                return cached;
            }

            string managed = Path.Combine(install, "OxygenNotIncluded_Data", "Managed");
            if (!File.Exists(Path.Combine(managed, "Assembly-CSharp.dll")))
            {
                throw new InvalidOperationException($"No managed assemblies at {managed}.");
            }

            PrepareNativeSearch(install);
            var context = new OniLoadContext(managed);
            Assembly game = context.LoadFromAssemblyPath(Path.Combine(managed, "Assembly-CSharp.dll"));
            Assembly serialization = context.LoadFromAssemblyPath(Path.Combine(managed, "Assembly-CSharp-firstpass.dll"));
            var loaded = new GameAssemblies(install, managed, game, serialization, context);
            LoadedByInstall[install] = loaded;
            return loaded;
        }
    }

    public Type Require(string name)
    {
        return Game.GetType(name) ?? Serialization.GetType(name)
            ?? throw new InvalidOperationException($"The installed game has no type '{name}'.");
    }

    public object Call(Type type, string method, params object?[] args)
    {
        MethodInfo found = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .FirstOrDefault(candidate => candidate.Name == method && candidate.GetParameters().Length == args.Length)
            ?? throw new InvalidOperationException($"{type.FullName} has no {method} with {args.Length} arguments.");
        return found.Invoke(null, args)!;
    }

    /// <summary>
    /// Reads one save through the installed game's header parser, template directory, and deserializer.
    /// Stops before <c>SaveLoader.Load</c>, which needs the live scene and SimDLL.
    /// </summary>
    public object RuntimeSyncRoot { get; } = new();

    public GameRead ReadSave(string path)
    {
        lock (RuntimeSyncRoot)
        {
            return ReadSaveUnlocked(path);
        }
    }

    private GameRead ReadSaveUnlocked(string path)
    {
        Type manager = Require("KSerialization.Manager");
        Call(manager, "Initialize");
        Call(manager, "Clear");

        byte[] file = File.ReadAllBytes(path);
        object reader = CreateReader(file);
        Type saveGame = Require("SaveGame");
        object?[] headerArgs = [reader, null, path];
        object gameInfo = Call(saveGame, "GetHeader", headerArgs);
        object header = headerArgs[1] ?? throw new InvalidOperationException("GetHeader returned no header.");
        Call(manager, "DeserializeDirectory", reader);

        int position = (int)reader.GetType().GetProperty("Position")!.GetValue(reader)!;
        byte[] prefix = file[..position];
        byte[] stored = file[position..];
        bool compressed = (bool)header.GetType().GetProperty("IsCompressed")!.GetValue(header)!;
        byte[] body = compressed ? (byte[])Call(Require("SaveLoader"), "DecompressContents", stored) : stored;
        object bodyReader = CreateReader(body);
        string? section = (string?)bodyReader.GetType().GetMethod("ReadKleiString")!.Invoke(bodyReader, null);
        object root = Activator.CreateInstance(Require("Klei.SaveFileRoot"))!;
        bool deserialized = (bool)Call(Require("KSerialization.Deserializer"), "Deserialize", root, bodyReader);
        if (!deserialized)
        {
            throw new InvalidOperationException("Klei's deserializer rejected the world object.");
        }

        if (!TryFindSim(body, out int simAt, out int simLength))
        {
            simAt = -1;
            simLength = 0;
        }

        return new GameRead(gameInfo, header, section ?? "", root, prefix, body, simAt, simLength);
    }

    public void WriteBody(string destination, byte[] prefix, byte[] body, bool compressed)
    {
        byte[] stored = body;
        if (compressed)
        {
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                Call(Require("SaveLoader"), "CompressContents", writer, body, body.Length);
            }

            stored = stream.ToArray();
        }

        using var file = File.Create(destination);
        file.Write(prefix);
        file.Write(stored);
    }

    private static bool TryFindSim(byte[] body, out int simAt, out int simLength)
    {
        ReadOnlySpan<byte> magic = "SIMSAVE\0"u8;
        int at = body.AsSpan().IndexOf(magic);
        simAt = at;
        simLength = 0;
        if (at < 4)
        {
            return false;
        }

        int length = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(at - 4));
        if (length < 28 || at + length > body.Length)
        {
            return false;
        }

        simLength = length;
        return true;
    }

    private object CreateReader(byte[] bytes)
    {
        return Activator.CreateInstance(Require("FastReader"), bytes)!;
    }

    private static void PrepareNativeSearch(string install)
    {
        string plugins = Path.Combine(install, "OxygenNotIncluded_Data", "Plugins", "x86_64");
        string path = Environment.GetEnvironmentVariable("PATH") ?? "";
        Environment.SetEnvironmentVariable("PATH", install + Path.PathSeparator + plugins + Path.PathSeparator + path);
        SetDllDirectory(install);
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetDllDirectory(string path);

    private sealed class OniLoadContext : AssemblyLoadContext
    {
        private readonly string _managed;

        public OniLoadContext(string managed)
            : base("OxygenNotIncluded", isCollectible: false)
        {
            _managed = managed;
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            string name = assemblyName.Name ?? "";
            if (HostRuntime.Contains(name))
            {
                return null;
            }

            string path = Path.Combine(_managed, name + ".dll");
            if (File.Exists(path))
            {
                return LoadFromAssemblyPath(path);
            }

            if (name.StartsWith("System", StringComparison.Ordinal) || name.StartsWith("Microsoft", StringComparison.Ordinal))
            {
                try
                {
                    return Default.LoadFromAssemblyName(assemblyName);
                }
                catch (Exception)
                {
                    return null;
                }
            }

            return null;
        }

        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
        {
            string plugins = Path.GetFullPath(Path.Combine(_managed, "..", "Plugins", "x86_64"));
            string install = Path.GetFullPath(Path.Combine(_managed, "..", ".."));
            foreach (string directory in new[] { plugins, install, _managed })
            {
                string path = Path.Combine(directory, unmanagedDllName);
                if (!path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    path += ".dll";
                }

                if (File.Exists(path))
                {
                    return LoadUnmanagedDllFromPath(path);
                }
            }

            return IntPtr.Zero;
        }
    }
}

public sealed record GameRead(
    object GameInfo,
    object Header,
    string Section,
    object Root,
    byte[] Prefix,
    byte[] Body,
    int SimAt,
    int SimLength);

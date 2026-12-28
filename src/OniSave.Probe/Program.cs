using System.Reflection;
using System.Runtime.InteropServices;
using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;
using OniSave.Studio;

if (args is ["--grant-compatible", string inputPath, string outputPath, .. var unknown])
{
    SkillRepair.Run(inputPath, outputPath, unknown);
    return;
}
if (args is ["--grant-compatible", ..])
    throw new ArgumentException("Usage: --grant-compatible input.sav new-output.sav [unknown-skill-to-remove ...]");

if (args is ["--inventory", ..])
{
    if (args.Length is < 2 or > 3)
        throw new ArgumentException("Usage: --inventory output.json [OniStudioLive.dll]");
    string install = GameAssemblies.FindInstall() ?? throw new InvalidOperationException("Set ONI_INSTALL to the game root.");
    var index = GameSystemInventory.Read(Path.Combine(install, "OxygenNotIncluded_Data", "Managed"), args.ElementAtOrDefault(2));
    using var file = new FileStream(args[1], FileMode.CreateNew, FileAccess.Write);
    System.Text.Json.JsonSerializer.Serialize(file, index, System.Text.Json.JsonSerializerOptions.Web);
    Console.WriteLine($"{index.Types.Length} types, {index.GameHashes.Count} game hashes, {index.Types.Sum(t => t.Events.Length)} declared events");
    foreach (var group in index.Types.Where(t => !t.Abstract).SelectMany(t => t.Categories).GroupBy(x => x).OrderBy(g => g.Key, StringComparer.Ordinal))
        Console.WriteLine($"{group.Key} {group.Count()}");
    return;
}

string DefaultSave() => ColonyFiles.Discover().FirstOrDefault()?.Path
    ?? throw new FileNotFoundException("No local ONI saves found. Specify a .sav path.");

if (args is ["--uses", .. var memberQueries] && memberQueries.Length != 0)
{
    MemberUses.Run(memberQueries);
    return;
}

if (args is ["--templates"] or ["--templates", _])
{
    var directory = ColonySave.Load(args.Length > 1 ? args[1] : DefaultSave()).Templates;
    var inventory = TemplateLibrary.Inspect(directory);
    Console.WriteLine($"Saved {directory.Templates.Count}, referenced but absent {inventory.Count(t => t.Saved == null)}");
    foreach (var entry in inventory.Where(t => t.Saved == null))
    {
        string fields;
        try { fields = string.Join(", ", TemplateLibrary.ReadInstalled(entry.Name).Members.Select(m => m.Name)); }
        catch (Exception ex) { fields = ex.GetBaseException().Message; }
        Console.WriteLine($"{entry.Name} [{fields}] from {string.Join(", ", entry.UsedBy)}");
    }
    return;
}

if (args is ["--verify-super"])
{
    Environment.ExitCode = SuperVerifier.Run();
    return;
}

if (args is ["--probe-health"])
{
    HealthStateProbe.Run();
    return;
}

if (args is ["--verify-local"])
{
    Environment.ExitCode = RoundTripVerifier.Run();
    return;
}

if (args.Contains("--studio-test"))
{
    GameCatalog catalog = GameCatalog.Load();
    ElementCatalog elements = ElementCatalog.Load();
    string testPath = DefaultSave();
    Console.WriteLine($"Loading {testPath}...");
    ColonySave testSave = ColonySave.Load(testPath);

    IReadOnlyList<GameObjectRecord> dupes = ColonyStudio.GetDuplicants(testSave);
    Console.WriteLine($"Found {dupes.Count} duplicants.");
    foreach (GameObjectRecord dupe in dupes)
    {
        ColonyStudio.MakeSuperDuplicant(testSave, dupe, catalog, 1000);
        ColonyStudio.SpawnToPockets(testSave, elements, dupe, "Steel", 2500f, 293.15f);
        ColonyStudio.SpawnToPockets(testSave, elements, dupe, "Diamond", 1000f, 293.15f);
    }

    bool spawnedWorld = ColonyStudio.SpawnToWorld(testSave, elements, "SuperCoolant", 5000f, 250f, 120f, 150f);
    int unlockedTechs = ColonyStudio.UnlockAllResearch(testSave, catalog);
    bool podReady = ColonyStudio.ReadyPrintingPod(testSave);
    int revealedCells = ColonyStudio.RevealMap(testSave, 255);
    ColonyStudio.SetSandboxEnabled(testSave, true);
    int cooledBuildings = ColonyStudio.CoolAndRepairAllBuildings(testSave);
    int chargedBatteries = ColonyStudio.ChargeAllBatteries(testSave);
    int tamedCritters = ColonyStudio.TameAndCareAllCritters(testSave);
    (int debrisGroups, int debrisRemoved) = ColonyStudio.ConsolidateWorldDebris(testSave);
    var gameSettings = ColonyStudio.GetCustomGameSettings(testSave);
    Console.WriteLine($"Base maintenance: cooled={cooledBuildings} batteries={chargedBatteries} critters={tamedCritters} debrisConsolidated=({debrisGroups} stacks, -{debrisRemoved} objs) settings={gameSettings.Count}");

    List<GeyserRecord> geysers = ColonyStudio.GetGeysers(testSave, catalog);
    Console.WriteLine($"Found {geysers.Count} geysers before spawn.");
    foreach (GeyserRecord g in geysers)
    {
        ColonyStudio.ApplyGeyserEdit(testSave, g, catalog, g.TypeId, uncovered: true, rateRoll: 1f, iterPctRoll: 1f, yearPctRoll: 1f);
    }

    bool spawnedGeyser = ColonyStudio.SpawnGeyser(testSave, catalog, "molten_gold", 130, 150);

    List<ColonyWorld> worlds = ColonyWorlds.Read(testSave);
    if (worlds.Count > 0 && SimGrid.TryRead(testSave.Body.Sim, out SimGrid? testGrid) && testGrid != null)
    {
        ColonyWorld w = worlds[0];
        CellEdit.ClearGerms(testGrid, w);
        CellEdit.ClearRadiation(testGrid, w);
        int painted = CellEdit.PaintRadius(testGrid, w, w.Width / 2, w.Height / 2, 2, circle: true, new CellBrush(ElementNames.Sdbm("GoldAmalgam"), 293.15f, 800f, 0f));
        if (testGrid.HasBackwall)
        {
            int idx = testGrid.Index(w.SimX + w.Width / 2, w.SimY + w.Height / 2);
            testGrid.SetBackwall(idx, ElementNames.Sdbm("Granite"), 100f, 293.15f);
        }

        Console.WriteLine($"SimGrid edited: painted={painted}, hasBackwall={testGrid.HasBackwall}");
    }

    byte[] written = testSave.Write();
    ColonySave reloaded = ColonySave.Load(written);
    IReadOnlyList<GameObjectRecord> rDupes = ColonyStudio.GetDuplicants(reloaded);
    GameObjectRecord d0 = rDupes[0];
    var attrs = ColonyStudio.GetAttributeLevels(d0, catalog);
    var skills = ColonyStudio.GetMasteredSkills(d0);
    var interests = ColonyStudio.GetInterests(d0, catalog);
    var pockets = ColonyStudio.GetPocketItems(reloaded, d0);
    var rGeysers = ColonyStudio.GetGeysers(reloaded, catalog);

    Console.WriteLine($"Reloaded verification:");
    Console.WriteLine($"  Duplicant 0 ({ColonyStudio.GetDuplicantName(d0)}): minAttr={attrs.Min(a => a.Level)} maxAttr={attrs.Max(a => a.Level)} skills={skills.Count}/{catalog.Skills.Count} interests={interests.Count}/{catalog.SkillGroups.Count} pockets={pockets.Count}");
    Console.WriteLine($"  World Spawn={spawnedWorld} TechsUnlocked={unlockedTechs} PodReady={podReady} RevealedCells={revealedCells} Sandbox={ColonyStudio.GetSandboxEnabled(reloaded)} Geysers={rGeysers.Count} (spawnedGeyser={spawnedGeyser})");

    string tempPath = Path.Combine(Path.GetTempPath(), "OniStudio_Probe_Verify.sav");
    File.WriteAllBytes(tempPath, written);
    try
    {
        var report = GameAssemblies.Load().ReadSave(tempPath);
        Console.WriteLine($"  GameAssemblies.ReadSave OK: {report}");
    }
    finally
    {
        File.Delete(tempPath);
    }

    return;
}

if (args.Contains("--catalog"))
{
    GameCatalog catalog = GameCatalog.Load();
    void Show(string title, IReadOnlyList<string> values)
    {
        Console.WriteLine($"{title} {values.Count}: {string.Join(", ", values)}");
    }

    Show("amounts", catalog.Amounts);
    Show("sicknesses", catalog.Sicknesses);
    Show("diseases", catalog.Diseases);
    Show("skills", catalog.Skills);
    Show("groups", catalog.SkillGroups);
    Show("personalities", catalog.Personalities);
    Show("chores", catalog.ChoreGroups);
    Show("hats", catalog.Hats);
    Show("roles", catalog.Roles);
    Show("goodTraits", catalog.GoodTraits);
    Show("badTraits", catalog.BadTraits);
    Show("joyTraits", catalog.JoyTraits);
    Show("stressTraits", catalog.StressTraits);
    Show("geneTraits", catalog.GeneTraits);
    Show("attributes", catalog.Attributes);
    Show("geysers", catalog.Geysers);
    Show("techs", catalog.Techs);
    Console.WriteLine($"traits {catalog.Traits.Count} effects {catalog.Effects.Count} labels {catalog.Labels.Count} tags {catalog.Tags.Count} machines {catalog.Machines.Count}");
    ElementCatalog elements = ElementCatalog.Load();
    foreach (string elName in new[] { "Water", "Granite", "Oxygen", "Vacuum", "Magma" })
    {
        if (elements.TryGet(elName, out ElementMember m))
        {
            Console.WriteLine($"element {m.Name} ({catalog.LabelOf(m.Name)}): state={m.Kind} defaultMass={m.DefaultMass}kg defaultTemp={m.DefaultTemperature}K ({m.DefaultTemperature - 273.15f:0.#}°C) maxMass={m.MaxMass}kg");
        }
    }
    foreach (GameCatalog.MachineInfo machine in catalog.Machines.Where(item => item.Label is "DeathMonitor" or "StressMonitor" or "DecorMonitor"))
    {
        Console.WriteLine($"{machine.TypeName} {string.Join(" ", machine.States)}");
    }

    string[] expected =
    [
        "Stamina", "Calories", "Breath", "Stress", "HitPoints", "ImmuneLevel", "Bladder",
        "FoodPoisoning", "SlimeLung", "PollenGerms", "ZombieSpores", "RadiationSickness",
    ];
    foreach (string id in expected)
    {
        if (!catalog.Amounts.Contains(id))
        {
            Console.WriteLine("MISSING amount " + id);
        }
    }

    string[] expectedSickness = ["FoodSickness", "SlimeSickness", "ZombieSickness", "Allergies", "RadiationSickness", "SunburnSickness"];
    foreach (string id in expectedSickness)
    {
        if (!catalog.Sicknesses.Contains(id))
        {
            Console.WriteLine("MISSING sickness " + id);
        }
    }

    if (!catalog.Skills.Contains("Mining1") || !catalog.Skills.Contains("Cooking1"))
    {
        Console.WriteLine("MISSING skill");
    }

    if (!catalog.Personalities.Contains("REN") || !catalog.ChoreGroups.Contains("Art") || !catalog.Hats.Contains("hat_role_mining1") || !catalog.Roles.Contains("NoRole"))
    {
        Console.WriteLine("MISSING duplicant catalog");
    }

    if (args.Contains("--catalog"))
    {
        return;
    }

    string savePath = args.FirstOrDefault(arg => !arg.StartsWith("--")) ?? DefaultSave();
    ColonySave colony = ColonySave.Load(savePath);
    var enumNames = new HashSet<string>(StringComparer.Ordinal);
    var interesting = new List<string>();
    void Walk(KValue value, string path)
    {
        switch (value)
        {
            case KEnum named:
                enumNames.Add(named.TypeName);
                break;
            case KObj obj:
                foreach (KMember member in obj.Members)
                {
                    if (member.Name.Contains("Skill", StringComparison.OrdinalIgnoreCase)
                        || member.Name.Contains("Hash", StringComparison.OrdinalIgnoreCase)
                        || obj.TypeName.Contains("HashedString", StringComparison.Ordinal)
                        || obj.TypeName == "Tag")
                    {
                        interesting.Add($"{path}.{member.Name} {obj.TypeName} {member.Value.Summarize()}");
                    }

                    Walk(member.Value, path + "." + member.Name);
                }

                break;
            case KSequence sequence:
                foreach (KValue item in sequence.Items.Take(2))
                {
                    Walk(item, path + "[]");
                }

                break;
            case KMap map:
                foreach (KPair pair in map.Entries.Take(2))
                {
                    Walk(pair.Key, path + ".key");
                    Walk(pair.Value, path + ".value");
                }

                break;
            case KPair pair:
                Walk(pair.Key, path + ".key");
                Walk(pair.Value, path + ".value");
                break;
        }
    }

    foreach (ObjectTemplate template in colony.Templates.Templates)
    {
        foreach (TemplateMember member in template.Members)
        {
            if (member.Name.Contains("Skill", StringComparison.OrdinalIgnoreCase) || member.Type.Kind == SerializationKind.Enumeration)
            {
                interesting.Add($"template {template.Name}.{member.Name} {member.Type.Describe()}");
            }
        }
    }

    Walk(colony.Body.Root, "root");
    Walk(colony.Body.Settings, "settings");
    Walk(colony.Body.GameData, "game");
    foreach (PrefabGroup group in colony.Body.Groups.Where(group => group.Name is "Minion" or "WoodDeer" or "Headquarters"))
    {
        foreach (GameObjectRecord obj in group.Objects.Take(1))
        {
            foreach (ComponentRecord component in obj.Components)
            {
                Walk(component.Body, group.Name + "/" + component.TypeName);
                if (component.TypeName == "StateMachineController" && component.Body is KObj controller && colony.TryBindStateMachines(controller, out StateMachineTail machines))
                {
                    foreach (StateMachineEntry entry in machines.Entries.Take(4))
                    {
                        Console.WriteLine($"saved machine {entry.TypeName} state {entry.State}");
                    }
                }
            }
        }
    }

    Console.WriteLine("enum types " + enumNames.Count);
    foreach (string name in enumNames.OrderBy(name => name, StringComparer.Ordinal).Take(40))
    {
        bool known = catalog.TryGetEnum(name, out IReadOnlyList<GameCatalog.EnumMember> members);
        string sample = known ? string.Join(",", members.Take(4).Select(member => member.Name)) : "UNRESOLVED";
        Console.WriteLine($"  {name} {sample}");
    }

    foreach (string line in interesting.Distinct().Take(80))
    {
        Console.WriteLine(line);
    }

    return;
}

if (args.Contains("--inventory"))
{
    string inventoryPath = args.FirstOrDefault(arg => !arg.StartsWith("--")) ?? DefaultSave();
    ColonySave inventory = ColonySave.Load(inventoryPath);
    List<ColonyWorld> worlds = ColonyWorlds.Read(inventory);
    foreach (ColonyWorld world in worlds)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (PrefabGroup group in inventory.Body.Groups)
        {
            foreach (GameObjectRecord obj in group.Objects)
            {
                int x = (int)Math.Floor(obj.X) + ColonyWorlds.SimBorder;
                int y = (int)Math.Floor(obj.Y) + ColonyWorlds.SimBorder;
                if (x < world.SimX || y < world.SimY || x >= world.SimX + world.Width || y >= world.SimY + world.Height)
                {
                    continue;
                }

                counts[group.Name] = counts.GetValueOrDefault(group.Name) + 1;
            }
        }

        Console.WriteLine($"{world.Name} ({world.Kind}) objects {counts.Values.Sum()}");
        foreach ((string prefab, int count) in counts.OrderByDescending(pair => pair.Value))
        {
            Console.WriteLine($"  {count} {prefab}");
        }
    }

    int off = inventory.Body.Groups.Sum(group => group.Objects.Count(obj => obj.X < 0 || obj.Y < 0));
    Console.WriteLine($"off-map objects {off}");
    foreach (GameObjectRecord dupe in inventory.Body.Groups.First(group => group.Name == "Minion").Objects)
    {
        string? who = null;
        ComponentRecord? storage = null;
        foreach (ComponentRecord component in dupe.Components)
        {
            if (component.Body is KObj fields && component.TypeName == "MinionIdentity")
            {
                who = (fields.Find("name") as KText)?.Value;
            }

            if (component.TypeName == "Storage")
            {
                storage = component;
            }
        }

        int tail = storage?.Body is KObj stored ? stored.Tail.Length : -1;
        Console.WriteLine($"dupe {who} storage tail {tail} members {(storage?.Body as KObj)?.Members.Count}");
    }

    GameObjectRecord? minion = inventory.Body.Groups.First(group => group.Name == "Minion").Objects[0];
    Console.WriteLine($"minion at {minion.X:0.#},{minion.Y:0.#}");
    foreach (ComponentRecord component in minion.Components)
    {
        Console.WriteLine($"  {component.TypeName}");
        if (component.Body is KObj fields)
        {
            foreach (KMember member in fields.Members)
            {
                Console.WriteLine($"    {member.Name} = {member.Value.Summarize()}");
            }
        }
    }

    return;
}

if (args.Contains("--worlds"))
{
    string worldPath = args.FirstOrDefault(arg => !arg.StartsWith("--")) ?? DefaultSave();
    ColonySave worldSave = ColonySave.Load(worldPath);
    foreach (PrefabGroup group in worldSave.Body.Groups)
    {
        Console.WriteLine($"{group.Name} x{group.Objects.Count}");
    }

    Console.WriteLine("--- game data ---");
    foreach (KMember member in worldSave.Body.GameData.Members)
    {
        Console.WriteLine($"{member.Name}: {member.Value.Summarize()}");
    }

    foreach (PrefabGroup group in worldSave.Body.Groups.Where(group => group.Name.Contains("Asteroid", StringComparison.Ordinal) || group.Name.Contains("World", StringComparison.Ordinal) || group.Name.Contains("Cluster", StringComparison.Ordinal)))
    {
        int index = 0;
        foreach (GameObjectRecord obj in group.Objects)
        {
            Console.WriteLine($"== {group.Name}[{index}] {obj.Caption}");
            foreach (ComponentRecord component in obj.Components)
            {
                Console.WriteLine($"  {component.TypeName} {component.Body.Summarize()}");
                if (component.Body is KObj componentObject)
                {
                    foreach (KMember member in componentObject.Members)
                    {
                        Console.WriteLine($"    {member.Name} = {Describe(member.Value)}");
                    }
                }
            }

            index++;
        }
    }

    return;

    static string Describe(KValue value)
    {
        return value switch
        {
            KText text => text.Value ?? "null",
            KNumber number => number.Summarize(),
            KReal real => real.Summarize(),
            KBool flag => flag.Value.ToString(),
            KVec vec => vec.Summarize(),
            KEnum name => name.Summarize(),
            KObj obj => obj.TypeName + " {" + string.Join(", ", obj.Members.Select(member => member.Name + "=" + member.Value.Summarize())) + "}",
            _ => value.Summarize(),
        };
    }
}

if (args.Contains("--cells"))
{
    string cellPath = args.FirstOrDefault(arg => !arg.StartsWith("--")) ?? DefaultSave();
    ColonySave cellSave = ColonySave.Load(cellPath);
    if (!SimGrid.TryRead(cellSave.Body.Sim, out SimGrid? sim) || sim == null)
    {
        Console.WriteLine("not a sim image");
        return;
    }

    Console.WriteLine($"v{sim.Version} {sim.Width}x{sim.Height} disease {sim.HasDisease} backwall {sim.HasBackwall} raw {sim.HasRawTail} flags {sim.Flags}");
    Console.WriteLine($"corner {ElementNames.NameOf(sim.Element(0))} {sim.Temperature(0)}K {sim.Mass(0)}kg rad {sim.Radiation(0)} stored {sim.Tail(0, 0)} {sim.Tail(0, 1)} {sim.Tail(0, 2)}");
    int sdbm = ElementNames.Sdbm("Vacuum");
    Console.WriteLine($"sdbm Vacuum {sdbm} match {ElementNames.TryGetHash("Vacuum", out int vacuumId) && vacuumId == sdbm}");
    ElementCatalog catalog = ElementCatalog.Load();
    catalog.TryGet("Dirt", out ElementMember dirt);
    catalog.TryGet("Tungsten", out ElementMember tungsten);
    Console.WriteLine($"Dirt {dirt.Hash} {dirt.Kind} {dirt.Category} match {ElementCatalog.HashMatchesEnum("Dirt")}");
    Console.WriteLine($"Tungsten {tungsten.Hash} {tungsten.Kind} {tungsten.Category} match {ElementCatalog.HashMatchesEnum("Tungsten")}");
    foreach (GermType germ in Germs.Load())
    {
        Console.WriteLine($"germ {germ.Id} {germ.Name} {germ.Hash}");
    }

    return;
}

if (args.Contains("--host"))
{
    string hostPath = args.FirstOrDefault(arg => !arg.StartsWith("--")) ?? DefaultSave();
    try
    {
        GameAssemblies game = GameAssemblies.Load();
        Console.WriteLine($"install {game.InstallDirectory}");
        Console.WriteLine($"game {game.Game.GetName().Name} {game.Game.GetName().Version}");
        GameRead read = game.ReadSave(hostPath);
        object info = read.GameInfo;
        string Field(string name) => info.GetType().GetField(name)?.GetValue(info)?.ToString() ?? "";
        object root = read.Root;
        string RootField(string name) => root.GetType().GetField(name)?.GetValue(root)?.ToString() ?? "";
        Console.WriteLine($"header {Field("baseName")}  cycles {Field("numberOfCycles")}  dupes {Field("numberOfDuplicants")}  save {Field("saveMajorVersion")}.{Field("saveMinorVersion")}");
        Console.WriteLine($"section {read.Section}  body {read.Body.Length:N0}  world {RootField("WidthInCells")}x{RootField("HeightInCells")}  sim {read.SimAt} +{read.SimLength}");
        OniSave.Host.ColonyFile colony = OniSave.Host.ColonyFile.Open(game, hostPath);
        string temp = Path.Combine(Path.GetTempPath(), "oni-studio-roundtrip.sav");
        colony.Write(temp);
        OniSave.Host.ColonyFile again = OniSave.Host.ColonyFile.Open(game, temp);
        bool same = colony.Grid.Bytes.AsSpan().SequenceEqual(again.Grid.Bytes);
        Console.WriteLine(same ? $"rewrite matches {temp}" : "rewrite sim bytes differ");
        File.Delete(temp);
    }
    catch (Exception ex)
    {
        Exception root = ex;
        while (root.InnerException != null)
        {
            root = root.InnerException;
        }

        Console.WriteLine(root.GetType().Name + ": " + root.Message);
        Console.WriteLine(root.StackTrace);
        return;
    }

    return;
}

if (args.Contains("--validate"))
{
    string source = args.FirstOrDefault(arg => !arg.StartsWith("--")) ?? DefaultSave();
    ColonySave original = ColonySave.Load(source);
    byte[] rewrittenBody = original.WriteBody();
    int bodyAt = FirstMismatch(original.OriginalBody, rewrittenBody);
    Console.WriteLine(bodyAt < 0
        ? $"uncompressed body matches ({original.OriginalBody.Length:N0} bytes)"
        : $"uncompressed body differs at {bodyAt}");

    string written = Path.Combine(Path.GetTempPath(), $"oni-roundtrip-{Guid.NewGuid():N}.sav");
    File.WriteAllBytes(written, original.Write());
    ColonySave reloaded = ColonySave.Load(written);
    int reloadAt = FirstMismatch(original.OriginalBody, reloaded.OriginalBody);
    bool headerSame = original.HeaderJson.AsSpan().SequenceEqual(reloaded.HeaderJson);
    bool simSame = original.Body.Sim.AsSpan().SequenceEqual(reloaded.Body.Sim);
    Console.WriteLine($"wrote {written} ({new FileInfo(written).Length:N0} bytes)");
    Console.WriteLine(reloadAt < 0 ? "reloaded body matches" : $"reloaded body differs at {reloadAt}");
    Console.WriteLine($"header {headerSame}  build {reloaded.BuildVersion}  save {reloaded.HeaderString("saveMajorVersion")}.{reloaded.HeaderString("saveMinorVersion")}  groups {reloaded.Body.Groups.Count}  sim {simSame} {reloaded.Body.Sim.Length:N0}");

    try
    {
        GameAssemblies game = GameAssemblies.Load();
        GameRead klei = game.ReadSave(written);
        int kleiAt = FirstMismatch(original.OriginalBody, klei.Body);
        string name = klei.GameInfo.GetType().GetField("baseName")?.GetValue(klei.GameInfo)?.ToString() ?? "";
        string width = klei.Root.GetType().GetField("WidthInCells")?.GetValue(klei.Root)?.ToString() ?? "";
        string height = klei.Root.GetType().GetField("HeightInCells")?.GetValue(klei.Root)?.ToString() ?? "";
        Console.WriteLine(kleiAt < 0
            ? $"Klei decompressed the written file and accepted SaveFileRoot {name} {width}x{height} section {klei.Section}"
            : $"Klei body differs at {kleiAt}");
    }
    catch (Exception ex)
    {
        Exception root = ex;
        while (root.InnerException != null)
        {
            root = root.InnerException;
        }

        Console.WriteLine("Klei reader: " + root.GetType().Name + ": " + root.Message);
    }

    return;
}

if (args.Contains("--simload"))
{
    string source = args.FirstOrDefault(arg => !arg.StartsWith("--"))
        ?? DefaultSave();
    string log = Path.Combine(Path.GetTempPath(), $"oni-simload-{Guid.NewGuid():N}.log");
    Console.WriteLine($"Log file {log}");
    void Mark(string step)
    {
        File.AppendAllText(log, step + Environment.NewLine);
        Console.WriteLine(step);
    }

    File.WriteAllText(log, "");
    Mark("load " + source);
    ColonySave colony = ColonySave.Load(source);
    int width = colony.Body.Root.Find("WidthInCells") is KNumber widthNumber ? (int)widthNumber.Signed : 0;
    int height = colony.Body.Root.Find("HeightInCells") is KNumber heightNumber ? (int)heightNumber.Signed : 0;
    string? install = GameAssemblies.FindInstall();
    if (install == null || width == 0 || height == 0)
    {
        Console.WriteLine($"cannot load sim install={install} world={width}x{height}");
        return;
    }

    string plugins = Path.Combine(install, "OxygenNotIncluded_Data", "Plugins", "x86_64");
    Mark($"world {width}x{height} blob {colony.Body.Sim.Length}");
    Environment.CurrentDirectory = install;
    SimNative.SetErrorMode(0x0001 | 0x0002 | 0x8000);
    SimNative.SetDllDirectory(plugins);
    try
    {
        Mark("load SimDLL");
        NativeLibrary.Load(Path.Combine(plugins, "SimDLL.dll"));
        Mark("initialize");
        SimNative.SimCallback callback = static (_, _) => 0;
        SimNative.SIM_Initialize(callback);
        Mark("allocate");
        byte[] allocate = SimNative.AllocateMessage(width, height, radiation: true, headless: true);
        IntPtr allocated = SimNative.Send(1092408308, allocate);
        Mark($"allocated {allocated}");
        IntPtr cleared = SimNative.Send(-1836204275, []);
        Mark($"cleared {cleared}");
        IntPtr loaded = SimNative.Send(-672538170, colony.Body.Sim);
        Mark($"loaded {loaded}");
        SimNative.SIM_Shutdown();
        Mark("shutdown");
    }
    catch (Exception ex)
    {
        Mark(ex.GetType().Name + ": " + ex.Message);
    }

    return;
}

string path = args.Length > 0
    ? args[0]
    : ColonyFiles.Discover().FirstOrDefault()?.Path ?? "";
if (path.Length == 0 || !File.Exists(path))
{
    Console.WriteLine("No colony save found.");
    return;
}

ColonySave save = ColonySave.Load(path);
WorldBody body = save.Body;
Console.WriteLine($"file {new FileInfo(path).Length:N0} bytes");
Console.WriteLine($"build {save.BuildVersion}  header {save.HeaderVersion}  compression {save.Compression}");
Console.WriteLine($"json {save.HeaderJson.Length} bytes  {save.HeaderString("baseName")}  save {save.HeaderString("saveMajorVersion")}.{save.HeaderString("saveMinorVersion")}");
Console.WriteLine($"templates {save.Templates.Templates.Count}");
Console.WriteLine($"body {save.OriginalBody.Length:N0} bytes  token '{body.WorldToken}'");
Console.WriteLine($"root {body.Root.TypeName}");
foreach (KMember member in body.Root.Members)
{
    Console.WriteLine($"  {member.Name}: {member.Value.Summarize()}");
}

Console.WriteLine($"settings {body.Settings.TypeName}");
foreach (KMember member in body.Settings.Members)
{
    Console.WriteLine($"  {member.Name}: {member.Value.Summarize()}");
}

Console.WriteLine($"sim in stream {body.SimInStream}  sim {body.Sim.Length:N0} bytes");
if (SimGrid.TryRead(body.Sim, out SimGrid? grid) && grid != null)
{
    int vacuum = ElementNames.TryGetHash("Vacuum", out int vacuumHash) ? vacuumHash : 0;
    int vacuumCells = 0;
    for (int i = 0; i < grid.CellCount; i++)
    {
        if (grid.Element(i) == vacuum)
        {
            vacuumCells++;
        }
    }

    Console.WriteLine($"sim grid {grid.Width}x{grid.Height} v{grid.Version} vacuum {vacuumCells} corner {ElementNames.NameOf(grid.Element(0))} radiation0 {grid.Radiation(0)} disease {grid.HasDisease} tail {grid.HasRawTail} sdbm(Vacuum) {ElementNames.Sdbm("Vacuum")}");
}
if (body.Sim.Length > 0)
{
    Console.WriteLine($"sim head {Convert.ToHexString(body.Sim.AsSpan(0, Math.Min(64, body.Sim.Length)))}");
}

Console.WriteLine($"entities {body.EntityMajor}.{body.EntityMinor}  groups {body.Groups.Count}");
int objects = 0;
int parsed = 0;
int raw = 0;
foreach (PrefabGroup group in body.Groups)
{
    objects += group.Objects.Count;
    foreach (GameObjectRecord record in group.Objects)
    {
        foreach (ComponentRecord component in record.Components)
        {
            if (component.Body is KObj)
            {
                parsed++;
            }
            else
            {
                raw++;
            }
        }
    }
}

Console.WriteLine($"objects {objects}  parsed components {parsed}  raw components {raw}");
foreach (PrefabGroup group in body.Groups.OrderByDescending(group => group.Objects.Count).Take(12))
{
    Console.WriteLine($"  {group.Objects.Count,5} {group.Name}");
}

Console.WriteLine($"game data {body.GameData.TypeName}  members {body.GameData.Members.Count}  tail {body.GameData.Tail.Length}");
foreach (KMember member in body.GameData.Members)
{
    Console.WriteLine($"  {member.Name}: {member.Value.Summarize()}");
}

Console.WriteLine($"trailing {body.Trailing.Length}");

byte[] rewritten = save.WriteBody();
Console.WriteLine($"rewritten body {rewritten.Length:N0}");
int mismatch = FirstMismatch(save.OriginalBody, rewritten);
if (mismatch < 0)
{
    Console.WriteLine("body round-trip matches");
}
else
{
    Console.WriteLine($"first mismatch at {mismatch}");
    Dump(save.OriginalBody, mismatch, "original");
    Dump(rewritten, mismatch, "rewritten");
}

static int FirstMismatch(byte[] left, byte[] right)
{
    int count = Math.Min(left.Length, right.Length);
    for (int i = 0; i < count; i++)
    {
        if (left[i] != right[i])
        {
            return i;
        }
    }

    return left.Length == right.Length ? -1 : count;
}

static void Dump(byte[] data, int at, string label)
{
    int start = Math.Max(0, at - 16);
    int end = Math.Min(data.Length, at + 16);
    Console.WriteLine($"{label} [{start}..{end}] {Convert.ToHexString(data.AsSpan(start, end - start))}");
}

static class SimNative
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    public delegate int SimCallback(int messageId, IntPtr data);

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool SetDllDirectory(string path);

    [DllImport("kernel32")]
    public static extern uint SetErrorMode(uint mode);

    [DllImport("SimDLL")]
    public static extern void SIM_Initialize(SimCallback callback);

    [DllImport("SimDLL")]
    public static extern void SIM_Shutdown();

    [DllImport("SimDLL")]
    public static extern IntPtr SIM_HandleMessage(int id, int length, IntPtr message);

    public static byte[] AllocateMessage(int width, int height, bool radiation, bool headless)
    {
        var output = new MemoryStream();
        var writer = new BinaryWriter(output);
        writer.Write(width);
        writer.Write(height);
        writer.Write(radiation);
        writer.Write(headless);
        writer.Flush();
        return output.ToArray();
    }

    public static IntPtr Send(int id, byte[] message)
    {
        if (message.Length == 0)
        {
            return SIM_HandleMessage(id, 0, IntPtr.Zero);
        }

        GCHandle handle = GCHandle.Alloc(message, GCHandleType.Pinned);
        try
        {
            return SIM_HandleMessage(id, message.Length, handle.AddrOfPinnedObject());
        }
        finally
        {
            handle.Free();
        }
    }
}

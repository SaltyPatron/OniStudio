using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace OniStudio.Live;

// The frontend can deactivate MainMenu while a setup screen is in focus.
// Keep the same session until the game takes over. Poll deduplicates by frame.
[HarmonyPatch(typeof(KScreenManager), "Update")]
internal static class SetupUpdate
{
    private static void Postfix()
    {
        if (!Bridge.Enabled) return;
        if (Game.Instance == null && MainMenu.Instance != null) Bridge.Poll(null, false);
        else if (Game.Instance != null && !Game.Instance.GameStarted() && SpeedControlScreen.Instance != null &&
                 GameClock.Instance != null && UnityEngine.Object.FindFirstObjectByType<MinionSelectScreen>() != null)
            Bridge.Poll(Game.Instance, false);
    }
}

[HarmonyPatch(typeof(MainMenu), nameof(MainMenu.ScreenUpdate))]
internal static class MenuOrders
{
    // Keep the file names inside ONI. Never interpret a client argument as a path.
    private sealed class Choice
    {
        internal string Path;
        internal System.DateTime Modified;
        internal long Length;
    }

    private static readonly Dictionary<string, Choice> Choices = new Dictionary<string, Choice>();
    private static readonly System.Reflection.MethodInfo FutureBuild =
        AccessTools.Method(typeof(LoadScreen), "IsSaveFileFromUnsupportedFutureBuild");
    private static string pending;
    private static string selected;
    internal static bool Loading => pending != null;

    private static void Postfix(bool topLevel)
    {
        if (Game.Instance == null)
        {
            Bridge.Poll(null, topLevel);
            LiveMenu.Refresh();
        }
    }

    internal static void Clear()
    {
        pending = null;
        selected = null;
        Choices.Clear();
    }

    internal static bool MatchesLoad() =>
        pending == null || string.Equals(pending, SaveLoader.GetActiveSaveFilePath(), StringComparison.OrdinalIgnoreCase);

    internal static void Entered()
    {
        pending = null;
        Choices.Clear();
    }

    internal static object Status(bool playing, bool topLevel)
    {
        string blocker = playing || Loading ? null : LiveMenu.Blocker(topLevel);
        return new
        {
            connected = true, autoConnect = LiveMenu.AutoConnect,
            scene = playing ? "colony" : Loading ? "loading" : blocker == null ? "main_menu" : "menu_overlay",
            canLoad = !playing && blocker == null && !Loading, blocker,
            dialog = playing || Loading || blocker == null ? null : ScreenState.Read(LiveMenu.AccessPanel),
            screens = playing ? null : KScreenManager.Instance?.DebugScreenStack(),
            selection = selected,
            save = playing ? Path.GetFileName(SaveLoader.GetActiveSaveFilePath()) : null,
            actions = Bridge.ActionVersion, development = Bridge.Development, transport = Bridge.Transport, events = LiveEvents.Latest
        };
    }

    private static string Problem(SaveGame.Header header, SaveGame.GameInfo info)
    {
        if (FutureBuild == null) return "Missing game version check";
        if ((bool)FutureBuild.Invoke(null, new object[] { header, info })) return "Newer save or game version";
        if (!info.IsCompatableWithCurrentDlcConfiguration(out _, out _)) return "DLC mismatch";
        return null;
    }

    private static object List(JObject args)
    {
        Choices.Clear();
        var rows = new List<object>();
        bool latest = args.Value<bool>("latestOnly");
        string query = args.Value<string>("query");
        int limit = args["limit"] == null ? int.MaxValue : Actions.Int(args, "limit", 1, int.MaxValue);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var files = SaveLoader.GetAllFiles(true).AsEnumerable();
        if (latest || args["limit"] != null) files = files.OrderByDescending(e => e.timeStamp)
            .ThenBy(e => e.path, StringComparer.Ordinal);
        foreach (var entry in files)
        {
            if (rows.Count == limit) break;
            string file = Path.GetFileName(entry.path);
            bool match = query == null || file.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
            try
            {
                var data = SaveGame.GetFileInfo(entry.path);
                if (data == null) { if (match) rows.Add(new { file, problem = "Unreadable or unsupported save" }); continue; }
                var info = data.second;
                if (!match && (info.baseName ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (args.Value<bool>("manualOnly") && info.isAutoSave) continue;
                if (latest && !seen.Add(info.colonyGuid == Guid.Empty ? entry.path : info.colonyGuid.ToString("N"))) continue;
                var problem = Problem(data.first, info);
                string id = null;
                if (problem == null)
                {
                    id = Guid.NewGuid().ToString("N");
                    Choices.Add(id, new Choice { Path = entry.path, Modified = entry.timeStamp, Length = new FileInfo(entry.path).Length });
                }
                rows.Add(new { id, file, info.baseName, info.numberOfCycles, info.numberOfDuplicants, info.isAutoSave,
                    cloud = SaveLoader.IsSaveCloud(entry.path), modifiedUtc = entry.timeStamp, problem });
            }
            catch (Exception ex) { if (match) rows.Add(new { file, problem = ex.GetBaseException().GetType().Name }); }
        }
        return rows;
    }

    internal static object Execute(string name, JObject args, bool topLevel)
    {
        if (Loading) throw new InvalidOperationException("Wait for ONI to finish loading.");
        if (name == "choose_dialog")
        {
            if (LiveMenu.AccessPanel != null && ScreenState.TopModal() == LiveMenu.AccessPanel)
                throw new InvalidOperationException("Use the in-game controls to change MCP access.");
            return ScreenState.Choose(args.Value<int>("dialog"), args.Value<int>("button"));
        }
        if (name == "list_saves") return List(args);
        if (name != "load_save") throw new InvalidOperationException("Load a colony first.");
        string blocker = LiveMenu.Blocker(topLevel);
        if (blocker != null) throw new InvalidOperationException("Menu blocked by " + blocker);
        var id = args.Value<string>("id");
        if (string.IsNullOrEmpty(id) || !Choices.TryGetValue(id, out var choice))
            throw new ArgumentException("Select an ID from the latest list_saves response.");
        var file = new FileInfo(choice.Path);
        if (!file.Exists || file.Length != choice.Length || file.LastWriteTimeUtc != choice.Modified)
            throw new InvalidOperationException("Save changed. List it again.");
        var data = SaveGame.GetFileInfo(choice.Path);
        if (data == null) throw new InvalidDataException("Save header unavailable.");
        var problem = Problem(data.first, data.second);
        if (problem != null) throw new InvalidDataException(problem);
        LoadingOverlay.Load(() => LoadScreen.DoLoad(choice.Path));
        selected = id;
        pending = choice.Path;
        return new { id, file = file.Name, queued = true };
    }
}

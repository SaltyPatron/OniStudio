using System;
using System.IO;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniStudio.Live;

public sealed class Mod : KMod.UserMod2
{
    public override void OnLoad(Harmony harmony)
    {
        base.OnLoad(harmony);
        Application.quitting += Bridge.Close;
    }
}

[HarmonyPatch(typeof(Game), "OnCleanUp")]
internal static class CloseSession
{
    private static void Prefix() => Bridge.Close();
}

[HarmonyPatch(typeof(Game), "Update")]
internal static partial class Bridge
{
    private static Func<Game, string, JObject, string, object> execute = Actions.Execute;
    internal static string ActionVersion { get; private set; } = "built-in";
    internal static bool Development { get; private set; }
    static partial void CheckForUpdate();
    private static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OniStudio", "Live");
    private static string Marker => Path.Combine(Root, "current");
    private static string session;
    private static string folder;
    private static RequestInbox inbox;
    private static ReplyOutbox outbox;
    private static JObject pendingStep;
    private static double before;
    private static bool hidHud;
    private static bool fromMenu;
    private static bool launchChecked;
    private static FileStream lease;
    internal static bool Enabled => session != null;
    internal static string Transport => inbox?.Transport;
    internal static bool Contacted { get; private set; }
    private static int lastFrame = -1;

    internal static void SetEnabled(bool enabled, bool menu)
    {
        launchChecked = true;
        if (!enabled) { Close(); return; }
        if (Enabled) return;
        try
        {
            fromMenu = menu;
            Contacted = false;
            session = Guid.NewGuid().ToString("N");
            folder = Path.Combine(Root, session);
            Directory.CreateDirectory(folder);
            // The operating system releases this handle even if the game crashes.
            lease = new FileStream(Path.Combine(folder, "active"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            inbox = new RequestInbox(folder);
            outbox = new ReplyOutbox(folder, message => Debug.LogWarning("Oni Studio Live " + message));
            LiveEvents.Start(folder, menu);
            PublishCapabilities(execute.Method.DeclaringType.Assembly);
            File.WriteAllText(Marker, session);
            Debug.Log("Oni Studio Live ready at " + (menu ? "main menu" : "colony") + ". Ctrl+F8 to disconnect.");
        }
        catch (Exception ex) { Debug.LogWarning("Oni Studio Live could not connect. " + ex); Close(); }
    }

    private static void Prefix(bool ___isLoading)
    {
        if (!___isLoading && session != null && pendingStep != null && GameClock.Instance != null && SpeedControlScreen.Instance != null)
        {
            // Observe on the next postfix only after Game.Update has consumed simDt.
            try
            {
                if (SpeedControlScreen.Instance.IsPaused && pendingStep.Value<long>("expires") > System.DateTime.UtcNow.Ticks &&
                    ScreenState.TopModal() == null)
                    Game.Instance.ForceSimStep();
            }
            catch (Exception ex) { Debug.LogWarning("Oni Studio Live step failed. " + ex.Message); }
        }
    }

    private static void Postfix(Game __instance, bool ___isLoading)
    {
        if (___isLoading || GameClock.Instance == null || SpeedControlScreen.Instance == null) return;
        Poll(__instance, true);
    }

    internal static void Poll(Game game, bool topLevel)
    {
        if (lastFrame == Time.frameCount) return;
        lastFrame = Time.frameCount;
        try
        {
            if (session != null && game != null && fromMenu)
            {
                // An MCP-selected save must match. A manual selection also works.
                if (!MenuOrders.MatchesLoad()) { Close(); return; }
                MenuOrders.Entered();
                fromMenu = false;
                LiveEvents.Add("colony_entered", new { world = ClusterManager.Instance.activeWorldId });
            }
            bool toggle = Input.GetKeyDown(KeyCode.F8) && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl));
            if (toggle)
            {
                SetEnabled(!Enabled, game == null);
            }
            else if (!launchChecked)
            {
                launchChecked = true;
                if (LiveMenu.AutoConnect) SetEnabled(true, game == null);
            }
            if (session == null) return;
            if (game != null) ColonyEvents.Bind(NotificationManager.Instance);
            LiveEvents.FlushScreens();
            outbox.Retry();
            if (pendingStep != null)
            {
                var prior = pendingStep;
                pendingStep = null;
                double after = GameClock.Instance.GetTimeAsDouble();
                Reply(prior, new { before, after }, after <= before ? "No clock advance observed." : null);
            }
            string request = inbox.Take();
            if (request == null) return;
            var id = Path.GetFileNameWithoutExtension(request);
            if (!Guid.TryParseExact(id, "N", out _))
            {
                File.Move(request, request + ".rejected");
                Debug.LogWarning("Oni Studio Live rejected an invalid request file.");
                return;
            }
            var raw = File.ReadAllText(request);
            File.Delete(request);
            var command = JObject.Parse(raw);
            if (command.Value<string>("session") != session || command.Value<string>("id") != id ||
                command.Value<long>("expires") <= System.DateTime.UtcNow.Ticks) return;
            Contacted = true;
            object result;
            try
            {
                var args = (JObject)command["args"];
                string name = command.Value<string>("name");
                CheckForUpdate();
                if (name == "session_status") result = MenuOrders.Status(game != null, topLevel);
                else if (name == "events") result = LiveEvents.Read(args.Value<long>("after"));
                else if (name == "new_game" || name == "new_game_status" || name == "choose_setup")
                {
                    if (MenuOrders.Loading) throw new InvalidOperationException("A save is being loaded.");
                    if (name == "new_game")
                    {
                        if (game != null || LiveMenu.Blocker(topLevel) != null)
                            throw new InvalidOperationException("Return to the unobstructed main menu first.");
                        MenuOrders.Clear();
                    }
                    result = execute(game, name, args, folder);
                }
                else if (game == null) result = MenuOrders.Execute(name, args, topLevel);
                else if (name == "load_save" || name == "list_saves")
                    throw new InvalidOperationException("Return to the main menu first. A running colony cannot be replaced.");
                else if (name == "step")
                {
                    ScreenState.RequireClear();
                    if (!SpeedControlScreen.Instance.IsPaused) throw new InvalidOperationException("Pause first.");
                    before = GameClock.Instance.GetTimeAsDouble();
                    pendingStep = command;
                    return;
                }
                else if (name == "hud")
                {
                    bool visible = args.Value<bool?>("visible") ?? throw new ArgumentException("Missing visible flag.");
                    if (DebugHandler.ScreenshotMode == visible)
                    {
                        DebugHandler.ToggleScreenshotMode();
                        hidHud = !visible;
                    }
                    result = new { screenshotMode = DebugHandler.ScreenshotMode };
                }
                else result = execute(game, name, args, folder);
            }
            catch (Exception ex) { Reply(command, null, ex.GetBaseException().Message); return; }
            Reply(command, result, null);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException ||
            ex is FormatException || ex is OverflowException || ex is InvalidCastException)
        {
            Debug.LogWarning("Oni Studio Live request failed. " + ex);
        }
        catch (Exception ex) { Debug.LogWarning("Oni Studio Live stopped. " + ex); Close(); }
    }

    private static void PublishCapabilities(System.Reflection.Assembly handler)
    {
        var info = handler.GetType("OniStudio.Live.DispatchInfo", true);
        string Read(string name) => (string)info.GetField(name,
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetRawConstantValue();
        if (Read("Version") != DispatchInfo.Version)
            throw new InvalidOperationException("The update needs a matching development host. Install it and restart ONI.");
        string path = Path.Combine(folder, "capabilities.json");
        var data = new { session, version = DispatchInfo.Version, handler = handler.ManifestModule.ModuleVersionId,
            commands = (Read("Commands") + " session_status events list_saves load_save step hud").Split(' ') };
        File.WriteAllText(path + ".tmp", JsonConvert.SerializeObject(data));
        if (File.Exists(path)) File.Replace(path + ".tmp", path, null);
        else File.Move(path + ".tmp", path);
    }

    private static void Reply(JObject command, object result, string error)
    {
        string id = command.Value<string>("id");
        var clock = fromMenu ? null : GameClock.Instance;
        string json = JsonConvert.SerializeObject(new
        {
            id, result, error, unityFrame = Time.frameCount,
            seconds = clock == null ? (double?)null : clock.GetTimeAsDouble()
        });
        try
        {
            File.AppendAllText(Path.Combine(folder, "actions.jsonl"), JsonConvert.SerializeObject(new
            {
                utc = System.DateTime.UtcNow, command, response = JObject.Parse(json)
            }) + "\n");
        }
        catch (Exception ex) { Debug.LogWarning("Oni Studio Live could not record action. " + ex.Message); }
        outbox.Publish(id, json, command.Value<long>("expires"));
    }

    internal static void Close()
    {
        if (session == null) return;
        string old = session;
        ColonyEvents.Bind(null);
        LiveEvents.Stop();
        session = null;
        Contacted = false;
        inbox?.Dispose();
        inbox = null;
        outbox = null;
        lease?.Dispose();
        lease = null;
        fromMenu = false;
        MenuOrders.Clear();
        pendingStep = null;
        try
        {
            Capture.Stop();
            if (hidHud && DebugHandler.ScreenshotMode) DebugHandler.ToggleScreenshotMode();
            hidHud = false;
            if (File.Exists(Marker) && File.ReadAllText(Marker) == old) File.Delete(Marker);
            Debug.Log("Oni Studio Live disconnected.");
        }
        catch (Exception ex) { Debug.LogWarning(ex); }
    }
}

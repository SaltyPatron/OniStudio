using System.Text.Json;
using System.Text.Json.Nodes;

namespace OniStudio.Mcp;

internal static partial class Live
{
    private static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OniStudio", "Live");
    private static readonly string Marker = Path.Combine(Root, "current");
    private const string Enable = "Connect Oni Studio Live with Ctrl+F8 at the main menu or in a colony.";

    internal static string? FindSession(string root)
    {
        try
        {
            string marker = Path.Combine(root, "current");
            if (!File.Exists(marker) || !Guid.TryParseExact(File.ReadAllText(marker), "N", out var session)) return null;
            string id = session.ToString("N");
            // The mod holds this file exclusively until disconnect or process exit.
            try
            {
                using var abandoned = File.OpenRead(Path.Combine(root, id, "active"));
                return null;
            }
            catch (IOException ex) when ((ex.HResult & 0xffff) == 32) { return id; }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException ||
            ex is IOException io && (io.HResult & 0xffff) == 32) { return null; }
    }

    // Persistent stdio clients may initialize before ONI starts. A new session
    // gets a read-only handshake. No orders are stored or replayed on reconnect.
    internal static Capabilities Inventory() => Capabilities.Read(Root, FindSession(Root));

    internal static async Task Watch(CancellationToken token, Action? changed = null)
    {
        Directory.CreateDirectory(Root);
        using var signal = new FileSignal(Root, "current");
        string? linked = null;
        var previous = Inventory();
        while (!token.IsCancellationRequested)
        {
            try
            {
                var current = FindSession(Root);
                var now = Capabilities.Read(Root, current);
                if (previous.Session != now.Session || previous.Handler != now.Handler || previous.Version != now.Version)
                {
                    previous = now;
                    changed?.Invoke();
                }
                if (current == null) linked = null;
                else if (current != linked)
                {
                    var reply = await Send(current, "session_status", new(), TimeSpan.FromSeconds(8), token);
                    if (reply["result"]?["connected"]?.GetValue<bool>() == true) linked = current;
                }
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                Console.Error.WriteLine("ONI handshake failed. " + ex.GetBaseException().Message);
            }
            await signal.Wait(5000, token);
        }
    }

    internal static bool IsWait(string name) => name is "wait_for_session" or "wait_for_events" or "wait_for_watch" or "wait_for_watch_id";

    public static async Task<JsonNode> Call(string name, JsonObject args, CancellationToken token = default)
    {
        if (name == "run_for") return await RunFor(args["simSeconds"]!.GetValue<int>(), args["timeoutSeconds"]!.GetValue<int>());
        bool wait = IsWait(name);
        int seconds = wait ? args["timeoutSeconds"]!.GetValue<int>() : 0;
        if (wait && seconds is < 1 or > 300) throw new ArgumentOutOfRangeException("timeoutSeconds", "Choose 1 to 300 seconds.");
        if (name == "wait_for_events") return await WaitForChange("events", "events.jsonl", seconds, args["after"]!.GetValue<int>(), token);
        if (name == "wait_for_watch") return await WaitForChange("watch_status", "watch.signal", seconds, null, token,
            includeStatus: args["includeStatus"]?.GetValue<bool>() == true);
        if (name == "wait_for_watch_id") return await WaitForChange("watch_read", "watch.signal", seconds, null, token,
            new JsonObject { ["owner"] = args["owner"]!.DeepClone(), ["watchId"] = args["watchId"]!.DeepClone() },
            args["includeStatus"]?.GetValue<bool>() == true);
        if (wait) Directory.CreateDirectory(Root);
        using var signal = wait ? new FileSignal(Root, "current") : null;
        long deadline = Environment.TickCount64 + (wait ? seconds : 8) * 1000L;
        do
        {
            var current = FindSession(Root);
            if (current != null)
            {
                if (!wait && name != "session_status")
                    return await Send(current, name, args, TimeSpan.FromSeconds(8), default);
                try { return await ReadStatus(current, deadline, token); }
                catch (TimeoutException) when (wait) { }
            }
            if (!wait) break;
            int remaining = (int)(deadline - Environment.TickCount64);
            if (remaining <= 0) break;
            await signal!.Wait(Math.Min(2000, remaining), token);
        } while (Environment.TickCount64 < deadline);
        if (!wait && name != "session_status") throw new InvalidOperationException(Enable);
        return new JsonObject { ["result"] = new JsonObject
        {
            ["connected"] = false, ["canLoad"] = false, ["scene"] = "disconnected",
            ["timedOut"] = wait, ["message"] = Enable, ["expectedVersion"] = Capabilities.Expected
        }};
    }

    // The first Game.Update can run before the load screen finishes initializing.
    // Require a second, independently acknowledged UI read before reporting playable.
    private static async Task<JsonObject> ReadStatus(string session, long deadline, CancellationToken token)
    {
        TimeSpan Remaining() => TimeSpan.FromMilliseconds(Math.Max(1, deadline - Environment.TickCount64));
        var reply = (await Send(session, "session_status", new(), Remaining(), token)).AsObject();
        var status = reply["result"]!.AsObject();
        var info = Capabilities.Read(Root, session);
        status["modVersion"] = info.Version;
        status["expectedVersion"] = Capabilities.Expected;
        status["handlerId"] = info.Handler;
        status["compatible"] = info.Matched;
        status["canPlay"] = false;
        if (!info.Matched || !info.Allows("ui_state"))
        {
            status["canLoad"] = false;
            status["blocker"] = !info.Matched ? info.Problem : "Missing ui_state in active handler.";
            return reply;
        }
        if (status["scene"]?.ToString() != "colony") return reply;
        var ui = await Send(session, "ui_state", new(), Remaining(), token);
        var state = ui["result"]!.AsObject();
        status["dialog"] = state["dialog"]?.DeepClone();
        status["paused"] = state["paused"]?.DeepClone();
        status["gameStarted"] = state["gameStarted"]?.DeepClone();
        bool started = state["gameStarted"]!.GetValue<bool>();
        status["blocker"] = state["dialog"]?["type"]?.ToString() ?? (started ? null : "Starting game");
        status["canPlay"] = status["blocker"] == null;
        status["uiFrame"] = ui["unityFrame"]?.DeepClone();
        return reply;
    }

    private static async Task<JsonNode> WaitForChange(string tool, string file, int seconds, int? after, CancellationToken token,
        JsonObject? query = null, bool includeStatus = false)
    {
        string session = FindSession(Root) ?? throw new InvalidOperationException(Enable);
        async Task<JsonNode> Finish(JsonNode watch)
        {
            if (!includeStatus) return watch;
            var page = watch["result"]!;
            try
            {
                if (FindSession(Root) != session) throw new InvalidOperationException("Session changed after watch read.");
                var status = await Send(session, "colony_status", new(), TimeSpan.FromSeconds(8), token);
                page["colony"] = status["result"]!.DeepClone();
            }
            catch (Exception e) when (!token.IsCancellationRequested)
            {
                page["statusError"] = e.GetBaseException().Message;
            }
            return watch;
        }
        using var signal = new FileSignal(Path.Combine(Root, session), file);
        string? watchId = null;
        long deadline = Environment.TickCount64 + seconds * 1000L;
        while (true)
        {
            if (FindSession(Root) != session) throw new InvalidOperationException("Session changed. Reset the event cursor.");
            var budget = TimeSpan.FromMilliseconds(Math.Max(1, deadline - Environment.TickCount64));
            var reply = await Send(session, tool, after.HasValue ? new() { ["after"] = after.Value } : query ?? new(), budget, token);
            var page = reply["result"]!.AsObject();
            page["timedOut"] = false;
            if (after.HasValue)
            {
                if (page["next"]!.GetValue<long>() > after.Value) return reply;
            }
            else
            {
                string? id = page["id"]?.ToString();
                if (watchId != null && id != watchId) throw new InvalidOperationException("Watch replaced. Read watch_status.");
                if (page["state"]?.ToString() != "watching") return await Finish(reply);
                watchId = id;
            }
            int remaining = (int)(deadline - Environment.TickCount64);
            if (remaining <= 0 || (!await signal.Wait(Math.Min(5000, remaining), token) && remaining <= 5000))
            {
                if (FindSession(Root) != session) throw new InvalidOperationException("Session changed. Reset the event cursor.");
                page["timedOut"] = true;
                return await Finish(reply);
            }
        }
    }

    internal static bool Pulse(string session)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            if (!EventWaitHandle.TryOpenExisting(@"Local\OniStudio.Live." + session, out var signal)) return false;
            using (signal) return signal.Set();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            Console.Error.WriteLine("ONI request signal unavailable. " + ex.Message);
            return false;
        }
    }

    private static async Task<JsonNode> Send(string session, string name, JsonObject args, TimeSpan timeout, CancellationToken token)
    {
        if (name != "session_status")
        {
            var info = Capabilities.Read(Root, session);
            if (!info.Allows(name)) throw new InvalidOperationException(info.Matched
                ? $"Connected ONI handler does not implement {name}." : info.Problem);
            if (name == "batch_orders" && args["orders"]!.AsArray().Any(order => !info.Allows(order!["action"]!.GetValue<string>())))
                throw new InvalidOperationException("A batch action is unavailable on the current handler.");
        }
        string folder = Path.Combine(Root, session);
        string id = Guid.NewGuid().ToString("N");
        string prefix = Path.Combine(folder, id);
        var expires = DateTime.UtcNow.Add(timeout);
        var request = new { id, session, expires = expires.Ticks, name, args };
        using var signal = new FileSignal(folder, id + ".reply");
        try
        {
            File.WriteAllText(prefix + ".request.tmp", JsonSerializer.Serialize(request));
            File.Move(prefix + ".request.tmp", prefix + ".request");
            Pulse(session);
            while (DateTime.UtcNow < expires)
            {
                if (File.Exists(prefix + ".reply"))
                {
                    JsonObject reply;
                    try
                    {
                        using var file = new FileStream(prefix + ".reply", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        reply = JsonNode.Parse(file)!.AsObject();
                    }
                    catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33)
                    {
                        // Another handle can briefly block a published response.
                        // Retry only the read, never resubmit the game action.
                        await Task.Delay(10, token);
                        continue;
                    }
                    if (reply["id"]?.ToString() != id) throw new InvalidDataException("Response ID mismatch.");
                    if (reply["error"] is { } error) throw new InvalidOperationException(error.ToString());
                    return reply;
                }
                token.ThrowIfCancellationRequested();
                if (!File.Exists(Marker)) throw new TimeoutException("ONI disconnected. Inspect before repeating any order.");
                int remaining = (int)(expires - DateTime.UtcNow).TotalMilliseconds;
                if (remaining > 0) await signal.Wait(Math.Min(1000, remaining), token);
            }
            throw new TimeoutException("Game did not acknowledge the command. Outcome unknown. Inspect before repeating.");
        }
        finally
        {
            // ONI owns the published request, even when the client exits mid-frame.
            // Never touch the mod's staging file, including .tmp on older builds.
            foreach (string ext in new[] { ".request.tmp", ".reply" })
            {
                try { File.Delete(prefix + ext); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { Console.Error.WriteLine("ONI request cleanup failed. " + ex.Message); }
            }
        }
    }
}

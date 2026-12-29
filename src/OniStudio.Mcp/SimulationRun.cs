using System.Diagnostics;
using System.Text.Json.Nodes;

namespace OniStudio.Mcp;

internal static partial class Live
{
    // Keep intermediate observations local. The model receives one summary.
    private static async Task<JsonNode> RunFor(int simSeconds, int timeoutSeconds)
    {
        if (simSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(simSeconds));
        if (timeoutSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(timeoutSeconds));
        string session = FindSession(Root) ?? throw new InvalidOperationException(Enable);
        var info = Capabilities.Read(Root, session);
        if (!info.Allows("run_for")) throw new InvalidOperationException(info.Matched
            ? "The active mod lacks observe, resume or pause." : info.Problem);
        async Task<JsonObject> Request(string command, TimeSpan timeout)
        {
            if (FindSession(Root) != session) throw new InvalidOperationException("Connection changed. Inspect ONI before continuing.");
            var reply = await Send(session, command, new(), timeout, default);
            return reply["result"]!.AsObject();
        }
        var normal = TimeSpan.FromSeconds(8);
        var start = await Request("observe", normal);
        if (start["paused"]?.GetValue<bool>() != true || start["dialog"] != null || start["gameStarted"]?.GetValue<bool>() != true)
            throw new InvalidOperationException("Begin a run from a paused, playable colony.");
        static double Clock(JsonObject state) => state["seconds"]!.GetValue<double>();
        static IEnumerable<int> Ids(JsonObject state) => state["duplicants"]!.AsArray().Select(d => d!["id"]!.GetValue<int>());
        var crew = Ids(start).ToHashSet();
        var timer = Stopwatch.StartNew();
        var limit = TimeSpan.FromSeconds(timeoutSeconds);
        int observations = 0;
        string reason = "timeout";
        try
        {
            var resumed = await Request("resume", normal);
            if (resumed["paused"]!.GetValue<bool>()) throw new InvalidOperationException("ONI is still paused.");
            while (timer.Elapsed < limit)
            {
                var remaining = limit - timer.Elapsed;
                if (remaining <= TimeSpan.Zero) break;
                await Task.Delay(remaining < TimeSpan.FromSeconds(1) ? remaining : TimeSpan.FromSeconds(1));
                if (timer.Elapsed >= limit) break;
                var state = await Request("observe", normal);
                observations++;
                if (state["dialog"] != null) { reason = "dialog"; break; }
                if (state["paused"]!.GetValue<bool>()) { reason = "paused"; break; }
                if (!crew.SetEquals(Ids(state))) { reason = "crew_changed"; break; }
                if (Clock(state) >= Clock(start) + simSeconds) { reason = "target"; break; }
            }
        }
        finally
        {
            var stopped = await Request("pause", normal);
            if (!stopped["paused"]!.GetValue<bool>()) throw new InvalidOperationException("ONI did not confirm the pause.");
        }
        var end = await Request("observe", normal);
        return new JsonObject { ["result"] = new JsonObject
        {
            ["reason"] = reason, ["before"] = Clock(start), ["after"] = Clock(end),
            ["elapsedSeconds"] = timer.Elapsed.TotalSeconds, ["observations"] = observations,
            ["paused"] = end["paused"]?.DeepClone(), ["cycle"] = end["cycle"]?.DeepClone(),
            ["crew"] = end["duplicants"]!.AsArray().Count, ["dialog"] = end["dialog"]?.DeepClone()
        }};
    }
}

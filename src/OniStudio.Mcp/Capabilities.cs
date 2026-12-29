using System.Text.Json;

namespace OniStudio.Mcp;

internal sealed record Capabilities(string? Session, string? Version, string? Handler, HashSet<string> Commands)
{
    internal static readonly string Expected = typeof(Capabilities).Assembly.GetName().Version!.ToString(3);
    internal bool Matched => Session != null && Version == Expected && !string.IsNullOrEmpty(Handler);
    internal string Problem => $"Live mod {Version ?? "without a capability manifest"} cannot serve this MCP client. Install matching Oni Studio Live {Expected} and restart ONI.";

    internal static Capabilities Read(string root, string? session)
    {
        if (session != null)
        {
            try
            {
                using var stream = new FileStream(Path.Combine(root, session, "capabilities.json"), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                using var json = JsonDocument.Parse(stream);
                var data = json.RootElement;
                if (data.GetProperty("session").GetString() == session)
                {
                    string? version = data.GetProperty("version").GetString();
                    var handler = data.GetProperty("handler").GetGuid();
                    var names = data.GetProperty("commands").EnumerateArray().Select(x => x.GetString()!).ToHashSet(StringComparer.Ordinal);
                    if (handler != Guid.Empty && names.Contains("session_status"))
                        return new(session, version, handler.ToString(), names);
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or
                KeyNotFoundException or InvalidOperationException or FormatException)
            {
                if (ex is not FileNotFoundException)
                    Console.Error.WriteLine($"Cannot read ONI capabilities ({ex.GetType().Name}).");
            }
        }
        return new(session, null, null, []);
    }

    public bool Allows(string name)
    {
        if (Session == null || name is "session_status" or "wait_for_session" or "categories" or "items" or "item"
            or "save_inventory" or "save_colony" or "save_dupe") return true;
        if (!Matched) return false;
        return name switch
        {
            "wait_for_events" => Commands.Contains("events"),
            "wait_for_watch" => Commands.Contains("watch_status"),
            "wait_for_watch_id" => Commands.Contains("watch_read"),
            "run_for" => Commands.IsSupersetOf(["observe", "pause", "resume"]),
            _ => Commands.Contains(name)
        };
    }
}

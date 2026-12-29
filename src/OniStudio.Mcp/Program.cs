using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Reflection;
using OniSave.Save;
using OniStudio.Mcp;

Console.InputEncoding = new UTF8Encoding(false);
Console.OutputEncoding = new UTF8Encoding(false);
ColonySave? save = null;
bool live = false;
bool watchSessions = true;
string? profile = null;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--live" && !live) live = true;
    else if (args[i] == "--profile" && profile == null && i + 1 < args.Length) profile = args[++i];
    else if (args[i] == "--no-watch" && watchSessions) watchSessions = false;
    else if (args[i] == "--save" && save == null && i + 1 < args.Length) save = ColonySave.Load(args[++i]);
    else throw new ArgumentException("Usage: OniStudio.Mcp [--save path.sav] [--live] [--no-watch] [--profile play|debug|sandbox]");
}
if (profile != null && !live) throw new ArgumentException("--profile requires --live.");
var tools = new ColonyTools(save, live, profile ?? "sandbox");
string version = typeof(ColonyTools).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
string[] versions = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];
bool initialized = false;
using var lifetime = new CancellationTokenSource();
Task? watch = null;
var waits = new PendingWaits(tools, Send);
while (Console.ReadLine() is string line)
{
    JsonNode? id = null;
    object Error(int code, string message) => new { jsonrpc = "2.0", id, error = new { code, message } };
    try
    {
        var request = JsonNode.Parse(line) as JsonObject;
        id = request?["id"];
        if (request == null || request["jsonrpc"]?.ToString() != "2.0" || request["method"] is not JsonValue methodNode ||
            !methodNode.TryGetValue<string>(out var method))
        {
            Send(Error(-32600, "Invalid JSON-RPC request"));
            continue;
        }
        if (!request.ContainsKey("id"))
        {
            if (method == "notifications/cancelled" && request["params"]?["requestId"] is JsonValue cancelled)
                waits.Cancel(cancelled);
            if (method == "notifications/initialized")
            {
                initialized = true;
                if (live && watchSessions) watch ??= Live.Watch(lifetime.Token,
                    () => Send(new { jsonrpc = "2.0", method = "notifications/tools/list_changed" }));
            }
            continue;
        }
        waits.Reap();
        if (id == null || id.GetValueKind() is not (JsonValueKind.String or JsonValueKind.Number))
        {
            Send(Error(-32600, "A request ID must be a string or number."));
            continue;
        }
        if (waits.Contains(id))
        {
            Send(Error(-32600, "Request ID already has a pending wait."));
            continue;
        }
        var p = request["params"]?.AsObject() ?? new JsonObject();
        if (initialized && method == "tools/call" && p["name"]?.ToString() is string name && Live.IsWait(name))
        {
            waits.Start(id, name, p["arguments"]?.AsObject() ?? new());
            continue;
        }
        string requested = p["protocolVersion"]?.ToString() ?? "";
        object? result = method switch
        {
            "initialize" => new
            {
                protocolVersion = versions.Contains(requested) ? requested : versions[0],
                instructions = live
                    ? "Check session_status.compatible. At main_menu list_saves then load_save. In colony try colony_status, mode=layout maps and batch_orders. Where offered, compact drops null fields and precision rounds decimals. Verify outcomes after orders."
                    : "Local ONI catalog and any requested read-only save snapshot.",
                capabilities = new { tools = new { listChanged = live && watchSessions } },
                serverInfo = new { name = "oni-studio", version }
            },
            "ping" => new { },
            "tools/list" when initialized => new { tools = tools.List() },
            "tools/call" when initialized => await tools.Call(p["name"]?.ToString() ?? "", p["arguments"]?.AsObject() ?? new()),
            _ => null
        };
        Send(result == null ? Error(-32601, "Unknown method or client not initialized") : new { jsonrpc = "2.0", id, result });
    }
    catch (JsonException) { Send(Error(-32700, "Invalid JSON")); }
    catch (Exception ex) { Send(Error(-32602, ex.GetBaseException().Message)); }
}
// Piped one-shot clients close stdin after sending the request and read until EOF.
await waits.Drain();
lifetime.Cancel();
if (watch != null)
{
    try { await watch; } catch (OperationCanceledException) { }
}
static void Send(object body) => Console.WriteLine(JsonSerializer.Serialize(body));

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
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--live" && !live) live = true;
    else if (args[i] == "--no-watch" && watchSessions) watchSessions = false;
    else if (args[i] == "--save" && save == null && i + 1 < args.Length) save = ColonySave.Load(args[++i]);
    else throw new ArgumentException("Usage: OniStudio.Mcp [--save path.sav] [--live] [--no-watch]");
}
var tools = new ColonyTools(save, live);
string version = typeof(ColonyTools).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
string[] versions = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];
bool initialized = false;
using var lifetime = new CancellationTokenSource();
Task? watch = null;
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
            if (method == "notifications/initialized")
            {
                initialized = true;
                if (live && watchSessions) watch ??= Live.Watch(lifetime.Token);
            }
            continue;
        }
        var p = request["params"]?.AsObject() ?? new JsonObject();
        string requested = p["protocolVersion"]?.ToString() ?? "";
        object? result = method switch
        {
            "initialize" => new
            {
                protocolVersion = versions.Contains(requested) ? requested : versions[0],
                instructions = live
                    ? "Call session_status or wait_for_session. At main_menu use list_saves then load_save with a selected ID. In colony use observe. Confirm game outcomes after issuing orders."
                    : "Local ONI catalog and any requested read-only save snapshot.",
                capabilities = new { tools = new { } },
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
lifetime.Cancel();
if (watch != null)
{
    try { await watch; } catch (OperationCanceledException) { }
}
static void Send(object body) => Console.WriteLine(JsonSerializer.Serialize(body));

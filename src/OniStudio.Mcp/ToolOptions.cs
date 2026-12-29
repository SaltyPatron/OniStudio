using System.Text.Json;
using System.Text.Json.Nodes;

namespace OniStudio.Mcp;

internal sealed partial class ColonyTools
{
    private static readonly HashSet<string> Play = new(("session_status wait_for_session list_saves load_save new_game " +
        "new_game_status name_colony choose_setup choose_dialog printing_pod open_pod choose_print save_checkpoint " +
        "observe colony_status cluster_status pause resume speed run_for step region fluids worksite buildings materials " +
        "dig build mop sweep order_targets batch_orders cancel_order order_priority deconstruct connect_utility routes_to " +
        "move_to chores_at supplies day_reports tech_tree research critters critter_diet crops plant harvest plot plant_status " +
        "behavior skill_tree learn_skill set_priority schedules room_at circuit_at utilities_at storage_at " +
        "watch_create watch_read wait_for_watch_id watch_cancel watch_forget watch_list events wait_for_events").Split(' '));

    private static readonly HashSet<string> Sandbox = new(("set_interest set_skill_points set_skill_experience grant_skill " +
        "unlearn_skill set_attribute set_amount preview_cues play_cues stop_cues cue_status ultra_speed").Split(' '));

    private static readonly string[] BatchActions = ["dig", "build", "mop", "sweep", "order_priority", "cancel_order",
        "deconstruct", "plant", "harvest", "set_priority"];

    private readonly string _profile;
    private readonly bool _live;

    private static string Options(string name) => name switch
    {
        "dig" or "mop" or "sweep" => "width:integer height:integer",
        "build" => "toX:integer toY:integer connect:string",
        "region" or "fluids" => "mode:string precision:integer",
        "buildings" => "researchedOnly:boolean category:string",
        "tech_tree" => "availableOnly:boolean",
        "day_reports" => "day:integer lastDays:integer",
        "list_saves" => "latestOnly:boolean manualOnly:boolean query:string limit:integer",
        "supplies" => "tag:string itemsOnly:boolean",
        "behavior" => "section:string",
        "skill_tree" => "brief:boolean",
        "worksite" => "excludeStructural:boolean compact:boolean precision:integer",
        "wait_for_watch" or "wait_for_watch_id" => "includeStatus:boolean compact:boolean precision:integer",
        "colony_status" or "observe" or "watch_read" or "watch_status" or "cluster_status" or
        "watch_create" or "watch_list" or "watch_start" => "compact:boolean precision:integer",
        _ => ""
    };

    private static readonly string[] Kinds = ["Electrical", "Liquid", "Gas", "Solid", "Logic", "Tube"];

    private static string[]? Choices(string tool, string key) => (tool, key) switch
    {
        ("behavior", "section") => ["all", "work", "chore", "machines", "vitals"],
        ("region" or "fluids", "mode") => ["full", "layout"],
        ("build", "connect") or ("connect_utility", "kind") => Kinds,
        _ => null
    };

    private object OrderSchema(Capabilities? inventory)
    {
        var choices = BatchActions.Where(name => _tools.ContainsKey(name) && inventory?.Allows(name) != false).Select(name =>
        {
            var tool = _tools[name];
            var properties = tool.Required.ToDictionary(k => k, k => Schema(name, tool.Arguments[k], k));
            properties.Add("action", new { type = "string", @enum = new[] { name } });
            return new { type = "object", properties, required = properties.Keys, additionalProperties = false };
        });
        return new { type = "array", minItems = 1, maxItems = 128, items = new { oneOf = choices } };
    }

    private void Validate(string name, JsonObject args, bool nested = false)
    {
        if (!_tools.TryGetValue(name, out var tool)) throw new ArgumentException("Unknown or disabled tool.");
        if (tool.Required.Any(k => !args.ContainsKey(k))) throw new ArgumentException("Missing required arguments.");
        foreach (var (key, value) in args)
        {
            if (!tool.Arguments.TryGetValue(key, out var type) || nested && !tool.Required.Contains(key))
                throw new ArgumentException($"Unexpected {name} field {key}.");
            if (type == "array")
            {
                if (value is not JsonArray { Count: > 0 } entries || entries.Any(row => row is not JsonObject))
                    throw new ArgumentException($"Expected nonempty array of objects for {key}.");
                if (name != "batch_orders") continue;
                if (entries.Count > 128) throw new ArgumentException("At most 128 orders.");
                foreach (var entry in entries)
                {
                    var row = entry!.DeepClone().AsObject();
                    if (!row.Remove("action", out var action) || action is not JsonValue a ||
                        !a.TryGetValue<string>(out var verb) || !BatchActions.Contains(verb))
                        throw new ArgumentException("Unsupported batch action.");
                    Validate(verb, row, true);
                }
                continue;
            }
            if (value is not JsonValue v || !(type switch
            {
                "integer" => v.TryGetValue<int>(out var i) && IntegerRange(key, i),
                "number" => v.TryGetValue<double>(out var n) && double.IsFinite(n) || v.TryGetValue<int>(out _),
                "boolean" => v.TryGetValue<bool>(out _),
                _ => v.TryGetValue<string>(out var s) && s.Length is > 0 and <= 256 &&
                    (Choices(name, key)?.Contains(s) ?? true)
            })) throw new ArgumentException($"Invalid {name} field {key}.");
        }
        if (args.ContainsKey("width") != args.ContainsKey("height")) throw new ArgumentException("Supply width and height together.");
        if (name == "build" && (args.ContainsKey("toX") != args.ContainsKey("toY") ||
            args.ContainsKey("connect") && !args.ContainsKey("toX"))) throw new ArgumentException("Specify both endpoints for a line.");
        if (name == "day_reports" && args.ContainsKey("day") && args.ContainsKey("lastDays"))
            throw new ArgumentException("Choose either day or lastDays.");
        if (args.ContainsKey("precision") && args["mode"]?.ToString() == "layout")
            throw new ArgumentException("Layout omits measurements. Use full mode with precision.");
    }

    private static bool IntegerRange(string key, int i) => key switch
    {
        "width" or "height" => i is >= 1 and <= 32,
        "precision" => i is >= 0 and <= 6,
        "limit" or "lastDays" => i > 0,
        "day" => i >= 0,
        _ => true
    };

    private async Task<JsonNode> CallLive(string name, JsonObject args, CancellationToken token)
    {
        var query = args.DeepClone().AsObject();
        query.Remove("precision", out var precision);
        query.Remove("compact", out var compact);
        var reply = await Live.Call(name, query, token);
        if (name is "session_status" or "wait_for_session") reply["result"]!["profile"] = _profile;
        if (compact?.GetValue<bool>() == true || precision != null)
            Reduce(reply, compact?.GetValue<bool>() == true, precision?.GetValue<int>());
        return reply;
    }

    // Keep integer IDs, array positions and default replies exact. Clients have
    // to request rounding explicitly. It only affects the outbound MCP copy.
    internal static void Reduce(JsonNode root, bool compact, int? precision)
    {
        JsonNode? Project(JsonNode? value)
        {
            if (precision is int digits && value is JsonValue v && v.GetValueKind() == JsonValueKind.Number &&
                !v.TryGetValue<long>(out _) && v.TryGetValue<double>(out var d)) return JsonValue.Create(Math.Round(d, digits));
            if (value != null) Reduce(value, compact, precision);
            return value;
        }
        if (root is JsonObject obj)
        {
            foreach (var (key, value) in obj.ToArray())
            {
                if (compact && value == null) obj.Remove(key);
                else if (Project(value) is { } next && next != value) obj[key] = next;
            }
        }
        else if (root is JsonArray arr)
            for (int i = 0; i < arr.Count; i++)
                if (Project(arr[i]) is { } next && next != arr[i]) arr[i] = next;
    }
}

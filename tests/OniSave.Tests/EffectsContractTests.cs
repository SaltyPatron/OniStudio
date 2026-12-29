using System.Text.Json;
using System.Text.Json.Nodes;
using OniSave.Save;
using OniSave.Studio;
using OniStudio.Mcp;
using Xunit;

namespace OniSave.Tests;

public class EffectsContractTests
{
    [GameFact(save: true)]
    public async Task SnapshotSectionsExposeRealSavedFieldsAndLeaveTheBodyUnchanged()
    {
        var save = ColonySave.Load(ColonyFiles.Discover()[0].Path);
        var d = DuplicantService.GetDuplicants(save).First();
        var api = new ColonyTools(save, false);
        int id = SaveContext.GetInstanceId(d);
        async Task<JsonNode> Read(string section)
        {
            var result = JsonSerializer.SerializeToNode(await api.Call("save_dupe", new JsonObject
                { ["dupe"] = id, ["section"] = section }))!;
            Assert.Null(result["isError"]);
            var reply = JsonNode.Parse(result["content"]![0]!["text"]!.GetValue<string>())!;
            Assert.Equal(id, reply["id"]!.GetValue<int>());
            return reply["result"]!;
        }
        var skills = await Read("skills");
        Assert.Equal(DuplicantService.GetExperience(d), skills["experience"]!.GetValue<float>());
        Assert.True(DuplicantService.GetGrantedSkills(d).SetEquals(skills["grants"]!.Deserialize<string[]>()!));
        Assert.Equal(d.Components.Count, (await Read("templates")).AsArray().Count);
        Assert.NotEmpty((await Read("attributes"))["levels"]!.AsArray());
        Assert.NotEmpty((await Read("machines"))["machines"]!.AsArray());
        var bad = await api.Call("save_dupe", new JsonObject { ["dupe"] = id, ["section"] = "unsupported" });
        Assert.True(JsonSerializer.SerializeToNode(bad)!["isError"]!.GetValue<bool>());
        Assert.True(save.OriginalBody.AsSpan().SequenceEqual(save.WriteBody()));
    }

    [Fact]
    public void LiveToolsSeparateAppearanceIdentityAndPowerSwitches()
    {
        var tools = JsonSerializer.SerializeToNode(new ColonyTools(null, true).List())!.AsArray()
            .ToDictionary(t => t!["name"]!.GetValue<string>(), t => t!);
        var offline = JsonSerializer.SerializeToNode(new ColonyTools(null, false).List())!.AsArray()
            .Select(t => t!["name"]!.GetValue<string>()).ToHashSet();
        string[] reads = ["preview_cues", "cast", "cue_status", "achievement_status", "training", "behavior", "schedules",
            "cluster_status", "watch_status", "wait_for_watch", "skill_tree", "routes_to",
            "watch_list", "watch_read", "wait_for_watch_id", "booster_slots", "attribute_sources",
            "dupe_tooltips", "tooltips_at", "hover_text", "diagnostics", "notifications", "critters", "critter_diet",
            "plant_status", "circuit_at", "fluids", "thermal_at", "utilities_at", "user_actions", "storage_at", "sweeper_reach",
            "loose_at", "meal_target",
            "runtime_inventory", "registry_entries", "prefab_components", "chore_evidence", "chores_at", "diagnostic"];
        string[] writes = ["play_cues", "stop_cues", "set_amount", "set_priority", "set_attribute", "watch_start", "watch_stop",
            "learn_skill", "deconstruct", "watch_create", "watch_forget", "watch_cancel", "grant_skill", "unlearn_skill",
            "set_interest", "set_skill_experience", "set_skill_points", "set_schedule_alarms", "track_feeding",
            "cancel_order", "order_priority", "connect_utility", "mop", "sweep", "invoke_action", "storage_filter", "replace_tile",
            "relocate", "track_meals", "food_permission"];
        foreach (var name in reads.Concat(writes))
        {
            Assert.DoesNotContain(name, offline);
            Assert.Equal(reads.Contains(name), tools[name]["annotations"]!["readOnlyHint"]!.GetValue<bool>());
        }
        var schema = tools["play_cues"]["inputSchema"]!;
        Assert.Equal(new[] { "x", "y", "id", "prefab", "materials" },
            tools["replace_tile"]["inputSchema"]!["required"]!.Deserialize<string[]>());
        Assert.Equal(new[] { "x", "y", "toX", "toY" },
            tools["sweeper_reach"]["inputSchema"]!["required"]!.Deserialize<string[]>());
        Assert.Equal(new[] { "x", "y", "id", "toX", "toY" },
            tools["relocate"]["inputSchema"]!["required"]!.Deserialize<string[]>());
        Assert.Equal(new[] { "dupe", "food", "allowed" },
            tools["food_permission"]["inputSchema"]!["required"]!.Deserialize<string[]>());
        Assert.Equal("boolean", tools["track_meals"]["inputSchema"]!["properties"]!["enabled"]!["type"]!.GetValue<string>());
        Assert.Equal(1, tools["critter_diet"]["inputSchema"]!["properties"]!["critter"]!["minimum"]!.GetValue<int>());
        Assert.Equal("boolean", tools["track_feeding"]["inputSchema"]!["properties"]!["enabled"]!["type"]!.GetValue<string>());
        var priority = tools["order_priority"]["inputSchema"]!["properties"]!["priority"]!;
        Assert.Equal(1, priority["minimum"]!.GetValue<int>());
        Assert.Equal(9, priority["maximum"]!.GetValue<int>());
        Assert.Equal(new[] { "Electrical", "Liquid", "Gas", "Solid", "Logic", "Tube" },
            tools["connect_utility"]["inputSchema"]!["properties"]!["kind"]!["enum"]!.Deserialize<string[]>());
        Assert.Equal(new[] { "x", "y", "layer", "id", "index", "text", "iconName" },
            tools["invoke_action"]["inputSchema"]!["required"]!.Deserialize<string[]>());
        var search = tools["chore_evidence"]["inputSchema"]!["properties"]!;
        Assert.Equal(new[] { "lastSearch", "lastSuccessfulSearch" }, search["source"]!["enum"]!.Deserialize<string[]>());
        Assert.Equal(1, search["count"]!["minimum"]!.GetValue<int>());
        Assert.Null(tools["queue_recipe"]["inputSchema"]!["properties"]!["count"]!["minimum"]);
        Assert.True(JsonNode.DeepEquals(schema, tools["preview_cues"]["inputSchema"]));
        var cue = schema["properties"]!["cues"]!["items"]!;
        var condition = tools["watch_start"]["inputSchema"]!["properties"]!["conditions"]!["items"]!;
        Assert.Null(condition["properties"]!["action"]);
        Assert.Equal("integer", condition["properties"]!["world"]!["type"]!.GetValue<string>());
        Assert.Equal(new[] { "metric", "op", "value" }, condition["required"]!.Deserialize<string[]>());
        foreach (string field in new[] { "face", "hair", "personality" })
            Assert.Equal("string", cue["properties"]![field]!["type"]!.GetValue<string>());
        foreach (string field in new[] { "invincible", "thermal", "breath", "lifeSupport" })
            Assert.Equal("boolean", cue["properties"]![field]!["type"]!.GetValue<string>());
    }

    [Fact]
    public void WatchRulesSupportGameStatusesWithoutCueFields()
    {
        var start = JsonSerializer.SerializeToNode(new ColonyTools(null, true).List())!.AsArray()
            .Single(t => t!["name"]!.GetValue<string>() == "watch_start")!;
        var properties = start["inputSchema"]!["properties"]!["conditions"]!["items"]!["properties"]!;
        var metrics = properties["metric"]!["enum"]!.Deserialize<string[]>()!;
        foreach (var name in new[] { "cellStatus", "dupeStatus", "unreachable", "printing", "minBreath",
            "notification", "diagnostic", "dupeState", "choreAssigned", "choreComplete", "choreEnded", "cellDamage", "cellSolid", "liquidKg" })
            Assert.Contains(name, metrics);
        foreach (var name in new[] { "world", "dupe", "x", "y" })
            Assert.Equal("integer", properties[name]!["type"]!.GetValue<string>());
        foreach (var name in new[] { "layer", "statusId", "diagnosticId", "notificationType", "machine", "state" })
            Assert.Equal("string", properties[name]!["type"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[null]")]
    [InlineData("[42]")]
    [InlineData("{}")]
    public async Task MalformedPlansAreRejectedBeforeTransport(string payload)
    {
        var api = new ColonyTools(null, true);
        var args = new JsonObject { ["seed"] = 42, ["cues"] = JsonNode.Parse(payload) };
        await Assert.ThrowsAsync<ArgumentException>(() => api.Call("play_cues", args));
    }
}

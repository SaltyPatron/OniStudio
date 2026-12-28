using System.Text.Json;
using System.Text.Json.Nodes;
using OniStudio.Mcp;
using Xunit;

namespace OniSave.Tests;

public class EffectsContractTests
{
    [Fact]
    public void LiveToolsSeparateAppearanceIdentityAndPowerSwitches()
    {
        var tools = JsonSerializer.SerializeToNode(new ColonyTools(null, true).List())!.AsArray()
            .ToDictionary(t => t!["name"]!.GetValue<string>(), t => t!);
        var offline = JsonSerializer.SerializeToNode(new ColonyTools(null, false).List())!.AsArray()
            .Select(t => t!["name"]!.GetValue<string>()).ToHashSet();
        string[] reads = ["preview_cues", "cast", "cue_status", "achievement_status", "training", "behavior",
            "cluster_status", "watch_status", "wait_for_watch", "skill_tree", "routes_to",
            "dupe_tooltips", "tooltips_at", "hover_text", "diagnostics", "notifications",
            "runtime_inventory", "registry_entries", "prefab_components", "chore_evidence", "chores_at", "diagnostic"];
        string[] writes = ["play_cues", "stop_cues", "set_amount", "set_priority", "set_attribute", "watch_start", "watch_stop", "learn_skill", "deconstruct"];
        foreach (var name in reads.Concat(writes))
        {
            Assert.DoesNotContain(name, offline);
            Assert.Equal(reads.Contains(name), tools[name]["annotations"]!["readOnlyHint"]!.GetValue<bool>());
        }
        var schema = tools["play_cues"]["inputSchema"]!;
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
            "notification", "diagnostic", "dupeState" })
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

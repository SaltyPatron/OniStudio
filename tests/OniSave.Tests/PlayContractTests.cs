using System.Text.Json;
using System.Text.Json.Nodes;
using OniStudio.Live;
using OniStudio.Mcp;
using Xunit;

namespace OniSave.Tests;

public class PlayContractTests
{
    private static Dictionary<string, JsonNode> Schema(ColonyTools api, Capabilities? capabilities = null) =>
        JsonSerializer.SerializeToNode(api.Describe(capabilities))!.AsArray()
            .ToDictionary(t => t!["name"]!.GetValue<string>(), t => t!["inputSchema"]!);

    [Fact]
    public async Task ProfilesRestrictDiscoveryAndDirectCalls()
    {
        var play = new ColonyTools(null, true, "play");
        var debug = new ColonyTools(null, true, "debug");
        var sandbox = Schema(new ColonyTools(null, true));
        var normal = Schema(play);
        var diagnostic = Schema(debug);
        Assert.Throws<ArgumentException>(() => new ColonyTools(null, true, "other"));
        foreach (string tool in new[] { "set_amount", "grant_skill", "play_cues", "set_attribute", "ultra_speed" })
        {
            Assert.True(sandbox.ContainsKey(tool));
            Assert.False(normal.ContainsKey(tool) || diagnostic.ContainsKey(tool));
        }
        Assert.True(diagnostic.ContainsKey("runtime_inventory"));
        Assert.False(normal.ContainsKey("runtime_inventory"));
        Assert.False(normal.ContainsKey("watch_start"));
        Assert.True(normal.ContainsKey("watch_create"));
        Assert.True(normal.ContainsKey("schedules"));
        Assert.Equal(new[] { "x", "y" }, normal["dig"]["required"]!.Deserialize<string[]>());
        Assert.Equal(new[] { "x", "y", "prefab", "materials" }, normal["build"]["required"]!.Deserialize<string[]>());
        Assert.Equal(10, normal["batch_orders"]["properties"]!["orders"]!["items"]!["oneOf"]!.AsArray().Count);
        foreach (var tools in new[] { play, debug })
        {
            var e = await Assert.ThrowsAsync<ArgumentException>(() =>
                tools.Call("ultra_speed", new JsonObject { ["enabled"] = true }));
            Assert.Contains("disabled", e.Message);
        }
    }

    [Theory]
    [InlineData("dig", """{"x":1,"y":1,"width":2}""")]
    [InlineData("mop", """{"x":1,"y":1,"width":1,"height":33}""")]
    [InlineData("build", """{"x":1,"y":2,"prefab":"Tile","materials":"SandStone","toX":4}""")]
    [InlineData("region", """{"x":1,"y":1,"width":1,"height":1,"mode":"small"}""")]
    [InlineData("day_reports", """{"day":1,"lastDays":2}""")]
    [InlineData("behavior", """{"dupe":1,"section":"invalid"}""")]
    [InlineData("batch_orders", """{"orders":[{"action":"dig","x":1,"y":1},{"action":"ultra_speed","enabled":true}]}""")]
    [InlineData("batch_orders", """{"orders":[{"action":"dig","x":1,"y":2,"width":1,"height":1}]}""")]
    [InlineData("batch_orders", """{"orders":[{"action":"cancel_order","x":1,"y":1,"layer":"Building"}]}""")]
    public async Task InvalidRequestsNeverReachTransport(string name, string json)
    {
        var tools = new ColonyTools(null, true, "play");
        await Assert.ThrowsAsync<ArgumentException>(() => tools.Call(name, JsonNode.Parse(json)!.AsObject()));
    }

    [Fact]
    public void SessionMustMatchVersionAndSupplyEachCommand()
    {
        var api = new ColonyTools(null, true, "play");
        var root = Directory.CreateTempSubdirectory();
        string session = Guid.NewGuid().ToString("N");
        var folder = root.CreateSubdirectory(session);
        var path = Path.Combine(folder.FullName, "capabilities.json");
        try
        {
            Capabilities Read() => Capabilities.Read(root.FullName, session);
            void Write(string id, string version) => File.WriteAllText(path, JsonSerializer.Serialize(new
            {
                session = id, version, handler = Guid.NewGuid(),
                commands = new[] { "session_status", "watch_read", "dig", "observe", "resume" }
            }));
            Assert.False(Read().Allows("dig"));
            Write("other", Capabilities.Expected);
            Assert.False(Read().Matched);
            Write(session, "0.0.0");
            var incompatible = Schema(api, Read());
            Assert.True(incompatible.ContainsKey("session_status"));
            Assert.False(incompatible.ContainsKey("dig"));
            Write(session, Capabilities.Expected);
            var supported = Schema(api, Read());
            Assert.True(supported.ContainsKey("dig"));
            Assert.True(supported.ContainsKey("wait_for_watch_id"));
            Assert.False(supported.ContainsKey("watch_create"));
            Assert.False(supported.ContainsKey("schedules"));
            Assert.False(supported.ContainsKey("run_for"));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void CompactKeepsArrayPositionsAndIntegerIdentity()
    {
        var doc = JsonNode.Parse("""{"a":null,"id":9007199254740993,"values":[null,1.234567,{"x":null,"y":-2.147}]}""")!;
        ColonyTools.Reduce(doc, true, 2);
        Assert.Equal("""{"id":9007199254740993,"values":[null,1.23,{"y":-2.15}]}""", doc.ToJsonString());
    }

    [Fact]
    public void PalettePreservesCoordinatesHiddenCellsAndTwoCharacterKeys()
    {
        var grid = new Layout(10, 20, 32, 32);
        grid.Add(11, 20, null);
        for (int i = 2; i < 1024; i++) grid.Add(10 + i % 32, 20 + i / 32, new { id = i });
        var encoded = JsonSerializer.SerializeToNode(grid.Encode())!;
        Assert.Equal(2, encoded["symbolWidth"]!.GetValue<int>());
        var rows = encoded["rows"]!.Deserialize<string[]>()!;
        Assert.StartsWith("??..", rows.Last());
        for (int i = 2; i < 1024; i++)
        {
            var symbol = rows[31 - i / 32].Substring(2 * (i % 32), 2);
            Assert.Equal(i, encoded["legend"]![symbol]!["id"]!.GetValue<int>());
        }
    }
}

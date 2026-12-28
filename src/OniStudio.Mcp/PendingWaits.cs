using System.Text.Json.Nodes;

namespace OniStudio.Mcp;

// Only the stdin reader owns the dictionary. Each read-only wait can complete
// independently. Normal game commands remain in input order on the main loop.
internal sealed class PendingWaits(ColonyTools tools, Action<object> send)
{
    private readonly Dictionary<string, (Task Task, CancellationTokenSource Source)> pending = new();
    internal bool Contains(JsonNode id) => pending.ContainsKey(id.ToJsonString());

    internal void Start(JsonNode id, string name, JsonObject arguments)
    {
        if (!Live.IsWait(name)) throw new ArgumentException("Expected a read-only wait.");
        var source = new CancellationTokenSource();
        pending.Add(id.ToJsonString(), (Respond(id, name, arguments, source.Token), source));
    }

    private async Task Respond(JsonNode id, string name, JsonObject arguments, CancellationToken token)
    {
        object response;
        try
        {
            var result = await tools.Call(name, arguments, token);
            response = new { jsonrpc = "2.0", id, result };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            response = new { jsonrpc = "2.0", id, error = new { code = -32602, message = ex.GetBaseException().Message } };
        }
        if (!token.IsCancellationRequested) send(response);
    }

    internal void Cancel(JsonNode id)
    {
        if (pending.TryGetValue(id.ToJsonString(), out var wait)) wait.Source.Cancel();
    }

    internal void Reap()
    {
        foreach (var (key, wait) in pending)
        {
            if (!wait.Task.IsCompleted) continue;
            pending.Remove(key);
            wait.Source.Dispose();
            wait.Task.GetAwaiter().GetResult();
        }
    }

    internal async Task Drain()
    {
        await Task.WhenAll(pending.Values.Select(w => w.Task));
        Reap();
    }
}

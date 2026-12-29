using System;
using System.Collections.Generic;
using System.IO;

namespace OniStudio.Live;

// A delayed rename must never cause an order to be executed a second time.
// Retry only the serialized reply, at most one pending response per frame.
internal sealed class ReplyOutbox
{
    private readonly Queue<(string Path, string Json, long Expires)> pending = new();
    private readonly string folder;
    private readonly Action<string> warn;

    internal ReplyOutbox(string folder, Action<string> warn)
    {
        this.folder = folder;
        this.warn = warn;
    }

    internal void Publish(string id, string json, long expires) =>
        Write(Path.Combine(folder, id + ".reply"), json, expires, true);

    internal void Retry()
    {
        if (pending.Count == 0) return;
        var reply = pending.Dequeue();
        Write(reply.Path, reply.Json, reply.Expires, false);
    }

    private void Write(string path, string json, long expires, bool first)
    {
        string temp = path + ".tmp";
        try
        {
            File.WriteAllText(temp, json);
            File.Move(temp, path);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            if (System.DateTime.UtcNow.Ticks < expires)
            {
                pending.Enqueue((path, json, expires));
                if (first) warn("Reply delayed. Retrying delivery. " + ex.Message);
                return;
            }
            warn("Reply expired. Check actions.jsonl for the order outcome. " + ex.Message);
            try { File.Delete(temp); }
            catch (Exception cleanup) { warn("Reply cleanup failed. " + cleanup.Message); }
        }
    }
}

using OniStudio.Live;
using OniStudio.Mcp;
using Xunit;

namespace OniSave.Tests;

public sealed class LiveConnectionTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("OniStudio-transport-").FullName;
    public void Dispose() => Directory.Delete(root, true);

    [WindowsFact]
    public void RequestWakeIsScopedToOneSessionAndResetsAfterConsumption()
    {
        string session = Guid.NewGuid().ToString("N");
        Assert.False(Live.Pulse(session));
        using (var wake = new RequestPulse(session))
        {
            Assert.False(wake.Take());
            Assert.False(Live.Pulse(Guid.NewGuid().ToString("N")));
            Assert.True(Live.Pulse(session));
            Assert.True(wake.Take());
            Assert.False(wake.Take());
        }
        Assert.False(Live.Pulse(session));
    }

    [Fact]
    public void SessionRejectsAnInvalidMarkerOrMissingLease()
    {
        string marker = Path.Combine(root, "current");
        Assert.Null(Live.FindSession(root));
        File.WriteAllText(marker, "../outside");
        Assert.Null(Live.FindSession(root));
        string id = Guid.NewGuid().ToString("N");
        File.WriteAllText(marker, id);
        Assert.Null(Live.FindSession(root));
    }

    [WindowsFact]
    public void SessionRequiresAnExclusiveWindowsLease()
    {
        string id = Guid.NewGuid().ToString("N");
        File.WriteAllText(Path.Combine(root, "current"), id);
        string lease = Path.Combine(Directory.CreateDirectory(Path.Combine(root, id)).FullName, "active");
        using (File.Create(lease))
        {
            Assert.Equal(id, Live.FindSession(root));
        }
        Assert.Null(Live.FindSession(root));
    }

    [Fact]
    public async Task ReplyRenameWakesAnAlreadyRegisteredWatcher()
    {
        string id = Guid.NewGuid().ToString("N");
        string path = Path.Combine(root, id + ".reply");
        using var signal = new FileSignal(root, id + ".reply");
        var outbox = new ReplyOutbox(root, Assert.Fail);
        outbox.Publish(id, "payload", DateTime.UtcNow.AddSeconds(5).Ticks);
        Assert.True(await signal.Wait(5000));
        Assert.Equal("payload", File.ReadAllText(path));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void LockedStagingFileDelaysOnlyThatReply()
    {
        string id = Guid.NewGuid().ToString("N");
        string path = Path.Combine(root, id + ".reply");
        var messages = new List<string>();
        var outbox = new ReplyOutbox(root, messages.Add);
        long expires = DateTime.UtcNow.AddMinutes(1).Ticks;
        using (File.Create(path + ".tmp"))
        {
            outbox.Publish(id, "delayed", expires);
            Assert.False(File.Exists(path));
            outbox.Publish("other", "ready", expires);
            Assert.Equal("ready", File.ReadAllText(Path.Combine(root, "other.reply")));
            outbox.Retry();
            Assert.Single(messages);
        }
        outbox.Retry();
        Assert.Equal("delayed", File.ReadAllText(path));
        File.Delete(path);
        outbox.Retry();
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void FailedRenameRetainsTheCompleteResponseUntilRetry()
    {
        string id = Guid.NewGuid().ToString("N");
        string path = Path.Combine(root, id + ".reply");
        File.WriteAllText(path, "previous");
        var messages = new List<string>();
        var outbox = new ReplyOutbox(root, messages.Add);
        outbox.Publish(id, "next", DateTime.UtcNow.AddMinutes(1).Ticks);
        Assert.Single(messages);
        Assert.Equal("previous", File.ReadAllText(path));
        Assert.Equal("next", File.ReadAllText(path + ".tmp"));
        File.Delete(path);
        outbox.Retry();
        Assert.Equal("next", File.ReadAllText(path));
    }
}

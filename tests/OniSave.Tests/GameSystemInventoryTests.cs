using OniSave.Host;
using Xunit;

namespace OniSave.Tests;

public class GameSystemInventoryTests
{
    [GameFact]
    public void MetadataAgreesWithInstalledTypesAndEventValues()
    {
        var game = GameAssemblies.Load();
        var inventory = GameSystemInventory.Read(game.ManagedDirectory);
        foreach (var assembly in new[] { game.Game, game.Serialization })
            Assert.Contains(new SystemModule(assembly.GetName().Name!, assembly.ManifestModule.ModuleVersionId), inventory.Modules);
        var byKey = inventory.Types.ToDictionary(t => t.Key, StringComparer.Ordinal);
        Assert.Contains("diagnostic", byKey["Assembly-CSharp::TrappedDuplicantDiagnostic"].Categories);
        Assert.Contains("simulation", byKey["Assembly-CSharp::TrappedDuplicantDiagnostic"].Categories);
        Assert.Contains("stateMachine", byKey["Assembly-CSharp::IdleMonitor"].Categories);
        Assert.Contains("workable", byKey["Assembly-CSharp::Diggable"].Categories);
        Assert.Contains("component", byKey["Assembly-CSharp::Diggable"].Categories);
        Assert.DoesNotContain("workable", byKey["Assembly-CSharp::NotificationManager"].Categories);
        Assert.Contains("notificationAdded", byKey["Assembly-CSharp::NotificationManager"].Events);
        Assert.Null(inventory.Bridge);
        Assert.Null(byKey["Assembly-CSharp::IdleMonitor"].BridgeMembers);
        var hashes = game.Require("GameHashes");
        Assert.Equal(Enum.GetNames(hashes).Length, inventory.GameHashes.Count);
        foreach (string name in Enum.GetNames(hashes))
            Assert.Equal((int)hashes.GetField(name)!.GetRawConstantValue()!, inventory.GameHashes[name]);
        Assert.Throws<InvalidDataException>(() => GameSystemInventory.Read(game.ManagedDirectory, GetType().Assembly.Location));
    }

    [Fact]
    public void MissingGameAssembliesCannotProduceAnEmptyInventory()
    {
        Assert.ThrowsAny<IOException>(() => GameSystemInventory.Read(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())));
    }
}

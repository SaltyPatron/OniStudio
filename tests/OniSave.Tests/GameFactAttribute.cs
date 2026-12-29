using OniSave.Host;
using OniSave.Save;
using Xunit;

namespace OniSave.Tests;

public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Requires Windows.";
    }
}

public sealed class GameFactAttribute : FactAttribute
{
    public GameFactAttribute(bool save = false, bool mixedWorlds = false)
    {
        if (GameAssemblies.FindInstall() == null) Skip = "Requires a local ONI installation.";
        else if (save)
        {
            var first = ColonyFiles.Discover().FirstOrDefault();
            if (first == null) Skip = "Requires a local ONI colony.";
            else if (mixedWorlds)
            {
                var worlds = ColonyWorlds.Read(ColonySave.Load(first.Path));
                if (!worlds.Any(w => w.Discovered) || !worlds.Any(w => !w.Discovered))
                    Skip = "Requires a colony with discovered and undiscovered asteroids.";
            }
        }
    }
}

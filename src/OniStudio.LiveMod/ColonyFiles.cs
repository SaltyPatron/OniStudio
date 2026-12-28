using System;
using System.IO;
using Newtonsoft.Json.Linq;

namespace OniStudio.Live;

internal static class ColonyFiles
{
    internal static string Label(JObject args)
    {
        var label = args.Value<string>("name");
        if (string.IsNullOrWhiteSpace(label) || label != label.Trim() || label.EndsWith(".") ||
            label.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || label.Contains("/") || label.Contains("\\") ||
            Path.GetFileName(label) != label)
            throw new ArgumentException("Choose a single local save name without a directory.");
        return label;
    }

    internal static object Save(Game game, JObject args, bool quit)
    {
        string label = Label(args);
        if (!game.GameStarted() || !game.CanSave()) throw new InvalidOperationException("ONI cannot save yet.");
        ScreenState.RequireClear();
        string directory = Path.Combine(SaveLoader.GetSavePrefixAndCreateFolder(), label);
        if (Directory.Exists(directory) || File.Exists(directory))
            throw new IOException("A colony directory already exists. Choose a new name.");
        string path = Path.Combine(directory, label + ".sav");
        string saved = SaveLoader.Instance.Save(path);
        if (saved != path || !File.Exists(path) || SaveLoader.GetActiveSaveFilePath() != path)
            throw new IOException("ONI did not confirm this checkpoint.");
        var header = SaveGame.GetFileInfo(path);
        if (header == null || header.second.colonyGuid != SaveLoader.Instance.GameInfo.colonyGuid)
            throw new IOException("Saved colony header did not match.");
        if (quit) App.Quit();
        return new
        {
            file = Path.GetFileName(path), bytes = new FileInfo(path).Length, header.second.baseName,
            header.second.numberOfCycles, header.second.numberOfDuplicants, quitting = quit
        };
    }
}

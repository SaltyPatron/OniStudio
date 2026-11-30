using System.Globalization;

namespace OniSave.Save;

/// <summary>
/// One colony id, oldest save first. Autosaves and later names of that colony are steps.
/// A file whose originalSaveName names some other colony is a branch off that file.
/// </summary>
public sealed class ColonyLineage
{
    public required string Title { get; init; }

    public required string ColonyId { get; init; }

    public required IReadOnlyList<ColonyFile> Steps { get; init; }

    /// <summary>originalSaveName of the earliest file, when that file is not in this colony.</summary>
    public string? BranchedFrom { get; init; }

    public string Heading
    {
        get
        {
            int first = Steps[0].Cycles;
            int last = Steps[^1].Cycles;
            string span = first == last ? "cycle " + first : "cycle " + first + " -> " + last;
            string saves = Steps.Count == 1 ? "1 save" : Steps.Count + " saves";
            return Title + "    " + saves + "    " + span;
        }
    }

    public string Summary
    {
        get
        {
            if (Steps.Count == 1)
            {
                return "One snapshot of this colony. There is no later save to compare.";
            }

            bool forward = true;
            for (int i = 1; i < Steps.Count; i++)
            {
                if (Steps[i].Cycles < Steps[i - 1].Cycles)
                {
                    forward = false;
                }
            }

            if (!forward)
            {
                return "These files share a colony id, and a later file has an earlier cycle.";
            }

            int first = Steps[0].Cycles;
            int last = Steps[^1].Cycles;
            if (last > first)
            {
                return "These " + Steps.Count + " files are one colony, cycle " + first + " through " + last + ".";
            }

            return "These " + Steps.Count + " files are one colony, still cycle " + first + ", saved again as play continued.";
        }
    }

    public static string StepLabel(ColonyFile file)
    {
        string when = file.Written.ToString("HH:mm", CultureInfo.InvariantCulture);
        string auto = file.AutoSave ? "  autosave" : "";
        return when + "  cycle " + file.Cycles + "  " + Path.GetFileName(file.Path) + auto;
    }

    public static string StepHeading(ColonyFile file)
    {
        string name = Path.GetFileName(file.Path);
        string when = file.Written.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        string auto = file.AutoSave ? "    autosave" : "";
        string from = "";
        if (file.OriginalSave.Length > 0 && !file.OriginalSave.Equals(name, StringComparison.OrdinalIgnoreCase))
        {
            from = "    from " + file.OriginalSave;
        }

        return when + "    " + name + "    cycle " + file.Cycles + "    " + file.Duplicants + " duplicants" + auto + from;
    }

    public static IReadOnlyList<ColonyLineage> Group(IReadOnlyList<ColonyFile> files)
    {
        var lineages = new List<ColonyLineage>();
        foreach (IGrouping<string, ColonyFile> group in files.GroupBy(Key))
        {
            List<ColonyFile> steps = group
                .OrderBy(file => file.Written)
                .ThenBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
                .ToList();
            string title = steps.Select(file => file.BaseName).LastOrDefault(name => name.Length > 0)
                ?? Path.GetFileNameWithoutExtension(steps[^1].Path);
            string original = steps[0].OriginalSave;
            bool outside = original.Length > 0 && !steps.Any(file => Path.GetFileName(file.Path).Equals(original, StringComparison.OrdinalIgnoreCase));
            lineages.Add(new ColonyLineage
            {
                Title = title,
                ColonyId = steps[0].ColonyId,
                Steps = steps,
                BranchedFrom = outside ? original : null,
            });
        }

        return lineages
            .OrderByDescending(lineage => lineage.Steps[^1].Written)
            .ThenBy(lineage => lineage.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string Key(ColonyFile file)
    {
        return file.ColonyId.Length == 0 ? "path:" + file.Path : "id:" + file.ColonyId;
    }
}

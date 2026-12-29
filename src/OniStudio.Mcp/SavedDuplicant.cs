using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Studio;
using static OniSave.Studio.DuplicantService;

namespace OniStudio.Mcp;

internal static class SavedDuplicant
{
    public static readonly string[] Sections = ["skills", "attributes", "machines", "templates"];

    public static object Read(ColonySave save, int id, string section)
    {
        var d = GetDuplicants(save).SingleOrDefault(d => SaveContext.GetInstanceId(d) == id)
            ?? throw new ArgumentException("Unknown saved duplicant. Use save_colony to find an instance ID.");
        string model = SaveContext.GetDuplicantModel(save, d);
        object result = section switch
        {
            "skills" => Skills(save, d, model, GameCatalog.Load()),
            "attributes" => Attributes(save, d, GameCatalog.Load()),
            "machines" => Machines(save, d),
            "templates" => d.Components.Select(c => new
            {
                component = c.TypeName, parsed = c.Body is KObj,
                template = save.Templates.TryGet(c.TypeName, out var t)
                    ? t.Members.Select(m => new { m.Name, type = m.Type.Describe(), saved = (c.Body as KObj)?.Find(m.Name)?.Summarize() })
                    : null,
                tailBytes = (c.Body as KObj)?.Tail.Length, opaqueBytes = (c.Body as KBlob)?.Data.Length
            }),
            _ => throw new ArgumentException("Choose a saved duplicant section from the schema.")
        };
        return new { id, name = GetName(d), model, section, result };
    }

    private static object Skills(ColonySave save, GameObjectRecord d, string model, GameCatalog catalog)
    {
        if (catalog.SkillInfos.Count == 0) throw new InvalidOperationException("Install ONI to resolve the skill tree.");
        var traits = GetTraits(d);
        var resume = SaveContext.FindComponent(d, "MinionResume");
        var skills = catalog.GetSkillsFor(model, SaveContext.GetActiveDlcIds(save));
        var mastery = GetMasteredSkills(d);
        var grants = GetGrantedSkills(d);
        return new
        {
            traits, experience = (resume?.Find("totalExperienceGained") as KReal)?.Value,
            mastery, grants, aptitudes = GetAptitudes(d, catalog), summary = SummarizeSkills(save, d, catalog),
            missing = skills.Where(s => !mastery.Contains(s.Id)).Select(s => s.Id),
            matchingTraitDefinitions = skills.Where(s => s.GrantingTraits.Any(traits.Contains))
                .Select(s => new { skill = s.Id, traits = s.GrantingTraits.Intersect(traits) }),
            savedPriorities = (SaveContext.FindComponent(d, "ChoreConsumer")?.Find("choreGroupPriorities") as KMap)?
                .Entries.Select(p => new
                {
                    hash = ((p.Key as KObj)?.Find("hash") as KNumber)?.Signed,
                    priority = ((p.Value as KObj)?.Find("priority") as KNumber)?.Signed
                })
        };
    }

    private static object Attributes(ColonySave save, GameObjectRecord d, GameCatalog catalog)
    {
        var mods = SaveContext.FindComponent(d, "MinionModifiers");
        var bound = mods != null && save.TryBindModifiers(mods, out var tail) ? tail : null;
        return new
        {
            levels = GetAttributeLevels(d, catalog).Select(a => new { a.AttributeId, a.Level, a.Experience }),
            canBeIncapacitated = (SaveContext.FindComponent(d, "Health")?.Find("canBeIncapacitated") as KBool)?.Value,
            amounts = bound?.Amounts.Select(a => new { a.Id, value = (a.Body?.Find("value") as KReal)?.Value }),
            sicknesses = bound?.Sicknesses.Select(s => s.Id),
            effects = DuplicantModifiers.Effects(d, false)?.Items.OfType<KObj>().Select(e =>
                new { id = DuplicantModifiers.Id(e), seconds = (e.Find("timeRemaining") as KReal)?.Value }),
            immunities = DuplicantModifiers.Effects(d, true)?.Items.OfType<KObj>().Select(DuplicantModifiers.Id)
        };
    }

    private static object Machines(ColonySave save, GameObjectRecord d)
    {
        var controller = SaveContext.FindComponent(d, "StateMachineController");
        if (controller == null || !save.TryBindStateMachines(controller, out var tail))
            throw new InvalidDataException("No readable saved state machine controller.");
        return new
        {
            tail.Version,
            boosters = GetBionicBoosterSlots(save, d).Select(slot => new { slot.SlotIndex, slot.BoosterId }),
            machines = tail.Entries.Select(e => new { e.TypeName, e.State, parsed = e.Body != null,
                fields = e.Body?.Members.Select(m => m.Name) })
        };
    }
}

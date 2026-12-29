using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;

namespace OniSave.Studio;

public static class DuplicantModifiers
{
    public static IReadOnlyList<string> LiveTags { get; } = [LivePowerTags.Invincible, LivePowerTags.LifeSupport, LivePowerTags.Thermal, LivePowerTags.Breath];
    public const string BreathTag = "RecoveringBreath";

    private static KSequence? Tags(GameObjectRecord dupe, bool diet) => diet
        ? SaveContext.FindComponent(dupe, "ConsumableConsumer")?.Find("forbiddenTagSet") as KSequence
        : SaveContext.FindComponent(dupe, "KPrefabID")?.Find("serializedTags") as KSequence;

    public static bool HasDiet(GameObjectRecord dupe) => Tags(dupe, true) != null &&
        SaveContext.FindComponent(dupe, "ConsumableConsumer")?.Find("forbiddenTags") is not KSequence { Items.Count: > 0 };

    private static bool Matches(KObj obj, string id) =>
        (obj.Find("name") as KText)?.Value == id || (obj.Find("hash") as KNumber)?.Signed == ElementNames.Sdbm(id);

    public static bool HasTag(GameObjectRecord dupe, string id, bool diet) =>
        Tags(dupe, diet)?.Items.OfType<KObj>().Any(t => Matches(t, id)) == true;

    public static void SetBreathTag(ColonySave save, GameObjectRecord dupe, bool enabled) =>
        SetTag(save, dupe, BreathTag, false, enabled);

    public static void SetTag(ColonySave save, GameObjectRecord dupe, string id, bool diet, bool enabled)
    {
        if (diet && !HasDiet(dupe)) throw new SaveFormatException("Missing or legacy diet tags.");
        var set = Tags(dupe, diet) ?? throw new SaveFormatException("Missing tag set.");
        if (!enabled)
        {
            set.Items.RemoveAll(t => t is KObj obj && Matches(obj, id));
            return;
        }
        if (HasTag(dupe, id, diet)) return;
        InstalledTemplates.Ensure(save.Templates, "Tag");
        var item = InstalledTemplates.Create(save.Templates, "Tag");
        ((KText)item.Find("name")!).Value = id;
        ((KNumber)item.Find("hash")!).Bits = unchecked((uint)ElementNames.Sdbm(id));
        set.Items.Add(item);
    }

    public static KSequence? Effects(GameObjectRecord dupe, bool immunity) =>
        SaveContext.FindComponent(dupe, "Klei.AI.Effects")?.Find(immunity ? "saveLoadImmunities" : "saveLoadEffects") as KSequence;

    public static string Id(KObj entry) => ((entry.Find("effectID") ?? entry.Find("id")) as KText)?.Value ?? "";

    public static void Apply(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, string id, bool immunity, float seconds)
    {
        if (!catalog.HasEffect(id)) throw new ArgumentException("Effect ID missing from the installed game.");
        if (!immunity && (!float.IsFinite(seconds) || seconds <= 0)) throw new ArgumentOutOfRangeException(nameof(seconds));
        var set = Effects(dupe, immunity) ?? throw new SaveFormatException("Missing saved effect list.");
        var existing = set.Items.OfType<KObj>().FirstOrDefault(e => Id(e) == id);
        if (existing != null)
        {
            if (!immunity) ((KReal)existing.Find("timeRemaining")!).Value = seconds;
            return;
        }
        string type = immunity ? "Klei.AI.Effects+SaveLoadImmunities" : "Klei.AI.Effects+SaveLoadEffect";
        InstalledTemplates.Ensure(save.Templates, type);
        var item = InstalledTemplates.Create(save.Templates, type);
        ((KText)item.Find(immunity ? "effectID" : "id")!).Value = id;
        if (immunity) ((KText)item.Find("giverID")!).Value = "OniStudio";
        else ((KReal)item.Find("timeRemaining")!).Value = seconds;
        if (item.Find("saved") is KBool saved) saved.Value = true;
        set.Items.Add(item);
    }
}

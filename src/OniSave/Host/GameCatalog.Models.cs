namespace OniSave.Host;

public sealed partial class GameCatalog
{
    public readonly record struct EnumMember(string Name, int Value);

    public readonly record struct MachineInfo(string TypeName, string Label, IReadOnlyList<string> States);

    public readonly record struct TraitInfo(
        string Id,
        string Group,
        string Label,
        IReadOnlyList<string>? RequiredDlcIds = null,
        IReadOnlyList<string>? ForbiddenDlcIds = null);

    public readonly record struct PrefabInfo(string Id, string Category, string? AnimName = null);

    public readonly record struct SkillInfo(
        string Id,
        string SkillGroup,
        string Hat,
        int Tier,
        string RequiredDuplicantModel,
        IReadOnlyList<string> RequiredDlcIds,
        IReadOnlyList<string> ForbiddenDlcIds,
        bool Deprecated);

    public readonly record struct PersonalityInfo(
        string Id,
        string Name,
        string Gender,
        string Model,
        string RequiredDlcId,
        string StressTrait,
        string JoyTrait,
        string CongenitalTrait,
        int HeadShape,
        int Mouth,
        int SpeechMouth,
        int Neck,
        int Eyes,
        int Hair,
        int Body,
        int Belt,
        int Cuff,
        int Foot,
        int Hand,
        int Pelvis,
        int Leg,
        int LegSkin,
        int ArmSkin,
        bool ValidStarter,
        bool Disabled);

    public readonly record struct ClothingInfo(
        string Id,
        string AnimFile,
        string OutfitType,
        string Category);

    public readonly record struct GeyserTypeSpec(
        string Id,
        int ElementHash,
        float TemperatureK,
        float MinRatePerCycle,
        float MaxRatePerCycle,
        float MaxPressure,
        float MinIterationLength,
        float MaxIterationLength,
        float MinIterationPercent,
        float MaxIterationPercent,
        float MinYearLength,
        float MaxYearLength,
        float MinYearPercent,
        float MaxYearPercent);
}

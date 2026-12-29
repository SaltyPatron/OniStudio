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

    public sealed record Nutrition(float Kcal, int Quality, bool Cooked, bool CanRot, float SpoilSeconds, float PreserveK, float RotK, string[] RequiredDlc, string[] ForbiddenDlc);
    public sealed record BuildingSize(int Width, int Height);
    public sealed record RecipeSlot(string[] Choices, float? Amount);
    public sealed record ItemRecipe(string? Station, RecipeSlot[] Inputs, float? Yield);
    public sealed record MedicalUse(string? Station, string? Effect, string[] Cures);
    public sealed record EquipmentSpec(string Slot, string Element, float Mass, float? OxygenCapacityKg = null);
    public sealed record UnitSpec(float KgPerUnit, bool Counted);
    public sealed record BankSpec(string Component, float ChargeJ, float Health, float LastDrawSeconds, float? LifetimeSeconds, float? SelfChargeW, float? MassOnLoadKg);
    public readonly record struct PrefabInfo(string Id, string Category, string? AnimName = null,
        Nutrition? Food = null, MedicalUse? Medical = null, string[]? Groups = null, string[]? UsedIn = null, ItemRecipe[]? Recipes = null, string[]? ResourceTags = null, string? Material = null, EquipmentSpec? Equipment = null, UnitSpec? Units = null, BankSpec? Bank = null)
    {
        public bool InGroup(string group) => Category == group || Groups?.Contains(group) == true;
    }

    public readonly record struct SkillInfo(
        string Id,
        string SkillGroup,
        string Hat,
        int Tier,
        string RequiredDuplicantModel,
        IReadOnlyList<string> RequiredDlcIds,
        IReadOnlyList<string> ForbiddenDlcIds,
        bool Deprecated)
    {
        public string[] PriorSkills { get; init; } = [];
        public string[] GrantingTraits { get; init; } = [];
        public string[]? BaseGamePriorSkills { get; init; }
    }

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

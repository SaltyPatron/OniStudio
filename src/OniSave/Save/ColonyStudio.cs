using OniSave.Format;
using OniSave.Host;
using OniSave.Sim;
using OniSave.Studio;

namespace OniSave.Save;

/// <summary>
/// Thin compatibility façade delegating to the modular services in <c>OniSave.Studio</c>
/// (<see cref="DuplicantService"/>, <see cref="InventoryService"/>, <see cref="GeyserService"/>,
/// <see cref="ScheduleService"/>, <see cref="WorldMaintenanceService"/>, <see cref="SaveContext"/>).
/// </summary>
public static class ColonyStudio
{
    public static IReadOnlyList<GameObjectRecord> GetDuplicants(ColonySave save) => DuplicantService.GetDuplicants(save);
    public static string GetDuplicantModel(ColonySave save, GameObjectRecord dupe) => SaveContext.GetDuplicantModel(save, dupe);
    public static void RetargetObjectStateMachines(ColonySave save, GameObjectRecord record, int oldInstanceId, int newInstanceId) => DuplicantService.RetargetObjectStateMachines(save, record, oldInstanceId, newInstanceId);
    public static void EnsureValidDuplicantStateMachines(ColonySave save, GameObjectRecord dupe) => DuplicantService.EnsureValidStateMachines(save, dupe);
    public static void HealInvalidPersonalities(ColonySave save) => DuplicantService.HealAllDuplicants(save);

    public static GameObjectRecord? SpawnNewDuplicant(ColonySave save, GameCatalog catalog, string? personalityId = null, bool makeSuper = false, string? preferredModel = null) =>
        DuplicantService.SpawnNewDuplicant(save, catalog, personalityId, makeSuper, preferredModel);
    public static bool DeleteDuplicant(ColonySave save, GameObjectRecord dupe) => DuplicantService.DeleteDuplicant(save, dupe);
    public static KObj? FindComponent(GameObjectRecord record, string typeName) => SaveContext.FindComponent(record, typeName);
    public static string GetDuplicantName(GameObjectRecord dupe) => DuplicantService.GetName(dupe);
    public static void SetDuplicantName(GameObjectRecord dupe, string name) => DuplicantService.SetName(dupe, name);
    public static string GetDuplicantGender(GameObjectRecord dupe) => DuplicantService.GetGender(dupe);
    public static void SetDuplicantGender(GameObjectRecord dupe, string gender) => DuplicantService.SetGender(dupe, gender);
    public static string GetDuplicantPersonality(GameObjectRecord dupe, GameCatalog catalog) => DuplicantService.GetPersonality(dupe, catalog);
    public static void SetDuplicantPersonality(GameObjectRecord dupe, string personality, GameCatalog? catalog = null) => DuplicantService.SetPersonality(dupe, personality, catalog);
    public static string GetDuplicantRole(GameObjectRecord dupe) => DuplicantService.GetRole(dupe);
    public static void SetDuplicantRole(GameObjectRecord dupe, string role) => DuplicantService.SetRole(dupe, role);
    public static string GetDuplicantHat(GameObjectRecord dupe) => DuplicantService.GetHat(dupe);
    public static void SetDuplicantHat(GameObjectRecord dupe, string? hat) => DuplicantService.SetHat(dupe, hat);
    public static float GetDuplicantExperience(GameObjectRecord dupe) => DuplicantService.GetExperience(dupe);
    public static void SetDuplicantExperience(GameObjectRecord dupe, float experience) => DuplicantService.SetExperience(dupe, experience);
    public static List<DuplicantAttrRow> GetAttributeLevels(GameObjectRecord dupe, GameCatalog catalog) => DuplicantService.GetAttributeLevels(dupe, catalog);
    public static void SetAllAttributes(GameObjectRecord dupe, int level, float experience = 0f) => DuplicantService.SetAllAttributes(dupe, level, experience);
    public static List<string> GetTraits(GameObjectRecord dupe) => DuplicantService.GetTraits(dupe);
    public static void AddTrait(GameObjectRecord dupe, string traitId) => DuplicantService.AddTrait(dupe, traitId);
    public static void RemoveTrait(GameObjectRecord dupe, string traitId) => DuplicantService.RemoveTrait(dupe, traitId);
    public static HashSet<string> GetMasteredSkills(GameObjectRecord dupe) => DuplicantService.GetMasteredSkills(dupe);
    public static void SetSkillMastered(GameObjectRecord dupe, string skillId, bool mastered) => DuplicantService.SetSkillMastered(dupe, skillId, mastered);
    public static void SetSkillState(GameObjectRecord dupe, string skillId, SkillAcquisition state) => DuplicantService.SetSkillState(dupe, skillId, state);
    public static int MasterAllSkills(ColonySave save, GameObjectRecord dupe, GameCatalog catalog) => DuplicantService.MasterAllValidSkills(save, dupe, catalog);
    public static HashSet<string> GetInterests(GameObjectRecord dupe, GameCatalog catalog) => DuplicantService.GetInterests(dupe, catalog);
    public static void SetInterest(GameObjectRecord dupe, string skillGroup, float aptitude) => DuplicantService.SetInterest(dupe, skillGroup, aptitude);
    public static void GrantAllInterests(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, float aptitude = 5f) => DuplicantService.GrantAllInterests(save, dupe, catalog, aptitude);
    public static void HealAndDestress(ColonySave save, GameObjectRecord dupe) => DuplicantService.HealAndDestress(save, dupe);
    public static void RemoveBadTraits(GameObjectRecord dupe, GameCatalog catalog) => DuplicantService.RemoveBadTraits(dupe, catalog);
    public static void ApplySurvivalSettings(ColonySave save, GameObjectRecord dupe) => DuplicantService.ApplySurvivalSettings(save, dupe);
    public static void ApplySuperSaiyanMeepAppearance(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, bool glowAura = true) => DuplicantService.ApplySuperSaiyanMeepAppearance(save, dupe, catalog, glowAura);
    public static void MakeSuperSaiyanMeep(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, int attributeLevel = 1000) => DuplicantService.MakeSuperSaiyanMeep(save, dupe, catalog, attributeLevel);
    public static GameObjectRecord? SpawnSuperSaiyanMeep(ColonySave save, GameCatalog catalog) => DuplicantService.SpawnSuperSaiyanMeep(save, catalog);
    public static void MakeSuperDuplicant(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, int attributeLevel = 1000) => DuplicantService.MakeSuperDuplicant(save, dupe, catalog, attributeLevel);

    public static List<StoredItem> GetPocketItems(ColonySave save, GameObjectRecord owner) => InventoryService.GetPocketItems(save, owner);
    public static (int ElementHash, float Units, float Temperature) ReadPrimaryElement(GameObjectRecord record) => InventoryService.ReadPrimaryElement(record);
    public static void WritePrimaryElement(GameObjectRecord record, int? elementHash, float? mass, float? temperature, bool clearDisease = true) => InventoryService.WritePrimaryElement(record, elementHash, mass, temperature, clearDisease);
    public static IReadOnlyList<string> GetSpawnablePrefabs(ColonySave save, ElementCatalog elements, GameCatalog? catalog = null) => InventoryService.GetSpawnablePrefabs(save, elements, catalog);
    public static GameObjectRecord? CreateItemInstance(ColonySave save, ElementCatalog elements, string tagOrElement, float mass, float temperatureKelvin, float x, float y) => InventoryService.CreateItemInstance(save, elements, tagOrElement, mass, temperatureKelvin, x, y);
    public static bool SpawnToPockets(ColonySave save, ElementCatalog elements, GameObjectRecord owner, string tagOrElement, float mass, float temperatureKelvin, int count = 1) => InventoryService.SpawnToPockets(save, elements, owner, tagOrElement, mass, temperatureKelvin, count);
    public static bool SpawnToWorld(ColonySave save, ElementCatalog elements, string tagOrElement, float mass, float temperatureKelvin, float x, float y, int count = 1) => InventoryService.SpawnToWorld(save, elements, tagOrElement, mass, temperatureKelvin, x, y, count);
    public static string ResolveSpawnTag(ColonySave save, ElementCatalog elements, string tagOrElement) => InventoryService.ResolveSpawnTag(save, elements, tagOrElement);
    public static (int ConsolidatedGroups, int RemovedObjects) ConsolidateWorldDebris(ColonySave save) => InventoryService.ConsolidateWorldDebris(save);

    public static KObj? GetSaveGameComponent(ColonySave save, string componentName) => SaveContext.GetSaveGameComponent(save, componentName);
    public static bool GetSandboxEnabled(ColonySave save) => WorldMaintenanceService.GetSandboxEnabled(save);
    public static void SetSandboxEnabled(ColonySave save, bool enabled) => WorldMaintenanceService.SetSandboxEnabled(save, enabled);
    public static bool ReadyPrintingPod(ColonySave save) => WorldMaintenanceService.ReadyPrintingPod(save);
    public static int UnlockAllResearch(ColonySave save, GameCatalog catalog) => WorldMaintenanceService.UnlockAllResearch(save, catalog);
    public static int RevealMap(ColonySave save, byte visibility = 255) => WorldMaintenanceService.RevealMap(save, visibility);
    public static void RevealCellsAround(ColonySave save, int worldX, int worldY, int radius = 4) => WorldMaintenanceService.RevealCellsAround(save, worldX, worldY, radius);
    public static int SandboxFlattenWorld(SimGrid grid, ColonyWorld world, CellBrush interiorBrush, int borderThickness = 3) => WorldMaintenanceService.SandboxFlattenWorld(grid, world, interiorBrush, borderThickness);
    public static int CoolAndRepairAllBuildings(ColonySave save, float targetTempKelvin = 293.15f) => WorldMaintenanceService.CoolAndRepairAllBuildings(save, targetTempKelvin);
    public static int ChargeAllBatteries(ColonySave save) => WorldMaintenanceService.ChargeAllBatteries(save);
    public static int TameAndCareAllCritters(ColonySave save) => WorldMaintenanceService.TameAndCareAllCritters(save);
    public static List<(string Key, string Value)> GetCustomGameSettings(ColonySave save) => WorldMaintenanceService.GetCustomGameSettings(save);
    public static void SetCustomGameSetting(ColonySave save, string key, string value) => WorldMaintenanceService.SetCustomGameSetting(save, key, value);

    public static List<GeyserRecord> GetGeysers(ColonySave save, GameCatalog catalog) => GeyserService.GetGeysers(save, catalog);
    public static void ApplyGeyserEdit(ColonySave save, GeyserRecord record, GameCatalog catalog, string newTypeId, bool uncovered, float rateRoll, float iterPctRoll, float yearPctRoll) => GeyserService.ApplyEdit(save, record, catalog, newTypeId, uncovered, rateRoll, iterPctRoll, yearPctRoll);
    public static bool SpawnGeyser(ColonySave save, GameCatalog catalog, string typeId, int x, int y) => GeyserService.SpawnGeyser(save, catalog, typeId, x, y);

    public static List<(string ChoreGroupId, int Priority)> GetChorePriorities(GameObjectRecord dupe, GameCatalog catalog) => ScheduleService.GetChorePriorities(dupe, catalog);
    public static void SetChorePriority(GameObjectRecord dupe, string choreGroupId, int priority) => ScheduleService.SetChorePriority(dupe, choreGroupId, priority);
    public static void SetAllPriorities(ColonySave save, GameCatalog catalog, int priority) => ScheduleService.SetAllPriorities(save, catalog, priority);
    public static int AutoOptimizePriorities(ColonySave save, GameCatalog catalog) => ScheduleService.AutoOptimizePriorities(save, catalog);
    public static void AssignDuplicantToLeastLoadedSchedule(ColonySave save, int dupeInstanceId, bool isBionic = false) => ScheduleService.AssignDuplicantToLeastLoadedSchedule(save, dupeInstanceId, isBionic);
    public static void RemoveDuplicantFromSchedules(ColonySave save, int dupeInstanceId) => ScheduleService.RemoveDuplicantFromSchedules(save, dupeInstanceId);
    public static List<ScheduleSummary> GetSchedules(ColonySave save) => ScheduleService.GetSchedules(save);
    public static bool SetScheduleAlarm(KObj schedule, bool enabled) => ScheduleService.SetScheduleAlarm(schedule, enabled);
    public static int SetAllScheduleAlarms(ColonySave save, bool enabled) => ScheduleService.SetAllScheduleAlarms(save, enabled);
    public static int StaggerSchedules(ColonySave save, int shiftCount, ShiftPattern pattern) => ScheduleService.StaggerSchedules(save, shiftCount, pattern);
    public static int StaggerSchedules(ColonySave save, int shiftCount, bool marathonMode = false) => ScheduleService.StaggerSchedules(save, shiftCount, marathonMode);
}

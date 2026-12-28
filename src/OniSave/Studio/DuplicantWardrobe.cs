using OniSave.Format;
using OniSave.Host;
using OniSave.Save;

namespace OniSave.Studio;

public enum SuperOutfit { Keep, Cobalt, Blue, Gold, Atmo }

public static partial class DuplicantService
{
    // Presets select resource IDs. The installed BlueprintProvider owns the slot and animation.
    public static IReadOnlyList<GameCatalog.ClothingInfo> OutfitPieces(GameCatalog catalog, SuperOutfit outfit)
    {
        string[] ids = outfit switch
        {
            SuperOutfit.Keep => [],
            SuperOutfit.Cobalt => ["ShoesBasicWhite", "PantsVelourBlue", "GlovesLongWhite", "TopRaglanCobalt"],
            SuperOutfit.Blue => ["ShoesBasicWhite", "PantsVelourBlue", "GlovesLongWhite", "TopStandardBlue"],
            SuperOutfit.Gold => ["ShoesBasicBlack", "BottomBasicBlack", "GlovesStandardGold", "TopStandardYellow"],
            SuperOutfit.Atmo => ["AtmoShoesBasicYellow", "AtmoBeltBasicGold", "AtmoGlovesWhite", "AtmoSuitMultiBlueGreyBlack", "AtmoHelmetSparkleBlue"],
            _ => throw new ArgumentOutOfRangeException(nameof(outfit))
        };
        return ids.Select(id => catalog.TryGetClothing(id, out var piece) ? piece :
            throw new InvalidOperationException($"The installed wardrobe lacks {id}.")).ToArray();
    }

    private static int EnumValue(KMap map, string name) =>
        Convert.ToInt32(Enum.Parse(GameAssemblies.Load().Require(map.KeyType?.Name
            ?? throw new SaveFormatException("Missing wardrobe key type.")), name));

    private static KValue? Entry(KMap map, string name)
    {
        int value = EnumValue(map, name);
        return map.Entries.FirstOrDefault(p => p.Key is KEnum key && key.Value == value)?.Value;
    }

    private static KSequence? OutfitList(KObj wardrobe, string outfit)
    {
        // ONI migrates this list over the dictionary when loading legacy saves.
        if (outfit == "Clothing" && wardrobe.Find("clothingItems") is KSequence { Items.Count: > 0 } legacy)
            return legacy;
        return wardrobe.Find("customOutfitItems") is KMap map ? Entry(map, outfit) as KSequence : null;
    }

    private static KText? ClothingId(KObj item) => (item.Find("guid") as KObj)?.Find("Guid") as KText;

    public static IReadOnlyList<GameCatalog.ClothingInfo> GetOutfit(GameObjectRecord dupe, GameCatalog catalog, string outfit)
    {
        if (SaveContext.FindComponent(dupe, "WearableAccessorizer") is not KObj wardrobe ||
            OutfitList(wardrobe, outfit) is not KSequence list) return [];
        List<GameCatalog.ClothingInfo> pieces = [];
        foreach (var item in list.Items.OfType<KObj>())
            if (ClothingId(item)?.Value is string id && catalog.TryGetClothing(id, out var piece) && piece.OutfitType == outfit)
                pieces.Add(piece);
        return pieces;
    }

    public static string GetOutfitItem(GameObjectRecord dupe, string category, GameCatalog catalog)
    {
        var slot = catalog.ClothingItems.FirstOrDefault(c => c.Category == category);
        return string.IsNullOrEmpty(slot.OutfitType) ? "" :
            GetOutfit(dupe, catalog, slot.OutfitType).FirstOrDefault(c => c.Category == category).Id ?? "";
    }

    public static void SetOutfitItem(ColonySave save, GameObjectRecord dupe, string category, string clothingId, GameCatalog catalog)
    {
        if (!catalog.TryGetClothing(clothingId, out var piece) || piece.Category != category)
            throw new ArgumentException($"The installed wardrobe does not list {clothingId} in {category}.");
        ApplyPieces(save, dupe, catalog, [piece]);
    }

    public static void Dress(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, SuperOutfit outfit) =>
        ApplyPieces(save, dupe, catalog, OutfitPieces(catalog, outfit));

    private static void ApplyPieces(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, IReadOnlyList<GameCatalog.ClothingInfo> pieces)
    {
        if (pieces.Count == 0) return;
        string outfit = pieces[0].OutfitType;
        if (pieces.Any(p => p.OutfitType != outfit || string.IsNullOrEmpty(p.AnimFile)))
            throw new InvalidOperationException("Invalid clothing collection in the installed catalog.");
        var wardrobe = SaveContext.FindComponent(dupe, "WearableAccessorizer")
            ?? throw new SaveFormatException("This duplicant has no wardrobe.");
        var list = OutfitList(wardrobe, outfit);
        List<Action> commit = [];
        if (list == null)
        {
            if (wardrobe.Find("customOutfitItems") is not KMap { KeyType: { } kt, ValueType: { } vt } map ||
                Entry(map, outfit) != null ||
                !ValueBlank.TryCreate(kt, save.Templates, out var k) || k is not KEnum key ||
                !ValueBlank.TryCreate(vt, save.Templates, out var v) || v is not KSequence created)
                throw new SaveFormatException($"Cannot create the {outfit} outfit in this save.");
            key.Value = EnumValue(map, outfit);
            list = created;
            commit.Add(() => map.Entries.Add(new KPair { Key = key, Value = created }));
        }

        // CustomSuit includes the physical suit build. Only edit a skin when the active
        // animations identify this particular type of suit. Keep the base build intact.
        var active = wardrobe.Find("wearables") is KMap wearables
            ? Entry(wearables, outfit == "Clothing" ? "CustomClothing" : "CustomSuit") as KObj : null;
        var anims = active?.Find("animNames") as KSequence;
        if (outfit != "Clothing" && anims != null && !catalog.ClothingItems.Any(c =>
            c.OutfitType == outfit && anims.Items.OfType<KText>().Any(a => a.Value == c.AnimFile))) anims = null;

        foreach (var piece in pieces)
        {
            bool SameSlot(GameCatalog.ClothingInfo c) => c.OutfitType == outfit && c.Category == piece.Category;
            var refs = list.Items.OfType<KObj>().Select(ClothingId).OfType<KText>()
                .Where(t => t.Value != null && catalog.TryGetClothing(t.Value, out var c) && SameSlot(c)).ToList();
            if (refs.Count == 0)
            {
                if (list.ItemType?.Name is string type && !save.Templates.TryGet(type, out _))
                {
                    var game = GameAssemblies.Load();
                    var resource = game.Require("ResourceRef`1").MakeGenericType(game.Require("Database.ClothingItemResource"));
                    if (type != resource.FullName) throw new SaveFormatException($"Unrecognized clothing resource type {type}.");
                    InstalledTemplates.Ensure(save.Templates, type, "ResourceGuid");
                }
                if (list.ItemType == null || !ValueBlank.TryCreate(list.ItemType, save.Templates, out var item)
                    || item is not KObj obj || ClothingId(obj) is not KText id)
                    throw new SaveFormatException($"Missing resource reference template for {piece.Id}.");
                refs.Add(id);
                commit.Add(() => list.Items.Add(item));
            }
            foreach (var id in refs) commit.Add(() => id.Value = piece.Id);
            if (anims == null) continue;
            var names = catalog.ClothingItems.Where(SameSlot).Select(c => c.AnimFile).ToHashSet();
            var matches = anims.Items.OfType<KText>().Where(t => t.Value != null && names.Contains(t.Value)).ToList();
            if (matches.Count == 0) commit.Add(() => anims.Items.Add(new KText { Value = piece.AnimFile }));
            foreach (var match in matches) commit.Add(() => match.Value = piece.AnimFile);
        }
        // For never-dressed minions let ONI construct the CustomClothing wearable
        // (including the game's build override priority) in its OnDeserialized migration.
        if (outfit == "Clothing" && active == null && wardrobe.Find("clothingItems") is KSequence legacy && legacy != list)
            commit.Add(() => legacy.Items.AddRange(list.Items));
        if (wardrobe.Find("customOutfitItems") is KMap outfits && Entry(outfits, outfit) is KSequence stored && stored != list)
            commit.Add(() => { stored.Items.Clear(); stored.Items.AddRange(list.Items); });
        foreach (var apply in commit) apply();
    }
}

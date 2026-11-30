using System.Globalization;
using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;

namespace OniSave.Studio;

public sealed class DuplicantAttrRow
{
    public required KObj Node { get; init; }

    public required string AttributeId { get; init; }

    public required string DisplayName { get; init; }

    public int Level
    {
        get => (Node.Find("level") as KNumber)?.Signed is long v ? (int)v : 0;
        set
        {
            if (Node.Find("level") is KNumber num)
            {
                num.Bits = unchecked((uint)value);
            }
        }
    }

    public float Experience
    {
        get => (Node.Find("experience") as KReal)?.Value is double v ? (float)v : 0f;
        set
        {
            if (Node.Find("experience") is KReal real)
            {
                real.Value = value;
            }
        }
    }
}

public sealed class DuplicantVitalRow
{
    public required ModifierEntry Entry { get; init; }

    public required string Id { get; init; }

    public float RawValue
    {
        get => (Entry.Body?.Find("value") as KReal)?.Value is double v ? (float)v : 0f;
        set
        {
            if (Entry.Body?.Find("value") is KReal real)
            {
                real.Value = value;
            }
        }
    }
}

/// <summary>
/// Duplicant operations strictly driven by <see cref="GameCatalog"/> metadata from the player's local ONI install.
/// Supports both organic (<c>Minion</c>) and bionic (<c>BionicMinion</c>) duplicants and validates skills, traits,
/// effects, and personalities against the save's active DLCs to prevent <c>OnSpawn()</c> crashes.
/// </summary>
public static class DuplicantService
{
    private static readonly byte[] MasterTargetMarker =
    [
        0x0C, 0x00, 0x00, 0x00,
        (byte)'m', (byte)'a', (byte)'s', (byte)'t', (byte)'e', (byte)'r',
        (byte)'T', (byte)'a', (byte)'r', (byte)'g', (byte)'e', (byte)'t',
    ];

    public static IReadOnlyList<GameObjectRecord> GetDuplicants(ColonySave save) =>
        save.Body.Groups
            .Where(g => g.Name is SaveContext.OrganicModel or SaveContext.BionicModel)
            .SelectMany(g => g.Objects)
            .ToList();

    public static string GetName(GameObjectRecord dupe) =>
        (SaveContext.FindComponent(dupe, "MinionIdentity")?.Find("name") as KText)?.Value ?? "Duplicant";

    public static void SetName(GameObjectRecord dupe, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        if (SaveContext.FindComponent(dupe, "MinionIdentity")?.Find("name") is KText text)
        {
            text.Value = name.Trim();
        }
    }

    public static string GetGender(GameObjectRecord dupe) =>
        (SaveContext.FindComponent(dupe, "MinionIdentity")?.Find("gender") as KText)?.Value ?? "MALE";

    public static void SetGender(GameObjectRecord dupe, string gender)
    {
        if (string.IsNullOrWhiteSpace(gender)) return;
        KObj? identity = SaveContext.FindComponent(dupe, "MinionIdentity");
        string trimmed = gender.Trim().ToUpperInvariant();
        if (identity?.Find("gender") is KText g) g.Value = trimmed;
        if (identity?.Find("genderStringKey") is KText gk) gk.Value = trimmed;
    }

    public static string GetPersonality(GameObjectRecord dupe, GameCatalog catalog)
    {
        KObj? identity = SaveContext.FindComponent(dupe, "MinionIdentity");
        if (identity?.Find("personalityResourceId") is KObj hs && hs.Find("hash") is KNumber num)
        {
            int hash = (int)num.Signed;
            foreach (GameCatalog.PersonalityInfo p in catalog.PersonalitySpecs)
            {
                if (ElementNames.Sdbm(p.Id) == hash)
                {
                    return p.Id;
                }
            }

            foreach (string p in catalog.Personalities)
            {
                if (ElementNames.Sdbm(p) == hash)
                {
                    return p;
                }
            }
        }

        return (identity?.Find("nameStringKey") as KText)?.Value ?? "MEEP";
    }

    /// <summary>
    /// Applies a real <see cref="GameCatalog.PersonalityInfo"/> extracted from ONI's <c>Personalities</c> CSV
    /// onto <c>MinionIdentity</c> and every matching <c>Accessorizer</c> slot (organic or bionic).
    /// </summary>
    public static void SetPersonality(GameObjectRecord dupe, string personalityId, GameCatalog? catalog = null)
    {
        if (string.IsNullOrWhiteSpace(personalityId)) return;
        catalog ??= GameCatalog.Load();
        string normalized = personalityId.Trim().ToUpperInvariant();
        if (!catalog.TryGetPersonality(normalized, out GameCatalog.PersonalityInfo spec))
        {
            if (!catalog.TryGetPersonality("MEEP", out spec))
            {
                return;
            }
        }

        KObj? identity = SaveContext.FindComponent(dupe, "MinionIdentity");
        if (identity?.Find("nameStringKey") is KText key)
        {
            key.Value = spec.Id;
        }

        if (identity?.Find("personalityResourceId") is KObj hs && hs.Find("hash") is KNumber num)
        {
            num.Bits = unchecked((uint)ElementNames.Sdbm(spec.Id));
        }

        SetGender(dupe, spec.Gender);
        ApplyAccessorySpec(dupe, spec, hairOverride: null);
    }

    /// <summary>
    /// Writes exact <c>Accessorizer.accessories</c> slot GUIDs from Klei's <see cref="GameCatalog.PersonalityInfo"/>.
    /// Optional <paramref name="hairOverride"/> allows grafting another personality's hair (e.g. Nikola's hair onto Meep).
    /// </summary>
    public static void ApplyAccessorySpec(GameObjectRecord dupe, GameCatalog.PersonalityInfo spec, int? hairOverride = null)
    {
        if (SaveContext.FindComponent(dupe, "Accessorizer") is not KObj acc || acc.Find("accessories") is not KSequence accList)
        {
            return;
        }

        int hair = hairOverride ?? spec.Hair;
        foreach (KObj resRef in accList.Items.OfType<KObj>())
        {
            if (resRef.Find("guid") is not KObj guidObj || guidObj.Find("Guid") is not KText guidText || string.IsNullOrEmpty(guidText.Value))
            {
                continue;
            }

            string g = guidText.Value;
            if (g.StartsWith("Root.Accessories.eyes_", StringComparison.Ordinal))
            {
                guidText.Value = FormatAccessory("eyes", spec.Eyes);
            }
            else if (g.StartsWith("Root.Accessories.hair_always_", StringComparison.Ordinal))
            {
                guidText.Value = FormatAccessory("hair_always", hair);
            }
            else if (g.StartsWith("Root.Accessories.hair_", StringComparison.Ordinal))
            {
                guidText.Value = FormatAccessory("hair", hair);
            }
            else if (g.StartsWith("Root.Accessories.hat_hair_", StringComparison.Ordinal))
            {
                guidText.Value = FormatAccessory("hat_hair", hair);
            }
            else if (g.StartsWith("Root.Accessories.headshape_", StringComparison.Ordinal))
            {
                guidText.Value = FormatAccessory("headshape", spec.HeadShape);
            }
            else if (g.StartsWith("Root.Accessories.mouth_", StringComparison.Ordinal))
            {
                guidText.Value = FormatAccessory("mouth", spec.Mouth);
            }
            else if (g.StartsWith("Root.Accessories.torso_", StringComparison.Ordinal))
            {
                guidText.Value = FormatAccessory("torso", spec.Body);
            }
            else if (g.StartsWith("Root.Accessories.body_", StringComparison.Ordinal))
            {
                guidText.Value = FormatAccessory("body", spec.Body);
            }
            else if (g.StartsWith("Root.Accessories.arm_sleeve_", StringComparison.Ordinal))
            {
                guidText.Value = FormatAccessory("arm_sleeve", spec.Body);
            }
            else if (g.StartsWith("Root.Accessories.arm_lower_sleeve_", StringComparison.Ordinal))
            {
                guidText.Value = FormatAccessory("arm_lower_sleeve", spec.Body);
            }
            else if (g.StartsWith("Root.Accessories.arm_lower_", StringComparison.Ordinal))
            {
                guidText.Value = FormatAccessory("arm_lower", spec.ArmSkin);
            }
            else if (g.StartsWith("Root.Accessories.arm_upper_", StringComparison.Ordinal))
            {
                guidText.Value = FormatAccessory("arm_upper", spec.ArmSkin);
            }
            else if (g.StartsWith("Root.Accessories.leg_skin_", StringComparison.Ordinal))
            {
                guidText.Value = FormatAccessory("leg_skin", spec.LegSkin);
            }
            else if (g.StartsWith("Root.Accessories.neck", StringComparison.Ordinal) && spec.Neck > 0)
            {
                guidText.Value = FormatAccessory("neck", spec.Neck);
            }
            else if (g.StartsWith("Root.Accessories.belt", StringComparison.Ordinal) && spec.Belt > 0)
            {
                guidText.Value = FormatAccessory("belt", spec.Belt);
            }
            else if (g.StartsWith("Root.Accessories.cuff", StringComparison.Ordinal) && spec.Cuff > 0)
            {
                guidText.Value = FormatAccessory("cuff", spec.Cuff);
            }
            else if (g.StartsWith("Root.Accessories.foot", StringComparison.Ordinal) && spec.Foot > 0)
            {
                guidText.Value = FormatAccessory("foot", spec.Foot);
            }
            else if (g.StartsWith("Root.Accessories.hand_paint", StringComparison.Ordinal) && spec.Hand > 0)
            {
                guidText.Value = FormatAccessory("hand_paint", spec.Hand);
            }
            else if (g.StartsWith("Root.Accessories.pelvis", StringComparison.Ordinal) && spec.Pelvis > 0)
            {
                guidText.Value = FormatAccessory("pelvis", spec.Pelvis);
            }
            else if (g.StartsWith("Root.Accessories.leg", StringComparison.Ordinal) && !g.StartsWith("Root.Accessories.leg_skin", StringComparison.Ordinal) && spec.Leg > 0)
            {
                guidText.Value = FormatAccessory("leg", spec.Leg);
            }
        }
    }

    private static string FormatAccessory(string slot, int index) =>
        index > 0 && index < 1000 ? $"Root.Accessories.{slot}_{index:D3}" : $"Root.Accessories.{slot}";

    public static int GetAccessorySlot(GameObjectRecord dupe, string slotPrefix)
    {
        if (SaveContext.FindComponent(dupe, "Accessorizer")?.Find("accessories") is not KSequence accList) return 0;

        string[] prefixes = slotPrefix switch
        {
            "hair" => ["Root.Accessories.hair_"],
            "body" => ["Root.Accessories.torso_", "Root.Accessories.body_"],
            "skin" => ["Root.Accessories.arm_lower_", "Root.Accessories.leg_skin_", "Root.Accessories.arm_upper_"],
            _ => [$"Root.Accessories.{slotPrefix}_"],
        };

        foreach (string fullPrefix in prefixes)
        {
            foreach (KObj resRef in accList.Items.OfType<KObj>())
            {
                if (resRef.Find("guid") is KObj guidObj && guidObj.Find("Guid") is KText guidText && guidText.Value is string g)
                {
                    if (slotPrefix == "hair" && g.StartsWith("Root.Accessories.hair_always_", StringComparison.Ordinal)) continue;
                    if (slotPrefix == "skin" && g.StartsWith("Root.Accessories.arm_lower_sleeve_", StringComparison.Ordinal)) continue;
                    if (g.StartsWith(fullPrefix, StringComparison.Ordinal)
                        && int.TryParse(g[fullPrefix.Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int num))
                    {
                        return num;
                    }
                }
            }
        }

        return 0;
    }

    public static void SetAccessorySlot(GameObjectRecord dupe, string slotPrefix, int index)
    {
        if (index <= 0 || SaveContext.FindComponent(dupe, "Accessorizer")?.Find("accessories") is not KSequence accList) return;
        foreach (KObj resRef in accList.Items.OfType<KObj>())
        {
            if (resRef.Find("guid") is not KObj guidObj || guidObj.Find("Guid") is not KText guidText || string.IsNullOrEmpty(guidText.Value))
            {
                continue;
            }

            string g = guidText.Value;
            if (slotPrefix == "hair")
            {
                if (g.StartsWith("Root.Accessories.hair_always_", StringComparison.Ordinal))
                    guidText.Value = FormatAccessory("hair_always", index);
                else if (g.StartsWith("Root.Accessories.hair_", StringComparison.Ordinal))
                    guidText.Value = FormatAccessory("hair", index);
                else if (g.StartsWith("Root.Accessories.hat_hair_", StringComparison.Ordinal))
                    guidText.Value = FormatAccessory("hat_hair", index);
            }
            else if (slotPrefix == "body")
            {
                if (g.StartsWith("Root.Accessories.torso_", StringComparison.Ordinal))
                    guidText.Value = FormatAccessory("torso", index);
                else if (g.StartsWith("Root.Accessories.body_", StringComparison.Ordinal))
                    guidText.Value = FormatAccessory("body", index);
                else if (g.StartsWith("Root.Accessories.arm_sleeve_", StringComparison.Ordinal))
                    guidText.Value = FormatAccessory("arm_sleeve", index);
                else if (g.StartsWith("Root.Accessories.arm_lower_sleeve_", StringComparison.Ordinal))
                    guidText.Value = FormatAccessory("arm_lower_sleeve", index);
            }
            else if (slotPrefix == "skin")
            {
                if (g.StartsWith("Root.Accessories.arm_lower_", StringComparison.Ordinal)
                    && !g.StartsWith("Root.Accessories.arm_lower_sleeve_", StringComparison.Ordinal))
                    guidText.Value = FormatAccessory("arm_lower", index);
                else if (g.StartsWith("Root.Accessories.arm_upper_", StringComparison.Ordinal))
                    guidText.Value = FormatAccessory("arm_upper", index);
                else if (g.StartsWith("Root.Accessories.leg_skin_", StringComparison.Ordinal))
                    guidText.Value = FormatAccessory("leg_skin", index);
            }
            else if (g.StartsWith($"Root.Accessories.{slotPrefix}_", StringComparison.Ordinal))
            {
                guidText.Value = FormatAccessory(slotPrefix, index);
            }
        }
    }

    public static string GetOutfitItem(GameObjectRecord dupe, string category, GameCatalog catalog)
    {
        if (SaveContext.FindComponent(dupe, "WearableAccessorizer")?.Find("customOutfitItems") is not KMap custom)
        {
            return "";
        }

        foreach (KPair entry in custom.Entries)
        {
            if (entry.Value is not KSequence list) continue;
            foreach (KObj resRef in list.Items.OfType<KObj>())
            {
                if (resRef.Find("guid") is KObj guidObj && guidObj.Find("Guid") is KText guidText && !string.IsNullOrEmpty(guidText.Value))
                {
                    if (MatchesClothingCategory(guidText.Value, category, catalog))
                    {
                        return guidText.Value;
                    }
                }
            }
        }

        return "";
    }

    public static void SetOutfitItem(ColonySave save, GameObjectRecord dupe, string category, string clothingId, GameCatalog catalog)
    {
        if (string.IsNullOrWhiteSpace(clothingId)) return;
        if (SaveContext.FindComponent(dupe, "WearableAccessorizer") is not KObj wacc) return;

        // 1. Update customOutfitItems (persisted outfit slot)
        if (wacc.Find("customOutfitItems") is KMap custom)
        {
            bool updated = false;
            KSequence? clothingList = null;

            foreach (KPair entry in custom.Entries)
            {
                if (entry.Value is not KSequence list) continue;
                bool isClothingEntry = entry.Key is KEnum ke && ke.Value == 0
                    || entry.Key is KText kt && string.Equals(kt.Value, "Clothing", StringComparison.OrdinalIgnoreCase);
                if (isClothingEntry || clothingList == null)
                {
                    clothingList = list;
                }

                foreach (KObj resRef in list.Items.OfType<KObj>())
                {
                    if (resRef.Find("guid") is KObj guidObj && guidObj.Find("Guid") is KText guidText && !string.IsNullOrEmpty(guidText.Value))
                    {
                        if (MatchesClothingCategory(guidText.Value, category, catalog))
                        {
                            guidText.Value = clothingId;
                            updated = true;
                        }
                    }
                }
            }

            if (!updated && clothingList?.ItemType != null
                && ValueBlank.TryCreate(clothingList.ItemType, save.Templates, out KValue blank)
                && blank is KObj newRef
                && newRef.Find("guid") is KObj newGuidObj
                && newGuidObj.Find("Guid") is KText newGuidText)
            {
                newGuidText.Value = clothingId;
                clothingList.Items.Add(newRef);
            }
        }

        // 2. Sync active wearables animNames with the real animFile from BlueprintProvider
        if (catalog.TryGetClothing(clothingId, out GameCatalog.ClothingInfo info) && wacc.Find("wearables") is KMap wearables)
        {
            string animPrefix = category switch
            {
                "DupeTops" => "top_",
                "DupeBottoms" => "pants_",
                "DupeGloves" => "gloves_",
                "DupeShoes" => "shoes_",
                _ => "",
            };
            if (animPrefix.Length == 0) return;

            foreach (KPair entry in wearables.Entries)
            {
                if (entry.Value is not KObj wearable || wearable.Find("animNames") is not KSequence anims) continue;

                // Only touch clothing wearables (entries that already carry dupe clothing anims or CustomClothing key)
                bool isClothingWearable = anims.Items.OfType<KText>().Any(t =>
                    t.Value != null && (t.Value.StartsWith("top_", StringComparison.OrdinalIgnoreCase)
                        || t.Value.StartsWith("pants_", StringComparison.OrdinalIgnoreCase)
                        || t.Value.StartsWith("gloves_", StringComparison.OrdinalIgnoreCase)
                        || t.Value.StartsWith("shoes_", StringComparison.OrdinalIgnoreCase)));
                if (!isClothingWearable && entry.Key is KEnum wearKey && wearKey.Value != 6 && wearKey.Value != 0)
                {
                    continue;
                }

                bool replaced = false;
                foreach (KText t in anims.Items.OfType<KText>())
                {
                    if (t.Value != null && t.Value.StartsWith(animPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        t.Value = info.AnimFile;
                        replaced = true;
                    }
                }

                if (!replaced)
                {
                    anims.Items.Add(new KText { Value = info.AnimFile });
                }
            }
        }
    }

    private static bool MatchesClothingCategory(string clothingId, string category, GameCatalog catalog)
    {
        if (catalog.TryGetClothing(clothingId, out GameCatalog.ClothingInfo info))
        {
            return info.Category.Equals(category, StringComparison.OrdinalIgnoreCase);
        }

        return category switch
        {
            "DupeTops" => clothingId.Contains("Top", StringComparison.OrdinalIgnoreCase),
            "DupeBottoms" => clothingId.Contains("Bottom", StringComparison.OrdinalIgnoreCase) || clothingId.Contains("Pants", StringComparison.OrdinalIgnoreCase) || clothingId.Contains("Skirt", StringComparison.OrdinalIgnoreCase),
            "DupeGloves" => clothingId.Contains("Gloves", StringComparison.OrdinalIgnoreCase),
            "DupeShoes" => clothingId.Contains("Shoes", StringComparison.OrdinalIgnoreCase) || clothingId.Contains("Socks", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    public static List<(int SlotIndex, string BoosterId)> GetBionicBoosterSlots(ColonySave save, GameObjectRecord dupe)
    {
        var slots = new List<(int, string)>();
        KSequence? slotSeq = FindBionicUpgradeSlots(save, dupe);
        if (slotSeq == null) return slots;

        for (int i = 0; i < slotSeq.Items.Count; i++)
        {
            if (slotSeq.Items[i] is KObj slot && slot.Find("installedUpgradePrefabID") is KObj tagObj)
            {
                string name = (tagObj.Find("name") as KText)?.Value ?? "";
                slots.Add((i, name));
            }
            else
            {
                slots.Add((i, ""));
            }
        }

        return slots;
    }

    public static bool SetBionicBoosterSlot(ColonySave save, GameObjectRecord dupe, int slotIndex, string? boosterId)
    {
        KSequence? slotSeq = FindBionicUpgradeSlots(save, dupe);
        if (slotSeq == null || slotIndex < 0 || slotIndex >= slotSeq.Items.Count) return false;
        if (slotSeq.Items[slotIndex] is not KObj slot || slot.Find("installedUpgradePrefabID") is not KObj tagObj) return false;

        string clean = string.IsNullOrWhiteSpace(boosterId) ? "" : boosterId.Trim();
        if (tagObj.Find("name") is KText nameText) nameText.Value = clean;
        if (tagObj.Find("hash") is KNumber hashNum)
        {
            int h = clean.Length == 0 ? 0 : ElementNames.Sdbm(clean);
            hashNum.Bits = unchecked((uint)h);
        }

        return true;
    }

    private static KSequence? FindBionicUpgradeSlots(ColonySave save, GameObjectRecord dupe)
    {
        KObj? smc = SaveContext.FindComponent(dupe, "StateMachineController");
        if (smc == null || !save.TryBindStateMachines(smc, out StateMachineTail tail)) return null;

        foreach (StateMachineEntry entry in tail.Entries)
        {
            if (!entry.TypeName.Contains("BionicUpgradesMonitor", StringComparison.Ordinal)) continue;
            if (entry.Body?.Find("upgradeComponentSlots") is KSequence seq) return seq;
        }

        return null;
    }

    public static string GetRole(GameObjectRecord dupe) =>
        (SaveContext.FindComponent(dupe, "MinionResume")?.Find("currentRole") as KText)?.Value ?? "NoRole";

    public static void SetRole(GameObjectRecord dupe, string role)
    {
        KObj? resume = SaveContext.FindComponent(dupe, "MinionResume");
        if (resume?.Find("currentRole") is KText cur) cur.Value = role;
        if (resume?.Find("targetRole") is KText tgt) tgt.Value = role;
    }

    public static string GetHat(GameObjectRecord dupe) =>
        (SaveContext.FindComponent(dupe, "MinionResume")?.Find("currentHat") as KText)?.Value ?? "";

    public static void SetHat(GameObjectRecord dupe, string? hat)
    {
        KObj? resume = SaveContext.FindComponent(dupe, "MinionResume");
        string? normalized = string.IsNullOrWhiteSpace(hat) ? null : hat.Trim();
        if (resume?.Find("currentHat") is KText cur) cur.Value = normalized;
        if (resume?.Find("targetHat") is KText tgt) tgt.Value = normalized;
    }

    public static float GetExperience(GameObjectRecord dupe) =>
        (SaveContext.FindComponent(dupe, "MinionResume")?.Find("totalExperienceGained") as KReal)?.Value is double v ? (float)v : 0f;

    public static void SetExperience(GameObjectRecord dupe, float experience)
    {
        if (SaveContext.FindComponent(dupe, "MinionResume")?.Find("totalExperienceGained") is KReal real)
        {
            real.Value = Math.Max(0f, experience);
        }
    }

    public static List<DuplicantAttrRow> GetAttributeLevels(GameObjectRecord dupe, GameCatalog catalog)
    {
        var list = new List<DuplicantAttrRow>();
        KObj? comp = SaveContext.FindComponent(dupe, "Klei.AI.AttributeLevels");
        if (comp?.Find("saveLoadLevels") is not KSequence seq)
        {
            return list;
        }

        foreach (KObj row in seq.Items.OfType<KObj>())
        {
            if (row.Find("attributeId") is KText idText && idText.Value is string id)
            {
                list.Add(new DuplicantAttrRow
                {
                    Node = row,
                    AttributeId = id,
                    DisplayName = catalog.DisplayOf(id),
                });
            }
        }

        return list;
    }

    public static void SetAllAttributes(GameObjectRecord dupe, int level, float experience = 0f)
    {
        KObj? comp = SaveContext.FindComponent(dupe, "Klei.AI.AttributeLevels");
        if (comp?.Find("saveLoadLevels") is not KSequence seq) return;
        foreach (KObj row in seq.Items.OfType<KObj>())
        {
            if (row.Find("level") is KNumber num) num.Bits = unchecked((uint)level);
            if (row.Find("experience") is KReal real) real.Value = experience;
        }
    }

    public static List<string> GetTraits(GameObjectRecord dupe)
    {
        KObj? comp = SaveContext.FindComponent(dupe, "Klei.AI.Traits");
        if (comp?.Find("TraitIds") is not KSequence seq) return [];
        return seq.Items.OfType<KText>().Select(t => t.Value ?? "").Where(s => s.Length > 0).ToList();
    }

    public static void AddTrait(GameObjectRecord dupe, string traitId)
    {
        if (string.IsNullOrWhiteSpace(traitId)) return;
        KObj? comp = SaveContext.FindComponent(dupe, "Klei.AI.Traits");
        if (comp?.Find("TraitIds") is not KSequence seq) return;
        string id = traitId.Trim();
        if (!seq.Items.OfType<KText>().Any(t => string.Equals(t.Value, id, StringComparison.Ordinal)))
        {
            seq.Items.Add(new KText { Value = id });
        }
    }

    public static void RemoveTrait(GameObjectRecord dupe, string traitId)
    {
        KObj? comp = SaveContext.FindComponent(dupe, "Klei.AI.Traits");
        if (comp?.Find("TraitIds") is not KSequence seq) return;
        seq.Items.RemoveAll(item => item is KText t && string.Equals(t.Value, traitId, StringComparison.Ordinal));
    }

    public static HashSet<string> GetMasteredSkills(GameObjectRecord dupe)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        KObj? resume = SaveContext.FindComponent(dupe, "MinionResume");
        if (resume?.Find("MasteryBySkillID") is KMap map)
        {
            foreach (KPair pair in map.Entries)
            {
                if (pair.Key is KText key && key.Value is string id && pair.Value is KBool b && b.Value)
                {
                    result.Add(id);
                }
            }
        }

        return result;
    }

    public static void SetSkillMastered(GameObjectRecord dupe, string skillId, bool mastered)
    {
        KObj? resume = SaveContext.FindComponent(dupe, "MinionResume");
        if (resume == null) return;

        if (resume.Find("MasteryBySkillID") is KMap map)
        {
            KPair? existing = map.Entries.FirstOrDefault(p => p.Key is KText k && k.Value == skillId);
            if (mastered)
            {
                if (existing != null && existing.Value is KBool b)
                {
                    b.Value = true;
                }
                else if (existing == null)
                {
                    map.Entries.Add(new KPair
                    {
                        Key = new KText { Value = skillId },
                        Value = new KBool { Value = true },
                    });
                }
            }
            else if (existing != null)
            {
                map.Entries.Remove(existing);
            }
        }

        if (resume.Find("GrantedSkillIDs") is KSequence granted)
        {
            bool hasGranted = granted.Items.OfType<KText>().Any(t => t.Value == skillId);
            if (mastered && !hasGranted)
            {
                granted.Items.Add(new KText { Value = skillId });
            }
            else if (!mastered && hasGranted)
            {
                granted.Items.RemoveAll(item => item is KText t && t.Value == skillId);
            }
        }
    }

    /// <summary>
    /// Grants ONLY the non-deprecated skills valid for this Duplicant's actual model (<c>Minion</c> vs <c>BionicMinion</c>)
    /// and the save's active DLCs — and strips any invalid/incompatible skills that would crash <c>MinionResume.OnSpawn()</c>.
    /// </summary>
    public static int MasterAllValidSkills(ColonySave save, GameObjectRecord dupe, GameCatalog catalog)
    {
        string model = SaveContext.GetDuplicantModel(save, dupe);
        HashSet<string> activeDlcs = SaveContext.GetActiveDlcIds(save);
        IReadOnlyList<GameCatalog.SkillInfo> validSkills = catalog.GetSkillsFor(model, activeDlcs);
        var validIds = new HashSet<string>(validSkills.Select(s => s.Id), StringComparer.Ordinal);

        // Strip any previously saved incompatible/deprecated skills first
        StripIncompatibleSkills(save, dupe, catalog);

        foreach (string skillId in validIds)
        {
            SetSkillMastered(dupe, skillId, true);
        }

        if (GetExperience(dupe) < 500000f)
        {
            SetExperience(dupe, 500000f);
        }

        return validIds.Count;
    }

    /// <summary>
    /// Removes any skill from <c>MasteryBySkillID</c> and <c>GrantedSkillIDs</c> that is deprecated or belongs to a
    /// different Duplicant model (e.g. <c>BionicsA1..D2</c> on an organic <c>Minion</c>) or inactive DLC.
    /// Prevents <c>Database.SkillAttributePerk</c> <c>NullReferenceException</c> during <c>MinionResume.OnSpawn()</c>.
    /// </summary>
    public static int StripIncompatibleSkills(ColonySave save, GameObjectRecord dupe, GameCatalog catalog)
    {
        KObj? resume = SaveContext.FindComponent(dupe, "MinionResume");
        if (resume == null) return 0;

        string model = SaveContext.GetDuplicantModel(save, dupe);
        HashSet<string> activeDlcs = SaveContext.GetActiveDlcIds(save);
        IReadOnlyList<GameCatalog.SkillInfo> allowed = catalog.GetSkillsFor(model, activeDlcs);
        var allowedIds = new HashSet<string>(allowed.Select(s => s.Id), StringComparer.Ordinal);
        int removed = 0;

        if (resume.Find("MasteryBySkillID") is KMap map)
        {
            for (int i = map.Entries.Count - 1; i >= 0; i--)
            {
                if (map.Entries[i].Key is KText key && key.Value is string id && !allowedIds.Contains(id))
                {
                    map.Entries.RemoveAt(i);
                    removed++;
                }
            }
        }

        if (resume.Find("GrantedSkillIDs") is KSequence granted)
        {
            for (int i = granted.Items.Count - 1; i >= 0; i--)
            {
                if (granted.Items[i] is KText t && t.Value is string id && !allowedIds.Contains(id))
                {
                    granted.Items.RemoveAt(i);
                }
            }
        }

        if (resume.Find("currentRole") is KText cur && !string.IsNullOrEmpty(cur.Value) && cur.Value != "NoRole" && !allowedIds.Contains(cur.Value))
        {
            cur.Value = "NoRole";
        }

        if (resume.Find("targetRole") is KText tgt && !string.IsNullOrEmpty(tgt.Value) && tgt.Value != "NoRole" && !allowedIds.Contains(tgt.Value))
        {
            tgt.Value = "NoRole";
        }

        return removed;
    }

    public static HashSet<string> GetInterests(GameObjectRecord dupe, GameCatalog catalog)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        KObj? resume = SaveContext.FindComponent(dupe, "MinionResume");
        if (resume?.Find("AptitudeBySkillGroup") is KMap map)
        {
            var byHash = catalog.SkillGroups.ToDictionary(g => ElementNames.Sdbm(g), g => g);
            foreach (KPair pair in map.Entries)
            {
                if (pair.Key is KObj hs && hs.Find("hash") is KNumber num && pair.Value is KReal r && r.Value > 0)
                {
                    if (byHash.TryGetValue((int)num.Signed, out string? group))
                    {
                        result.Add(group);
                    }
                }
            }
        }

        return result;
    }

    public static void SetInterest(GameObjectRecord dupe, string skillGroup, float aptitude)
    {
        KObj? resume = SaveContext.FindComponent(dupe, "MinionResume");
        if (resume?.Find("AptitudeBySkillGroup") is not KMap map) return;

        int targetHash = ElementNames.Sdbm(skillGroup);
        KPair? existing = map.Entries.FirstOrDefault(p => p.Key is KObj hs && hs.Find("hash") is KNumber n && (int)n.Signed == targetHash);
        if (aptitude > 0f)
        {
            if (existing != null && existing.Value is KReal r)
            {
                r.Value = aptitude;
            }
            else if (existing == null)
            {
                var hsObj = new KObj { TypeName = "HashedString" };
                hsObj.Members.Add(new KMember
                {
                    Name = "hash",
                    Value = new KNumber { Kind = SerializationKind.Int32, Bits = unchecked((uint)targetHash) },
                });
                map.Entries.Add(new KPair
                {
                    Key = hsObj,
                    Value = new KReal { IsDouble = false, Value = aptitude },
                });
            }
        }
        else if (existing != null)
        {
            map.Entries.Remove(existing);
        }
    }

    public static void GrantAllInterests(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, float aptitude = 5f)
    {
        bool isBionic = SaveContext.IsBionic(save, dupe);
        foreach (string group in catalog.SkillGroups)
        {
            if (!isBionic && group.Equals("BionicSkills", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            SetInterest(dupe, group, aptitude);
        }

        KObj? consumer = SaveContext.FindComponent(dupe, "ChoreConsumer");
        if (consumer?.Find("choreGroupPriorities") is KMap priorities)
        {
            foreach (KPair pair in priorities.Entries)
            {
                if (pair.Value is KObj info && info.Find("priority") is KNumber pri && (int)pri.Signed <= 0)
                {
                    pri.Bits = 3;
                }
            }
        }
    }

    public static void HealAndDestress(ColonySave save, GameObjectRecord dupe)
    {
        KObj? mods = SaveContext.FindComponent(dupe, "MinionModifiers");
        if (mods != null && save.TryBindModifiers(mods, out ModifierTail tail))
        {
            tail.Sicknesses.Clear();
            foreach (ModifierEntry amount in tail.Amounts)
            {
                if (amount.Body?.Find("value") is not KReal val) continue;

                switch (amount.Id)
                {
                    case "HitPoints":
                    case "ImmuneLevel":
                    case "Breath":
                    case "Stamina":
                    case "BionicOxygenTank":
                    case "BionicOil":
                    case "BionicInternalBattery":
                    case "Decor":
                        val.Value = 100f;
                        break;
                    case "Calories":
                        val.Value = 4000000f;
                        break;
                    case "Stress":
                    case "Bladder":
                    case "Toxicity":
                    case "RadiationBalance":
                    case "BionicGunk":
                    case "FoodPoisoning":
                    case "SlimeLung":
                    case "PollenGerms":
                    case "ZombieSpores":
                    case "RadiationSickness":
                        val.Value = 0f;
                        break;
                    case "Temperature":
                        val.Value = 310.15f;
                        break;
                }
            }
        }

        if (SaveContext.FindComponent(dupe, "PrimaryElement") is KObj primary)
        {
            if (primary.Find("_Temperature") is KReal temp) temp.Value = 310.15f;
            if (primary.Find("diseaseCount") is KNumber dc) dc.Bits = 0;
            if (primary.Find("diseaseID") is KObj dhs && dhs.Find("hash") is KNumber dh) dh.Bits = 0;
        }

        if (SaveContext.FindComponent(dupe, "OxygenBreather")?.Find("accumulatedCO2") is KReal co2)
        {
            co2.Value = 0f;
        }

        if (SaveContext.FindComponent(dupe, "Health")?.Find("State") is KEnum healthState)
        {
            healthState.Value = 0; // HealthState.Perfect
        }

        EnsureValidStateMachines(save, dupe);
        if (SaveContext.FindComponent(dupe, "StateMachineController") is KObj smc && save.TryBindStateMachines(smc, out StateMachineTail smTail))
        {
            smTail.Entries.RemoveAll(e => e.TypeName == "PeeChoreMonitor+Instance");
            foreach (StateMachineEntry entry in smTail.Entries)
            {
                switch (entry.TypeName)
                {
                    case "DeathMonitor+Instance": entry.State = "root.alive"; break;
                    case "IncapacitationMonitor+Instance":
                    case "SicknessMonitor+Instance":
                    case "WoundMonitor+Instance": entry.State = "root.healthy"; break;
                    case "SuffocationMonitor+Instance": entry.State = "root.satisfied.normal"; break;
                    case "StaminaMonitor+Instance":
                    case "CalorieMonitor+Instance":
                    case "StressMonitor+Instance": entry.State = "root.satisfied"; break;
                    case "ExternalTemperatureMonitor+Instance": entry.State = "root.alive.comfortable"; break;
                    case "ScaldingMonitor+Instance": entry.State = "root.idle"; break;
                    case "ColdImmunityMonitor+Instance":
                    case "HeatImmunityMonitor+Instance": entry.State = "root.idle.feelingFine"; break;
                    case "SafeCellMonitor+Instance":
                    case "SlipperyMonitor+Instance": entry.State = "root.safe"; break;
                }
            }

            smc.Tail = ComponentTails.WriteStateMachines(smTail, save.Templates);
        }

        if (SaveContext.FindComponent(dupe, "Klei.AI.Effects")?.Find("saveLoadEffects") is KSequence effSeq)
        {
            effSeq.Items.RemoveAll(item =>
                item is KObj e && e.Find("id") is KText id && id.Value is string s &&
                (s.Contains("Wounds", StringComparison.OrdinalIgnoreCase)
                 || s.Contains("Minus", StringComparison.OrdinalIgnoreCase)
                 || s.Contains("Sick", StringComparison.OrdinalIgnoreCase)
                 || s.Contains("Sore", StringComparison.OrdinalIgnoreCase)
                 || s.Contains("Stress", StringComparison.OrdinalIgnoreCase)
                 || s.Contains("Starv", StringComparison.OrdinalIgnoreCase)
                 || s.Contains("Pop", StringComparison.OrdinalIgnoreCase)
                 || s.Contains("Wet", StringComparison.OrdinalIgnoreCase)
                 || s.Contains("Cold", StringComparison.OrdinalIgnoreCase)
                 || s.Contains("Hot", StringComparison.OrdinalIgnoreCase)
                 || s.Contains("Scald", StringComparison.OrdinalIgnoreCase)));
        }
    }

    public static void RemoveBadTraits(GameObjectRecord dupe, GameCatalog catalog)
    {
        var badSet = new HashSet<string>(catalog.BadTraits, StringComparer.Ordinal);
        foreach (string stress in catalog.StressTraits) badSet.Add(stress);
        foreach (string bug in catalog.BionicBugTraits) badSet.Add(bug);
        badSet.Add("Uncultured");
        badSet.Add("Claustrophobic");
        badSet.Add("Climacophobic");

        if (SaveContext.FindComponent(dupe, "Klei.AI.Traits")?.Find("TraitIds") is KSequence seq)
        {
            seq.Items.RemoveAll(item => item is KText t && t.Value != null && badSet.Contains(t.Value));
        }
    }

    /// <summary>
    /// Applies immortal hazard protection using ONLY effect IDs verified against <see cref="GameCatalog.Effects"/>.
    /// </summary>
    public static void ApplyImmortalHazardShield(ColonySave save, GameObjectRecord dupe, GameCatalog? catalog = null)
    {
        catalog ??= GameCatalog.Load();
        HealAndDestress(save, dupe);

        if (SaveContext.FindComponent(dupe, "Health") is KObj healthComp)
        {
            if (healthComp.Find("canBeIncapacitated") is KBool canIncap) canIncap.Value = false;
            if (healthComp.Find("State") is KEnum healthState) healthState.Value = 0;
        }

        if (SaveContext.FindComponent(dupe, "KPrefabID") is KObj kpid && kpid.Find("serializedTags") is KSequence tagSeq)
        {
            const string breathTag = "RecoveringBreath";
            int breathHash = ElementNames.Sdbm(breathTag);
            bool hasBreathTag = tagSeq.Items.OfType<KObj>()
                .Any(t => (t.Find("name") as KText)?.Value == breathTag || (t.Find("hash") as KNumber)?.Signed == breathHash);
            var tagTypeNode = new TypeNode { Info = (byte)SerializationKind.UserDefined, Name = "Tag" };
            if (!hasBreathTag && ValueBlank.TryCreate(tagTypeNode, save.Templates, out KValue madeTag) && madeTag is KObj tagObj)
            {
                if (tagObj.Find("name") is KText tagName) tagName.Value = breathTag;
                if (tagObj.Find("hash") is KNumber tagHash) tagHash.Bits = unchecked((uint)breathHash);
                tagSeq.Items.Add(tagObj);
            }
        }

        KObj? mods = SaveContext.FindComponent(dupe, "MinionModifiers");
        if (mods != null && save.TryBindModifiers(mods, out ModifierTail tail))
        {
            foreach (ModifierEntry amount in tail.Amounts)
            {
                if (amount.Body?.Find("value") is not KReal val) continue;

                if (amount.Id is "HitPoints" or "Breath" or "Stamina" or "BionicOxygenTank" or "BionicOil" or "BionicInternalBattery")
                {
                    val.Value = 100000f;
                }
                else if (amount.Id == "Calories")
                {
                    val.Value = 40000000f;
                }
            }
        }

        if (SaveContext.FindComponent(dupe, "ClothingWearer") is KObj cw && cw.Find("currentClothing") is KObj cloth)
        {
            if (cloth.Find("name") is KText cName) cName.Value = "Super Saiyan Battle Armor";
            if (cloth.Find("decorMod") is KNumber decor) decor.Bits = unchecked((uint)500);
            if (cloth.Find("conductivityMod") is KReal cond) cond.Value = 100.0f;
            if (cloth.Find("homeostasisEfficiencyMultiplier") is KReal homeo) homeo.Value = 0f;
        }

        KObj? effects = SaveContext.FindComponent(dupe, "Klei.AI.Effects");
        if (effects?.Find("saveLoadEffects") is KSequence effSeq)
        {
            var effTypeNode = new TypeNode { Info = (byte)SerializationKind.UserDefined, Name = "Klei.AI.Effects+SaveLoadEffect" };
            foreach (string buffId in new[] { "WarmTouch", "RefreshingTouch", "AnewHope" })
            {
                KObj? existing = effSeq.Items.OfType<KObj>()
                    .FirstOrDefault(e => (e.Find("id") as KText)?.Value == buffId);
                if (existing != null)
                {
                    if (existing.Find("timeRemaining") is KReal tr) tr.Value = 600000f;
                }
                else if (ValueBlank.TryCreate(effTypeNode, save.Templates, out KValue madeEff) && madeEff is KObj effObj)
                {
                    if (effObj.Find("id") is KText idText) idText.Value = buffId;
                    if (effObj.Find("saved") is KBool savedBool) savedBool.Value = true;
                    if (effObj.Find("timeRemaining") is KReal tr) tr.Value = 600000f;
                    effSeq.Items.Add(effObj);
                }
            }
        }

        if (effects?.Find("saveLoadImmunities") is KSequence immSeq)
        {
            string[] candidateImmunities =
            [
                "ColdAir", "WarmAir", "LightWounds", "ModerateWounds", "SevereWounds",
                "SoreBack", "WetFeet", "SoakingWet", "PoppedEarDrums",
            ];
            var typeNode = new TypeNode { Info = (byte)SerializationKind.UserDefined, Name = "Klei.AI.Effects+SaveLoadImmunities" };
            if (ValueBlank.TryCreate(typeNode, save.Templates, out KValue sample) && sample is KObj)
            {
                foreach (string immId in candidateImmunities)
                {
                    bool exists = immSeq.Items.OfType<KObj>().Any(x => (x.Find("effectID") as KText)?.Value == immId);
                    if (!exists && ValueBlank.TryCreate(typeNode, save.Templates, out KValue created) && created is KObj immObj)
                    {
                        if (immObj.Find("giverID") is KText giver) giver.Value = "SuperDuplicant";
                        if (immObj.Find("effectID") is KText effId) effId.Value = immId;
                        if (immObj.Find("saved") is KBool saved) saved.Value = true;
                        immSeq.Items.Add(immObj);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Transforms a Duplicant into Super Saiyan Meep using real personality rows from Klei's <c>Personalities</c> CSV:
    /// Meep's exact face/chin/mouth/eyes (<c>MEEP</c>) + Nikola's exact spiky golden hair (<c>NIKOLA</c>, <c>hair_021</c>)
    /// + golden outfit across BOTH <c>customOutfitItems</c> and <c>wearables</c> + <c>GlowStick</c> aura (when Spaced Out is active).
    /// </summary>
    public static void ApplySuperSaiyanMeepAppearance(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, bool glowAura = true)
    {
        bool isBionic = SaveContext.IsBionic(save, dupe);
        if (!isBionic && catalog.TryGetPersonality("MEEP", out GameCatalog.PersonalityInfo meep))
        {
            int nikolaHair = catalog.TryGetPersonality("NIKOLA", out GameCatalog.PersonalityInfo nikola)
                ? nikola.Hair
                : 21;

            KObj? identity = SaveContext.FindComponent(dupe, "MinionIdentity");
            if (identity?.Find("nameStringKey") is KText key) key.Value = meep.Id;
            if (identity?.Find("personalityResourceId") is KObj hs && hs.Find("hash") is KNumber num)
            {
                num.Bits = unchecked((uint)ElementNames.Sdbm(meep.Id));
            }

            SetGender(dupe, meep.Gender);
            ApplyAccessorySpec(dupe, meep, hairOverride: nikolaHair);
        }
        else if (isBionic && catalog.TryGetPersonality("NIKOLA", out GameCatalog.PersonalityInfo nikolaSpec))
        {
            // Keep bionic body/personality valid, graft Nikola's spiky golden hair
            if (SaveContext.FindComponent(dupe, "Accessorizer")?.Find("accessories") is KSequence accList)
            {
                foreach (KObj resRef in accList.Items.OfType<KObj>())
                {
                    if (resRef.Find("guid") is not KObj guidObj || guidObj.Find("Guid") is not KText guidText || string.IsNullOrEmpty(guidText.Value)) continue;
                    string g = guidText.Value;
                    if (g.StartsWith("Root.Accessories.hair_always_", StringComparison.Ordinal))
                        guidText.Value = FormatAccessory("hair_always", nikolaSpec.Hair);
                    else if (g.StartsWith("Root.Accessories.hair_", StringComparison.Ordinal))
                        guidText.Value = FormatAccessory("hair", nikolaSpec.Hair);
                    else if (g.StartsWith("Root.Accessories.hat_hair_", StringComparison.Ordinal))
                        guidText.Value = FormatAccessory("hat_hair", nikolaSpec.Hair);
                }
            }
        }

        // Update BOTH customOutfitItems (so ONI doesn't restore TopStandardBlue!) AND wearables
        if (SaveContext.FindComponent(dupe, "WearableAccessorizer") is KObj wacc)
        {
            if (wacc.Find("customOutfitItems") is KMap customOutfits)
            {
                foreach (KPair entry in customOutfits.Entries)
                {
                    if (entry.Value is KSequence outfitRefs)
                    {
                        foreach (KObj resRef in outfitRefs.Items.OfType<KObj>())
                        {
                            if (resRef.Find("guid") is KObj guidObj && guidObj.Find("Guid") is KText guidText && !string.IsNullOrEmpty(guidText.Value))
                            {
                                string g = guidText.Value;
                                if (g.StartsWith("Top", StringComparison.OrdinalIgnoreCase))
                                {
                                    guidText.Value = "TopStandardYellow";
                                }
                                else if (g.StartsWith("Gloves", StringComparison.OrdinalIgnoreCase))
                                {
                                    guidText.Value = "GlovesStandardGold";
                                }
                            }
                        }
                    }
                }
            }

            if (wacc.Find("wearables") is KMap wearables)
            {
                foreach (KPair entry in wearables.Entries)
                {
                    if (entry.Value is KObj wearable && wearable.Find("animNames") is KSequence anims)
                    {
                        anims.Items.Clear();
                        anims.Items.Add(new KText { Value = "shoes_basic_black_kanim" });
                        anims.Items.Add(new KText { Value = "pants_basic_black_kanim" });
                        anims.Items.Add(new KText { Value = "gloves_basic_gold_kanim" });
                        anims.Items.Add(new KText { Value = "top_standard_yellow_kanim" });
                    }
                }
            }
        }

        HashSet<string> activeDlcs = SaveContext.GetActiveDlcIds(save);
        if (glowAura && activeDlcs.Contains("EXPANSION1_ID"))
        {
            AddTrait(dupe, "GlowStick");
        }
    }

    public static void MakeSuperDuplicant(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, int attributeLevel = 1000)
    {
        SetAllAttributes(dupe, attributeLevel, 0f);
        MasterAllValidSkills(save, dupe, catalog);
        GrantAllInterests(save, dupe, catalog, 10f);
        RemoveBadTraits(dupe, catalog);
        ApplyImmortalHazardShield(save, dupe, catalog);

        // Add all DLC-valid positive non-skill-granting traits from the real game catalog
        HashSet<string> activeDlcs = SaveContext.GetActiveDlcIds(save);
        string[] desiredGood =
        [
            "Twinkletoes", "StrongArm", "Greasemonkey", "DiversLung", "IronGut",
            "StrongImmuneSystem", "EarlyBird", "NightOwl", "MoleHands", "FastLearner",
            "InteriorDecorator", "GreenThumb", "ConstructionUp", "RanchingUp",
            "StarryEyed", "FrostProof", "Regeneration", "DeeperDiversLungs",
            "SunnyDisposition", "RockCrusher",
        ];

        var allowedTraits = new HashSet<string>(
            catalog.GetTraitsFor(group: null, activeDlcs).Select(t => t.Id),
            StringComparer.Ordinal);

        foreach (string trait in desiredGood)
        {
            if (allowedTraits.Count == 0 || allowedTraits.Contains(trait))
            {
                AddTrait(dupe, trait);
            }
        }
    }

    public static void MakeSuperSaiyanMeep(ColonySave save, GameObjectRecord dupe, GameCatalog catalog, int attributeLevel = 1000)
    {
        MakeSuperDuplicant(save, dupe, catalog, attributeLevel);
        ApplySuperSaiyanMeepAppearance(save, dupe, catalog, glowAura: true);
        string currentName = GetName(dupe).Trim();
        if (!currentName.StartsWith("Super Saiyan", StringComparison.OrdinalIgnoreCase))
        {
            SetName(dupe, $"Super Saiyan {currentName}");
        }
    }

    public static GameObjectRecord? SpawnSuperSaiyanMeep(ColonySave save, GameCatalog catalog)
    {
        // Pick an unused real Duplicant name from Klei's Personalities CSV (e.g. "Super Saiyan Bubbles", "Super Saiyan Nikola")
        HashSet<string> activeDlcs = SaveContext.GetActiveDlcIds(save);
        IReadOnlyList<GameCatalog.PersonalityInfo> pool = catalog.GetPersonalitiesFor(SaveContext.OrganicModel, activeDlcs);
        var existing = new HashSet<string>(GetDuplicants(save).Select(GetName), StringComparer.OrdinalIgnoreCase);

        string pickedName = "Meep";
        foreach (GameCatalog.PersonalityInfo p in pool)
        {
            if (!existing.Contains(p.Name) && !existing.Contains($"Super Saiyan {p.Name}"))
            {
                pickedName = p.Name;
                break;
            }
        }

        GameObjectRecord? dupe = SpawnNewDuplicant(save, catalog, "MEEP", makeSuper: true, preferredModel: SaveContext.OrganicModel);
        if (dupe == null) return null;

        ApplySuperSaiyanMeepAppearance(save, dupe, catalog, glowAura: true);

        string finalName = $"Super Saiyan {pickedName}";
        if (existing.Contains(finalName))
        {
            int suffix = 2;
            while (existing.Contains($"{finalName} {suffix}")) suffix++;
            finalName = $"{finalName} {suffix}";
        }

        SetName(dupe, finalName);
        return dupe;
    }

    public static GameObjectRecord? SpawnNewDuplicant(
        ColonySave save,
        GameCatalog catalog,
        string? personalityId = null,
        bool makeSuper = false,
        string? preferredModel = null)
    {
        PrefabGroup? minionGroup = !string.IsNullOrEmpty(preferredModel)
            ? save.Body.Groups.FirstOrDefault(g => g.Name.Equals(preferredModel, StringComparison.OrdinalIgnoreCase) && g.Objects.Count > 0)
            : null;
        minionGroup ??= save.Body.Groups.FirstOrDefault(g => g.Name is SaveContext.OrganicModel or SaveContext.BionicModel && g.Objects.Count > 0);
        if (minionGroup == null || minionGroup.Objects.Count == 0)
        {
            return null;
        }

        string model = minionGroup.Name;
        HashSet<string> activeDlcs = SaveContext.GetActiveDlcIds(save);
        GameObjectRecord templateDupe = minionGroup.Objects[0];
        GameObjectRecord newDupe = save.CopyObject(templateDupe, newId: true);

        GameObjectRecord? hq = save.Body.Groups.FirstOrDefault(g => g.Name == "Headquarters")?.Objects.FirstOrDefault();
        newDupe.X = hq != null ? hq.X + 0.5f : templateDupe.X;
        newDupe.Y = hq != null ? hq.Y : templateDupe.Y;

        int newDupeInstanceId = SaveContext.GetInstanceId(newDupe);

        PrefabGroup? proxyGroup = save.Body.Groups.FirstOrDefault(g => g.Name == "MinionAssignablesProxy");
        if (proxyGroup != null && proxyGroup.Objects.Count > 0 && newDupeInstanceId > 0)
        {
            GameObjectRecord newProxy = save.CopyObject(proxyGroup.Objects[0], newId: true);
            int newProxyInstanceId = SaveContext.GetInstanceId(newProxy);
            SetProxyTargetInstanceId(newProxy, newDupeInstanceId);
            proxyGroup.Objects.Add(newProxy);
            if (SaveContext.FindComponent(newDupe, "MinionIdentity")?.Find("assignableProxy") is KObj proxyRef
                && proxyRef.Find("id") is KNumber refIdNum && newProxyInstanceId > 0)
            {
                refIdNum.Bits = unchecked((uint)newProxyInstanceId);
            }
        }

        InventoryService.GetPocketItems(save, newDupe).Clear();
        EnsureValidStateMachines(save, newDupe);

        IReadOnlyList<GameCatalog.PersonalityInfo> allowedPersonalities = catalog.GetPersonalitiesFor(model, activeDlcs);
        string chosen = personalityId?.Trim().ToUpperInvariant() ?? "";
        if (string.IsNullOrEmpty(chosen) || !allowedPersonalities.Any(p => p.Id.Equals(chosen, StringComparison.OrdinalIgnoreCase)))
        {
            var used = new HashSet<string>(minionGroup.Objects.Select(d => GetPersonality(d, catalog)), StringComparer.OrdinalIgnoreCase);
            chosen = allowedPersonalities.FirstOrDefault(p => !used.Contains(p.Id)).Id
                ?? (allowedPersonalities.Count > 0 ? allowedPersonalities[minionGroup.Objects.Count % allowedPersonalities.Count].Id : "MEEP");
        }

        SetPersonality(newDupe, chosen, catalog);
        string prettyName = catalog.TryGetPersonality(chosen, out GameCatalog.PersonalityInfo pInfo)
            ? pInfo.Name
            : catalog.LabelOf(chosen);

        var existingNames = new HashSet<string>(minionGroup.Objects.Select(GetName), StringComparer.OrdinalIgnoreCase);
        if (existingNames.Contains(prettyName))
        {
            int suffix = 2;
            while (existingNames.Contains($"{prettyName} {suffix}")) suffix++;
            prettyName = $"{prettyName} {suffix}";
        }

        SetName(newDupe, prettyName);
        HealAndDestress(save, newDupe);
        minionGroup.Objects.Add(newDupe);
        ScheduleService.AssignDuplicantToLeastLoadedSchedule(save, newDupeInstanceId, isBionic: model == SaveContext.BionicModel);

        if (makeSuper)
        {
            MakeSuperDuplicant(save, newDupe, catalog, 1000);
        }

        UpdateHeaderDuplicantCount(save);
        return newDupe;
    }

    public static bool DeleteDuplicant(ColonySave save, GameObjectRecord dupe)
    {
        int dupeInstanceId = SaveContext.GetInstanceId(dupe);
        bool removed = false;
        foreach (PrefabGroup group in save.Body.Groups.Where(g => g.Name is SaveContext.OrganicModel or SaveContext.BionicModel))
        {
            if (group.Objects.Remove(dupe)) removed = true;
        }

        if (removed && dupeInstanceId > 0)
        {
            PrefabGroup? proxyGroup = save.Body.Groups.FirstOrDefault(g => g.Name == "MinionAssignablesProxy");
            proxyGroup?.Objects.RemoveAll(p =>
                SaveContext.FindComponent(p, "MinionAssignablesProxy") is KObj pc
                && ((pc.Find("target_instance_id") as KNumber)?.Signed == dupeInstanceId
                    || (pc.Find("targetInstanceID") as KNumber)?.Signed == dupeInstanceId));

            ScheduleService.RemoveDuplicantFromSchedules(save, dupeInstanceId);
            UpdateHeaderDuplicantCount(save);
        }

        return removed;
    }

    private static void UpdateHeaderDuplicantCount(ColonySave save)
    {
        try
        {
            save.SetHeaderField("numberOfDuplicants", GetDuplicants(save).Count.ToString(CultureInfo.InvariantCulture));
        }
        catch
        {
        }
    }

    public static void RetargetObjectStateMachines(ColonySave save, GameObjectRecord record, int oldInstanceId, int newInstanceId)
    {
        if (newInstanceId <= 0) return;
        KObj? smc = SaveContext.FindComponent(record, "StateMachineController");
        if (smc == null || !save.TryBindStateMachines(smc, out StateMachineTail tail)) return;

        foreach (StateMachineEntry entry in tail.Entries)
        {
            RetargetStateMachineRawBytes(entry.Raw, oldInstanceId, newInstanceId);
            if (entry.Body?.Tail is byte[] bodyTail)
            {
                RetargetStateMachineRawBytes(bodyTail, oldInstanceId, newInstanceId);
            }
        }

        smc.Tail = ComponentTails.WriteStateMachines(tail, save.Templates);
    }

    private static void RetargetStateMachineRawBytes(byte[] raw, int oldInstanceId, int newInstanceId)
    {
        if (raw == null || raw.Length < 20 || newInstanceId <= 0) return;
        ReadOnlySpan<byte> marker = MasterTargetMarker;
        for (int i = 0; i <= raw.Length - 20; i++)
        {
            if (raw.AsSpan(i, 16).SequenceEqual(marker))
            {
                int currentTarget = BitConverter.ToInt32(raw, i + 16);
                if (oldInstanceId <= 0 || currentTarget == oldInstanceId || currentTarget != newInstanceId)
                {
                    BitConverter.TryWriteBytes(raw.AsSpan(i + 16, 4), newInstanceId);
                }
            }
        }
    }

    public static void EnsureValidStateMachines(ColonySave save, GameObjectRecord dupe, GameCatalog? catalog = null)
    {
        int dupeId = SaveContext.GetInstanceId(dupe);
        if (dupeId <= 0) return;

        catalog ??= GameCatalog.Load();
        var joySet = new HashSet<string>(catalog.JoyTraits, StringComparer.OrdinalIgnoreCase);

        if (SaveContext.FindComponent(dupe, "Klei.AI.Traits")?.Find("TraitIds") is KSequence traitSeq && joySet.Count > 0)
        {
            bool seenJoy = false;
            for (int i = traitSeq.Items.Count - 1; i >= 0; i--)
            {
                if (traitSeq.Items[i] is KText t && t.Value != null && joySet.Contains(t.Value))
                {
                    if (seenJoy) traitSeq.Items.RemoveAt(i);
                    else seenJoy = true;
                }
            }
        }

        KObj? smc = SaveContext.FindComponent(dupe, "StateMachineController");
        if (smc != null && save.TryBindStateMachines(smc, out StateMachineTail tail))
        {
            bool seenJoySm = false;
            for (int i = 0; i < tail.Entries.Count; i++)
            {
                StateMachineEntry entry = tail.Entries[i];
                if (entry.TypeName == "JoyBehaviourMonitor+Instance")
                {
                    if (seenJoySm)
                    {
                        tail.Entries.RemoveAt(i);
                        i--;
                        continue;
                    }

                    seenJoySm = true;
                }

                RetargetStateMachineRawBytes(entry.Raw, -1, dupeId);
                if (entry.Body?.Tail is byte[] bodyTail)
                {
                    RetargetStateMachineRawBytes(bodyTail, -1, dupeId);
                }
            }

            smc.Tail = ComponentTails.WriteStateMachines(tail, save.Templates);
        }
    }

    /// <summary>
    /// Automatically validates and heals every Duplicant before saving:
    /// <list type="bullet">
    /// <item>Strips deprecated or wrong-model skills (e.g. <c>BionicsA1..D2</c> on organic <c>Minion</c>s) so <c>MinionResume.OnSpawn()</c> never crashes.</item>
    /// <item>Strips any invalid <c>saveLoadImmunities</c>/<c>saveLoadEffects</c> not present in <see cref="GameCatalog.Effects"/>.</item>
    /// <item>Repairs invalid DLC/wrong-model personalities using real <see cref="GameCatalog.PersonalitySpecs"/>.</item>
    /// <item>Repairs cloned <c>StateMachineController</c> <c>masterTarget</c> and <c>MinionAssignablesProxy</c> links.</item>
    /// </list>
    /// </summary>
    public static void HealAllDuplicants(ColonySave save, GameCatalog? catalog = null)
    {
        catalog ??= GameCatalog.Load();
        HashSet<string> activeDlcs = SaveContext.GetActiveDlcIds(save);

        PrefabGroup? proxyGroup = save.Body.Groups.FirstOrDefault(g => g.Name == "MinionAssignablesProxy");
        var proxyById = new Dictionary<int, GameObjectRecord>();
        if (proxyGroup != null)
        {
            foreach (GameObjectRecord proxy in proxyGroup.Objects)
            {
                int pid = SaveContext.GetInstanceId(proxy);
                if (pid > 0) proxyById[pid] = proxy;
            }
        }

        var claimedProxies = new HashSet<int>();
        int fallbackIdx = 0;

        foreach (GameObjectRecord dupe in GetDuplicants(save))
        {
            string model = SaveContext.GetDuplicantModel(save, dupe);
            int dupeId = SaveContext.GetInstanceId(dupe);

            EnsureValidStateMachines(save, dupe, catalog);
            StripIncompatibleSkills(save, dupe, catalog);
            StripInvalidEffects(dupe, catalog);

            KObj? identity = SaveContext.FindComponent(dupe, "MinionIdentity");
            if (identity != null && dupeId > 0 && proxyGroup != null)
            {
                int proxyId = (identity.Find("assignableProxy") is KObj pr && pr.Find("id") is KNumber pn) ? (int)pn.Signed : -1;
                if (proxyId > 0 && proxyById.TryGetValue(proxyId, out GameObjectRecord? existingProxy) && claimedProxies.Add(proxyId))
                {
                    SetProxyTargetInstanceId(existingProxy, dupeId);
                }
                else if (proxyGroup.Objects.Count > 0)
                {
                    GameObjectRecord newProxy = save.CopyObject(proxyGroup.Objects[0], newId: true);
                    int newProxyId = SaveContext.GetInstanceId(newProxy);
                    SetProxyTargetInstanceId(newProxy, dupeId);
                    proxyGroup.Objects.Add(newProxy);
                    proxyById[newProxyId] = newProxy;
                    claimedProxies.Add(newProxyId);
                    if (identity.Find("assignableProxy") is KObj proxyRef && proxyRef.Find("id") is KNumber refIdNum && newProxyId > 0)
                    {
                        refIdNum.Bits = unchecked((uint)newProxyId);
                    }
                }
            }

            if (catalog.PersonalitySpecs.Count > 0
                && identity?.Find("personalityResourceId") is KObj hs
                && hs.Find("hash") is KNumber num)
            {
                int hash = (int)num.Signed;
                IReadOnlyList<GameCatalog.PersonalityInfo> validPersonalities = catalog.GetPersonalitiesFor(model, activeDlcs);
                if (validPersonalities.Count > 0 && !validPersonalities.Any(p => ElementNames.Sdbm(p.Id) == hash))
                {
                    GameCatalog.PersonalityInfo replacement = validPersonalities[fallbackIdx++ % validPersonalities.Count];
                    SetPersonality(dupe, replacement.Id, catalog);
                }
            }
        }
    }

    private static void StripInvalidEffects(GameObjectRecord dupe, GameCatalog catalog)
    {
        KObj? effects = SaveContext.FindComponent(dupe, "Klei.AI.Effects");
        if (effects == null) return;

        // Sickness & Disease IDs are NOT Effect IDs and should never sit in saveLoadImmunities
        var nonEffectIds = new HashSet<string>(catalog.Sicknesses, StringComparer.OrdinalIgnoreCase);
        foreach (string d in catalog.Diseases) nonEffectIds.Add(d);
        nonEffectIds.Add("Diarrhea");

        if (effects.Find("saveLoadImmunities") is KSequence immSeq)
        {
            immSeq.Items.RemoveAll(item =>
                item is KObj imm && imm.Find("effectID") is KText id && !string.IsNullOrEmpty(id.Value) && nonEffectIds.Contains(id.Value));
        }
    }

    private static void SetProxyTargetInstanceId(GameObjectRecord proxyRecord, int targetDupeInstanceId)
    {
        if (SaveContext.FindComponent(proxyRecord, "MinionAssignablesProxy") is not KObj proxyComp) return;
        if (proxyComp.Find("target_instance_id") is KNumber snakeNum) snakeNum.Bits = unchecked((uint)targetDupeInstanceId);
        if (proxyComp.Find("targetInstanceID") is KNumber camelNum) camelNum.Bits = unchecked((uint)targetDupeInstanceId);
    }
}

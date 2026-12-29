using System;
using System.Linq;
using Database;
using HarmonyLib;
using Klei.AI;
using Newtonsoft.Json.Linq;
using OniSave.Studio;
using UnityEngine;

namespace OniStudio.Live;

internal sealed class CastEffects
{
    private static readonly Tag[] Tags = { new Tag(LivePowerTags.Invincible), new Tag(LivePowerTags.Thermal),
        new Tag(LivePowerTags.LifeSupport), new Tag(LivePowerTags.Breath) };
    private static readonly System.Action<Health, Health.HealthState> SetState =
        (System.Action<Health, Health.HealthState>)Delegate.CreateDelegate(typeof(System.Action<Health, Health.HealthState>),
            AccessTools.PropertySetter(typeof(Health), nameof(Health.State)));

    private readonly Personality personality, face, hair;
    private readonly ClothingItemResource[] clothes;
    private readonly int? level;
    private readonly bool?[] powers;
    private readonly string[] names;
    private readonly int[] ids;

    internal static object Inspect() => Components.LiveMinionIdentities.Items
        .Where(d => d != null && d.GetMyWorldId() == ClusterManager.Instance.activeWorldId)
        .Select(d => new
        {
            id = d.GetComponent<KPrefabID>().InstanceID, name = d.GetProperName(),
            x = Mathf.FloorToInt(d.transform.position.x), y = Mathf.FloorToInt(d.transform.position.y),
            personality = Db.Get().Personalities.Get(d.personalityResourceId)?.Id,
            model = d.model.Name,
            traits = d.GetComponent<Traits>().GetTraitIds(),
            interests = d.GetComponent<MinionResume>().AptitudeBySkillGroup
                .Select(pair => new { skill = Db.Get().SkillGroups.Get(pair.Key)?.Id, hash = pair.Key.HashValue, value = pair.Value }).ToArray(),
            face = new
            {
                head = d.GetComponent<Accessorizer>().GetAccessory(Db.Get().AccessorySlots.HeadShape)?.Id,
                eyes = d.GetComponent<Accessorizer>().GetAccessory(Db.Get().AccessorySlots.Eyes)?.Id,
                mouth = d.GetComponent<Accessorizer>().GetAccessory(Db.Get().AccessorySlots.Mouth)?.Id
            },
            hair = d.GetComponent<Accessorizer>()?.GetAccessory(Db.Get().AccessorySlots.Hair)?.Id,
            outfit = d.GetComponent<WearableAccessorizer>()?.GetClothingItemsIds(ClothingOutfitUtility.OutfitType.Clothing),
            powers = Tags.Where(t => d.HasTag(t)).Select(t => t.Name).ToArray(),
            health = d.GetComponent<Health>()?.State.ToString(),
            digging = d.GetComponent<AttributeLevels>()?.GetAttributeLevel("Digging")?.GetLevel()
        }).ToArray();

    private static Personality Lookup(JToken id) => id == null ? null :
        Db.Get().Personalities.TryGet(id.Value<string>()) ?? throw new ArgumentException("Unknown personality " + id);

    internal CastEffects(JObject cue, int count)
    {
        personality = Lookup(cue["personality"]);
        face = Lookup(cue["face"]);
        hair = Lookup(cue["hair"]);
        level = cue.Value<int?>("level");
        var all = cue.Value<bool?>("powers");
        powers = new[] { "invincible", "thermal", "lifeSupport", "breath" }.Select(k => cue.Value<bool?>(k)).ToArray();
        if (all.HasValue)
        {
            if (powers.Any(p => p.HasValue)) throw new ArgumentException("Use powers or individual switches, not both.");
            powers = Enumerable.Repeat(all, Tags.Length).ToArray();
        }
        names = cue["names"]?.ToObject<string[]>();
        ids = cue["ids"]?.ToObject<int[]>();
        if (ids != null)
        {
            if (ids.Length == 0 || ids.Distinct().Count() != ids.Length)
                throw new ArgumentException("Select distinct duplicant IDs.");
            foreach (var id in ids) EquipmentOrders.Find(id);
            if (face == null && hair == null && level == null && !powers.Any(p => p.HasValue) && names == null && cue["outfit"] == null)
                throw new ArgumentException("Specify at least one change for the cast.");
        }
        if (names != null && (names.Length != (ids?.Length ?? count) || names.Any(string.IsNullOrWhiteSpace)))
            throw new ArgumentException("Supply one name for every member of the group.");
        if (cue["outfit"] != null)
        {
            clothes = cue["outfit"].Values<string>().Select(id => Db.Get().Permits.ClothingItems.TryGet(id)
                ?? throw new ArgumentException("Unknown clothing item " + id)).ToArray();
            if (clothes.Any(c => c.outfitType != ClothingOutfitUtility.OutfitType.Clothing) ||
                clothes.Select(c => c.Category).Distinct().Count() != clothes.Length)
                throw new ArgumentException("Choose one clothing item per clothing slot.");
        }
    }

    internal void Transform()
    {
        var targets = ids.Select(EquipmentOrders.Find).ToArray();
        for (int i = 0; i < targets.Length; i++) Apply(targets[i], i);
    }

    internal void Spawn(int cell, int index)
    {
        var stats = personality == null ? new MinionStartingStats(is_starter_minion: false) : new MinionStartingStats(personality);
        var prefab = Assets.GetPrefab(BaseMinionConfig.GetMinionIDForModel(stats.personality.model));
        var dupe = Util.KInstantiate(prefab);
        dupe.name = prefab.name;
        Immigration.Instance.ApplyDefaultPersonalPriorities(dupe);
        dupe.transform.SetLocalPosition(Grid.CellToPosCBC(cell, Grid.SceneLayer.Move));
        dupe.SetActive(true);
        stats.Apply(dupe);
        Apply(dupe.GetComponent<MinionIdentity>(), index);
        dupe.GetMyWorld().SetDupeVisited();
    }

    private static void Replace(Accessorizer target, AccessorySlot slot, Accessory accessory)
    {
        if (accessory == null) throw new InvalidOperationException("Missing accessory for " + slot.Id);
        var old = target.GetAccessory(slot);
        if (old == accessory) return;
        if (old != null) target.RemoveAccessory(old);
        target.AddAccessory(accessory);
    }

    private void Apply(MinionIdentity dupe, int index)
    {
        if (names != null) dupe.SetName(names[index]);
        if (face != null || hair != null)
        {
            var slots = Db.Get().AccessorySlots;
            var accessorizer = dupe.GetComponent<Accessorizer>();
            var data = accessorizer.bodyData;
            // Swap individual symbols. Applying another personality's complete
            // body resets accessories, including the dupe's hat and equipment.
            if (face != null)
            {
                var style = MinionStartingStats.CreateBodyData(face);
                data.headShape = style.headShape;
                data.eyes = style.eyes;
                data.mouth = style.mouth;
                Replace(accessorizer, slots.HeadShape, slots.HeadShape.Lookup(data.headShape));
                Replace(accessorizer, slots.Eyes, slots.Eyes.Lookup(data.eyes));
                Replace(accessorizer, slots.Mouth, slots.Mouth.Lookup(data.mouth));
            }
            if (hair != null)
            {
                data.hair = MinionStartingStats.CreateBodyData(hair).hair;
                Replace(accessorizer, slots.Hair, slots.Hair.Lookup(data.hair));
                Replace(accessorizer, slots.HatHair, slots.HatHair.Lookup("hat_" + HashCache.Get().Get(data.hair)));
                accessorizer.UpdateHairBasedOnHat();
            }
            accessorizer.bodyData = data;
        }
        if (clothes != null)
            dupe.GetComponent<WearableAccessorizer>().ApplyClothingItems(ClothingOutfitUtility.OutfitType.Clothing, clothes);
        if (level.HasValue)
        {
            var levels = dupe.GetComponent<AttributeLevels>();
            foreach (var entry in levels)
                levels.SetLevel(entry.attribute.Attribute.Id, level.Value);
        }
        var identity = dupe.GetComponent<KPrefabID>();
        bool owned = identity.HasTag(Tags[0]);
        for (int i = 0; i < Tags.Length; i++)
        {
            if (powers[i] == true) identity.AddTag(Tags[i], true);
            else if (powers[i] == false) identity.RemoveTag(Tags[i]);
        }
        if (!powers[0].HasValue) return;
        var health = dupe.GetComponent<Health>();
        if (health == null || health.State == Health.HealthState.Dead) return;
        if (powers[0].Value) SetState(health, Health.HealthState.Invincible);
        else if (owned && health.State == Health.HealthState.Invincible)
        {
            SetState(health, Health.HealthState.Perfect);
            health.OnHealthChanged(0);
        }
    }
}

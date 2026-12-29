using System;
using System.Collections.Generic;
using System.Linq;
using Klei.AI;
using Newtonsoft.Json.Linq;

namespace OniStudio.Live;

// Observe the running machines. Asking the brain to search for its next chore
// here would run preconditions and could change the thing being inspected.
internal static class Behavior
{
    private static object Work(ChoreConsumer consumer, ChoreGroup group) => new
    {
        group = group.Id, priority = consumer.GetPersonalPriority(group),
        allowedByUser = consumer.IsPermittedByUser(group),
        allowedByTraits = consumer.IsPermittedByTraits(group),
        disabledByTrait = consumer.IsChoreGroupDisabled(group),
        group.userPrioritizable, attribute = group.attribute?.Id,
        effectiveLevel = group.attribute?.Lookup(consumer)?.GetTotalValue()
    };

    private static object Vital(AmountInstance a) => new
    {
        id = a.amount.Id, a.value, min = a.GetMin(), max = a.GetMax(), delta = a.GetDelta(),
        modifiers = Enumerable.Range(0, a.deltaAttribute?.Modifiers.Count ?? 0)
            .Select(i => a.deltaAttribute.Modifiers[i]).Select(m => new { source = m.GetDescription(), m.Value, m.IsMultiplier }).ToArray()
    };

    internal static object Execute(string name, JObject args)
    {
        int id = Actions.Int(args, "dupe", 1, int.MaxValue);
        var dupe = EquipmentOrders.Find(id);
        var consumer = dupe.GetComponent<ChoreConsumer>();
        var db = Db.Get();
        var resume = dupe.GetComponent<MinionResume>();
        if (name == "booster_slots") return MinionMechanics.Boosters(dupe);
        if (name == "attribute_sources") return MinionMechanics.AttributeSources(dupe, args.Value<string>("attribute"));
        if (name is "set_interest" or "set_skill_points" or "set_skill_experience")
        {
            if (!(ScreenState.TopModal() is SkillsScreen)) ScreenState.RequireClear();
            if (name == "set_interest") return MinionMechanics.Interest(dupe, resume, args);
            int earnedBefore = resume.TotalSkillPointsGained;
            float experienceBefore = resume.TotalExperienceGained;
            if (name == "set_skill_experience")
            {
                var xp = args.Value<float?>("experience");
                if (!xp.HasValue || !(xp >= 0) || float.IsInfinity(xp.Value))
                    throw new ArgumentException("Specify finite nonnegative XP.");
                resume.ForceSetSkillPoints(0);
                resume.AddExperience(xp.Value);
            }
            else resume.ForceSetSkillPoints(Actions.Int(args, "points", 0, int.MaxValue));
            return new { id, earnedBefore, experienceBefore, earned = resume.TotalSkillPointsGained,
                experience = resume.TotalExperienceGained, available = resume.AvailableSkillpoints };
        }
        if (name is "skill_tree" or "learn_skill" or "grant_skill" or "unlearn_skill")
        {
            var model = dupe.model.Name;
            var choices = db.Skills.resources.Where(s => !s.deprecated && Game.IsCorrectDlcActiveForCurrentSave(s) &&
                (s.requiredDuplicantModel == null || s.requiredDuplicantModel == model));
            if (name != "skill_tree")
            {
                if (!(ScreenState.TopModal() is SkillsScreen)) ScreenState.RequireClear();
                var skill = choices.SingleOrDefault(s => s.Id == args.Value<string>("skill"))
                    ?? throw new ArgumentException("Unknown skill for this model and colony.");
                if (name == "unlearn_skill")
                {
                    if (!resume.HasMasteredSkill(skill.Id)) throw new InvalidOperationException("Skill is not mastered.");
                    int points = resume.AvailableSkillpoints;
                    bool wasGranted = resume.HasBeenGrantedSkill(skill.Id);
                    if (wasGranted) resume.UngrantSkill(skill.Id);
                    else resume.UnmasterSkill(skill.Id);
                    return new { id, skill = skill.Id, before = points, after = resume.AvailableSkillpoints,
                        wasGranted, mastered = resume.HasMasteredSkill(skill.Id) };
                }
                if (resume.HasMasteredSkill(skill.Id)) throw new InvalidOperationException("Already mastered.");
                if (name == "grant_skill")
                {
                    int points = resume.AvailableSkillpoints;
                    resume.GrantSkill(skill.Id);
                    return new { id, skill = skill.Id, before = points, after = resume.AvailableSkillpoints,
                        granted = resume.HasBeenGrantedSkill(skill.Id), mastered = resume.HasMasteredSkill(skill.Id) };
                }
                var flags = resume.GetSkillMasteryConditions(skill.Id);
                if (!resume.CanMasterSkill(flags))
                    throw new InvalidOperationException("Cannot learn skill. " + string.Join(", ", flags));
                int before = resume.AvailableSkillpoints;
                resume.MasterSkill(skill.Id);
                return new { id, skill = skill.Id, before, after = resume.AvailableSkillpoints, mastered = resume.HasMasteredSkill(skill.Id) };
            }
            return new
            {
                id, model, points = resume.AvailableSkillpoints, earned = resume.TotalSkillPointsGained,
                experience = resume.TotalExperienceGained,
                morale = db.Attributes.QualityOfLife.Lookup(dupe)?.GetTotalValue(),
                expectation = db.Attributes.QualityOfLifeExpectation.Lookup(dupe)?.GetTotalValue(),
                skills = choices.Select(s =>
                {
                    var flags = resume.GetSkillMasteryConditions(s.Id);
                    bool mastered = resume.HasMasteredSkill(s.Id);
                    bool granted = resume.HasBeenGrantedSkill(s.Id);
                    bool canLearn = !mastered && resume.CanMasterSkill(flags);
                    var conditions = flags.Select(f => f.ToString()).ToArray();
                    if (args.Value<bool>("brief"))
                        return (object)new { id = s.Id, name = s.Name, mastered, granted, canLearn, conditions };
                    resume.AptitudeBySkillGroup.TryGetValue(s.skillGroup, out float aptitude);
                    return new
                    {
                        id = s.Id, name = s.Name, s.description, s.skillGroup, s.priorSkills, mastered,
                        granted, aptitude, showsHeart = !granted && aptitude > 0,
                        grantIcon = granted ? resume.GetSkillGrantSourceIcon(s.Id)?.name : null,
                        moraleFromInterest = mastered && !granted ? (int)aptitude : 0,
                        moraleNeed = mastered && !granted ? s.tier + 1 : 0,
                        canLearn,
                        activePerks = s.perks.Where(p => Game.IsCorrectDlcActiveForCurrentSave(p) && resume.HasPerk(p)).Select(p => p.Id).ToArray(),
                        moraleCost = s.GetMoraleExpectation(), conditions,
                        perks = s.perks.Where(p => Game.IsCorrectDlcActiveForCurrentSave(p)).Select(p => p.Id).ToArray()
                    };
                }).ToArray()
            };
        }
        if (name == "training" || name == "set_attribute")
        {
            var levels = dupe.GetComponent<AttributeLevels>();
            if (name == "set_attribute")
            {
                string key = args.Value<string>("attribute");
                var entry = levels.GetAttributeLevel(key) ?? throw new ArgumentException("Unknown trainable attribute for this duplicant.");
                int before = entry.GetLevel();
                levels.SetLevel(key, Actions.Int(args, "level", int.MinValue, int.MaxValue));
                return new { id, attribute = key, before, after = entry.GetLevel(), effective = entry.attribute.GetTotalValue() };
            }
            var attributes = new List<object>();
            foreach (var a in levels)
                attributes.Add(new { id = a.attribute.Attribute.Id, level = a.GetLevel(), effective = a.attribute.GetTotalValue(),
                    a.experience, a.maxGainedLevel, canTrain = a.GetLevel() < a.maxGainedLevel && levels.maxAttributeLevel != 0 });
            return new
            {
                id, attributes, levels.maxAttributeLevel,
                movementMultiplier = BipedTransitionLayer.GetMovementSpeedMultiplier(db.AttributeConverters.MovementSpeed.Lookup(dupe)),
                carryKg = db.Attributes.CarryAmount.Lookup(dupe)?.GetTotalValue(),
                morale = db.Attributes.QualityOfLife.Lookup(dupe)?.GetTotalValue(),
                expectation = db.Attributes.QualityOfLifeExpectation.Lookup(dupe)?.GetTotalValue(),
                converters = db.AttributeConverters.resources.Select(c => c.Lookup(dupe)).Where(c => c != null)
                    .Select(c => new { id = c.converter.Id, attribute = c.converter.attribute.Id,
                        c.converter.multiplier, c.converter.baseValue, value = c.Evaluate() }).ToArray()
            };
        }
        if (name == "set_priority")
        {
            var group = db.ChoreGroups.resources.SingleOrDefault(g => g.Id == args.Value<string>("group"))
                ?? throw new ArgumentException("Unknown chore group. Read behavior first.");
            int priority = Actions.Int(args, "priority", 0, 5);
            var before = Work(consumer, group);
            consumer.SetPersonalPriority(group, priority);
            return new { id, before, after = Work(consumer, group) };
        }
        if (name == "set_amount")
        {
            var amount = db.Amounts.resources.SingleOrDefault(a => a.Id == args.Value<string>("amount"))?.Lookup(dupe)
                ?? throw new ArgumentException("This duplicant has no such amount. Read behavior first.");
            var token = args["value"];
            if (token == null || (token.Type != JTokenType.Float && token.Type != JTokenType.Integer))
                throw new ArgumentException("Supply a numeric value.");
            float value = token.Value<float>();
            if (float.IsNaN(value) || float.IsInfinity(value) || value < amount.GetMin() || value > amount.GetMax())
                throw new ArgumentOutOfRangeException("value", "Outside the current in-game bounds for " + amount.amount.Id);
            var before = Vital(amount);
            amount.ApplyDelta(value - amount.value);
            return new { id, before, after = Vital(amount) };
        }
        var schedule = dupe.GetComponent<Schedulable>().GetSchedule();
        var block = schedule?.GetCurrentScheduleBlock();
        var current = dupe.GetComponent<ChoreDriver>().GetCurrentChore();
        string section = args.Value<string>("section") ?? "all";
        if (section == "work") return new { id, work = db.ChoreGroups.resources.Select(g => Work(consumer, g)).ToArray() };
        if (section == "vitals") return new { id, amounts = db.Amounts.resources.Select(a => a.Lookup(dupe))
            .Where(a => a != null).Select(a => new { id = a.amount.Id, a.value, min = a.GetMin(), max = a.GetMax(), delta = a.GetDelta() }).ToArray() };
        if (section == "chore") return new { id, schedule = schedule?.name, block = block?.GroupId,
            allowed = block?.allowed_types.Select(t => t.Id).ToArray(), current = current?.choreType.Id };
        if (section != "all" && section != "machines") throw new ArgumentException("Unknown behavior section.");
        var machines = new List<object>();
        foreach (var instance in dupe.GetComponent<StateMachineController>())
            machines.Add(new { machine = instance.GetStateMachine().GetType().FullName, state = instance.GetCurrentState()?.longName });
        if (section == "machines") return new { id, machines };
        var effects = dupe.GetComponent<Effects>();
        var personality = db.Personalities.Get(dupe.personalityResourceId);
        return new
        {
            id, name = dupe.GetProperName(), personality = personality.Id,
            stressResponse = personality.stresstrait, joyResponse = personality.joyTrait,
            activeTraits = dupe.GetComponent<Traits>().GetTraitIds(),
            brainRunning = dupe.GetComponent<MinionBrain>().IsRunning(),
            preventInterruption = dupe.HasTag(GameTags.PreventChoreInterruption),
            schedule = schedule?.name, block = block?.GroupId,
            allowed = block?.allowed_types.Select(t => t.Id).ToArray(),
            current = current == null ? null : new
            {
                type = current.choreType.Id, groups = current.choreType.groups?.Select(g => g.Id).ToArray(),
                personalPriority = consumer.GetPersonalPriority(current.choreType),
                current.choreType.interruptPriority, priorityClass = current.masterPriority.priority_class.ToString(),
                priority = current.masterPriority.priority_value
            },
            morale = db.Attributes.QualityOfLife.Lookup(dupe)?.GetTotalValue(),
            expectation = db.Attributes.QualityOfLifeExpectation.Lookup(dupe)?.GetTotalValue(),
            skills = resume.MasteryBySkillID.Where(p => p.Value).Select(p => p.Key).ToArray(),
            grantedSkills = resume.GrantedSkillIDs,
            work = db.ChoreGroups.resources.Select(g => Work(consumer, g)).ToArray(),
            amounts = db.Amounts.resources.Select(a => a.Lookup(dupe)).Where(a => a != null).Select(Vital).ToArray(),
            effects = db.effects.resources.Select(e => effects.Get(e)).Where(e => e != null)
                .Select(e => new { id = e.effect.Id, e.timeRemaining, e.shouldSave }).ToArray(),
            machines
        };
    }
}

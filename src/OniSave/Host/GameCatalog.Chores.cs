namespace OniSave.Host;

public sealed partial class GameCatalog
{
    public sealed record ChoreInfo(string Id, string Label, string Attribute, bool UserPrioritizable,
        string[] Interests, string[] DisablingTraits);

    private sealed class ChoreMetadata
    {
        private readonly Dictionary<string, (string Id, string Attribute, bool Prioritizable)> _fields = new(StringComparer.Ordinal);
        private readonly List<(string Field, string Skill)> _interests = [];
        private readonly List<(string Trait, string Chore)> _restrictions = [];

        // The assignment after Add gives the field referenced by SkillGroups.
        // The personal priority of a missing save entry comes from ChoreConsumer,
        // independent of the default_personal_priority argument to this factory.
        public void ReadGroups(List<RichOp> ops)
        {
            int start = 0;
            for (int i = 0; i < ops.Count; i++)
            {
                if (ops[i] is not { Kind: RichKind.Call, DeclaringName: "ChoreGroups", MemberName: "Add" }) continue;
                var args = ops.GetRange(start, i - start);
                if (ops[i].ParamCount != 6 || i + 1 >= ops.Count ||
                    ops[i + 1] is not { Kind: RichKind.Stfld, DeclaringName: "ChoreGroups", MemberName: string field } ||
                    args.LastOrDefault(x => x.Kind == RichKind.Ldfld && x.DeclaringName == "Attributes").MemberName is not string attribute ||
                    args[^1] is not { Kind: RichKind.PushConst, Value: int editable })
                    throw new InvalidDataException("Unrecognized Database.ChoreGroups.Add registration.");
                int name = args.FindLastIndex(x => x.MemberName == "NAME");
                if (name < 1 || args[name - 1] is not { Kind: RichKind.PushConst, DeclaringName: null, Value: string id })
                    throw new InvalidDataException("Missing chore ID for " + field);
                _fields.Add(field, (id, attribute, editable != 0));
                start = i + 2;
            }
        }

        public void ReadInterests(List<RichOp> ops)
        {
            // Both the primary chore argument and requiredChoreGroups point to
            // chore IDs. A skill can have either, both, or neither.
            int start = 0;
            string? skill = null;
            for (int i = 0; i < ops.Count; i++)
            {
                // Exclude literals passed to the base constructor or a DLC guard.
                if (ops[i] is { Kind: RichKind.Call, MemberName: ".ctor", IsNewObj: false } or
                    { Kind: RichKind.Call, DeclaringName: "DlcManager" })
                {
                    start = i + 1;
                    continue;
                }
                bool ctor = ops[i] is { Kind: RichKind.Call, DeclaringName: "SkillGroup", IsNewObj: true };
                if (!ctor && ops[i].Kind != RichKind.Stfld) continue;
                var segment = ops.GetRange(start, i - start);
                start = i + 1;
                if (ctor)
                {
                    skill = segment.FirstOrDefault(x => x is { Kind: RichKind.PushConst, DeclaringName: null, Value: string }).Value as string;
                    if (string.IsNullOrEmpty(skill)) throw new InvalidDataException("Missing SkillGroup ID.");
                }
                else if (ops[i].MemberName != "requiredChoreGroups") continue;

                foreach (var op in segment)
                    if (op is { Kind: RichKind.Ldfld, DeclaringName: "ChoreGroups", MemberName: string field } && skill != null)
                        _interests.Add((field, skill));
            }
        }

        public void ReadRestrictions(List<RichOp> ops)
        {
            _restrictions.AddRange(ReadTraitTargets(ops, "CreateDisabledTaskTrait"));
            _restrictions.AddRange(ReadTraitTargets(ops, "CreateTrait"));
        }

        public List<ChoreInfo> Finish(Dictionary<string, string> strings)
        {
            if (_fields.Count == 0 || _interests.Count == 0)
                throw new InvalidDataException("Missing installed chore or skill group definitions.");
            var skills = _interests.ToLookup(x => x.Field, x => x.Skill, StringComparer.Ordinal);
            var blockers = _restrictions.ToLookup(x => x.Chore, x => x.Trait, StringComparer.Ordinal);
            // A short token like COOK also occurs in the names of unrelated game objects.
            string Label(string id) => strings.GetValueOrDefault($"STRINGS.DUPLICANTS.CHOREGROUPS.{id.ToUpperInvariant()}.NAME", id);
            return _fields.Select(item => new ChoreInfo(item.Value.Id, Label(item.Value.Id), item.Value.Attribute, item.Value.Prioritizable,
                [.. skills[item.Key].Distinct()], [.. blockers[item.Value.Id].Distinct()])).ToList();
        }
    }
}

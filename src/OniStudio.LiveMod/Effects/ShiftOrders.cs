using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace OniStudio.Live;

internal static class ShiftOrders
{
    internal static object Read()
    {
        var db = Db.Get();
        return new
        {
            hour = ScheduleManager.GetCurrentHour(),
            groups = db.ScheduleGroups.allGroups.Select(g => new
            {
                id = g.Id, g.alarm, allowed = g.allowedTypes.Select(type => type.Id).ToArray()
            }).ToArray(),
            interruptions = new[] { db.ChoreTypes.Sleep, db.ChoreTypes.Eat, db.ChoreTypes.Relax,
                db.ChoreTypes.Dig, db.ChoreTypes.Build, db.ChoreTypes.TopPriority }
                .Select(c => new { id = c.Id, c.interruptPriority }).ToArray(),
            shifts = ScheduleManager.Instance.GetSchedules().Select((s, index) => new
            {
                index, s.name, s.alarmActivated, s.isDefaultForBionics,
                currentIndex = s.GetCurrentBlockIdx(),
                blocks = s.GetBlocks().Select(b => b.GroupId).ToArray(),
                assigned = s.GetAssigned().Select(r => r.Get()).Where(d => d != null)
                    .Select(d => d.GetComponent<KPrefabID>().InstanceID).ToArray()
            }).ToArray()
        };
    }

    internal static object SetAlarms(JObject args)
    {
        var targets = args["targets"] as JArray;
        if (args["enabled"]?.Type != JTokenType.Boolean || targets == null || targets.Count == 0)
            throw new ArgumentException("Provide enabled and one or more schedule targets from schedules.");
        bool enabled = args.Value<bool>("enabled");
        var shifts = ScheduleManager.Instance.GetSchedules();
        var selected = new HashSet<int>();
        foreach (var token in targets)
        {
            if (!(token is JObject target) || target.Count != 2 || target["name"]?.Type != JTokenType.String)
                throw new ArgumentException("Every target requires an index and name.");
            int index = Actions.Int(target, "index", 0, shifts.Count - 1);
            if (!selected.Add(index)) throw new ArgumentException("Duplicate schedule index.");
            if (shifts[index].name != target.Value<string>("name"))
                throw new InvalidOperationException("Schedule changed. Read schedules again.");
        }

        // Validate the entire batch before changing any sound setting.
        int changed = 0;
        foreach (int index in selected)
        {
            if (shifts[index].alarmActivated == enabled) continue;
            shifts[index].alarmActivated = enabled;
            changed++;
        }
        return new { enabled, selected = selected.Count, changed, alarmsOn = shifts.Count(s => s.alarmActivated) };
    }
}

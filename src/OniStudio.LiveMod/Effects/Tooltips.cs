using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace OniStudio.Live;

internal static class Tooltips
{
    // Read ONI's current status data without selecting an object, changing
    // the cursor or constructing a replacement UI.
    internal static object Inspect(KSelectable selectable)
    {
        var statuses = new List<object>();
        var group = selectable.GetStatusItemGroup();
        if (group != null)
        {
            foreach (var entry in group)
            {
                try
                {
                    statuses.Add(new { id = entry.item.Id, name = entry.GetName(), tooltip = entry.item.GetTooltip(entry.data) });
                }
                catch (Exception ex)
                {
                    statuses.Add(new { id = entry.item?.Id, error = ex.GetBaseException().Message });
                }
            }
        }
        var prefab = selectable.GetComponent<KPrefabID>();
        return new { id = prefab?.InstanceID, prefab = prefab?.PrefabTag.Name, name = selectable.GetName(), statuses };
    }

    internal static object ForDupe(int id)
    {
        var selectable = EquipmentOrders.Find(id).GetComponent<KSelectable>();
        if (selectable == null) throw new InvalidOperationException("Duplicant has no selectable status panel.");
        return Inspect(selectable);
    }

    internal static object At(int cell)
    {
        var results = new List<object>();
        var seen = new HashSet<int>();
        for (int layer = 0; layer < (int)ObjectLayer.NumLayers; layer++)
        {
            var obj = Grid.Objects[cell, layer];
            if (obj == null) continue;
            var selectable = obj.GetComponent<KSelectable>();
            if (selectable == null || !seen.Add(selectable.GetInstanceID())) continue;
            results.Add(new { layer = ((ObjectLayer)layer).ToString(), entity = Inspect(selectable) });
        }
        return new { cell, results };
    }

    internal static object Hover()
    {
        var screen = ToolTipScreen.Instance;
        var hover = HoverTextScreen.Instance;
        return new
        {
            worldText = hover != null && hover.isActiveAndEnabled ? hover.drawer?.DescribeDrawnText() : null,
            uiText = screen != null && screen.anchorRoot != null
                ? screen.anchorRoot.GetComponentsInChildren<TextMeshProUGUI>(false)
                    .Where(t => t.isActiveAndEnabled && !string.IsNullOrEmpty(t.text)).Select(t => t.text).ToArray()
                : Array.Empty<string>()
        };
    }
}

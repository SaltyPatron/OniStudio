using System.Text.Json;
using OniSave.Format;
using OniSave.Save;

namespace OniSave.Studio;

/// <summary>
/// Shared save-level query and mutation helpers (active DLCs, component lookup, instance ID allocation,
/// and Duplicant model detection for organic <c>Minion</c> vs <c>BionicMinion</c>).
/// </summary>
public static class SaveContext
{
    public const string OrganicModel = "Minion";
    public const string BionicModel = "BionicMinion";

    public static HashSet<string> GetActiveDlcIds(ColonySave save)
    {
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using JsonDocument doc = save.HeaderDocument;
            JsonElement root = doc.RootElement;
            if (root.TryGetProperty("dlcIds", out JsonElement arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement elem in arr.EnumerateArray())
                {
                    if (elem.ValueKind == JsonValueKind.String)
                    {
                        string? id = elem.GetString();
                        if (!string.IsNullOrWhiteSpace(id))
                        {
                            active.Add(id);
                        }
                    }
                }
            }

            if (root.TryGetProperty("dlcId", out JsonElement single) && single.ValueKind == JsonValueKind.String)
            {
                string? id = single.GetString();
                if (!string.IsNullOrWhiteSpace(id))
                {
                    active.Add(id);
                }
            }
        }
        catch
        {
        }

        return active;
    }

    public static KObj? FindComponent(GameObjectRecord record, string typeName) =>
        record.Components.FirstOrDefault(c => c.TypeName == typeName)?.Body as KObj;

    public static KObj? GetSaveGameComponent(ColonySave save, string componentName)
    {
        GameObjectRecord? sg = save.Body.Groups.FirstOrDefault(g => g.Name == "SaveGame")?.Objects.FirstOrDefault();
        return sg == null ? null : FindComponent(sg, componentName);
    }

    public static int GetInstanceId(GameObjectRecord record)
    {
        KObj? kpid = FindComponent(record, "KPrefabID");
        return (kpid?.Find("InstanceID") as KNumber)?.Signed is long id ? (int)id : -1;
    }

    public static int AllocateInstanceId(ColonySave save)
    {
        if (save.Body.Settings.Find("nextUniqueID") is KNumber next)
        {
            int allocated = (int)next.Signed;
            next.Bits = unchecked((uint)(allocated + 1));
            return allocated;
        }

        throw new SaveFormatException("Cannot allocate an object without nextUniqueID.");
    }

    /// <summary>
    /// Determines whether a Duplicant is an organic <c>Minion</c> or a <c>BionicMinion</c>.
    /// Checks both the owning <see cref="PrefabGroup"/> and <c>MinionIdentity.model</c>.
    /// </summary>
    public static string GetDuplicantModel(ColonySave save, GameObjectRecord dupe)
    {
        if (FindComponent(dupe, "MinionIdentity") is KObj identity && identity.Find("model") is KObj modelTag)
        {
            if (modelTag.Find("name") is KText nameText && !string.IsNullOrWhiteSpace(nameText.Value))
            {
                return nameText.Value.Contains("Bionic", StringComparison.OrdinalIgnoreCase) ? BionicModel : OrganicModel;
            }
        }

        foreach (PrefabGroup group in save.Body.Groups)
        {
            if (group.Name is BionicModel or OrganicModel && group.Objects.Contains(dupe))
            {
                return group.Name;
            }
        }

        if (dupe.Components.Any(c => c.TypeName.Contains("Bionic", StringComparison.OrdinalIgnoreCase)))
        {
            return BionicModel;
        }

        return OrganicModel;
    }

    public static bool IsBionic(ColonySave save, GameObjectRecord dupe) =>
        GetDuplicantModel(save, dupe).Equals(BionicModel, StringComparison.OrdinalIgnoreCase);
}

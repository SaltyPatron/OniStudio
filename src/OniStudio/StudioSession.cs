using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;
using OniSave.Studio;
using ColonyFile = OniSave.Save.ColonyFile;

namespace OniStudio;

public sealed record PickOption(string Display, string Category, string Value)
{
    public override string ToString() => string.IsNullOrEmpty(Category) ? Display : $"{Display}  [{Category}]";
}

/// <summary>
/// Shared reactive session context passed to every modular workspace in Oni Studio.
/// Eliminates tight coupling between tabs and centralizes save state, active DLCs, and cross-workspace navigation.
/// </summary>
public sealed class StudioSession
{
    public ColonySave? Save { get; private set; }

    public ColonyWorld? World { get; private set; }

    public SimGrid? Grid { get; private set; }

    public string? FilePath { get; private set; }

    public bool IsDirty { get; private set; }

    public HashSet<string> ActiveDlcs { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<ColonyFile> HistoryFiles { get; private set; } = [];

    public GameCatalog Catalog => GameCatalog.Load();

    public ElementCatalog Elements => ElementCatalog.Load();

    private ItemIndex? _items;
    public ItemIndex Items => _items ??= new(Catalog, Elements, Save);

    public event Action? SaveChanged;

    public event Action? DataMutated;

    public event Action? DirtyChanged;

    public event Action<int, int>? MapJumpRequested;

    public event Action<int>? WorldSwitchRequested;

    public event Action<string, Action<int, int>>? MapTilePickRequested;

    public event Action<object>? RawInspectRequested;

    public event Action<string>? OpenFileRequested;

    public event Action<string, bool>? StatusMessage;

    public void SetHistory(IReadOnlyList<ColonyFile> files)
    {
        HistoryFiles = files;
    }

    public void Bind(ColonySave? save, ColonyWorld? world, string? filePath)
    {
        bool switchingView = save != null && ReferenceEquals(save, Save);
        Save = save;
        _pendingMoves = false;
        _items = null;
        World = world;
        FilePath = filePath;
        if (!switchingView) IsDirty = false;
        ActiveDlcs = save != null ? SaveContext.GetActiveDlcIds(save) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Grid = (save != null && SimGrid.TryRead(save.Body.Sim, out SimGrid? g)) ? g : null;
        SaveChanged?.Invoke();
        DirtyChanged?.Invoke();
    }

    public event Action? FileSaved;

    public void Saved(string path)
    {
        FilePath = path;
        ClearDirty();
        FileSaved?.Invoke();
    }

    public event Action? NonMapEdit;

    public void MarkDirty(bool mapEdit = false)
    {
        if (!mapEdit) NonMapEdit?.Invoke();
        if (!IsDirty && Save != null)
        {
            IsDirty = true;
            DirtyChanged?.Invoke();
        }
    }

    public void ClearDirty()
    {
        if (IsDirty)
        {
            IsDirty = false;
            DirtyChanged?.Invoke();
        }
    }

    // Moving a selection updates the map immediately. Defer rebuilding lists in hidden
    // workspaces until one is opened, or until the next full data refresh.
    private bool _pendingMoves;
    public void PositionsEdited()
    {
        MarkDirty(mapEdit: true);
        _pendingMoves = true;
    }

    public void FlushPositions()
    {
        if (!_pendingMoves) return;
        _pendingMoves = false;
        DataMutated?.Invoke();
    }

    public void NotifyMutated(string? message = null, bool mapEdit = false)
    {
        MarkDirty(mapEdit);
        _pendingMoves = false;
        DataMutated?.Invoke();
        if (!string.IsNullOrEmpty(message))
        {
            ReportStatus(message, isError: false);
        }
    }

    public void ReportStatus(string message, bool isError = false) =>
        StatusMessage?.Invoke(message, isError);

    public void JumpToMap(int worldX, int worldY) =>
        MapJumpRequested?.Invoke(worldX, worldY);

    public void SwitchWorldAndOpenMap(int worldId) =>
        WorldSwitchRequested?.Invoke(worldId);

    public void RequestMapTilePick(string prompt, Action<int, int> onPicked) =>
        MapTilePickRequested?.Invoke(prompt, onPicked);

    public void InspectRaw(object target) =>
        RawInspectRequested?.Invoke(target);

    public void RequestOpenFile(string path) =>
        OpenFileRequested?.Invoke(path);

    public List<PickOption> BuildSpawnableOptions(string group = "All")
    {
        var picks = new List<PickOption>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        GameCatalog cat = Catalog;
        ElementCatalog elems = Elements;

        int Order(string c) => c switch
        {
            "Food" => 0,
            "Equipment / Suit" => 1,
            "Medical Supplies" => 2, "Ingredients" => 2,
            "Critter" => 3,
            "Critter Egg" => 4,
            "Plant Seed" => 5,
            "Plant" => 6,
            "Artifact" => 7,
            "Item / Entity" => 8,
            _ => 9,
        };

        foreach (GameCatalog.PrefabInfo p in cat.Prefabs.OrderBy(x => Order(x.Category)).ThenBy(x => cat.LabelOf(x.Id), StringComparer.OrdinalIgnoreCase))
        {
            if (!Items.Matches(p.Id, group)) continue;
            if (seen.Add(p.Id)) picks.Add(new PickOption(cat.DisplayOf(p.Id), string.Join(", ", Items.Groups(p.Id)), p.Id));
        }

        foreach (ElementMember em in elems.Members.Where(m => m.Kind is "Solid" or "Liquid" or "Gas").OrderBy(m => m.Kind).ThenBy(m => m.Name))
        {
            if (Items.Matches(em.Name, group) && seen.Add(em.Name)) picks.Add(new PickOption(em.Name, em.Kind, em.Name));
        }

        if (Save != null)
        {
            foreach (string id in InventoryService.GetSpawnablePrefabs(Save, elems, cat))
            {
                if (Items.Matches(id, group) && seen.Add(id))
                {
                    picks.Add(elems.TryGet(id, out ElementMember em)
                        ? new PickOption(em.Name, string.IsNullOrEmpty(em.Kind) ? "Element" : em.Kind, em.Name)
                        : new PickOption(cat.DisplayOf(id), "Save Prefab", id));
                }
            }
        }

        return picks;
    }

    public List<PickOption> BuildElementOptions(bool includeVacuum = true, string? kindFilter = null) =>
        Elements.Members
            .Where(m => (includeVacuum || m.Kind != "Vacuum") && (kindFilter == null || m.Kind.Equals(kindFilter, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(m => m.Kind switch { "Solid" => 0, "Liquid" => 1, "Gas" => 2, _ => 3 })
            .ThenBy(m => m.Name, StringComparer.Ordinal)
            .Select(m => new PickOption(m.Name, m.Kind, m.Name))
            .ToList();
}

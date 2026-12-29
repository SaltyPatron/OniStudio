using OniSave.Format;
using OniSave.Save;
using OniSave.Sim;

namespace OniSave.Studio;

/// <summary>Undo edits to terrain and the additional collections changed by blueprint placement.</summary>
public sealed class MapCheckpoint
{
    private readonly SimGrid? _grid;
    private readonly byte[]? _terrain;
    public GameObjectRecord[]? Moved { get; }
    internal MapCheckpoint(GameObjectRecord[] moved)
    {
        Moved = moved;
        foreach (var obj in moved)
        {
            float x = obj.X, y = obj.Y;
            _restore.Add(() => { obj.X = x; obj.Y = y; });
        }
    }
    private readonly ColonySave? _save;
    private readonly List<Action> _restore = [];

    public MapCheckpoint(SimGrid grid, ColonySave? save = null)
    {
        _grid = grid;
        _terrain = grid.Snapshot();
        _save = save;
        if (save == null) return;

        // Stamping creates fresh objects. Retain existing object references and original order.
        var groups = save.Body.Groups.Select(g => (Group: g, Objects: g.Objects.ToArray())).ToArray();
        _restore.Add(() =>
        {
            save.Body.Groups.Clear();
            foreach (var pair in groups)
            {
                pair.Group.Objects.Clear();
                pair.Group.Objects.AddRange(pair.Objects);
                save.Body.Groups.Add(pair.Group);
            }
        });
        var templates = save.Templates.Templates.ToArray();
        _restore.Add(() => save.Templates.Restore(templates));
        if (save.Body.Settings.Find("nextUniqueID") is KNumber id)
        {
            var old = id.Bits;
            _restore.Add(() => id.Bits = old);
        }
        foreach (string name in new[] { "liquidConduitFlow", "gasConduitFlow" })
        {
            if (save.Body.GameData.Find(name) is not KObj flow) continue;
            foreach (var member in flow.Members.Where(m => m.Name is "serializedIdx" or "versionedSerializedContents"))
            {
                var value = member.Value;
                var items = (value as KSequence)?.Items.ToArray();
                _restore.Add(() =>
                {
                    member.Value = value;
                    if (value is not KSequence seq) return;
                    seq.Items.Clear();
                    seq.Items.AddRange(items!);
                });
            }
        }
    }

    public MapCheckpoint CaptureCurrent() => Moved != null ? new(Moved) : new(_grid!, _save);
    public void Restore()
    {
        _grid?.Restore(_terrain!);
        foreach (var restore in _restore) restore();
    }
}

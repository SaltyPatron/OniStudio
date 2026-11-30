using System.Windows;
using System.Windows.Controls;
using OniSave.Format;
using OniSave.Host;
using OniSave.Save;
using OniSave.Studio;
using OniStudio.Controls;

namespace OniStudio.Views;

/// <summary>
/// Focused, recursive raw inspector over Header JSON, Root, Settings, GameData, PrefabGroups,
/// GameObjectRecords, KValue graphs, and bound Storage/Modifier/StateMachine tails —
/// with interactive breadcrumbs, real game Enum dropdowns, and real StateMachine state dropdowns.
/// </summary>
public partial class RawInspectorWorkspace : UserControl
{
    private readonly StudioSession _session;
    private readonly List<(string Label, object Target)> _navStack = [];

    public RawInspectorWorkspace(StudioSession session)
    {
        InitializeComponent();
        _session = session;
        _session.SaveChanged += Refresh;
    }

    public void InspectTarget(object target)
    {
        _navStack.Clear();
        _navStack.Add((ShortTitle(target), target));
        RenderTop();
    }

    public void Refresh()
    {
        _navStack.Clear();
        FieldsPanel.Children.Clear();
        BreadcrumbBar.Children.Clear();
        BackBtn.IsEnabled = false;
        RebuildTree();
    }

    private void RebuildTree()
    {
        ObjectTree.Items.Clear();
        if (_session.Save == null) return;

        ColonySave save = _session.Save;
        string q = FilterBox.Text.Trim();
        bool Match(string s) => q.Length == 0 || s.Contains(q, StringComparison.OrdinalIgnoreCase);

        var colonyNode = new TreeViewItem { Header = "Colony Sections", IsExpanded = true };
        if (Match("Header JSON")) colonyNode.Items.Add(new TreeViewItem { Header = "Header JSON", Tag = new HeaderSentinel() });
        if (Match("World Root")) colonyNode.Items.Add(new TreeViewItem { Header = "World Root (SaveFileRoot)", Tag = save.Body.Root });
        if (Match("Settings")) colonyNode.Items.Add(new TreeViewItem { Header = "Settings (GameSettings)", Tag = save.Body.Settings });
        if (Match("GameData")) colonyNode.Items.Add(new TreeViewItem { Header = "GameData", Tag = save.Body.GameData });
        if (colonyNode.Items.Count > 0) ObjectTree.Items.Add(colonyNode);

        foreach (PrefabGroup group in save.Body.Groups.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
        {
            var matchedObjs = group.Objects
                .Where(o => Match(group.Name) || Match(DescribeObj(group.Name, o)) || o.Components.Any(c => Match(c.TypeName)))
                .ToList();
            if (matchedObjs.Count == 0) continue;

            var gNode = new TreeViewItem { Header = $"{group.Name} ({matchedObjs.Count})", Tag = group };
            foreach (GameObjectRecord obj in matchedObjs.Take(200))
            {
                gNode.Items.Add(new TreeViewItem { Header = DescribeObj(group.Name, obj), Tag = obj });
            }

            if (matchedObjs.Count > 200)
            {
                gNode.Items.Add(new TreeViewItem { Header = $"… and {matchedObjs.Count - 200} more (narrow filter)" });
            }

            ObjectTree.Items.Add(gNode);
        }
    }

    private string DescribeObj(string prefab, GameObjectRecord obj)
    {
        if (prefab is "Minion" or "BionicMinion") return $"{DuplicantService.GetName(obj)}  ({obj.X:0.#}, {obj.Y:0.#})";
        int id = SaveContext.GetInstanceId(obj);
        return id > 0 ? $"#{id}  ({obj.X:0.#}, {obj.Y:0.#})" : $"({obj.X:0.#}, {obj.Y:0.#})";
    }

    private void FilterChanged(object sender, TextChangedEventArgs e) => RebuildTree();

    private void TreeSelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (ObjectTree.SelectedItem is not TreeViewItem item || item.Tag == null) return;
        if (item.Tag is PrefabGroup) return;
        _navStack.Clear();
        _navStack.Add((item.Header?.ToString() ?? ShortTitle(item.Tag), item.Tag));
        RenderTop();
    }

    private void BackClick(object sender, RoutedEventArgs e)
    {
        if (_navStack.Count <= 1) return;
        _navStack.RemoveAt(_navStack.Count - 1);
        RenderTop();
    }

    private void Push(string label, object next)
    {
        _navStack.Add((label, next));
        RenderTop();
    }

    private static string ShortTitle(object target) => target switch
    {
        HeaderSentinel => "Header",
        GameObjectRecord rec => SaveContext.FindComponent(rec, "MinionIdentity") != null ? DuplicantService.GetName(rec) : $"Object ({rec.X:0.#}, {rec.Y:0.#})",
        KObj obj => obj.TypeName,
        KSequence seq => seq.Summarize(),
        KMap map => map.Summarize(),
        StateMachineTail => "StateMachines",
        ModifierTail => "Modifiers",
        List<StoredItem> => "Storage",
        _ => target.GetType().Name,
    };

    private void RenderBreadcrumbs()
    {
        BreadcrumbBar.Children.Clear();
        for (int i = 0; i < _navStack.Count; i++)
        {
            int idx = i;
            if (i > 0)
            {
                var sep = new TextBlock { Text = " › ", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 2, 0) };
                sep.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
                BreadcrumbBar.Children.Add(sep);
            }

            if (i == _navStack.Count - 1)
            {
                BreadcrumbBar.Children.Add(new TextBlock { Text = _navStack[i].Label, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            }
            else
            {
                var btn = new Button { Content = _navStack[i].Label, Padding = new Thickness(6, 2, 6, 2), FontSize = 12 };
                btn.Click += (_, _) =>
                {
                    while (_navStack.Count > idx + 1) _navStack.RemoveAt(_navStack.Count - 1);
                    RenderTop();
                };
                BreadcrumbBar.Children.Add(btn);
            }
        }
    }

    private void RenderTop()
    {
        FieldsPanel.Children.Clear();
        RenderBreadcrumbs();
        BackBtn.IsEnabled = _navStack.Count > 1;
        if (_navStack.Count == 0 || _session.Save == null) return;

        object current = _navStack[^1].Target;
        switch (current)
        {
            case HeaderSentinel:
                TitleBlock.Text = "Header JSON";
                RenderHeader(_session.Save);
                break;
            case GameObjectRecord record:
                TitleBlock.Text = $"GameObjectRecord  ({record.X:0.##}, {record.Y:0.##}) • {record.Components.Count} components";
                RenderGameObject(record);
                break;
            case KObj obj:
                TitleBlock.Text = obj.Summarize();
                RenderKObj(obj);
                break;
            case KSequence seq:
                TitleBlock.Text = seq.Summarize();
                RenderSequence(seq);
                break;
            case KMap map:
                TitleBlock.Text = map.Summarize();
                RenderMap(map);
                break;
            case StateMachineTail smTail:
                TitleBlock.Text = $"StateMachineController Tail ({smTail.Entries.Count} machines, v{smTail.Version})";
                RenderStateMachines(smTail);
                break;
            case ModifierTail modTail:
                TitleBlock.Text = $"Modifiers Tail ({modTail.Amounts.Count} amounts, {modTail.Sicknesses.Count} sicknesses)";
                RenderModifiers(modTail);
                break;
            case List<StoredItem> stored:
                TitleBlock.Text = $"Storage Inventory ({stored.Count} items)";
                RenderStoredItems(stored);
                break;
        }
    }

    private void RenderHeader(ColonySave save)
    {
        var body = new StackPanel();
        foreach (ColonySave.HeaderField f in save.HeaderFields())
        {
            string key = f.Name;
            var box = new TextBox { Text = f.Text, Width = 380, HorizontalAlignment = HorizontalAlignment.Left };
            box.LostFocus += (_, _) =>
            {
                try { save.SetHeaderField(key, box.Text); _session.MarkDirty(); _session.ReportStatus($"Updated header.{key}."); }
                catch (Exception ex) { _session.ReportStatus(ex.Message, isError: true); }
            };
            body.Children.Add(LabeledRow(f.Name, f.Kind, box));
        }

        FieldsPanel.Children.Add(new SectionCard("Save Header Metadata", null, body));
    }

    private void RenderGameObject(GameObjectRecord record)
    {
        var posBody = new WrapPanel();
        var xf = new NumericField(record.X, -10000, 10000, true, "X:", boxWidth: 80) { Margin = new Thickness(0, 0, 12, 4) };
        var yf = new NumericField(record.Y, -10000, 10000, true, "Y:", boxWidth: 80) { Margin = new Thickness(0, 0, 12, 4) };
        var zf = new NumericField(record.Z, -10000, 10000, true, "Z:", boxWidth: 80);
        xf.ValueCommitted += v => { record.X = (float)v; _session.MarkDirty(); };
        yf.ValueCommitted += v => { record.Y = (float)v; _session.MarkDirty(); };
        zf.ValueCommitted += v => { record.Z = (float)v; _session.MarkDirty(); };
        posBody.Children.Add(xf);
        posBody.Children.Add(yf);
        posBody.Children.Add(zf);
        FieldsPanel.Children.Add(new SectionCard("Transform", null, posBody));

        var compBody = new StackPanel();
        foreach (ComponentRecord comp in record.Components)
        {
            ComponentRecord captured = comp;
            var btn = new Button { Content = $"{comp.TypeName}  —  {comp.Body.Summarize()}", HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 4) };
            btn.IsEnabled = comp.Body is KObj;
            btn.Click += (_, _) => { if (captured.Body is KObj ko) Push(captured.TypeName, ko); };
            compBody.Children.Add(btn);
        }

        FieldsPanel.Children.Add(new SectionCard($"Components ({record.Components.Count})", "Click any component to edit its KValue fields.", compBody));
    }

    private void RenderKObj(KObj obj)
    {
        var body = new StackPanel();
        foreach (KMember m in obj.Members)
        {
            body.Children.Add(BuildValueRow(m.Name, m.Value));
        }

        FieldsPanel.Children.Add(new SectionCard(obj.TypeName, $"{obj.Members.Count} members", body));

        if (_session.Save != null && obj.Tail.Length > 0)
        {
            var tailStack = new StackPanel();
            if (_session.Save.TryBindStateMachines(obj, out StateMachineTail sm))
            {
                var btn = new Button { Content = $"Open StateMachineController Tail ({sm.Entries.Count} machines)" };
                btn.Click += (_, _) => Push("StateMachines", sm);
                tailStack.Children.Add(btn);
            }
            else if (_session.Save.TryBindModifiers(obj, out ModifierTail mods))
            {
                var btn = new Button { Content = $"Open Modifiers Tail ({mods.Amounts.Count} amounts, {mods.Sicknesses.Count} sicknesses)" };
                btn.Click += (_, _) => Push("Modifiers", mods);
                tailStack.Children.Add(btn);
            }
            else if (_session.Save.TryBindStorage(obj, out List<StoredItem> items))
            {
                var btn = new Button { Content = $"Open Storage Tail ({items.Count} stored items)" };
                btn.Click += (_, _) => Push("Storage", items);
                tailStack.Children.Add(btn);
            }
            else
            {
                var rawInfo = new TextBlock { Text = $"Preserved raw custom tail ({obj.Tail.Length:N0} bytes)" };
                rawInfo.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
                tailStack.Children.Add(rawInfo);
            }

            FieldsPanel.Children.Add(new SectionCard("Custom Serialized Tail", null, tailStack));
        }
    }

    private void RenderSequence(KSequence seq)
    {
        var headerBar = new StackPanel { Orientation = Orientation.Horizontal };
        if (_session.Save != null && seq.ItemType != null)
        {
            var addBtn = new Button { Content = "+ Add Blank Item", Padding = new Thickness(8, 2, 8, 2), FontSize = 11 };
            addBtn.Click += (_, _) =>
            {
                if (ValueBlank.TryCreate(seq.ItemType, _session.Save.Templates, out KValue blank))
                {
                    seq.Items.Add(blank);
                    _session.MarkDirty();
                    RenderTop();
                }
            };
            headerBar.Children.Add(addBtn);
        }

        var body = new StackPanel();
        for (int i = 0; i < Math.Min(seq.Items.Count, 200); i++)
        {
            int idx = i;
            var dock = new DockPanel();
            var delBtn = new Button { Content = "✕", Padding = new Thickness(6, 1, 6, 1), FontSize = 11, Margin = new Thickness(8, 0, 0, 6), ToolTip = $"Remove item [{idx}]" };
            delBtn.Click += (_, _) => { seq.Items.RemoveAt(idx); _session.MarkDirty(); RenderTop(); };
            DockPanel.SetDock(delBtn, Dock.Right);
            dock.Children.Add(delBtn);
            dock.Children.Add(BuildValueRow($"[{i}]", seq.Items[i]));
            body.Children.Add(dock);
        }

        if (seq.Items.Count > 200)
        {
            var more = new TextBlock { Text = $"Showing first 200 of {seq.Items.Count:N0} items." };
            more.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            body.Children.Add(more);
        }

        FieldsPanel.Children.Add(new SectionCard(seq.Summarize(), $"{seq.Items.Count:N0} items", body, headerBar));
    }

    private void RenderMap(KMap map)
    {
        var headerBar = new StackPanel { Orientation = Orientation.Horizontal };
        if (_session.Save != null && map.KeyType != null && map.ValueType != null)
        {
            var addBtn = new Button { Content = "+ Add Entry", Padding = new Thickness(8, 2, 8, 2), FontSize = 11 };
            addBtn.Click += (_, _) =>
            {
                if (ValueBlank.TryCreate(map.KeyType, _session.Save.Templates, out KValue k)
                    && ValueBlank.TryCreate(map.ValueType, _session.Save.Templates, out KValue v))
                {
                    map.Entries.Add(new KPair { Key = k, Value = v });
                    _session.MarkDirty();
                    RenderTop();
                }
            };
            headerBar.Children.Add(addBtn);
        }

        var body = new StackPanel();
        for (int i = 0; i < Math.Min(map.Entries.Count, 200); i++)
        {
            int idx = i;
            KPair pair = map.Entries[i];
            var dock = new DockPanel();
            var delBtn = new Button { Content = "✕", Padding = new Thickness(6, 1, 6, 1), FontSize = 11, Margin = new Thickness(8, 0, 0, 6), ToolTip = "Remove dictionary entry" };
            delBtn.Click += (_, _) => { map.Entries.RemoveAt(idx); _session.MarkDirty(); RenderTop(); };
            DockPanel.SetDock(delBtn, Dock.Right);
            dock.Children.Add(delBtn);
            dock.Children.Add(BuildValueRow(pair.Key.Summarize(), pair.Value));
            body.Children.Add(dock);
        }

        if (map.Entries.Count > 200)
        {
            var more = new TextBlock { Text = $"Showing first 200 of {map.Entries.Count:N0} entries." };
            more.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
            body.Children.Add(more);
        }

        FieldsPanel.Children.Add(new SectionCard(map.Summarize(), $"{map.Entries.Count:N0} entries", body, headerBar));
    }

    private void RenderStateMachines(StateMachineTail tail)
    {
        var body = new StackPanel();
        foreach (StateMachineEntry entry in tail.Entries)
        {
            StateMachineEntry e = entry;
            if (_session.Catalog.TryGetStates(e.TypeName, out IReadOnlyList<string> states) && states.Count > 0)
            {
                var picker = new SearchablePicker(320) { HorizontalAlignment = HorizontalAlignment.Left };
                picker.SetOptions(states.Select(s => new PickOption(s, "", s)).ToList(), e.State);
                picker.OptionCommitted += opt => { e.State = opt.Value; _session.MarkDirty(); };
                body.Children.Add(LabeledRow(e.TypeName, e.Body != null ? "parsed" : $"{e.Raw.Length}B", picker));
            }
            else
            {
                var box = new TextBox { Text = e.State, Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
                box.LostFocus += (_, _) => { e.State = box.Text; _session.MarkDirty(); };
                body.Children.Add(LabeledRow(e.TypeName, e.Body != null ? "parsed" : $"{e.Raw.Length}B", box));
            }
        }

        FieldsPanel.Children.Add(new SectionCard($"State Machines ({tail.Entries.Count})", "State dropdowns reflect the exact StateMachine.State hierarchy from Assembly-CSharp.dll.", body));
    }

    private void RenderModifiers(ModifierTail tail)
    {
        var body = new StackPanel();
        foreach (ModifierEntry a in tail.Amounts)
        {
            if (a.Body?.Find("value") is KReal r)
            {
                KReal captured = r;
                var nf = new NumericField(r.Value, -1e9, 1e9, true, boxWidth: 110);
                nf.ValueCommitted += v => { captured.Value = v; _session.MarkDirty(); };
                body.Children.Add(LabeledRow(a.Id, "Amount", nf));
            }
        }

        FieldsPanel.Children.Add(new SectionCard($"Amounts ({tail.Amounts.Count})", null, body));
    }

    private void RenderStoredItems(List<StoredItem> items)
    {
        var body = new StackPanel();
        for (int i = 0; i < items.Count; i++)
        {
            StoredItem item = items[i];
            var btn = new Button { Content = $"[{i}] {item.Tag} ({item.Object.Components.Count} components)", HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 4) };
            btn.Click += (_, _) => Push(item.Tag, item.Object);
            body.Children.Add(btn);
        }

        FieldsPanel.Children.Add(new SectionCard($"Stored Items ({items.Count})", null, body));
    }

    private UIElement BuildValueRow(string name, KValue value)
    {
        switch (value)
        {
            case KBool b:
                {
                    var cb = new CheckBox { IsChecked = b.Value };
                    cb.Checked += (_, _) => { b.Value = true; _session.MarkDirty(); };
                    cb.Unchecked += (_, _) => { b.Value = false; _session.MarkDirty(); };
                    return LabeledRow(name, "bool", cb);
                }
            case KText t:
                {
                    var box = new TextBox { Text = t.Value ?? "", Width = 340, HorizontalAlignment = HorizontalAlignment.Left };
                    box.LostFocus += (_, _) => { t.Value = box.Text; _session.MarkDirty(); };
                    return LabeledRow(name, "string", box);
                }
            case KReal r:
                {
                    var nf = new NumericField(r.Value, -1e15, 1e15, true, boxWidth: 130);
                    nf.ValueCommitted += v => { r.Value = v; _session.MarkDirty(); };
                    return LabeledRow(name, r.IsDouble ? "double" : "float", nf);
                }
            case KNumber n:
                {
                    var nf = new NumericField(n.Signed, long.MinValue, long.MaxValue, false, boxWidth: 130);
                    nf.ValueCommitted += v => { n.Bits = unchecked((ulong)(long)Math.Round(v)); _session.MarkDirty(); };
                    return LabeledRow(name, n.Kind.ToString(), nf);
                }
            case KEnum e:
                {
                    if (_session.Catalog.TryGetEnum(e.TypeName, out IReadOnlyList<GameCatalog.EnumMember> members) && members.Count > 0)
                    {
                        var picker = new SearchablePicker(260) { HorizontalAlignment = HorizontalAlignment.Left };
                        picker.SetOptions(
                            members.Select(m => new PickOption(m.Name, m.Value.ToString(), m.Value.ToString())).ToList(),
                            e.Value.ToString());
                        picker.OptionCommitted += opt => { if (int.TryParse(opt.Value, out int parsed)) { e.Value = parsed; _session.MarkDirty(); } };
                        return LabeledRow(name, e.TypeName, picker);
                    }

                    var nf = new NumericField(e.Value, int.MinValue, int.MaxValue, false, boxWidth: 130);
                    nf.ValueCommitted += v => { e.Value = (int)Math.Round(v); _session.MarkDirty(); };
                    return LabeledRow(name, e.TypeName, nf);
                }
            case KObj or KSequence or KMap:
                {
                    var btn = new Button { Content = $"Open {value.Summarize()} →", HorizontalAlignment = HorizontalAlignment.Left };
                    btn.Click += (_, _) => Push(name, value);
                    return LabeledRow(name, value.GetType().Name, btn);
                }
            default:
                {
                    var tb = new TextBlock { Text = value.Summarize(), VerticalAlignment = VerticalAlignment.Center };
                    tb.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");
                    return LabeledRow(name, value.GetType().Name, tb);
                }
        }
    }

    private static UIElement LabeledRow(string name, string typeHint, UIElement editor)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var n = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = name };
        var t = new TextBlock { Text = typeHint, VerticalAlignment = VerticalAlignment.Center, FontSize = 11, Margin = new Thickness(6, 0, 6, 0) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "App.Muted");

        Grid.SetColumn(n, 0);
        Grid.SetColumn(t, 1);
        Grid.SetColumn(editor, 2);
        grid.Children.Add(n);
        grid.Children.Add(t);
        grid.Children.Add(editor);
        return grid;
    }

    private sealed class HeaderSentinel;
}

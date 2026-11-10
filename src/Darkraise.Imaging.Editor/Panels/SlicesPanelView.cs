using System.ComponentModel;
using Darkraise.Imaging.Documents;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>
/// Projects <see cref="SlicesPanelViewModel"/> into a panel host: the filter box, the count, the list, the empty state
/// and the toolbar, in that tab order, each a direct child of the host.
/// </summary>
public static class SlicesPanelView
{
    public const string FilterName = "SlicesFilter";
    public const string CountName = "SlicesCount";
    public const string EmptyName = "SlicesEmpty";
    public const string ToolbarName = "SlicesToolbar";

    /// <summary>
    /// Builds the panel into <paramref name="host"/> and keeps it in step with <paramref name="model"/> and
    /// <paramref name="actions"/> until the returned attachment is disposed. Enter on a row calls
    /// <paramref name="zoomTo"/> with its slice. A selection change made in the list calls <paramref name="reveal"/>
    /// with the list's current row; a selection pushed in from elsewhere does not.
    /// </summary>
    public static SlicesPanelAttachment Attach(
        Panel host,
        SlicesPanelViewModel model,
        SlicesPanelActions actions,
        Action<SliceId> zoomTo,
        Action<SliceId> reveal
    )
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(zoomTo);
        ArgumentNullException.ThrowIfNull(reveal);
        return new SlicesPanelAttachment(host, model, actions, zoomTo, reveal);
    }
}

/// <summary>An attached Slices panel; disposing it removes everything it added to the host.</summary>
public sealed class SlicesPanelAttachment : IDisposable
{
    private readonly Panel _host;
    private readonly SlicesPanelViewModel _model;
    private readonly SlicesPanelActions _actions;
    private readonly Action<SliceId> _zoomTo;
    private readonly Action<SliceId> _reveal;
    private readonly TextBox _filter;
    private readonly Label _count;
    private readonly SlicesTreeView _tree;
    private readonly Label _empty;
    private readonly WrapPanel _toolbar;
    private readonly Tooltip _flagTip = new();
    private readonly ContextMenu _keyboardMenu = new();
    private readonly SliceAction[] _builtIns;
    private readonly Dictionary<SliceId, TreeNode> _nodesById = [];
    private readonly Dictionary<SliceId, SliceRowModel> _rowsById = [];
    private readonly List<(Button Button, SliceAction Action, Action Click)> _buttons = [];
    private IReadOnlyList<SliceAction> _merged = [];
    private bool _disposed;

    /// <summary>
    /// Set while one side's selection is written onto the other, so the write cannot come back the way it went: the
    /// tree's SelectedNode setter raises SelectionChangedMulti and the shared selection raises SelectedIds.
    /// </summary>
    private bool _reconciling;

    internal SlicesPanelAttachment(
        Panel host,
        SlicesPanelViewModel model,
        SlicesPanelActions actions,
        Action<SliceId> zoomTo,
        Action<SliceId> reveal
    )
    {
        _host = host;
        _model = model;
        _actions = actions;
        _zoomTo = zoomTo;
        _reveal = reveal;
        _builtIns =
        [
            new SliceAction("Rename", "F2", true, true, () => _model.SelectedIds.Count == 1, BeginRenameSelected),
            new SliceAction(
                "Remove",
                "Delete",
                true,
                true,
                () => _model.SelectedIds.Count > 0,
                () => _ = _model.RemoveSelectedAsync()
            ),
        ];

        _filter = new TextBox
        {
            Name = SlicesPanelView.FilterName,
            ShowClearButton = true,
            Placeholder = "Filter…",
            Text = model.Filter,
        };
        _count = new Label { Name = SlicesPanelView.CountName, TextColor = ThemeColor.Muted };
        _tree = new SlicesTreeView
        {
            RowFor = id => _rowsById.GetValueOrDefault(id),
            ActionKey = RunKey,
            NodeContextMenu = _ => BuildMenu(),
            ContextMenu = _keyboardMenu,
        };
        _empty = new Label
        {
            Name = SlicesPanelView.EmptyName,
            Text = SlicesPanelViewModel.EmptyText,
            TextColor = ThemeColor.Muted,
            Wrap = true,
        };
        _toolbar = new WrapPanel { Name = SlicesPanelView.ToolbarName };

        _filter.TextChanged += OnFilterTyped;
        _tree.SelectionChangedMulti += OnTreeSelectionChanged;
        _tree.NodeActivated += OnNodeActivated;
        _tree.NodeRenaming += OnNodeRenaming;
        _tree.NodeRenamed += OnNodeRenamed;
        _tree.HoveredNodeChanged += OnHoveredNodeChanged;
        _model.PropertyChanged += OnModelChanged;
        _actions.Changed += OnActionsChanged;

        // A vertical StackLayout, as the Layers panel has, so the host measures its children's real heights.
        _host.Layout = new StackLayout(Orientation.Vertical, spacing: 4);
        _host.Add(_filter);
        _host.Add(_count);
        _host.Add(_tree);
        _host.Add(_empty);
        _host.Add(_toolbar);

        _actions.Bind(_model, BeginRenameSelected);
        RebuildActions();
        Rebuild();
        RefreshCount();
        RefreshEmpty();
    }

    /// <summary>Selects <paramref name="id"/>'s row and opens its inline rename; an id not in the list does nothing.</summary>
    public void BeginRename(SliceId id)
    {
        if (_disposed || !_nodesById.TryGetValue(id, out var node))
            return;
        _model.SelectRows([id]);
        _tree.BeginRename(node);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _actions.Unbind(_model);
        _filter.TextChanged -= OnFilterTyped;
        _tree.SelectionChangedMulti -= OnTreeSelectionChanged;
        _tree.NodeActivated -= OnNodeActivated;
        _tree.NodeRenaming -= OnNodeRenaming;
        _tree.NodeRenamed -= OnNodeRenamed;
        _tree.HoveredNodeChanged -= OnHoveredNodeChanged;
        _tree.RowFor = null;
        _tree.ActionKey = null;
        _tree.NodeContextMenu = null;
        _tree.ContextMenu = null;
        _model.PropertyChanged -= OnModelChanged;
        _actions.Changed -= OnActionsChanged;
        foreach (var (button, _, click) in _buttons)
            button.Click -= click;
        _flagTip.Target = null;
        _flagTip.Dispose();
        _keyboardMenu.Dispose();
        _host.Remove(_filter);
        _host.Remove(_count);
        _host.Remove(_tree);
        _host.Remove(_empty);
        _host.Remove(_toolbar);
        _host.Layout = null;
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SlicesPanelViewModel.Rows):
                Rebuild();
                break;
            case nameof(SlicesPanelViewModel.CountText):
                RefreshCount();
                break;
            case nameof(SlicesPanelViewModel.IsEmpty):
                RefreshEmpty();
                break;
            case nameof(SlicesPanelViewModel.Filter):
                if (_filter.Text != _model.Filter)
                    _filter.Text = _model.Filter;
                break;
            case nameof(SlicesPanelViewModel.SelectedIds):
                // A selection change repaints and never rebuilds: that keeps a 1,024-row selection within its budget.
                SyncSelection();
                RefreshActionState();
                break;
        }
    }

    private void OnFilterTyped(string text) => _model.Filter = text;

    private void RefreshCount() => _count.Text = _model.CountText;

    private void RefreshEmpty()
    {
        _empty.Visible = _model.IsEmpty;
        _tree.Visible = !_model.IsEmpty;
    }

    /// <summary>Replaces every node wholesale, then puts the selection back on the new nodes.</summary>
    private void Rebuild()
    {
        _tree.Nodes.Clear();
        _nodesById.Clear();
        _rowsById.Clear();
        foreach (var row in _model.Rows)
        {
            var node = new TreeNode { Text = row.Name, Tag = row.Id };
            _nodesById[row.Id] = node;
            _rowsById[row.Id] = row;
            _tree.Nodes.Add(node);
        }
        _tree.RefreshNodes();
        SyncSelection();
        RefreshActionState();
    }

    /// <summary>
    /// Writes the shared selection onto the tree, as the Layers panel does: the first selected row in list order
    /// through <see cref="TreeView.SelectedNode"/>, so the tree records it, then the flag on every other one.
    /// </summary>
    private void SyncSelection()
    {
        if (_reconciling)
            return;
        _reconciling = true;
        try
        {
            var selected = _model.SelectedIds;
            foreach (var node in _nodesById.Values)
                node.IsSelected = false;
            TreeNode? first = null;
            if (!selected.IsEmpty)
                foreach (var row in _model.Rows)
                    if (selected.Contains(row.Id))
                    {
                        first = _nodesById[row.Id];
                        break;
                    }
            _tree.SelectedNode = first;
            foreach (var id in selected)
                if (_nodesById.TryGetValue(id, out var node))
                    node.IsSelected = true;
            _tree.Invalidate();
        }
        finally
        {
            _reconciling = false;
        }
    }

    private void OnTreeSelectionChanged(IReadOnlyList<TreeNode> selected)
    {
        // The list is the tree's own live one, so the guard also keeps a re-entrant sync from rewriting it mid-read.
        if (_reconciling || selected.Count == 0)
            return;
        _reconciling = true;
        try
        {
            _model.SelectRows([.. selected.Select(n => n.Tag).OfType<SliceId>()]);
        }
        finally
        {
            _reconciling = false;
        }
        if (_tree.SelectedNode?.Tag is SliceId current)
            _reveal(current);
    }

    private void OnNodeActivated(TreeNode node)
    {
        if (node.Tag is SliceId id)
            _zoomTo(id);
    }

    private void OnNodeRenaming(TreeNodeRenameEventArgs args)
    {
        if (SlicesPanelViewModel.NormalizeName(args.NewText) is { } name)
            args.NewText = name;
        else
            args.Cancel = true;
    }

    private void OnNodeRenamed(TreeNode node, string text)
    {
        if (node.Tag is SliceId id)
            _ = RenameAsync(id, text);
    }

    /// <summary>The tree already shows the typed name; a rename that ran nothing puts the real one back.</summary>
    private async Task RenameAsync(SliceId id, string text)
    {
        if (!await _model.RenameAsync(id, text).ConfigureAwait(true) && !_disposed)
            Rebuild();
    }

    private void OnHoveredNodeChanged(TreeNode? node)
    {
        if (node?.Tag is SliceId id && _rowsById.GetValueOrDefault(id) is { FlagText: { } text })
        {
            _flagTip.Text = text;
            _flagTip.Target = _tree;
        }
        else
        {
            _flagTip.Target = null;
        }
    }

    private void BeginRenameSelected()
    {
        if (_model.SelectedIds is not { Count: 1 } selected || !_nodesById.TryGetValue(selected.First(), out var node))
            return;
        _tree.BeginRename(node);
    }

    private void OnActionsChanged() => RebuildActions();

    /// <summary>The toolbar's buttons, one per toolbar action, rebuilt with the action list.</summary>
    private void RebuildActions()
    {
        _merged = SlicesPanelActions.Merge(_builtIns, _actions.HostActions);
        foreach (var (button, _, click) in _buttons)
        {
            button.Click -= click;
            _toolbar.Remove(button);
        }
        _buttons.Clear();
        foreach (var action in _merged.Where(a => a.InToolbar))
        {
            var button = new Button
            {
                Text = action.Label,
                Variant = ButtonVariant.Ghost,
                Size = ButtonSize.Sm,
            };
            Action click = () => Run(action);
            button.Click += click;
            _buttons.Add((button, action, click));
            _toolbar.Add(button);
        }
        RefreshActionState();
    }

    /// <summary>Re-reads every action's IsEnabled: the buttons and the keyboard row menu.</summary>
    private void RefreshActionState()
    {
        foreach (var (button, action, _) in _buttons)
            button.Enabled = action.IsEnabled();
        _keyboardMenu.Items.Clear();
        _keyboardMenu.Items.AddRange(MenuItems());
    }

    private ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        menu.Items.AddRange(MenuItems());
        return menu;
    }

    private IEnumerable<MenuItem> MenuItems() =>
        _merged
            .Where(a => a.InRowMenu)
            .Select(action => new MenuItem
            {
                Text = action.Label,
                ShortcutText = action.Shortcut,
                IsEnabled = action.IsEnabled(),
                Command = new RelayCommand(() => Run(action)),
            });

    /// <summary>A key with a bare-key shortcut runs its action when enabled, and is consumed either way.</summary>
    private bool RunKey(int keyCode)
    {
        foreach (var action in _merged)
            if (
                KeyChord.TryParse(action.Shortcut, out var chord)
                && chord is { Ctrl: false, Shift: false, Alt: false }
                && chord.KeyCode == keyCode
            )
            {
                if (action.IsEnabled())
                    action.Invoke();
                return true;
            }
        return false;
    }

    /// <summary>Runs an action from the toolbar or the row menu, then hands focus back to the list.</summary>
    private void Run(SliceAction action)
    {
        if (_disposed || !action.IsEnabled())
            return;
        action.Invoke();
        // A rename has moved focus into its editor, which is still in the panel; taking it back would commit it.
        if (!_tree.IsRenaming)
            FocusTree();
    }

    private void FocusTree()
    {
        for (Control? ancestor = _tree.Parent; ancestor is not null; ancestor = ancestor.Parent)
            if (ancestor is Window window)
            {
                window.SetFocus(_tree);
                return;
            }
    }
}

namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

public partial class TreeView
{
    private bool _renaming;
    private TreeNode? _renameNode;
    private TextBox? _renameBox;
    private bool _renameCommitting;

    // Shared themed host: owns the chrome geometry/painting, the native arrange, and the open-focus
    // handoff; the tree keeps the rename semantics (veto/coerce pipeline, events, editor lifetime).
    private InlineEditorHost? _renameHost;
    private InlineEditorHost RenameHost => _renameHost ??= new InlineEditorHost(this);

    /// <summary>True while an inline rename editor is open.</summary>
    public bool IsRenaming => _renaming;

    /// <summary>Raised before a rename commits; vetoable, and may coerce the new text.</summary>
    public event Action<TreeNodeRenameEventArgs>? NodeRenaming;

    /// <summary>Raised after a rename commits, carrying the final text.</summary>
    public event Action<TreeNode, string>? NodeRenamed;

    /// <summary>Open an inline editor over <paramref name="node"/>'s label.</summary>
    public void BeginRename(TreeNode node)
    {
        if (_renaming)
            CommitRename();

        int index = IndexOfFlat(node);
        if (index < 0)
        {
            RebuildFlatList();
            index = IndexOfFlat(node);
            if (index < 0)
                return; // node is collapsed out of view
        }

        SelectOnly(node);
        _renameNode = node;
        _renaming = true;
        // HostSurfaceOverride: detached-host stamp (host-surface seam) — same rule as hosted rows
        // (TreeView.Hosting): the tree's own plate when bordered, its resolved host when not. The
        // InlineEditorHost stamps InlineHost (native-EDIT mode) when the box opens.
        _renameBox = new TextBox { Text = node.Text, HostSurfaceOverride = ShowBorder ? SurfaceLevel.Base : HostSurface };
        _renameBox.Submitted += OnRenameSubmitted;
        _renameBox.Cancelled += OnRenameCancelled;
        _renameBox.FocusLost += OnRenameBlur;
        ShowRenameEditor(index);
    }

    private void ShowRenameEditor(int index)
    {
        // The host paints the themed chrome (headless-visible) and, under a real window, arranges +
        // focuses the visible native EDIT inside it. Without a rect the TextBox still exists for the
        // commit pipeline.
        if (_renameBox is not null && RenameRect(index) is { } rect)
            RenameHost.Open(_renameBox, rect);
        else
            Invalidate();
    }

    /// <summary>The label rectangle of a flat row in control-content coordinates (where the editor sits).</summary>
    private Layout.Rectangle? RenameRect(int index)
    {
        if (index < 0 || index >= _flatNodes.Count)
            return null;

        var node = _flatNodes[index];
        int border = ShowBorder ? 1 : 0;
        var itemHeight = ItemHeight;
        int contentX = border + NodeContentX(node);

        IconKind? icon = (node.IsExpanded ? node.ExpandedIcon : null) ?? node.Icon;
        if (icon is not null)
            contentX += IconSize + IconGap;

        int y = border + index * itemHeight - _scroller.Offset;
        int contentW = Width - border - contentX - 4;
        return new Layout.Rectangle(contentX, y, Math.Max(48, contentW), itemHeight);
    }

    /// <summary>Commit the open rename: fire <see cref="NodeRenaming"/> (vetoable), write, then <see cref="NodeRenamed"/>.</summary>
    public void CommitRename()
    {
        if (!_renaming || _renameCommitting)
            return;
        if (_renameBox is null || _renameNode is null)
        {
            CloseRenameEditor();
            return;
        }

        var node = _renameNode;
        string newText = _renameBox.Text;
        if (newText == node.Text)
        {
            CloseRenameEditor(); // no change
            return;
        }

        _renameCommitting = true;
        try
        {
            var args = new TreeNodeRenameEventArgs(node, newText);
            NodeRenaming?.Invoke(args);
            if (args.Cancel)
            {
                CloseRenameEditor();
                return;
            }

            node.Text = args.NewText;
            CloseRenameEditor();
            NodeRenamed?.Invoke(node, node.Text);
            Invalidate();
        }
        finally
        {
            _renameCommitting = false;
        }
    }

    /// <summary>Close the rename editor without writing.</summary>
    public void CancelRename()
    {
        if (_renaming)
            CloseRenameEditor();
    }

    private void CloseRenameEditor()
    {
        _renaming = false;
        _renameHost?.Close();
        if (_renameBox is not null)
        {
            _renameBox.Submitted -= OnRenameSubmitted;
            _renameBox.Cancelled -= OnRenameCancelled;
            _renameBox.FocusLost -= OnRenameBlur;
            _renameBox.Dispose();
        }
        _renameBox = null;
        _renameNode = null;
        Invalidate();
    }

    private void OnRenameSubmitted() => CommitRename();

    private void OnRenameCancelled() => CancelRename();

    private void OnRenameBlur()
    {
        if (_renaming && !RenameHost.IsOpening && !_renameCommitting)
            CommitRename();
    }

    // ── Test seams ──
    internal TextBox? RenameBoxForTest => _renameBox;

    /// <summary>The rect the rename editor is placed in (test hook: it is only arranged under a real window).</summary>
    internal Layout.Rectangle? RenameRectForTest(int index) => RenameRect(index);

    internal void SetRenameTextForTest(string text)
    {
        if (_renameBox is not null)
            _renameBox.Text = text;
    }

    internal void ScrollToYForTest(int y) => ScrollToY(y);
}

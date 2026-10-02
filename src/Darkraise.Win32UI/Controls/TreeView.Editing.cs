namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;

public partial class TreeView
{
    private bool _renaming;
    private TreeNode? _renameNode;
    private TextBox? _renameBox;
    private bool _renameCommitting;

    // Shared themed host: owns the editor geometry, the painted render/hit-test seam, and the
    // open-focus handoff; the tree keeps the rename semantics (veto/coerce pipeline, events,
    // editor lifetime).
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
        SettleReveal();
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
        // (TreeView.Hosting): the tree's own plate when bordered, its resolved host when not.
        _renameBox = new TextBox { Text = node.Text, HostSurfaceOverride = ShowBorder ? SurfaceLevel.Base : HostSurface };
        _renameBox.Select(0, node.Text.Length); // data.md: the label starts preselected, so typing replaces it
        _renameBox.Submitted += OnRenameSubmitted;
        _renameBox.Cancelled += OnRenameCancelled;
        _renameBox.FocusLost += OnRenameBlur;
        ShowRenameEditor(index);
    }

    private void ShowRenameEditor(int index)
    {
        // The host renders the box through its painted slot (headless-visible) and, under a real
        // window, focuses its hidden native EDIT. Without a rect the TextBox still exists for the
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

        // The scrollbar reserve is the same one the label paint and ContentRectForIndex subtract:
        // the editor renders in the FOREGROUND pass, above the strip the content pass already drew,
        // so a rect that ignored it would paint an opaque field over the scrollbar.
        int reserve = VisualContentHeight > ViewHeight ? Scrolling.ScrollbarPainter.StripWidth : 0;
        int y = border + _reveal.RowTop(index, itemHeight) - _scroller.Offset;

        // Floors at 0, exactly like ContentRectForIndex — the other consumer of this column. A
        // minimum width cannot be honoured here: on a deep node in a narrow tree it widens the rect
        // past the strip and past the frame, so the editor paints over the scrollbar and its
        // press-forwarding branch (which sits above the scrollbar paths) swallows scrollbar presses.
        // Where the column is too narrow for an editor the tree is too narrow to show that row's
        // label either, and an empty rect degrades safely: it paints nothing and hit-tests to
        // nothing.
        int contentW = Width - border - contentX - 4 - reserve;
        return new Layout.Rectangle(contentX, y, Math.Max(0, contentW), itemHeight);
    }

    /// <summary>True when an editor is open and (x, y) falls inside it — the pointer is over a text
    /// field, not over the row beneath it.</summary>
    private bool IsInsideRenameEditor(int x, int y)
    {
        if (!_renaming || _renameNode is null)
            return false;
        int index = IndexOfFlat(_renameNode);
        if (index < 0 || RenameRect(index) is not { } rect)
            return false;
        return x >= rect.X && x < rect.X + rect.Width && y >= rect.Y && y < rect.Y + rect.Height;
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

    /// <summary>
    /// Re-assert the rename field's keyboard focus from INSIDE the mouse-down dispatch that forwarded
    /// a press to it. <c>InputRouter.SetFocus</c> records the redirect before its same-control early
    /// return, which disarms the router's post-dispatch click focus — without that, the router would
    /// hand focus back to the tree, blur the field, and commit the session the click belongs to.
    /// <c>focusVisible: false</c>: a pointer press must never raise the keyboard focus ring.
    /// </summary>
    private void RefocusRenameEditor()
    {
        if (_renameBox is not null)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(_renameBox, focusVisible: false);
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

    internal InlineEditorHost? RenameHostForTest => _renameHost;

    /// <summary>The rect the rename editor is placed in (test hook: it is only arranged under a real window).</summary>
    internal Layout.Rectangle? RenameRectForTest(int index) => RenameRect(index);

    internal void SetRenameTextForTest(string text)
    {
        if (_renameBox is not null)
            _renameBox.Text = text;
    }

    internal void ScrollToYForTest(int y) => ScrollToY(y);
}

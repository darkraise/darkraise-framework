using System.Collections.Immutable;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>
/// What the Layers panel's footer buttons run (v0.32, D80): the shell's own commands, through the one
/// dispatcher, so a footer button and its menu row cannot disagree about when the command is allowed.
/// </summary>
/// <param name="Invoke">Runs a command.</param>
/// <param name="CanExecute">Whether a command can run now, which greys its button.</param>
/// <param name="IsAvailable">
/// Whether the session has a command at all. A footer button or a right-click row whose command it lacks is
/// left out. Null means every command.
/// </param>
public sealed record LayerActions(
    Action<CommandId> Invoke,
    Func<CommandId, bool> CanExecute,
    Func<CommandId, bool>? IsAvailable = null
)
{
    internal bool Has(CommandId command) => IsAvailable?.Invoke(command) ?? true;
}

/// <summary>
/// Projects <see cref="LayersPanelViewModel"/> onto a framework <see cref="TreeView"/> (FR-UI-05). The
/// model's rows arrive flattened top-to-bottom with a <see cref="Ports.LayerRowInfo.Depth"/>, not as a tree, so
/// every rebuild re-nests them into <see cref="TreeNode.Children"/> — the only mechanism through which the
/// framework tree derives indentation and expand/collapse grouping (<see cref="TreeNode.Level"/> has an
/// internal setter; TreeView computes it from Children during its own flattening, never set here).
/// </summary>
public static class LayersPanelView
{
    /// <summary>
    /// The two strip controls the shipped panel built into <paramref name="host"/>, so a test or the on-screen harness
    /// drives the SAME controls a person would rather than a rebuilt lookalike.
    /// </summary>
    internal static (ScrubField Opacity, ComboBox Blend) StripFor(Panel host)
    {
        var strip = host.Children.OfType<Panel>().First();
        return (Descendants<ScrubField>(strip).First(), Descendants<ComboBox>(strip).First());
    }

    internal static void BeginOpacityScrubForTest(IDisposable attachment) =>
        ((Attachment)attachment).OnOpacityScrubStarted(null, EventArgs.Empty);

    internal static void EndOpacityScrubForTest(IDisposable attachment, bool committed) =>
        ((Attachment)attachment).OnOpacityScrubCompleted(null, new ScrubCompletedEventArgs(committed));

    internal static Rectangle? ClipArrowRectForTest(IDisposable attachment, LayerId id) =>
        ((Attachment)attachment).ClipArrowRects.TryGetValue(id, out var rect) ? rect : null;

    internal static Rectangle? LinkGlyphRectForTest(IDisposable attachment, LayerId id) =>
        ((Attachment)attachment).LinkRects.TryGetValue(id, out var rect) ? rect : null;

    internal static int NodeHeightForTest(Panel host) => host.Children.OfType<LayersTreeView>().Single().NodeHeight;

    internal const string FooterName = "layers-footer";

    internal static IReadOnlyList<Button> FooterButtonsForTest(Panel host) =>
        host.Children.FirstOrDefault(c => c.Name == FooterName) is { } footer ? [.. Descendants<Button>(footer)] : [];

    private static IEnumerable<T> Descendants<T>(Control control)
        where T : Control
    {
        if (control is T typed)
            yield return typed;
        if (control is ContainerControl container)
            foreach (var child in container.Children)
            foreach (var descendant in Descendants<T>(child))
                yield return descendant;
    }

    /// <summary>
    /// PascalCase enum names with spaces inserted, so "SoftLight" reads as "Soft Light" and "AsShot"
    /// reads as "As Shot" -- without a hand-maintained label table that a new enum member could
    /// silently fall out of. Generic and <c>internal</c> rather than private to <see cref="BlendMode"/>
    /// alone: <see cref="DevelopPanelView"/>'s white-balance mode combo needs the identical transform,
    /// and a second copy of this splitter would itself be the kind of parallel table it exists to avoid.
    /// </summary>
    internal static string DisplayNameOf<TEnum>(TEnum mode)
        where TEnum : struct, Enum
    {
        string name = mode.ToString();
        var sb = new System.Text.StringBuilder(name.Length + 4);
        for (int i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && !char.IsUpper(name[i - 1]))
                sb.Append(' ');
            sb.Append(name[i]);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Builds the tree, adds it to <paramref name="host"/>, and keeps it in sync with <paramref name="model"/> until the
    /// returned handle is disposed. With <paramref name="actions"/>, an action footer sits below the tree (v0.32, D80).
    /// Rows take <paramref name="thumbnailSize"/>'s height (spec §6.3); with <paramref name="chooseThumbnailSize"/>,
    /// the context menu ends with the three sizes and a pick is reported there.
    /// </summary>
    public static IDisposable Attach(
        Panel host,
        LayersPanelViewModel model,
        LayerActions? actions = null,
        LayerThumbnailSize thumbnailSize = LayerThumbnailSize.Medium,
        Action<LayerThumbnailSize>? chooseThumbnailSize = null
    )
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(model);
        return new Attachment(host, model, actions, thumbnailSize, chooseThumbnailSize);
    }

    /// <summary>Changes the rows of an attached panel to <paramref name="size"/> without rebuilding it.</summary>
    public static void SetThumbnailSize(IDisposable attachment, LayerThumbnailSize size) =>
        ((Attachment)attachment).ThumbnailSize = size;

    /// <summary>A row's height at <paramref name="size"/> (spec §4.2).</summary>
    internal static int RowHeightFor(LayerThumbnailSize size) =>
        size switch
        {
            LayerThumbnailSize.Small => EditorMetrics.LayerRowSmall,
            LayerThumbnailSize.Large => EditorMetrics.LayerRowLarge,
            _ => EditorMetrics.LayerRowMedium,
        };

    private sealed class Attachment : IDisposable
    {
        private readonly Panel _host;
        private readonly LayersPanelViewModel _model;
        private readonly LayerActions? _actions;
        private readonly LayersTreeView _tree;
        private readonly Panel _strip;
        private readonly Control? _footer;
        private readonly List<(Button Button, Func<bool> Enabled)> _footerButtons = [];
        private readonly List<Tooltip> _footerTooltips = [];
        private readonly ScrubField _opacity;
        private readonly Action<LayerThumbnailSize>? _chooseThumbnailSize;
        private LayerThumbnailSize _thumbnailSize;

        /// <summary>True between the opacity field's ScrubStarted and its ScrubCompleted.</summary>
        private bool _opacityScrubbing;

        internal Dictionary<LayerId, Rectangle> ClipArrowRects { get; } = [];

        internal Dictionary<LayerId, Rectangle> LinkRects { get; } = [];
        private readonly ComboBox _blend;
        private readonly Dictionary<LayerId, TreeNode> _nodesById = [];

        /// <summary>
        /// Set while <see cref="RefreshStrip"/> is writing the document's own values into the two
        /// controls. A control's change event firing because of that write is not a person moving that
        /// control, and must not open an interactive session — the same guard
        /// <see cref="PropertiesPanelView"/> keeps for its own sliders, and for the same session leak.
        /// </summary>
        private bool _refreshingStrip;

        /// <summary>
        /// Rows currently subscribed for a thumbnail repaint, tracked so Rebuild can drop the
        /// subscription cleanly instead of accumulating one per rebuild on a row that survives many —
        /// LayersPanelViewModel.Refresh reuses the same LayerRowModel instance across revisions.
        /// </summary>
        private readonly HashSet<LayerRowModel> _observedRows = [];

        private bool _disposed;

        /// <summary>
        /// Set while one side's selection is being written onto the other, so the write cannot come
        /// back the way it went. Both directions raise: TreeView.SelectedNode raises
        /// SelectionChangedMulti, and LayersPanelViewModel.Select raises SelectedIds.
        /// </summary>
        private bool _reconciling;

        public Attachment(
            Panel host,
            LayersPanelViewModel model,
            LayerActions? actions,
            LayerThumbnailSize thumbnailSize,
            Action<LayerThumbnailSize>? chooseThumbnailSize
        )
        {
            _host = host;
            _model = model;
            _actions = actions;
            _thumbnailSize = thumbnailSize;
            _chooseThumbnailSize = chooseThumbnailSize;
            _tree = new LayersTreeView
            {
                SelectionMode = TreeSelectionMode.Extended,
                AllowDragDrop = true,
                ItemTemplate = PaintLayerRow,
                NodeHeight = RowHeightFor(thumbnailSize),
                // The current row keeps an accent bar at its left edge whether or not the tree has focus: with
                // another panel focused, the row's faint fill alone is the only sign of which layer edits apply to.
                SelectionStyle = TreeSelectionStyle.LeftIndicator,
                SelectionVariant = SemanticVariant.Accent,
                ShowCurrentNodeCueUnfocused = true,
            };
            _tree.SelectionChangedMulti += OnSelectionChangedMulti;
            _tree.NodeDropping += OnNodeDropping;
            _tree.NodeDropped += OnNodeDropped;
            _tree.VisibilityClicked = OnVisibilityClicked;
            _tree.FocusClicked = OnFocusClicked;
            _tree.NodeContextMenu = BuildContextMenu;
            _tree.NodeRenamed += OnNodeRenamed;
            ((INotifyCollectionChanged)_model.Rows).CollectionChanged += OnRowsChanged;
            _model.PropertyChanged += OnModelChanged;

            (_strip, _opacity, _blend) = BuildStrip();

            // The host was a bare Panel with no Layout, which arranges every child to FILL it — fine
            // while the tree was the only child, and wrong the moment there are two.
            //
            // A vertical StackLayout rather than a DockLayout, and the reason is measurement rather
            // than arrangement. Panel's no-Layout branch measures children with UNLIMITED height, so
            // the tree reports the height its rows actually need and the enclosing Collapsible reserves
            // it. DockLayout instead measures against the height it was offered, which the Collapsible
            // hands down as nothing — so a Fill child measures ~0, the tree lays out at 272x0, and the
            // panel ships an invisible layers list. StackLayout measures its main axis with
            // int.MaxValue, exactly as the no-Layout branch did, and the DockPane above already scrolls
            // (ContentOverflow.Vertical) when the rows outgrow the pane.
            //
            // Both stay DIRECT children of the host, which matters: four GuiVerify checks and several
            // app tests reach the tree through LayersHost.Children.OfType<LayersTreeView>(), and a
            // wrapper control would have hidden it from every one of them without failing to compile.
            _host.Layout = new StackLayout(Orientation.Vertical, spacing: 4);
            _host.Add(_strip);
            _host.Add(_tree);
            // After the tree and a direct child of the host, like the strip and the tree themselves.
            if (actions is not null)
            {
                _footer = BuildFooter(actions);
                _host.Add(_footer);
            }
            Rebuild();
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            ((INotifyCollectionChanged)_model.Rows).CollectionChanged -= OnRowsChanged;
            _model.PropertyChanged -= OnModelChanged;
            foreach (var row in _observedRows)
                row.PropertyChanged -= OnRowChanged;
            _observedRows.Clear();
            _tree.SelectionChangedMulti -= OnSelectionChangedMulti;
            _tree.NodeDropping -= OnNodeDropping;
            _tree.NodeDropped -= OnNodeDropped;
            _tree.NodeRenamed -= OnNodeRenamed;
            // Both are properties rather than events, so there is no -= for them: cleared so a tree
            // that outlives this attachment (it is removed below, but a caller may hold a reference)
            // cannot drive a view-model that has been disposed out from under it.
            _tree.VisibilityClicked = null;
            _tree.FocusClicked = null;
            _tree.NodeContextMenu = null;
            _opacity.ScrubStarted -= OnOpacityScrubStarted;
            _opacity.ValueChanged -= OnOpacityChanged;
            _opacity.ScrubCompleted -= OnOpacityScrubCompleted;
            _blend.SelectionChanged -= OnBlendChanged;
            // A scrub interrupted by this teardown fires no ScrubCompleted, and the abandoned session would hold the
            // document's one interactive slot — and the baseline pin behind it — for the rest of its life. Cancelling
            // unconditionally is a no-op when nothing is open, so it is cheap and always correct. It
            // answers only the case this panel can honestly answer for, not the general framework gap.
            _ = CancelScrubForTeardown();
            // Detaches and disposes the tree itself: ShellWindowBuilder re-Attaches on every active-
            // document change, and leaving the old TreeView in host.Children would stack a fresh one on
            // top of it every time (LayersHost has no Layout, so every child is arranged to fill it).
            _host.Remove(_tree);
            _host.Remove(_strip);
            if (_footer is not null)
                _host.Remove(_footer);
            _host.Layout = null;
        }

        internal LayerThumbnailSize ThumbnailSize
        {
            get => _thumbnailSize;
            set
            {
                if (_thumbnailSize == value)
                    return;
                _thumbnailSize = value;
                _tree.NodeHeight = RowHeightFor(value);
                // RefreshNodes re-flattens at the new height and asks the hosts above to measure again.
                _tree.RefreshNodes();
                _tree.Invalidate();
            }
        }

        private async Task CancelScrubForTeardown()
        {
            try
            {
                await _model.CancelOpacityScrubAsync().ConfigureAwait(true);
            }
            catch
            {
                // Nothing is left to report a teardown-time fault to; the panel is already gone.
            }
        }

        private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

        /// <summary>
        /// A selection the panel itself did not make: the Move tool's auto-select reaches
        /// <see cref="LayersPanelViewModel.Select"/> through <c>ToolContext.SelectLayer</c>, and
        /// <see cref="LayersPanelViewModel.Refresh"/> drops ids whose layers a revision deleted. Neither
        /// touches the row LIST, so without this the tree would keep drawing — and reporting — whichever
        /// row it last resolved a click to.
        /// </summary>
        private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(LayersPanelViewModel.SelectedIds))
            {
                // Before the strip is repointed: a selection change mid-drag must commit the gesture to
                // the layer it was dragging, not carry the open session onto the newly selected one.
                // AdjustmentSelectionBinder keeps the same rule for the Properties panel's scrub.
                if (_model.IsScrubbingOpacity)
                    Fire(() => _model.ReleaseOpacityScrubAsync());
                SyncSelection();
                RefreshStrip();
            }
            RefreshFooter();
        }

        /// <summary>
        /// Writes the model's selection onto the tree.
        ///
        /// <para>The primary goes through <see cref="TreeView.SelectedNode"/> rather than
        /// <see cref="TreeNode.IsSelected"/> alone, because the tree keeps its own record of which nodes
        /// are selected and clears the flag only on the nodes it has recorded — a flag set behind its
        /// back is one no later click can clear, which is how two rows ended up reading selected at
        /// once. That setter collapses the selection to one node, so every id after the first is put
        /// back afterwards; the flags are cleared first because the setter's own clear is a no-op when
        /// it decides nothing changed.</para>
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
                _tree.SelectedNode = selected.Count > 0 ? _nodesById.GetValueOrDefault(selected[0]) : null;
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

        /// <summary>
        /// Replaces every node wholesale rather than diffing. The model already reprojects every row on
        /// each document revision (LayersPanelViewModel.Refresh), so a delta mirror would only reconcile
        /// the same Add/Remove/Move the model just resolved, for a tree size that never needs it. One
        /// consequence: a fresh build opens every group expanded, so a manually collapsed group reopens
        /// on the next unrelated edit — the accepted cost of not tracking per-node UI state across
        /// rebuilds.
        /// </summary>
        private void Rebuild()
        {
            // Wholesale, matching the node replacement below: unsubscribe every row this attachment
            // was watching before resubscribing to the current set, rather than diffing, so a row that
            // survives many rebuilds accumulates exactly one subscription rather than one per rebuild.
            foreach (var row in _observedRows)
                row.PropertyChanged -= OnRowChanged;
            _observedRows.Clear();

            _tree.Nodes.Clear();
            _nodesById.Clear();
            RefreshStrip();
            var ancestors = new Stack<TreeNode>();
            foreach (var row in _model.Rows)
            {
                var node = new TreeNode
                {
                    Text = row.Name,
                    Tag = row.Id,
                    IsExpanded = true,
                };
                _nodesById[row.Id] = node;
                if (_observedRows.Add(row))
                    row.PropertyChanged += OnRowChanged;
                while (ancestors.Count > row.Info.Depth)
                    ancestors.Pop();
                if (ancestors.Count == 0)
                    _tree.Nodes.Add(node);
                else
                    ancestors.Peek().Children.Add(node);
                ancestors.Push(node);
            }
            _tree.RefreshNodes();
            // The nodes that carried the selection have just been discarded, and the tree's record of
            // them with them — so the selection is re-applied here rather than stamped onto each node
            // above, which is what left that record empty.
            SyncSelection();
            RefreshFooter();
        }

        /// <summary>
        /// A delivered thumbnail touches neither Rows (Add/Remove/Move) nor SelectedIds, the only two
        /// signals this attachment otherwise listens for, so without this a bitmap could sit on a row
        /// unseen until some unrelated repaint happened to pass over it.
        /// </summary>
        private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(LayerRowModel.Thumbnail) or nameof(LayerRowModel.MaskThumbnail))
                _tree.Invalidate();
            // The strip's own feed. LayersPanelViewModel.Refresh REUSES the same LayerRowModel instance
            // across revisions and rewrites its Info, so an opacity or blend change made anywhere else —
            // the Properties panel, an undo, a .dfp reopen — moves no row in the collection and raises no
            // CollectionChanged for Rebuild to see. Without this the strip would show the value it was
            // given when the row list last actually changed shape.
            else if (e.PropertyName == nameof(LayerRowModel.Info) && ReferenceEquals(sender, _model.PrimaryRow))
                RefreshStrip();
        }

        /// <summary>
        /// LayersPanelViewModel.Select takes one id plus whether to keep the rest — a plain click or a
        /// Ctrl-click. A Shift-range or Ctrl+A instead hands back the whole resulting selection at once
        /// via SelectionChangedMulti, so it is replayed as "clear and select the first id, then toggle
        /// every other id in": the first call always clears the model's selection, so every id toggled in
        /// afterward is guaranteed absent and therefore added, never removed, regardless of what the
        /// model held before.
        /// </summary>
        private void OnSelectionChangedMulti(IReadOnlyList<TreeNode> selected)
        {
            // `selected` is the tree's own live list, so the guard is load-bearing beyond stopping a
            // loop: letting the model's notification re-enter SyncSelection would rewrite that list
            // mid-replay and drop every id after the first.
            if (_reconciling || selected.Count == 0)
                return;
            _reconciling = true;
            try
            {
                _model.Select(ToLayerId(selected[0]), additive: false);
                for (int i = 1; i < selected.Count; i++)
                    _model.Select(ToLayerId(selected[i]), additive: true);
            }
            finally
            {
                _reconciling = false;
            }
        }

        /// <summary>
        /// The framework already refuses a drop onto itself or its own descendant before raising this
        /// (TreeView's own drag-drop validity check); what is left to veto is the domain rule only
        /// LayerDropPlanner knows — dropping Into a non-group, or a target no longer in the document. Run
        /// through the same planner NodeDropped/ApplyDropAsync uses, so a drop that previews as accepted
        /// here is never silently re-rejected there for a different reason.
        /// </summary>
        private void OnNodeDropping(TreeDragEventArgs args)
        {
            var rows = _model.Rows.Select(r => r.Info).ToImmutableArray();
            var dragged = ToLayerIds(args.Dragged);
            if (LayerDropPlanner.Plan(rows, dragged, ToLayerId(args.Target), args.Position) is null)
                args.Cancel = true;
        }

        private void OnNodeDropped(TreeDragEventArgs args)
        {
            // Fire-and-forget, matching every other view-to-viewmodel gesture in this shell
            // (WelcomeView.OpenRecentAsync, TabStripView.CloseAsync): a rejected drop reports through
            // CommandResult, not an exception, so there is nothing here for a catch to do.
            _ = _model.ApplyDropAsync(ToLayerIds(args.Dragged), ToLayerId(args.Target), args.Position, CancellationToken.None);
        }

        /// <summary>
        /// The eye. Fire-and-forget for the same reason the drop is: a refusal — a locked layer, a
        /// layer that has since gone — comes back as a CommandResult, not an exception, so there is
        /// nothing here for a catch to do.
        /// </summary>
        private void OnVisibilityClicked(LayerId id, bool alt) =>
            _ = _model.ToggleVisibilityAsync(id, alt, CancellationToken.None);

        /// <summary>
        /// The click is not suppressed on the tree side (unlike the eye), so this only ever runs
        /// alongside the tree's own selection handling for the same press — never instead of it.
        /// </summary>
        private void OnFocusClicked(LayerId id, MaskFocus focus) => _model.SetFocus(id, focus);

        /// <summary>
        /// The framework has already written the new text onto the node by the time this runs, and it
        /// is the model's reprojection of the engine's answer that decides what the row finally reads:
        /// a rename the engine refuses is undone by the next Rebuild, not left on screen.
        /// </summary>
        private void OnNodeRenamed(TreeNode node, string text)
        {
            if (node.Tag is LayerId id)
                _ = _model.RenameAsync(id, text, CancellationToken.None);
        }

        /// <summary>
        /// The panel's right-click menu, rebuilt per click so every row's enabled state is decided
        /// against the selection as it stands at that moment. The framework has already collapsed the
        /// selection onto the clicked row before calling this (TreeView.OnMouseDown's right-button
        /// branch selects a node outside the current selection and raises SelectionChangedMulti, which
        /// this view forwards to the model), so "the selection" below is the one the user can see.
        ///
        /// <para>A row that cannot apply is disabled rather than absent — the menu keeps its shape, so
        /// nothing moves under the pointer between two right-clicks. Disabling is not the guard,
        /// though: every operation below refuses an empty selection on its own inside
        /// <see cref="LayersPanelViewModel"/>, which is what the chords and the Layer menu rely on
        /// too.</para>
        /// </summary>
        private ContextMenu BuildContextMenu(TreeNode? node)
        {
            var clicked = node?.Tag as LayerId?;
            var row = clicked is { } id ? _model.Rows.FirstOrDefault(r => r.Id == id) : null;
            bool hasSelection = _model.SelectedIds.Count > 0;
            // Right-clicking a node already inside a multi-selection keeps that selection rather than
            // collapsing it onto the clicked node (TreeView.OnMouseDown), so the clicked row and the
            // FIRST selected row can differ. ToggleMaskEnabledAsync and AddMaskAsync/DeleteMaskAsync act
            // on the selection, reading _selected[0] for direction, so the three mask rows below must
            // read the same first-selected row too — matching the Layer menu's FirstSelectedMaskRow
            // (ShellWindowBuilder.cs) — or the label can promise the opposite of what the click does.
            var firstSelectedRow = hasSelection ? _model.Rows.FirstOrDefault(r => r.Id == _model.SelectedIds[0]) : null;

            var menu = new ContextMenu();
            menu.Items.Add(Row("New Layer", true, () => _ = _model.AddEmptyLayerAsync(CancellationToken.None)));
            menu.Items.Add(Row("Duplicate Layer", hasSelection, () => _ = _model.DuplicateSelectedAsync(CancellationToken.None)));
            menu.Items.Add(MenuItem.Separator());
            // Opens the framework's own inline editor over the label; the commit arrives at
            // OnNodeRenamed, so this row and F2 reach RenameAsync by the identical route.
            menu.Items.Add(Row("Rename…", node is not null, () => _tree.BeginRename(node!)));
            menu.Items.Add(MenuItem.Separator());
            bool Has(CommandId command) => _actions?.Has(command) ?? true;

            if (Has(CommandId.GroupLayers))
            {
                menu.Items.Add(Row("Group Layers", hasSelection, () => _ = _model.GroupSelectedAsync(CancellationToken.None)));
                // Ungroup names ONE group rather than acting on the selection, so it follows the clicked
                // row: enabled only where that row is a group.
                menu.Items.Add(
                    Row(
                        "Ungroup Layers",
                        row?.Info.IsGroup == true,
                        () =>
                        {
                            if (clicked is { } group)
                                _ = _model.UngroupAsync(group, CancellationToken.None);
                        }
                    )
                );
            }
            if (Has(CommandId.ClipToBelow))
                menu.Items.Add(
                    Row("Clip to Layer Below", hasSelection, () => _ = _model.ToggleClipToBelowAsync(CancellationToken.None))
                );
            if (Has(CommandId.GroupLayers) || Has(CommandId.ClipToBelow))
                menu.Items.Add(MenuItem.Separator());
            if (Has(CommandId.AddLayerMaskRevealAll))
            {
                // Deliberately shorter than the Layer menu's mask submenu: Apply, From Selection, Hide All
                // and Link/Unlink stay on the menu bar only, so this stays a shortcut rather than a copy.
                menu.Items.Add(
                    Row(
                        "Add Layer Mask",
                        firstSelectedRow is { Info.HasMask: false },
                        () => _ = _model.AddMaskAsync(new MaskInitialContent.RevealAll(), CancellationToken.None)
                    )
                );
                menu.Items.Add(
                    Row(
                        // Mirrors ShellWindowBuilder.RefreshMaskMenuRows' own ternary exactly, including its
                        // null default: no first-selected row reads the same as MaskEnabled == false, so an
                        // empty selection shows "Enable Layer Mask" rather than flipping to "Disable" on null.
                        firstSelectedRow is { Info.MaskEnabled: true }
                            ? "Disable Layer Mask"
                            : "Enable Layer Mask",
                        firstSelectedRow is { Info.HasMask: true },
                        () => _ = _model.ToggleMaskEnabledAsync(CancellationToken.None)
                    )
                );
                menu.Items.Add(
                    Row(
                        "Delete Layer Mask",
                        firstSelectedRow is { Info.HasMask: true },
                        () => _ = _model.DeleteMaskAsync(CancellationToken.None)
                    )
                );
                menu.Items.Add(MenuItem.Separator());
            }
            var delete = Row("Delete Layer", hasSelection, () => _ = _model.DeleteSelectedAsync(CancellationToken.None));
            delete.Variant = SemanticVariant.Destructive;
            menu.Items.Add(delete);
            if (_chooseThumbnailSize is { } choose)
            {
                menu.Items.Add(MenuItem.Separator());
                foreach (var (size, text) in ThumbnailSizeRows)
                    menu.Items.Add(
                        new MenuItem
                        {
                            Text = text,
                            IsChecked = size == _thumbnailSize,
                            Command = new RelayCommand(() => choose(size)),
                        }
                    );
            }
            return menu;
        }

        /// <summary>
        /// The blend list and the opacity field above the tree (FR-UI-05, spec §6.3), in two equal halves. Both act on
        /// the FIRST selected row — the rule the mask rows in <see cref="BuildContextMenu"/> follow, for the same reason.
        /// </summary>
        private (Panel Strip, ScrubField Opacity, ComboBox Blend) BuildStrip()
        {
            var blend = new ComboBox { Placeholder = "Blend", Height = EditorMetrics.FieldHeight };
            foreach (var mode in BlendModes)
                blend.Items.Add(DisplayNameOf(mode));
            var opacity = new ScrubField
            {
                Name = "Opacity",
                Label = "Opacity",
                Unit = "%",
                Min = 0,
                Max = 100,
                Step1 = 1,
                Value = 100,
                Size = ScrubFieldSize.Sm,
            };

            opacity.ScrubStarted += OnOpacityScrubStarted;
            opacity.ValueChanged += OnOpacityChanged;
            opacity.ScrubCompleted += OnOpacityScrubCompleted;
            blend.SelectionChanged += OnBlendChanged;

            var strip = new UniformGrid { Columns = 2, HSpacing = ThemeManager.Current.SpacingSm };
            strip.Add(blend);
            strip.Add(opacity);
            return (strip, opacity, blend);
        }

        private static readonly (LayerThumbnailSize Size, string Text)[] ThumbnailSizeRows =
        [
            (LayerThumbnailSize.Small, "Small Thumbnails"),
            (LayerThumbnailSize.Medium, "Medium Thumbnails"),
            (LayerThumbnailSize.Large, "Large Thumbnails"),
        ];

        private static readonly (string Label, CommandId Id)[] AdjustmentItems =
        [
            ("Curves", CommandId.NewAdjustmentCurves),
            ("Levels", CommandId.NewAdjustmentLevels),
            ("Hue/Saturation", CommandId.NewAdjustmentHueSaturation),
            ("Brightness/Contrast", CommandId.NewAdjustmentBrightnessContrast),
            ("Exposure", CommandId.NewAdjustmentExposure),
            ("Vibrance", CommandId.NewAdjustmentVibrance),
            ("Color Balance", CommandId.NewAdjustmentColorBalance),
            ("Black & White", CommandId.NewAdjustmentBlackAndWhite),
            ("Invert", CommandId.NewAdjustmentInvert),
        ];

        /// <summary>
        /// The panel's action footer (v0.32, D80): the five things a person does to layers most often,
        /// each a command the menus already carry, greyed exactly when its menu row is.
        /// </summary>
        private Inline BuildFooter(LayerActions actions)
        {
            var footer = new Inline { Name = FooterName, Gap = StackGap.Xs };

            Button Add(IconKind icon, string tip, CommandId? command, string? description, Action run, Func<bool> enabled)
            {
                var button = new Button
                {
                    Icon = icon,
                    Variant = ButtonVariant.Ghost,
                    Size = ButtonSize.Sm,
                    Command = new RelayCommand(run),
                };
                _footerTooltips.Add(
                    command is { } id
                        ? EditorTooltips.Command(button, id, tip)
                        : EditorTooltips.Rich(button, tip, null, description)
                );
                _footerButtons.Add((button, enabled));
                footer.Add(button);
                return button;
            }

            Button Run(IconKind icon, string tip, CommandId id) =>
                Add(icon, tip, id, null, () => actions.Invoke(id), () => actions.CanExecute(id));

            Run(IconKind.Plus, "New Layer", CommandId.NewLayer);
            if (actions.Has(CommandId.AddLayerMaskRevealAll))
                Run(IconKind.SquareDashed, "Add Layer Mask", CommandId.AddLayerMaskRevealAll);
            Button? adjustment = null;
            if (AdjustmentItems.Any(i => actions.Has(i.Id)))
                adjustment = Add(
                    IconKind.SlidersHorizontal,
                    "New Adjustment Layer",
                    null,
                    "Adds an adjustment layer above the selected layer.",
                    () =>
                    {
                        var menu = new ContextMenu();
                        foreach (var (label, id) in AdjustmentItems)
                            menu.Items.Add(new MenuItem { Text = label, Command = new RelayCommand(() => actions.Invoke(id)) });
                        menu.ShowAtControl(adjustment!);
                    },
                    () => AdjustmentItems.Any(i => actions.CanExecute(i.Id))
                );
            if (actions.Has(CommandId.GroupLayers))
                Run(IconKind.FolderPlus, "Group Layers", CommandId.GroupLayers);
            Run(IconKind.Trash2, "Delete Layer", CommandId.DeleteLayer);
            return footer;
        }

        private void RefreshFooter()
        {
            foreach (var (button, enabled) in _footerButtons)
                button.Enabled = enabled();
        }

        /// <summary>
        /// The engine's own declaration order, so the index a <see cref="ComboBox"/> reports maps back
        /// to a mode by position and there is no parallel table to keep in step.
        /// </summary>
        private static readonly BlendMode[] BlendModes = Enum.GetValues<BlendMode>();

        internal void OnOpacityScrubStarted(object? sender, EventArgs e) => _opacityScrubbing = true;

        /// <summary>
        /// A scrub step, or a change with no scrub under it — a typed value or an arrow key. Only a scrub has a
        /// terminator coming, so anything else scrubs and commits in one go: one change, one history entry, and no
        /// session left holding the document's single interactive slot.
        /// </summary>
        private void OnOpacityChanged(double percent)
        {
            if (_refreshingStrip)
                return; // the document's own value being written back, not a person moving the control
            bool scrubbing = _opacityScrubbing;
            Fire(async () =>
            {
                await _model.ScrubOpacityAsync(percent).ConfigureAwait(true);
                if (!scrubbing)
                    await _model.ReleaseOpacityScrubAsync().ConfigureAwait(true);
            });
        }

        /// <summary>The scrub ended: committed as one entry, or rolled back when Escape ended it.</summary>
        internal void OnOpacityScrubCompleted(object? sender, ScrubCompletedEventArgs e)
        {
            _opacityScrubbing = false;
            Fire(() => e.Committed ? _model.ReleaseOpacityScrubAsync() : _model.CancelOpacityScrubAsync());
        }

        private void OnBlendChanged(int index)
        {
            if (_refreshingStrip || index < 0 || index >= BlendModes.Length)
                return;
            Fire(() => _model.SetSelectedBlendAsync(BlendModes[index]));
        }

        /// <summary>
        /// Writes the first selected row's opacity and blend into the two controls, and disables both
        /// when nothing is selected.
        ///
        /// <para><b>Never into a control the person is dragging.</b> Each preview revision raises a row
        /// refresh, so writing the engine's echo back would snap the thumb out from under the thumb that
        /// caused it. A live scrub names the one control to skip, exactly as
        /// <see cref="PropertiesPanelView"/> skips its own; the value setter also no-ops
        /// when the value has not actually changed, so the other controls cost nothing.</para>
        /// </summary>
        private void RefreshStrip()
        {
            var row = _model.PrimaryRow;
            _refreshingStrip = true;
            try
            {
                _opacity.Enabled = row is not null;
                _blend.Enabled = row is not null;
                if (row is null)
                    return;
                if (!_opacityScrubbing)
                    _opacity.Value = Math.Round(row.Info.Opacity * 100d);
                int index = Array.IndexOf(BlendModes, row.Info.Blend);
                if (index >= 0)
                    _blend.SelectedIndex = index;
            }
            finally
            {
                _refreshingStrip = false;
            }
        }

        /// <summary>
        /// Runs an async panel action and swallows nothing silently that a person could act on — the
        /// panel has no error sink of its own, so a fault surfaces the same way every other fire-and-
        /// forget gesture in this view does.
        /// </summary>
        private static void Fire(Func<Task> action) => _ = action();

        private static MenuItem Row(string text, bool enabled, Action invoke) =>
            new()
            {
                Text = text,
                IsEnabled = enabled,
                Command = new RelayCommand(invoke),
            };

        private static LayerId ToLayerId(TreeNode node) => (LayerId)node.Tag!;

        private static ImmutableArray<LayerId> ToLayerIds(IReadOnlyList<TreeNode> nodes) => [.. nodes.Select(ToLayerId)];

        /// <summary>
        /// Draws one row's content (spec §6.3): the clip arrow when the layer clips, the layer box, the link and the mask
        /// box when there is a mask, the name over a second line, then the effect badge, the lock and the eye packed
        /// right-to-left. Content only — the tree already painted the row's selection and hover fill, indent guides
        /// and expand arrow. A row being dragged away paints faint in its own slot.
        /// </summary>
        private void PaintLayerRow(IDrawingContext ctx, TreeViewItemContext itemCtx)
        {
            if (itemCtx.Node.Tag is not LayerId id)
                return;
            var row = _model.Rows.FirstOrDefault(r => r.Id == id);
            if (row is null)
                return; // the row vanished between paint frames; the next rebuild drops the node too

            bool dimmed = _tree.IsDragged(itemCtx.Node);
            if (dimmed)
                ctx.PushOpacity(LayersTreeView.DraggedSlotOpacity);
            try
            {
                PaintRowContent(ctx, itemCtx, id, row);
            }
            finally
            {
                if (dimmed)
                    ctx.PopOpacity();
            }
        }

        private void PaintRowContent(IDrawingContext ctx, TreeViewItemContext itemCtx, LayerId id, LayerRowModel row)
        {
            var tokens = itemCtx.Tokens;
            var bounds = itemCtx.Bounds;
            var info = row.Info;
            int gap = tokens.SpacingSm;
            int glyph = EditorMetrics.SmallGlyph;
            // The lifted copy of a dragged row repaints it elsewhere; only the real row's geometry is recorded.
            bool record = !_tree.PaintingLifted;
            var lead = Leading(bounds, _thumbnailSize, info.ClipsToBelow, tokens.SpacingXs);
            var eye = VisibilityRect(bounds);

            if (record)
            {
                ClipArrowRects.Remove(id);
                LinkRects.Remove(id);
            }

            if (lead.Clip is { } clip)
            {
                TreeViewItemContext.DrawIcon(ctx, IconKind.CornerLeftDown, clip.X, clip.Y, clip.Width, tokens.ForegroundMuted);
                if (record)
                    ClipArrowRects[id] = clip;
            }

            PaintLayerBox(ctx, tokens, lead.Layer, row);

            if (info.HasMask)
            {
                if (info.MaskLinked)
                {
                    TreeViewItemContext.DrawIcon(
                        ctx,
                        IconKind.Link,
                        lead.Link.X,
                        lead.Link.Y,
                        lead.Link.Width,
                        tokens.ForegroundMuted
                    );
                    if (record)
                        LinkRects[id] = lead.Link;
                }
                PaintMaskBox(ctx, tokens, lead.Mask, row);
            }

            // Only the selected row names its edit target, since that is the row edits apply to. Drawn even without
            // a mask, around the layer box, so the affordance does not blink in and out of existence as masks come
            // and go. The same rectangles become the focus hit zones on every row.
            var focusRect = info.HasMask && row.MaskFocus == MaskFocus.Mask ? lead.Mask : lead.Layer;
            if (itemCtx.IsSelected)
                ctx.DrawRectangle(focusRect.X, focusRect.Y, focusRect.Width, focusRect.Height, tokens.Primary.Base, 1f);
            _tree.RecordFocusRects(id, lead.Layer, info.HasMask ? lead.Mask : null);

            float inset = (eye.Width - glyph) / 2f;
            TreeViewItemContext.DrawIcon(
                ctx,
                row.IsVisible ? IconKind.Eye : IconKind.EyeOff,
                eye.X + inset,
                eye.Y + inset,
                glyph,
                tokens.ForegroundMuted
            );
            _tree.RecordVisibilityRect(id, eye);

            float glyphY = bounds.Y + ((bounds.Height - glyph) / 2f);
            float trailingRight = eye.X;
            if (info.Locks != LayerLocks.None)
            {
                trailingRight -= glyph + gap;
                TreeViewItemContext.DrawIcon(ctx, IconKind.Lock, trailingRight, glyphY, glyph, tokens.ForegroundMuted);
            }
            if (info.HasEffects)
            {
                trailingRight -= glyph + gap;
                TreeViewItemContext.DrawIcon(ctx, IconKind.Sparkles, trailingRight, glyphY, glyph, tokens.ForegroundMuted);
                _tree.RecordEffectBadgeRect(id, new Rectangle((int)trailingRight, (int)glyphY, glyph, glyph));
            }

            float textX = (info.HasMask ? lead.Mask.Right : lead.Layer.Right) + gap;
            float textWidth = Math.Max(0, trailingRight - gap - textX);
            var nameColor = itemCtx.Node.Foreground ?? tokens.Foreground;
            string? second = _thumbnailSize == LayerThumbnailSize.Small ? null : SecondLine(info);
            if (second is null)
            {
                ThemeRenderer.DrawText(
                    ctx,
                    row.Name,
                    nameColor,
                    textX,
                    bounds.Y,
                    textWidth,
                    bounds.Height,
                    tokens.FontSizeMd,
                    tokens.FontWeightNormal,
                    hAlign: 0,
                    vAlign: 1,
                    trim: true
                );
                return;
            }
            float half = bounds.Height / 2f;
            ThemeRenderer.DrawText(
                ctx,
                row.Name,
                nameColor,
                textX,
                bounds.Y,
                textWidth,
                half,
                tokens.FontSizeMd,
                tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 2,
                trim: true
            );
            ThemeRenderer.DrawText(
                ctx,
                second,
                tokens.ForegroundMuted,
                textX,
                bounds.Y + half,
                textWidth,
                half,
                tokens.FontSizeSm,
                tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 0
            );
        }

        /// <summary>
        /// The row's second line (spec §6.3): "Group · N layers" for a group, else the blend mode and opacity, with
        /// "hidden" appended while the layer is hidden.
        /// </summary>
        private string SecondLine(LayerRowInfo info)
        {
            string text;
            if (info.IsGroup)
            {
                int children = _model.ChildCountOf(info.Id);
                text = string.Create(CultureInfo.InvariantCulture, $"Group · {children} {(children == 1 ? "layer" : "layers")}");
            }
            else
            {
                int percent = (int)Math.Round(info.Opacity * 100d);
                text = string.Create(CultureInfo.InvariantCulture, $"{DisplayNameOf(info.Blend)} · {percent}%");
            }
            return info.IsVisible ? text : text + " · hidden";
        }

        /// <summary>The layer box: the thumbnail fitted inside, or a glyph — the adjustment's own for an adjustment layer.</summary>
        private static void PaintLayerBox(IDrawingContext ctx, ThemeTokens tokens, Rectangle box, LayerRowModel row)
        {
            ctx.FillRectangle(box.X, box.Y, box.Width, box.Height, tokens.SurfaceSunken);
            if (row.HasThumbnail && row.Thumbnail is { } thumbnail)
            {
                // Behind the picture, so a layer with nothing in it reads as transparent rather than as a dark box.
                var (baseTone, alternate) = CanvasControl.CheckerColors(tokens);
                CanvasControl.PaintCheckerboard(
                    ctx,
                    box,
                    (box.X, box.Y, box.Width, box.Height),
                    EditorMetrics.LayerThumbChecker,
                    baseTone,
                    alternate
                );
                DrawFitted(ctx, box, thumbnail);
            }
            else
            {
                int side = Math.Min(EditorMetrics.Glyph, Math.Min(box.Width, box.Height));
                float x = box.X + ((box.Width - side) / 2f);
                float y = box.Y + ((box.Height - side) / 2f);
                if (row.Info.Adjustment is { } kind && AdjustmentDefaults.Tier1.Contains(kind))
                    EditorGlyphs.For(kind)(ctx, x, y, side, tokens.ForegroundMuted);
                else
                    TreeViewItemContext.DrawIcon(
                        ctx,
                        row.Info.IsGroup ? IconKind.Folder : IconKind.Image,
                        x,
                        y,
                        side,
                        tokens.ForegroundMuted
                    );
            }
            ctx.DrawRectangle(box.X, box.Y, box.Width, box.Height, tokens.BorderSubtle, 1f);
        }

        /// <summary>The mask box, with the red slash that is the only sign of a disabled mask.</summary>
        private static void PaintMaskBox(IDrawingContext ctx, ThemeTokens tokens, Rectangle box, LayerRowModel row)
        {
            ctx.FillRectangle(box.X, box.Y, box.Width, box.Height, tokens.SurfaceSunken);
            int side = Math.Min(EditorMetrics.Glyph, Math.Min(box.Width, box.Height));
            float x = box.X + ((box.Width - side) / 2f);
            float y = box.Y + ((box.Height - side) / 2f);
            // The mask bitmap is opaque, so premultiplying it is a no-op; one conversion path for both boxes.
            if (row.HasMaskThumbnail && row.MaskThumbnail is { } mask)
                DrawFitted(ctx, box, mask);
            else
                TreeViewItemContext.DrawIcon(ctx, IconKind.Image, x, y, side, tokens.ForegroundMuted);

            // MaskSampling.TileCache.Coverage8 returns 255 while disabled, so the thumbnail alone renders identically
            // to a reveal-all mask.
            if (!row.Info.MaskEnabled)
                TreeViewItemContext.DrawIcon(ctx, IconKind.Ban, x, y, side, tokens.Destructive.Base);
            ctx.DrawRectangle(box.X, box.Y, box.Width, box.Height, tokens.BorderSubtle, 1f);
        }

        /// <summary>Draws <paramref name="bitmap"/> inside <paramref name="box"/> at its own aspect, centred.</summary>
        private static void DrawFitted(IDrawingContext ctx, Rectangle box, ThumbnailBitmap bitmap)
        {
            if (bitmap.Width <= 0 || bitmap.Height <= 0)
                return;
            float scale = Math.Min((float)box.Width / bitmap.Width, (float)box.Height / bitmap.Height);
            float w = bitmap.Width * scale;
            float h = bitmap.Height * scale;
            ctx.DrawImageData(
                ToPremultiplied(bitmap.Bgra.Span),
                bitmap.Width,
                bitmap.Height,
                box.X + ((box.Width - w) / 2f),
                box.Y + ((box.Height - h) / 2f),
                w,
                h
            );
        }

        /// <summary>
        /// Where the visibility eye's hit square sits inside one row: the small icon button's square against the row's
        /// trailing edge, centred vertically. The paint and <see cref="LayersTreeView"/>'s hit-test read this one
        /// rectangle, so the two cannot drift.
        /// </summary>
        private static Rectangle VisibilityRect(Rectangle bounds)
        {
            int side = EditorMetrics.SmallIconButton;
            return new Rectangle(bounds.X + bounds.Width - side, bounds.Y + ((bounds.Height - side) / 2), side, side);
        }

        private readonly record struct LeadingRects(Rectangle? Clip, Rectangle Layer, Rectangle Link, Rectangle Mask);

        private static (int Width, int Height) BoxFor(LayerThumbnailSize size) =>
            size switch
            {
                LayerThumbnailSize.Small => (EditorMetrics.ThumbSmallW, EditorMetrics.ThumbSmallH),
                LayerThumbnailSize.Large => (EditorMetrics.ThumbLargeW, EditorMetrics.ThumbLargeH),
                _ => (EditorMetrics.ThumbMediumW, EditorMetrics.ThumbMediumH),
            };

        /// <summary>
        /// The leading run of one row, left to right: the clip arrow's slot when the layer clips, the layer box, the
        /// link slot, the mask box. The single definition of that geometry: the paint draws into these rectangles and
        /// hands the same ones to the tree as hit zones. The mask rectangle is always returned; whether it is on
        /// screen is the caller's question (<c>LayerRowInfo.HasMask</c>).
        /// </summary>
        private static LeadingRects Leading(Rectangle bounds, LayerThumbnailSize size, bool clips, int gap)
        {
            var (width, height) = BoxFor(size);
            int glyph = EditorMetrics.SmallGlyph;
            int glyphY = bounds.Y + ((bounds.Height - glyph) / 2);
            int x = bounds.X;
            Rectangle? clip = null;
            if (clips)
            {
                clip = new Rectangle(x, glyphY, glyph, glyph);
                x += glyph + gap;
            }
            var layer = new Rectangle(x, bounds.Y + ((bounds.Height - height) / 2), width, height);
            var link = new Rectangle(layer.Right, glyphY, glyph, glyph);
            var mask = new Rectangle(link.Right, layer.Y, width, height);
            return new LeadingRects(clip, layer, link, mask);
        }

        /// <summary>
        /// ThumbnailBitmap.Bgra is straight alpha (its own doc comment); IDrawingContext.DrawImageData
        /// requires premultiplied. Drawing it unconverted would fringe every partially transparent pixel.
        /// </summary>
        private static byte[] ToPremultiplied(ReadOnlySpan<byte> straightBgra)
        {
            var premultiplied = new byte[straightBgra.Length];
            for (int i = 0; i + 3 < straightBgra.Length; i += 4)
            {
                byte a = straightBgra[i + 3];
                premultiplied[i] = (byte)(straightBgra[i] * a / 255);
                premultiplied[i + 1] = (byte)(straightBgra[i + 1] * a / 255);
                premultiplied[i + 2] = (byte)(straightBgra[i + 2] * a / 255);
                premultiplied[i + 3] = a;
            }
            return premultiplied;
        }
    }
}

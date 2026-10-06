using System.Collections.Immutable;
using System.Collections.Specialized;
using System.ComponentModel;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Documents;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>
/// What the Layers panel's footer buttons run (v0.32, D80): the shell's own commands, through the one
/// dispatcher, so a footer button and its menu row cannot disagree about when the command is allowed.
/// </summary>
public sealed record LayerActions(Action<CommandId> Invoke, Func<CommandId, bool> CanExecute);

/// <summary>
/// Projects <see cref="LayersPanelViewModel"/> onto a framework <see cref="TreeView"/> (FR-UI-05). The
/// model's rows arrive flattened top-to-bottom with a <see cref="LayerRowInfo.Depth"/>, not as a tree, so
/// every rebuild re-nests them into <see cref="TreeNode.Children"/> — the only mechanism through which the
/// framework tree derives indentation and expand/collapse grouping (<see cref="TreeNode.Level"/> has an
/// internal setter; TreeView computes it from Children during its own flattening, never set here).
/// </summary>
public static class LayersPanelView
{
    /// <summary>
    /// The two strip controls the shipped panel built into <paramref name="host"/>, so a test or the
    /// on-screen harness drives the SAME Slider and ComboBox a person would rather than a rebuilt
    /// lookalike. Public for the reason <see cref="LayersTreeView.VisibilityRect"/> is: GuiVerify is a
    /// separate assembly and gets no internals, and a structural
    /// <c>Children.OfType&lt;Slider&gt;()</c> walk repeated in every check would be free to drift from
    /// what this method actually builds.
    /// </summary>
    internal static (PanelSlider Opacity, ComboBox Blend) StripFor(Panel host)
    {
        var strip = host.Children.OfType<Panel>().First();
        return (Descendants<PanelSlider>(strip).First(), Descendants<ComboBox>(strip).First());
    }

    internal const string FooterName = "layers-footer";

    internal static ControlRow OpacityRowForTest(Panel host) =>
        Descendants<ControlRow>(host).Single(r => r.Name == "row:Opacity");

    internal static IReadOnlyList<Button> FooterButtonsForTest(Panel host) =>
        host.Children.FirstOrDefault(c => c.Name == FooterName) is { } footer
            ? [.. Descendants<Button>(footer)]
            : [];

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
    /// Builds the tree, adds it to <paramref name="host"/>, and keeps it in sync with
    /// <paramref name="model"/> until the returned handle is disposed. With <paramref name="actions"/>,
    /// an action footer sits below the tree (v0.32, D80); without, there is none.
    /// </summary>
    public static IDisposable Attach(
        Panel host,
        LayersPanelViewModel model,
        LayerActions? actions = null
    )
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(model);
        return new Attachment(host, model, actions);
    }

    private sealed class Attachment : IDisposable
    {
        /// <summary>Side of every glyph in a row — the thumbnail, the lock, and the visibility eye.</summary>
        private const int GlyphSize = 16;

        private readonly Panel _host;
        private readonly LayersPanelViewModel _model;
        private readonly LayersTreeView _tree;
        private readonly Panel _strip;
        private readonly Control? _footer;
        private readonly List<(Button Button, Func<bool> Enabled)> _footerButtons = [];
        private readonly List<Tooltip> _footerTooltips = [];
        private readonly PanelSlider _opacity;
        private readonly ValueField _opacityField;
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

        public Attachment(Panel host, LayersPanelViewModel model, LayerActions? actions)
        {
            _host = host;
            _model = model;
            _tree = new LayersTreeView
            {
                SelectionMode = TreeSelectionMode.Extended,
                AllowDragDrop = true,
                ItemTemplate = PaintLayerRow,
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

            (_strip, _opacity, _opacityField, _blend) = BuildStrip();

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
            _opacity.ValueChanged -= OnOpacityChanged;
            _opacity.DragCompleted -= OnOpacityDragCompleted;
            _opacity.DragCancelled -= OnOpacityDragCancelled;
            _blend.SelectionChanged -= OnBlendChanged;
            // The framework Slider has no capture-loss handler (PropertiesPanelView.cs records the same
            // gap): a drag interrupted by capture theft, disablement or this teardown fires neither
            // DragCompleted nor DragCancelled, and the abandoned session would hold the document's one
            // interactive slot — and the baseline pin behind it — for the rest of its life. Cancelling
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
                _tree.SelectedNode =
                    selected.Count > 0 ? _nodesById.GetValueOrDefault(selected[0]) : null;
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
            if (
                e.PropertyName
                is nameof(LayerRowModel.Thumbnail)
                    or nameof(LayerRowModel.MaskThumbnail)
            )
                _tree.Invalidate();
            // The strip's own feed. LayersPanelViewModel.Refresh REUSES the same LayerRowModel instance
            // across revisions and rewrites its Info, so an opacity or blend change made anywhere else —
            // the Properties panel, an undo, a .dfp reopen — moves no row in the collection and raises no
            // CollectionChanged for Rebuild to see. Without this the strip would show the value it was
            // given when the row list last actually changed shape.
            else if (
                e.PropertyName == nameof(LayerRowModel.Info)
                && ReferenceEquals(sender, _model.PrimaryRow)
            )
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
            _ = _model.ApplyDropAsync(
                ToLayerIds(args.Dragged),
                ToLayerId(args.Target),
                args.Position,
                CancellationToken.None
            );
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
            var firstSelectedRow = hasSelection
                ? _model.Rows.FirstOrDefault(r => r.Id == _model.SelectedIds[0])
                : null;

            var menu = new ContextMenu();
            menu.Items.Add(
                Row("New Layer", true, () => _ = _model.AddEmptyLayerAsync(CancellationToken.None))
            );
            menu.Items.Add(
                Row(
                    "Duplicate Layer",
                    hasSelection,
                    () => _ = _model.DuplicateSelectedAsync(CancellationToken.None)
                )
            );
            menu.Items.Add(MenuItem.Separator());
            // Opens the framework's own inline editor over the label; the commit arrives at
            // OnNodeRenamed, so this row and F2 reach RenameAsync by the identical route.
            menu.Items.Add(Row("Rename…", node is not null, () => _tree.BeginRename(node!)));
            menu.Items.Add(MenuItem.Separator());
            menu.Items.Add(
                Row(
                    "Group Layers",
                    hasSelection,
                    () => _ = _model.GroupSelectedAsync(CancellationToken.None)
                )
            );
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
            menu.Items.Add(
                Row(
                    "Clip to Layer Below",
                    hasSelection,
                    () => _ = _model.ToggleClipToBelowAsync(CancellationToken.None)
                )
            );
            menu.Items.Add(MenuItem.Separator());
            // Deliberately shorter than the Layer menu's mask submenu: Apply, From Selection, Hide All
            // and Link/Unlink stay on the menu bar only, so this stays a shortcut rather than a copy.
            menu.Items.Add(
                Row(
                    "Add Layer Mask",
                    firstSelectedRow is { Info.HasMask: false },
                    () =>
                        _ = _model.AddMaskAsync(
                            new MaskInitialContent.RevealAll(),
                            CancellationToken.None
                        )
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
            var delete = Row(
                "Delete Layer",
                hasSelection,
                () => _ = _model.DeleteSelectedAsync(CancellationToken.None)
            );
            delete.Variant = SemanticVariant.Destructive;
            menu.Items.Add(delete);
            return menu;
        }

        /// <summary>
        /// The opacity and blend controls above the tree (FR-UI-05). Both act on the FIRST selected
        /// row — the rule the mask rows in <see cref="BuildContextMenu"/> already follow, and for the
        /// same reason: the shell's mask rows read the first selected id, so a control reading anything
        /// else could show one layer's state while editing another's.
        /// </summary>
        private (
            Panel Strip,
            PanelSlider Opacity,
            ValueField OpacityField,
            ComboBox Blend
        ) BuildStrip()
        {
            var opacity = new PanelSlider
            {
                Name = "Opacity",
                Min = 0,
                Max = 100,
                Step = 1,
                Value = 100,
                Width = OpacitySliderWidth,
            };
            var blend = new ComboBox { Placeholder = "Blend" };
            foreach (var mode in BlendModes)
                blend.Items.Add(DisplayNameOf(mode));

            opacity.ValueChanged += OnOpacityChanged;
            opacity.DragCompleted += OnOpacityDragCompleted;
            opacity.DragCancelled += OnOpacityDragCancelled;
            blend.SelectionChanged += OnBlendChanged;

            // One row (v0.32, §3.3): the blend mode takes what is left, the labelled opacity sits on the
            // right. A typed opacity sets the slider with no drag under it, which OnOpacityChanged already
            // turns into a scrub-and-release: one history entry, the same as a keyboard nudge.
            var opacityRow = ControlRow.ForSlider("Opacity", opacity, ValueFormat.Percent);
            opacityRow.Value!.Width = OpacityFieldWidth;
            var strip = new DockPanel { LastChildFill = true };
            strip.Add(opacityRow);
            strip.SetDock(opacityRow, DockPosition.Right);
            strip.Add(blend);
            return (strip, opacity, opacityRow.Value!, blend);
        }

        // Short on purpose: the panel column is about 270 px, and the blend mode beside them needs about
        // 100 px to show a name rather than its first letters. "100%" fits a 52 px field.
        private const int OpacitySliderWidth = 60;
        private const int OpacityFieldWidth = 52;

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

            Button Add(IconKind icon, string tip, Action run, Func<bool> enabled)
            {
                var button = new Button
                {
                    Icon = icon,
                    Variant = ButtonVariant.Ghost,
                    Size = ButtonSize.Sm,
                    Command = new RelayCommand(run),
                };
                _footerTooltips.Add(new Tooltip { Target = button, Text = tip });
                _footerButtons.Add((button, enabled));
                footer.Add(button);
                return button;
            }

            Button Run(IconKind icon, string tip, CommandId id) =>
                Add(icon, tip, () => actions.Invoke(id), () => actions.CanExecute(id));

            Run(IconKind.Plus, "New Layer", CommandId.NewLayer);
            Run(IconKind.SquareDashed, "Add Layer Mask", CommandId.AddLayerMaskRevealAll);
            Button? adjustment = null;
            adjustment = Add(
                IconKind.SlidersHorizontal,
                "New Adjustment Layer",
                () =>
                {
                    var menu = new ContextMenu();
                    foreach (var (label, id) in AdjustmentItems)
                        menu.Items.Add(
                            new MenuItem
                            {
                                Text = label,
                                Command = new RelayCommand(() => actions.Invoke(id)),
                            }
                        );
                    menu.ShowAtControl(adjustment!);
                },
                () => AdjustmentItems.Any(i => actions.CanExecute(i.Id))
            );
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

        /// <summary>
        /// A drag STEP, or a keyboard nudge — the framework <see cref="Slider"/> cannot tell them apart
        /// with an event, because arrow keys set <c>Value</c> and raise no drag terminator at all
        /// (Slider.OnKeyDown). <see cref="Control.IsPressed"/> is what separates them: it is set only
        /// while a mouse drag holds the thumb.
        ///
        /// <para><b>Why that matters more than tidiness.</b> A keyboard nudge would otherwise open an
        /// interactive session that no <c>DragCompleted</c> ever closes, holding the document's single
        /// interactive slot — and blocking every later scrub, brush stroke and transform drag — for the
        /// rest of the document's life. So a change with no drag under it scrubs and releases in one
        /// go, which is also the right history shape: one nudge, one entry.</para>
        /// </summary>
        private void OnOpacityChanged(double percent)
        {
            if (_refreshingStrip)
                return; // the document's own value being written back, not a person moving the control
            bool dragging = _opacity.IsPressed;
            Fire(async () =>
            {
                await _model.ScrubOpacityAsync(percent).ConfigureAwait(true);
                if (!dragging)
                    await _model.ReleaseOpacityScrubAsync().ConfigureAwait(true);
            });
        }

        private void OnOpacityDragCompleted(double _) =>
            Fire(() => _model.ReleaseOpacityScrubAsync());

        private void OnOpacityDragCancelled() => Fire(() => _model.CancelOpacityScrubAsync());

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
        /// caused it. <see cref="Control.IsPressed"/> names the one control to skip, exactly as
        /// <see cref="PropertiesPanelView"/> skips its own; <c>Slider.Value</c>'s setter also no-ops
        /// when the value has not actually changed, so the other controls cost nothing.</para>
        /// </summary>
        private void RefreshStrip()
        {
            var row = _model.PrimaryRow;
            _refreshingStrip = true;
            try
            {
                _opacity.Enabled = row is not null;
                _opacityField.Enabled = row is not null;
                _blend.Enabled = row is not null;
                if (row is null)
                    return;
                if (!_opacity.IsPressed)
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

        private static ImmutableArray<LayerId> ToLayerIds(IReadOnlyList<TreeNode> nodes) =>
            [.. nodes.Select(ToLayerId)];

        /// <summary>
        /// Draws one row's content: a leading layer square (thumbnail or kind glyph) plus, when the row
        /// has a mask, a second mask square beside it, a focus ring around whichever of the two
        /// <see cref="LayerRowModel.MaskFocus"/> names, the name, then a lock and the visibility eye
        /// packed right-to-left. Content only — the tree already painted this row's selection/hover
        /// fill, indent guides and expand arrow before calling this (TreeView's paint precedence is
        /// HostedContent, then PaintContent, then ItemTemplate; this view sets neither of the first two,
        /// per the paint-precedence rule).
        /// </summary>
        private void PaintLayerRow(IDrawingContext ctx, TreeViewItemContext itemCtx)
        {
            if (itemCtx.Node.Tag is not LayerId id)
                return;
            var row = _model.Rows.FirstOrDefault(r => r.Id == id);
            if (row is null)
                return; // the row vanished between paint frames; the next rebuild drops the node too

            var tokens = itemCtx.Tokens;
            var bounds = itemCtx.Bounds;
            const float glyphSize = GlyphSize;
            float gap = tokens.SpacingSm;
            var eye = VisibilityRect(bounds);
            float glyphY = eye.Y;
            bool hasMask = row.Info.HasMask;

            // Drawn into these rectangles, then the SAME rectangles are handed to the tree as the
            // focus hit zones. One computation, two uses: a click cannot land where a square is not.
            var (layerRect, maskRect) = FocusRects(bounds, tokens.SpacingSm);

            if (row.HasThumbnail && row.Thumbnail is { } thumbnail)
            {
                ctx.DrawImageData(
                    ToPremultiplied(thumbnail.Bgra.Span),
                    thumbnail.Width,
                    thumbnail.Height,
                    layerRect.X,
                    layerRect.Y,
                    layerRect.Width,
                    layerRect.Height
                );
            }
            else
            {
                var kind = row.Info.IsGroup ? IconKind.Folder : IconKind.Image;
                itemCtx.DrawIcon(
                    ctx,
                    kind,
                    layerRect.X,
                    layerRect.Y,
                    layerRect.Width,
                    tokens.ForegroundMuted
                );
            }

            if (hasMask)
            {
                // The mask bitmap is opaque, so premultiplying it is a no-op — going through the same
                // helper as the layer thumbnail keeps the app to one conversion path rather than two.
                if (row.HasMaskThumbnail && row.MaskThumbnail is { } maskThumbnail)
                {
                    ctx.DrawImageData(
                        ToPremultiplied(maskThumbnail.Bgra.Span),
                        maskThumbnail.Width,
                        maskThumbnail.Height,
                        maskRect.X,
                        maskRect.Y,
                        maskRect.Width,
                        maskRect.Height
                    );
                }
                else
                {
                    itemCtx.DrawIcon(
                        ctx,
                        IconKind.Image,
                        maskRect.X,
                        maskRect.Y,
                        maskRect.Width,
                        tokens.ForegroundMuted
                    );
                }

                if (!row.Info.MaskEnabled)
                {
                    // The ONLY signal a disabled mask gets: MaskSampling.TileCache.Coverage8 returns 255
                    // while disabled, so the thumbnail alone renders identically to a reveal-all mask.
                    itemCtx.DrawIcon(
                        ctx,
                        IconKind.Ban,
                        maskRect.X,
                        maskRect.Y,
                        maskRect.Width,
                        tokens.Destructive.Base
                    );
                }
            }

            // Drawn even without a mask, around the layer square, so the affordance does not blink in
            // and out of existence as masks come and go.
            var focusRect = hasMask && row.MaskFocus == MaskFocus.Mask ? maskRect : layerRect;
            ctx.DrawRectangle(
                focusRect.X,
                focusRect.Y,
                focusRect.Width,
                focusRect.Height,
                tokens.Primary.Base,
                1f
            );
            _tree.RecordFocusRects(id, layerRect, hasMask ? maskRect : null);

            // Drawn into the rectangle, then the SAME rectangle is handed to the tree as the eye's hit
            // zone. One computation, two uses: a click cannot land where the eye is not, and moving
            // the eye moves its target with it.
            itemCtx.DrawIcon(
                ctx,
                row.IsVisible ? IconKind.Eye : IconKind.EyeOff,
                eye.X,
                eye.Y,
                eye.Width,
                tokens.ForegroundMuted
            );
            _tree.RecordVisibilityRect(id, eye);

            float trailingRight = eye.X;
            if (row.Info.Locks != LayerLocks.None)
            {
                trailingRight -= glyphSize + gap;
                itemCtx.DrawIcon(
                    ctx,
                    IconKind.Lock,
                    trailingRight,
                    glyphY,
                    glyphSize,
                    tokens.ForegroundMuted
                );
            }

            // FR-UI-05's effect badge. LayerRowInfo.HasEffects has been computed for every row since
            // v0.7b and rendered nowhere, so a layer with effects was indistinguishable from one
            // without — the panel knew and could not say. Third step in the same right-to-left run, so
            // it lands left of the lock when both are present and takes the lock's place when it is
            // the only trailing glyph.
            if (row.Info.HasEffects)
            {
                trailingRight -= glyphSize + gap;
                itemCtx.DrawIcon(
                    ctx,
                    IconKind.Sparkles,
                    trailingRight,
                    glyphY,
                    glyphSize,
                    tokens.ForegroundMuted
                );
                _tree.RecordEffectBadgeRect(
                    id,
                    new Rectangle((int)trailingRight, (int)glyphY, GlyphSize, GlyphSize)
                );
            }

            // Shifted right by one more glyph and gap when the mask square is present, or the name
            // would overprint it; the available width below is computed from trailingRight inward, so
            // it still degrades correctly on a narrow panel once this is right.
            float nameX = layerRect.X + glyphSize + gap;
            if (hasMask)
                nameX += glyphSize + gap;
            itemCtx.Renderer.DrawText(
                ctx,
                row.Name,
                itemCtx.Node.Foreground ?? tokens.Foreground,
                nameX,
                bounds.Y,
                Math.Max(0, trailingRight - gap - nameX),
                bounds.Height,
                tokens.FontSizeMd,
                tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );
        }

        /// <summary>
        /// Where the visibility eye sits inside one row: a <see cref="GlyphSize"/> square against the
        /// row's trailing edge, centred vertically. The single definition of that geometry — both the
        /// paint above and <see cref="LayersTreeView"/>'s hit-test read this one rectangle, so the two
        /// cannot drift into a control that is clickable somewhere the icon is not.
        /// </summary>
        private static Rectangle VisibilityRect(Rectangle bounds) =>
            new(
                bounds.X + bounds.Width - GlyphSize,
                bounds.Y + ((bounds.Height - GlyphSize) / 2),
                GlyphSize,
                GlyphSize
            );

        /// <summary>
        /// Where the layer square and the mask square sit at the row's leading edge, centred
        /// vertically: two <see cref="GlyphSize"/> squares one gap apart. The single definition of that
        /// geometry, mirroring <see cref="VisibilityRect"/> — both the paint above and
        /// <see cref="LayersTreeView"/>'s hit-test read these same two rectangles. The mask rectangle is
        /// always returned; whether it is actually on screen is a presence question the caller answers
        /// (<c>LayerRowInfo.HasMask</c>), not a geometry one.
        /// </summary>
        private static (Rectangle Layer, Rectangle Mask) FocusRects(Rectangle bounds, int gap)
        {
            int y = bounds.Y + ((bounds.Height - GlyphSize) / 2);
            var layer = new Rectangle(bounds.X, y, GlyphSize, GlyphSize);
            var mask = new Rectangle(bounds.X + GlyphSize + gap, y, GlyphSize, GlyphSize);
            return (layer, mask);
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

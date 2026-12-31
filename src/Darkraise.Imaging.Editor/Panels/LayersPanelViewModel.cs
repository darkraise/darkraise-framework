using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>The Layers panel's row and thumbnail size (spec §6.3): 24, 30 or 48 px rows.</summary>
public enum LayerThumbnailSize
{
    Small,
    Medium,
    Large,
}

/// <summary>
/// The headless half of the Layers panel (FR-UI-05): row list, selection, and the mapping from panel
/// gestures to engine commands. Every decision the panel makes is taken by a planner in
/// LayerPlanners, because a constructed DocumentCommand exposes none of its arguments and so cannot
/// be asserted on. Row painting and TreeView drag-drop wiring are D1.
/// </summary>
public sealed class LayersPanelViewModel : ObservableObject, IDisposable
{
    private int _thumbnailMaxSize = EditorMetrics.ThumbRenderSmall;

    private readonly ILayerTreeSource _tree;
    private readonly ILayerEditPort _edit;

    /// <summary>
    /// Null when the caller supplied no scrub port. The opacity control still works in that case —
    /// every change commits discretely — so a panel built without one is degraded, never broken.
    /// </summary>
    private readonly LayerOpacityScrubBinder? _scrub;
    private readonly LayerThumbnailQueue? _thumbnails;
    private readonly ObservableCollection<LayerRowModel> _rows = [];
    private Dictionary<LayerId, int> _childCounts = [];
    private readonly List<LayerId> _selected = [];

    // The ContentVersion each row was last asked for a thumbnail at, so a reproject caused by a
    // neighbour's edit does not re-request this row. Pruned to the live rows on every pass.
    private readonly Dictionary<LayerId, ulong> _requestedVersions = [];

    /// <param name="thumbnailRenderer">
    /// No default: a call site must say explicitly whether thumbnails are wanted, rather than compiling
    /// silently into "disabled" by omitting an optional argument — the exact "built but never reached"
    /// shape this version exists to remove. Pass null only when the caller genuinely has no document to
    /// render from (e.g. a test of unrelated behaviour); every production caller passes the document's
    /// real renderer (IDocumentSurface.Thumbnails). A null keeps the panel exactly as it behaved before
    /// thumbnails existed: no queue is built, and every row stays on its kind-glyph fallback.
    /// </param>
    /// <param name="thumbnailSchedule">Forwarded to LayerThumbnailQueue's own debounce arm seam.</param>
    /// <param name="thumbnailPost">Forwarded to LayerThumbnailQueue's own UI-hop seam.</param>
    /// <param name="tree">The document's layer rows.</param>
    /// <param name="edit">Where layer edits are applied.</param>
    /// <param name="scrub">Where an opacity drag is previewed and committed. Null makes an opacity change a single edit.</param>
    public LayersPanelViewModel(
        ILayerTreeSource tree,
        ILayerEditPort edit,
        ILayerThumbnailRenderer? thumbnailRenderer,
        Func<Action, IDisposable>? thumbnailSchedule = null,
        Action<Action>? thumbnailPost = null,
        ILayerScrubPort? scrub = null
    )
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(edit);
        _tree = tree;
        _edit = edit;
        _scrub = scrub is null ? null : new LayerOpacityScrubBinder(scrub);
        Rows = new ReadOnlyObservableCollection<LayerRowModel>(_rows);
        if (thumbnailRenderer is not null)
        {
            _thumbnails = new LayerThumbnailQueue(
                thumbnailRenderer,
                _thumbnailMaxSize,
                thumbnailSchedule ?? ScheduleOffThreadPool,
                thumbnailPost
            );
            _thumbnails.Ready += OnThumbnailReady;
        }
        _tree.Changed += Refresh;
        Refresh();
    }

    /// <summary>
    /// Runs the queue's debounced flush on a dedicated, below-normal-priority thread instead of the
    /// shared .NET ThreadPool that LayerThumbnailQueue's own default schedule (a raw Timer) fires its
    /// callback on. CompositeSampler's multi-tile composite uses Parallel.For, which is backed by that
    /// same shared pool; a thumbnail render landing there while a full-frame composite is already
    /// saturating it can leave the composite unable to get its own worker threads back for long enough
    /// to miss an on-screen deadline, even though the render's own cost is a few hundred milliseconds
    /// at most — captured directly: a GuiVerify run's own diagnostic trace showed a full-frame
    /// PublishFrame still not having reached its own completion 20+ seconds after being scheduled,
    /// concurrently with two other full-frame composites, while every thumbnail render in that same
    /// run measured under 160 ms. The 250 ms debounce itself is unchanged (doc 12) — only where the
    /// eventual flush executes once armed.
    ///
    /// This does not eliminate the failure it targets: a follow-up ten-run GuiVerify sample with this
    /// change in place still showed one stall — down from two of ten before it, but at these sample
    /// sizes that is not a proven reduction (zero of twelve with thumbnails disabled) — so a user adding
    /// a layer to a large document can still occasionally see the canvas go unpainted for up to the
    /// check's own 20-second budget.
    /// </summary>
    private static OffThreadPoolArm ScheduleOffThreadPool(Action action)
    {
        var cts = new CancellationTokenSource();
        var timer = new Timer(
            _ =>
            {
                if (cts.IsCancellationRequested)
                    return;
                new Thread(() => action())
                {
                    IsBackground = true,
                    Priority = ThreadPriority.BelowNormal,
                    Name = "ThumbnailFlush",
                }.Start();
            },
            null,
            250,
            Timeout.Infinite
        );
        return new OffThreadPoolArm(timer, cts);
    }

    /// <summary>
    /// Disposing cancels a flush not yet dispatched to its own thread and stops the Timer; a flush
    /// already handed to its Thread runs to completion regardless — the same one-in-flight-callback
    /// tolerance Timer.Dispose itself has, which LayerThumbnailQueue's own disposed-state checks
    /// already treat as a normal, harmless race (Request's and RenderAsync's own remarks).
    /// </summary>
    private sealed class OffThreadPoolArm(Timer timer, CancellationTokenSource cts) : IDisposable
    {
        public void Dispose()
        {
            cts.Cancel();
            timer.Dispose();
            cts.Dispose();
        }
    }

    public ReadOnlyObservableCollection<LayerRowModel> Rows { get; }

    /// <summary>How many rows sit directly under <paramref name="group"/>: counted once per refresh, not per paint.</summary>
    internal int ChildCountOf(LayerId group) => _childCounts.GetValueOrDefault(group);

    /// <summary>
    /// The long edge a thumbnail renders at for <paramref name="size"/>: twice the small and medium boxes' long edge
    /// for supersampling headroom, and twice again for the large box.
    /// </summary>
    public static int ThumbnailMaxSizeFor(LayerThumbnailSize size) =>
        size == LayerThumbnailSize.Large ? EditorMetrics.ThumbRenderLarge : EditorMetrics.ThumbRenderSmall;

    /// <summary>
    /// The long edge thumbnails render at. Changing it re-renders every row and mask: the engine caches thumbnails by
    /// size, so nothing already rendered can be reused (spec §6.3 accepts the cost).
    /// </summary>
    public int ThumbnailMaxSize
    {
        get => _thumbnailMaxSize;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            if (_thumbnailMaxSize == value)
                return;
            _thumbnailMaxSize = value;
            if (_thumbnails is null)
                return;
            _thumbnails.MaxSize = value;
            foreach (var row in _rows)
            {
                _thumbnails.Request(new ThumbnailRequest(row.Id, Mask: false));
                if (row.Info.HasMask)
                    _thumbnails.Request(new ThumbnailRequest(row.Id, Mask: true));
                _requestedVersions[row.Id] = row.Info.ContentVersion;
            }
        }
    }

    /// <summary>A snapshot: handing out the live list would mutate under whoever captured it.</summary>
    public IReadOnlyList<LayerId> SelectedIds => [.. _selected];

    /// <summary>
    /// Bumped once per delivered thumbnail, layer or mask lane alike. LayerRowModel already raises its
    /// own PropertyChanged for Thumbnail/MaskThumbnail, but a bitmap landing on a row changes nothing
    /// this view-model's own Rows/SelectedIds notifications cover, so LayersPanelView listens for this
    /// one to know when to repaint instead of diffing every row on every frame.
    /// </summary>
    public int ThumbnailRevision { get; private set; }

    /// <summary>
    /// Renders abandoned because their layer vanished mid-flight (LayerThumbnailQueue.FailureCount);
    /// zero when the panel was built with no thumbnail renderer. Diagnostic only, matching the queue's
    /// own doc comment: the row whose render failed is the one whose layer just disappeared, so it is
    /// about to drop out of Rows on the next Refresh rather than needing a visible per-row error state.
    /// </summary>
    public int ThumbnailFailureCount => _thumbnails?.FailureCount ?? 0;

    /// <summary>Whether this view-model renders layer thumbnails: false when it was built without a renderer.</summary>
    internal bool RendersThumbnails => _thumbnails is not null;

    public void Select(LayerId id, bool additive)
    {
        if (!additive)
            _selected.Clear();
        if (!_selected.Remove(id))
            _selected.Add(id);
        foreach (var row in _rows)
            row.IsSelected = _selected.Contains(row.Id);
        Raise(nameof(SelectedIds));
    }

    /// <summary>
    /// Gives a document that nobody has clicked in a defined current layer: the top row, which is what
    /// comparable editors select on open. Without it a freshly opened picture has no paint target, and
    /// the plain path — open, take the brush, drag — refuses.
    ///
    /// <para>Deliberately inert when anything is already selected, so a caller that runs on every
    /// document activation cannot overwrite a selection the user made.</para>
    /// </summary>
    public void SelectTopLayerIfNoneSelected()
    {
        if (_selected.Count > 0 || _rows.Count == 0)
            return;
        Select(_rows[0].Id, additive: false);
    }

    /// <summary>
    /// The engine reports a rejected edit — a locked layer, an unknown layer, Pass Through on a
    /// non-group — as CommandResult.Fail rather than an exception (Document.ExecuteCoreAsync), so the
    /// result is returned rather than discarded. A no-op reports success: nothing was attempted.
    /// </summary>
    public async Task<CommandResult> ToggleVisibilityAsync(LayerId id, bool alt, CancellationToken ct = default)
    {
        if (!alt)
        {
            if (LayerVisibilityPlanner.PlanToggle(_tree.Rows, id) is not { } changes)
                return CommandResult.Ok();
            return await _edit.ExecuteAsync(new SetLayerPropertiesCommand(id, changes), ct).ConfigureAwait(true);
        }

        var plan = LayerVisibilityPlanner.PlanSolo(_tree.Rows, id);
        if (plan.IsEmpty)
            return CommandResult.Ok();
        // One Alt-click is one undo step (doc 11 §Step grouping); without the bracket it is N.
        using var group = _edit.BeginHistoryGroup("Solo Layer");
        var result = CommandResult.Ok();
        foreach (var (layer, visible) in plan)
        {
            result = await _edit
                .ExecuteAsync(new SetLayerPropertiesCommand(layer, new LayerPropertyChanges(IsVisible: visible)), ct)
                .ConfigureAwait(true);
            // Carrying on past a rejection would commit half a solo as one undo entry.
            if (!result.Succeeded)
                return result;
        }
        return result;
    }

    public async Task<CommandResult> DeleteSelectedAsync(CancellationToken ct = default)
    {
        if (_selected.Count == 0)
            return CommandResult.Ok();
        return await _edit.ExecuteAsync(new DeleteLayersCommand([.. _selected]), ct).ConfigureAwait(true);
    }

    // ---- FR-DOC-15's four remaining operations (v0.13) ----------------------------------------
    //
    // Merge Down and Rasterize refuse an empty selection here rather than relying on the menu's
    // enablement, because Ctrl+E reaches this by a route that never consults a menu row. The two
    // document-wide operations take no selection at all.

    /// <summary>
    /// Merges the selected layer into the one beneath it, as one undo step. Guarded by
    /// <see cref="CanMergeDown"/>, which mirrors MergeDownCommand's own refusals so a row is never
    /// offered where the engine is about to throw.
    /// </summary>
    public Task<CommandResult> MergeDownAsync(CancellationToken ct = default) =>
        _selected.Count == 1
            ? _edit.ExecuteAsync(new MergeDownCommand(_selected[0]), ct)
            : Task.FromResult(CommandResult.Fail(new CommandFailure("NothingSelected", "Select one layer to merge down.")));

    /// <summary>Collapses every visible layer into one, leaving hidden layers alone.</summary>
    public Task<CommandResult> MergeVisibleAsync(CancellationToken ct = default) =>
        _edit.ExecuteAsync(new MergeVisibleCommand(), ct);

    /// <summary>Collapses the whole document onto opaque white.</summary>
    public Task<CommandResult> FlattenAsync(CancellationToken ct = default) => _edit.ExecuteAsync(new FlattenCommand(), ct);

    /// <summary>
    /// Turns each selected layer's content into pixels. One command per layer inside a single history
    /// group: RasterizeLayerCommand names ONE layer, and rasterizing three of them is still one thing
    /// the person did — the same shape the mask operations use.
    /// </summary>
    public async Task<CommandResult> RasterizeSelectedAsync(CancellationToken ct = default)
    {
        var ids = _selected.ToImmutableArray();
        if (ids.IsEmpty)
            return CommandResult.Fail(new CommandFailure("NothingSelected", "Nothing is selected."));
        using (_edit.BeginHistoryGroup("Rasterize Layer"))
        {
            foreach (var id in ids)
            {
                var result = await _edit.ExecuteAsync(new RasterizeLayerCommand(id), ct).ConfigureAwait(true);
                if (!result.Succeeded)
                    return result;
            }
        }
        return CommandResult.Ok();
    }

    /// <summary>
    /// Whether Merge Down would succeed. MergeDownCommand names exactly ONE layer and refuses in two
    /// ways — at index 0 of its parent ("no layer below") and onto an AdjustmentLayer ("cannot merge
    /// onto adjustment"). Both are mirrored here so the row is disabled rather than throwing.
    ///
    /// <para>"The layer below" is the next SIBLING, not the next row on screen: rows arrive flattened
    /// top-to-bottom with a depth, so the first child of a group has a row beneath it in this list and
    /// no sibling beneath it in the tree.</para>
    /// </summary>
    public bool CanMergeDown
    {
        get
        {
            if (_selected.Count != 1)
                return false;
            int index = IndexOfRow(_selected[0]);
            if (index < 0)
                return false;
            LayerRowInfo above = _rows[index].Info;
            return SiblingBelow(index) is { Info: { IsAdjustment: false, IsVisible: true } below }
                && above.IsVisible
                && (above.ClipsToBelow || !below.ClipsToBelow || !HasClippingBase(index));
        }
    }

    /// <summary>
    /// Whether Merge Visible has anything to do. One visible layer is already the merge of itself, so
    /// the row would be a no-op that still spent a history entry.
    /// </summary>
    public bool CanMergeVisible => Rows.Count(r => r.Info.IsVisible) >= 2;

    /// <summary>
    /// Whether every selected layer is a kind RasterizeLayerCommand accepts. One group or adjustment
    /// layer in the selection refuses the whole set, matching how the command is applied: the first
    /// refusal abandons the group, so a partially-applied rasterize is not a state this offers.
    /// </summary>
    public bool CanRasterizeSelection =>
        _selected.Count > 0
        && _selected.All(id => Rows.FirstOrDefault(r => r.Id == id) is { Info: { IsGroup: false, IsAdjustment: false } });

    private int IndexOfRow(LayerId id)
    {
        for (int i = 0; i < _rows.Count; i++)
            if (_rows[i].Id == id)
                return i;
        return -1;
    }

    /// <summary>
    /// The next row below <paramref name="index"/> at the SAME depth, stopping at the first row that is
    /// shallower — that row belongs to an ancestor, so the search has left the parent without finding a
    /// sibling. Rows deeper than the subject are its own descendants and are skipped.
    /// </summary>
    private LayerRowModel? SiblingBelow(int index)
    {
        int depth = _rows[index].Info.Depth;
        for (int i = index + 1; i < _rows.Count; i++)
        {
            int d = _rows[i].Info.Depth;
            if (d < depth)
                return null; // left the parent
            if (d == depth)
                return _rows[i];
        }
        return null;
    }

    private bool HasClippingBase(int index)
    {
        int depth = _rows[index].Info.Depth;
        return _rows
            .Skip(index + 1)
            .TakeWhile(row => row.Info.Depth >= depth)
            .Any(row => row.Info.Depth == depth && !row.Info.ClipsToBelow);
    }

    // ---- the opacity drag (FR-UI-05) ----------------------------------------------------------

    /// <summary>The first selected row, which is what both strip controls act on and show.</summary>
    public LayerRowModel? PrimaryRow => _selected.Count > 0 ? Rows.FirstOrDefault(r => r.Id == _selected[0]) : null;

    /// <summary>Whether a drag is currently open, so the view can suppress its own write-back.</summary>
    public bool IsScrubbingOpacity => _scrub is { IsActive: true };

    /// <summary>
    /// One step of an opacity drag on the first selected layer. Percent in, 0..1 out: the engine's
    /// scale conversion happens here, once, rather than at every call site.
    ///
    /// <para>With no scrub port this falls through to <see cref="SetOpacityAsync"/>, so the control
    /// still edits the document — each step simply becomes its own history entry instead of the whole
    /// gesture becoming one.</para>
    /// </summary>
    public async Task<bool> ScrubOpacityAsync(double percent, CancellationToken ct = default)
    {
        if (PrimaryRow is not { } row)
            return false;
        float opacity = (float)Math.Clamp(percent / 100d, 0d, 1d);
        if (_scrub is null)
        {
            await SetOpacityAsync(row.Id, percent, ct).ConfigureAwait(true);
            return true;
        }
        return await _scrub.EditAsync(row.Id, opacity, ct).ConfigureAwait(true);
    }

    /// <summary>Drag finished: fold the gesture into one history entry.</summary>
    public Task ReleaseOpacityScrubAsync(CancellationToken ct = default) => _scrub?.ReleaseAsync(ct) ?? Task.CompletedTask;

    /// <summary>Escape, or a teardown: discard the previews without writing history.</summary>
    public Task CancelOpacityScrubAsync() => _scrub?.CancelAsync() ?? Task.CompletedTask;

    /// <summary>Sets the blend mode of the first selected layer. Discrete, so no session.</summary>
    public Task<CommandResult> SetSelectedBlendAsync(BlendMode blend, CancellationToken ct = default) =>
        PrimaryRow is { } row
            ? SetBlendAsync(row.Id, blend, ct)
            : Task.FromResult(CommandResult.Fail(new CommandFailure("NothingSelected", "Nothing is selected.")));

    public Task<CommandResult> SetOpacityAsync(LayerId id, double percent, CancellationToken ct = default) =>
        _edit.ExecuteAsync(new SetLayerPropertiesCommand(id, LayerOpacity.ChangeFromPercent(percent)), ct);

    public Task<CommandResult> SetBlendAsync(LayerId id, BlendMode blend, CancellationToken ct = default) =>
        _edit.ExecuteAsync(new SetLayerPropertiesCommand(id, new LayerPropertyChanges(BlendMode: blend)), ct);

    public Task<CommandResult> RenameAsync(LayerId id, string name, CancellationToken ct = default) =>
        _edit.ExecuteAsync(new RenameLayerCommand(id, name), ct);

    /// <summary>Duplicates every selected layer as one undo step, and selects the copies (v0.32, B6).</summary>
    public async Task<CommandResult> DuplicateSelectedAsync(CancellationToken ct = default)
    {
        SelectNextAddedLayers();
        return DisarmUnlessSucceeded(
            await ExecuteOnSelectionAsync(ids => new DuplicateLayersCommand(ids), ct).ConfigureAwait(true)
        );
    }

    /// <summary>Wraps the selection in a new group as one undo step.</summary>
    public Task<CommandResult> GroupSelectedAsync(CancellationToken ct = default) =>
        ExecuteOnSelectionAsync(ids => new GroupLayersCommand(ids), ct);

    /// <summary>
    /// Whether <see cref="RotateSelectedAsync"/>/<see cref="FlipSelectedAsync"/> would touch every
    /// selected layer rather than fail outright: LayerTargets.Validate (RotateFlipCommands.cs) throws
    /// TargetNotTransformable on the FIRST non-raster id it finds, so a selection with even one
    /// group/adjustment layer transforms NOTHING, not just that one layer. A menu row's enablement
    /// reads this rather than "is anything selected" so it never offers an action the engine is about
    /// to refuse whole.
    /// </summary>
    public bool CanTransformSelection =>
        _selected.Count > 0
        && _selected.All(id => Rows.FirstOrDefault(r => r.Id == id) is { Info: { IsGroup: false, IsAdjustment: false } });

    /// <summary>
    /// Rotates every selected layer about its own content center as one undo step (FR-XFRM-04). No
    /// arbitrary-angle overload is exposed here — that variant is canvas-only.
    /// </summary>
    public Task<CommandResult> RotateSelectedAsync(RotationKind kind, CancellationToken ct = default) =>
        ExecuteOnSelectionAsync(ids => new RotateLayersCommand(ids, kind), ct);

    /// <summary>Mirrors every selected layer about the given axis as one undo step.</summary>
    public Task<CommandResult> FlipSelectedAsync(FlipAxis axis, CancellationToken ct = default) =>
        ExecuteOnSelectionAsync(ids => new FlipLayersCommand(ids, axis), ct);

    /// <summary>Dissolves one group, leaving its children in place.</summary>
    public Task<CommandResult> UngroupAsync(LayerId groupId, CancellationToken ct = default) =>
        _edit.ExecuteAsync(new UngroupCommand(groupId), ct);

    /// <summary>
    /// Adds a transparent raster the size of the canvas above the top of the tree. This runs as an
    /// engine command, but not because the id is unreachable from here — an app-side command could
    /// call the public CommandContext.NewLayerId just as well. What it could not do is build a
    /// store-backed surface: the public TileSurface.CreateUniform overload forwards a null store,
    /// so any tile that later turns non-uniform is unreadable, since ReadTile dereferences the
    /// store unconditionally.
    /// </summary>
    public async Task<CommandResult> AddEmptyLayerAsync(CancellationToken ct = default)
    {
        // Above the topmost selected layer (the panel lists top first), or the top of the stack with
        // none; named "Layer N" and selected once it arrives (v0.32, B5).
        LayerInsertion? where = _rows.FirstOrDefault(r => _selected.Contains(r.Id)) is { } top
            ? new LayerInsertion(top.Id, InsertRelation.Above)
            : null;
        SelectNextAddedLayers();
        return DisarmUnlessSucceeded(
            await _edit
                .ExecuteAsync(new AddEmptyLayerCommand(NextLayerName(_rows.Select(r => r.Info.Name)), where), ct)
                .ConfigureAwait(true)
        );
    }

    /// <summary>
    /// "Layer N", one more than the highest "Layer N" already in the document — "Layer 2 copy" and
    /// "Background" do not count.
    /// </summary>
    public static string NextLayerName(IEnumerable<string> existing)
    {
        int highest = 0;
        foreach (var name in existing)
            if (
                name.StartsWith("Layer ", StringComparison.Ordinal)
                && int.TryParse(name.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out int n)
            )
                highest = Math.Max(highest, n);
        return "Layer " + (highest + 1).ToString(CultureInfo.InvariantCulture);
    }

    private bool _selectNextAdded;

    /// <summary>
    /// Arms the panel so the next revision that brings in rows it has not seen selects exactly those
    /// rows. Rows reach the panel after the command that made them has returned, so an id selected at
    /// once would be dropped by the next refresh; this waits for them instead.
    /// </summary>
    public void SelectNextAddedLayers() => _selectNextAdded = true;

    /// <summary>Takes back <see cref="SelectNextAddedLayers"/> when the command it was armed for added nothing.</summary>
    public void ForgetNextAddedLayers() => _selectNextAdded = false;

    // A refused command adds no rows, and an armed flag would hand the selection to whatever rows the next
    // unrelated change brings in.
    private CommandResult DisarmUnlessSucceeded(CommandResult result)
    {
        if (!result.Succeeded)
            _selectNextAdded = false;
        return result;
    }

    /// <summary>
    /// Confines each selected layer to its clip base (FR-DOC-06): an adjustment above one raster
    /// starts reading every layer under it, so this is what lets it read only that one instead. Unlike
    /// the visibility solo there is no sibling state to restore, so each selected layer just inverts
    /// its OWN current flag — several selections still land as one undo entry, but each may flip to a
    /// different value than its neighbour.
    /// </summary>
    public async Task<CommandResult> ToggleClipToBelowAsync(CancellationToken ct = default)
    {
        var ids = _selected.ToImmutableArray();
        if (ids.IsEmpty)
            return CommandResult.Fail(new CommandFailure("NothingSelected", "Nothing is selected."));

        var rowsById = _tree.Rows.ToDictionary(r => r.Id);
        using var group = _edit.BeginHistoryGroup("Clip to Layer Below");
        var result = CommandResult.Ok();
        foreach (var id in ids)
        {
            if (!rowsById.TryGetValue(id, out var row))
                continue; // stale selection id from a document that changed under it
            // SetClippingCommand rather than SetLayerPropertiesCommand: only the former refuses
            // a group, which cannot clip, and that rule belongs on the engine side of the seam.
            result = await _edit.ExecuteAsync(new SetClippingCommand(id, !row.ClipsToBelow), ct).ConfigureAwait(true);
            // Carrying on past a rejection would commit half the selection as one undo entry.
            if (!result.Succeeded)
                return result;
        }
        return result;
    }

    /// <summary>The focus of the first selected row; Layer when nothing is selected or the id is stale.</summary>
    public MaskFocus ActiveFocus =>
        _selected.Count == 0 ? MaskFocus.Layer : Rows.FirstOrDefault(r => r.Id == _selected[0])?.MaskFocus ?? MaskFocus.Layer;

    /// <summary>
    /// Which surface a stroke should write (doc 05 §Targets). A layer that cannot take pixels — an
    /// adjustment — redirects to its mask ahead of the focus, because on such a layer there is no
    /// other meaning available for a stroke, so the redirect is not a preference the focus overrides.
    /// An adjustment carrying no mask (one loaded from a document written before masks existed) falls
    /// through to the pixels and is refused by the engine, which is the intended answer.
    /// </summary>
    public PaintTargetKind ActivePaintTarget
    {
        get
        {
            if (_selected.Count == 0)
                return PaintTargetKind.LayerPixels;
            if (Rows.FirstOrDefault(r => r.Id == _selected[0]) is not { } row)
                return PaintTargetKind.LayerPixels;
            if (row.Info.IsAdjustment && row.Info.HasMask)
                return PaintTargetKind.LayerMask;
            return row.MaskFocus == MaskFocus.Mask ? PaintTargetKind.LayerMask : PaintTargetKind.LayerPixels;
        }
    }

    /// <summary>
    /// Focus can only sit on a mask that exists. Guarding here as well as in Refresh means a caller
    /// cannot put the panel into a state Refresh would have to clean up.
    /// </summary>
    public void SetFocus(LayerId id, MaskFocus focus)
    {
        var row = Rows.FirstOrDefault(r => r.Id == id);
        if (row is null)
            return;
        row.MaskFocus = focus == MaskFocus.Mask && row.Info.HasMask ? MaskFocus.Mask : MaskFocus.Layer;
    }

    /// <summary>Adds a mask to every selected layer as one undo step (doc 02 §Layer operations).</summary>
    public Task<CommandResult> AddMaskAsync(MaskInitialContent content, CancellationToken ct = default) =>
        ExecuteOnEachSelectedRowAsync("Add Layer Mask", id => new AddLayerMaskCommand(id, content), ct);

    /// <summary>Removes the mask from every selected layer as one undo step.</summary>
    public Task<CommandResult> DeleteMaskAsync(CancellationToken ct = default) =>
        ExecuteOnEachSelectedRowAsync("Delete Layer Mask", id => new DeleteLayerMaskCommand(id), ct);

    /// <summary>
    /// Bakes the mask into each selected layer's alpha as one undo step. Non-raster targets and
    /// targets with no mask are refused by ApplyLayerMaskCommand itself, one selected layer at a time.
    /// </summary>
    public Task<CommandResult> ApplyMaskAsync(CancellationToken ct = default) =>
        ExecuteOnEachSelectedRowAsync("Apply Layer Mask", id => new ApplyLayerMaskCommand(id), ct);

    /// <summary>
    /// Reads the first selected row's current MaskEnabled and sends its negation to every selected
    /// layer, passing null for Linked so the untouched field cannot be silently rewritten
    /// (SetLayerMaskStateCommand takes bool? for each field independently — MaskCommands.cs:102).
    /// </summary>
    public Task<CommandResult> ToggleMaskEnabledAsync(CancellationToken ct = default) =>
        ToggleMaskStateAsync(
            "Toggle Layer Mask",
            row => !row.MaskEnabled,
            (id, next) => new SetLayerMaskStateCommand(id, Enabled: next, Linked: null),
            ct
        );

    /// <summary>The Linked counterpart of <see cref="ToggleMaskEnabledAsync"/>.</summary>
    public Task<CommandResult> ToggleMaskLinkedAsync(CancellationToken ct = default) =>
        ToggleMaskStateAsync(
            "Toggle Layer Mask Link",
            row => !row.MaskLinked,
            (id, next) => new SetLayerMaskStateCommand(id, Enabled: null, Linked: next),
            ct
        );

    /// <summary>
    /// Refuses an empty selection rather than sending a command with no ids: GroupLayersCommand
    /// throws on one, and DuplicateLayersCommand would push an empty undo entry.
    /// </summary>
    private Task<CommandResult> ExecuteOnSelectionAsync(
        Func<ImmutableArray<LayerId>, DocumentCommand> build,
        CancellationToken ct
    )
    {
        var ids = _selected.ToImmutableArray();
        if (ids.IsEmpty)
            return Task.FromResult(CommandResult.Fail(new CommandFailure("NothingSelected", "Nothing is selected.")));

        return _edit.ExecuteAsync(build(ids), ct);
    }

    /// <summary>
    /// Shared shape for a mask edit that sends the identical per-id command to every selected layer as
    /// one undo step (ToggleClipToBelowAsync's pattern): refuse an empty selection, bracket the loop in
    /// a history group, and stop at the first rejection so a partial selection cannot land as one entry.
    /// </summary>
    private async Task<CommandResult> ExecuteOnEachSelectedRowAsync(
        string historyDisplayName,
        Func<LayerId, DocumentCommand> build,
        CancellationToken ct
    )
    {
        var ids = _selected.ToImmutableArray();
        if (ids.IsEmpty)
            return CommandResult.Fail(new CommandFailure("NothingSelected", "Nothing is selected."));

        using var group = _edit.BeginHistoryGroup(historyDisplayName);
        var result = CommandResult.Ok();
        foreach (var id in ids)
        {
            result = await _edit.ExecuteAsync(build(id), ct).ConfigureAwait(true);
            if (!result.Succeeded)
                return result;
        }
        return result;
    }

    /// <summary>
    /// The negation is read once from the first selected row and sent to every selected layer — unlike
    /// ToggleClipToBelowAsync, where each layer inverts its own flag, a mixed-state selection here moves
    /// as one decision, matching how a multi-select checkbox toggle reads its anchor item.
    /// </summary>
    private Task<CommandResult> ToggleMaskStateAsync(
        string historyDisplayName,
        Func<LayerRowInfo, bool> negate,
        Func<LayerId, bool, DocumentCommand> build,
        CancellationToken ct
    )
    {
        if (_selected.Count == 0)
            return Task.FromResult(CommandResult.Fail(new CommandFailure("NothingSelected", "Nothing is selected.")));
        if (Rows.FirstOrDefault(r => r.Id == _selected[0]) is not { } firstRow)
            return Task.FromResult(CommandResult.Fail(new CommandFailure("NothingSelected", "Nothing is selected.")));

        var next = negate(firstRow.Info);
        return ExecuteOnEachSelectedRowAsync(historyDisplayName, id => build(id, next), ct);
    }

    /// <summary>Returns false when the drop was vetoed; nothing is executed in that case.</summary>
    public async Task<bool> ApplyDropAsync(
        ImmutableArray<LayerId> dragged,
        LayerId target,
        TreeDropPosition position,
        CancellationToken ct = default
    )
    {
        if (LayerDropPlanner.Plan(_tree.Rows, dragged, target, position) is not { } plan)
            return false;
        var result = await _edit.ExecuteAsync(LayerDropPlanner.ToCommand(plan), ct).ConfigureAwait(true);
        return result.Succeeded;
    }

    private void Refresh()
    {
        var rows = _tree.Rows;
        var childCounts = new Dictionary<LayerId, int>();
        foreach (var row in rows)
            childCounts[row.ParentId] = childCounts.GetValueOrDefault(row.ParentId) + 1;
        _childCounts = childCounts;
        // Read before the rows below are reconciled: what is new is what the panel had not seen.
        var known = _rows.Select(r => r.Id).ToHashSet();
        var added = rows.Where(r => !known.Contains(r.Id)).Select(r => r.Id).ToList();
        for (int i = _rows.Count - 1; i >= 0; i--)
            if (!rows.Any(r => r.Id == _rows[i].Id))
                _rows.RemoveAt(i);
        for (int i = 0; i < rows.Length; i++)
        {
            int existing = IndexOf(_rows, rows[i].Id);
            if (existing < 0)
                _rows.Insert(i, new LayerRowModel(rows[i]));
            else
            {
                _rows[existing].Info = rows[i];
                if (existing != i)
                    _rows.Move(existing, i);
                // Same staleness class v0.7b's findings recorded against CurvesEditorState.ActiveChannel:
                // focus must not keep pointing at a mask a revision just deleted or applied.
                if (!_rows[existing].Info.HasMask)
                    _rows[existing].MaskFocus = MaskFocus.Layer;
            }
        }
        bool adopted = false;
        if (_selectNextAdded && added.Count > 0)
        {
            _selected.Clear();
            _selected.AddRange(added);
            _selectNextAdded = false;
            adopted = true;
        }
        int dropped = _selected.RemoveAll(id => !rows.Any(r => r.Id == id));
        foreach (var row in _rows)
            row.IsSelected = _selected.Contains(row.Id);
        // Raised after the rows settle so a handler reads a consistent panel, and only on a real
        // change so an ordinary revision does not notify every binding.
        if (dropped > 0 || adopted)
            Raise(nameof(SelectedIds));
        RequestThumbnails();
        RowsRefreshed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Raised after the rows have been reconciled with a new revision, the selection already settled.</summary>
    public event EventHandler? RowsRefreshed;

    /// <summary>
    /// Requests a row's thumbnail (and its mask lane, when it has one) when that row's content
    /// actually moved — the narrowing v0.10a deferred and its findings then named as the remedy for
    /// the large-document repaint stall. Both lanes are scoped by the layer's own ContentVersion
    /// because LayerThumbnailRenderer caches both under it and every mask command bumps it, so a
    /// version that did not move means the renderer would answer from cache or re-render an identical
    /// bitmap. Doc 12's "refreshed on Document.Changed" is still satisfied: an edit to a layer moves
    /// that layer's version, and an edit to a NEIGHBOUR is what used to reproject this row's
    /// thumbnail for no reason.
    ///
    /// The bitmap the row actually holds is half the condition, not the request log: a render
    /// abandoned because the layer vanished mid-flight (LayerThumbnailQueue.FailureCount's case)
    /// delivers nothing, and a row left blank must be asked for again rather than being considered
    /// settled at that version.
    ///
    /// Why this is worth more than the call count it saves. LayerThumbnailRenderer caches by
    /// (id, ContentVersion, maxSize, mask) up to ThumbnailCacheLimit = 64 entries
    /// (LayerThumbnailRenderer.cs:26) and then clears the whole cache on the next insert (:60-62)
    /// rather than evicting selectively. Past roughly 64 live keys — about 64 layers, or 32 with
    /// masks, since each mask doubles the key count — the cache clears partway through a flush, so
    /// every unscoped request past that point is a full downsample, sequentially, on one pool thread.
    /// The cliff itself is unchanged and still there; what changes is how many requests meet it.
    /// dfverify's thumbnail-storm row measures exactly that regime.
    /// </summary>
    private void RequestThumbnails()
    {
        if (_thumbnails is null)
            return;
        foreach (var row in _rows)
        {
            ulong version = row.Info.ContentVersion;
            bool known = _requestedVersions.TryGetValue(row.Id, out ulong requested);
            bool moved = !known || requested != version;

            if (moved || !row.HasThumbnail)
                _thumbnails.Request(new ThumbnailRequest(row.Id, Mask: false));
            if (row.Info.HasMask && (moved || !row.HasMaskThumbnail))
                _thumbnails.Request(new ThumbnailRequest(row.Id, Mask: true));

            _requestedVersions[row.Id] = version;
        }
        // Rows that left take their remembered version with them: an id the engine reuses must not be
        // answered from what this panel knew about the row that held it before.
        if (_requestedVersions.Count > _rows.Count)
        {
            var live = _rows.Select(r => r.Id).ToHashSet();
            foreach (var id in _requestedVersions.Keys.Where(id => !live.Contains(id)).ToList())
                _requestedVersions.Remove(id);
        }
    }

    /// <summary>
    /// LayerThumbnailQueue.Ready is only ever raised through its own posted UI hop (default
    /// MessageLoop.BeginInvoke, or the injected thumbnailPost in a test), so this always runs on the
    /// UI thread already — setting a row's bitmap here raises that row's own PropertyChanged safely.
    /// </summary>
    private void OnThumbnailReady(ThumbnailRequest request, ThumbnailBitmap bitmap)
    {
        var row = _rows.FirstOrDefault(r => r.Id == request.Id);
        if (row is null)
            return; // the layer was deleted between the request and this delivery
        if (request.Mask)
            row.MaskThumbnail = bitmap;
        else
            row.Thumbnail = bitmap;
        ThumbnailRevision++;
        Raise(nameof(ThumbnailRevision));
    }

    private static int IndexOf(ObservableCollection<LayerRowModel> rows, LayerId id)
    {
        for (int i = 0; i < rows.Count; i++)
            if (rows[i].Id == id)
                return i;
        return -1;
    }

    public void Dispose()
    {
        _tree.Changed -= Refresh;
        if (_thumbnails is not null)
        {
            _thumbnails.Ready -= OnThumbnailReady;
            _thumbnails.Dispose();
        }
    }
}

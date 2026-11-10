using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Ops.Paint;

namespace Darkraise.Imaging.Editor.Tools;

public sealed class ToolManager : IDisposable
{
    private readonly Dictionary<ToolId, IToolController> _tools;
    private readonly ToolSelection _selection;
    private readonly ToolContext _context;
    private readonly CommandDispatcher _dispatcher;
    private bool _attached;
    private bool _disposed;

    public IReadOnlyList<ToolGroup> Rail { get; }
    public IToolController Active { get; private set; }
    public event EventHandler? ActiveChanged;

    /// <summary>Raised when the type tool's text edit starts or ends.</summary>
    public event EventHandler? TextSessionChanged;

    /// <summary>True while the type tool holds a live text edit.</summary>
    public bool IsTyping => Active is TypeToolController { LiveSession: not null };

    /// <summary>
    /// FR-SEL-04's boolean mode, shared by every selection tool and by the options bar's mode buttons.
    /// Exposed here because the bar is built from <see cref="Active"/> and needs the same instance; it is the session's (<see cref="ToolSelection"/>).
    /// </summary>
    public SelectionModeState SelectionModes => _selection.SelectionModes;

    /// <summary>
    /// The one context every controller here is activated with. Exposed so the seams the shell threads
    /// through it can be asserted against the shipped composition — <see cref="ToolContext.Snap"/> in
    /// particular, whose whole job is to read live document state at the moment of a drag, and which
    /// would look identical wired to nothing.
    /// </summary>
    public ToolContext Context => _context;

    /// <summary>
    /// A brush, pencil or eraser stroke is live or still committing, whichever tool is active now: a tool
    /// switch cancels a live stroke but leaves a released one committing (v0.34 D101).
    /// </summary>
    public bool AnyStrokeInFlight => _tools.Values.Any(t => t is BrushToolController { IsStroking: true });

    public ToolManager(
        CommandDispatcher dispatcher,
        ToolContext context,
        Action<string>? report = null,
        Action? onColorSettled = null,
        // Threaded straight to CropToolController; see its own doc comment on _postToUi for why a
        // commit continuation needs it.
        Action<Action>? postToUi = null,
        // The session's, so every workspace's manager follows one selection (spec §3.3). Null gives the
        // manager a selection of its own, which is what a lone manager in a test wants.
        ToolSelection? selection = null,
        // Where a failed commit of typed text is reported; it must outlast a refusal, so the host gives it a line that stays.
        Action<string>? reportFailure = null
    )
    {
        _dispatcher = dispatcher;
        _context = context;
        _selection = selection ?? new ToolSelection();
        Rail = _selection.Groups;
        _tools = [];
        foreach (var id in Enum.GetValues<ToolId>().Where(_selection.IsEnabled))
            _tools[id] = id switch
            {
                ToolId.Hand => new HandToolController(),
                ToolId.Zoom => new ZoomToolController(),
                // A view-model each, never one shared: FR-UI-04 keeps option values PER TOOL, so a
                // shared instance would hand the eraser whatever size the brush was left at. `id` is
                // passed straight through as the persisted slot key rather than a second flag, so
                // there is nothing here that could name one tool while persisting another's. The
                // view-models live on the session's ToolSelection.
                ToolId.Brush => new BrushToolController(
                    id,
                    BrushToolKind.Brush,
                    _selection.Options<BrushOptionsViewModel>(id),
                    report,
                    onColorSettled
                ),
                // The same controller as the brush, differing only in the kind it hands the paint port —
                // which is what selects PencilApplier's thresholded tip over the brush's analytic one.
                ToolId.Pencil => new BrushToolController(
                    id,
                    BrushToolKind.Pencil,
                    _selection.Options<BrushOptionsViewModel>(id),
                    report,
                    onColorSettled
                ),
                ToolId.Eraser => new BrushToolController(
                    id,
                    BrushToolKind.Eraser,
                    _selection.Options<BrushOptionsViewModel>(id),
                    report
                ),
                ToolId.Clone => new CloneToolController(id, _selection.Options<CloneOptionsViewModel>(id), report),
                ToolId.HealingBrush => new CloneToolController(
                    id,
                    _selection.Options<CloneOptionsViewModel>(id),
                    report,
                    BrushToolKind.HealingBrush
                ),
                ToolId.SpotHeal => new SpotHealToolController(id, _selection.Options<SpotHealOptionsViewModel>(id), report),
                ToolId.Eyedropper => new EyedropperToolController(),
                // One SelectionModeState shared across every selection tool, unlike the per-tool
                // options view-models above: FR-SEL-04's boolean mode is a property of the SELECTION,
                // not of whichever tool is drawing it, and Photoshop carries it across a tool switch.
                ToolId.MarqueeRect => new MarqueeToolController(id, ellipse: false, _selection.SelectionModes, report),
                ToolId.MarqueeRoundedRect => new MarqueeToolController(
                    id,
                    ellipse: false,
                    _selection.SelectionModes,
                    report,
                    _selection.Options<RoundedMarqueeOptionsViewModel>(id)
                ),
                ToolId.MarqueeEllipse => new MarqueeToolController(id, ellipse: true, _selection.SelectionModes, report),
                ToolId.Lasso => new LassoToolController(id, polygonal: false, _selection.SelectionModes, report),
                ToolId.PolygonLasso => new LassoToolController(id, polygonal: true, _selection.SelectionModes, report),
                ToolId.Wand => new WandToolController(
                    id,
                    _selection.Options<WandOptionsViewModel>(id),
                    _selection.SelectionModes,
                    report
                ),
                ToolId.Move => new MoveToolController(id, _selection.Options<MoveOptionsViewModel>(id), report),
                ToolId.Type => new TypeToolController(id, _selection.Options<TextOptionsViewModel>(id), report, reportFailure),
                ToolId.Shapes => new ShapesToolController(id, _selection.Options<ShapeOptionsViewModel>(id), report),
                ToolId.Gradient => new GradientToolController(id, _selection.Options<GradientOptionsViewModel>(id), report),
                ToolId.PaintBucket => new PaintBucketToolController(id, _selection.Options<BucketOptionsViewModel>(id), report),
                ToolId.Crop => new CropToolController(id, _selection.Options<CropOptionsViewModel>(id), report, postToUi),
                ToolId.Slice => new SliceToolController(id, report),
                _ => new PlaceholderToolController(id),
            };

        Active = _tools[_selection.Selected];
        Active.Activate(_context);
        _selection.SelectedChanged += OnSelectionChanged;
        if (_tools.TryGetValue(ToolId.Type, out var type) && type is TypeToolController typing)
            typing.SessionChanged += OnTextSessionChanged;
    }

    private void OnTextSessionChanged() => TextSessionChanged?.Invoke(this, EventArgs.Empty);

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        if (Active.Id == _selection.Selected)
            return;
        Active.Deactivate();
        Active = _tools[_selection.Selected];
        Active.Activate(_context);
        ActiveChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Binds every rail group's chord command, paired with <see cref="Detach"/> the way
    /// <c>ShortcutManager</c> pairs its own. Registration is kept out of the constructor because
    /// CommandDispatcher.Register throws on a duplicate id: a second manager built over a dispatcher
    /// the first still holds could not be constructed at all, and there was no way to release the
    /// first one's bindings.
    /// </summary>
    public void Attach()
    {
        if (_attached)
            throw new InvalidOperationException("This ToolManager is already attached.");
        // Every id is checked before any of them is bound, so a collision cannot leave the rail half
        // attached: the groups Register had already reached would keep routing here while the rest
        // stayed with whoever holds the colliding one.
        var commandIds = Rail.Select(g => g.Command);
        if (BindsBrushSize)
            commandIds = commandIds.Append(CommandId.BrushLarger).Append(CommandId.BrushSmaller);
        foreach (var id in commandIds)
            if (_dispatcher.IsRegistered(id))
                throw new InvalidOperationException($"Command '{id}' is already registered; detach its current owner first.");

        foreach (var group in Rail)
        {
            var key = group.Key;
            _dispatcher.Register(
                group.Command,
                () =>
                {
                    SelectGroup(key);
                    return Task.CompletedTask;
                }
            );
        }
        if (BindsBrushSize)
        {
            _dispatcher.Register(CommandId.BrushLarger, () => StepActiveBrush(+1));
            _dispatcher.Register(CommandId.BrushSmaller, () => StepActiveBrush(-1));
        }
        _attached = true;
    }

    /// <summary>Releases the rail's commands. Idempotent, and inert on a manager that never attached.</summary>
    public void Detach()
    {
        if (!_attached)
            return;
        foreach (var group in Rail)
            _dispatcher.Unregister(group.Command);
        if (BindsBrushSize)
        {
            _dispatcher.Unregister(CommandId.BrushLarger);
            _dispatcher.Unregister(CommandId.BrushSmaller);
        }
        _attached = false;
    }

    /// <summary>
    /// Releases the rail's commands, stops following the session's selection and releases every controller's
    /// hold on the shared options. Idempotent.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Detach();
        _selection.SelectedChanged -= OnSelectionChanged;
        if (_tools.TryGetValue(ToolId.Type, out var type) && type is TypeToolController typing)
            typing.SessionChanged -= OnTextSessionChanged;
        foreach (var tool in _tools.Values)
            (tool as IDisposable)?.Dispose();
    }

    // The bracket keys resize a brush-like tool, so they are bound only when this feature set has one.
    private bool BindsBrushSize => EditorFeatureMap.IsEnabled(CommandId.BrushLarger, _selection.Features);

    private Task StepActiveBrush(int direction)
    {
        if (Active.Options is BrushOptionsViewModel brush)
        {
            brush.StepSize(direction);
            // The brush ring is overlay paint; nothing else repaints it on a [ or ] (v0.32, B20).
            _context.Invalidate?.Invoke();
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Whether the active tool is taking typed characters right now — a live text session, and
    /// nothing else so far. Read by the shortcut table's text-input predicate, which must let a
    /// bare letter through to the canvas instead of firing a rail chord over it.
    /// </summary>
    public bool ActiveToolConsumesTypedCharacters => Active.ConsumesTypedCharacters;

    /// <summary>
    /// The options strip for a tool that need not be active. Null for a tool with no options and for a tool this
    /// manager's features leave out.
    /// </summary>
    public ToolOptionsViewModel? OptionsFor(ToolId id) => _tools.TryGetValue(id, out var tool) ? tool.Options : null;

    public void Select(ToolId id)
    {
        if (Active.Id == id)
            return;
        _selection.Select(id);
    }

    /// <summary>
    /// The tool a group's slot currently stands for — the active tool when it belongs to this group,
    /// and otherwise the one this group was last left on. The rail reads it to keep each slot's icon and
    /// tooltip naming the variant actually in force, which through v0.5 they did not.
    /// </summary>
    public ToolId CurrentInGroup(string key) => _selection.LastUsedIn(key) ?? Active.Id;

    /// <summary>
    /// Abandon whatever gesture the active tool has open — a half-drawn marquee, a live stroke, a move
    /// in flight. Called on a document switch.
    ///
    /// <para>
    /// A v0.5 debt paid here: <c>OnActiveDocumentChanged</c> did not touch the active tool, so a handle
    /// survived a tab switch. v0.5 bounded the consequence to wasted work plus a caught exception,
    /// because InteractiveSession pins its pre-session revision. v0.6 makes it sharper — Document's
    /// generic BeginInteractive allows exactly ONE live session, so a handle left open on the outgoing
    /// document refuses the next gesture on the incoming one.
    /// </para>
    ///
    /// <para>Deactivate/Activate rather than a bespoke Cancel method: every controller already abandons
    /// its gesture in Deactivate, so there is one abandon path rather than two that could drift.</para>
    /// </summary>
    public void CancelActiveGesture()
    {
        Active.AbandonGesture();
        Active.Activate(_context);
    }

    /// <summary>
    /// Abandon without re-activating — the teardown path. <see cref="CancelActiveGesture"/> re-arms the
    /// controller because the tool stays selected across a document switch; nothing needs re-arming
    /// when the window itself is going away.
    /// </summary>
    public void AbandonActiveGesture() => Active.AbandonGesture();

    /// <summary>Chord entry point: advance inside the group if it is already active, else restore its last variant.</summary>
    public void SelectGroup(string key)
    {
        var group = Rail.FirstOrDefault(g => g.Key == key);
        if (group is null)
            return;
        if (group.Variants.Contains(Active.Id))
            CycleGroup(key);
        else
            Select(_selection.LastUsedIn(key) ?? group.Primary);
    }

    /// <summary>Advance to the next variant, wrapping. Used by the chord path and the D1 rail flyout.</summary>
    public void CycleGroup(string key)
    {
        var group = Rail.FirstOrDefault(g => g.Key == key);
        if (group is null || group.Variants.Length == 0)
            return;
        var current = group.Variants.IndexOf(Active.Id);
        Select(group.Variants[(current + 1) % group.Variants.Length]);
    }

    /// <summary>The rail's groups, one list for every manager and for <see cref="ToolSelection"/>.</summary>
    internal static readonly ImmutableArray<ToolGroup> RailGroups = BuildRail();

    /// <summary>
    /// <see cref="RailGroups"/> with only the variants <paramref name="features"/> enables. A group with none is
    /// dropped, and a group's primary is its first enabled variant.
    /// </summary>
    internal static ImmutableArray<ToolGroup> GroupsFor(EditorFeatures features)
    {
        var groups = ImmutableArray.CreateBuilder<ToolGroup>(RailGroups.Length);
        foreach (var group in RailGroups)
        {
            ImmutableArray<ToolId> variants = [.. group.Variants.Where(id => EditorFeatureMap.IsEnabled(id, features))];
            if (variants.Length > 0)
                groups.Add(group with { Primary = variants[0], Variants = variants });
        }
        return groups.ToImmutable();
    }

    private static ImmutableArray<ToolGroup> BuildRail() =>
        [
            new(ToolId.Move, [ToolId.Move], "V", CommandId.ToolMove),
            new(
                ToolId.MarqueeRect,
                [ToolId.MarqueeRect, ToolId.MarqueeRoundedRect, ToolId.MarqueeEllipse],
                "M",
                CommandId.ToolMarquee
            ),
            new(ToolId.Lasso, [ToolId.Lasso, ToolId.PolygonLasso], "L", CommandId.ToolLasso),
            new(ToolId.Wand, [ToolId.Wand], "W", CommandId.ToolWand),
            new(ToolId.Crop, [ToolId.Crop], "C", CommandId.ToolCrop),
            new(ToolId.Slice, [ToolId.Slice], "K", CommandId.ToolSlice),
            // The pencil rides B with the brush rather than taking a slot of its own: that is Photoshop's
            // pairing, it costs no new chord on a rail already sixteen slots deep, and Variants is the
            // mechanism marquee and lasso already use for exactly this.
            new(ToolId.Brush, [ToolId.Brush, ToolId.Pencil], "B", CommandId.ToolBrush),
            new(ToolId.Eraser, [ToolId.Eraser], "E", CommandId.ToolEraser),
            // Two variants on one chord, the mechanism marquee, lasso and brush/pencil already use.
            // Gradient is primary because it is the one people reach for more often, which is also
            // Photoshop's ordering. It sits with the painting tools, as the rail groups them.
            new(ToolId.Gradient, [ToolId.Gradient, ToolId.PaintBucket], "G", CommandId.ToolBucketGradient),
            new(ToolId.SpotHeal, [ToolId.SpotHeal, ToolId.HealingBrush], "J", CommandId.ToolSpotHeal),
            new(ToolId.Clone, [ToolId.Clone], "S", CommandId.ToolClone),
            new(ToolId.Type, [ToolId.Type], "T", CommandId.ToolType),
            new(ToolId.Shapes, [ToolId.Shapes], "U", CommandId.ToolShapes),
            new(ToolId.Eyedropper, [ToolId.Eyedropper], "I", CommandId.ToolEyedropper),
            new(ToolId.Hand, [ToolId.Hand], "H", CommandId.ToolHand),
            new(ToolId.Zoom, [ToolId.Zoom], "Z", CommandId.ToolZoom),
        ];
}

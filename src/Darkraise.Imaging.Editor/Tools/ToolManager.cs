using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Ops.Paint;

namespace Darkraise.Imaging.Editor.Tools;

public sealed class ToolManager
{
    private readonly Dictionary<ToolId, IToolController> _tools;
    private readonly Dictionary<string, ToolId> _lastUsedInGroup = [];
    private readonly ToolContext _context;
    private readonly CommandDispatcher _dispatcher;
    private bool _attached;

    private readonly SelectionModeState _modes = new();

    public IReadOnlyList<ToolGroup> Rail { get; }
    public IToolController Active { get; private set; }
    public event EventHandler? ActiveChanged;

    /// <summary>
    /// FR-SEL-04's boolean mode, shared by every selection tool and by the options bar's mode buttons.
    /// Exposed here because the bar is built from <see cref="Active"/> and needs the same instance.
    /// </summary>
    public SelectionModeState SelectionModes => _modes;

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
    public bool AnyStrokeInFlight =>
        _tools.Values.Any(t => t is BrushToolController { IsStroking: true });

    public ToolManager(
        CommandDispatcher dispatcher,
        ToolContext context,
        Action<string>? report = null,
        Action? onColorSettled = null,
        // Threaded straight to CropToolController; see its own doc comment on _postToUi for why a
        // commit continuation needs it.
        Action<Action>? postToUi = null
    )
    {
        _dispatcher = dispatcher;
        _context = context;
        Rail = BuildRail();
        _tools = [];
        foreach (var id in Enum.GetValues<ToolId>())
            _tools[id] = id switch
            {
                ToolId.Hand => new HandToolController(),
                ToolId.Zoom => new ZoomToolController(),
                // A view-model each, never one shared: FR-UI-04 keeps option values PER TOOL, so a
                // shared instance would hand the eraser whatever size the brush was left at. `id` is
                // passed straight through as the persisted slot key rather than a second flag, so
                // there is nothing here that could name one tool while persisting another's.
                ToolId.Brush => new BrushToolController(
                    id,
                    BrushToolKind.Brush,
                    new BrushOptionsViewModel(id),
                    report,
                    onColorSettled
                ),
                // The same controller as the brush, differing only in the kind it hands the paint port —
                // which is what selects PencilApplier's thresholded tip over the brush's analytic one.
                ToolId.Pencil => new BrushToolController(
                    id,
                    BrushToolKind.Pencil,
                    new BrushOptionsViewModel(id),
                    report,
                    onColorSettled
                ),
                ToolId.Eraser => new BrushToolController(
                    id,
                    BrushToolKind.Eraser,
                    new BrushOptionsViewModel(id),
                    report
                ),
                ToolId.Clone => new CloneToolController(id, new CloneOptionsViewModel(), report),
                ToolId.HealingBrush => new CloneToolController(
                    id,
                    new CloneOptionsViewModel(id),
                    report,
                    BrushToolKind.HealingBrush
                ),
                ToolId.SpotHeal => new SpotHealToolController(
                    id,
                    new SpotHealOptionsViewModel(),
                    report
                ),
                ToolId.Eyedropper => new EyedropperToolController(),
                // One SelectionModeState shared across every selection tool, unlike the per-tool
                // options view-models above: FR-SEL-04's boolean mode is a property of the SELECTION,
                // not of whichever tool is drawing it, and Photoshop carries it across a tool switch.
                ToolId.MarqueeRect => new MarqueeToolController(id, ellipse: false, _modes, report),
                ToolId.MarqueeEllipse => new MarqueeToolController(
                    id,
                    ellipse: true,
                    _modes,
                    report
                ),
                ToolId.Lasso => new LassoToolController(id, polygonal: false, _modes, report),
                ToolId.PolygonLasso => new LassoToolController(id, polygonal: true, _modes, report),
                ToolId.Wand => new WandToolController(
                    id,
                    new WandOptionsViewModel(),
                    _modes,
                    report
                ),
                ToolId.Move => new MoveToolController(id, new MoveOptionsViewModel(), report),
                ToolId.Type => new TypeToolController(id, new TextOptionsViewModel(), report),
                ToolId.Shapes => new ShapesToolController(id, new ShapeOptionsViewModel(), report),
                ToolId.Gradient => new GradientToolController(
                    id,
                    new GradientOptionsViewModel(),
                    report
                ),
                ToolId.PaintBucket => new PaintBucketToolController(
                    id,
                    new BucketOptionsViewModel(),
                    report
                ),
                ToolId.Crop => new CropToolController(
                    id,
                    new CropOptionsViewModel(),
                    report,
                    postToUi
                ),
                _ => new PlaceholderToolController(id),
            };

        Active = _tools[ToolId.Move];
        Active.Activate(_context);
        foreach (var group in Rail)
            _lastUsedInGroup[group.Key] = group.Primary;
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
        var commandIds = Rail.Select(g => g.Command)
            .Append(CommandId.BrushLarger)
            .Append(CommandId.BrushSmaller);
        foreach (var id in commandIds)
            if (_dispatcher.IsRegistered(id))
                throw new InvalidOperationException(
                    $"Command '{id}' is already registered; detach its current owner first."
                );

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
        _dispatcher.Register(CommandId.BrushLarger, () => StepActiveBrush(+1));
        _dispatcher.Register(CommandId.BrushSmaller, () => StepActiveBrush(-1));
        _attached = true;
    }

    /// <summary>Releases the rail's commands. Idempotent, and inert on a manager that never attached.</summary>
    public void Detach()
    {
        if (!_attached)
            return;
        foreach (var group in Rail)
            _dispatcher.Unregister(group.Command);
        _dispatcher.Unregister(CommandId.BrushLarger);
        _dispatcher.Unregister(CommandId.BrushSmaller);
        _attached = false;
    }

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

    /// <summary>The options strip for a tool that need not be active — every controller exists from
    /// construction on, unlike <see cref="Active"/> which only one tool holds at a time.</summary>
    public ToolOptionsViewModel? OptionsFor(ToolId id) => _tools[id].Options;

    public void Select(ToolId id)
    {
        if (Active.Id == id)
            return;
        Active.Deactivate();
        Active = _tools[id];
        Active.Activate(_context);
        foreach (var group in Rail)
            if (group.Variants.Contains(id))
                _lastUsedInGroup[group.Key] = id;
        ActiveChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The tool a group's slot currently stands for — the active tool when it belongs to this group,
    /// and otherwise the one this group was last left on. The rail reads it to keep each slot's icon and
    /// tooltip naming the variant actually in force, which through v0.5 they did not.
    /// </summary>
    public ToolId CurrentInGroup(string key) =>
        _lastUsedInGroup.TryGetValue(key, out var id) ? id : Active.Id;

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
            Select(_lastUsedInGroup[key]);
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

    private static ImmutableArray<ToolGroup> BuildRail() =>
        [
            new(ToolId.Move, [ToolId.Move], "V", CommandId.ToolMove),
            new(
                ToolId.MarqueeRect,
                [ToolId.MarqueeRect, ToolId.MarqueeEllipse],
                "M",
                CommandId.ToolMarquee
            ),
            new(ToolId.Lasso, [ToolId.Lasso, ToolId.PolygonLasso], "L", CommandId.ToolLasso),
            new(ToolId.Wand, [ToolId.Wand], "W", CommandId.ToolWand),
            new(ToolId.Crop, [ToolId.Crop], "C", CommandId.ToolCrop),
            // The pencil rides B with the brush rather than taking a slot of its own: that is Photoshop's
            // pairing, it costs no new chord on a rail already sixteen slots deep, and Variants is the
            // mechanism marquee and lasso already use for exactly this.
            new(ToolId.Brush, [ToolId.Brush, ToolId.Pencil], "B", CommandId.ToolBrush),
            new(ToolId.Eraser, [ToolId.Eraser], "E", CommandId.ToolEraser),
            new(ToolId.Clone, [ToolId.Clone], "S", CommandId.ToolClone),
            new(
                ToolId.SpotHeal,
                [ToolId.SpotHeal, ToolId.HealingBrush],
                "J",
                CommandId.ToolSpotHeal
            ),
            new(ToolId.Type, [ToolId.Type], "T", CommandId.ToolType),
            // Two variants on one chord, the mechanism marquee, lasso and brush/pencil already use.
            // Gradient is primary because it is the one people reach for more often, which is also
            // Photoshop's ordering.
            new(
                ToolId.Gradient,
                [ToolId.Gradient, ToolId.PaintBucket],
                "G",
                CommandId.ToolBucketGradient
            ),
            new(ToolId.Eyedropper, [ToolId.Eyedropper], "I", CommandId.ToolEyedropper),
            new(ToolId.Shapes, [ToolId.Shapes], "U", CommandId.ToolShapes),
            new(ToolId.Hand, [ToolId.Hand], "H", CommandId.ToolHand),
            new(ToolId.Zoom, [ToolId.Zoom], "Z", CommandId.ToolZoom),
        ];
}

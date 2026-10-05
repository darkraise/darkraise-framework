using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Effects;
using Darkraise.Imaging.Interop;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Scheduling;

namespace Darkraise.Imaging.Text;

// On-canvas text editing (doc 07 §On-canvas editing). A live gesture that edits one text unit through
// typed operations, previews by publishing the command its commit will run (the compositor draws text
// layers), and folds into exactly one undo entry at commit. Caret motion is grapheme-cluster aware via the DirectWrite
// cluster map (NFR-16); Up/Down and hit-testing go through IDWriteTextLayout's hit-test surface.

[SuppressMessage(
    "Naming",
    "CA1720:Identifier contains type name",
    Justification = "Char names a caret step over one grapheme cluster (the editing unit), matching the "
        + "doc 07 API sketch — not the System.Char type."
)]
public enum CaretMove : byte
{
    Char,
    CharBack,
    Word,
    WordBack,
    LineStart,
    LineEnd,
    Up,
    Down,
    DocStart,
    DocEnd,
}

// Caret box, selection rectangles and layout extent, all in document pixels; BoxOverflow is set when a
// paragraph's laid-out height exceeds its box (FR-TXT overflow badge).
public readonly record struct TextEditGeometry(
    RectD CaretRectDoc,
    ImmutableArray<RectD> SelectionRectsDoc,
    RectD LayoutBoundsDoc,
    bool BoxOverflow
);

internal enum TextEditKind
{
    NewPoint,
    NewParagraph,
    ForLayer,
}

// Standalone descriptor (InteractiveDescriptor is a readonly record struct and cannot be a base). The
// three factories name the three entry gestures; Interactive exposes the ordered-mailbox descriptor for
// callers that drive the session through IInteractiveSession.Update (text ops are ordered, never coalesced).
public sealed record TextEditDescriptor
{
    internal TextEditKind Kind { get; init; }
    internal PointD Anchor { get; init; }
    internal RectD Box { get; init; }
    internal TextStyle? Style { get; init; }
    internal LayerId LayerId { get; init; }
    internal PointD? HitPoint { get; init; }

    public static TextEditDescriptor NewPointText(PointD anchor, TextStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return new()
        {
            Kind = TextEditKind.NewPoint,
            Anchor = anchor,
            Style = style,
        };
    }

    public static TextEditDescriptor NewParagraphText(RectD box, TextStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return new()
        {
            Kind = TextEditKind.NewParagraph,
            Box = box,
            Style = style,
        };
    }

    public static TextEditDescriptor ForLayer(LayerId id, PointD? hitPoint = null) =>
        new()
        {
            Kind = TextEditKind.ForLayer,
            LayerId = id,
            HitPoint = hitPoint,
        };

    internal string DisplayName => Kind == TextEditKind.ForLayer ? "Edit Text" : "Add Text";

    public InteractiveDescriptor Interactive => new(DisplayName, InteractiveCoalescing.PointQueue);
}

public interface ITextEditSession : IInteractiveSession
{
    /// <summary>
    /// Whether the live edit currently holds anything that would composite — the same rule
    /// <see cref="TextContent.HasInk"/> states and the compositor gates on. The type tool asks this on
    /// a tool switch, where a session with ink is committed and an empty one is cancelled rather than
    /// left as an invisible row in the layers panel.
    /// </summary>
    bool HasInk { get; }

    /// <summary>
    /// Whether this edit is point text or a wrapping paragraph. Fixed for the life of the
    /// session. A caller that opened the session with a descriptor already knows, but one that
    /// re-entered an existing layer through <see cref="TextEditDescriptor.ForLayer"/> does not —
    /// it never saw the gesture that created the layer, and only the content knows.
    /// </summary>
    TextKind Kind { get; }

    /// <summary>
    /// The layer's current style. Needed by the same caller as <see cref="Kind"/> and for the
    /// same reason: a session re-entered through <see cref="TextEditDescriptor.ForLayer"/>
    /// carries styling the caller never chose, and a styling strip that showed its own stale
    /// values instead would overwrite the real ones the moment anything was adjusted.
    /// </summary>
    TextStyle Style { get; }

    void InsertText(string text);
    void DeleteBackward();
    void DeleteForward();
    void MoveCaret(CaretMove move, bool extend);
    void SetCaretFromPoint(PointD point, bool extend);
    void SelectAll();
    void SetLayerStyle(TextStyle style);
    void SetSelectionRunStyle(RunStyleOverrides styleOverrides);
    void SetBoxSize(SizeD size);
    event Action<TextEditGeometry>? GeometryChanged;
}

internal sealed class TextEditSession : PinnedPreviewSession, ITextEditSession
{
    private static readonly StrategyBasedComWrappers ComWrappers = new();

    private readonly TextEditDescriptor _descriptor;
    private readonly double _ppi;
    private readonly Lazy<IDWriteFactory> _factory;
    private readonly List<StyleRun> _runs = new();

    private LayerId? _targetId; // null = new-layer path; set = edit an existing TextLayer
    private TextKind _kind;
    private string _text = string.Empty;
    private TextStyle _style = null!;
    private PointD _contentAnchor;
    private SizeD _box;
    private Matrix3x2D _transform = Matrix3x2D.Identity;
    private int _caret; // UTF-16 index of the caret
    private int _anchorPos; // UTF-16 index of the selection anchor
    private TextEditGeometry _lastGeometry;
    private LayerEffectStack _effects = LayerEffectStack.Empty;

    // Where the committed text of an existing layer puts ink. The first preview replaces those glyphs,
    // and no earlier preview's region covers them, so every preview names this region too.
    private RectI _committedInk;
    private RectI? _lastPreviewRegion;

    public event Action<TextEditGeometry>? GeometryChanged;

    internal TextEditSession(Document doc, TextEditDescriptor descriptor)
        : base(doc, "text edit")
    {
        _descriptor = descriptor;
        _factory = new Lazy<IDWriteFactory>(
            CreateFactory,
            LazyThreadSafetyMode.ExecutionAndPublication
        );
        _ppi = PreSession.Ppi;
        try
        {
            Initialize(descriptor);
            if (_targetId is not null)
                _committedInk = InkRegion(LayoutBoundsOf(Snapshot()));
        }
        catch
        {
            // Validation failed (not a text layer / locked): drop the factory and the pin, then rethrow.
            if (_factory.IsValueCreated)
                ((ComObject)(object)_factory.Value).FinalRelease();
            AbortConstruction();
            throw;
        }
    }

    // Test-only reads of the authoritative (synchronously-updated) edit state.
    internal int CaretUtf16
    {
        get
        {
            lock (Gate)
                return _caret;
        }
    }

    internal (int Start, int Length) SelectionUtf16
    {
        get
        {
            lock (Gate)
                return SelectionRange();
        }
    }

    internal string CurrentText
    {
        get
        {
            lock (Gate)
                return _text;
        }
    }

    public bool HasInk
    {
        get
        {
            lock (Gate)
                return !string.IsNullOrEmpty(_text);
        }
    }

    public TextKind Kind
    {
        get
        {
            lock (Gate)
                return _kind;
        }
    }

    public TextStyle Style
    {
        get
        {
            lock (Gate)
                return _style;
        }
    }

    internal RectI CommittedInkForTests => _committedInk;

    internal RectI? LastPreviewRegionForTests
    {
        get
        {
            lock (Gate)
                return _lastPreviewRegion;
        }
    }

    internal TextEditGeometry LastGeometry
    {
        get
        {
            lock (Gate)
                return _lastGeometry;
        }
    }

    private void Initialize(TextEditDescriptor d)
    {
        switch (d.Kind)
        {
            case TextEditKind.NewPoint:
                _kind = TextKind.Point;
                _style = d.Style!;
                _contentAnchor = d.Anchor;
                break;
            case TextEditKind.NewParagraph:
                _kind = TextKind.Paragraph;
                _style = d.Style!;
                _contentAnchor = new PointD(d.Box.X, d.Box.Y);
                _box = new SizeD(d.Box.Width, d.Box.Height);
                break;
            case TextEditKind.ForLayer:
                // A missing id is UnknownLayer; a resolved layer of the wrong kind is NotAText — distinct,
                // the same split ShapeEditSession draws (T5), so callers can tell the two apart.
                var node =
                    PreSession.FindLayer(d.LayerId)
                    ?? throw new InvalidLayerOperationException(
                        LayerOperationError.UnknownLayer,
                        $"No layer {d.LayerId.Value}"
                    );
                var layer =
                    node as TextLayer
                    ?? throw new InvalidLayerOperationException(
                        LayerOperationError.NotAText,
                        $"Layer {d.LayerId.Value} is not a text layer"
                    );
                if ((layer.Locks & LayerLocks.Pixels) != 0)
                    throw new LayerLockedException(
                        layer.Locks,
                        $"Layer {layer.Name} is locked for editing"
                    );
                _effects = layer.Effects;
                _targetId = d.LayerId;
                var c = layer.Content;
                _kind = c.Kind;
                _style = c.Style;
                _text = c.Text;
                _contentAnchor = c.Anchor;
                _box = c.BoxSize;
                _transform = c.Transform;
                foreach (var r in c.Runs)
                    _runs.Add(r);
                if (d.HitPoint is { } hp)
                    InitCaretFromHit(hp);
                else
                    SetCaret(_text.Length, extend: false);
                break;
        }
    }

    private void InitCaretFromHit(PointD hp)
    {
        var layout = BuildLayout(Snapshot());
        try
        {
            SetCaret(HitTestDoc(layout, hp), extend: false);
        }
        finally
        {
            Release(layout);
        }
    }

    // --- ITextEditSession ---

    public void InsertText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
            return;
        lock (Gate)
        {
            ThrowIfClosed();
            DeleteSelectionCore();
            _text = _text.Insert(_caret, text);
            ShiftRunsForInsert(_caret, text.Length);
            SetCaret(_caret + text.Length, extend: false);
            Refresh(null);
        }
    }

    public void DeleteBackward()
    {
        lock (Gate)
        {
            ThrowIfClosed();
            if (HasSelection())
            {
                DeleteSelectionCore();
                Refresh(null);
                return;
            }
            if (_caret == 0)
            {
                Refresh(null);
                return;
            }
            int prev = PrevClusterBoundaryLive(_caret);
            _text = _text.Remove(prev, _caret - prev);
            ShiftRunsForDelete(prev, _caret - prev);
            SetCaret(prev, extend: false);
            Refresh(null);
        }
    }

    public void DeleteForward()
    {
        lock (Gate)
        {
            ThrowIfClosed();
            if (HasSelection())
            {
                DeleteSelectionCore();
                Refresh(null);
                return;
            }
            if (_caret >= _text.Length)
            {
                Refresh(null);
                return;
            }
            int next = NextClusterBoundaryLive(_caret);
            _text = _text.Remove(_caret, next - _caret);
            ShiftRunsForDelete(_caret, next - _caret);
            _anchorPos = _caret;
            Refresh(null);
        }
    }

    public void MoveCaret(CaretMove move, bool extend)
    {
        lock (Gate)
        {
            ThrowIfClosed();
            switch (move)
            {
                case CaretMove.DocStart:
                    SetCaret(0, extend);
                    Refresh(null);
                    break;
                case CaretMove.DocEnd:
                    SetCaret(_text.Length, extend);
                    Refresh(null);
                    break;
                case CaretMove.Word:
                    SetCaret(StepTarget(extend, forward: true, () => NextWord(_caret)), extend);
                    Refresh(null);
                    break;
                case CaretMove.WordBack:
                    SetCaret(StepTarget(extend, forward: false, () => PrevWord(_caret)), extend);
                    Refresh(null);
                    break;
                case CaretMove.Char:
                    Refresh(l =>
                        SetCaret(
                            StepTarget(
                                extend,
                                forward: true,
                                () => NextBoundary(ClusterBoundaries(l), _caret)
                            ),
                            extend
                        )
                    );
                    break;
                case CaretMove.CharBack:
                    Refresh(l =>
                        SetCaret(
                            StepTarget(
                                extend,
                                forward: false,
                                () => PrevBoundary(ClusterBoundaries(l), _caret)
                            ),
                            extend
                        )
                    );
                    break;
                case CaretMove.LineStart:
                    Refresh(l => SetCaret(LineEdge(l, _caret, toStart: true), extend));
                    break;
                case CaretMove.LineEnd:
                    Refresh(l => SetCaret(LineEdge(l, _caret, toStart: false), extend));
                    break;
                case CaretMove.Up:
                    Refresh(l => SetCaret(VerticalMove(l, _caret, -1), extend));
                    break;
                case CaretMove.Down:
                    Refresh(l => SetCaret(VerticalMove(l, _caret, +1), extend));
                    break;
            }
        }
    }

    public void SetCaretFromPoint(PointD point, bool extend)
    {
        lock (Gate)
        {
            ThrowIfClosed();
            Refresh(l => SetCaret(HitTestDoc(l, point), extend));
        }
    }

    public void SelectAll()
    {
        lock (Gate)
        {
            ThrowIfClosed();
            _anchorPos = 0;
            _caret = _text.Length;
            Refresh(null);
        }
    }

    public void SetLayerStyle(TextStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        lock (Gate)
        {
            ThrowIfClosed();
            _style = style;
            Refresh(null);
        }
    }

    public void SetSelectionRunStyle(RunStyleOverrides styleOverrides)
    {
        ArgumentNullException.ThrowIfNull(styleOverrides);
        lock (Gate)
        {
            ThrowIfClosed();
            var (start, len) = SelectionRange();
            if (len > 0)
                _runs.Add(new StyleRun(start, len, styleOverrides));
            Refresh(null);
        }
    }

    public void SetBoxSize(SizeD size)
    {
        lock (Gate)
        {
            ThrowIfClosed();
            _box = size;
            Refresh(null);
        }
    }

    // Generic IInteractiveSession bridge: a bare point moves the caret, a string parameter inserts. Unlike
    // IInteractiveSession.Update's "non-blocking; UI-thread safe" contract comment, this is NOT a mailbox
    // post — it runs a synchronous DirectWrite relayout under Gate on the calling thread (see Refresh),
    // once per call. That is fine at keyboard/pointer input rates, but callers must not assume a µs-scale
    // enqueue here. The typed methods above are the primary API; this bridge exists only for callers that
    // drive sessions uniformly through the interface.
    public override void Update(in InteractiveInputValue input)
    {
        if (input.Point is { } p)
            SetCaretFromPoint(p, extend: false);
        else if (input.Parameters is string s)
            InsertText(s);
    }

    public override Task<CommandResult> CommitAsync(CancellationToken ct = default)
    {
        TextContent content;
        lock (Gate)
        {
            ThrowIfClosed();
            Terminated = true;
            content = Snapshot();
        }
        // doc 11 §Step grouping: one gesture = one Session entry. The base republishes the pinned
        // baseline first, so the command never lands a second time on its own last preview.
        return Commit(BuildCommand(content, null), ct);
    }

    // The command commit runs, which is also what every preview publishes, so an edit and its preview can
    // never disagree about what the text is. The compositor draws text layers, so the preview IS the layer.
    private DocumentCommand BuildCommand(TextContent content, RectI? previewDirty) =>
        _targetId is { } id
            ? new SetTextContentCommand(id, content, previewDirty)
            : new NewTextLayerCommand(_descriptor.DisplayName, content, previewDirty);

    // Where a layout with these bounds can put ink: grown by one em for glyph overhang, which italics and
    // swashes reach past the layout box, and by the layer's effect reach; rounded out to whole pixels and
    // clipped to the canvas.
    private RectI InkRegion(RectD layoutBoundsDoc)
    {
        double grow =
            Math.Ceiling(MaxSizePt() * _ppi / 72.0)
            + LayerEffectRenderer.MeasureOutset(_effects, 1.0);
        int x0 = (int)Math.Floor(layoutBoundsDoc.X - grow);
        int y0 = (int)Math.Floor(layoutBoundsDoc.Y - grow);
        int x1 = (int)Math.Ceiling(layoutBoundsDoc.X + layoutBoundsDoc.Width + grow);
        int y1 = (int)Math.Ceiling(layoutBoundsDoc.Y + layoutBoundsDoc.Height + grow);
        var canvas = PreSession.CanvasSize;
        return RectI.Intersect(
            new RectI(0, 0, canvas.Width, canvas.Height),
            new RectI(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0))
        );
    }

    private double MaxSizePt()
    {
        double max = _style.SizePt;
        foreach (var run in _runs)
            if (run.Overrides.SizePt is double size && size > max)
                max = size;
        return max;
    }

    private RectD LayoutBoundsOf(TextContent content)
    {
        var layout = BuildLayout(content);
        try
        {
            Marshal.ThrowExceptionForHR(layout.GetMetrics(out var m));
            return LayoutToDoc(new RectD(m.Left, m.Top, m.Width, m.Height));
        }
        finally
        {
            Release(layout);
        }
    }

    // The canvas region this preview can differ from the baseline in, or null for the whole canvas.
    // Document.PreviewInteractiveAsync already adds the previous preview's region, so only the new layout
    // and the committed glyphs the first preview replaced are named here.
    private RectI? PreviewRegion()
    {
        if (_transform != Matrix3x2D.Identity)
            return null; // LayoutToDoc translates the origin only, so rotated bounds would be wrong
        var ink = InkRegion(_lastGeometry.LayoutBoundsDoc);
        if (_committedInk.IsEmpty)
            return ink;
        return ink.IsEmpty ? _committedInk : RectI.Union(ink, _committedInk);
    }

    protected override void OnDisposed()
    {
        if (_factory.IsValueCreated)
            ((ComObject)(object)_factory.Value).FinalRelease();
    }

    // --- state helpers (all under Gate) ---

    private (int Start, int Length) SelectionRange()
    {
        int a = Math.Min(_anchorPos, _caret);
        int b = Math.Max(_anchorPos, _caret);
        return (a, b - a);
    }

    private bool HasSelection() => SelectionRange().Length > 0;

    // A step move (Char/CharBack/Word/WordBack) with extend:false over an active selection collapses to
    // the near edge in the step's direction — the selection's end for a forward step, its start for a
    // backward step — rather than also taking a step from wherever the caret currently sits (standard
    // editor convention: Right/Ctrl+Right collapse-to-end, Left/Ctrl+Left collapse-to-start). extend:true,
    // and extend:false with no active selection, always take the real step.
    private int StepTarget(bool extend, bool forward, Func<int> step)
    {
        if (!extend && HasSelection())
        {
            var (start, len) = SelectionRange();
            return forward ? start + len : start;
        }
        return step();
    }

    private void SetCaret(int pos, bool extend)
    {
        _caret = Math.Clamp(pos, 0, _text.Length);
        if (!extend)
            _anchorPos = _caret;
    }

    private void DeleteSelectionCore()
    {
        var (start, len) = SelectionRange();
        if (len == 0)
            return;
        _text = _text.Remove(start, len);
        ShiftRunsForDelete(start, len);
        _caret = start;
        _anchorPos = start;
    }

    private int NextWord(int caret)
    {
        int n = _text.Length;
        int i = caret;
        while (i < n && !char.IsWhiteSpace(_text[i]))
            i++;
        while (i < n && char.IsWhiteSpace(_text[i]))
            i++;
        return i;
    }

    private int PrevWord(int caret)
    {
        int i = caret;
        while (i > 0 && char.IsWhiteSpace(_text[i - 1]))
            i--;
        while (i > 0 && !char.IsWhiteSpace(_text[i - 1]))
            i--;
        return i;
    }

    private void ShiftRunsForInsert(int at, int len)
    {
        for (int i = 0; i < _runs.Count; i++)
        {
            var r = _runs[i];
            if (r.StartUtf16 >= at)
                _runs[i] = r with { StartUtf16 = r.StartUtf16 + len };
            else if (r.StartUtf16 + r.LengthUtf16 > at)
                _runs[i] = r with { LengthUtf16 = r.LengthUtf16 + len };
        }
    }

    private void ShiftRunsForDelete(int at, int len)
    {
        int end = at + len;
        for (int i = _runs.Count - 1; i >= 0; i--)
        {
            var r = _runs[i];
            int rEnd = r.StartUtf16 + r.LengthUtf16;
            if (r.StartUtf16 >= end)
            {
                _runs[i] = r with { StartUtf16 = r.StartUtf16 - len };
            }
            else if (rEnd > at)
            {
                int ns = Math.Min(r.StartUtf16, at);
                int ne = Math.Max(rEnd - len, at);
                if (ne - ns <= 0)
                    _runs.RemoveAt(i);
                else
                    _runs[i] = r with { StartUtf16 = ns, LengthUtf16 = ne - ns };
            }
        }
    }

    private TextContent Snapshot() =>
        new()
        {
            Kind = _kind,
            Text = _text,
            Style = _style,
            Runs = RunsSnapshot(),
            Anchor = _contentAnchor,
            BoxSize = _box,
            Transform = _transform,
        };

    private ImmutableArray<StyleRun> RunsSnapshot()
    {
        if (_runs.Count == 0)
            return ImmutableArray<StyleRun>.Empty;
        var b = ImmutableArray.CreateBuilder<StyleRun>(_runs.Count);
        foreach (var r in _runs)
        {
            int start = Math.Clamp(r.StartUtf16, 0, _text.Length);
            int len = Math.Clamp(r.LengthUtf16, 0, _text.Length - start);
            if (len > 0)
                b.Add(r with { StartUtf16 = start, LengthUtf16 = len });
        }
        return b.ToImmutable();
    }

    // Rebuild the layout, run any caret update that needs it, recompute geometry, publish the preview and
    // notify. Called under Gate so the single session DirectWrite factory is never used concurrently.
    private void Refresh(Action<IDWriteTextLayout>? caretFromLayout)
    {
        if (IsDisposed)
            return;
        var content = Snapshot();
        var layout = BuildLayout(content);
        try
        {
            caretFromLayout?.Invoke(layout);
            _lastGeometry = ComputeGeometry(layout);
            _lastPreviewRegion = PreviewRegion();
            PostLatestPreview(BuildCommand(content, _lastPreviewRegion));
        }
        finally
        {
            Release(layout);
        }
        NotifyGeometry(_lastGeometry);
    }

    private void NotifyGeometry(TextEditGeometry geom)
    {
        var handler = GeometryChanged;
        if (handler is null)
            return;
        // doc 00: engine events fire on engine threads. Marshal the notification onto the interactive lane.
        Doc.Runtime.Workers.Enqueue(EngineJob.FromAction(JobLane.Interactive, _ => handler(geom)));
    }

    // --- DirectWrite layout + caret math ---

    private IDWriteTextLayout BuildLayout(TextContent content) =>
        new TextLayoutBuilder(_factory.Value).Build(content, _ppi);

    private static void Release(IDWriteTextLayout layout) =>
        ((ComObject)(object)layout).FinalRelease();

    private int PrevClusterBoundaryLive(int caret)
    {
        var layout = BuildLayout(Snapshot());
        try
        {
            return PrevBoundary(ClusterBoundaries(layout), caret);
        }
        finally
        {
            Release(layout);
        }
    }

    private int NextClusterBoundaryLive(int caret)
    {
        var layout = BuildLayout(Snapshot());
        try
        {
            return NextBoundary(ClusterBoundaries(layout), caret);
        }
        finally
        {
            Release(layout);
        }
    }

    // Cumulative UTF-16 offsets of every grapheme-cluster boundary, [0 .. text.Length]. A caret only ever
    // lands on one of these, so a base+combining cluster is never split (NFR-16).
    private static unsafe int[] ClusterBoundaries(IDWriteTextLayout layout)
    {
        layout.GetClusterMetrics(null, 0, out uint count); // probe: sets count, returns insufficient-buffer
        if (count == 0)
            return [0];
        var metrics = new DWriteClusterMetrics[count];
        fixed (DWriteClusterMetrics* p = metrics)
            Marshal.ThrowExceptionForHR(layout.GetClusterMetrics(p, count, out count));
        var bounds = new int[count + 1];
        int pos = 0;
        for (int i = 0; i < count; i++)
        {
            bounds[i] = pos;
            pos += metrics[i].Length;
        }
        bounds[count] = pos;
        return bounds;
    }

    private static int NextBoundary(int[] bounds, int caret)
    {
        foreach (int b in bounds)
            if (b > caret)
                return b;
        return caret;
    }

    private static int PrevBoundary(int[] bounds, int caret)
    {
        for (int i = bounds.Length - 1; i >= 0; i--)
            if (bounds[i] < caret)
                return bounds[i];
        return caret;
    }

    private static int LineEdge(IDWriteTextLayout layout, int caret, bool toStart)
    {
        Marshal.ThrowExceptionForHR(
            layout.HitTestTextPosition((uint)caret, 0, out _, out float y, out var m)
        );
        float midY = y + m.Height * 0.5f;
        float px = toStart ? 0f : 1_000_000f;
        Marshal.ThrowExceptionForHR(
            layout.HitTestPoint(px, midY, out int trailing, out _, out var hit)
        );
        return (int)hit.TextPosition + (trailing != 0 ? (int)hit.Length : 0);
    }

    private static int VerticalMove(IDWriteTextLayout layout, int caret, int direction)
    {
        Marshal.ThrowExceptionForHR(
            layout.HitTestTextPosition((uint)caret, 0, out float x, out float y, out var m)
        );
        float targetY = direction < 0 ? y - m.Height * 0.5f : y + m.Height * 1.5f;
        Marshal.ThrowExceptionForHR(
            layout.HitTestPoint(x, targetY, out int trailing, out _, out var hit)
        );
        return (int)hit.TextPosition + (trailing != 0 ? (int)hit.Length : 0);
    }

    private int HitTestDoc(IDWriteTextLayout layout, PointD docPoint)
    {
        var local = _transform
            .Invert()
            .Transform(new PointD(docPoint.X - _contentAnchor.X, docPoint.Y - _contentAnchor.Y));
        Marshal.ThrowExceptionForHR(
            layout.HitTestPoint(
                (float)local.X,
                (float)local.Y,
                out int trailing,
                out _,
                out var hit
            )
        );
        return (int)hit.TextPosition + (trailing != 0 ? (int)hit.Length : 0);
    }

    private TextEditGeometry ComputeGeometry(IDWriteTextLayout layout)
    {
        Marshal.ThrowExceptionForHR(layout.GetMetrics(out var m));
        var layoutBounds = LayoutToDoc(new RectD(m.Left, m.Top, m.Width, m.Height));
        bool overflow =
            _kind == TextKind.Paragraph && _box.Height > 0 && m.Height > _box.Height + 0.5;

        Marshal.ThrowExceptionForHR(
            layout.HitTestTextPosition((uint)_caret, 0, out float cx, out float cy, out var cm)
        );
        var caretRect = LayoutToDoc(new RectD(cx, cy, 1.0, cm.Height));

        var (start, len) = SelectionRange();
        var selection = len > 0 ? SelectionRects(layout, start, len) : ImmutableArray<RectD>.Empty;
        return new TextEditGeometry(caretRect, selection, layoutBounds, overflow);
    }

    // Two-call DirectWrite idiom: probe with a null buffer for the visual-range count, then re-query into
    // a right-sized buffer.
    private unsafe ImmutableArray<RectD> SelectionRects(
        IDWriteTextLayout layout,
        int start,
        int len
    )
    {
        layout.HitTestTextRange((uint)start, (uint)len, 0f, 0f, null, 0, out uint actual);
        if (actual == 0)
            return ImmutableArray<RectD>.Empty;
        var buffer = new DWriteHitTestMetrics[actual];
        fixed (DWriteHitTestMetrics* p = buffer)
            Marshal.ThrowExceptionForHR(
                layout.HitTestTextRange((uint)start, (uint)len, 0f, 0f, p, actual, out actual)
            );
        var b = ImmutableArray.CreateBuilder<RectD>((int)actual);
        for (int i = 0; i < actual; i++)
        {
            var h = buffer[i];
            b.Add(LayoutToDoc(new RectD(h.Left, h.Top, h.Width, h.Height)));
        }
        return b.ToImmutable();
    }

    // Layout space (origin at the content's Draw origin) → document space: transform then translate by the
    // content anchor. Width/height carry through (v1 goldens use identity/translation only).
    private RectD LayoutToDoc(RectD r)
    {
        var p = _transform.Transform(new PointD(r.X, r.Y));
        return new RectD(p.X + _contentAnchor.X, p.Y + _contentAnchor.Y, r.Width, r.Height);
    }

    private static IDWriteFactory CreateFactory()
    {
        Marshal.ThrowExceptionForHR(
            DWrite.DWriteCreateFactory(
                DWrite.FactoryType.Shared,
                typeof(IDWriteFactory).GUID,
                out nint factoryPtr
            )
        );
        var factory = (IDWriteFactory)
            ComWrappers.GetOrCreateObjectForComInstance(
                factoryPtr,
                CreateObjectFlags.UniqueInstance
            );
        Marshal.Release(factoryPtr);
        return factory;
    }

    // One committed gesture folds into one undo entry: build the TextLayer and insert it in a single Apply.
    // An exactly-empty new layer is discarded (returns the input revision — the no-op guard keeps history
    // and refcounts intact); whitespace-only text still commits a layer.
    private sealed class NewTextLayerCommand(
        string name,
        TextContent content,
        RectI? previewDirty = null
    ) : DocumentCommand
    {
        public override string DisplayName => name;

        protected internal override DocumentRevision Apply(CommandContext ctx)
        {
            if (content.Text.Length == 0)
                return ctx.Revision;
            DocumentLimits.ValidateLayerCount(ctx.Revision.NodeCount + 1);
            var layer = new TextLayer(
                new LayerCommon(
                    ctx.NewLayerId(),
                    "Type",
                    true,
                    1f,
                    1f,
                    BlendMode.Normal,
                    LayerLocks.None,
                    false,
                    null,
                    LayerEffectStack.Empty,
                    ctx.NextContentVersion()
                ),
                content
            );
            if (ctx.IsPreview && previewDirty is { } region)
                ctx.MarkDirty(region);
            else
                ctx.MarkWholeCanvas();
            return ctx.With(
                root: TreeOps.Insert(ctx.Revision.Root, layer, LayerInsertion.AboveTop)
            );
        }
    }
}

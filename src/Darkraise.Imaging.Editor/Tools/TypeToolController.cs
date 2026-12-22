using System.ComponentModel;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Tools;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// What the type tool's overlay draws, in DIPs. A value rather than a draw call so the conversion
/// from the engine's document-space geometry can be asserted without a drawing context.
/// </summary>
/// <param name="Caret">The caret rectangle.</param>
/// <param name="Selection">The selection highlight, one rectangle per selected run.</param>
/// <param name="Box">The paragraph box's edges, or null for point text, which has no box.</param>
/// <param name="CaretVisible">Whether the caret is in the visible phase of its blink.</param>
/// <param name="BoxOverflow">Whether the text overflows its paragraph box.</param>
public readonly record struct TextChrome(
    RectD Caret,
    IReadOnlyList<RectD> Selection,
    RectD? Box,
    bool CaretVisible,
    bool BoxOverflow
);

/// <summary>
/// FR-TXT-01's type tool: click and type and words appear on the picture; drag a box and they wrap
/// inside it; Escape cancels and Ctrl+Enter commits.
///
/// <para>One session at a time, owned here. The engine allows a single interactive gesture per
/// document, and a text session pins a baseline revision for as long as it is open — so every path
/// that could leave one behind has to settle it, and each settles it differently: a tool switch
/// commits what has ink, a document switch discards whatever it has (spec §2.2).</para>
/// </summary>
public sealed class TypeToolController : IToolController, IDisposable
{
    private readonly ToolId _id;
    private readonly TextOptionsViewModel _options;

    /// <summary>The most text one paste puts into a text layer; another program can put any amount on the clipboard.</summary>
    public const int MaxPastedCharacters = 1_000_000;

    public const string PasteCut = "The pasted text was too long, so only the first million characters were kept.";

    private readonly Action<string>? _report;
    private readonly Action<string>? _reportFailure;

    public TypeToolController(
        ToolId id,
        TextOptionsViewModel options,
        Action<string>? report = null,
        Action<string>? reportFailure = null
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        _id = id;
        _options = options;
        _report = report;
        _reportFailure = reportFailure ?? report;
        // Subscribed for the controller's whole life, not per session: the strip is live whenever
        // this tool is selected, and a change made with nothing open writes the defaults the NEXT
        // session will open with (spec §2.4).
        // The options are the session's and outlive this controller; Dispose unsubscribes.
        _options.PropertyChanged += OnOptionChanged;
    }

    /// <summary>Stops following the session's text options.</summary>
    public void Dispose() => _options.PropertyChanged -= OnOptionChanged;

    /// <summary>
    /// How far the pointer must travel, in screen pixels, before a press counts as dragging a box
    /// rather than clicking a caret. Purely a hand-jitter allowance: without it every click made by a
    /// human hand would produce a two-pixel paragraph box that nothing can wrap inside. Measured in
    /// PHYSICAL pixels rather than document units so it means the same thing at every zoom — at 800%
    /// a document-unit threshold would fire on a quarter of a pixel of hand movement.
    /// </summary>
    private const double DragThresholdPx = 4.0;

    /// <summary>
    /// A caret narrower than this is invisible. The engine's caret rectangle is a real text-metrics
    /// width, which below 100% zoom rounds away to nothing at all.
    /// </summary>
    private const double MinCaretWidthPx = 1.0;

    private static readonly Color CaretInk = new(255, 255, 255);
    private static readonly Color BoxInk = new(160, 160, 160);

    /// <summary>The box edge when the text does not fit inside it — FR-TXT's overflow signal.</summary>
    private static readonly Color OverflowInk = new(220, 80, 80);

    /// <summary>
    /// Translucent on purpose: the composited text is already on the canvas underneath this
    /// overlay, so an opaque wash would hide the very words it is selecting.
    /// </summary>
    private static readonly Color SelectionInk = new(80, 140, 255, 90);

    private readonly CaretBlink _blink = new();

    /// <summary>True while the strip is being filled FROM a session, so the write-back stays quiet.</summary>
    private bool _loadingStyle;
    private ToolContext? _context;
    private ITextEditHandle? _session;
    private TextEditGeometry? _geometry;

    /// <summary>
    /// Where the pointer went down, in document and physical space, while it is still unknown whether
    /// this gesture is a click or a drag. Null whenever no press is in flight — including for a press
    /// that landed inside live text, which moves the caret and starts no gesture at all.
    /// </summary>
    private PointD? _pressDocument;
    private PointD? _pressPhysical;
    private bool _dragging;
    private PointD _dragCurrentDocument;

    /// <summary>
    /// The in-flight commit, so a caller — and a test — can await what is otherwise fire-and-forget.
    /// Mirrors <c>BrushToolController</c>'s own pending-commit handle.
    /// </summary>
    private Task? _pendingCommit;

    public ToolId Id => _id;

    public CursorType SystemCursor => CursorType.IBeam;

    public CustomCursor? Cursor => null;

    public ToolOptionsViewModel? Options => _options;

    public bool PaintsOverlay => _session is not null;

    /// <summary>
    /// True while a session is open, which is what keeps a bare-letter tool chord from firing over
    /// the words being typed — and from having its character swallowed on the way.
    /// </summary>
    public bool ConsumesTypedCharacters => _session is not null;

    /// <summary>The live session, or null. Exposed so the overlay and the tests can see one exists.</summary>
    public ITextEditHandle? LiveSession => _session;

    /// <summary>Raised when a text edit starts and when it ends, committed or cancelled.</summary>
    public event Action? SessionChanged;

    /// <summary>
    /// The most recent caret, selection and layout geometry the engine published, or null before the
    /// first layout pass. In DOCUMENT space, which is what the overlay needs.
    /// </summary>
    public TextEditGeometry? Geometry => _geometry;

    /// <summary>
    /// The box being dragged out, in document space, or null when no drag is in flight. Separate from
    /// <see cref="PaintOverlay"/> so the rule can be asserted without a drawing context, the way
    /// <c>CloneToolController.SourceMarkerFor</c> is.
    /// </summary>
    public RectD? PendingBox => _dragging && _pressDocument is { } from ? Normalise(from, _dragCurrentDocument) : null;

    /// <summary>
    /// Only while a session is live. The canvas repaints at the scheduler's cadence for as long as a
    /// tool asks for ticks, so a tool that never gave them back would keep a document with nothing
    /// animating repainting forever.
    /// </summary>
    public bool WantsFrameTicks => _session is not null;

    public void OnFrameTick(float deltaMs)
    {
        if (_session is null)
            return;
        bool before = _blink.Visible;
        _blink.OnTick(deltaMs);
        if (_blink.Visible != before)
            _context?.Invalidate?.Invoke();
    }

    public void Activate(ToolContext context) => _context = context;

    /// <summary>
    /// A tool switch. Commits a session that has ink and cancels an empty one — committing empty would
    /// leave a row in the layers panel that composites as nothing, a layer nobody asked for and nobody
    /// can see. The line is the engine's own <c>HasInk</c>, the same predicate the compositor gates a
    /// text layer's rasterization on, rather than a second rule invented here.
    /// </summary>
    public void Deactivate()
    {
        _ = Settle(commitIfInked: true);
        _context = null;
    }

    /// <summary>
    /// A document switch, or the window closing. Discards the session whatever it holds: it is pinned
    /// to one revision of one document, and committing it into whichever document is in front now
    /// would put the text somewhere nobody typed it.
    /// </summary>
    public void AbandonGesture()
    {
        _ = Settle(commitIfInked: false);
        _context = null;
    }

    public void PointerDown(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left)
            return;

        bool extend = (e.Modifiers & KeyModifiers.Shift) != 0;

        if (e.ClickCount >= 2)
        {
            HandleDoubleClick(e.Document);
            return;
        }

        // A press inside live text places the caret and starts no gesture — no press is recorded, so
        // the matching release has nothing to act on.
        if (_session is { } live && HitsLiveText(e.Document))
        {
            live.SetCaretFromPoint(e.Document, extend);
            return;
        }

        _pressDocument = e.Document;
        _pressPhysical = e.Physical;
        _dragCurrentDocument = e.Document;
        _dragging = false;
    }

    public void PointerMove(in CanvasPointerEvent e)
    {
        if (_pressDocument is null || _pressPhysical is not { } from)
            return;

        _dragCurrentDocument = e.Document;
        if (!_dragging && Distance(from, e.Physical) >= DragThresholdPx)
            _dragging = true;
        if (_dragging)
            _context?.Invalidate?.Invoke();
    }

    public void PointerUp(in CanvasPointerEvent e)
    {
        if (_pressDocument is not { } from)
            return;
        _dragCurrentDocument = e.Document;
        bool dragged = _dragging;
        _pressDocument = null;
        _pressPhysical = null;
        _dragging = false;

        // Clicking away from the text commits it rather than discarding it, then opens a new session
        // where the click landed. Photoshop's behaviour, and the only one that does not silently throw
        // away what was typed.
        _ = Settle(commitIfInked: true);

        if (_context?.GetText?.Invoke() is not { } text)
            return;

        ITextEditHandle opened;
        try
        {
            opened = dragged
                ? text.BeginParagraphText(Normalise(from, e.Document), _options.ToStyle())
                : text.BeginPointText(from, _options.ToStyle());
        }
        // An engine with no text backend refuses every new text layer; say so instead of crashing the tool.
        catch (TextBackendUnavailableException ex)
        {
            _report?.Invoke(ex.Message);
            return;
        }
        Adopt(opened, newLayer: true);
    }

    /// <summary>
    /// The press opens no text: a caret would be waiting for typing that now goes elsewhere. The box being drawn
    /// leaves the screen; text already being edited stays as it is.
    /// </summary>
    public void PointerInterrupted(in CanvasPointerEvent e)
    {
        _pressDocument = null;
        _pressPhysical = null;
        _dragging = false;
        _context?.Invalidate?.Invoke();
    }

    public string HintFor(KeyModifiers modifiers) => ToolHints.For(Id, modifiers);

    public bool HandleKey(in KeyChord chord)
    {
        if (_session is not { } session)
            return false;

        switch (chord.KeyCode)
        {
            case VirtualKey.Escape:
                _ = Settle(commitIfInked: false);
                return true;
            case VirtualKey.Return when chord.Ctrl:
                _ = Settle(commitIfInked: true);
                return true;
            // A plain Enter is a line break. Ctrl+Enter is FR-TXT-01's commit gesture precisely so this
            // one can stay what a person typing a paragraph expects it to be. It arrives here rather
            // than through HandleChar because CanvasControl drops control characters, and 0x0D is one.
            case VirtualKey.Return:
                session.InsertText("\n");
                return true;
            case VirtualKey.Back:
                session.DeleteBackward();
                return true;
            case VirtualKey.Delete:
                session.DeleteForward();
                return true;
        }

        if (CaretMoveFor(chord) is not { } move)
            return false;
        session.MoveCaret(move, (chord.Shift));
        return true;
    }

    public void HandleChar(char c)
    {
        if (_session is not { } session)
            return;
        session.InsertText(c.ToString());
        _blink.Restart();
    }

    /// <summary>
    /// Everything the overlay draws, in DIPs — the unit <see cref="IDrawingContext"/> works in — or
    /// null when there is nothing to draw. Kept separate from <see cref="PaintOverlay"/> so the
    /// conversion can be asserted without a drawing context, the way
    /// <c>BrushToolController.OutlineFor</c> is.
    ///
    /// <para>The engine publishes caret and selection rectangles in DOCUMENT space, and
    /// <see cref="CanvasViewState.DocumentToScreen"/> answers in PHYSICAL device pixels — so the
    /// division by <paramref name="dpiScale"/> is what stands between a caret drawn where the person
    /// clicked and one drawn half again too far out on a 150% display.</para>
    /// </summary>
    public TextChrome? ChromeFor(CanvasViewState view, double dpiScale)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (_session is null || _geometry is not { } g)
            return null;

        IReadOnlyList<RectD> selection = g.SelectionRectsDoc.IsDefaultOrEmpty
            ? []
            : [.. g.SelectionRectsDoc.Select(r => ToDips(r, view, dpiScale))];

        return new TextChrome(
            ToDips(g.CaretRectDoc, view, dpiScale),
            selection,
            _session.Kind == TextKind.Paragraph ? ToDips(g.LayoutBoundsDoc, view, dpiScale) : null,
            _blink.Visible,
            g.BoxOverflow
        );
    }

    public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale)
    {
        ArgumentNullException.ThrowIfNull(dc);
        ArgumentNullException.ThrowIfNull(view);

        // The box being dragged out, before any session exists to publish geometry for it. Without
        // this a person dragging a text box sees nothing at all until they let go.
        if (PendingBox is { } pending)
            Stroke(dc, ToDips(pending, view, dpiScale), BoxInk);

        if (ChromeFor(view, dpiScale) is not { } chrome)
            return;

        foreach (var rect in chrome.Selection)
            dc.FillRectangle((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height, SelectionInk);

        if (chrome.Box is { } box)
            Stroke(dc, box, chrome.BoxOverflow ? OverflowInk : BoxInk);

        if (chrome.CaretVisible)
            dc.FillRectangle(
                (float)chrome.Caret.X,
                (float)chrome.Caret.Y,
                (float)Math.Max(chrome.Caret.Width, MinCaretWidthPx),
                (float)chrome.Caret.Height,
                CaretInk
            );
    }

    private static void Stroke(IDrawingContext dc, RectD r, Color ink) =>
        dc.DrawRectangle((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height, ink, 1f);

    private static RectD ToDips(RectD documentRect, CanvasViewState view, double dpiScale)
    {
        var topLeft = view.DocumentToScreen(new PointD(documentRect.X, documentRect.Y));
        double scale = view.Scale / dpiScale;
        return new RectD(topLeft.X / dpiScale, topLeft.Y / dpiScale, documentRect.Width * scale, documentRect.Height * scale);
    }

    /// <summary>Awaits the commit a settle started, if any. The tests' handle on a fire-and-forget path.</summary>
    internal Task SettleForTest() => _pendingCommit ?? Task.CompletedTask;

    /// <summary>
    /// FR-TXT-01's re-entry gesture. Inside the text being edited it selects a word, which is what the
    /// gesture means in every text field on this desktop; anywhere else it opens whatever text layer is
    /// under the point.
    ///
    /// <para>The single click that precedes it has already run — the framework raises the double-click
    /// pass IN ADDITION to the press — so on empty canvas a point-text session was opened a moment ago
    /// and is settled here. It is always empty, so it always cancels and leaves no history entry
    /// behind.</para>
    ///
    /// <para>The press bookkeeping is cleared either way, so the release that follows this is inert
    /// rather than opening a second session on top of whatever this just did.</para>
    /// </summary>
    private void HandleDoubleClick(PointD at)
    {
        _pressDocument = null;
        _pressPhysical = null;
        _dragging = false;

        if (_session is { } live && HitsLiveText(at))
        {
            // Word select, out of the two caret moves the engine already offers. The first collapses to
            // the word's start, the second extends across it.
            live.SetCaretFromPoint(at, extend: false);
            live.MoveCaret(CaretMove.WordBack, extend: false);
            live.MoveCaret(CaretMove.Word, extend: true);
            return;
        }

        _ = Settle(commitIfInked: true);

        if (_context?.GetText?.Invoke() is not { } text)
            return;
        // The topmost layer whose ink covers the point, which LayerHitTest already answers for text
        // layers by their document-space ink bounds. Reused rather than re-derived: the Move tool's
        // auto-select asks the same question of the same seam.
        if (_context.GetTransform?.Invoke()?.HitTestTopmost(at) is not { } layer)
            return;

        var start = text.BeginExistingLayer(layer, at);
        if (start.RefusalReason is { } refusal)
        {
            // Double-clicking a photograph with the Type tool is a routine thing to do. It says so and
            // starts nothing, rather than opening a new text layer the person did not ask for.
            _report?.Invoke(refusal);
            return;
        }
        Adopt(start.Handle!, newLayer: false);
    }

    private void Adopt(ITextEditHandle handle, bool newLayer)
    {
        _session = handle;
        _sessionAddsLayer = newLayer;
        _geometry = null;
        _blink.SelectionLive = false;
        _blink.Restart();

        // The strip shows the session's own styling from here on. For a session this tool just
        // opened that is a no-op — it was opened FROM the strip — but a re-entered layer carries
        // styling the strip never chose, and leaving the stale values up would overwrite the real
        // size and colour the moment anything was adjusted.
        _loadingStyle = true;
        try
        {
            _options.LoadFrom(handle.Style);
        }
        finally
        {
            _loadingStyle = false;
        }

        handle.GeometryChanged += OnGeometryChanged;
        SessionChanged?.Invoke();
    }

    /// <summary>Whether the live session was begun on empty canvas, making a new text layer.</summary>
    private bool _sessionAddsLayer;

    /// <summary>
    /// Ctrl+Enter's commit, on request: commits what has ink and cancels an empty session, and completes with
    /// whether the document took it. False when the engine refused the commit, whose reason has been reported.
    /// True at once when nothing is live.
    /// </summary>
    public Task<bool> CommitLiveAsync() => Settle(commitIfInked: true);

    /// <summary>
    /// Select All, Cut, Copy and Paste on the text being typed (D136), which the workspace hands here instead of
    /// running them on the picture. Does nothing with no live session.
    /// </summary>
    public async Task RunTextCommandAsync(CommandId id, ClipboardService clipboard, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(clipboard);
        if (_session is not { } session)
            return;
        switch (id)
        {
            case CommandId.SelectAll:
                session.SelectAll();
                break;
            case CommandId.Copy:
                if (
                    session.SelectedText is { Length: > 0 } copied
                    && !await clipboard.CopyTextAsync(copied, ct).ConfigureAwait(true)
                )
                    _report?.Invoke(ClipboardCommandRegistrar.ClipboardBusy);
                break;
            case CommandId.Cut:
                if (session.SelectedText is not { Length: > 0 } cut)
                    break;
                if (!await clipboard.CopyTextAsync(cut, ct).ConfigureAwait(true))
                {
                    _report?.Invoke(ClipboardCommandRegistrar.ClipboardBusy);
                    break;
                }
                // The copy awaited; a session settled in that time has nothing left to cut from.
                if (ReferenceEquals(_session, session))
                    session.DeleteBackward();
                break;
            case CommandId.Paste:
                if (
                    await clipboard.TryReadTextAsync(ct).ConfigureAwait(true) is { Length: > 0 } pasted
                    && ReferenceEquals(_session, session)
                )
                {
                    if (pasted.Length > MaxPastedCharacters)
                    {
                        pasted = pasted[..MaxPastedCharacters];
                        _report?.Invoke(PasteCut);
                    }
                    session.InsertText(pasted.ReplaceLineEndings("\n"));
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(id),
                    id,
                    "Only Select All, Cut, Copy and Paste act on the text being typed."
                );
        }
        _blink.Restart();
        _context?.Invalidate?.Invoke();
    }

    /// <summary>
    /// Ends the live session, if there is one, and leaves nothing subscribed. <c>commitIfInked</c> is the whole
    /// difference between the two settle paths: false always cancels, true commits what would be visible and
    /// cancels what would not.
    /// </summary>
    private Task<bool> Settle(bool commitIfInked)
    {
        if (_session is not { } session)
            return Task.FromResult(true);
        _session = null;
        _geometry = null;
        session.GeometryChanged -= OnGeometryChanged;
        SessionChanged?.Invoke();

        if (commitIfInked && session.HasInk)
        {
            Action? forget = null;
            // A new text layer is selected once it arrives (v0.32, B7); an edit of an existing one
            // leaves the selection where it was.
            if (_sessionAddsLayer)
            {
                _context?.SelectNextAddedLayers?.Invoke();
                forget = _context?.ForgetNextAddedLayers;
            }
            var commit = CommitAsync(session, forget);
            _pendingCommit = commit;
            return commit;
        }
        session.Cancel();
        session.Dispose();
        return Task.FromResult(true);
    }

    private async Task<bool> CommitAsync(ITextEditHandle session, Action? forget)
    {
        try
        {
            var result = await session.CommitAsync().ConfigureAwait(true);
            if (result.Failure is not { } failure)
                return true;
            forget?.Invoke();
            _reportFailure?.Invoke(failure.Message);
            return false;
        }
        catch (Exception ex)
        {
            forget?.Invoke();
            _reportFailure?.Invoke(ex.Message);
            return false;
        }
        finally
        {
            session.Dispose();
        }
    }

    /// <summary>
    /// A strip control moved. With a session open the change is written THROUGH it, so the canvas shows
    /// it immediately and a cancel reverts it along with everything else — the session's pinned baseline
    /// gives that for free (spec §2.4). With nothing open there is nothing to write to, and the
    /// view-model is already the value the next session will open with.
    ///
    /// <para>Selection first: with text selected the change belongs to those runs, which is what
    /// restyling one word in a paragraph means. With no selection it is the layer's own style.</para>
    /// </summary>
    private void OnOptionChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Reading the session INTO the strip must not turn round and write the strip back into the
        // session: the values are the same, so it would be a redundant style operation on every
        // re-entry rather than a wrong one, but a style op is not free and this is not a loop worth
        // leaving in.
        if (_loadingStyle || _session is not { } session)
            return;

        if (HasLiveSelection)
            session.SetSelectionRunStyle(RunOverrides());
        else
            session.SetLayerStyle(_options.ToStyle());

        _blink.Restart();
        _context?.Invalidate?.Invoke();
    }

    private bool HasLiveSelection => _geometry is { } g && !g.SelectionRectsDoc.IsDefaultOrEmpty;

    /// <summary>
    /// The strip's current values as per-run overrides. Every field the override record carries is set,
    /// because the strip shows one style at a time and a null would mean "leave whatever this run had" —
    /// which is not what moving a control means. BaselineShiftPt is the exception: no control offers it,
    /// so it stays null rather than being invented here.
    /// </summary>
    private RunStyleOverrides RunOverrides() =>
        new(
            _options.FontFamily,
            new FontWeight(_options.Weight),
            _options.Style,
            _options.SizePt,
            _options.Color,
            _options.TrackingPerMille,
            BaselineShiftPt: null
        );

    private void OnGeometryChanged(TextEditGeometry geometry)
    {
        _geometry = geometry;
        _blink.SelectionLive = !geometry.SelectionRectsDoc.IsDefaultOrEmpty;
        _context?.Invalidate?.Invoke();
    }

    /// <summary>
    /// Whether a document point lands on the text being edited. Uses the layout's own bounds, which the
    /// engine publishes in document space — before the first layout pass there are none, and a click
    /// then correctly reads as "outside", because there is nothing on screen to be inside of.
    /// </summary>
    private bool HitsLiveText(PointD point) =>
        _geometry is { } g
        && point.X >= g.LayoutBoundsDoc.X
        && point.Y >= g.LayoutBoundsDoc.Y
        && point.X <= g.LayoutBoundsDoc.X + g.LayoutBoundsDoc.Width
        && point.Y <= g.LayoutBoundsDoc.Y + g.LayoutBoundsDoc.Height;

    private static CaretMove? CaretMoveFor(in KeyChord chord) =>
        chord.KeyCode switch
        {
            VirtualKey.Left => chord.Ctrl ? CaretMove.WordBack : CaretMove.CharBack,
            VirtualKey.Right => chord.Ctrl ? CaretMove.Word : CaretMove.Char,
            VirtualKey.Up => CaretMove.Up,
            VirtualKey.Down => CaretMove.Down,
            VirtualKey.Home => chord.Ctrl ? CaretMove.DocStart : CaretMove.LineStart,
            VirtualKey.End => chord.Ctrl ? CaretMove.DocEnd : CaretMove.LineEnd,
            _ => null,
        };

    private static RectD Normalise(PointD a, PointD b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    private static double Distance(PointD a, PointD b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    private static class VirtualKey
    {
        public const int Back = 0x08;
        public const int Return = 0x0D;
        public const int Escape = 0x1B;
        public const int End = 0x23;
        public const int Home = 0x24;
        public const int Left = 0x25;
        public const int Up = 0x26;
        public const int Right = 0x27;
        public const int Down = 0x28;
        public const int Delete = 0x2E;
    }
}

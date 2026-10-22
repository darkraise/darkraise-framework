using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Tools;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// Rectangular, rounded-rectangle and elliptical marquee (FR-SEL-02). One class constructed three times, for the reason
/// <see cref="BrushToolController"/>'s own comment gives for serving brush and eraser from one type: the
/// gesture is identical and only the rasterized shape differs, so two classes would be two copies of one
/// drag. <paramref name="rounded"/> makes it the rounded-rectangle variant, whose strip is the radius.
/// </summary>
public sealed class MarqueeToolController(
    ToolId id,
    bool ellipse,
    SelectionModeState modes,
    Action<string>? report = null,
    RoundedMarqueeOptionsViewModel? rounded = null
) : IToolController
{
    private ToolContext? _context;
    private PointD? _anchor;
    private PointD _current;
    private KeyModifiers _modifiers;

    /// <summary>Smaller than this in either axis and the drag is treated as a mis-click, in DOCUMENT units.</summary>
    private const double MinExtentDoc = 0.5;

    public ToolId Id => id;
    public CustomCursor? Cursor => null;
    public CursorType SystemCursor => CursorType.Cross;

    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) =>
        ToolCursors.ForSelection(
            ToolCursors.Cross,
            _anchor is not null ? modes.Latched : SelectionModeState.Resolve(modes.Mode, modifiers)
        );

    public ToolOptionsViewModel? Options => rounded;

    /// <summary>
    /// The most recent commit, exposed so a test can await it. The gesture itself is fire-and-forget for
    /// the reason <see cref="BrushToolController"/> gives: the selection command is the engine's own
    /// async write, and blocking the UI thread on it would stall the frame that shows the ants.
    /// </summary>
    public Task LastOperation { get; private set; } = Task.CompletedTask;

    public bool PaintsOverlay => _anchor is not null;

    public CanvasReadout? Readout => _anchor is { } anchor ? ReadoutFor(RectFor(anchor, _current, _modifiers), _context) : null;

    private static CanvasReadout ReadoutFor(RectD rect, ToolContext? context) =>
        CanvasReadout.ForSize(rect.Width, rect.Height, LengthUnits.Of(context));

    public void Activate(ToolContext context) => _context = context;

    public void Deactivate()
    {
        _anchor = null;
        // A tool switch changes nothing on screen by itself (ShellWindowBuilder only refreshes the
        // cursor on ToolManager.ActiveChanged) — without this, a live rubber band abandoned by
        // switching tools mid-drag would stay drawn under whichever tool becomes active next.
        _context?.Invalidate?.Invoke();
        _context = null;
    }

    public void PointerDown(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left || _context is null)
            return;
        _anchor = e.Document;
        _current = e.Document;
        _modifiers = e.Modifiers;
        modes.Latch(e.Modifiers);
    }

    public void PointerMove(in CanvasPointerEvent e)
    {
        if (_anchor is null)
            return;
        _current = e.Document;
        _modifiers = e.Modifiers;
    }

    public void PointerUp(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left || _anchor is not { } anchor || _context is null)
            return;

        _anchor = null;
        // Placed here, ahead of every return below, because each one clears PaintsOverlay the same
        // way Escape does: a mis-click leaves no selection command to invalidate on its behalf, and
        // neither does a missing selection port. The eventual, successful commit below invalidates
        // again once its own frame lands — redundant there, but never wrong.
        _context.Invalidate?.Invoke();
        var rect = RectFor(anchor, e.Document, e.Modifiers);
        if (rect.Width < MinExtentDoc || rect.Height < MinExtentDoc)
            return; // a mis-click, not an edit — leave whatever selection exists alone

        if (_context.GetSelection?.Invoke() is not { } selection)
        {
            report?.Invoke("Open a picture to select in.");
            return;
        }

        var shape =
            ellipse ? SelectionShapeSpec.Ellipse(rect)
            : rounded is not null ? SelectionShapeSpec.RoundedRectangle(rect, rounded.Radius)
            : SelectionShapeSpec.Rectangle(rect);
        LastOperation = ApplyAsync(selection, shape, modes.Latched);
    }

    public string HintFor(KeyModifiers modifiers) => ToolHints.Selection("Drag", modes.Mode, modifiers);

    public bool HandleKey(in KeyChord chord)
    {
        // Escape abandons an in-progress marquee and commits nothing. Only claimed while a drag is live:
        // swallowing it otherwise would keep it from reaching a live free transform or a dialog.
        if (chord is { KeyCode: 0x1B, Ctrl: false, Shift: false, Alt: false } && _anchor is not null)
        {
            _anchor = null;
            // A key press, not a pointer move — and PaintsOverlay is a live-state predicate that
            // this very assignment just flipped to false, closing the pointer-move gate
            // CanvasControl otherwise invalidates the overlay through. Without this, no later move
            // would ever repaint the abandoned rubber band away either.
            _context?.Invalidate?.Invoke();
            return true;
        }
        return false;
    }

    /// <summary>
    /// The rubber band in DIPs — the unit <see cref="IDrawingContext"/> draws in — or null when no drag
    /// is live. Kept separate from <see cref="PaintOverlay"/> so the scaling can be asserted without a
    /// drawing context, exactly as <see cref="BrushToolController.OutlineFor"/> is.
    ///
    /// <para>
    /// <see cref="CanvasViewState.DocumentToScreen"/> returns PHYSICAL device pixels, so both corners are
    /// divided by <paramref name="dpiScale"/> here. v0.5 shipped the brush outline without that divide:
    /// correct at 100% display scaling and 25–50% wrong at 125% and 150%.
    /// </para>
    /// </summary>
    public RectD? BandFor(CanvasViewState view, double dpiScale)
    {
        if (_anchor is not { } anchor)
            return null;
        double scale = dpiScale > 0 ? dpiScale : 1.0;
        var rect = RectFor(anchor, _current, _modifiers);
        var topLeft = view.DocumentToScreen(new PointD(rect.X, rect.Y));
        var bottomRight = view.DocumentToScreen(new PointD(rect.X + rect.Width, rect.Y + rect.Height));
        return new RectD(
            topLeft.X / scale,
            topLeft.Y / scale,
            (bottomRight.X - topLeft.X) / scale,
            (bottomRight.Y - topLeft.Y) / scale
        );
    }

    public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale)
    {
        if (BandFor(view, dpiScale) is not { } band)
            return;

        // The same two-pass black-under-white the committed ants use, so an in-progress marquee reads as
        // the same kind of thing as the boundary it is about to become, on light and dark pictures alike.
        float x = (float)band.X,
            y = (float)band.Y,
            w = (float)band.Width,
            h = (float)band.Height;
        var dark = DashStyle.Dash(AntsModel.DashLength, AntsModel.GapLength);
        var light = DashStyle.Dash(AntsModel.DashLength, AntsModel.GapLength, AntsModel.DashLength);
        if (ellipse)
        {
            dc.DrawEllipse(x, y, w, h, new Color(0, 0, 0), 1f);
            dc.DrawEllipse(x, y, w, h, new Color(255, 255, 255), 1f);
            return;
        }
        if (rounded is not null)
        {
            // The radius is in document pixels, so it scales with the band; the engine caps it the same way.
            double scale = dpiScale > 0 ? dpiScale : 1.0;
            float radius = (float)Math.Min(rounded.Radius * view.Scale / scale, Math.Min(band.Width, band.Height) / 2);
            dc.DrawRoundedRect(x, y, w, h, radius, new Color(0, 0, 0), 1f);
            dc.DrawRoundedRect(x, y, w, h, radius, new Color(255, 255, 255), 1f);
            return;
        }
        dc.DrawRectangle(x, y, w, h, new Color(0, 0, 0), 1f, dark);
        dc.DrawRectangle(x, y, w, h, new Color(255, 255, 255), 1f, light);
    }

    /// <summary>
    /// FR-SEL-02's modifier geometry, pure so every case is assertable without a drawing context.
    /// Shift constrains to a square (the larger extent wins, so the square always contains the pointer's
    /// own axis of travel); Alt makes <paramref name="anchor"/> the CENTRE rather than a corner; both
    /// combine.
    /// </summary>
    public static RectD RectFor(PointD anchor, PointD current, KeyModifiers modifiers)
    {
        double dx = current.X - anchor.X;
        double dy = current.Y - anchor.Y;

        if ((modifiers & KeyModifiers.Shift) != 0)
        {
            double extent = Math.Max(Math.Abs(dx), Math.Abs(dy));
            dx = extent * (dx < 0 ? -1 : 1);
            dy = extent * (dy < 0 ? -1 : 1);
        }

        if ((modifiers & KeyModifiers.Alt) != 0)
            return new RectD(anchor.X - Math.Abs(dx), anchor.Y - Math.Abs(dy), Math.Abs(dx) * 2, Math.Abs(dy) * 2);

        return new RectD(Math.Min(anchor.X, anchor.X + dx), Math.Min(anchor.Y, anchor.Y + dy), Math.Abs(dx), Math.Abs(dy));
    }

    private async Task ApplyAsync(
        IDocumentSelectionPort selection,
        SelectionShapeSpec shape,
        Darkraise.Imaging.Selections.SelectionCombineMode mode
    )
    {
        try
        {
            if ((await selection.SetShapeAsync(shape, mode)).RefusalReason is { } reason)
                report?.Invoke(reason);
        }
        catch (Exception ex)
        {
            // A faulted command otherwise surfaces only at TaskScheduler.UnobservedTaskException on a
            // later GC — logged, never shown — leaving the canvas with no ants and no explanation.
            report?.Invoke(ex.Message);
        }
    }
}

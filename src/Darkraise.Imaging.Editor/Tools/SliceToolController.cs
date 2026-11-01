using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// The Slice tool: drag on empty canvas to draw a slice, click to select (Shift adds, Ctrl toggles), drag a
/// selected slice to move the selection, drag a handle of the one selected slice to resize it, and nudge the
/// selection with the arrows. Selecting writes no history; each draw, move, resize or nudge is one entry. On a
/// read-only document only the selecting clicks run.
/// </summary>
public sealed class SliceToolController(ToolId id, Action<string>? report = null) : IToolController
{
    private const int VkEscape = 0x1B;
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int NudgeShiftStep = 10;

    private ToolContext? _context;
    private GestureMode _mode = GestureMode.None;
    private PointD _anchor;
    private PointD _anchorPhysical;
    private PointD _current;
    private bool _dragged;
    private TransformHandleId _handle = TransformHandleId.None;

    // The bounds each moved or resized slice had at the press; the ghost and the commit both start from these.
    private ImmutableArray<Slice> _grabbed = [];

    // A plain press on one slice of a larger selection: if it moves nothing, the release selects only that slice.
    private SliceId? _selectOnlyOnClick;

    public ToolId Id { get; } = id;
    public CustomCursor? Cursor => null;
    public CursorType SystemCursor => ReadOnly ? CursorType.Arrow : CursorType.Cross;

    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) =>
        ReadOnly ? null : ToolCursors.Cross;

    public ToolOptionsViewModel? Options => null;

    /// <inheritdoc cref="MarqueeToolController.LastOperation"/>
    public Task LastOperation { get; private set; } = Task.CompletedTask;

    public bool PaintsOverlay => _mode != GestureMode.None;

    /// <summary>Selecting reads a read-only document without changing it; every editing gesture checks <see cref="ReadOnly"/>.</summary>
    public bool WorksOnReadOnlyDocument => true;

    public string HintFor(KeyModifiers modifiers) => ReadOnly ? ToolHints.SliceReadOnly : ToolHints.For(Id, modifiers);

    private bool ReadOnly => _context?.GetReadOnlyReason?.Invoke() is not null;

    public void Activate(ToolContext context) => _context = context;

    public void Deactivate()
    {
        Abandon();
        _context?.Invalidate?.Invoke();
        _context = null;
    }

    public void PointerDown(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left || _context is null)
            return;
        Abandon();

        var slices = Slices();
        var selection = Selection();
        bool ctrl = (e.Modifiers & KeyModifiers.Ctrl) != 0;
        bool shift = (e.Modifiers & KeyModifiers.Shift) != 0;

        if (ReadOnly)
        {
            if (SliceDrag.SliceAt(slices, e.Document) is { } target)
                SetSelection(
                    ctrl ? (selection.Contains(target.Id) ? selection.Remove(target.Id) : selection.Add(target.Id))
                    : shift ? selection.Add(target.Id)
                    : [target.Id]
                );
            else if (!ctrl && !shift)
                SetSelection([]);
            return;
        }

        if (selection.Count == 1 && slices.FirstOrDefault(s => s.Id == selection.First()) is { } only)
        {
            var handle = SliceDrag.HitHandle(only.Bounds, e.Document, SliceDrag.GrabRadiusScreenPx / ViewScale());
            if (handle != TransformHandleId.None)
            {
                Begin(GestureMode.Resize, e);
                _handle = handle;
                _grabbed = [only];
                return;
            }
        }

        if (SliceDrag.SliceAt(slices, e.Document) is { } hit)
        {
            if (ctrl)
            {
                SetSelection(selection.Contains(hit.Id) ? selection.Remove(hit.Id) : selection.Add(hit.Id));
                return;
            }
            if (shift)
            {
                SetSelection(selection.Add(hit.Id));
                return;
            }

            if (!selection.Contains(hit.Id))
            {
                selection = [hit.Id];
                SetSelection(selection);
            }
            else if (selection.Count > 1)
                _selectOnlyOnClick = hit.Id;

            Begin(GestureMode.Move, e);
            _grabbed = [.. slices.Where(s => selection.Contains(s.Id))];
            return;
        }

        if (ctrl || shift)
            return;
        SetSelection([]);
        Begin(GestureMode.Draw, e);
    }

    public void PointerMove(in CanvasPointerEvent e)
    {
        if (_mode == GestureMode.None)
            return;
        _current = e.Document;
        if (
            !_dragged
            && (
                Math.Abs(e.Physical.X - _anchorPhysical.X) >= SliceDrag.MinDragScreenPx
                || Math.Abs(e.Physical.Y - _anchorPhysical.Y) >= SliceDrag.MinDragScreenPx
            )
        )
            _dragged = true;
    }

    public void PointerUp(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left || _mode == GestureMode.None)
            return;
        PointerMove(e);
        var mode = _mode;
        bool dragged = _dragged;
        var selectOnly = _selectOnlyOnClick;
        var produced = dragged ? Produced() : [];
        Abandon();
        _context?.Invalidate?.Invoke();

        if (!dragged)
        {
            if (mode == GestureMode.Move && selectOnly is { } only)
                SetSelection([only]);
            return;
        }

        if (mode == GestureMode.Draw)
        {
            if (produced is [var drawn])
                Add(drawn);
            return;
        }

        Commit(produced);
    }

    public bool HandleKey(in KeyChord chord)
    {
        if (chord is { KeyCode: VkEscape, Ctrl: false, Shift: false, Alt: false })
        {
            if (_mode == GestureMode.None)
                return false;
            Abandon();
            _context?.Invalidate?.Invoke();
            return true;
        }

        if (chord.Ctrl || chord.Alt || ReadOnly)
            return false;
        int step = chord.Shift ? NudgeShiftStep : 1;
        (int dx, int dy) = chord.KeyCode switch
        {
            VkLeft => (-step, 0),
            VkUp => (0, -step),
            VkRight => (step, 0),
            VkDown => (0, step),
            _ => (0, 0),
        };
        if (dx == 0 && dy == 0)
            return false;

        var selection = Selection();
        ImmutableArray<Slice> moved =
        [
            .. Slices().Where(s => selection.Contains(s.Id)).Select(s => s with { Bounds = SliceDrag.Move(s.Bounds, dx, dy) }),
        ];
        if (moved.IsEmpty || _context?.GetEdit?.Invoke() is null)
            return false;
        Commit(moved);
        return true;
    }

    public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale)
    {
        var tokens = ThemeManager.Current;
        float t = SliceOverlay.StrokeThickness(dpiScale);

        if (_dragged)
        {
            var dash = DashStyle.Dash(AntsModel.DashLength, AntsModel.GapLength);
            foreach (var slice in Produced())
            {
                var (x, y, w, h) = SliceOverlay.StrokeRect(slice.Bounds, view, dpiScale);
                dc.DrawRectangle(x, y, w, h, tokens.Primary.Base, t, dash);
            }
            return;
        }

        // Handles promise a resize, which a read-only document refuses.
        var selection = Selection();
        if (ReadOnly || selection.Count != 1 || Slices().FirstOrDefault(s => s.Id == selection.First()) is not { } selected)
            return;

        double dpi = dpiScale > 0 ? dpiScale : 1.0;
        float size = EditorMetrics.SliceHandle;
        var b = selected.Bounds;
        foreach (var point in TransformHandles.Positions(new RectD(b.X, b.Y, b.Width, b.Height)).Values)
        {
            var device = view.DocumentToScreen(point);
            float cx = (float)(Math.Round(device.X, MidpointRounding.AwayFromZero) / dpi);
            float cy = (float)(Math.Round(device.Y, MidpointRounding.AwayFromZero) / dpi);
            float x = cx - (size / 2),
                y = cy - (size / 2);
            dc.FillRectangle(x, y, size, size, tokens.SurfaceBase);
            dc.DrawRectangle(x + (t / 2), y + (t / 2), size - t, size - t, tokens.Primary.Base, t);
        }
    }

    private void Begin(GestureMode mode, in CanvasPointerEvent e)
    {
        _mode = mode;
        _anchor = e.Document;
        _anchorPhysical = e.Physical;
        _current = e.Document;
        _dragged = false;
    }

    private void Abandon()
    {
        _mode = GestureMode.None;
        _dragged = false;
        _handle = TransformHandleId.None;
        _grabbed = [];
        _selectOnlyOnClick = null;
    }

    /// <summary>The slices the live gesture would leave, with their new bounds: the drawn one, or the moved or resized ones.</summary>
    private ImmutableArray<Slice> Produced()
    {
        switch (_mode)
        {
            case GestureMode.Draw:
                if (_context?.GetCanvasSize?.Invoke() is not { } canvas)
                    return [];
                var drawn = SliceDrag.Draw(_anchor, _current, canvas);
                return drawn.IsEmpty ? [] : [new Slice(default, "", drawn)];
            case GestureMode.Move:
            {
                var (dx, dy) = RoundedDelta();
                return [.. _grabbed.Select(s => s with { Bounds = SliceDrag.Move(s.Bounds, dx, dy) })];
            }
            case GestureMode.Resize:
            {
                var (dx, dy) = RoundedDelta();
                return [.. _grabbed.Select(s => s with { Bounds = SliceDrag.Resize(s.Bounds, _handle, dx, dy) })];
            }
            default:
                return [];
        }
    }

    private (int Dx, int Dy) RoundedDelta() => ((int)Math.Round(_current.X - _anchor.X), (int)Math.Round(_current.Y - _anchor.Y));

    private void Add(Slice drawn)
    {
        if (_context?.GetEdit?.Invoke() is not { } edit)
            return;
        var slices = Slices();
        var slice = new Slice(SliceIds.Next(slices), $"Slice {slices.Length + 1}", drawn.Bounds);
        var context = _context;
        LastOperation = RunAsync(
            edit,
            new AddSliceCommand(slice),
            () =>
            {
                context.SetSliceSelection?.Invoke([slice.Id]);
                context.RequestSliceRename?.Invoke(slice.Id);
            }
        );
    }

    /// <summary>One history entry for the slices in <paramref name="changed"/>, at their new bounds; nothing when none moved.</summary>
    private void Commit(ImmutableArray<Slice> changed)
    {
        if (_context?.GetEdit?.Invoke() is not { } edit)
            return;
        var slices = Slices();
        var updates = changed
            .Where(c => slices.Any(s => s.Id == c.Id && s.Bounds != c.Bounds))
            .ToDictionary(c => c.Id, c => c.Bounds);
        if (updates.Count == 0)
            return;

        DocumentCommand command =
            changed.Length == 1
                ? new UpdateSliceCommand(changed[0].Id, null, changed[0].Bounds)
                : new SetSlicesCommand([
                    .. slices.Select(s => updates.TryGetValue(s.Id, out var bounds) ? s with { Bounds = bounds } : s),
                ]);
        LastOperation = RunAsync(edit, command, null);
    }

    /// <summary>
    /// A refusal arrives as a failed <see cref="CommandResult"/>; a fault (cancellation racing the write gate, an
    /// unexpected exception) as a thrown one. Both go to the status line and leave the selection alone.
    /// </summary>
    private async Task RunAsync(ILayerEditPort edit, DocumentCommand command, Action? onSuccess)
    {
        try
        {
            var result = await edit.ExecuteAsync(command);
            if (!result.Succeeded)
            {
                if (result.Failure is { } failure)
                    report?.Invoke(failure.Message);
                return;
            }
            onSuccess?.Invoke();
        }
        catch (Exception ex)
        {
            report?.Invoke(ex.Message);
        }
    }

    private ImmutableArray<Slice> Slices() => _context?.GetSlices?.Invoke() is { IsDefault: false } slices ? slices : [];

    private ImmutableHashSet<SliceId> Selection() => _context?.GetSliceSelection?.Invoke() ?? [];

    private void SetSelection(ImmutableHashSet<SliceId> ids) => _context?.SetSliceSelection?.Invoke(ids);

    private double ViewScale()
    {
        double scale = _context?.GetView().Scale ?? 1.0;
        return scale > 0 ? scale : 1.0;
    }

    private enum GestureMode
    {
        None,
        Draw,
        Move,
        Resize,
    }
}

using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Develop;

/// <summary>
/// Crop mode's gestures (spec §3.5): drag inside to move, a handle to resize, outside to turn, and the
/// level tool's line. Installed as the canvas's modal gesture, ahead of the active tool, for as long
/// as crop mode is on. Every result goes through <see cref="DevelopPanelViewModel.SetCrop"/>, which posts it.
/// </summary>
public sealed class DevelopCropController(DevelopPanelViewModel model, Func<CanvasViewState> getView) : IToolController
{
    private const double GrabRadiusScreenPx = 8.0;
    private const int VkReturn = 0x0D;
    private const int VkEscape = 0x1B;

    private enum Gesture
    {
        None,
        Move,
        Resize,
        Rotate,
        Straighten,
    }

    private Gesture _gesture;
    private TransformHandleId _handle;
    private PointD _anchor;
    private PointD _current;
    private DevelopCrop _start = model.Crop;

    public ToolId Id => ToolId.Crop;
    public CustomCursor? Cursor => null;
    public CursorType SystemCursor => CursorType.Cross;
    public ToolOptionsViewModel? Options => null;
    public bool PaintsOverlay => true;

    public void Activate(ToolContext context) { }

    public void Deactivate() => _gesture = Gesture.None;

    public void PointerDown(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left || !model.CropMode)
            return;
        _start = model.Crop;
        _anchor = _current = e.Document;
        if (model.Straightening)
        {
            _gesture = Gesture.Straighten;
            return;
        }
        double tolerance = GrabRadiusScreenPx / Math.Max(getView().Scale, 1e-6);
        _handle = TransformHandles.HitTest(_start.Frame, e.Document, tolerance);
        _gesture =
            Array.IndexOf(TransformHandles.Scaling, _handle) >= 0 ? Gesture.Resize
            : Contains(_start.Frame, e.Document) ? Gesture.Move
            : Gesture.Rotate;
    }

    public void PointerMove(in CanvasPointerEvent e)
    {
        if (!model.CropMode)
        {
            _gesture = Gesture.None;
            return;
        }
        if (_gesture == Gesture.None)
            return;
        _current = e.Document;
        var size = model.OrientedSize;
        var delta = new PointD(_current.X - _anchor.X, _current.Y - _anchor.Y);
        double angle = _start.AngleDegrees;
        switch (_gesture)
        {
            case Gesture.Move:
                model.SetCrop(angle, CropFrameMath.Move(size, angle, _start.Frame, delta.X, delta.Y));
                break;
            case Gesture.Resize:
                model.SetCrop(angle, CropFrameMath.Resize(size, angle, _start.Frame, _handle, delta, model.CropRatio));
                break;
            case Gesture.Rotate:
                var centre = new PointD(_start.Frame.X + _start.Frame.Width / 2, _start.Frame.Y + _start.Frame.Height / 2);
                double turned = CropFrameMath.DragAngle(angle, centre, _anchor, _current);
                model.SetCrop(turned, CropFrameMath.ShrinkToFit(size, turned, _start.Frame));
                break;
        }
    }

    public void PointerUp(in CanvasPointerEvent e)
    {
        if (!model.CropMode)
        {
            _gesture = Gesture.None;
            return;
        }
        var gesture = _gesture;
        _gesture = Gesture.None;
        if (gesture == Gesture.Straighten)
        {
            // A click that has not travelled levels nothing, posts nothing and leaves the tool on (A27).
            double travelled = Math.Sqrt(Math.Pow(e.Document.X - _anchor.X, 2) + Math.Pow(e.Document.Y - _anchor.Y, 2));
            if (travelled * getView().Scale < 4.0)
                return;
            double angle = CropFrameMath.LevelAngle(_start.AngleDegrees, _anchor, e.Document);
            model.SetCrop(angle, CropFrameMath.ShrinkToFit(model.OrientedSize, angle, _start.Frame));
            model.Straightening = false;
            model.EndGesture();
            return;
        }
        // A click that moved nothing still brings a frame hanging outside the photograph in.
        if (gesture is Gesture.Move or Gesture.Resize)
            model.SetCrop(
                model.Crop.AngleDegrees,
                CropFrameMath.SnapInward(CropFrameMath.ShrinkToFit(model.OrientedSize, model.Crop.AngleDegrees, model.Crop.Frame))
            );
        // The release is the end of one step of Develop's undo (spec §3.4).
        model.EndGesture();
    }

    public string HintFor(KeyModifiers modifiers) => ToolHints.For(Id, modifiers);

    public bool HandleKey(in KeyChord chord)
    {
        if (chord is not { Ctrl: false, Shift: false, Alt: false })
            return false;
        switch (chord.KeyCode)
        {
            case VkReturn:
                _gesture = Gesture.None;
                model.ApplyCrop();
                return true;
            case VkEscape:
                _gesture = Gesture.None;
                model.CancelCrop();
                return true;
            default:
                return false;
        }
    }

    public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale)
    {
        double scale = dpiScale > 0 ? dpiScale : 1.0;
        int side = DevelopCrop.SquareSide(model.OrientedSize);
        var canvas = CropFrameOverlay.Project(new RectD(0, 0, side, side), view, scale);
        var frame = CropFrameOverlay.Project(model.Crop.Frame, view, scale);
        CropFrameOverlay.Paint(dc, canvas, frame);
        if (_gesture == Gesture.Straighten)
            CropFrameOverlay.DrawStraightenLine(
                dc,
                CropFrameOverlay.ProjectPoint(_anchor, view, scale),
                CropFrameOverlay.ProjectPoint(_current, view, scale)
            );
    }

    private static bool Contains(RectD r, PointD p) => p.X >= r.X && p.X <= r.X + r.Width && p.Y >= r.Y && p.Y <= r.Y + r.Height;
}

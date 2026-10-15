using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Canvas;

/// <summary>
/// The right button over a painting tool (spec §7.7). With Alt held at the press, a drag sets size and
/// hardness on a heads-up disc and the release writes both to the tool's options; without Alt, a click that
/// stays put asks for the brush picker and a drag does nothing. The canvas takes the whole gesture ahead of
/// the tool, and none of it is an undo step: tool options have no history.
/// </summary>
internal sealed class BrushRightGesture
{
    /// <summary>How far a right click may wander and still be a click, in physical pixels.</summary>
    internal const double ClickTolerancePhysicalPx = 4.0;

    /// <summary>The disc's edge follows the pointer, so the diameter grows by twice the distance moved.</summary>
    internal const double DiameterPerPhysicalPx = 2.0;

    /// <summary>A 200 px vertical drag spans the whole hardness range.</summary>
    internal const double HardnessPerPhysicalPx = 1.0 / 200.0;

    private const byte DiscFillAlpha = 48;

    private enum Phase
    {
        None,
        HeadsUp,
        PickerArmed,
        Ignored,
    }

    private Phase _phase;
    private BrushOptionsViewModel? _options;
    private PointD _anchor;
    private double _startSize;
    private double _startHardness;

    public bool IsActive => _phase != Phase.None;

    public bool IsHeadsUp => _phase == Phase.HeadsUp;

    public double PendingSize { get; private set; }

    public double PendingHardness { get; private set; }

    /// <summary>Whether <paramref name="tool"/> is a painting tool this gesture takes the right button from.</summary>
    public static bool Handles(IToolController? tool) =>
        tool
            is {
                Id: ToolId.Brush or ToolId.Pencil or ToolId.Eraser or ToolId.Clone or ToolId.HealingBrush or ToolId.SpotHeal,
                Options: BrushOptionsViewModel,
            };

    /// <summary>Starts the gesture for a right press at <paramref name="physical"/>; false leaves the press to the tool.</summary>
    public bool Begin(IToolController? tool, PointD physical, KeyModifiers modifiers)
    {
        if (_phase != Phase.None || !Handles(tool) || tool!.Options is not BrushOptionsViewModel options)
            return false;
        _options = options;
        _anchor = physical;
        _startSize = options.Size;
        _startHardness = options.Hardness;
        PendingSize = _startSize;
        PendingHardness = _startHardness;
        _phase = (modifiers & KeyModifiers.Alt) != 0 ? Phase.HeadsUp : Phase.PickerArmed;
        return true;
    }

    public void Move(PointD physical, double viewScale)
    {
        double dx = physical.X - _anchor.X;
        double dy = physical.Y - _anchor.Y;
        switch (_phase)
        {
            case Phase.HeadsUp:
                double scale = viewScale > 0 ? viewScale : 1.0;
                PendingSize = Math.Clamp(
                    _startSize + dx * DiameterPerPhysicalPx / scale,
                    BrushOptionsViewModel.MinSize,
                    BrushOptionsViewModel.MaxSize
                );
                if (_options is { SupportsHardness: true })
                    PendingHardness = Math.Clamp(_startHardness - dy * HardnessPerPhysicalPx, 0.0, 1.0);
                break;
            case Phase.PickerArmed when Math.Max(Math.Abs(dx), Math.Abs(dy)) > ClickTolerancePhysicalPx:
                _phase = Phase.Ignored;
                break;
        }
    }

    /// <summary>
    /// Ends the gesture at the release. A heads-up writes its values and answers null; a click that stayed a
    /// click answers the options the picker should edit; a drag answers null.
    /// </summary>
    public BrushOptionsViewModel? End(PointD physical, double viewScale)
    {
        Move(physical, viewScale);
        var phase = _phase;
        var options = _options;
        Reset();
        if (options is null)
            return null;
        if (phase == Phase.HeadsUp)
        {
            options.Size = PendingSize;
            options.Hardness = PendingHardness;
            return null;
        }
        return phase == Phase.PickerArmed ? options : null;
    }

    /// <summary>Drops the gesture without writing anything; true when a heads-up disc was on screen.</summary>
    public bool Cancel()
    {
        bool showing = IsHeadsUp;
        Reset();
        return showing;
    }

    public CanvasReadout? Readout =>
        IsHeadsUp && _options is { } options
            ? new CanvasReadout([
                ("Size", LengthUnits.Pixels.Format(PendingSize)),
                ("Hardness", CanvasReadout.FormatPercent(PendingHardness * 100.0)),
                ("Opacity", CanvasReadout.FormatPercent(options.Opacity * 100.0)),
            ])
            : null;

    /// <summary>
    /// The disc at the press point, its hardness ring, and the readout beside it, in viewport-local DIPs.
    /// Guide cyan rather than a theme colour: the disc sits over the picture.
    /// </summary>
    public void Paint(IDrawingContext dc, CanvasViewState view, double dpiScale, SizeD viewport)
    {
        if (Readout is not { } readout)
            return;
        double dpi = dpiScale > 0 ? dpiScale : 1.0;
        float cx = (float)(_anchor.X / dpi);
        float cy = (float)(_anchor.Y / dpi);
        float radius = (float)Math.Max(PendingSize / 2.0 * view.Scale / dpi, BrushToolController.MinOutlineRadiusPx);
        float core = radius * (float)PendingHardness;

        dc.FillEllipse(cx - radius, cy - radius, radius * 2, radius * 2, EditorMetrics.GuideInk.WithAlpha(DiscFillAlpha));
        dc.DrawEllipse(cx - radius, cy - radius, radius * 2, radius * 2, EditorMetrics.GuideInk, 1f);
        if (core >= 1f)
            dc.DrawEllipse(cx - core, cy - core, core * 2, core * 2, EditorMetrics.GuideInk, 1f);
        ReadoutPlate.Paint(dc, readout, new PointD(cx + radius, cy), viewport);
    }

    private void Reset()
    {
        _phase = Phase.None;
        _options = null;
    }
}

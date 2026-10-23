using System.Globalization;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Automation.Capture;

/// <summary>Shows the magnifier and the colour under the cursor; a left release picks the point.</summary>
internal sealed class PointGesture(CaptureContext context) : CaptureGesture<PickedPoint>(context)
{
    AutoPoint? _point;

    public override CaptureScene Scene =>
        new(null, null, Context.WithKeyboardLine(_point is { } point ? [Line(point)] : []), true);

    public override void Move(AutoPoint point) => _point = point;

    public override void LeftUp(AutoPoint point)
    {
        _point = point;
        // A layered window can leave a captured pixel's alpha below 0xFF; the picked colour is opaque.
        var argb = Context.PixelAt(point) | 0xFF000000;
        Complete(new PickedPoint(point, argb, new WindowHandle(Context.WindowBelow(point)?.Handle ?? 0)));
    }

    string Line(AutoPoint point) =>
        string.Create(CultureInfo.InvariantCulture, $"({point.X}, {point.Y}) {CaptureGeometry.Hex(Context.PixelAt(point))}");
}

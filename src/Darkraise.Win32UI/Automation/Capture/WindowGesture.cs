using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Automation.Capture;

/// <summary>Highlights the top-level window below the cursor; a left release over one picks it.</summary>
internal sealed class WindowGesture(CaptureContext context) : CaptureGesture<PickedWindow>(context)
{
    WindowUnder? _under;
    WindowFacts _facts;

    public override CaptureScene Scene =>
        _under is { } under
            ? new CaptureScene(
                under.Bounds,
                null,
                Context.WithKeyboardLine([
                    "class: " + _facts.ClassName,
                    "name: " + CaptureGeometry.Truncate(_facts.Name),
                    "program: " + _facts.ProgramName,
                    CaptureGeometry.RectText(under.Bounds),
                ]),
                false
            )
            : new CaptureScene(null, null, Context.WithKeyboardLine([]), false);

    public override void Move(AutoPoint point) => Hover(point);

    public override void LeftUp(AutoPoint point)
    {
        Hover(point);
        if (_under is { } under)
        {
            Complete(
                new PickedWindow(new WindowHandle(under.Handle), _facts.Name, _facts.ClassName, _facts.ProgramName, under.Bounds)
            );
        }
    }

    // A window's facts are read once per window the cursor enters, not on every move.
    void Hover(AutoPoint point)
    {
        var under = Context.WindowBelow(point);
        if (under is { } found && found.Handle != _under?.Handle)
            _facts = Context.Describe(found.Handle);
        _under = under;
    }
}

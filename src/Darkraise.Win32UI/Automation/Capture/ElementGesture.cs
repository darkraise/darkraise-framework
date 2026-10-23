using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Capture;

/// <summary>
/// Highlights the element under the cursor, read by <see cref="ElementLookup"/> off the overlay thread; a left
/// release over a window picks the element there, and one where no element is found leaves the gesture open.
/// </summary>
internal sealed class ElementGesture : CaptureGesture<PickedElement>
{
    internal const string NotRespondingText = "Not responding";

    readonly ElementLookup _lookup;
    nint _window;
    PickedElement? _element;
    bool _notResponding;
    bool _picking;

    public ElementGesture(
        CaptureContext context,
        Func<nint, AutoPoint, CancellationToken, PickedElement?> lookup,
        TimeSpan? budget = null,
        TimeSpan? pickTimeout = null
    )
        : base(context)
    {
        _lookup = new ElementLookup(lookup, context.Post, Describe, budget, pickTimeout);
        _lookup.Found += Found;
        _lookup.NotResponding += () => _notResponding = _window != 0;
    }

    public override CaptureScene Scene
    {
        get
        {
            if (_notResponding)
                return new CaptureScene(null, null, Context.WithKeyboardLine([NotRespondingText]), false);
            if (_element is not { } element)
                return new CaptureScene(null, null, Context.WithKeyboardLine([]), false);
            return new CaptureScene(
                element.Rect,
                null,
                Context.WithKeyboardLine([
                    "role: " + element.Role,
                    "name: " + CaptureGeometry.Truncate(element.Name),
                    "path: " + element.Path,
                ]),
                false
            );
        }
    }

    public override void Move(AutoPoint point)
    {
        var under = Context.WindowBelow(point);
        var window = under?.Handle ?? 0;
        if (window != _window)
        {
            _window = window;
            _element = null;
            _notResponding = false;
        }
        if (window != 0)
            _lookup.Hover(window, point);
    }

    public override void LeftUp(AutoPoint point)
    {
        if (_picking || Context.WindowBelow(point) is not { } under)
            return;
        _picking = true;
        _lookup.Pick(under.Handle, point, Picked, Fail);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _lookup.Dispose();
        base.Dispose(disposing);
    }

    // A lookup answers the newest hover, which may be over a window the cursor has left since.
    void Found(PickedElement? element)
    {
        if (_window == 0 || (element is not null && element.Window.Handle != _window))
            return;
        _element = element;
        _notResponding = false;
    }

    void Picked(PickedElement? element)
    {
        _picking = false;
        if (element is not null)
            Complete(element);
    }

    string Describe(nint window)
    {
        var facts = Context.Describe(window);
        return $"'{CaptureGeometry.Truncate(facts.Name)}' ({facts.ClassName})";
    }
}

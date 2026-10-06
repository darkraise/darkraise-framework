using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Canvas;

public enum PointerButton : byte
{
    None,
    Left,
    Middle,
    Right,
}

/// <summary>
/// One pointer sample already mapped out of the framework's DIP space. Physical is device pixels
/// relative to the canvas content origin; Document is Physical through CanvasViewState.ScreenToDocument.
/// ClickCount is 2 for the Control.OnMouseDoubleClick pass, which fires in addition to OnMouseDown.
///
/// <para>
/// <see cref="Button"/> carries the CHANGED button on a down/up sample and the currently HELD button
/// on a move sample. A single enum cannot represent two buttons held at once, so a chord of buttons
/// (e.g. Left+Right held together) is not expressible here — that is a real limitation inherited by
/// every consumer, stated here rather than left to be discovered.
/// </para>
/// </summary>
public readonly record struct CanvasPointerEvent(
    PointD Document,
    PointD Physical,
    PointerButton Button,
    KeyModifiers Modifiers,
    int ClickCount
);

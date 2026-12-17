using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Testing;

/// <summary>
/// The canvas's internal input seams for tests outside the editor (editor spec D-ED9). Each forward keeps
/// the internal member's name, so a call site reads the same here as in the editor's own tests, where the
/// internal member binds first.
/// </summary>
public static class CanvasControlDriver
{
    public static void HandleMouseDown(this CanvasControl canvas, MouseButton button, int x, int y) =>
        canvas.HandleMouseDown(button, x, y);

    public static void HandleMouseMove(this CanvasControl canvas, int x, int y) => canvas.HandleMouseMove(x, y);

    public static void HandleMouseUp(this CanvasControl canvas, MouseButton button, int x, int y) =>
        canvas.HandleMouseUp(button, x, y);

    public static void HandleKeyUp(this CanvasControl canvas, int keyCode) => canvas.HandleKeyUp(keyCode);

    public static void HandleLostFocus(this CanvasControl canvas) => canvas.HandleLostFocus();

    public static void HandleCaptureLost(this CanvasControl canvas) => canvas.HandleCaptureLost();

    public static void InvalidateOverlay(this CanvasControl canvas) => canvas.InvalidateOverlay();

    public static int OverlayRepaintCount(this CanvasControl canvas) => canvas.OverlayRepaintCount;
}

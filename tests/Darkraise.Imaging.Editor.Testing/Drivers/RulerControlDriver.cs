using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Testing;

/// <summary>The ruler band's internal guide-drag seams, forwarded under their own names (D-ED9).</summary>
public static class RulerControlDriver
{
    public static void HandleMouseDown(this RulerControl ruler, MouseButton button, int x, int y) =>
        ruler.HandleMouseDown(button, x, y);

    public static void HandleMouseMove(this RulerControl ruler, int x, int y) =>
        ruler.HandleMouseMove(x, y);

    public static void HandleMouseUp(this RulerControl ruler, MouseButton button, int x, int y) =>
        ruler.HandleMouseUp(button, x, y);
}

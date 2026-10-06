using Darkraise.Imaging.Editor.Panels;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Testing;

/// <summary>The Layers tree's internal press seam, forwarded under its own name (D-ED9).</summary>
public static class LayersTreeViewDriver
{
    public static void MouseDownForTest(
        this LayersTreeView tree,
        MouseButton button,
        int x,
        int y,
        bool ctrl = false,
        bool shift = false
    ) => tree.MouseDownForTest(button, x, y, ctrl, shift);
}

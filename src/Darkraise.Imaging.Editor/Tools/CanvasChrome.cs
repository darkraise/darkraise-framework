using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Tools;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// Frame lines drawn over a picture: a white line on a wider, translucent dark backing, the same answer the
/// marching ants give, so the line reads over light and dark pictures alike. A lone white line vanished over
/// a light picture or the light checkerboard.
/// </summary>
internal static class CanvasChrome
{
    internal static readonly Color Backing = new(0, 0, 0, 140);
    private static readonly Color Line = new(255, 255, 255);
    private const float BackingThickness = 3f;

    internal static void DrawContrastLine(IDrawingContext dc, float x1, float y1, float x2, float y2)
    {
        dc.DrawLine(x1, y1, x2, y2, Backing, BackingThickness);
        dc.DrawLine(x1, y1, x2, y2, Line, 1f);
    }

    internal static void DrawContrastRect(IDrawingContext dc, float x, float y, float w, float h)
    {
        dc.DrawRectangle(x, y, w, h, Backing, BackingThickness);
        dc.DrawRectangle(x, y, w, h, Line, 1f);
    }
}

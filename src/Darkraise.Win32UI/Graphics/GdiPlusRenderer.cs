namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Core;

/// <summary>
/// Low-level GDI+ drawing operations. Wraps raw P/Invoke into safe methods
/// that create, use, and dispose all GDI+ resources within each call.
/// </summary>
internal static class GdiPlusRenderer
{
    private static IntPtr _token;

    public static void Initialize()
    {
        var input = GdiplusStartupInput.Default;
        var status = NativeMethods.GdiplusStartup(out _token, in input, IntPtr.Zero);
        if (status != 0)
            throw new InvalidOperationException($"GdiplusStartup failed with status {status}");
    }

    public static void Shutdown()
    {
        if (_token != IntPtr.Zero)
        {
            NativeMethods.GdiplusShutdown(_token);
            _token = IntPtr.Zero;
        }
    }

    public static IntPtr CreateGraphicsFromHdc(IntPtr hdc)
    {
        NativeMethods.GdipCreateFromHDC(hdc, out var graphics);
        NativeMethods.GdipSetSmoothingMode(graphics, NativeConstants.SmoothingModeAntiAlias);
        NativeMethods.GdipSetTextRenderingHint(graphics, NativeConstants.TextRenderingHintClearTypeGridFit);
        return graphics;
    }

    public static void DeleteGraphics(IntPtr graphics)
    {
        if (graphics != IntPtr.Zero)
            NativeMethods.GdipDeleteGraphics(graphics);
    }

    // ── Drawing Methods ──

    public static void FillRectangle(IntPtr graphics, float x, float y, float w, float h, Color color)
    {
        // Disable anti-aliasing for rectangle fills to avoid semi-transparent edge pixels
        // that cause visible 1px borders between parent and child controls
        NativeMethods.GdipSetSmoothingMode(graphics, NativeConstants.SmoothingModeNone);
        NativeMethods.GdipCreateSolidFill(color.ToArgb(), out var brush);
        NativeMethods.GdipFillRectangle(graphics, brush, x, y, w, h);
        NativeMethods.GdipDeleteBrush(brush);
        NativeMethods.GdipSetSmoothingMode(graphics, NativeConstants.SmoothingModeAntiAlias);
    }

    public static void DrawRectangle(IntPtr graphics, float x, float y, float w, float h, Color color, float thickness = 1f)
    {
        NativeMethods.GdipCreatePen1(color.ToArgb(), thickness, NativeConstants.UnitPixel, out var pen);
        NativeMethods.GdipDrawRectangle(graphics, pen, x, y, w, h);
        NativeMethods.GdipDeletePen(pen);
    }

    public static void FillRoundedRect(IntPtr graphics, float x, float y, float w, float h, float radius, Color color)
    {
        NativeMethods.GdipCreateSolidFill(color.ToArgb(), out var brush);
        NativeMethods.GdipCreatePath(0, out var path);
        AddRoundedRectToPath(path, x, y, w, h, radius);
        NativeMethods.GdipFillPath(graphics, brush, path);
        NativeMethods.GdipDeletePath(path);
        NativeMethods.GdipDeleteBrush(brush);
    }

    public static void DrawRoundedRect(IntPtr graphics, float x, float y, float w, float h, float radius, Color color, float thickness = 1f)
    {
        NativeMethods.GdipCreatePen1(color.ToArgb(), thickness, NativeConstants.UnitPixel, out var pen);
        NativeMethods.GdipCreatePath(0, out var path);
        AddRoundedRectToPath(path, x, y, w, h, radius);
        NativeMethods.GdipDrawPath(graphics, pen, path);
        NativeMethods.GdipDeletePath(path);
        NativeMethods.GdipDeletePen(pen);
    }

    public static void DrawText(
        IntPtr graphics, string text, string fontFamily, float fontSize, int fontStyle,
        Color color, float x, float y, float w, float h,
        int hAlign = 0, int vAlign = 0)
    {
        NativeMethods.GdipCreateFontFamilyFromName(fontFamily, IntPtr.Zero, out var family);
        NativeMethods.GdipCreateFont(family, fontSize, fontStyle, NativeConstants.UnitPixel, out var font);
        NativeMethods.GdipCreateStringFormat(0, 0, out var format);
        NativeMethods.GdipSetStringFormatAlign(format, hAlign);
        NativeMethods.GdipSetStringFormatLineAlign(format, vAlign);
        NativeMethods.GdipCreateSolidFill(color.ToArgb(), out var brush);

        var rect = new GpRectF { X = x, Y = y, Width = w, Height = h };
        NativeMethods.GdipDrawString(graphics, text, text.Length, font, in rect, format, brush);

        NativeMethods.GdipDeleteBrush(brush);
        NativeMethods.GdipDeleteStringFormat(format);
        NativeMethods.GdipDeleteFont(font);
        NativeMethods.GdipDeleteFontFamily(family);
    }

    public static (float Width, float Height) MeasureText(
        IntPtr graphics, string text, string fontFamily, float fontSize, int fontStyle,
        float maxWidth = 10000f)
    {
        NativeMethods.GdipCreateFontFamilyFromName(fontFamily, IntPtr.Zero, out var family);
        NativeMethods.GdipCreateFont(family, fontSize, fontStyle, NativeConstants.UnitPixel, out var font);
        NativeMethods.GdipCreateStringFormat(0, 0, out var format);

        var layoutRect = new GpRectF { X = 0, Y = 0, Width = maxWidth, Height = 10000f };
        NativeMethods.GdipMeasureString(graphics, text, text.Length, font, in layoutRect, format, out var boundingBox, out _, out _);

        NativeMethods.GdipDeleteStringFormat(format);
        NativeMethods.GdipDeleteFont(font);
        NativeMethods.GdipDeleteFontFamily(family);

        return (boundingBox.Width, boundingBox.Height);
    }

    public static void FillEllipse(IntPtr graphics, float x, float y, float w, float h, Color color)
    {
        NativeMethods.GdipCreateSolidFill(color.ToArgb(), out var brush);
        NativeMethods.GdipFillEllipse(graphics, brush, x, y, w, h);
        NativeMethods.GdipDeleteBrush(brush);
    }

    public static void DrawLine(IntPtr graphics, float x1, float y1, float x2, float y2, Color color, float thickness = 1f)
    {
        NativeMethods.GdipCreatePen1(color.ToArgb(), thickness, NativeConstants.UnitPixel, out var pen);
        NativeMethods.GdipDrawLine(graphics, pen, x1, y1, x2, y2);
        NativeMethods.GdipDeletePen(pen);
    }

    public static void DrawEllipse(IntPtr graphics, float x, float y, float w, float h, Color color, float thickness = 1f)
    {
        NativeMethods.GdipCreatePen1(color.ToArgb(), thickness, NativeConstants.UnitPixel, out var pen);
        NativeMethods.GdipDrawEllipse(graphics, pen, x, y, w, h);
        NativeMethods.GdipDeletePen(pen);
    }

    // ── Helper: Add rounded rect arcs to a path ──

    private static void AddRoundedRectToPath(IntPtr path, float x, float y, float w, float h, float r)
    {
        if (r <= 0)
        {
            NativeMethods.GdipAddPathLine(path, x, y, x + w, y);
            NativeMethods.GdipAddPathLine(path, x + w, y, x + w, y + h);
            NativeMethods.GdipAddPathLine(path, x + w, y + h, x, y + h);
            NativeMethods.GdipClosePathFigure(path);
            return;
        }

        float d = r * 2;
        NativeMethods.GdipAddPathArc(path, x, y, d, d, 180, 90);
        NativeMethods.GdipAddPathArc(path, x + w - d, y, d, d, 270, 90);
        NativeMethods.GdipAddPathArc(path, x + w - d, y + h - d, d, d, 0, 90);
        NativeMethods.GdipAddPathArc(path, x, y + h - d, d, d, 90, 90);
        NativeMethods.GdipClosePathFigure(path);
    }

    // ── Graphics state ──

    public static uint SaveState(IntPtr graphics)
    {
        NativeMethods.GdipSaveGraphics(graphics, out var state);
        return state;
    }

    public static void RestoreState(IntPtr graphics, uint state) =>
        NativeMethods.GdipRestoreGraphics(graphics, state);

    public static void SetClip(IntPtr graphics, int x, int y, int w, int h) =>
        NativeMethods.GdipSetClipRectI(graphics, x, y, w, h, 0);

    public static void ResetClip(IntPtr graphics) =>
        NativeMethods.GdipResetClip(graphics);
}

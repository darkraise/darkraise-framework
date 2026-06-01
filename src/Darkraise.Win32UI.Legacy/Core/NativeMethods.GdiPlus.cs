using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Legacy.Core;

internal static partial class NativeMethods
{
    // Startup / shutdown
    [LibraryImport("gdiplus.dll")]
    internal static partial int GdiplusStartup(out IntPtr token, in GdiplusStartupInput input, IntPtr output);

    [LibraryImport("gdiplus.dll")]
    internal static partial void GdiplusShutdown(IntPtr token);

    // Graphics
    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipCreateFromHDC(IntPtr hdc, out IntPtr graphics);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipDeleteGraphics(IntPtr graphics);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipSetPixelOffsetMode(IntPtr graphics, int pixelOffsetMode);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipSetSmoothingMode(IntPtr graphics, int smoothingMode);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipSetTextRenderingHint(IntPtr graphics, int textRenderingHint);

    // Solid brush
    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipCreateSolidFill(int color, out IntPtr brush);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipDeleteBrush(IntPtr brush);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipSetSolidFillColor(IntPtr brush, int color);

    // Pen
    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipCreatePen1(int color, float width, int unit, out IntPtr pen);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipDeletePen(IntPtr pen);

    // Rectangles
    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipFillRectangle(IntPtr graphics, IntPtr brush, float x, float y, float width, float height);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipDrawRectangle(IntPtr graphics, IntPtr pen, float x, float y, float width, float height);

    // Ellipses
    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipFillEllipse(IntPtr graphics, IntPtr brush, float x, float y, float width, float height);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipDrawEllipse(IntPtr graphics, IntPtr pen, float x, float y, float width, float height);

    // Lines
    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipDrawLine(IntPtr graphics, IntPtr pen, float x1, float y1, float x2, float y2);

    // Paths
    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipCreatePath(int fillMode, out IntPtr path);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipDeletePath(IntPtr path);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipAddPathArc(
        IntPtr path,
        float x,
        float y,
        float width,
        float height,
        float startAngle,
        float sweepAngle
    );

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipAddPathLine(IntPtr path, float x1, float y1, float x2, float y2);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipClosePathFigure(IntPtr path);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipStartPathFigure(IntPtr path);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipFillPath(IntPtr graphics, IntPtr brush, IntPtr path);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipDrawPath(IntPtr graphics, IntPtr pen, IntPtr path);

    // Font family
    [LibraryImport("gdiplus.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int GdipCreateFontFamilyFromName(string name, IntPtr fontCollection, out IntPtr fontFamily);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipDeleteFontFamily(IntPtr fontFamily);

    // Font
    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipCreateFont(IntPtr fontFamily, float emSize, int style, int unit, out IntPtr font);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipDeleteFont(IntPtr font);

    // String format
    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipCreateStringFormat(int formatAttributes, int language, out IntPtr format);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipDeleteStringFormat(IntPtr format);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipSetStringFormatAlign(IntPtr format, int align);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipSetStringFormatLineAlign(IntPtr format, int align);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipSetStringFormatFlags(IntPtr format, int flags);

    // Text drawing and measurement
    [LibraryImport("gdiplus.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int GdipDrawString(
        IntPtr graphics,
        string text,
        int length,
        IntPtr font,
        in GpRectF layoutRect,
        IntPtr stringFormat,
        IntPtr brush
    );

    [LibraryImport("gdiplus.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int GdipMeasureString(
        IntPtr graphics,
        string text,
        int length,
        IntPtr font,
        in GpRectF layoutRect,
        IntPtr stringFormat,
        out GpRectF boundingBox,
        out int codepointsFitted,
        out int linesFilled
    );

    // Graphics state
    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipSaveGraphics(IntPtr graphics, out uint state);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipRestoreGraphics(IntPtr graphics, uint state);

    // Clipping
    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipSetClipRectI(IntPtr graphics, int x, int y, int width, int height, int combineMode);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipSetClipPath(IntPtr graphics, IntPtr path, int combineMode);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipResetClip(IntPtr graphics);

    // Transforms
    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipTranslateWorldTransform(IntPtr graphics, float dx, float dy, int order);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipResetWorldTransform(IntPtr graphics);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipRotateWorldTransform(IntPtr graphics, float angle, int order);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipScaleWorldTransform(IntPtr graphics, float sx, float sy, int order);

    // Pen properties
    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipSetPenLineCap197819(IntPtr pen, int startCap, int endCap, int dashCap);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipSetPenLineJoin(IntPtr pen, int lineJoin);

    // Path — additional builders
    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipAddPathEllipse(IntPtr path, float x, float y, float width, float height);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipAddPathLines(IntPtr path, float[] points, int count);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipAddPathPolygon(IntPtr path, float[] points, int count);

    [LibraryImport("gdiplus.dll")]
    internal static partial int GdipAddPathBezier(
        IntPtr path,
        float x1,
        float y1,
        float cx1,
        float cy1,
        float cx2,
        float cy2,
        float x2,
        float y2
    );
}

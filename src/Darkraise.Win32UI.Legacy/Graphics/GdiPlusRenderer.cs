namespace Darkraise.Win32UI.Legacy.Graphics;

using Darkraise.Win32UI.Legacy.Core;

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
        SetVectorGeometry(graphics);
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
        if (!TryGetFillBounds(x, y, w, h, out var rect))
            return;

        // Disable anti-aliasing for rectangle fills to avoid semi-transparent edge pixels
        // that cause visible 1px borders between parent and child controls
        SetPixelGeometry(graphics);
        NativeMethods.GdipCreateSolidFill(color.ToArgb(), out var brush);
        NativeMethods.GdipFillRectangle(graphics, brush, rect.X, rect.Y, rect.Width, rect.Height);
        NativeMethods.GdipDeleteBrush(brush);
        SetVectorGeometry(graphics);
    }

    public static void DrawRectangle(IntPtr graphics, float x, float y, float w, float h, Color color, float thickness = 1f)
    {
        if (!TryGetFillBounds(x, y, w, h, out var outerRect))
            return;

        thickness = Math.Max(thickness, 0);
        if (thickness <= 0)
            return;

        SetPixelGeometry(graphics);
        if (TryInsetFillBounds(outerRect, thickness, out var innerRect))
        {
            FillRectangleRing(graphics, outerRect, innerRect, color);
        }
        else
        {
            NativeMethods.GdipCreateSolidFill(color.ToArgb(), out var brush);
            NativeMethods.GdipFillRectangle(graphics, brush, outerRect.X, outerRect.Y, outerRect.Width, outerRect.Height);
            NativeMethods.GdipDeleteBrush(brush);
        }

        SetVectorGeometry(graphics);
    }

    public static void FillRoundedRect(IntPtr graphics, float x, float y, float w, float h, float radius, Color color)
    {
        if (!TryGetFillBounds(x, y, w, h, out var rect))
            return;

        var clampedRadius = ClampCornerRadius(radius, rect.Width, rect.Height);
        if (clampedRadius <= 0)
        {
            FillRectangle(graphics, rect.X, rect.Y, rect.Width, rect.Height, color);
            return;
        }

        NativeMethods.GdipCreateSolidFill(color.ToArgb(), out var brush);
        NativeMethods.GdipCreatePath(0, out var path);
        AddRoundedRectToPath(path, rect.X, rect.Y, rect.Width, rect.Height, clampedRadius);
        NativeMethods.GdipFillPath(graphics, brush, path);
        NativeMethods.GdipDeletePath(path);
        NativeMethods.GdipDeleteBrush(brush);
    }

    /// <summary>
    /// Draw a rounded rect border by filling outer shape with border color,
    /// then filling inner shape with background. No pen stroke — perfectly
    /// uniform borders with smooth AA curves. CSS-style rendering.
    /// </summary>
    public static void FillRoundedRectWithBorder(
        IntPtr graphics,
        float x,
        float y,
        float w,
        float h,
        float radius,
        Color background,
        Color border,
        float borderWidth = 1f
    )
    {
        if (!TryGetFillBounds(x, y, w, h, out var outerRect))
            return;

        borderWidth = Math.Max(borderWidth, 0);
        var outerRadius = ClampCornerRadius(radius, outerRect.Width, outerRect.Height);
        if (borderWidth <= 0)
        {
            FillRoundedRect(graphics, outerRect.X, outerRect.Y, outerRect.Width, outerRect.Height, outerRadius, background);
            return;
        }

        SetVectorGeometry(graphics);

        // Outer fill = border color
        NativeMethods.GdipCreateSolidFill(border.ToArgb(), out var borderBrush);
        NativeMethods.GdipCreatePath(0, out var outerPath);
        AddRoundedRectToPath(outerPath, outerRect.X, outerRect.Y, outerRect.Width, outerRect.Height, outerRadius);
        NativeMethods.GdipFillPath(graphics, borderBrush, outerPath);
        NativeMethods.GdipDeletePath(outerPath);
        NativeMethods.GdipDeleteBrush(borderBrush);

        // Inner fill = background color (cuts out the interior, leaving the border ring)
        if (!TryInsetFillBounds(outerRect, borderWidth, out var innerRect))
            return;

        float innerRadius = ClampCornerRadius(outerRadius - borderWidth, innerRect.Width, innerRect.Height);
        NativeMethods.GdipCreateSolidFill(background.ToArgb(), out var bgBrush);
        NativeMethods.GdipCreatePath(0, out var innerPath);
        AddRoundedRectToPath(innerPath, innerRect.X, innerRect.Y, innerRect.Width, innerRect.Height, innerRadius);
        NativeMethods.GdipFillPath(graphics, bgBrush, innerPath);
        NativeMethods.GdipDeletePath(innerPath);
        NativeMethods.GdipDeleteBrush(bgBrush);
    }

    /// <summary>
    /// Stroke-based rounded rect border. Use FillRoundedRectWithBorder for CSS-quality
    /// borders when background color is known.
    /// </summary>
    public static void DrawRoundedRect(
        IntPtr graphics,
        float x,
        float y,
        float w,
        float h,
        float radius,
        Color color,
        float thickness = 1f
    )
    {
        if (!TryGetFillBounds(x, y, w, h, out var outerRect))
            return;

        thickness = Math.Max(thickness, 0);
        if (thickness <= 0)
            return;

        var outerRadius = ClampCornerRadius(radius, outerRect.Width, outerRect.Height);
        SetVectorGeometry(graphics);

        if (TryInsetFillBounds(outerRect, thickness, out var innerRect))
        {
            var innerRadius = ClampCornerRadius(outerRadius - thickness, innerRect.Width, innerRect.Height);
            FillRoundedRectRing(graphics, outerRect, outerRadius, innerRect, innerRadius, color);
        }
        else
        {
            NativeMethods.GdipCreateSolidFill(color.ToArgb(), out var brush);
            NativeMethods.GdipCreatePath(0, out var path);
            AddRoundedRectToPath(path, outerRect.X, outerRect.Y, outerRect.Width, outerRect.Height, outerRadius);
            NativeMethods.GdipFillPath(graphics, brush, path);
            NativeMethods.GdipDeletePath(path);
            NativeMethods.GdipDeleteBrush(brush);
        }
    }

    public static void DrawText(
        IntPtr graphics,
        string text,
        string fontFamily,
        float fontSize,
        int fontStyle,
        Color color,
        float x,
        float y,
        float w,
        float h,
        int hAlign = 0,
        int vAlign = 0
    )
    {
        NativeMethods.GdipCreateFontFamilyFromName(fontFamily, IntPtr.Zero, out var family);
        NativeMethods.GdipCreateFont(family, fontSize, fontStyle, NativeConstants.UnitPixel, out var font);
        NativeMethods.GdipCreateStringFormat(0, 0, out var format);
        NativeMethods.GdipSetStringFormatAlign(format, hAlign);
        NativeMethods.GdipSetStringFormatLineAlign(format, vAlign);
        NativeMethods.GdipCreateSolidFill(color.ToArgb(), out var brush);

        var rect = new GpRectF
        {
            X = x,
            Y = y,
            Width = w,
            Height = h,
        };
        NativeMethods.GdipDrawString(graphics, text, text.Length, font, in rect, format, brush);

        NativeMethods.GdipDeleteBrush(brush);
        NativeMethods.GdipDeleteStringFormat(format);
        NativeMethods.GdipDeleteFont(font);
        NativeMethods.GdipDeleteFontFamily(family);
    }

    public static (float Width, float Height) MeasureText(
        IntPtr graphics,
        string text,
        string fontFamily,
        float fontSize,
        int fontStyle,
        float maxWidth = 10000f
    )
    {
        NativeMethods.GdipCreateFontFamilyFromName(fontFamily, IntPtr.Zero, out var family);
        NativeMethods.GdipCreateFont(family, fontSize, fontStyle, NativeConstants.UnitPixel, out var font);
        NativeMethods.GdipCreateStringFormat(0, 0, out var format);

        var layoutRect = new GpRectF
        {
            X = 0,
            Y = 0,
            Width = maxWidth,
            Height = 10000f,
        };
        NativeMethods.GdipMeasureString(
            graphics,
            text,
            text.Length,
            font,
            in layoutRect,
            format,
            out var boundingBox,
            out _,
            out _
        );

        NativeMethods.GdipDeleteStringFormat(format);
        NativeMethods.GdipDeleteFont(font);
        NativeMethods.GdipDeleteFontFamily(family);

        return (boundingBox.Width, boundingBox.Height);
    }

    public static void FillEllipse(IntPtr graphics, float x, float y, float w, float h, Color color)
    {
        if (!TryGetFillBounds(x, y, w, h, out var rect))
            return;

        SetVectorGeometry(graphics);
        NativeMethods.GdipCreateSolidFill(color.ToArgb(), out var brush);
        NativeMethods.GdipFillEllipse(graphics, brush, rect.X, rect.Y, rect.Width, rect.Height);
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
        if (!TryGetFillBounds(x, y, w, h, out var outerRect))
            return;

        thickness = Math.Max(thickness, 0);
        if (thickness <= 0)
            return;

        SetVectorGeometry(graphics);
        if (TryInsetFillBounds(outerRect, thickness, out var innerRect))
        {
            FillEllipseRing(graphics, outerRect, innerRect, color);
        }
        else
        {
            NativeMethods.GdipCreateSolidFill(color.ToArgb(), out var brush);
            NativeMethods.GdipFillEllipse(graphics, brush, outerRect.X, outerRect.Y, outerRect.Width, outerRect.Height);
            NativeMethods.GdipDeleteBrush(brush);
        }
    }

    // ── Helper: Add rounded rect arcs to a path ──

    internal static bool TryGetFillBounds(float x, float y, float w, float h, out GpRectF rect)
    {
        rect = default;
        if (w <= 0 || h <= 0)
            return false;

        rect = new GpRectF
        {
            X = x,
            Y = y,
            Width = w,
            Height = h,
        };
        return true;
    }

    internal static bool TryInsetFillBounds(GpRectF outerRect, float inset, out GpRectF innerRect)
    {
        innerRect = default;
        if (inset < 0)
            inset = 0;

        float width = outerRect.Width - inset * 2;
        float height = outerRect.Height - inset * 2;
        if (width <= 0 || height <= 0)
            return false;

        innerRect = new GpRectF
        {
            X = outerRect.X + inset,
            Y = outerRect.Y + inset,
            Width = width,
            Height = height,
        };
        return true;
    }

    internal static float ClampCornerRadius(float radius, float width, float height)
    {
        if (radius <= 0 || width <= 0 || height <= 0)
            return 0;

        return Math.Min(radius, Math.Min(width, height) / 2f);
    }

    internal static void FillRoundedRectSides(
        IntPtr graphics,
        float x,
        float y,
        float w,
        float h,
        float radius,
        Color color,
        bool roundLeft,
        bool roundRight
    )
    {
        if (!TryGetFillBounds(x, y, w, h, out var rect))
            return;

        if (roundLeft && roundRight)
        {
            FillRoundedRect(graphics, rect.X, rect.Y, rect.Width, rect.Height, radius, color);
            return;
        }

        if (!roundLeft && !roundRight)
        {
            FillRectangle(graphics, rect.X, rect.Y, rect.Width, rect.Height, color);
            return;
        }

        SetVectorGeometry(graphics);
        NativeMethods.GdipCreateSolidFill(color.ToArgb(), out var brush);
        NativeMethods.GdipCreatePath(0, out var path);
        AddRoundedRectToPath(path, rect.X, rect.Y, rect.Width, rect.Height, radius, roundLeft, roundRight);
        NativeMethods.GdipFillPath(graphics, brush, path);
        NativeMethods.GdipDeletePath(path);
        NativeMethods.GdipDeleteBrush(brush);
    }

    internal static void AddRoundedRectToPath(IntPtr path, float x, float y, float w, float h, float r)
    {
        AddRoundedRectToPath(path, x, y, w, h, r, roundLeft: true, roundRight: true);
    }

    internal static void AddRoundedRectToPath(
        IntPtr path,
        float x,
        float y,
        float w,
        float h,
        float r,
        bool roundLeft,
        bool roundRight
    )
    {
        r = ClampCornerRadius(r, w, h);
        if (r <= 0)
        {
            NativeMethods.GdipAddPathLine(path, x, y, x + w, y);
            NativeMethods.GdipAddPathLine(path, x + w, y, x + w, y + h);
            NativeMethods.GdipAddPathLine(path, x + w, y + h, x, y + h);
            NativeMethods.GdipClosePathFigure(path);
            return;
        }

        float d = r * 2;
        if (roundLeft)
            NativeMethods.GdipAddPathArc(path, x, y, d, d, 180, 90);
        else
            NativeMethods.GdipAddPathLine(path, x, y, x + r, y);

        if (roundRight)
            NativeMethods.GdipAddPathArc(path, x + w - d, y, d, d, 270, 90);
        else
            NativeMethods.GdipAddPathLine(path, x + w, y, x + w, y);

        if (roundRight)
            NativeMethods.GdipAddPathArc(path, x + w - d, y + h - d, d, d, 0, 90);
        else
            NativeMethods.GdipAddPathLine(path, x + w, y, x + w, y + h);

        if (roundLeft)
            NativeMethods.GdipAddPathArc(path, x, y + h - d, d, d, 90, 90);
        else
        {
            NativeMethods.GdipAddPathLine(path, x + w, y + h, x, y + h);
            NativeMethods.GdipAddPathLine(path, x, y + h, x, y);
        }

        NativeMethods.GdipClosePathFigure(path);
    }

    internal static void FillRoundedRectTopBottom(
        IntPtr graphics,
        float x,
        float y,
        float w,
        float h,
        float radius,
        Color color,
        bool roundTop,
        bool roundBottom
    )
    {
        if (!TryGetFillBounds(x, y, w, h, out var rect))
            return;

        if (roundTop && roundBottom)
        {
            FillRoundedRect(graphics, rect.X, rect.Y, rect.Width, rect.Height, radius, color);
            return;
        }

        if (!roundTop && !roundBottom)
        {
            FillRectangle(graphics, rect.X, rect.Y, rect.Width, rect.Height, color);
            return;
        }

        SetVectorGeometry(graphics);
        NativeMethods.GdipCreateSolidFill(color.ToArgb(), out var brush);
        NativeMethods.GdipCreatePath(0, out var path);
        AddRoundedRectToPathTopBottom(path, rect.X, rect.Y, rect.Width, rect.Height, radius, roundTop, roundBottom);
        NativeMethods.GdipFillPath(graphics, brush, path);
        NativeMethods.GdipDeletePath(path);
        NativeMethods.GdipDeleteBrush(brush);
    }

    internal static void AddRoundedRectToPathTopBottom(
        IntPtr path,
        float x,
        float y,
        float w,
        float h,
        float r,
        bool roundTop,
        bool roundBottom
    )
    {
        r = ClampCornerRadius(r, w, h);
        if (r <= 0)
        {
            NativeMethods.GdipAddPathLine(path, x, y, x + w, y);
            NativeMethods.GdipAddPathLine(path, x + w, y, x + w, y + h);
            NativeMethods.GdipAddPathLine(path, x + w, y + h, x, y + h);
            NativeMethods.GdipClosePathFigure(path);
            return;
        }

        float d = r * 2;
        if (roundTop)
        {
            NativeMethods.GdipAddPathArc(path, x, y, d, d, 180, 90);
            NativeMethods.GdipAddPathArc(path, x + w - d, y, d, d, 270, 90);
        }
        else
        {
            NativeMethods.GdipAddPathLine(path, x, y, x + w, y);
        }

        if (roundBottom)
        {
            NativeMethods.GdipAddPathArc(path, x + w - d, y + h - d, d, d, 0, 90);
            NativeMethods.GdipAddPathArc(path, x, y + h - d, d, d, 90, 90);
        }
        else
        {
            NativeMethods.GdipAddPathLine(path, x + w, y + h, x, y + h);
            NativeMethods.GdipAddPathLine(path, x, y + h, x, y);
        }

        NativeMethods.GdipClosePathFigure(path);
    }

    private static void SetPixelGeometry(IntPtr graphics)
    {
        NativeMethods.GdipSetSmoothingMode(graphics, NativeConstants.SmoothingModeNone);
        NativeMethods.GdipSetPixelOffsetMode(graphics, NativeConstants.PixelOffsetModeNone);
    }

    private static void SetVectorGeometry(IntPtr graphics)
    {
        NativeMethods.GdipSetSmoothingMode(graphics, NativeConstants.SmoothingModeAntiAlias);
        NativeMethods.GdipSetPixelOffsetMode(graphics, NativeConstants.PixelOffsetModeHalf);
    }

    private static void FillRectangleRing(IntPtr graphics, GpRectF outerRect, GpRectF innerRect, Color color)
    {
        NativeMethods.GdipCreateSolidFill(color.ToArgb(), out var brush);
        NativeMethods.GdipCreatePath(0, out var outerPath);
        NativeMethods.GdipCreatePath(0, out var innerPath);
        AddRoundedRectToPath(outerPath, outerRect.X, outerRect.Y, outerRect.Width, outerRect.Height, 0);
        AddRoundedRectToPath(innerPath, innerRect.X, innerRect.Y, innerRect.Width, innerRect.Height, 0);

        var state = SaveState(graphics);
        NativeMethods.GdipSetClipPath(graphics, outerPath, NativeConstants.CombineModeReplace);
        NativeMethods.GdipSetClipPath(graphics, innerPath, NativeConstants.CombineModeExclude);
        NativeMethods.GdipFillRectangle(graphics, brush, outerRect.X, outerRect.Y, outerRect.Width, outerRect.Height);
        RestoreState(graphics, state);

        NativeMethods.GdipDeletePath(innerPath);
        NativeMethods.GdipDeletePath(outerPath);
        NativeMethods.GdipDeleteBrush(brush);
    }

    private static void FillRoundedRectRing(
        IntPtr graphics,
        GpRectF outerRect,
        float outerRadius,
        GpRectF innerRect,
        float innerRadius,
        Color color
    )
    {
        NativeMethods.GdipCreateSolidFill(color.ToArgb(), out var brush);
        NativeMethods.GdipCreatePath(0, out var outerPath);
        NativeMethods.GdipCreatePath(0, out var innerPath);
        AddRoundedRectToPath(outerPath, outerRect.X, outerRect.Y, outerRect.Width, outerRect.Height, outerRadius);
        AddRoundedRectToPath(innerPath, innerRect.X, innerRect.Y, innerRect.Width, innerRect.Height, innerRadius);

        var state = SaveState(graphics);
        NativeMethods.GdipSetClipPath(graphics, outerPath, NativeConstants.CombineModeReplace);
        NativeMethods.GdipSetClipPath(graphics, innerPath, NativeConstants.CombineModeExclude);
        NativeMethods.GdipFillPath(graphics, brush, outerPath);
        RestoreState(graphics, state);

        NativeMethods.GdipDeletePath(innerPath);
        NativeMethods.GdipDeletePath(outerPath);
        NativeMethods.GdipDeleteBrush(brush);
    }

    private static void FillEllipseRing(IntPtr graphics, GpRectF outerRect, GpRectF innerRect, Color color)
    {
        NativeMethods.GdipCreateSolidFill(color.ToArgb(), out var brush);
        NativeMethods.GdipCreatePath(0, out var outerPath);
        NativeMethods.GdipCreatePath(0, out var innerPath);
        NativeMethods.GdipAddPathEllipse(outerPath, outerRect.X, outerRect.Y, outerRect.Width, outerRect.Height);
        NativeMethods.GdipAddPathEllipse(innerPath, innerRect.X, innerRect.Y, innerRect.Width, innerRect.Height);

        var state = SaveState(graphics);
        NativeMethods.GdipSetClipPath(graphics, outerPath, NativeConstants.CombineModeReplace);
        NativeMethods.GdipSetClipPath(graphics, innerPath, NativeConstants.CombineModeExclude);
        NativeMethods.GdipFillPath(graphics, brush, outerPath);
        RestoreState(graphics, state);

        NativeMethods.GdipDeletePath(innerPath);
        NativeMethods.GdipDeletePath(outerPath);
        NativeMethods.GdipDeleteBrush(brush);
    }

    // ── Graphics state ──

    public static uint SaveState(IntPtr graphics)
    {
        NativeMethods.GdipSaveGraphics(graphics, out var state);
        return state;
    }

    public static void RestoreState(IntPtr graphics, uint state) => NativeMethods.GdipRestoreGraphics(graphics, state);

    public static void SetClip(IntPtr graphics, int x, int y, int w, int h) =>
        NativeMethods.GdipSetClipRectI(graphics, x, y, w, h, 0);

    public static void SetRoundedClip(IntPtr graphics, float x, float y, float w, float h, float radius)
    {
        if (!TryGetFillBounds(x, y, w, h, out var rect))
            return;

        NativeMethods.GdipCreatePath(0, out var path);
        AddRoundedRectToPath(path, rect.X, rect.Y, rect.Width, rect.Height, radius);
        NativeMethods.GdipSetClipPath(graphics, path, NativeConstants.CombineModeReplace);
        NativeMethods.GdipDeletePath(path);
    }

    public static void ResetClip(IntPtr graphics) => NativeMethods.GdipResetClip(graphics);
}

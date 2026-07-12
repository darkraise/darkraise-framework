namespace Darkraise.Win32UI.Legacy.Graphics;

using Darkraise.Win32UI.Legacy.Core;

/// <summary>
/// <see cref="IDrawingContext"/> implementation backed by GDI+.
/// Wraps an <c>IntPtr</c> GDI+ graphics handle and delegates to <see cref="GdiPlusRenderer"/>.
/// </summary>
internal sealed class GdiPlusDrawingContext : IDrawingContext
{
    private IntPtr _graphics;
    private readonly Stack<float> _opacityStack = [];
    private float _effectiveOpacity = 1f;

    public GdiPlusDrawingContext(IntPtr hdc)
    {
        _graphics = GdiPlusRenderer.CreateGraphicsFromHdc(hdc);
    }

    private Color ApplyOpacity(Color color)
    {
        if (_effectiveOpacity >= 1f)
            return color;
        return new Color(color.R, color.G, color.B, (byte)(color.A * _effectiveOpacity));
    }

    // ── Fill operations ──

    public void FillRectangle(float x, float y, float w, float h, Color color) =>
        GdiPlusRenderer.FillRectangle(_graphics, x, y, w, h, ApplyOpacity(color));

    public void FillRoundedRect(float x, float y, float w, float h, float radius, Color color) =>
        GdiPlusRenderer.FillRoundedRect(_graphics, x, y, w, h, radius, ApplyOpacity(color));

    public void FillRoundedRectWithBorder(
        float x,
        float y,
        float w,
        float h,
        float radius,
        Color background,
        Color border,
        float borderWidth = 1f
    ) =>
        GdiPlusRenderer.FillRoundedRectWithBorder(
            _graphics,
            x,
            y,
            w,
            h,
            radius,
            ApplyOpacity(background),
            ApplyOpacity(border),
            borderWidth
        );

    public void FillEllipse(float x, float y, float w, float h, Color color) =>
        GdiPlusRenderer.FillEllipse(_graphics, x, y, w, h, ApplyOpacity(color));

    // ── Stroke operations ──

    public void DrawRectangle(float x, float y, float w, float h, Color color, float thickness = 1f) =>
        GdiPlusRenderer.DrawRectangle(_graphics, x, y, w, h, ApplyOpacity(color), thickness);

    public void DrawRoundedRect(float x, float y, float w, float h, float radius, Color color, float thickness = 1f) =>
        GdiPlusRenderer.DrawRoundedRect(_graphics, x, y, w, h, radius, ApplyOpacity(color), thickness);

    public void DrawLine(float x1, float y1, float x2, float y2, Color color, float thickness = 1f) =>
        GdiPlusRenderer.DrawLine(_graphics, x1, y1, x2, y2, ApplyOpacity(color), thickness);

    public void DrawEllipse(float x, float y, float w, float h, Color color, float thickness = 1f) =>
        GdiPlusRenderer.DrawEllipse(_graphics, x, y, w, h, ApplyOpacity(color), thickness);

    // ── Text ──

    public void DrawText(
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
        int vAlign = 0,
        bool wordWrap = false,
        bool trim = false
    ) =>
        // GDI+ backend has no ellipsis-trimming plumbing; trim is accepted for interface
        // conformance and ignored, matching this backend's existing wordWrap no-op.
        GdiPlusRenderer.DrawText(
            _graphics,
            text,
            fontFamily,
            fontSize,
            fontStyle,
            ApplyOpacity(color),
            x,
            y,
            w,
            h,
            hAlign,
            vAlign
        );

    public (float Width, float Height) MeasureText(
        string text,
        string fontFamily,
        float fontSize,
        int fontStyle,
        float maxWidth = 10000f,
        bool wordWrap = false
    ) => GdiPlusRenderer.MeasureText(_graphics, text, fontFamily, fontSize, fontStyle, maxWidth);

    // ── Paths ──

    public IPathBuilder CreatePath() => new GdiPlusPathBuilder();

    public void FillPath(IPathBuilder path, Color color)
    {
        var c = ApplyOpacity(color);
        NativeMethods.GdipCreateSolidFill(c.ToArgb(), out var brush);
        NativeMethods.GdipFillPath(_graphics, brush, path.NativeHandle);
        NativeMethods.GdipDeleteBrush(brush);
    }

    public void StrokePath(IPathBuilder path, Color color, float thickness = 1f, int lineCap = 0, int lineJoin = 0)
    {
        NativeMethods.GdipCreatePen1(ApplyOpacity(color).ToArgb(), thickness, NativeConstants.UnitPixel, out var pen);
        if (lineCap != 0)
            NativeMethods.GdipSetPenLineCap197819(pen, lineCap, lineCap, 0);
        if (lineJoin != 0)
            NativeMethods.GdipSetPenLineJoin(pen, lineJoin);
        NativeMethods.GdipDrawPath(_graphics, pen, path.NativeHandle);
        NativeMethods.GdipDeletePen(pen);
    }

    // ── State management ──

    public uint SaveState() => GdiPlusRenderer.SaveState(_graphics);

    public void RestoreState(uint state) => GdiPlusRenderer.RestoreState(_graphics, state);

    public void SetClip(int x, int y, int w, int h) => GdiPlusRenderer.SetClip(_graphics, x, y, w, h);

    public void ResetClip() => GdiPlusRenderer.ResetClip(_graphics);

    // ── Transforms ──

    public void Translate(float dx, float dy) => NativeMethods.GdipTranslateWorldTransform(_graphics, dx, dy, 0);

    public void Scale(float sx, float sy) => NativeMethods.GdipScaleWorldTransform(_graphics, sx, sy, 0);

    public void Rotate(float angle) => NativeMethods.GdipRotateWorldTransform(_graphics, angle, 0);

    public void ResetTransform() => NativeMethods.GdipResetWorldTransform(_graphics);

    // GDI+ composes world transforms in local space (Prepend order), so callers
    // pivot in local coordinates directly and do not need a world mapping here.
    public (float X, float Y) TransformPoint(float x, float y) => (x, y);

    // ── Selective corner rounding ──

    public void FillRoundedRectSides(
        float x,
        float y,
        float w,
        float h,
        float radius,
        Color color,
        bool roundLeft,
        bool roundRight
    ) => GdiPlusRenderer.FillRoundedRectSides(_graphics, x, y, w, h, radius, ApplyOpacity(color), roundLeft, roundRight);

    public void FillRoundedRectTopBottom(
        float x,
        float y,
        float w,
        float h,
        float radius,
        Color color,
        bool roundTop,
        bool roundBottom
    ) => GdiPlusRenderer.FillRoundedRectTopBottom(_graphics, x, y, w, h, radius, ApplyOpacity(color), roundTop, roundBottom);

    // ── Clip with path ──

    public void SetClipPath(IPathBuilder path) =>
        NativeMethods.GdipSetClipPath(_graphics, path.NativeHandle, NativeConstants.CombineModeReplace);

    // ── Opacity layers ──

    // GDI+ has no native opacity layer — we pre-multiply alpha into every color.
    public void PushOpacity(float opacity)
    {
        _opacityStack.Push(_effectiveOpacity);
        _effectiveOpacity *= opacity;
    }

    public void PopOpacity()
    {
        if (_opacityStack.Count > 0)
            _effectiveOpacity = _opacityStack.Pop();
    }

    // ── Box shadow ──

    public void DrawBoxShadow(float x, float y, float w, float h, float radius, BoxShadow shadow)
    {
        if (shadow.IsNone || shadow.Inset)
            return;

        const int layers = 5;
        float blur = shadow.BlurRadius;
        float spread = shadow.SpreadRadius;
        float ox = shadow.OffsetX;
        float oy = shadow.OffsetY;
        byte baseAlpha = shadow.Color.A;

        for (int i = layers; i >= 1; i--)
        {
            float expand = spread + blur * i / layers;
            byte alpha = (byte)(baseAlpha * i / (layers * 2));
            var color = new Color(shadow.Color.R, shadow.Color.G, shadow.Color.B, alpha);
            FillRoundedRect(x + ox - expand, y + oy - expand, w + expand * 2, h + expand * 2, radius + expand, color);
        }
    }

    /// <summary>Raw GDI+ graphics handle. Used only for backward-compat during migration.</summary>
    internal IntPtr GraphicsHandle => _graphics;

    public void Dispose()
    {
        if (_graphics != IntPtr.Zero)
        {
            GdiPlusRenderer.DeleteGraphics(_graphics);
            _graphics = IntPtr.Zero;
        }
    }
}

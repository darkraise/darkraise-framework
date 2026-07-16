namespace Darkraise.Win32UI.Controls;

using System.Collections.Generic;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Mouse-drawn signature capture — mirrors the web template's <c>&lt;SignaturePad&gt;</c>. Captures
/// mouse drags as poly-lines on an always-light pad, drawn with a configurable <see cref="StrokeColor"/>
/// ink (a dark default so it stays visible on the white pad in any theme). <see cref="ExportPng"/>
/// rasterizes the result to a PNG; <see cref="Clear"/>/<see cref="Undo"/> manage the strokes.
/// </summary>
public class SignaturePad : Control
{
    private readonly List<List<(int X, int Y)>> _strokes = [];
    private List<(int X, int Y)>? _current;

    public SignaturePad()
    {
        UsesBoxModel = true;
        Focusable = true;
        Cursor = CursorType.Cross; // a crosshair reads as "draw here", unlike the text I-beam
    }

    // A dark ink, fixed independent of the theme: the pad is always light, so a theme-following
    // foreground (near-white in dark mode) would be invisible. Callers can override per-signature.
    [ThemeExempt(
        "media-motion.md:287: ink is 'near-black strokes (fixed dark ink independent of theme)' — a theme "
            + "foreground would be invisible on the always-light pad; overridable via the public StrokeColor property"
    )]
    private Color _strokeColor = new(23, 23, 23);
    public Color StrokeColor
    {
        get => _strokeColor;
        set
        {
            if (_strokeColor == value)
                return;
            _strokeColor = value;
            Invalidate();
        }
    }

    [ThemeExempt(
        "media-motion.md:279: the pad is 'an always-light writing surface' for export parity (the exported PNG "
            + "matches what the user saw) and dark-theme ink visibility; overridable via the public PadColor property"
    )]
    private Color _padColor = new(255, 255, 255);

    /// <summary>The pad's fill, always a light surface regardless of theme. Default white.</summary>
    public Color PadColor
    {
        get => _padColor;
        set
        {
            if (_padColor == value)
                return;
            _padColor = value;
            InvalidateBoxStyle();
        }
    }

    private float _strokeWidth = 2.5f;
    public float StrokeWidth
    {
        get => _strokeWidth;
        set
        {
            value = System.Math.Max(0.5f, value);
            if (_strokeWidth == value)
                return;
            _strokeWidth = value;
            Invalidate();
        }
    }

    /// <summary>True when nothing has been drawn yet.</summary>
    public bool IsEmpty => _strokes.Count == 0 && _current is null;

    private bool _hasError;

    /// <summary>
    /// media-motion.md SignaturePad Invalid row: 1px <c>Destructive</c> border and a destructive
    /// keyboard halo; clears the moment ink starts ("clears on first stroke"). The 12px message
    /// below the action row belongs to the composing form, never the pad.
    /// </summary>
    public bool HasError
    {
        get => _hasError;
        set
        {
            if (_hasError == value)
                return;
            _hasError = value;
            InvalidateBoxStyle(animate: false); // error border/halo snaps, §6 Invalid row
        }
    }

    /// <summary>Raised whenever the strokes change (a stroke finishes, undo, or clear).</summary>
    public event System.Action? Changed;

    public void Clear()
    {
        if (IsEmpty)
            return;
        _strokes.Clear();
        _current = null;
        Invalidate();
        Changed?.Invoke();
    }

    /// <summary>Remove the most recent completed stroke.</summary>
    public void Undo()
    {
        if (_strokes.Count == 0)
            return;
        _strokes.RemoveAt(_strokes.Count - 1);
        Invalidate();
        Changed?.Invoke();
    }

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = _padColor,
            BorderColor = _hasError ? Tokens.Destructive.Base : Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = IsFocusVisible
                ? _hasError
                    ? FocusRing.ForColorSet(Tokens, Tokens.Destructive)
                    : FocusRing.Default(Tokens)
                : null,
        };

    private const int VkBack = 0x08;
    private const int VkControl = 0x11;
    private const int VkDelete = 0x2E;
    private const int VkZ = 0x5A;

    // media-motion SignaturePad keyboard (M-16 slice): Ctrl+Z undoes the last stroke,
    // Delete/Backspace clear the pad. The control was a silent tab stop before this.
    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        return OnKeyDown(keyCode, (NativeMethods.GetKeyState(VkControl) & 0x8000) != 0);
    }

    /// <summary>Test seam mirroring Slider's explicit-modifier overload: <c>GetKeyState</c> reads
    /// the real keyboard, which a headless test can't hold down.</summary>
    internal bool OnKeyDown(int keyCode, bool ctrl)
    {
        if (keyCode == VkZ && ctrl)
        {
            Undo();
            return true;
        }
        if (keyCode is VkDelete or VkBack)
        {
            Clear();
            return true;
        }
        return false;
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // The renderer does NOT auto-clip a host's own OnPaintContent drawing (ClipChildren only clips
        // child controls), so clip to the rounded pad — ink that runs to the edge stays inside it.
        var st = ctx.SaveState();
        ctx.SetClipRoundedRect(
            contentArea.X,
            contentArea.Y,
            contentArea.Width,
            contentArea.Height,
            new CornerRadius(Tokens.RadiusMd)
        );
        foreach (var stroke in _strokes)
            DrawStroke(ctx, stroke);
        if (_current is not null)
            DrawStroke(ctx, _current);
        ctx.RestoreState(st);
    }

    // Keep recorded points inside the pad: with mouse capture, moves keep firing past the edge, so an
    // unclamped point would draw (and export) beyond the control.
    private (int X, int Y) ClampToPad(int x, int y) =>
        (System.Math.Clamp(x, 0, System.Math.Max(0, Width)), System.Math.Clamp(y, 0, System.Math.Max(0, Height)));

    private void DrawStroke(IDrawingContext ctx, List<(int X, int Y)> stroke)
    {
        if (stroke.Count == 1)
        {
            var p = stroke[0];
            ctx.FillEllipse(p.X - _strokeWidth / 2f, p.Y - _strokeWidth / 2f, _strokeWidth, _strokeWidth, _strokeColor);
            return;
        }
        for (int i = 1; i < stroke.Count; i++)
            ctx.DrawLine(stroke[i - 1].X, stroke[i - 1].Y, stroke[i].X, stroke[i].Y, _strokeColor, _strokeWidth);
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;
        HasError = false; // "clears on first stroke" — the moment ink starts
        _current = [ClampToPad(x, y)];
        // Capture so a stroke that runs past the pad edge keeps recording, instead of being chorded
        // across the gap when the pointer leaves and re-enters the control.
        if (IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
        Invalidate();
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (_current is null || !IsPressed)
            return;
        _current.Add(ClampToPad(x, y));
        Invalidate();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left)
            return;
        if (IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
        if (_current is null)
            return;
        bool committed = _current.Count > 1; // a bare click without a drag leaves no mark
        if (committed)
            _strokes.Add(_current);
        _current = null;
        Invalidate();
        if (committed)
            Changed?.Invoke();
    }

    private const int MaxExportDimension = 8192;

    /// <summary>Rasterize the signature (pad fill + strokes) to PNG bytes at the control's pixel size.</summary>
    public byte[] ExportPng()
    {
        int w = System.Math.Clamp(Width, 1, MaxExportDimension);
        int h = System.Math.Clamp(Height, 1, MaxExportDimension);
        return PngEncoder.EncodeRgb(Rasterize(w, h), w, h);
    }

    /// <summary>Export the signature and write it to <paramref name="path"/> as a PNG file.</summary>
    public void SavePng(string path) => System.IO.File.WriteAllBytes(path, ExportPng());

    // Software-rasterize the strokes onto an RGB buffer (pad fill + anti-aliased capsule strokes), so
    // export works headlessly without a window or GPU surface.
    internal byte[] Rasterize(int w, int h)
    {
        var buf = new byte[w * h * 3];
        for (int i = 0; i < w * h; i++)
        {
            buf[i * 3] = _padColor.R;
            buf[i * 3 + 1] = _padColor.G;
            buf[i * 3 + 2] = _padColor.B;
        }
        foreach (var stroke in _strokes)
            RasterizeStroke(buf, w, h, stroke);
        if (_current is not null)
            RasterizeStroke(buf, w, h, _current);
        return buf;
    }

    // Build one max-coverage mask for the whole stroke, then composite once. Accumulating per-segment
    // and blending each would double-darken the anti-aliased edges at every vertex/join.
    private void RasterizeStroke(byte[] buf, int w, int h, List<(int X, int Y)> stroke)
    {
        float r = _strokeWidth / 2f;
        float pad = r + 1f;

        int minX = w,
            minY = h,
            maxX = -1,
            maxY = -1;
        foreach (var p in stroke)
        {
            minX = System.Math.Min(minX, (int)System.MathF.Floor(p.X - pad));
            minY = System.Math.Min(minY, (int)System.MathF.Floor(p.Y - pad));
            maxX = System.Math.Max(maxX, (int)System.MathF.Ceiling(p.X + pad));
            maxY = System.Math.Max(maxY, (int)System.MathF.Ceiling(p.Y + pad));
        }
        minX = System.Math.Max(0, minX);
        minY = System.Math.Max(0, minY);
        maxX = System.Math.Min(w - 1, maxX);
        maxY = System.Math.Min(h - 1, maxY);
        if (maxX < minX || maxY < minY)
            return;

        int bw = maxX - minX + 1,
            bh = maxY - minY + 1;
        var cov = new float[bw * bh];

        if (stroke.Count == 1)
            Accumulate(cov, bw, bh, minX, minY, stroke[0].X, stroke[0].Y, stroke[0].X, stroke[0].Y, r);
        else
            for (int i = 1; i < stroke.Count; i++)
                Accumulate(cov, bw, bh, minX, minY, stroke[i - 1].X, stroke[i - 1].Y, stroke[i].X, stroke[i].Y, r);

        float alpha = _strokeColor.A / 255f;
        for (int by = 0; by < bh; by++)
        for (int bx = 0; bx < bw; bx++)
        {
            float c = cov[by * bw + bx] * alpha;
            if (c <= 0f)
                continue;
            int idx = ((minY + by) * w + (minX + bx)) * 3;
            buf[idx] = (byte)(_strokeColor.R * c + buf[idx] * (1 - c) + 0.5f);
            buf[idx + 1] = (byte)(_strokeColor.G * c + buf[idx + 1] * (1 - c) + 0.5f);
            buf[idx + 2] = (byte)(_strokeColor.B * c + buf[idx + 2] * (1 - c) + 0.5f);
        }
    }

    // Anti-aliased capsule: coverage = clamp(r + 0.5 - distToSegment); take the max into the mask.
    private static void Accumulate(float[] cov, int bw, int bh, int ox, int oy, float x0, float y0, float x1, float y1, float r)
    {
        int sMinX = System.Math.Max(0, (int)System.MathF.Floor(System.Math.Min(x0, x1) - r - 1) - ox);
        int sMaxX = System.Math.Min(bw - 1, (int)System.MathF.Ceiling(System.Math.Max(x0, x1) + r + 1) - ox);
        int sMinY = System.Math.Max(0, (int)System.MathF.Floor(System.Math.Min(y0, y1) - r - 1) - oy);
        int sMaxY = System.Math.Min(bh - 1, (int)System.MathF.Ceiling(System.Math.Max(y0, y1) + r + 1) - oy);

        float dx = x1 - x0,
            dy = y1 - y0;
        float lenSq = dx * dx + dy * dy;

        for (int by = sMinY; by <= sMaxY; by++)
        for (int bx = sMinX; bx <= sMaxX; bx++)
        {
            float px = ox + bx,
                py = oy + by;
            float t = lenSq <= 0f ? 0f : System.Math.Clamp(((px - x0) * dx + (py - y0) * dy) / lenSq, 0f, 1f);
            float ndx = px - (x0 + t * dx);
            float ndy = py - (y0 + t * dy);
            float dist = System.MathF.Sqrt(ndx * ndx + ndy * ndy);
            float c = System.Math.Clamp(r + 0.5f - dist, 0f, 1f);
            int idx = by * bw + bx;
            if (c > cov[idx])
                cov[idx] = c;
        }
    }

    internal void PaintContentForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    internal IReadOnlyList<(int X, int Y)>? LastStrokeForTest => _strokes.Count > 0 ? _strokes[^1] : null;

    internal byte[] RasterizeForTest(int w, int h) => Rasterize(w, h);

    internal void AddStrokeForTest(params (int X, int Y)[] points)
    {
        if (points.Length == 0)
            return;
        _strokes.Add([.. points]);
        Invalidate();
        Changed?.Invoke();
    }
}

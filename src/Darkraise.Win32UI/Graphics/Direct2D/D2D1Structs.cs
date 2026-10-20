namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;

// ── Basic geometry types ──

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_POINT_2F
{
    public float X,
        Y;

    public D2D1_POINT_2F(float x, float y)
    {
        X = x;
        Y = y;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_SIZE_F
{
    public float Width,
        Height;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_SIZE_U
{
    public uint Width,
        Height;

    public D2D1_SIZE_U(uint w, uint h)
    {
        Width = w;
        Height = h;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_RECT_F
{
    public float Left,
        Top,
        Right,
        Bottom;

    public D2D1_RECT_F(float l, float t, float r, float b)
    {
        Left = l;
        Top = t;
        Right = r;
        Bottom = b;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_ROUNDED_RECT
{
    public D2D1_RECT_F Rect;
    public float RadiusX,
        RadiusY;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_ELLIPSE
{
    public D2D1_POINT_2F Point;
    public float RadiusX,
        RadiusY;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_COLOR_F
{
    public float R,
        G,
        B,
        A;

    public D2D1_COLOR_F(float r, float g, float b, float a = 1f)
    {
        R = r;
        G = g;
        B = b;
        A = a;
    }

    /// Convert from our Color type (byte RGBA) to D2D1_COLOR_F (float RGBA)
    public static D2D1_COLOR_F FromColor(Darkraise.Win32UI.Graphics.Color color) =>
        new(color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f);
}

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_MATRIX_3X2_F
{
    public float M11,
        M12,
        M21,
        M22,
        M31,
        M32;

    public static D2D1_MATRIX_3X2_F Identity => new() { M11 = 1f, M22 = 1f };

    public static D2D1_MATRIX_3X2_F Translation(float x, float y) =>
        new()
        {
            M11 = 1f,
            M22 = 1f,
            M31 = x,
            M32 = y,
        };

    public static D2D1_MATRIX_3X2_F Scaling(float sx, float sy) => new() { M11 = sx, M22 = sy };

    public static D2D1_MATRIX_3X2_F Rotation(float angle)
    {
        float rad = angle * MathF.PI / 180f;
        float cos = MathF.Cos(rad);
        float sin = MathF.Sin(rad);
        return new()
        {
            M11 = cos,
            M12 = sin,
            M21 = -sin,
            M22 = cos,
        };
    }

    public static D2D1_MATRIX_3X2_F Multiply(D2D1_MATRIX_3X2_F a, D2D1_MATRIX_3X2_F b) =>
        new()
        {
            M11 = a.M11 * b.M11 + a.M12 * b.M21,
            M12 = a.M11 * b.M12 + a.M12 * b.M22,
            M21 = a.M21 * b.M11 + a.M22 * b.M21,
            M22 = a.M21 * b.M12 + a.M22 * b.M22,
            M31 = a.M31 * b.M11 + a.M32 * b.M21 + b.M31,
            M32 = a.M31 * b.M12 + a.M32 * b.M22 + b.M32,
        };
}

// ── Render target properties ──

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_RENDER_TARGET_PROPERTIES
{
    public D2D1_RENDER_TARGET_TYPE Type;
    public D2D1_PIXEL_FORMAT PixelFormat;
    public float DpiX,
        DpiY;
    public D2D1_RENDER_TARGET_USAGE Usage;
    public D2D1_FEATURE_LEVEL MinLevel;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_PIXEL_FORMAT
{
    public uint Format; // DXGI_FORMAT
    public D2D1_ALPHA_MODE AlphaMode;
}

// ── Bitmap snapshot types (used by the backdrop-blur path) ──

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_POINT_2U
{
    public uint X,
        Y;

    public D2D1_POINT_2U(uint x, uint y)
    {
        X = x;
        Y = y;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_RECT_U
{
    public uint Left,
        Top,
        Right,
        Bottom;

    public D2D1_RECT_U(uint l, uint t, uint r, uint b)
    {
        Left = l;
        Top = t;
        Right = r;
        Bottom = b;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_BITMAP_PROPERTIES
{
    public D2D1_PIXEL_FORMAT PixelFormat;
    public float DpiX;
    public float DpiY;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_BITMAP_BRUSH_PROPERTIES
{
    public uint ExtendModeX; // D2D1_EXTEND_MODE
    public uint ExtendModeY; // D2D1_EXTEND_MODE
    public uint InterpolationMode; // D2D1_BITMAP_INTERPOLATION_MODE
}

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_HWND_RENDER_TARGET_PROPERTIES
{
    public IntPtr Hwnd;
    public D2D1_SIZE_U PixelSize;
    public D2D1_PRESENT_OPTIONS PresentOptions;
}

// ── Path/geometry types ──

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_ARC_SEGMENT
{
    public D2D1_POINT_2F Point;
    public D2D1_SIZE_F Size;
    public float RotationAngle;
    public D2D1_SWEEP_DIRECTION SweepDirection;
    public D2D1_ARC_SIZE ArcSize;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_BEZIER_SEGMENT
{
    public D2D1_POINT_2F Point1,
        Point2,
        Point3;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_QUADRATIC_BEZIER_SEGMENT
{
    public D2D1_POINT_2F Point1,
        Point2;
}

// ── Gradient brush structs ──

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_GRADIENT_STOP
{
    public float Position;
    public D2D1_COLOR_F Color;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_LINEAR_GRADIENT_BRUSH_PROPERTIES
{
    public D2D1_POINT_2F StartPoint;
    public D2D1_POINT_2F EndPoint;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_RADIAL_GRADIENT_BRUSH_PROPERTIES
{
    public D2D1_POINT_2F Center;
    public D2D1_POINT_2F GradientOriginOffset;
    public float RadiusX;
    public float RadiusY;
}

// ── Stroke style ──

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_STROKE_STYLE_PROPERTIES
{
    public D2D1_CAP_STYLE StartCap;
    public D2D1_CAP_STYLE EndCap;
    public D2D1_CAP_STYLE DashCap;
    public D2D1_LINE_JOIN LineJoin;
    public float MiterLimit;
    public int DashStyle;
    public float DashOffset;
}

// ── Layer parameters ──

[StructLayout(LayoutKind.Sequential)]
internal struct D2D1_LAYER_PARAMETERS
{
    public D2D1_RECT_F ContentBounds;
    public IntPtr GeometricMask; // ID2D1Geometry*
    public D2D1_ANTIALIAS_MODE MaskAntialiasMode;
    public D2D1_MATRIX_3X2_F MaskTransform;
    public float Opacity;
    public IntPtr OpacityBrush; // ID2D1Brush*
    public D2D1_LAYER_OPTIONS LayerOptions;
}

// ── Enums ──

internal enum D2D1_FACTORY_TYPE
{
    SingleThreaded = 0,
    MultiThreaded = 1,
}

internal enum D2D1_RENDER_TARGET_TYPE
{
    Default = 0,
    Software = 1,
    Hardware = 2,
}

internal enum D2D1_PRESENT_OPTIONS
{
    None = 0,
    RetainContents = 1,
    Immediately = 2,
}

internal enum D2D1_ALPHA_MODE
{
    Unknown = 0,
    Premultiplied = 1,
    Straight = 2,
    Ignore = 3,
}

internal enum D2D1_RENDER_TARGET_USAGE
{
    None = 0,
    ForceBitmapRemoting = 1,
    GdiCompatible = 2,
}

internal enum D2D1_FEATURE_LEVEL
{
    Default = 0,
    Level9 = 0x9100,
    Level10 = 0xa000,
}

internal enum D2D1_ANTIALIAS_MODE
{
    PerPrimitive = 0,
    Aliased = 1,
}

internal enum D2D1_TEXT_ANTIALIAS_MODE
{
    Default = 0,
    ClearType = 1,
    Grayscale = 2,
    Aliased = 3,
}

internal enum D2D1_CAP_STYLE
{
    Flat = 0,
    Square = 1,
    Round = 2,
    Triangle = 3,
}

internal enum D2D1_LINE_JOIN
{
    Miter = 0,
    Bevel = 1,
    Round = 2,
    MiterOrBevel = 3,
}

internal enum D2D1_FIGURE_BEGIN
{
    Filled = 0,
    Hollow = 1,
}

internal enum D2D1_FIGURE_END
{
    Open = 0,
    Closed = 1,
}

internal enum D2D1_SWEEP_DIRECTION
{
    CounterClockwise = 0,
    Clockwise = 1,
}

internal enum D2D1_ARC_SIZE
{
    Small = 0,
    Large = 1,
}

internal enum D2D1_LAYER_OPTIONS
{
    None = 0,
    InitializeForClearType = 1,
}

internal enum D2D1_FILL_MODE
{
    Alternate = 0,
    Winding = 1,
}

internal enum D2D1_WINDOW_STATE
{
    None = 0,
    Occluded = 1,
}

// ── DXGI format constants ──

internal static class DxgiFormat
{
    public const uint Unknown = 0;
    public const uint B8G8R8A8_UNORM = 87;
}

// ── D2D error codes ──

internal static class D2DErrors
{
    public const int D2DERR_RECREATE_TARGET = unchecked((int)0x8899000C);

    /// <summary>
    /// Whether an <c>EndDraw</c> HRESULT means the render failed. Negative is the only failure range —
    /// <c>S_FALSE</c> is a success and must not discard a good render. Direct2D drops the whole batch,
    /// including the clear, when a draw fails, so an unchecked HRESULT turns a failed render into a
    /// plausible-looking blank image instead of an error.
    /// </summary>
    internal static bool RenderFailed(int hr) => hr < 0;
}

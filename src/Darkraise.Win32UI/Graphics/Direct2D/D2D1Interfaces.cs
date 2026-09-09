namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

// ────────────────────────────────────────────────────────────────
// ID2D1Resource — base for all D2D device-dependent resources
// Vtable after IUnknown(3): GetFactory
// ────────────────────────────────────────────────────────────────

[GeneratedComInterface]
[Guid("2cd90691-12e2-11dc-9fed-001143a055f9")]
internal partial interface ID2D1Resource
{
    [PreserveSig]
    void GetFactory(out IntPtr factory);
}

// ────────────────────────────────────────────────────────────────
// ID2D1Brush — base for all brush types
// Vtable after ID2D1Resource: SetOpacity, SetTransform, GetOpacity, GetTransform
// ────────────────────────────────────────────────────────────────

[GeneratedComInterface]
[Guid("2cd906a8-12e2-11dc-9fed-001143a055f9")]
internal partial interface ID2D1Brush : ID2D1Resource
{
    [PreserveSig]
    void SetOpacity(float opacity);

    [PreserveSig]
    void SetTransform(in D2D1_MATRIX_3X2_F transform);

    [PreserveSig]
    float GetOpacity();

    [PreserveSig]
    void GetTransform(out D2D1_MATRIX_3X2_F transform);
}

// ────────────────────────────────────────────────────────────────
// ID2D1SolidColorBrush — solid color fill brush
// Vtable after ID2D1Brush: SetColor, GetColor
// ────────────────────────────────────────────────────────────────

[GeneratedComInterface]
[Guid("2cd906a9-12e2-11dc-9fed-001143a055f9")]
internal partial interface ID2D1SolidColorBrush : ID2D1Brush
{
    [PreserveSig]
    void SetColor(in D2D1_COLOR_F color);

    [PreserveSig]
    D2D1_COLOR_F GetColor();
}

// ────────────────────────────────────────────────────────────────
// ID2D1StrokeStyle — describes stroke dash pattern, cap, and join
// Vtable after ID2D1Resource: GetStartCap..GetDashes (9 methods)
// ────────────────────────────────────────────────────────────────

[GeneratedComInterface]
[Guid("2cd9069d-12e2-11dc-9fed-001143a055f9")]
internal partial interface ID2D1StrokeStyle : ID2D1Resource
{
    [PreserveSig]
    D2D1_CAP_STYLE GetStartCap();

    [PreserveSig]
    D2D1_CAP_STYLE GetEndCap();

    [PreserveSig]
    D2D1_CAP_STYLE GetDashCap();

    [PreserveSig]
    float GetMiterLimit();

    [PreserveSig]
    D2D1_LINE_JOIN GetLineJoin();

    [PreserveSig]
    float GetDashOffset();

    [PreserveSig]
    int GetDashStyle();

    [PreserveSig]
    uint GetDashesCount();

    [PreserveSig]
    void GetDashes([MarshalAs(UnmanagedType.LPArray)] float[] dashes, uint dashesCount);
}

// ────────────────────────────────────────────────────────────────
// ID2D1Geometry — base for all geometry types
// Vtable after ID2D1Resource: GetBounds..Widen (11 methods)
// ────────────────────────────────────────────────────────────────

[GeneratedComInterface]
[Guid("2cd906a1-12e2-11dc-9fed-001143a055f9")]
internal partial interface ID2D1Geometry : ID2D1Resource
{
    [PreserveSig]
    int GetBounds(IntPtr worldTransform, out D2D1_RECT_F bounds);

    [PreserveSig]
    int GetWidenedBounds(
        float strokeWidth,
        IntPtr strokeStyle,
        IntPtr worldTransform,
        float flatteningTolerance,
        out D2D1_RECT_F bounds
    );

    [PreserveSig]
    int StrokeContainsPoint(
        D2D1_POINT_2F point,
        float strokeWidth,
        IntPtr strokeStyle,
        IntPtr worldTransform,
        float flatteningTolerance,
        [MarshalAs(UnmanagedType.Bool)] out bool contains
    );

    [PreserveSig]
    int FillContainsPoint(
        D2D1_POINT_2F point,
        IntPtr worldTransform,
        float flatteningTolerance,
        [MarshalAs(UnmanagedType.Bool)] out bool contains
    );

    [PreserveSig]
    int CompareWithGeometry(IntPtr inputGeometry, IntPtr inputGeometryTransform, float flatteningTolerance, out int relation);

    [PreserveSig]
    int Simplify(int simplificationOption, IntPtr worldTransform, float flatteningTolerance, IntPtr geometrySink);

    [PreserveSig]
    int Tessellate(IntPtr worldTransform, float flatteningTolerance, IntPtr tessellationSink);

    [PreserveSig]
    int CombineWithGeometry(
        IntPtr inputGeometry,
        int combineMode,
        IntPtr inputGeometryTransform,
        float flatteningTolerance,
        IntPtr geometrySink
    );

    [PreserveSig]
    int Outline(IntPtr worldTransform, float flatteningTolerance, IntPtr geometrySink);

    [PreserveSig]
    int ComputeArea(IntPtr worldTransform, float flatteningTolerance, out float area);

    [PreserveSig]
    int ComputeLength(IntPtr worldTransform, float flatteningTolerance, out float length);

    [PreserveSig]
    int ComputePointAtLength(
        float length,
        IntPtr worldTransform,
        float flatteningTolerance,
        IntPtr point,
        IntPtr unitTangentVector
    );

    [PreserveSig]
    int Widen(float strokeWidth, IntPtr strokeStyle, IntPtr worldTransform, float flatteningTolerance, IntPtr geometrySink);
}

// ────────────────────────────────────────────────────────────────
// ID2D1PathGeometry — geometry built from lines, arcs, beziers
// Vtable after ID2D1Geometry: Open, Stream, GetSegmentCount, GetFigureCount
// ────────────────────────────────────────────────────────────────

[GeneratedComInterface]
[Guid("2cd906a5-12e2-11dc-9fed-001143a055f9")]
internal partial interface ID2D1PathGeometry : ID2D1Geometry
{
    [PreserveSig]
    int Open(out ID2D1GeometrySink geometrySink);

    [PreserveSig]
    int Stream(IntPtr geometrySink);

    [PreserveSig]
    int GetSegmentCount(out uint count);

    [PreserveSig]
    int GetFigureCount(out uint count);
}

// ────────────────────────────────────────────────────────────────
// ID2D1SimplifiedGeometrySink — receives simplified geometry data
// Vtable after IUnknown(3): SetFillMode..Close (7 methods)
// ────────────────────────────────────────────────────────────────

[GeneratedComInterface]
[Guid("2cd9069e-12e2-11dc-9fed-001143a055f9")]
internal partial interface ID2D1SimplifiedGeometrySink
{
    [PreserveSig]
    void SetFillMode(D2D1_FILL_MODE fillMode);

    [PreserveSig]
    void SetSegmentFlags(int vertexFlags);

    [PreserveSig]
    void BeginFigure(D2D1_POINT_2F startPoint, D2D1_FIGURE_BEGIN figureBegin);

    [PreserveSig]
    void AddLines([MarshalAs(UnmanagedType.LPArray)] D2D1_POINT_2F[] points, uint pointsCount);

    [PreserveSig]
    void AddBeziers([MarshalAs(UnmanagedType.LPArray)] D2D1_BEZIER_SEGMENT[] beziers, uint beziersCount);

    [PreserveSig]
    void EndFigure(D2D1_FIGURE_END figureEnd);

    [PreserveSig]
    int Close();
}

// ────────────────────────────────────────────────────────────────
// ID2D1GeometrySink — extends simplified sink with arcs & single-segment methods
// Vtable after ID2D1SimplifiedGeometrySink: AddLine..AddArc (5 methods)
// ────────────────────────────────────────────────────────────────

[GeneratedComInterface]
[Guid("2cd9069f-12e2-11dc-9fed-001143a055f9")]
internal partial interface ID2D1GeometrySink : ID2D1SimplifiedGeometrySink
{
    [PreserveSig]
    void AddLine(D2D1_POINT_2F point);

    [PreserveSig]
    void AddBezier(in D2D1_BEZIER_SEGMENT bezier);

    [PreserveSig]
    void AddQuadraticBezier(in D2D1_QUADRATIC_BEZIER_SEGMENT bezier);

    [PreserveSig]
    void AddQuadraticBeziers([MarshalAs(UnmanagedType.LPArray)] D2D1_QUADRATIC_BEZIER_SEGMENT[] beziers, uint beziersCount);

    [PreserveSig]
    void AddArc(in D2D1_ARC_SEGMENT arc);
}

// ────────────────────────────────────────────────────────────────
// ID2D1Layer — backing store for PushLayer/PopLayer
// Vtable after ID2D1Resource: GetSize
// ────────────────────────────────────────────────────────────────

[GeneratedComInterface]
[Guid("2cd9069b-12e2-11dc-9fed-001143a055f9")]
internal partial interface ID2D1Layer : ID2D1Resource
{
    [PreserveSig]
    D2D1_SIZE_F GetSize();
}

// ────────────────────────────────────────────────────────────────
// ID2D1RenderTarget — main rendering interface
// Vtable after ID2D1Resource(1): 46 methods in exact SDK order
//
//  1 CreateBitmap               17 DrawEllipse
//  2 CreateBitmapFromWicBitmap  18 FillEllipse
//  3 CreateSharedBitmap         19 DrawGeometry
//  4 CreateBitmapBrush          20 FillGeometry
//  5 CreateSolidColorBrush      21 FillMesh
//  6 CreateGradientStopColl.    22 FillOpacityMask
//  7 CreateLinearGradientBrush  23 DrawBitmap
//  8 CreateRadialGradientBrush  24 DrawText
//  9 CreateCompatibleRT         25 DrawTextLayout
// 10 CreateLayer                26 DrawGlyphRun
// 11 CreateMesh                 27 SetTransform
// 12 DrawLine                   28 GetTransform
// 13 DrawRectangle              29 SetAntialiasMode
// 14 FillRectangle              30 GetAntialiasMode
// 15 DrawRoundedRectangle       31 SetTextAntialiasMode
// 16 FillRoundedRectangle       32 GetTextAntialiasMode
//                               33 SetTextRenderingParams
//                               34 GetTextRenderingParams
//                               35 SetTags
//                               36 GetTags
//                               37 PushLayer
//                               38 PopLayer
//                               39 Flush
//                               40 SaveDrawingState
//                               41 RestoreDrawingState
//                               42 PushAxisAlignedClip
//                               43 PopAxisAlignedClip
//                               44 Clear
//                               45 BeginDraw
//                               46 EndDraw
//                               47 GetPixelFormat
//                               48 SetDpi
//                               49 GetDpi
//                               50 GetSize
//                               51 GetPixelSize
//                               52 GetMaximumBitmapSize
//                               53 IsSupported
// ────────────────────────────────────────────────────────────────

[GeneratedComInterface]
[Guid("2cd90694-12e2-11dc-9fed-001143a055f9")]
internal partial interface ID2D1RenderTarget : ID2D1Resource
{
    // 1. CreateBitmap(size, srcData, pitch, bitmapProperties, bitmap)
    [PreserveSig]
    int CreateBitmap(D2D1_SIZE_U size, IntPtr srcData, uint pitch, IntPtr bitmapProperties, out IntPtr bitmap);

    // 2. CreateBitmapFromWicBitmap(wicBitmapSource, bitmapProperties, bitmap)
    [PreserveSig]
    int CreateBitmapFromWicBitmap(IntPtr wicBitmapSource, IntPtr bitmapProperties, out IntPtr bitmap);

    // 3. CreateSharedBitmap(riid, data, bitmapProperties, bitmap)
    [PreserveSig]
    int CreateSharedBitmap(in Guid riid, IntPtr data, IntPtr bitmapProperties, out IntPtr bitmap);

    // 4. CreateBitmapBrush(bitmap, bitmapBrushProperties, brushProperties, bitmapBrush)
    [PreserveSig]
    int CreateBitmapBrush(IntPtr bitmap, IntPtr bitmapBrushProperties, IntPtr brushProperties, out IntPtr bitmapBrush);

    // 5. CreateSolidColorBrush(color, brushProperties, solidColorBrush)
    [PreserveSig]
    int CreateSolidColorBrush(in D2D1_COLOR_F color, IntPtr brushProperties, out ID2D1SolidColorBrush solidColorBrush);

    // 6. CreateGradientStopCollection(gradientStops, count, gamma, extendMode, collection)
    [PreserveSig]
    int CreateGradientStopCollection(
        IntPtr gradientStops,
        uint gradientStopsCount,
        int colorInterpolationGamma,
        int extendMode,
        out IntPtr gradientStopCollection
    );

    // 7. CreateLinearGradientBrush(props, brushProps, collection, brush)
    [PreserveSig]
    int CreateLinearGradientBrush(
        IntPtr linearGradientBrushProperties,
        IntPtr brushProperties,
        IntPtr gradientStopCollection,
        out IntPtr linearGradientBrush
    );

    // 8. CreateRadialGradientBrush(props, brushProps, collection, brush)
    [PreserveSig]
    int CreateRadialGradientBrush(
        IntPtr radialGradientBrushProperties,
        IntPtr brushProperties,
        IntPtr gradientStopCollection,
        out IntPtr radialGradientBrush
    );

    // 9. CreateCompatibleRenderTarget(desiredSize, desiredPixelSize, desiredFormat, options, bitmapRT)
    [PreserveSig]
    int CreateCompatibleRenderTarget(
        IntPtr desiredSize,
        IntPtr desiredPixelSize,
        IntPtr desiredFormat,
        int options,
        out ID2D1BitmapRenderTarget bitmapRenderTarget
    );

    // 10. CreateLayer(size, layer)
    [PreserveSig]
    int CreateLayer(IntPtr size, out ID2D1Layer layer);

    // 11. CreateMesh(mesh)
    [PreserveSig]
    int CreateMesh(out IntPtr mesh);

    // 12. DrawLine(point0, point1, brush, strokeWidth, strokeStyle)
    [PreserveSig]
    void DrawLine(D2D1_POINT_2F point0, D2D1_POINT_2F point1, ID2D1Brush brush, float strokeWidth, ID2D1StrokeStyle? strokeStyle);

    // 13. DrawRectangle(rect, brush, strokeWidth, strokeStyle)
    [PreserveSig]
    void DrawRectangle(in D2D1_RECT_F rect, ID2D1Brush brush, float strokeWidth, ID2D1StrokeStyle? strokeStyle);

    // 14. FillRectangle(rect, brush)
    [PreserveSig]
    void FillRectangle(in D2D1_RECT_F rect, ID2D1Brush brush);

    // 15. DrawRoundedRectangle(roundedRect, brush, strokeWidth, strokeStyle)
    [PreserveSig]
    void DrawRoundedRectangle(
        in D2D1_ROUNDED_RECT roundedRect,
        ID2D1Brush brush,
        float strokeWidth,
        ID2D1StrokeStyle? strokeStyle
    );

    // 16. FillRoundedRectangle(roundedRect, brush)
    [PreserveSig]
    void FillRoundedRectangle(in D2D1_ROUNDED_RECT roundedRect, ID2D1Brush brush);

    // 17. DrawEllipse(ellipse, brush, strokeWidth, strokeStyle)
    [PreserveSig]
    void DrawEllipse(in D2D1_ELLIPSE ellipse, ID2D1Brush brush, float strokeWidth, ID2D1StrokeStyle? strokeStyle);

    // 18. FillEllipse(ellipse, brush)
    [PreserveSig]
    void FillEllipse(in D2D1_ELLIPSE ellipse, ID2D1Brush brush);

    // 19. DrawGeometry(geometry, brush, strokeWidth, strokeStyle)
    [PreserveSig]
    void DrawGeometry(ID2D1Geometry geometry, ID2D1Brush brush, float strokeWidth, ID2D1StrokeStyle? strokeStyle);

    // 20. FillGeometry(geometry, brush, opacityBrush)
    [PreserveSig]
    void FillGeometry(ID2D1Geometry geometry, ID2D1Brush brush, ID2D1Brush? opacityBrush);

    // 21. FillMesh(mesh, brush)
    [PreserveSig]
    void FillMesh(IntPtr mesh, IntPtr brush);

    // 22. FillOpacityMask(opacityMask, brush, content, destinationRectangle, sourceRectangle)
    [PreserveSig]
    void FillOpacityMask(IntPtr opacityMask, IntPtr brush, int content, IntPtr destinationRectangle, IntPtr sourceRectangle);

    // 23. DrawBitmap(bitmap, destinationRectangle, opacity, interpolationMode, sourceRectangle)
    [PreserveSig]
    void DrawBitmap(IntPtr bitmap, IntPtr destinationRectangle, float opacity, int interpolationMode, IntPtr sourceRectangle);

    // 24. DrawText(string, stringLength, textFormat, layoutRect, defaultFillBrush, options, measuringMode)
    [PreserveSig]
    void DrawText(
        [MarshalAs(UnmanagedType.LPWStr)] string @string,
        uint stringLength,
        IDWriteTextFormat textFormat,
        in D2D1_RECT_F layoutRect,
        ID2D1Brush defaultFillBrush,
        int options,
        int measuringMode
    );

    // 25. DrawTextLayout(origin, textLayout, defaultFillBrush, options)
    [PreserveSig]
    // Typed like DrawText above rather than as two IntPtrs: both are interface pointers at the ABI,
    // and the typed form is what lets a caller pass a layout it holds without hand-marshalling it.
    void DrawTextLayout(D2D1_POINT_2F origin, IDWriteTextLayout textLayout, ID2D1Brush defaultFillBrush, int options);

    // 26. DrawGlyphRun(baselineOrigin, glyphRun, foregroundBrush, measuringMode)
    [PreserveSig]
    void DrawGlyphRun(D2D1_POINT_2F baselineOrigin, IntPtr glyphRun, IntPtr foregroundBrush, int measuringMode);

    // 27. SetTransform(transform)
    [PreserveSig]
    void SetTransform(in D2D1_MATRIX_3X2_F transform);

    // 28. GetTransform(transform)
    [PreserveSig]
    void GetTransform(out D2D1_MATRIX_3X2_F transform);

    // 29. SetAntialiasMode(antialiasMode)
    [PreserveSig]
    void SetAntialiasMode(D2D1_ANTIALIAS_MODE antialiasMode);

    // 30. GetAntialiasMode()
    [PreserveSig]
    D2D1_ANTIALIAS_MODE GetAntialiasMode();

    // 31. SetTextAntialiasMode(textAntialiasMode)
    [PreserveSig]
    void SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE textAntialiasMode);

    // 32. GetTextAntialiasMode()
    [PreserveSig]
    D2D1_TEXT_ANTIALIAS_MODE GetTextAntialiasMode();

    // 33. SetTextRenderingParams(textRenderingParams) — IDWriteRenderingParams*
    [PreserveSig]
    void SetTextRenderingParams(IntPtr textRenderingParams);

    // 34. GetTextRenderingParams(textRenderingParams)
    [PreserveSig]
    void GetTextRenderingParams(out IntPtr textRenderingParams);

    // 35. SetTags(tag1, tag2)
    [PreserveSig]
    void SetTags(ulong tag1, ulong tag2);

    // 36. GetTags(tag1, tag2)
    [PreserveSig]
    void GetTags(out ulong tag1, out ulong tag2);

    // 37. PushLayer(layerParameters, layer)
    // On Windows 8+, layer can be null — D2D manages it internally.
    [PreserveSig]
    void PushLayer(in D2D1_LAYER_PARAMETERS layerParameters, ID2D1Layer? layer);

    // 38. PopLayer()
    [PreserveSig]
    void PopLayer();

    // 39. Flush(tag1, tag2)
    [PreserveSig]
    int Flush(out ulong tag1, out ulong tag2);

    // 40. SaveDrawingState(drawingStateBlock)
    [PreserveSig]
    void SaveDrawingState(IntPtr drawingStateBlock);

    // 41. RestoreDrawingState(drawingStateBlock)
    [PreserveSig]
    void RestoreDrawingState(IntPtr drawingStateBlock);

    // 42. PushAxisAlignedClip(clipRect, antialiasMode)
    [PreserveSig]
    void PushAxisAlignedClip(in D2D1_RECT_F clipRect, D2D1_ANTIALIAS_MODE antialiasMode);

    // 43. PopAxisAlignedClip()
    [PreserveSig]
    void PopAxisAlignedClip();

    // 44. Clear(clearColor)
    [PreserveSig]
    void Clear(IntPtr clearColor);

    // 45. BeginDraw()
    [PreserveSig]
    void BeginDraw();

    // 46. EndDraw(tag1, tag2)
    [PreserveSig]
    int EndDraw(out ulong tag1, out ulong tag2);

    // 47. GetPixelFormat()
    [PreserveSig]
    D2D1_PIXEL_FORMAT GetPixelFormat();

    // 48. SetDpi(dpiX, dpiY)
    [PreserveSig]
    void SetDpi(float dpiX, float dpiY);

    // 49. GetDpi(dpiX, dpiY)
    [PreserveSig]
    void GetDpi(out float dpiX, out float dpiY);

    // 50. GetSize()
    [PreserveSig]
    D2D1_SIZE_F GetSize();

    // 51. GetPixelSize()
    [PreserveSig]
    D2D1_SIZE_U GetPixelSize();

    // 52. GetMaximumBitmapSize()
    [PreserveSig]
    uint GetMaximumBitmapSize();

    // 53. IsSupported(renderTargetProperties)
    [PreserveSig]
    [return: MarshalAs(UnmanagedType.Bool)]
    bool IsSupported(in D2D1_RENDER_TARGET_PROPERTIES renderTargetProperties);
}

// ────────────────────────────────────────────────────────────────
// ID2D1HwndRenderTarget — renders to an HWND
// Vtable after ID2D1RenderTarget: CheckWindowState, Resize, GetHwnd
// ────────────────────────────────────────────────────────────────

[GeneratedComInterface]
[Guid("2cd90698-12e2-11dc-9fed-001143a055f9")]
internal partial interface ID2D1HwndRenderTarget : ID2D1RenderTarget
{
    [PreserveSig]
    D2D1_WINDOW_STATE CheckWindowState();

    [PreserveSig]
    int Resize(in D2D1_SIZE_U pixelSize);

    [PreserveSig]
    IntPtr GetHwnd();
}

// ────────────────────────────────────────────────────────────────
// ID2D1DCRenderTarget — renders to a GDI device context (offscreen-capable)
// Vtable after ID2D1RenderTarget: BindDC
// ────────────────────────────────────────────────────────────────

[GeneratedComInterface]
[Guid("1c51bc64-de61-46fd-9899-63a5d8f03950")]
internal partial interface ID2D1DCRenderTarget : ID2D1RenderTarget
{
    [PreserveSig]
    int BindDC(IntPtr hDC, in D2D_RECT_L subRect);
}

// ────────────────────────────────────────────────────────────────
// ID2D1BitmapRenderTarget — offscreen render target backed by a bitmap.
// Created via ID2D1RenderTarget::CreateCompatibleRenderTarget; adds GetBitmap.
// Used for the downsample-pyramid backdrop blur.
// ────────────────────────────────────────────────────────────────

[GeneratedComInterface]
[Guid("2cd90695-12e2-11dc-9fed-001143a055f9")]
internal partial interface ID2D1BitmapRenderTarget : ID2D1RenderTarget
{
    [PreserveSig]
    int GetBitmap(out IntPtr bitmap);
}

// ────────────────────────────────────────────────────────────────
// ID2D1Bitmap — raw-pointer interop for CopyFromMemory (FX-01 part 2)
//
// RetainedBitmap stores its native ID2D1Bitmap as a raw IntPtr (returned via
// ID2D1RenderTarget::CreateBitmap's `out IntPtr bitmap`), not a
// [GeneratedComInterface] wrapper, so CopyFromMemory is invoked via manual
// vtable dispatch — the same raw-pointer pattern already used for
// ID2D1DeviceContext/ID2D1Effect in Direct2DDrawingContext's blur path.
//
// ID2D1Bitmap vtable slots: IUnknown(0-2), ID2D1Resource::GetFactory(3), then
// its own 7 methods in SDK declaration order (NOT the alphabetical order the
// MS Learn docs page lists them in):
//   4 GetSize              8  CopyFromBitmap
//   5 GetPixelSize         9  CopyFromRenderTarget
//   6 GetPixelFormat       10 CopyFromMemory  <- used here
//   7 GetDpi
// ────────────────────────────────────────────────────────────────

internal static unsafe class D2D1Interfaces
{
    /// <summary>
    /// <c>HRESULT ID2D1Bitmap::CopyFromMemory(const D2D1_RECT_U* dstRect, const void* srcData, UINT32 pitch)</c>.
    /// </summary>
    internal static int Bitmap_CopyFromMemory(IntPtr bitmap, D2D1_RECT_U dstRect, ReadOnlySpan<byte> src, uint pitch)
    {
        IntPtr* vtbl = *(IntPtr**)bitmap;
        var copyFromMemory = (delegate* unmanaged[Stdcall]<IntPtr, D2D1_RECT_U*, void*, uint, int>)vtbl[10];
        fixed (byte* p = src)
        {
            return copyFromMemory(bitmap, &dstRect, p, pitch);
        }
    }
}

// ────────────────────────────────────────────────────────────────
// ID2D1Factory — root factory for creating all D2D resources
// Vtable after IUnknown(3): 14 methods in exact SDK order
// ────────────────────────────────────────────────────────────────

[GeneratedComInterface]
[Guid("06152247-6f50-465a-9245-118bfd3b6007")]
internal partial interface ID2D1Factory
{
    // 1. ReloadSystemMetrics()
    [PreserveSig]
    int ReloadSystemMetrics();

    // 2. GetDesktopDpi(dpiX, dpiY)
    [PreserveSig]
    void GetDesktopDpi(out float dpiX, out float dpiY);

    // 3. CreateRectangleGeometry(rectangle, rectangleGeometry)
    [PreserveSig]
    int CreateRectangleGeometry(in D2D1_RECT_F rectangle, out IntPtr rectangleGeometry);

    // 4. CreateRoundedRectangleGeometry(roundedRectangle, roundedRectangleGeometry)
    [PreserveSig]
    int CreateRoundedRectangleGeometry(in D2D1_ROUNDED_RECT roundedRectangle, out IntPtr roundedRectangleGeometry);

    // 5. CreateEllipseGeometry(ellipse, ellipseGeometry)
    [PreserveSig]
    int CreateEllipseGeometry(in D2D1_ELLIPSE ellipse, out IntPtr ellipseGeometry);

    // 6. CreateGeometryGroup(fillMode, geometries, geometriesCount, geometryGroup)
    [PreserveSig]
    int CreateGeometryGroup(
        D2D1_FILL_MODE fillMode,
        [MarshalAs(UnmanagedType.LPArray)] IntPtr[] geometries,
        uint geometriesCount,
        out IntPtr geometryGroup
    );

    // 7. CreateTransformedGeometry(sourceGeometry, transform, transformedGeometry)
    [PreserveSig]
    int CreateTransformedGeometry(IntPtr sourceGeometry, in D2D1_MATRIX_3X2_F transform, out IntPtr transformedGeometry);

    // 8. CreatePathGeometry(pathGeometry)
    [PreserveSig]
    int CreatePathGeometry(out ID2D1PathGeometry pathGeometry);

    // 9. CreateStrokeStyle(strokeStyleProperties, dashes, dashesCount, strokeStyle)
    [PreserveSig]
    int CreateStrokeStyle(
        in D2D1_STROKE_STYLE_PROPERTIES strokeStyleProperties,
        [MarshalAs(UnmanagedType.LPArray)] float[]? dashes,
        uint dashesCount,
        out ID2D1StrokeStyle strokeStyle
    );

    // 10. CreateDrawingStateBlock(drawingStateDescription, textRenderingParams, drawingStateBlock)
    [PreserveSig]
    int CreateDrawingStateBlock(IntPtr drawingStateDescription, IntPtr textRenderingParams, out IntPtr drawingStateBlock);

    // 11. CreateWicBitmapRenderTarget(target, renderTargetProperties, renderTarget)
    [PreserveSig]
    int CreateWicBitmapRenderTarget(
        IntPtr target,
        in D2D1_RENDER_TARGET_PROPERTIES renderTargetProperties,
        out IntPtr renderTarget
    );

    // 12. CreateHwndRenderTarget(renderTargetProperties, hwndRenderTargetProperties, hwndRenderTarget)
    [PreserveSig]
    int CreateHwndRenderTarget(
        in D2D1_RENDER_TARGET_PROPERTIES renderTargetProperties,
        in D2D1_HWND_RENDER_TARGET_PROPERTIES hwndRenderTargetProperties,
        out ID2D1HwndRenderTarget hwndRenderTarget
    );

    // 13. CreateDxgiSurfaceRenderTarget(dxgiSurface, renderTargetProperties, renderTarget)
    [PreserveSig]
    int CreateDxgiSurfaceRenderTarget(
        IntPtr dxgiSurface,
        in D2D1_RENDER_TARGET_PROPERTIES renderTargetProperties,
        out IntPtr renderTarget
    );

    // 14. CreateDCRenderTarget(renderTargetProperties, dcRenderTarget)
    [PreserveSig]
    int CreateDCRenderTarget(in D2D1_RENDER_TARGET_PROPERTIES renderTargetProperties, out ID2D1DCRenderTarget dcRenderTarget);
}

[StructLayout(LayoutKind.Sequential)]
internal struct D2D_RECT_L
{
    public int Left,
        Top,
        Right,
        Bottom;
}

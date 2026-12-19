using System.Collections.Frozen;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Svg;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics.Direct2D;

namespace Darkraise.Win32UI.Imaging;

/// <summary>
/// Rasterises SVG documents with Direct2D's SVG renderer (Windows 10 version 1703 and later), in software, with no
/// window. Direct2D draws a subset of SVG: no text, filters, masks, patterns, markers or style sheets
/// (<see cref="SupportedElements"/>), and only length units it knows.
/// </summary>
public sealed class Direct2DSvgRasterizer : ISvgRasterizer, IDisposable
{
    // Slots counted from d2d1.h and d2d1_3.h of the Windows SDK 10.0.26100: ID2D1Factory after IUnknown,
    // ID2D1RenderTarget after ID2D1Resource, and ID2D1DeviceContext5 after ID2D1DeviceContext4 (slot 114).
    private const int FactoryCreateWicBitmapRenderTarget = 13;
    private const int RenderTargetSetTransform = 30;
    private const int RenderTargetClear = 47;
    private const int RenderTargetBeginDraw = 48;
    private const int RenderTargetEndDraw = 49;
    private const int DeviceContext5CreateSvgDocument = 115;
    private const int DeviceContext5DrawSvgDocument = 116;
    private const int WicFactoryCreateBitmap = 17;
    private const int WicBitmapSourceCopyPixels = 7;
    private const int WicBitmapCacheOnLoad = 2;
    private const uint DxgiFormatB8G8R8A8Unorm = 87;

    private static readonly Guid IidId2D1Factory = typeof(ID2D1Factory).GUID;
    private static readonly Guid IidId2D1DeviceContext5 = new("7836d248-68cc-4df6-b9e8-de991bf62eb7");

    private static readonly FrozenSet<string> Supported = FrozenSet.Create(
        StringComparer.Ordinal,
        "circle",
        "clipPath",
        "defs",
        "desc",
        "ellipse",
        "g",
        "image",
        "line",
        "linearGradient",
        "metadata",
        "path",
        "polygon",
        "polyline",
        "radialGradient",
        "rect",
        "stop",
        "svg",
        "title",
        "use"
    );

    private readonly WicFactory _wic;
    private readonly Lock _gate = new();
    private nint _d2dFactory;
    private int _drawing;
    private bool _disposed;

    private Direct2DSvgRasterizer(WicFactory wic, nint d2dFactory)
    {
        _wic = wic;
        _d2dFactory = d2dFactory;
    }

    /// <inheritdoc/>
    public IReadOnlySet<string> SupportedElements => Supported;

    /// <summary>A rasteriser, or null where Direct2D has no SVG renderer (before Windows 10 version 1703).</summary>
    public static Direct2DSvgRasterizer? TryCreate()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 15063))
            return null;

        WicFactory? wic = null;
        nint factory = 0;
        try
        {
            wic = new WicFactory();
            int hr = D2DFactoryManager.D2D1CreateFactory(D2D1_FACTORY_TYPE.MultiThreaded, in IidId2D1Factory, 0, out factory);
            if (hr < 0 || factory == 0)
            {
                wic.Dispose();
                return null;
            }

            var rasterizer = new Direct2DSvgRasterizer(wic, factory);
            using (Target probe = rasterizer.CreateTarget(1, 1))
            {
                if (probe.DeviceContext == 0)
                {
                    rasterizer.Dispose();
                    return null;
                }
            }

            return rasterizer;
        }
        catch (Exception exception)
            when (exception is COMException or ExternalException or DllNotFoundException or EntryPointNotFoundException)
        {
            if (factory != 0)
                Marshal.Release(factory);
            wic?.Dispose();
            return null;
        }
    }

    /// <inheritdoc/>
    public PixelBuffer Rasterize(
        ReadOnlyMemory<byte> document,
        SvgDocumentInfo info,
        SvgRasterRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(info);
        request.Validate();
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _drawing++;
        }
        try
        {
            return Draw(document, info, request, cancellationToken);
        }
        finally
        {
            bool last;
            lock (_gate)
                last = --_drawing == 0 && _disposed;
            if (last)
                Release();
        }
    }

    private unsafe PixelBuffer Draw(
        ReadOnlyMemory<byte> document,
        SvgDocumentInfo info,
        SvgRasterRequest request,
        CancellationToken cancellationToken
    )
    {
        using Target target = CreateTarget(request.Width, request.Height);
        if (target.DeviceContext == 0)
            throw new FileFormatException("Direct2D has no SVG renderer on this system.");

        nint stream;
        fixed (byte* bytes = document.Span)
            stream = NativeMethods.SHCreateMemStream(bytes, (uint)document.Length);
        if (stream == 0)
            throw new InsufficientMemoryException("The SVG document could not be copied into a stream.");

        nint svg = 0;
        try
        {
            void** context = *(void***)target.DeviceContext;
            var viewport = new D2D1_SIZE_F { Width = (float)info.Width, Height = (float)info.Height };
            int hr = (
                (delegate* unmanaged[Stdcall]<nint, nint, D2D1_SIZE_F, nint*, int>)context[DeviceContext5CreateSvgDocument]
            )(target.DeviceContext, stream, viewport, &svg);
            if (hr < 0 || svg == 0)
                throw new MalformedFileException($"Direct2D cannot read the SVG document (HRESULT 0x{hr:X8}).");

            cancellationToken.ThrowIfCancellationRequested();
            double scaleX = request.Width / request.Region.Width;
            double scaleY = request.Height / request.Region.Height;
            var transform = new D2D1_MATRIX_3X2_F
            {
                M11 = (float)scaleX,
                M22 = (float)scaleY,
                M31 = (float)(-request.Region.X * scaleX),
                M32 = (float)(-request.Region.Y * scaleY),
            };
            var clear = new D2D1_COLOR_F(0, 0, 0, 0);
            ((delegate* unmanaged[Stdcall]<nint, void>)context[RenderTargetBeginDraw])(target.DeviceContext);
            ((delegate* unmanaged[Stdcall]<nint, D2D1_COLOR_F*, void>)context[RenderTargetClear])(target.DeviceContext, &clear);
            ((delegate* unmanaged[Stdcall]<nint, D2D1_MATRIX_3X2_F*, void>)context[RenderTargetSetTransform])(
                target.DeviceContext,
                &transform
            );
            ((delegate* unmanaged[Stdcall]<nint, nint, void>)context[DeviceContext5DrawSvgDocument])(target.DeviceContext, svg);
            ulong tag1,
                tag2;
            hr = ((delegate* unmanaged[Stdcall]<nint, ulong*, ulong*, int>)context[RenderTargetEndDraw])(
                target.DeviceContext,
                &tag1,
                &tag2
            );
            Marshal.ThrowExceptionForHR(hr);
        }
        finally
        {
            if (svg != 0)
                Marshal.Release(svg);
            Marshal.Release(stream);
        }

        return target.CopyPixels(request.Width, request.Height);
    }

    /// <summary>Refuses new drawings; the native objects are released once the drawings running on other threads end.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_drawing > 0)
                return;
        }
        Release();
    }

    private void Release()
    {
        Marshal.Release(_d2dFactory);
        _d2dFactory = 0;
        _wic.Dispose();
    }

    private unsafe Target CreateTarget(int width, int height)
    {
        nint wic = (nint)ComInterfaceMarshaller<IWICImagingFactory>.ConvertToUnmanaged(_wic.Factory);
        nint bitmap = 0;
        nint renderTarget = 0;
        try
        {
            Guid format = Wic.PixelFormat32bppPBGRA;
            void** wicTable = *(void***)wic;
            int hr = ((delegate* unmanaged[Stdcall]<nint, uint, uint, Guid*, int, nint*, int>)wicTable[WicFactoryCreateBitmap])(
                wic,
                (uint)width,
                (uint)height,
                &format,
                WicBitmapCacheOnLoad,
                &bitmap
            );
            Marshal.ThrowExceptionForHR(hr);

            var properties = new D2D1_RENDER_TARGET_PROPERTIES
            {
                Type = D2D1_RENDER_TARGET_TYPE.Software,
                PixelFormat = new D2D1_PIXEL_FORMAT
                {
                    Format = DxgiFormatB8G8R8A8Unorm,
                    AlphaMode = D2D1_ALPHA_MODE.Premultiplied,
                },
                DpiX = 96,
                DpiY = 96,
            };
            void** factoryTable = *(void***)_d2dFactory;
            hr = (
                (delegate* unmanaged[Stdcall]<nint, nint, D2D1_RENDER_TARGET_PROPERTIES*, nint*, int>)
                    factoryTable[FactoryCreateWicBitmapRenderTarget]
            )(_d2dFactory, bitmap, &properties, &renderTarget);
            Marshal.ThrowExceptionForHR(hr);

            hr = Marshal.QueryInterface(renderTarget, in IidId2D1DeviceContext5, out nint deviceContext);
            var target = new Target(bitmap, hr >= 0 ? deviceContext : 0);
            bitmap = 0;
            return target;
        }
        finally
        {
            if (renderTarget != 0)
                Marshal.Release(renderTarget);
            if (bitmap != 0)
                Marshal.Release(bitmap);
            ComInterfaceMarshaller<IWICImagingFactory>.Free((void*)wic);
        }
    }

    // A WIC bitmap and the Direct2D device context that draws into it; the context holds the bitmap too.
    private sealed class Target(nint bitmap, nint deviceContext) : IDisposable
    {
        public nint DeviceContext { get; } = deviceContext;

        public unsafe PixelBuffer CopyPixels(int width, int height)
        {
            PixelBuffer pixels = PixelBuffer.Allocate(width, height, SvgDocument.PixelFormat);
            try
            {
                int stride = width * 4;
                byte[] rows = GC.AllocateUninitializedArray<byte>(stride * height);
                void** table = *(void***)bitmap;
                fixed (byte* buffer = rows)
                {
                    int hr = ((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, byte*, int>)table[WicBitmapSourceCopyPixels])(
                        bitmap,
                        0,
                        (uint)stride,
                        (uint)rows.Length,
                        buffer
                    );
                    Marshal.ThrowExceptionForHR(hr);
                }

                for (int y = 0; y < height; y++)
                    rows.AsSpan(y * stride, stride).CopyTo(pixels.GetRow(0, y));
                return pixels;
            }
            catch
            {
                pixels.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            if (DeviceContext != 0)
                Marshal.Release(DeviceContext);
            Marshal.Release(bitmap);
        }
    }
}

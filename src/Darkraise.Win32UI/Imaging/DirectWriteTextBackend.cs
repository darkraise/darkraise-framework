using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Text;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics.Direct2D;

namespace Darkraise.Win32UI.Imaging;

/// <summary>Text layout and glyph rasterizing through DirectWrite.</summary>
public sealed class DirectWriteTextBackend : ITextBackend
{
    /// <inheritdoc />
    public ITextLayout CreateLayout(TextContent content, double ppi)
    {
        ArgumentNullException.ThrowIfNull(content);
        return new DirectWriteTextLayout(content, ppi);
    }
}

// Owns a private engine IDWriteFactory per layout (NFR-18: never shares darkraise's), so no factory object is
// used from two threads; DWriteCreateFactory(Shared) reuses the process-wide font cache, so each is a wrapper.
internal sealed class DirectWriteTextLayout : ITextLayout
{
    private static readonly StrategyBasedComWrappers ComWrappers = new();

    private readonly TextContent _content;
    private readonly IDWriteFactory _factory;
    private readonly IDWriteTextLayout _layout;
    private bool _disposed;

    internal DirectWriteTextLayout(TextContent content, double ppi)
    {
        _content = content;
        _factory = CreateFactory();
        try
        {
            _layout = new TextLayoutBuilder(_factory).Build(content, ppi);
        }
        catch
        {
            ((ComObject)(object)_factory).FinalRelease();
            throw;
        }
    }

    public RectD Metrics
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Marshal.ThrowExceptionForHR(_layout.GetMetrics(out var m));
            return new RectD(m.Left, m.Top, m.Width, m.Height);
        }
    }

    public unsafe ImmutableArray<int> ClusterBoundaries()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _layout.GetClusterMetrics(null, 0, out uint count); // probe: sets count, returns insufficient-buffer
        if (count == 0)
            return [0];
        var metrics = new DWRITE_CLUSTER_METRICS[count];
        fixed (DWRITE_CLUSTER_METRICS* p = metrics)
            Marshal.ThrowExceptionForHR(_layout.GetClusterMetrics(p, count, out count));
        var bounds = new int[count + 1];
        int pos = 0;
        for (int i = 0; i < count; i++)
        {
            bounds[i] = pos;
            pos += metrics[i].Length;
        }
        bounds[count] = pos;
        return ImmutableArray.Create(bounds);
    }

    public int HitTestPoint(float x, float y)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Marshal.ThrowExceptionForHR(_layout.HitTestPoint(x, y, out int trailing, out _, out var hit));
        return (int)hit.TextPosition + (trailing != 0 ? (int)hit.Length : 0);
    }

    public TextCaretMetrics HitTestTextPosition(int position)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Marshal.ThrowExceptionForHR(_layout.HitTestTextPosition((uint)position, 0, out float x, out float y, out var m));
        return new TextCaretMetrics(x, y, m.Height);
    }

    // Two-call DirectWrite idiom: probe with a null buffer for the visual-range count, then re-query into a
    // right-sized buffer.
    public unsafe ImmutableArray<RectD> HitTestTextRange(int start, int length)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _layout.HitTestTextRange((uint)start, (uint)length, 0f, 0f, null, 0, out uint actual);
        if (actual == 0)
            return ImmutableArray<RectD>.Empty;
        var buffer = new DWRITE_HIT_TEST_METRICS[actual];
        fixed (DWRITE_HIT_TEST_METRICS* p = buffer)
            Marshal.ThrowExceptionForHR(_layout.HitTestTextRange((uint)start, (uint)length, 0f, 0f, p, actual, out actual));
        var rects = ImmutableArray.CreateBuilder<RectD>((int)actual);
        for (int i = 0; i < actual; i++)
        {
            var h = buffer[i];
            rects.Add(new RectD(h.Left, h.Top, h.Width, h.Height));
        }
        return rects.ToImmutable();
    }

    public void Rasterize(in ContentRasterRequest request)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        request.Ct.ThrowIfCancellationRequested();
        Draw().RenderInto(_factory, _content.Style.Color, ResolveTransform(request.Scale), request);
    }

    public void RasterizeToBuffer(RectI region, double scale, Span<byte> dest, TileFormat format, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ct.ThrowIfCancellationRequested();
        if (region.IsEmpty)
            return;
        Draw().RenderIntoBuffer(_factory, _content.Style.Color, ResolveTransform(scale), region, dest, format);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        ((ComObject)(object)_layout).FinalRelease();
        ((ComObject)(object)_factory).FinalRelease();
    }

    // The Draw slot takes the renderer raw because the Direct2D side passes it raw; this does what the generated
    // stub did for a typed renderer argument: wrap it through the default marshaller and release that reference
    // once the call returns.
    private unsafe GlyphRasterizer Draw()
    {
        var renderer = new GlyphRasterizer();
        void* native = ComInterfaceMarshaller<IDWriteTextRenderer>.ConvertToUnmanaged(renderer);
        int hr;
        try
        {
            hr = _layout.Draw(0, (nint)native, (float)_content.Anchor.X, (float)_content.Anchor.Y);
        }
        finally
        {
            ComInterfaceMarshaller<IDWriteTextRenderer>.Free(native);
        }
        Marshal.ThrowExceptionForHR(hr);
        return renderer;
    }

    // Null for the canonical scale-1.0 / identity path (baseline origins are already document pixels);
    // otherwise content-transform composed with the requested scale (transposed to DWRITE_MATRIX's row
    // convention).
    private DWRITE_MATRIX? ResolveTransform(double scale)
    {
        var t = _content.Transform;
        if (scale == 1.0 && t == Matrix3x2D.Identity)
            return null;
        var m = Matrix3x2D.Scale(scale, scale) * t;
        return new DWRITE_MATRIX
        {
            M11 = (float)m.M11,
            M12 = (float)m.M21,
            M21 = (float)m.M12,
            M22 = (float)m.M22,
            Dx = (float)m.Tx,
            Dy = (float)m.Ty,
        };
    }

    private static IDWriteFactory CreateFactory()
    {
        int hr = NativeMethods.DWriteCreateFactory(
            (int)DWRITE_FACTORY_TYPE.Shared,
            typeof(IDWriteFactory).GUID,
            out nint factoryPtr
        );
        Marshal.ThrowExceptionForHR(hr);
        var factory = (IDWriteFactory)ComWrappers.GetOrCreateObjectForComInstance(factoryPtr, CreateObjectFlags.UniqueInstance);
        Marshal.Release(factoryPtr);
        return factory;
    }
}

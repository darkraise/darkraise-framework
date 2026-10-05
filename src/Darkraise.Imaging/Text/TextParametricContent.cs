using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Imaging.Interop;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Text;

// Adapts a TextContent to the IParametricContent seam (doc 07). Owns a private engine IDWriteFactory
// (NFR-18: never shares darkraise's), lazily created. ContentBoundsDoc comes from the layout metrics in
// document pixels; Rasterize builds the layout, drives the custom renderer over IDWriteTextLayout::Draw,
// and writes straight RGBA into request.Target — the caller owns the writer's delta/publication. No raster
// caching lives here: doc 01's compositor owns the per-(ContentVersion, scale) cache; ContentVersion is
// exposed for that key.
public sealed class TextParametricContent
    : IParametricContent,
        IBufferParametricContent,
        IDisposable
{
    public const double DefaultPpi = 96.0;

    private static readonly StrategyBasedComWrappers ComWrappers = new();

    private readonly TextContent _content;
    private readonly double _ppi;
    private readonly int _contentVersion;
    private readonly Lazy<IDWriteFactory> _factory;
    private readonly Lock _boundsGate = new();
    private RectD? _bounds;

    public TextParametricContent(TextContent content, double ppi = DefaultPpi)
    {
        ArgumentNullException.ThrowIfNull(content);
        _content = content;
        _ppi = ppi;
        _contentVersion = content.GetHashCode();
        _factory = new Lazy<IDWriteFactory>(
            CreateFactory,
            LazyThreadSafetyMode.ExecutionAndPublication
        );
    }

    // A cache token for doc 01's per-(ContentVersion, scale) raster cache; changes when the content does.
    public int ContentVersion => _contentVersion;

    public RectD ContentBoundsDoc
    {
        get
        {
            lock (_boundsGate)
            {
                _bounds ??= ComputeBounds();
                return _bounds.Value;
            }
        }
    }

    public void Rasterize(in ContentRasterRequest request)
    {
        request.Ct.ThrowIfCancellationRequested();
        var renderer = BuildRenderer(out var factory, out var layout);
        try
        {
            renderer.RenderInto(
                factory,
                _content.Style.Color,
                ResolveTransform(request.Scale),
                request
            );
        }
        finally
        {
            ((ComObject)(object)layout).FinalRelease();
        }
    }

    // Read-only compositor sink (doc 07 buffer seam): rasterize straight BGRA into a caller-owned dense
    // region-local buffer, no SurfaceWriter. Same layout/draw path as Rasterize, so it is byte-identical.
    void IBufferParametricContent.RasterizeToBuffer(
        RectI region,
        double scale,
        Span<byte> dest,
        TileFormat format,
        CancellationToken ct
    )
    {
        ct.ThrowIfCancellationRequested();
        if (region.IsEmpty)
            return;
        var renderer = BuildRenderer(out var factory, out var layout);
        try
        {
            renderer.RenderIntoBuffer(
                factory,
                _content.Style.Color,
                ResolveTransform(scale),
                region,
                dest,
                format
            );
        }
        finally
        {
            ((ComObject)(object)layout).FinalRelease();
        }
    }

    // Builds the text layout and drives the custom renderer's Draw pass, capturing the glyph runs. The caller
    // owns releasing `layout` after the render; on a Draw failure it is released here so it never leaks.
    private GlyphRasterizer BuildRenderer(out IDWriteFactory factory, out IDWriteTextLayout layout)
    {
        factory = _factory.Value;
        var builder = new TextLayoutBuilder(factory);
        layout = builder.Build(_content, _ppi);
        try
        {
            var renderer = new GlyphRasterizer();
            Marshal.ThrowExceptionForHR(
                layout.Draw(0, renderer, (float)_content.Anchor.X, (float)_content.Anchor.Y)
            );
            return renderer;
        }
        catch
        {
            ((ComObject)(object)layout).FinalRelease();
            throw;
        }
    }

    // Null for the canonical scale-1.0 / identity path (baseline origins are already document pixels);
    // otherwise content-transform composed with the requested scale (transposed to DWRITE_MATRIX's row
    // convention). The composed path is structurally supported but not exercised by the v1 goldens (D25).
    private DWriteMatrix? ResolveTransform(double scale)
    {
        var t = _content.Transform;
        if (scale == 1.0 && t == Matrix3x2D.Identity)
            return null;
        var m = Matrix3x2D.Scale(scale, scale) * t;
        return new DWriteMatrix
        {
            M11 = (float)m.M11,
            M12 = (float)m.M21,
            M21 = (float)m.M12,
            M22 = (float)m.M22,
            Dx = (float)m.Tx,
            Dy = (float)m.Ty,
        };
    }

    private RectD ComputeBounds()
    {
        var factory = _factory.Value;
        var builder = new TextLayoutBuilder(factory);
        var layout = builder.Build(_content, _ppi);
        try
        {
            Marshal.ThrowExceptionForHR(layout.GetMetrics(out var metrics));
            return new RectD(
                _content.Anchor.X + metrics.Left,
                _content.Anchor.Y + metrics.Top,
                metrics.Width,
                metrics.Height
            );
        }
        finally
        {
            ((ComObject)(object)layout).FinalRelease();
        }
    }

    private static IDWriteFactory CreateFactory()
    {
        int hr = DWrite.DWriteCreateFactory(
            DWrite.FactoryType.Shared,
            typeof(IDWriteFactory).GUID,
            out nint factoryPtr
        );
        Marshal.ThrowExceptionForHR(hr);
        var factory = (IDWriteFactory)
            ComWrappers.GetOrCreateObjectForComInstance(
                factoryPtr,
                CreateObjectFlags.UniqueInstance
            );
        Marshal.Release(factoryPtr);
        return factory;
    }

    public void Dispose()
    {
        if (_factory.IsValueCreated)
            ((ComObject)(object)_factory.Value).FinalRelease();
    }
}

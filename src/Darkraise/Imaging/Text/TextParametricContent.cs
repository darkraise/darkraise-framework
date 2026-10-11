using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Text;

// Adapts a TextContent to the IParametricContent seam (doc 07) through the runtime's text backend.
// ContentBoundsDoc comes from the layout metrics in document pixels; each Rasterize lays the text out afresh
// and writes straight RGBA into request.Target — the caller owns the writer's delta/publication. No raster
// caching lives here: doc 01's compositor owns the per-(ContentVersion, scale) cache; ContentVersion is
// exposed for that key.
public sealed class TextParametricContent : IParametricContent, IBufferParametricContent, IDisposable
{
    public const double DefaultPpi = 96.0;

    private readonly TextContent _content;
    private readonly double _ppi;
    private readonly ITextBackend? _text;
    private readonly int _contentVersion;
    private readonly Lock _boundsGate = new();
    private RectD? _bounds;

    public TextParametricContent(TextContent content, double ppi, ITextBackend? text)
    {
        ArgumentNullException.ThrowIfNull(content);
        _content = content;
        _ppi = ppi;
        _text = text;
        _contentVersion = content.GetHashCode();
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
        if (_text is null)
            return;
        using var layout = _text.CreateLayout(_content, _ppi);
        layout.Rasterize(request);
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
        if (_text is null)
        {
            dest.Clear();
            return;
        }
        using var layout = _text.CreateLayout(_content, _ppi);
        layout.RasterizeToBuffer(region, scale, dest, format, ct);
    }

    private RectD ComputeBounds()
    {
        if (_text is null)
            return default;
        using var layout = _text.CreateLayout(_content, _ppi);
        var m = layout.Metrics;
        return new RectD(_content.Anchor.X + m.X, _content.Anchor.Y + m.Y, m.Width, m.Height);
    }

    /// <summary>Releases nothing: every layout is created and disposed within one call.</summary>
    public void Dispose() { }
}

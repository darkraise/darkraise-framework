using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// Small renders of develop parameters over a document's develop source, for the Develop panel's preset
/// thumbnails (spec §7.3). The source is box-downsampled once to <see cref="SourceLongEdge"/> and turned
/// to its orientation; every thumbnail is that copy, shrunk to the asked size and run through the
/// compiled plan.
/// <para>Per-pixel chain and vignette only. The neighbourhood stages (sharpening, noise reduction,
/// texture, clarity, dehaze) read the source pyramid tile by tile and are invisible or misleading at
/// thumbnail size, so a thumbnail leaves them out.</para>
/// </summary>
public sealed class DevelopThumbnailRenderer
{
    /// <summary>The long edge of the cached source copy, and the largest thumbnail this answers.</summary>
    public const int SourceLongEdge = 256;

    private const int CacheLimit = 64;

    private readonly Document _document;
    private readonly Lock _gate = new();
    private readonly Dictionary<(DevelopParameters Parameters, int Size), ThumbnailBitmap> _cache = [];
    private TileSurface? _sourcePixels;
    private DevelopOrientation _orientation;
    private ThumbnailBitmap? _source;

    public DevelopThumbnailRenderer(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        _document = document;
    }

    /// <summary>How many times the downsampled source was built.</summary>
    internal int SourceBuildCount { get; private set; }

    /// <summary>How many thumbnails were rendered rather than served from the cache.</summary>
    internal int RenderCount { get; private set; }

    /// <summary>
    /// The thumbnail of <paramref name="parameters"/>, at most <paramref name="maxSize"/> (capped at
    /// <see cref="SourceLongEdge"/>) on its long edge, rendered on the thread pool. Null when the document
    /// holds no develop state.
    /// </summary>
    public Task<ThumbnailBitmap?> RenderAsync(DevelopParameters parameters, int maxSize, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxSize, 1);
        return Task.Run(() => Render(parameters, maxSize, ct), ct);
    }

    private ThumbnailBitmap? Render(DevelopParameters parameters, int maxSize, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        int size = Math.Min(maxSize, SourceLongEdge);
        // Pinned for the whole render: the develop source's tiles are read below, and a concurrent publish
        // releasing this revision must not reclaim them mid-read.
        var rev = _document.Revisions.Pin();
        try
        {
            if (rev.Develop is not { } develop)
                return null;

            ThumbnailBitmap source;
            lock (_gate)
            {
                if (
                    _source is null
                    || !ReferenceEquals(_sourcePixels, develop.Source.Pixels)
                    || _orientation != develop.Geometry.Orientation
                )
                {
                    _source = Orient(
                        LayerThumbnailRenderer.Downsample(develop.Source.Pixels, SourceLongEdge, ct),
                        develop.Geometry.Orientation
                    );
                    _sourcePixels = develop.Source.Pixels;
                    _orientation = develop.Geometry.Orientation;
                    _cache.Clear();
                    SourceBuildCount++;
                }
                if (_cache.TryGetValue((parameters, size), out var cached))
                    return cached;
                source = _source;
            }

            var documentRgbToXyz = _document.Runtime.Color.TryGetProfile(rev.Profile, out var profile)
                ? profile.RgbToXyz
                : Matrix3.SRgbToXyz;
            var plan = CompiledDevelopPlan.Compile(
                parameters,
                PixelDepth.Unorm8,
                documentRgbToXyz,
                camera: DevelopColorSource.For(develop.Source, parameters, develop.CameraProfiles)
            );
            var thumb = Develop(plan, Shrink(source, size), ct);

            lock (_gate)
            {
                RenderCount++;
                // A source rebuilt while this rendered would make this entry describe other pixels.
                if (ReferenceEquals(_source, source))
                {
                    if (_cache.Count >= CacheLimit)
                        _cache.Clear();
                    _cache[(parameters, size)] = thumb;
                }
            }
            return thumb;
        }
        finally
        {
            rev.Release();
        }
    }

    private static ThumbnailBitmap Orient(ThumbnailBitmap source, DevelopOrientation orientation)
    {
        if (orientation == DevelopOrientation.Normal)
            return source;
        var size = new SizeI(source.Width, source.Height);
        var oriented = DevelopGeometry.OrientedSize(orientation, size);
        var toSource = DevelopGeometry.OrientationMatrix(orientation, size).Invert();
        var src = source.Bgra.Span;
        var dst = new byte[oriented.Width * oriented.Height * 4];
        for (int y = 0; y < oriented.Height; y++)
        for (int x = 0; x < oriented.Width; x++)
        {
            var p = toSource.Transform(new PointD(x + 0.5, y + 0.5));
            int sx = Math.Clamp((int)Math.Floor(p.X), 0, size.Width - 1);
            int sy = Math.Clamp((int)Math.Floor(p.Y), 0, size.Height - 1);
            src.Slice((sy * size.Width + sx) * 4, 4).CopyTo(dst.AsSpan((y * oriented.Width + x) * 4, 4));
        }
        return new ThumbnailBitmap
        {
            Width = oriented.Width,
            Height = oriented.Height,
            Bgra = dst,
            HasContent = true,
        };
    }

    private static ThumbnailBitmap Shrink(ThumbnailBitmap source, int maxSize)
    {
        if (Math.Max(source.Width, source.Height) <= maxSize)
            return source;
        var (tw, th) = LayerThumbnailRenderer.FitLongEdge(source.Width, source.Height, maxSize);
        var src = source.Bgra.Span;
        var dst = new byte[tw * th * 4];
        for (int y = 0; y < th; y++)
        {
            var (sy0, sy1) = LayerThumbnailRenderer.SourceSpan(y, th, source.Height);
            for (int x = 0; x < tw; x++)
            {
                var (sx0, sx1) = LayerThumbnailRenderer.SourceSpan(x, tw, source.Width);
                long b = 0,
                    g = 0,
                    r = 0,
                    a = 0;
                int n = 0;
                for (int yy = sy0; yy < sy1; yy++)
                for (int xx = sx0; xx < sx1; xx++)
                {
                    int i = (yy * source.Width + xx) * 4;
                    b += src[i];
                    g += src[i + 1];
                    r += src[i + 2];
                    a += src[i + 3];
                    n++;
                }
                int o = (y * tw + x) * 4;
                dst[o] = (byte)(b / n);
                dst[o + 1] = (byte)(g / n);
                dst[o + 2] = (byte)(r / n);
                dst[o + 3] = (byte)(a / n);
            }
        }
        return new ThumbnailBitmap
        {
            Width = tw,
            Height = th,
            Bgra = dst,
            HasContent = true,
        };
    }

    private static ThumbnailBitmap Develop(CompiledDevelopPlan plan, ThumbnailBitmap source, CancellationToken ct)
    {
        int stride = source.Width * 4;
        var src = source.Bgra.Span;
        var dst = new byte[stride * source.Height];
        // The thumbnail is its own crop frame, so the vignette lands where it does on the full picture.
        var placement = new VignettePlacement(0, Matrix3x2D.Identity, new RectD(0, 0, source.Width, source.Height));
        for (int y = 0; y < source.Height; y++)
        {
            ct.ThrowIfCancellationRequested();
            plan.ProcessRow(src.Slice(y * stride, stride), dst.AsSpan(y * stride, stride), in placement, 0, y);
        }
        return new ThumbnailBitmap
        {
            Width = source.Width,
            Height = source.Height,
            Bgra = dst,
            HasContent = true,
        };
    }
}

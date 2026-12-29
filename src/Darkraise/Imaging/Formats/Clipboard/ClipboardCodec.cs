using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Ingest;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Clipboard;

/// <summary>The forms of a picture on the clipboard.</summary>
public enum ClipboardFormat
{
    /// <summary>A PNG file.</summary>
    Png,

    /// <summary>A <c>CF_DIBV5</c> picture.</summary>
    DibV5,

    /// <summary>A <c>CF_DIB</c> picture.</summary>
    Dib,

    /// <summary>The paths of copied files.</summary>
    HdropPaths,
}

/// <summary>What of a document is copied.</summary>
public enum ClipboardScope
{
    /// <summary>The active layer, within the selection.</summary>
    ActiveLayerInSelection,

    /// <summary>All that shows, within the selection.</summary>
    MergedInSelection,
}

/// <summary>What the host took from the clipboard.</summary>
/// <param name="Format">The form.</param>
/// <param name="Bytes">The bytes, empty for paths.</param>
/// <param name="Paths">The paths, empty for every other form.</param>
public readonly record struct ClipboardPixels(ClipboardFormat Format, ReadOnlyMemory<byte> Bytes, ImmutableArray<string> Paths);

// Decode result ownership (doc 10 §Clipboard codec): a non-null Surface is a brand-new, freshly-written
// tile surface — exactly like a file decode's raw output before DocumentManager.OpenAsync's adoption
// dance. Every one of its tiles still carries its initial writer/rent reference (refcount 1); nothing has
// claimed it yet. A caller that adopts it into a layer tree AddRefs that tree (as every DocumentRevision
// constructor does) and must then Dispose() this result once to drop the transient reference. Because
// the surface is entirely fresh (none of its tiles are shared with any other surface), ReleaseAll's blanket
// walk is exactly equivalent to the TileDeltaSet.ReleaseAfters() handoff OpenAsync performs for the same
// reason — no delta needs to travel with the result. Dispose is the app-reachable form of that release:
// TileSurface.ReleaseAll stays internal because it releases every buffer ref blindly, which is only sound
// on a surface that shares no tile with anything else.
/// <summary>
/// A picture from the clipboard. The caller disposes it once it holds the surface itself, or does not want it.
/// </summary>
/// <param name="Surface">The pixels; null when the clipboard held paths.</param>
/// <param name="RasterFilePaths">The paths of the pictures among the copied files.</param>
/// <param name="HasAlpha">Whether any pixel is not opaque.</param>
public sealed record ClipboardDecodeResult(TileSurface? Surface, ImmutableArray<string> RasterFilePaths, bool HasAlpha)
    : IDisposable
{
    private int _disposed;

    /// <summary>
    /// Drops the transient writer reference described above — the single release the ownership contract
    /// requires. Idempotent: a caller that adopts the surface into a layer tree AddRefs it first, so this
    /// leaves the adopted tree holding the only reference.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
            Surface?.ReleaseAll();
    }
}

/// <summary>A copied picture in every form that is offered to other programs.</summary>
/// <param name="Png">A PNG file.</param>
/// <param name="DibV5">A <c>CF_DIBV5</c> picture.</param>
/// <param name="Dib">A <c>CF_DIB</c> picture.</param>
public sealed record ClipboardPayload(ReadOnlyMemory<byte> Png, ReadOnlyMemory<byte> DibV5, ReadOnlyMemory<byte> Dib);

// PNG/DIBV5/DIB clipboard codec (doc 10 §Clipboard codec; consumed by doc 12 FR-INT-01/02). This type only
// touches byte buffers — CF_BITMAP HBITMAP<->DIBV5 conversion and the actual Win32 clipboard open/set calls
// are app-side (NFR-18). Constructed with the engine's own TileStore (internal), so — like
// DfpWriter — this class is wired up by the engine runtime, not constructed directly by app code.
/// <summary>Turns pictures of the clipboard into pixels and back. The host opens the clipboard itself.</summary>
public sealed class ClipboardCodec
{
    private readonly TileStore _store;
    private readonly ITextBackend? _text;

    internal ClipboardCodec(TileStore store, ITextBackend? text)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _text = text;
    }

    /// <summary>Reads a picture, or the paths of pictures.</summary>
    /// <exception cref="FileFormatException">The bytes cannot be read.</exception>
    public Task<ClipboardDecodeResult> DecodeAsync(ClipboardPixels raw, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return raw.Format switch
        {
            ClipboardFormat.Png => Task.FromResult(DecodePng(raw.Bytes, ct)),
            ClipboardFormat.DibV5 => Task.FromResult(DecodeDib(raw.Bytes.Span, legacy: false)),
            ClipboardFormat.Dib => Task.FromResult(DecodeDib(raw.Bytes.Span, legacy: true)),
            // D27, M1: paths pass through unresolved. Each one becomes a plain raster layer once a paste
            // command adopts it through DocumentManager.OpenAsync's own hardened probe->decode path — that
            // reuse point, not a second decode here, is what keeps CF_HDROP off a duplicate, unhardened
            // probing implementation. The codec never touches the filesystem for this format.
            ClipboardFormat.HdropPaths => Task.FromResult(new ClipboardDecodeResult(null, raw.Paths, HasAlpha: false)),
            _ => throw new NotSupportedException($"Unknown clipboard format {raw.Format}."),
        };
    }

    private ClipboardDecodeResult DecodePng(ReadOnlyMemory<byte> bytes, CancellationToken ct)
    {
        using var sink = new TileRasterSink(_store);
        using (var source = ByteSource.FromMemory(bytes))
            new PngCodec().Decode(source, new DecodeRequest(), sink.AsCodecSink(), ct);
        var decoded = sink.Complete(out var delta);
        delta.Dispose(); // Befores are uniform (no-op); Afters keep their fresh reference — see ClipboardDecodeResult
        return new ClipboardDecodeResult(decoded.Surface, ImmutableArray<string>.Empty, HasAlpha: true);
    }

    private ClipboardDecodeResult DecodeDib(ReadOnlySpan<byte> bytes, bool legacy)
    {
        var (surface, hasAlpha) = DibV5.Decode(bytes, _store, legacy);
        return new ClipboardDecodeResult(surface, ImmutableArray<string>.Empty, hasAlpha);
    }

    /// <summary>Copies a part of a document.</summary>
    /// <exception cref="ArgumentException">The scope is the active layer, and none is given.</exception>
    public Task<ClipboardPayload> EncodeAsync(
        DocumentRevision revision,
        ClipboardScope scope,
        LayerId? activeLayer,
        CancellationToken ct
    )
    {
        ArgumentNullException.ThrowIfNull(revision);
        if (scope == ClipboardScope.ActiveLayerInSelection && activeLayer is null)
            throw new ArgumentException(
                "activeLayer is required for ClipboardScope.ActiveLayerInSelection.",
                nameof(activeLayer)
            );
        ct.ThrowIfCancellationRequested();
        var (pixels, size) = FlattenScope(revision, scope, activeLayer, ct);
        byte[] png;
        using (var buffer = PixelBuffer.Wrap(pixels, size.Width, size.Height, PixelFormat.Bgra8, size.Width * 4))
        using (var output = new MemoryStream())
        {
            new PngCodec().Encode(
                [new EncodeFrame(buffer)],
                output,
                new PngEncoderOptions { ColorType = PngColorType.Rgba, BitDepth = 8 },
                ct
            );
            png = output.ToArray();
        }
        byte[] dibV5 = DibV5.Encode(pixels, size);
        byte[] dib = DibV5.EncodeLegacyDib(pixels, size);
        return Task.FromResult(new ClipboardPayload(png, dibV5, dib));
    }

    // "Copy" (ActiveLayerInSelection) vs "Copy Merged" (MergedInSelection) per doc 12's Clipboard section.
    // An active selection both crops to its bounds and weights alpha by its coverage (doc 04's S2 rule), so
    // a lasso copy carries the shape it was drawn with rather than its bounding rectangle: the active-layer
    // scope takes those weighted pixels straight from FloatingPixels.Lift, and the merged scope — which
    // composites the tree rather than lifting one layer — applies the same rule to the composited result.
    private (byte[] Pixels, SizeI Size) FlattenScope(
        DocumentRevision revision,
        ClipboardScope scope,
        LayerId? activeLayer,
        CancellationToken ct
    )
    {
        var canvas = new RectI(0, 0, revision.CanvasSize.Width, revision.CanvasSize.Height);
        var active = revision.Selection.Active;
        var clip = active.IsActive ? RectI.Intersect(active.Bounds, canvas) : default;
        // an out-of-canvas selection still yields a paste-able buffer, never a 0x0 encode
        bool clipped = !clip.IsEmpty;
        var region = clipped ? clip : canvas;

        byte[] pixels =
            scope == ClipboardScope.MergedInSelection
                ? FlattenMerged(revision, region, clipped, ct)
                : FlattenActiveLayer(revision, activeLayer!.Value, region, clipped, ct);

        // The invariant, applied at the ONE exit rather than at four call sites that would each have to
        // remember it: a clipboard buffer never carries colour beneath a zero alpha.
        ClearFullyTransparent(pixels, region, ct);
        return (pixels, new SizeI(region.Width, region.Height));
    }

    private byte[] FlattenMerged(DocumentRevision revision, RectI region, bool clipped, CancellationToken ct)
    {
        using var compositor = new Compositor(new LayerTreeCompositeProvider(_text), _store);
        var sampler = new CompositeSampler(compositor, _text);
        using var lease = sampler.ReadCompositeRegion(revision, sampler.TakeStamp(), region, belowNode: null, level: 0, ct);
        byte[] pixels = ToBgra8(lease.Pixels, lease.Format);
        // Weighting by a coverage of 255 is the identity — ScaleByCoverage(a, 255) == a exactly, and no
        // pixel is cleared because none has zero coverage — so a fully covered region skips the loop
        // rather than reading a mask pixel per output pixel to multiply by one.
        if (clipped && !MaskCoverage.IsUniformlyOpaque(revision.Selection.Active.Mask, region))
            WeightByCoverage(pixels, revision.Selection.Active.Mask, region, ct);
        return pixels;
    }

    private byte[] FlattenActiveLayer(
        DocumentRevision revision,
        LayerId activeLayer,
        RectI region,
        bool clipped,
        CancellationToken ct
    )
    {
        if (revision.FindLayer(activeLayer) is not RasterLayer layer)
            throw new InvalidLayerOperationException(
                LayerOperationError.RasterizeUnsupported,
                "Copying the active layer requires a raster source layer."
            );
        if (!clipped)
            return ReadRegionBgra8(layer.Surface, layer.Offset, region, ct);

        // Select All, and any other selection covering this region at 255 throughout: the lift below
        // exists to weight alpha by coverage, and at 255 that weighting is the identity. Proving it is
        // O(tiles) against the lift's O(canvas pixels) plus a bounds-sized pixel surface and a
        // bounds-sized coverage mask — about 96 MB plus 24 MB transient on a 24 MP document, to multiply
        // by one. Every other value, 254 included, still takes the lift.
        if (MaskCoverage.IsUniformlyOpaque(revision.Selection.Active.Mask, region))
            return ReadRegionBgra8(layer.Surface, layer.Offset, region, ct);

        using var lifted = FloatingPixels.Lift(revision, activeLayer, _store);
        return ReadRegionBgra8(lifted.Pixels, lifted.Origin, region, ct);
    }

    // A clipboard buffer never carries colour beneath a zero alpha, whichever path produced it.
    //
    // Which paths did was an accident of implementation, not a rule: Lift zeroes a fully transparent
    // pixel, so the coverage-weighted copy cleared, while a direct read carries the layer's own hidden
    // colour, so the no-selection copy did not. The engine stores STRAIGHT alpha, so those bytes are real
    // and routinely non-zero — a PNG decoded from another tool carries them, and so does anything erased
    // by driving alpha down rather than by writing zeroes.
    //
    // Clearing is the direction that cannot surprise anyone. PNG and DIBv5 ignore the bytes either way,
    // but the legacy CF_DIB form has no alpha channel, so carrying them pastes content the person erased
    // back into another program as visible colour. Same reason WeightByCoverage below clears a
    // zero-coverage pixel outright rather than only making it transparent.
    private static void ClearFullyTransparent(byte[] bgra8, RectI region, CancellationToken ct)
    {
        for (int y = 0; y < region.Height; y++)
        {
            ct.ThrowIfCancellationRequested();
            int row = y * region.Width * 4;
            for (int x = 0; x < region.Width; x++)
            {
                int di = row + (x * 4);
                if (bgra8[di + 3] == 0)
                    bgra8.AsSpan(di, 4).Clear();
            }
        }
    }

    // The same coverage rule Lift bakes into a float, applied to an already-composited buffer: alpha carries
    // the weight, so straight-alpha color is left alone. A zero-coverage pixel is cleared outright rather
    // than only made transparent, because the legacy CF_DIB form of the same copy carries no alpha channel
    // and would otherwise paste the unselected content back as a rectangle.
    private static void WeightByCoverage(byte[] bgra8, MaskSurface mask, RectI region, CancellationToken ct)
    {
        using var reader = new MaskPixelReader(mask);
        for (int y = 0; y < region.Height; y++)
        {
            ct.ThrowIfCancellationRequested();
            for (int x = 0; x < region.Width; x++)
            {
                byte coverage = reader.At(region.X + x, region.Y + y);
                int di = (y * region.Width + x) * 4;
                if (coverage == 0)
                {
                    bgra8.AsSpan(di, 4).Clear();
                    continue;
                }
                bgra8[di + 3] = (byte)FloatingPixels.ScaleByCoverage(bgra8[di + 3], coverage);
            }
        }
    }

    // Copies `region` (canvas coordinates) out of a surface whose own (0,0) sits at `origin`, downconverting
    // a 16-bit source to the 8-bit clipboard formats. Coordinates outside the surface read as transparent.
    private static byte[] ReadRegionBgra8(TileSurface surface, PointI origin, RectI region, CancellationToken ct)
    {
        bool is16 = surface.Format.Depth == PixelDepth.Unorm16;
        var dest = new byte[region.Width * region.Height * 4];
        using var reader = new RasterPixelReader(surface);
        for (int y = 0; y < region.Height; y++)
        {
            ct.ThrowIfCancellationRequested();
            int canvasY = region.Y + y;
            for (int x = 0; x < region.Width; x++)
            {
                int canvasX = region.X + x;
                reader.At(canvasX - origin.X, canvasY - origin.Y, is16, out int b, out int g, out int r, out int a);
                if (is16)
                {
                    b >>= 8;
                    g >>= 8;
                    r >>= 8;
                    a >>= 8;
                }
                int di = (y * region.Width + x) * 4;
                dest[di] = (byte)b;
                dest[di + 1] = (byte)g;
                dest[di + 2] = (byte)r;
                dest[di + 3] = (byte)a;
            }
        }
        return dest;
    }

    // The composite lease matches revision.Format (Bgra8 or Bgra16); clipboard DIB/PNG output is always
    // 8-bit, so a 16-bit source is downconverted here (truncating shift, matching the codebase's existing
    // 16->8 preview convention — see LayerThumbnailRenderer/HistogramService).
    private static byte[] ToBgra8(ReadOnlySpan<byte> src, TileFormat format)
    {
        if (format.Depth == PixelDepth.Unorm8)
            return src.ToArray();
        var src16 = MemoryMarshal.Cast<byte, ushort>(src);
        var dst = new byte[src16.Length];
        for (int i = 0; i < dst.Length; i++)
            dst[i] = (byte)(src16[i] >> 8);
        return dst;
    }
}

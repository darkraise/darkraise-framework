using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Gif;
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Formats.WebP;
using Darkraise.Imaging.Memory;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms;

namespace Darkraise.Imaging.Formats.Export;

// FR-FILE-10/17 (doc 10 §Export pipeline): pinned revision -> flatten composite -> optional resize (doc
// 08 kernels) -> optional inline sRGB convert (doc 03's ColorEngine seam; ColorPolicies.PlanExport is
// Stage 7) -> encode -> atomic write. The caller pins the DocumentRevision for the call's duration;
// ExportService never retains or releases it (doc 00 data flow: exports read a pinned revision while
// editing continues on the document).
public sealed class ExportService
{
    public const string NoWebPEncoderNote = "WebP export needs a WebP encoder (EngineOptions.WebPEncoder).";

    private readonly IImageCodecBackend? _systemCodecs;
    private readonly ColorEngine _color;
    private readonly ITextBackend? _text;
    private readonly IWebPEncoder? _webP;
    private readonly string? _webPUnavailableNote;

    internal ExportService(
        IImageCodecBackend? systemCodecs,
        ColorEngine color,
        ITextBackend? text,
        IWebPEncoder? webP = null,
        string? webPUnavailableNote = null
    )
    {
        ArgumentNullException.ThrowIfNull(color);
        _systemCodecs = systemCodecs;
        _color = color;
        _text = text;
        _webP = webP;
        _webPUnavailableNote = webPUnavailableNote;
    }

    // Keyed on the DocumentRevision's own reference identity, not RevisionId: every document's initial
    // revision is id 0, so a per-document-scoped id would alias distinct documents' estimates onto each
    // other. ConditionalWeakTable's key is a weak reference — the inner dictionary (and the Tasks it
    // holds, which close over the revision) never keeps a revision alive past its natural lifetime, even
    // though those Tasks hold a strong reference back to the very revision that owns them; that back-
    // reference-from-value-to-key is exactly the cycle ConditionalWeakTable exists to break. The inner
    // dictionary is keyed on the ExportSettings record itself (not its GetHashCode): record Equals is a
    // full structural compare, so a 32-bit hash collision between two different settings can never alias
    // one settings' estimate onto another's — a hash collision only picks the wrong bucket, Equals still
    // decides membership.
    private readonly ConditionalWeakTable<DocumentRevision, ConcurrentDictionary<ExportSettings, Task<long>>> _estimateCache =
        new();

    public Task<ExportResult> ExportAsync(
        DocumentRevision revision,
        string path,
        ExportSettings settings,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        ArgumentNullException.ThrowIfNull(revision);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(settings);
        return Task.Run(
            () =>
            {
                var warnings = new List<OperationWarning>();
                byte[] bytes = Encode(revision, settings, progress, ct, warnings);
                ct.ThrowIfCancellationRequested();
                progress?.Report(new OperationProgress(null, "Writing"));
                AtomicFile.Replace(path, bytes, AtomicWriteChannel.Export);
                progress?.Report(new OperationProgress(1.0, "Done"));
                return new ExportResult([.. warnings]);
            },
            ct
        );
    }

    // Real encode to an exact byte count (FR-FILE-17): Encode() always fully materializes the encoded
    // bytes (every encoder returns the complete byte[]), so the estimate and a real export share the
    // identical code path and are byte-identical by construction — no separate "counting stream" abstraction
    // exists to build one against. Concurrent identical requests coalesce onto one Task via the cache below;
    // a 300 ms UI-side debounce is the dialog's concern to own (the engine has no timer facility), so this
    // cache is the whole of what this stage provides — see the task report for the full rationale.
    public Task<long> EstimateSizeAsync(DocumentRevision revision, ExportSettings settings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(revision);
        ArgumentNullException.ThrowIfNull(settings);
        var perRevision = _estimateCache.GetValue(revision, static _ => new ConcurrentDictionary<ExportSettings, Task<long>>());
        return perRevision.GetOrAdd(settings, _ => StartEstimate(revision, settings, perRevision, ct));
    }

    private Task<long> StartEstimate(
        DocumentRevision revision,
        ExportSettings settings,
        ConcurrentDictionary<ExportSettings, Task<long>> cache,
        CancellationToken ct
    )
    {
        var task = Task.Run(() => (long)Encode(revision, settings, null, ct).Length, ct);
        // A faulted/cancelled estimate must not poison the cache forever: evict so the next call retries.
        task.ContinueWith(
            t =>
            {
                if (t.IsFaulted || t.IsCanceled)
                    cache.TryRemove(settings, out _);
            },
            TaskScheduler.Default
        );
        return task;
    }

    /// <summary>
    /// The revision's flattened picture as 8-bit straight RGBA in sRGB (modder-adoption spec §3.2): the
    /// composite, the sRGB conversion and the depth reduction an export runs, with no resize, then a
    /// BGRA-to-RGBA swap. The caller pins <paramref name="revision"/> for the call's duration.
    /// </summary>
    public FlattenedImage FlattenToRgba8(DocumentRevision revision, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(revision);
        var (pixels, size, format) = FlattenComposite(revision, ct);
        if (revision.Profile != ColorProfile.SRgb.Id)
            pixels = ConvertToSRgb(pixels, size, format, revision.Profile);
        int pixelCount = size.Width * size.Height;
        byte[] bgra = ConvertDepth(pixels, pixelCount, srcWide: format.Depth == PixelDepth.Unorm16, dstWide: false);
        ct.ThrowIfCancellationRequested();

        var rgba = new byte[pixelCount * 4];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = bgra[i + 2];
            rgba[i + 1] = bgra[i + 1];
            rgba[i + 2] = bgra[i];
            rgba[i + 3] = bgra[i + 3];
        }
        return new FlattenedImage(size, rgba);
    }

    // Batch execution (FR-FILE-11) lands with Stage 9 (bounded parallelism, per-file hardened open,
    // naming-pattern rename). The shapes are reserved now so presets and the batch dialog have a stable
    // contract to build against; invoking it before Stage 9 is a clear, typed stage-boundary rejection —
    // the same pattern CompositeSampler.ReadCompositeRegion uses for its own not-yet-landed level>0 path.
    public Task<BatchReport> ExportBatchAsync(
        BatchRequest request,
        IProgress<BatchProgress>? progress = null,
        CancellationToken ct = default
    ) => throw new NotSupportedException("Batch export lands with Stage 9 (FR-FILE-11).");

    private byte[] Encode(
        DocumentRevision revision,
        ExportSettings s,
        IProgress<OperationProgress>? progress,
        CancellationToken ct,
        List<OperationWarning>? warnings = null
    )
    {
        progress?.Report(new OperationProgress(null, "Compositing"));
        var (pixels, size, format) = FlattenComposite(revision, ct);

        if (s.Resize is { } resize)
        {
            progress?.Report(new OperationProgress(null, "Resizing"));
            (pixels, size) = ResizeExport(pixels, size, format, resize, ct);
        }

        if (s.ColorMode == ExportColorMode.ConvertToSRgb && revision.Profile != ColorProfile.SRgb.Id)
        {
            progress?.Report(new OperationProgress(null, "Converting color"));
            pixels = ConvertToSRgb(pixels, size, format, revision.Profile);
        }

        progress?.Report(new OperationProgress(null, "Encoding"));
        bool srcWide = format.Depth == PixelDepth.Unorm16;
        int pixelCount = size.Width * size.Height;
        var blocks = revision.Metadata.MetadataBlocks;
        // The document holds EXIF from its byte-order mark; the WIC App1 writer this path still uses takes it with the
        // "Exif\0\0" prefix its reader used to hand back.
        var stored = new MetadataBlocks(
            revision.Metadata.ExifBlock.IsEmpty ? null
                : s.Options is JpegOptions ? [.. "Exif\0\0"u8, .. revision.Metadata.ExifBlock.Span]
                : revision.Metadata.ExifBlock.ToArray(),
            revision.Metadata.XmpBlock.IsEmpty ? null : revision.Metadata.XmpBlock.ToArray()
        );
        WarnIfMetadataCannotBeCarried(s, blocks.IsEmpty && stored.IsEmpty, warnings);
        byte[] bytes = s.Options switch
        {
            JpegOptions j => EncodeJpeg(j, pixels, size, srcWide, pixelCount, blocks, s.Metadata, stored),
            PngOptions p => EncodePng(p, pixels, size, srcWide, pixelCount),
            TiffOptions t => EncodeTiff(t, pixels, size, srcWide, pixelCount, blocks, s.Metadata, stored),
            WebPOptions w => EncodeWebP(w, pixels, size, srcWide, pixelCount),
            GifOptions g => EncodeGif(g, pixels, size, srcWide, pixelCount),
            _ => throw new CodecUnavailableException($"{s.Format} export is not implemented in this stage."),
        };

        return bytes;
    }

    private byte[] ConvertToSRgb(byte[] pixels, SizeI size, TileFormat format, ColorProfileId source)
    {
        var layout = format.Depth == PixelDepth.Unorm16 ? PixelLayout.Bgra16Straight : PixelLayout.Bgra8Straight;
        var transform = _color.GetTransform(new ColorTransformKey(source, ColorProfile.SRgb.Id, layout));
        if (transform.IsIdentity)
            return pixels;
        var converted = new byte[pixels.Length];
        transform.Transform(pixels, converted, size.Width * size.Height);
        return converted;
    }

    // ⚠ PNG and WebP carry NO metadata either way (owner decision, 2026-08-09: warn, wire neither).
    // Preserve is the only policy that can go unmet — StripAll is trivially satisfied by a container
    // that writes nothing — so this warns on Preserve alone, and only when there is something to lose.
    private static void WarnIfMetadataCannotBeCarried(ExportSettings s, bool nothingToLose, List<OperationWarning>? warnings)
    {
        if (warnings is null || s.Metadata != MetadataPolicy.Preserve || nothingToLose || s.Options is JpegOptions or TiffOptions)
        {
            return;
        }
        warnings.Add(
            new OperationWarning(
                "export.metadata-not-carried",
                $"{s.Format} cannot carry EXIF or XMP in this build, so the document's metadata was "
                    + "not written to the exported file."
            )
        );
    }

    private byte[] EncodeJpeg(
        JpegOptions j,
        byte[] pixels,
        SizeI size,
        bool srcWide,
        int pixelCount,
        ReadOnlyMemory<byte> metadata,
        MetadataPolicy policy,
        MetadataBlocks stored
    )
    {
        byte[] eightBit = ConvertDepth(pixels, pixelCount, srcWide, dstWide: false);
        return RequireSystem(FileFormat.Jpeg)
            .EncodeJpeg(eightBit, size, j.Quality, j.Subsampling, new MetadataCarry(metadata, policy, stored));
    }

    private static byte[] EncodePng(PngOptions p, byte[] pixels, SizeI size, bool srcWide, int pixelCount)
    {
        bool dstWide = p.Depth == PixelDepthOption.Bpc16;
        byte[] converted = ConvertDepth(pixels, pixelCount, srcWide, dstWide);
        if (!p.Alpha)
            converted = ForceOpaque(converted, pixelCount, dstWide);
        return PngEncoder.Encode(converted, size, dstWide ? TileFormat.Bgra16 : TileFormat.Bgra8);
    }

    private byte[] EncodeTiff(
        TiffOptions t,
        byte[] pixels,
        SizeI size,
        bool srcWide,
        int pixelCount,
        ReadOnlyMemory<byte> metadata,
        MetadataPolicy policy,
        MetadataBlocks stored
    )
    {
        bool dstWide = t.Depth == PixelDepthOption.Bpc16;
        byte[] converted = ConvertDepth(pixels, pixelCount, srcWide, dstWide);
        return RequireSystem(FileFormat.Tiff)
            .EncodeTiff(
                converted,
                size,
                dstWide ? TileFormat.Bgra16 : TileFormat.Bgra8,
                t.Compression,
                new MetadataCarry(metadata, policy, stored)
            );
    }

    private byte[] EncodeWebP(WebPOptions w, byte[] pixels, SizeI size, bool srcWide, int pixelCount)
    {
        if (_webP is null)
            throw new CodecUnavailableException(_webPUnavailableNote ?? NoWebPEncoderNote);
        byte[] eightBit = ConvertDepth(pixels, pixelCount, srcWide, dstWide: false);
        return _webP.Encode(eightBit, size, w.Lossless, w.Quality);
    }

    private static byte[] EncodeGif(GifOptions g, byte[] pixels, SizeI size, bool srcWide, int pixelCount)
    {
        byte[] eightBit = ConvertDepth(pixels, pixelCount, srcWide, dstWide: false);
        using var output = new MemoryStream();
        using (var writer = new GifAnimationWriter(output, size, GifLoop.Once, g.Dither))
        {
            writer.AddFrame(eightBit, 0);
            writer.Finish();
        }
        return output.ToArray();
    }

    private IImageCodecBackend RequireSystem(FileFormat format) =>
        _systemCodecs is { } codecs && codecs.EncodeFormats.Contains(format)
            ? codecs
            : throw new CodecUnavailableException($"{format} export needs a system codec backend (EngineOptions.SystemCodecs).");

    // The flattened composite always reads out at the document's own bit depth (revision.Format); PNG and
    // TIFF pick their own output depth independently (FormatOptions.Depth), so a mismatch converts here,
    // exact-integer per doc 03 (DepthMath.Expand8To16 / Reduce16To8). JPEG has no depth option — it
    // always forces 8bpc, matching the JPEG encoder's fixed Bgra8 frame.
    private static byte[] ConvertDepth(byte[] src, int pixelCount, bool srcWide, bool dstWide)
    {
        if (srcWide == dstWide)
            return src;
        if (dstWide)
        {
            var dst = new byte[pixelCount * 8];
            for (int i = 0; i < pixelCount; i++)
            {
                int si = i * 4,
                    di = i * 8;
                WriteU16(dst, di + 0, DepthMath.Expand8To16(src[si + 0]));
                WriteU16(dst, di + 2, DepthMath.Expand8To16(src[si + 1]));
                WriteU16(dst, di + 4, DepthMath.Expand8To16(src[si + 2]));
                WriteU16(dst, di + 6, DepthMath.Expand8To16(src[si + 3]));
            }
            return dst;
        }
        else
        {
            var dst = new byte[pixelCount * 4];
            for (int i = 0; i < pixelCount; i++)
            {
                int si = i * 8,
                    di = i * 4;
                dst[di + 0] = DepthMath.Reduce16To8(ReadU16(src, si + 0));
                dst[di + 1] = DepthMath.Reduce16To8(ReadU16(src, si + 2));
                dst[di + 2] = DepthMath.Reduce16To8(ReadU16(src, si + 4));
                dst[di + 3] = DepthMath.Reduce16To8(ReadU16(src, si + 6));
            }
            return dst;
        }
    }

    // PNG's "Alpha: false" still writes an RGBA file (the encoder has no 24bpp true-color path), so
    // "no alpha" means the export carries no transparency rather than a narrower pixel format.
    private static byte[] ForceOpaque(byte[] pixels, int pixelCount, bool wide)
    {
        var dst = (byte[])pixels.Clone();
        if (wide)
            for (int i = 0; i < pixelCount; i++)
            {
                int o = i * 8 + 6;
                dst[o] = 0xFF;
                dst[o + 1] = 0xFF;
            }
        else
            for (int i = 0; i < pixelCount; i++)
                dst[i * 4 + 3] = 0xFF;
        return dst;
    }

    private static ushort ReadU16(byte[] buffer, int offset) => (ushort)(buffer[offset] | (buffer[offset + 1] << 8));

    private static void WriteU16(byte[] buffer, int offset, ushort value)
    {
        buffer[offset] = (byte)(value & 0xFF);
        buffer[offset + 1] = (byte)((value >> 8) & 0xFF);
    }

    // The flattened, whole-canvas composite (Stage 2's CompositeSampler.ReadCompositeRegion seam,
    // mirroring DfpPreview's approach): a private scratch TileStore backs only the compositor's OWN
    // output-tile cache — every layer surface keeps reading through its own creation-time store, so this
    // never touches the document's real tile pool or memory budget. Disposed with the Compositor once
    // the region is read.
    private (byte[] Pixels, SizeI Size, TileFormat Format) FlattenComposite(DocumentRevision revision, CancellationToken ct)
    {
        var size = revision.CanvasSize;
        var format = revision.Format;
        var memory = new MemoryManager(MemoryManager.MinimumBudgetBytes);
        var store = new TileStore
        {
            Pool = new TileBufferPool(memory),
            Interns = new UniformValueTable(),
            Memory = memory,
            Diagnostics = new EngineDiagnostics(),
        };
        using var compositor = new Compositor(new LayerTreeCompositeProvider(_text), store);
        var sampler = new CompositeSampler(compositor, _text);
        using var lease = sampler.ReadCompositeRegion(
            revision,
            sampler.TakeStamp(),
            new RectI(0, 0, size.Width, size.Height),
            belowNode: null,
            level: 0,
            ct
        );
        return (lease.Pixels.ToArray(), size, format);
    }

    private static SizeI ComputeResizedSize(SizeI src, ResizeOnExport resize)
    {
        double scaleX,
            scaleY;
        switch (resize.Axis)
        {
            case ResizeAxis.Width:
                scaleX = resize.Value / src.Width;
                scaleY = scaleX;
                break;
            case ResizeAxis.Height:
                scaleY = resize.Value / src.Height;
                scaleX = scaleY;
                break;
            case ResizeAxis.Percent:
                scaleX = scaleY = resize.Value / 100.0;
                break;
            default: // LongEdge
                double longEdge = Math.Max(src.Width, src.Height);
                scaleX = scaleY = resize.Value / longEdge;
                break;
        }
        int w = Math.Max(1, (int)Math.Round(src.Width * scaleX, MidpointRounding.AwayFromZero));
        int h = Math.Max(1, (int)Math.Round(src.Height * scaleY, MidpointRounding.AwayFromZero));
        return new SizeI(w, h);
    }

    // Resize-on-export (doc 08 kernels, same quality as Image Size): always a pure axis-aligned scale, so
    // it takes the same nearest-vs-weighted split ResizeImageCommand's Resampler takes for a scale-only
    // affine, reusing the identical kernel math (ResampleKernels.BuildWeights, Resampler.MaxCount/Resolve)
    // directly against the flat composite buffer instead of through a TileSurface — the composite is
    // already one flat plane, so the tile/undo machinery Resampler needs for a live document has nothing
    // to attach to here.
    private static (byte[] Pixels, SizeI Size) ResizeExport(
        byte[] src,
        SizeI srcSize,
        TileFormat format,
        ResizeOnExport resize,
        CancellationToken ct
    )
    {
        var dstSize = ComputeResizedSize(srcSize, resize);
        if (dstSize == srcSize)
            return (src, srcSize);

        bool wide = format.Depth == PixelDepth.Unorm16;
        int bpp = format.BytesPerPixel;
        int srcStride = srcSize.Width * bpp;
        int dstStride = dstSize.Width * bpp;
        var dst = new byte[dstSize.Height * dstStride];

        if (resize.Filter == ResampleFilter.Nearest)
            ResampleNearest(src, srcSize, srcStride, bpp, wide, dst, dstSize, dstStride, ct);
        else
            ResampleWeighted(src, srcSize, srcStride, bpp, wide, dst, dstSize, dstStride, resize.Filter, ct);
        return (dst, dstSize);
    }

    private static void ResampleNearest(
        byte[] src,
        SizeI srcSize,
        int srcStride,
        int bpp,
        bool wide,
        byte[] dst,
        SizeI dstSize,
        int dstStride,
        CancellationToken ct
    )
    {
        double invScaleX = (double)srcSize.Width / dstSize.Width;
        double invScaleY = (double)srcSize.Height / dstSize.Height;
        for (int dy = 0; dy < dstSize.Height; dy++)
        {
            ct.ThrowIfCancellationRequested();
            int sy = Math.Min(srcSize.Height - 1, (int)((dy + 0.5) * invScaleY));
            int srcRow = sy * srcStride,
                dstRow = dy * dstStride;
            for (int dx = 0; dx < dstSize.Width; dx++)
            {
                int sx = Math.Min(srcSize.Width - 1, (int)((dx + 0.5) * invScaleX));
                ReadPixel(src, srcRow + sx * bpp, wide, out int r, out int g, out int b, out int a);
                WritePixel(dst, dstRow + dx * bpp, wide, r, g, b, a);
            }
        }
    }

    private static void ResampleWeighted(
        byte[] src,
        SizeI srcSize,
        int srcStride,
        int bpp,
        bool wide,
        byte[] dst,
        SizeI dstSize,
        int dstStride,
        ResampleFilter filter,
        CancellationToken ct
    )
    {
        double invScaleX = (double)srcSize.Width / dstSize.Width;
        double invScaleY = (double)srcSize.Height / dstSize.Height;
        double scaleX = Math.Max(1.0, invScaleX);
        double scaleY = Math.Max(1.0, invScaleY);
        int maxVal = wide ? 65535 : 255;
        double invMax = 1.0 / maxVal;

        int maxCountX = Resampler.MaxCount(filter, scaleX);
        int maxCountY = Resampler.MaxCount(filter, scaleY);

        var wxFlat = new double[dstSize.Width * maxCountX];
        var sxStart = new int[dstSize.Width];
        var sxCount = new int[dstSize.Width];
        var wxTmp = new double[maxCountX];
        for (int dx = 0; dx < dstSize.Width; dx++)
        {
            double cx = (invScaleX * (dx + 0.5)) - 0.5;
            var (s0, c) = ResampleKernels.BuildWeights(filter, cx, scaleX, wxTmp);
            sxStart[dx] = s0;
            sxCount[dx] = c;
            for (int k = 0; k < c; k++)
                wxFlat[(dx * maxCountX) + k] = wxTmp[k];
        }

        // Pass 1 (horizontal): premultiplied float intermediate, one row per source row.
        var inter = new float[dstSize.Width * srcSize.Height * 4];
        for (int sy = 0; sy < srcSize.Height; sy++)
        {
            ct.ThrowIfCancellationRequested();
            int rowBase = sy * srcStride;
            for (int dx = 0; dx < dstSize.Width; dx++)
            {
                double accR = 0,
                    accG = 0,
                    accB = 0,
                    accA = 0;
                int start = sxStart[dx],
                    c = sxCount[dx],
                    wBase = dx * maxCountX;
                for (int k = 0; k < c; k++)
                {
                    int sx = start + k;
                    if ((uint)sx >= (uint)srcSize.Width)
                        continue;
                    ReadPixel(src, rowBase + (sx * bpp), wide, out int r, out int g, out int b, out int a);
                    double w = wxFlat[wBase + k];
                    double an = a * invMax;
                    accR += w * r * an;
                    accG += w * g * an;
                    accB += w * b * an;
                    accA += w * a;
                }
                int p = ((sy * dstSize.Width) + dx) * 4;
                inter[p] = (float)accR;
                inter[p + 1] = (float)accG;
                inter[p + 2] = (float)accB;
                inter[p + 3] = (float)accA;
            }
        }

        var wyFlat = new double[dstSize.Height * maxCountY];
        var syStart = new int[dstSize.Height];
        var syCount = new int[dstSize.Height];
        var wyTmp = new double[maxCountY];
        for (int dy = 0; dy < dstSize.Height; dy++)
        {
            double cy = (invScaleY * (dy + 0.5)) - 0.5;
            var (s0, c) = ResampleKernels.BuildWeights(filter, cy, scaleY, wyTmp);
            syStart[dy] = s0;
            syCount[dy] = c;
            for (int k = 0; k < c; k++)
                wyFlat[(dy * maxCountY) + k] = wyTmp[k];
        }

        // Pass 2 (vertical): filter the premultiplied intermediate, un-premultiply at store.
        for (int dy = 0; dy < dstSize.Height; dy++)
        {
            ct.ThrowIfCancellationRequested();
            int start = syStart[dy],
                c = syCount[dy],
                wBase = dy * maxCountY;
            int dstRow = dy * dstStride;
            for (int dx = 0; dx < dstSize.Width; dx++)
            {
                double accR = 0,
                    accG = 0,
                    accB = 0,
                    accA = 0;
                for (int k = 0; k < c; k++)
                {
                    int sy = start + k;
                    if ((uint)sy >= (uint)srcSize.Height)
                        continue;
                    double w = wyFlat[wBase + k];
                    int p = ((sy * dstSize.Width) + dx) * 4;
                    accR += w * inter[p];
                    accG += w * inter[p + 1];
                    accB += w * inter[p + 2];
                    accA += w * inter[p + 3];
                }
                var (r, g, b, a) = Resampler.Resolve(accR, accG, accB, accA, maxVal);
                WritePixel(dst, dstRow + (dx * bpp), wide, r, g, b, a);
            }
        }
    }

    private static void ReadPixel(byte[] src, int o, bool wide, out int r, out int g, out int b, out int a)
    {
        if (wide)
        {
            b = src[o] | (src[o + 1] << 8);
            g = src[o + 2] | (src[o + 3] << 8);
            r = src[o + 4] | (src[o + 5] << 8);
            a = src[o + 6] | (src[o + 7] << 8);
        }
        else
        {
            b = src[o];
            g = src[o + 1];
            r = src[o + 2];
            a = src[o + 3];
        }
    }

    private static void WritePixel(byte[] dst, int o, bool wide, int r, int g, int b, int a)
    {
        if (wide)
        {
            dst[o] = (byte)(b & 0xFF);
            dst[o + 1] = (byte)((b >> 8) & 0xFF);
            dst[o + 2] = (byte)(g & 0xFF);
            dst[o + 3] = (byte)((g >> 8) & 0xFF);
            dst[o + 4] = (byte)(r & 0xFF);
            dst[o + 5] = (byte)((r >> 8) & 0xFF);
            dst[o + 6] = (byte)(a & 0xFF);
            dst[o + 7] = (byte)((a >> 8) & 0xFF);
        }
        else
        {
            dst[o] = (byte)b;
            dst[o + 1] = (byte)g;
            dst[o + 2] = (byte)r;
            dst[o + 3] = (byte)a;
        }
    }
}

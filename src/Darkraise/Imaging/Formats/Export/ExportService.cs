using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Ico;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.Pnm;
using Darkraise.Imaging.Codecs.Qoi;
using Darkraise.Imaging.Codecs.Tga;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Memory;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms;
using Darkraise.IO;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Formats.Export;

// FR-FILE-10/17 (doc 10 §Export pipeline): pinned revision -> flatten composite -> optional resize (doc
// 08 kernels) -> optional inline sRGB convert (doc 03's ColorEngine seam; ColorPolicies.PlanExport is
// Stage 7) -> encode -> atomic write. The caller pins the DocumentRevision for the call's duration;
// ExportService never retains or releases it (doc 00 data flow: exports read a pinned revision while
// editing continues on the document).
/// <summary>Writes documents to files of other formats.</summary>
public sealed class ExportService
{
    /// <summary>The message when no codec of the engine writes WebP.</summary>
    public const string NoWebPEncoderNote = "WebP export needs a codec that encodes webp (EngineOptions.Codecs).";

    private readonly global::Darkraise.Imaging.Codecs.CodecRegistry _codecs;
    private readonly ColorEngine _color;
    private readonly ITextBackend? _text;
    private readonly string? _webPUnavailableNote;

    internal ExportService(
        global::Darkraise.Imaging.Codecs.CodecRegistry codecs,
        ColorEngine color,
        ITextBackend? text,
        string? webPUnavailableNote = null
    )
    {
        ArgumentNullException.ThrowIfNull(codecs);
        ArgumentNullException.ThrowIfNull(color);
        _codecs = codecs;
        _color = color;
        _text = text;
        _webPUnavailableNote = webPUnavailableNote;
    }

    private static readonly (IcoSizes Size, int Side)[] IconSides =
    [
        (IcoSizes.S16, 16),
        (IcoSizes.S24, 24),
        (IcoSizes.S32, 32),
        (IcoSizes.S48, 48),
        (IcoSizes.S64, 64),
        (IcoSizes.S128, 128),
        (IcoSizes.S256, 256),
    ];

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
    private readonly ConditionalWeakTable<DocumentRevision, ConcurrentDictionary<ExportSettings, SharedEstimate>> _estimateCache =
        new();

    /// <summary>Writes a revision of a document to a file. The caller pins the revision until the task ends.</summary>
    /// <exception cref="ArgumentException">The format does not match its options.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The size of <see cref="ExportSettings.Resize"/> is not a number above 0.</exception>
    /// <exception cref="DocumentLimitException">The resized picture is over the <see cref="DocumentLimits"/>.</exception>
    /// <exception cref="CodecUnavailableException">No codec writes the format.</exception>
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
    /// <summary>
    /// Estimates the bytes an export would write. The same question asked twice is answered once: callers share the work,
    /// and each one's token ends only its own wait. The work stops when every caller has cancelled.
    /// </summary>
    /// <param name="revision">The revision, pinned by the caller until the task ends.</param>
    /// <param name="settings">The export's settings.</param>
    /// <param name="ct">Cancels this caller's wait.</param>
    /// <returns>The size in bytes.</returns>
    public Task<long> EstimateSizeAsync(DocumentRevision revision, ExportSettings settings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(revision);
        ArgumentNullException.ThrowIfNull(settings);
        if (ct.IsCancellationRequested)
            return Task.FromCanceled<long>(ct);
        var perRevision = _estimateCache.GetValue(
            revision,
            static _ => new ConcurrentDictionary<ExportSettings, SharedEstimate>()
        );
        while (true)
        {
            var shared = perRevision.GetOrAdd(settings, _ => new SharedEstimate());
            if (shared.TryJoin(stop => StartEstimate(revision, settings, shared, perRevision, stop), ct) is { } joined)
                return joined;
            perRevision.TryRemove(new(settings, shared));
        }
    }

    private Task<long> StartEstimate(
        DocumentRevision revision,
        ExportSettings settings,
        SharedEstimate shared,
        ConcurrentDictionary<ExportSettings, SharedEstimate> cache,
        CancellationToken stop
    )
    {
        // Held for the encode's own lifetime: the caller that started it may cancel and drop its pin while the encode
        // still reads the tiles for another caller.
        if (!revision.TryRetain())
            return Task.FromException<long>(new ObjectDisposedException(nameof(DocumentRevision)));
        var task = Task.Run(
            () =>
            {
                try
                {
                    return (long)Encode(revision, settings, null, stop).Length;
                }
                finally
                {
                    revision.Release();
                }
            },
            CancellationToken.None // a skipped body would never release the revision
        );
        // A faulted/cancelled estimate must not poison the cache forever: evict so the next call retries.
        task.ContinueWith(
            t =>
            {
                if (!t.IsCompletedSuccessfully)
                {
                    _ = t.Exception; // nobody else observes it once every caller has cancelled
                    cache.TryRemove(new(settings, shared));
                }
            },
            TaskScheduler.Default
        );
        return task;
    }

    // One encode and the callers waiting for it, counted by token.
    [SuppressMessage(
        "Design",
        "CA1001:Types that own disposable fields should be disposable",
        Justification = "The source has neither a timer nor a wait handle, and lives as long as the cache holds the estimate."
    )]
    private sealed class SharedEstimate
    {
        private readonly Lock _gate = new();
        private readonly CancellationTokenSource _stop = new();
        private readonly Dictionary<CancellationToken, Task<long>> _callers = [];
        private Task<long>? _work;
        private int _waiting;
        private bool _abandoned;

        // The work as this caller sees it, starting it for the first one; null when every earlier caller has given up,
        // so the work is being cancelled.
        public Task<long>? TryJoin(Func<CancellationToken, Task<long>> start, CancellationToken ct)
        {
            lock (_gate)
            {
                if (_abandoned)
                    return null;
                _work ??= start(_stop.Token);
                if (_callers.TryGetValue(ct, out var same))
                    return same;
                if (_work.IsCompleted)
                    return _work;
                _waiting++;
                return _callers[ct] = ct.CanBeCanceled ? WaitAsync(_work, ct) : _work;
            }
        }

        private async Task<long> WaitAsync(Task<long> work, CancellationToken ct)
        {
            try
            {
                return await work.WaitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                lock (_gate)
                {
                    _callers.Remove(ct);
                    _abandoned = --_waiting == 0 && !work.IsCompleted;
                    if (_abandoned)
                        _stop.Cancel();
                }
                throw;
            }
        }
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
    /// <summary>Not built yet: always throws.</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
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
        ExportSettings.CheckFormatMatchesOptions(s.Format, s.Options);
        if (s.Resize is { } asked)
            DocumentLimits.Validate(ComputeResizedSize(revision.CanvasSize, asked));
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
        string formatId = s.Format;
        var (options, depth) = EncoderOptionsOf(s.Options);
        bool dstWide = depth == PixelDepthOption.Bpc16;
        IImageCodec codec =
            _codecs.Find(formatId, CodecCapabilities.Encode)
            ?? throw new CodecUnavailableException(
                formatId == "webp"
                    ? _webPUnavailableNote ?? NoWebPEncoderNote
                    : $"Export needs a codec that encodes {formatId} (EngineOptions.Codecs)."
            );

        // The profile says what the pixels mean, so it is written under StripAll too; the policy decides the
        // other three blocks.
        var metadata = revision.Metadata;
        var unreadable = new List<MetadataWarning>();
        var carried = MetadataFilter.Filter(
            new ImageMetadata(
                ExportedProfile(revision, s),
                metadata.ExifBlock.IsEmpty ? null : metadata.ExifBlock.ToArray(),
                metadata.XmpBlock.IsEmpty ? null : metadata.XmpBlock.ToArray(),
                metadata.IptcBlock.IsEmpty ? null : metadata.IptcBlock.ToArray()
            ),
            Scope(s.Metadata),
            unreadable
        );
        WarnUnreadable(unreadable, s.Metadata, warnings);
        WarnIfMetadataCannotBeCarried(codec, carried, warnings);
        if (!codec.MetadataSupport.HasFlag(MetadataSupport.IccProfile))
            carried = carried with { IccProfile = null };
        // Decision 21: a JPEG holds a packet over one segment as extended XMP, which the metadata writer lays out
        // over the encoded file. A packet that did not parse cannot be split, so it meets the size check below.
        byte[]? extendedXmp = null;
        if (
            formatId == "jpeg"
            && carried.Xmp is { } xmp
            && xmp.Length > MetadataBlockLimits.For(formatId, MetadataBlock.Xmp)
            && !unreadable.Exists(w => w.Kind == MetadataWarningKind.Xmp)
        )
        {
            extendedXmp = xmp;
            carried = carried with { Xmp = null };
        }
        carried = DropOversizeMetadata(codec, carried, warnings);
        if (carried is not { IccProfile: null, Exif: null, Xmp: null, Iptc: null })
            options = options with { Metadata = carried };

        byte[] converted = ConvertDepth(pixels, pixelCount, srcWide, dstWide);
        List<EncodeFrame> frames = s.Options is IcoOptions icon
            ? IconFrames(converted, size, icon.Sizes, s.Resize?.Filter ?? ResampleFilter.Lanczos3, ct)
            : [new EncodeFrame(Wrap(converted, size, s.Options, codec, dstWide))];
        using var output = new MemoryStream();
        _codecs.Encode(formatId, frames, output, options, ct);
        return extendedXmp is null ? output.ToArray() : WithExtendedXmp(output, extendedXmp, codec, warnings, ct);
    }

    private static (EncoderOptions Options, PixelDepthOption Depth) EncoderOptionsOf(FormatOptions options)
    {
        const PixelDepthOption Eight = PixelDepthOption.Bpc8;
        return options switch
        {
            JpegOptions j => (new JpegEncoderOptions { Quality = j.Quality, Subsampling = j.Subsampling }, Eight),
            PngOptions p => (
                new PngEncoderOptions
                {
                    ColorType = p.Alpha ? PngColorType.Rgba : PngColorType.Rgb,
                    BitDepth = p.Depth == PixelDepthOption.Bpc16 ? 16 : 8,
                },
                p.Depth
            ),
            TiffOptions t => (new TiffEncoderOptions { Compression = t.Compression }, t.Depth),
            WebPOptions w => (new WebPEncoderOptions { Lossless = w.Lossless, Quality = w.Quality }, Eight),
            GifOptions g => (
                new GifEncoderOptions { Dither = g.Dither ? PaletteDither.FloydSteinberg : PaletteDither.None, LoopCount = 1 },
                Eight
            ),
            BmpOptions b => (new BmpEncoderOptions { Depth = b.Alpha ? BmpDepth.Auto : BmpDepth.Rgb24 }, Eight),
            TgaOptions t => (new TgaEncoderOptions { Kind = t.Alpha ? TgaKind.Auto : TgaKind.TrueColor24, Rle = t.Rle }, Eight),
            PnmOptions p => (new PnmEncoderOptions(), p.Depth),
            QoiOptions => (new QoiEncoderOptions(), Eight),
            IcoOptions => (new IcoEncoderOptions(), Eight),
            AvifOptions a => (new AvifEncoderOptions { Lossless = a.Lossless, Quality = a.Quality }, a.Depth),
            HeicOptions h => (new HeicEncoderOptions { Quality = h.Quality }, h.Depth),
            JpegXlOptions { Lossless: true } x => (new JpegXlEncoderOptions { Lossless = true }, x.Depth),
            JpegXlOptions x => (new JpegXlEncoderOptions { Distance = (float)x.Distance }, x.Depth),
            Jpeg2000Options { Lossless: true } k => (new Jpeg2000EncoderOptions(), k.Depth),
            // OpenJPEG stores a last ratio of 1 exactly, which needs the reversible wavelet.
            Jpeg2000Options k => (
                new Jpeg2000EncoderOptions { CompressionRatios = [k.Ratio], Reversible = k.Ratio == 1 },
                k.Depth
            ),
            _ => throw new CodecUnavailableException($"{options.GetType().Name} export is not implemented in this stage."),
        };
    }

    private static PixelBuffer Wrap(byte[] bgra, SizeI size, FormatOptions options, IImageCodec codec, bool wide)
    {
        bool alpha = options switch
        {
            PnmOptions p => p.Alpha,
            QoiOptions q => q.Alpha,
            JpegXlOptions or Jpeg2000Options => !ExportPixels.IsOpaque(bgra, wide),
            _ => true,
        };
        if (options is PngOptions { Alpha: false })
            bgra = ForceOpaque(bgra, size.Width * size.Height, wide);
        PixelFormat format = ExportPixels.Choose(codec.EncodeFormats, wide, alpha);
        if (!alpha && format != PixelFormat.Rgb8 && format != PixelFormat.Rgb16)
            bgra = ForceOpaque(bgra, size.Width * size.Height, wide);
        PixelBuffer buffer = PixelBuffer.Wrap(
            ExportPixels.Convert(bgra, wide, format),
            size.Width,
            size.Height,
            format,
            format.MinStride(0, size.Width)
        );
        buffer.Orientation = 1;
        return buffer;
    }

    private static List<EncodeFrame> IconFrames(
        byte[] pixels,
        SizeI size,
        IcoSizes sizes,
        ResampleFilter filter,
        CancellationToken ct
    )
    {
        int longEdge = Math.Max(size.Width, size.Height);
        List<int> sides = [.. IconSides.Where(s => sizes.HasFlag(s.Size)).Select(s => s.Side)];
        if (sides.Count == 0)
            throw new ArgumentException("An icon needs at least one size.", nameof(sizes));
        sides.RemoveAll(side => side > longEdge);
        if (sides.Count == 0)
            sides.Add(longEdge);

        var frames = new List<EncodeFrame>(sides.Count);
        foreach (int side in sides)
        {
            var (scaled, fitted) = ResizeExport(
                pixels,
                size,
                TileFormat.Bgra8,
                new ResizeOnExport(ResizeAxis.LongEdge, side, filter),
                ct
            );
            frames.Add(
                new EncodeFrame(
                    PixelBuffer.Wrap(
                        ExportPixels.Square(scaled, fitted.Width, fitted.Height),
                        side,
                        side,
                        PixelFormat.Bgra8,
                        side * 4
                    )
                )
            );
        }
        return frames;
    }

    private static MetadataScope Scope(MetadataPolicy policy) =>
        policy switch
        {
            MetadataPolicy.Preserve => MetadataScope.All,
            MetadataPolicy.StripLocation => MetadataScope.NoLocation,
            MetadataPolicy.CopyrightOnly => MetadataScope.RightsOnly,
            MetadataPolicy.StripAll => MetadataScope.None,
            _ => throw new ArgumentOutOfRangeException(nameof(policy), policy, "Unknown metadata policy."),
        };

    // A block that did not parse or is incomplete is written as stored under Preserve; any other policy cannot
    // filter it, so it was left out.
    private static void WarnUnreadable(List<MetadataWarning> unreadable, MetadataPolicy policy, List<OperationWarning>? warnings)
    {
        if (warnings is null)
            return;
        foreach (var block in unreadable)
        {
            warnings.Add(
                policy == MetadataPolicy.Preserve
                    ? new OperationWarning(
                        "export.metadata-unreadable",
                        $"The document's {block.Kind} block could not be read ({block.Message}), so it was written as stored."
                    )
                    : new OperationWarning(
                        "export.metadata-not-carried",
                        $"The document's {block.Kind} block could not be read ({block.Message}), so the {policy} policy "
                            + "could not be applied to it and it was not written to the exported file."
                    )
            );
        }
    }

    // The encoded JPEG, rewritten in place with the packet as extended XMP; a packet the writer refuses is left out,
    // because a metadata failure never fails an export.
    private static byte[] WithExtendedXmp(
        MemoryStream encoded,
        byte[] xmp,
        IImageCodec codec,
        List<OperationWarning>? warnings,
        CancellationToken ct
    )
    {
        using var source = ByteSource.FromMemory(encoded.GetBuffer().AsMemory(0, (int)encoded.Length));
        using var rewritten = new MemoryStream((int)encoded.Length + xmp.Length + (xmp.Length / 8));
        try
        {
            MetadataWriter.Rewrite(source, rewritten, new MetadataEdit().SetXmpPacket(xmp), cancellationToken: ct);
            return rewritten.ToArray();
        }
        catch (Exception e) when (e is FileFormatException or NotSupportedException)
        {
            warnings?.Add(
                new OperationWarning(
                    "export.metadata-not-carried",
                    $"{codec.Format.DisplayName} could not carry this document's XMP as extended XMP ({e.Message}), so that "
                        + "metadata was not written to the exported file."
                )
            );
            return encoded.ToArray();
        }
    }

    private byte[] ConvertToSRgb(byte[] pixels, SizeI size, TileFormat format, ColorProfileId source)
    {
        var pixelFormat = format.Depth == PixelDepth.Unorm16 ? PixelFormat.Bgra16 : PixelFormat.Bgra8;
        var transform = _color.GetTransform(new ColorTransformKey(source, ColorProfile.SRgb.Id, pixelFormat));
        if (transform.IsIdentity)
            return pixels;
        var converted = new byte[pixels.Length];
        transform.Transform(pixels, converted, size.Width * size.Height);
        return converted;
    }

    // The profile of the pixels as they are written, or null where a file without a profile says the same: after a
    // conversion to sRGB, for an sRGB document, and for a profile id the engine cannot resolve, whose transforms
    // already take the document for sRGB.
    private byte[]? ExportedProfile(DocumentRevision revision, ExportSettings s)
    {
        if (s.ColorMode == ExportColorMode.ConvertToSRgb || revision.Profile == ColorProfile.SRgb.Id)
            return null;
        return _color.TryGetProfile(revision.Profile, out var profile) ? profile.ToIcc().ToArray() : null;
    }

    // One warning naming every block the export holds and the codec cannot write. Under StripAll the only block
    // is the profile of a document that is not sRGB.
    private static void WarnIfMetadataCannotBeCarried(IImageCodec codec, ImageMetadata carried, List<OperationWarning>? warnings)
    {
        if (warnings is null)
            return;
        MetadataSupport support = codec.MetadataSupport;
        List<string> dropped = [];
        if (carried.IccProfile is not null && !support.HasFlag(MetadataSupport.IccProfile))
            dropped.Add("an ICC profile");
        if (carried.Exif is not null && !support.HasFlag(MetadataSupport.Exif))
            dropped.Add("EXIF");
        if (carried.Xmp is not null && !support.HasFlag(MetadataSupport.Xmp))
            dropped.Add("XMP");
        if (carried.Iptc is not null && !support.HasFlag(MetadataSupport.Iptc))
            dropped.Add("IPTC");
        if (dropped.Count == 0)
            return;
        warnings.Add(
            new OperationWarning(
                "export.metadata-not-carried",
                $"{codec.Format.DisplayName} cannot carry {string.Join(" or ", dropped)} in this build, so that metadata was "
                    + "not written to the exported file."
            )
        );
    }

    // A block larger than the format's encoder writes would make the encode fail, so it is left out of the
    // export instead. EXIF is measured as the encoder will write it, after the orientation-1 stamp; the frame
    // handed to the encoder is always upright.
    private static ImageMetadata DropOversizeMetadata(IImageCodec codec, ImageMetadata carried, List<OperationWarning>? warnings)
    {
        string formatId = codec.Format.Id;
        byte[]? icc = carried.IccProfile;
        if (icc is not null && TooLarge(formatId, MetadataBlock.IccProfile, icc.Length, "an ICC profile", codec, warnings))
            icc = null;
        byte[]? exif = carried.Exif;
        if (
            exif is not null
            && MetadataBlockLimits.For(formatId, MetadataBlock.Exif) is not null
            && TooLarge(formatId, MetadataBlock.Exif, ExifOrientation.Stamp(exif, 1)!.Length, "EXIF", codec, warnings)
        )
            exif = null;
        byte[]? xmp = carried.Xmp;
        if (xmp is not null && TooLarge(formatId, MetadataBlock.Xmp, xmp.Length, "XMP", codec, warnings))
            xmp = null;
        // GIF writes the packet raw, where a 0x00 byte would end the block (GifCodec refuses it).
        if (xmp is not null && formatId == "gif" && xmp.AsSpan().Contains((byte)0))
        {
            warnings?.Add(
                new OperationWarning(
                    "export.metadata-not-carried",
                    $"{codec.Format.DisplayName} writes XMP as raw bytes and this document's XMP holds a 0x00 byte, so that "
                        + "metadata was not written to the exported file."
                )
            );
            xmp = null;
        }
        byte[]? iptc = carried.Iptc;
        if (iptc is not null && TooLarge(formatId, MetadataBlock.Iptc, iptc.Length, "IPTC", codec, warnings))
            iptc = null;
        return carried with { IccProfile = icc, Exif = exif, Xmp = xmp, Iptc = iptc };
    }

    private static bool TooLarge(
        string formatId,
        MetadataBlock block,
        long size,
        string name,
        IImageCodec codec,
        List<OperationWarning>? warnings
    )
    {
        if (MetadataBlockLimits.For(formatId, block) is not { } limit || size <= limit)
            return false;
        warnings?.Add(
            new OperationWarning(
                "export.metadata-not-carried",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{codec.Format.DisplayName} carries {name} of at most {limit} bytes and this document's is {size} bytes, so that metadata was not written to the exported file."
                )
            )
        );
        return true;
    }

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

    // PNG's "Alpha: false" writes an RGB file, which holds only opaque pixels, so the alpha is dropped first.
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
        if (!double.IsFinite(resize.Value) || resize.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(resize), resize.Value, "The size of an export is a number above 0.");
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
    // it takes the same nearest-vs-weighted split ResizeImageCommand's TileResampler takes for a scale-only
    // affine, reusing the identical kernel math (ResampleKernels.BuildWeights, TileResampler.MaxCount/Resolve)
    // directly against the flat composite buffer instead of through a TileSurface — the composite is
    // already one flat plane, so the tile/undo machinery TileResampler needs for a live document has nothing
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

        int maxCountX = TileResampler.MaxCount(filter, scaleX);
        int maxCountY = TileResampler.MaxCount(filter, scaleY);

        var wxFlat = new double[dstSize.Width * maxCountX];
        var sxStart = new int[dstSize.Width];
        var sxCount = new int[dstSize.Width];
        var wxTmp = new double[maxCountX];
        for (int dx = 0; dx < dstSize.Width; dx++)
        {
            double cx = (invScaleX * (dx + 0.5)) - 0.5;
            var (s0, c) = ResampleKernels.BuildWeights(filter, cx, scaleX, wxTmp);
            ResampleKernels.KeepInside(wxTmp.AsSpan(0, c), s0, srcSize.Width);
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
            ResampleKernels.KeepInside(wyTmp.AsSpan(0, c), s0, srcSize.Height);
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
                var (r, g, b, a) = TileResampler.Resolve(accR, accG, accB, accA, maxVal);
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

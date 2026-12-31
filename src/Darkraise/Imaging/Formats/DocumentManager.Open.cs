using System.Collections.Immutable;
using System.Security.Cryptography;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Metadata.Containers;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Darkraise.IO;
using CodecDecodeLimits = Darkraise.Imaging.Codecs.DecodeLimits;
using CodecDecodeRequest = Darkraise.Imaging.Codecs.DecodeRequest;
using CodecImageInfo = Darkraise.Imaging.Codecs.ImageInfo;
using CodecImageMetadata = Darkraise.Imaging.Codecs.ImageMetadata;
using KnownSignatures = Darkraise.Imaging.Codecs.KnownSignatures;

namespace Darkraise.Imaging.Formats
{
    // ConvertToWorkingProfile is honoured from Stage 7, when the decoder surfaces embedded ICC bytes and
    // doc 03's ResolveImportColor runs. The M1 slice assumes/keeps sRGB, so both settings behave identically.
    // Slices, when given, replaces whatever slices the file stored before the document is published, so the
    // document opens clean with no history entry for them; null keeps what the file holds.
    /// <summary>How a file is opened.</summary>
    /// <param name="ConvertToWorkingProfile">Whether the colours are converted to the working profile. It has no effect yet: the pixels stay sRGB.</param>
    /// <param name="Slices">The slices the document gets in place of the file's; null keeps those of the file.</param>
    public sealed record OpenOptions(bool ConvertToWorkingProfile = true, ImmutableArray<Slice>? Slices = null);

    // What the one hardened decode step hands back: the decoded pixels, the delta carrying their fresh
    // tile references (the caller owns it and must never discard it), what the codec reported about the
    // source (null for a PSD composite, which reports nothing beyond its pixels), and the warning for
    // pixels that were converted through the file's profile into sRGB (null when they were not).
    internal readonly record struct HardenedDecode(
        DecodedImage Image,
        Darkraise.Imaging.Tiles.TileDeltaSet Delta,
        Darkraise.Imaging.Codecs.ImageInfo? Info,
        ImportWarning? ProfileConverted
    );
}

namespace Darkraise.Imaging.Documents
{
    // Formats open surface on the document manager (doc 10 §Open flow): probe → hardened decode →
    // orientation already baked at ingest → wrap the ingested surface as revision 0's single background
    // raster. The delta the decode hands back carries the writer's transient tile refs; this path is the
    // caller that adopts them into the revision and releases them exactly once (Stage-5 ownership canon).
    public sealed partial class DocumentManager
    {
        private const double DefaultPpi = 72.0;

        // What a document can hold bounds what a decode for one may declare (NFR-10).
        private static readonly CodecDecodeLimits ImageLimits = CodecDecodeLimits.Default with
        {
            MaxWidth = DocumentLimits.MaxAxisPixels,
            MaxHeight = DocumentLimits.MaxAxisPixels,
            MaxPixels = DocumentLimits.MaxTotalPixels,
        };

        /// <summary>The runtime's codec registry, which open, place and export go through.</summary>
        public global::Darkraise.Imaging.Codecs.CodecRegistry Codecs => _runtime.Codecs;

        /// <summary>Opens a file of any format the engine reads as a document.</summary>
        /// <exception cref="NeedsDevelopException">The file is a camera raw file.</exception>
        /// <exception cref="FileFormatException">The file cannot be read.</exception>
        public async Task<OpenResult> OpenAsync(
            string path,
            OpenOptions? options = null,
            IProgress<OperationProgress>? progress = null,
            CancellationToken ct = default
        )
        {
            ArgumentNullException.ThrowIfNull(path);
            // ConvertToWorkingProfile is still a Stage-7 seam (see OpenOptions): the M1 colour slice keeps sRGB
            // either way, so only Slices is read here.
            var slices = options?.Slices;

            using var source = ByteSource.FromFile(path);
            var kind = ProbeForDecode(path, source, progress);
            if (kind == DocumentKind.Dfp)
                return await ReadDfpAsync(path, slices, progress, ct).ConfigureAwait(false);
            if (kind == DocumentKind.Psd)
                return await OpenPsdTieredAsync(path, progress, ct, slices).ConfigureAwait(false);

            return await OpenThroughDecodeAsync(path, kind, source, [], progress, ct, slices).ConfigureAwait(false);
        }

        // The single-surface open: a probed path in, a one-raster document out. Every format except
        // .dfp and .psd arrives here directly; the PSD ladder arrives here as its tier-3 floor, which is
        // what `extraWarnings` carries — the composite is decoded identically either way, and only the
        // reason for reaching it differs.
        private async Task<OpenResult> OpenThroughDecodeAsync(
            string path,
            DocumentKind kind,
            IByteSource? source,
            ImmutableArray<ImportWarning> extraWarnings,
            IProgress<OperationProgress>? progress,
            CancellationToken ct,
            ImmutableArray<Slice>? slices = null
        )
        {
            // Read before the decode, so that a failure or cancellation here leaves no decoded tiles to release.
            var (blocks, metadataWarnings) = await Task.Run(() => ReadModuleMetadata(source, ct), ct).ConfigureAwait(false);
            var (decoded, delta, info, converted) = await DecodeToSurfaceAsync(path, kind, source, progress, ct)
                .ConfigureAwait(false);

            DocumentRevision? rev0 = null;
            ImmutableArray<ImportWarning> warnings;
            try
            {
                warnings = extraWarnings.AddRange(BuildWarnings(path, info, converted)).AddRange(metadataWarnings);
                rev0 = BuildInitialRevision(decoded, ResolveEmbeddedProfile(decoded.IccProfile), info, blocks);
                // Ownership handoff: the revision AddRef'd every ingested tile in its constructor, so drop
                // the decoder's writer-Rent transient refs — the revision is now sole owner. Mirrors
                // CommandContext.FinalizeDeltas' ReleaseAfters on the command path.
                delta.ReleaseAfters();
            }
            catch
            {
                // Decode succeeded but assembly failed: free the freshly-decoded tiles. ReleaseAfters frees
                // them outright when no revision adopted them; releasing rev0 drops the constructor's AddRef
                // when one did. Dispose then drops the (uniform) pre-images.
                delta.ReleaseAfters();
                rev0?.Release();
                delta.Dispose();
                throw;
            }
            delta.Dispose(); // release the Before pre-images (all uniform here => no-op); After handoff done

            Document? doc = null;
            try
            {
                rev0 = DocumentRevision.ReplaceSlices(rev0, slices);
                doc = new Document(_runtime, DocumentId.New(), rev0);
                _docs[doc.Id] = doc;
                Changed?.Invoke(this, new DocumentLifecycleEventArgs(doc, DocumentLifecycle.Opened));
            }
            catch
            {
                // rev0 is now the sole owner of every decoded tile (the delta's transient refs were
                // handed off above), so nothing outside this method can free them.
                await RollbackRegistrationAsync(doc, rev0).ConfigureAwait(false);
                throw;
            }
            progress?.Report(new OperationProgress(1.0, "Done"));
            return new OpenResult { Document = doc, Warnings = warnings };
        }

        /// <summary>
        /// Opens a camera raw file as a document that is ALREADY in develop state (doc 10 §Camera RAW
        /// decode, doc 15 §Develop entry): the capture is decoded once into linear camera-space pixels,
        /// those pixels become the bottom raster layer, and the develop source records where they came
        /// from. Separate from <see cref="OpenAsync"/> because a raw file is not a picture until it has
        /// been developed — which is why OpenAsync diverts raw at the probe with
        /// <see cref="NeedsDevelopException"/> rather than flattening it in place.
        /// </summary>
        /// <exception cref="CodecUnavailableException">
        /// The runtime has the engine's own decoder, which does not read the file's camera raw format; only the header was read.
        /// </exception>
        /// <exception cref="RawDecodeException">The file is damaged, or is no camera raw file the decoder reads.</exception>
        /// <exception cref="ImageLimitExceededException">The file passes a limit.</exception>
        public async Task<OpenResult> OpenRawAsync(
            string path,
            IProgress<OperationProgress>? progress = null,
            CancellationToken ct = default
        )
        {
            ArgumentNullException.ThrowIfNull(path);
            progress?.Report(new OperationProgress(0.0, "Reading"));
            // Before the read and the hash: the engine's own decoder knows from its header a file that it cannot decode.
            if (
                _runtime.RawDecoder is Formats.Raw.RawDecoder
                && await Task.Run(() => MissingRawReader(path), ct).ConfigureAwait(false) is { } reason
            )
            {
                throw new CodecUnavailableException(reason);
            }

            byte[] bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            // Hashed from the bytes already in hand rather than by a second read of the file: doc 10
            // requires a .dfp to reference a raw source by path plus SHA-256 and never to embed the raw
            // bytes, so this is the half of that reference that says the file has not changed under it.
            string sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

            progress?.Report(new OperationProgress(null, "Decoding"));
            Formats.Raw.RawCameraColor color;
            DecodedImage image;
            TileDeltaSet delta;
            using (var file = new Formats.Raw.RawInput(bytes))
            using (var sink = new Formats.Ingest.TileRasterSink(_runtime.Store))
            {
                color = _runtime.RawDecoder.DecodeCameraSpace(file, ImageLimits, sink, ct);
                image = sink.Complete(out delta);
            }

            DocumentRevision? rev0 = null;
            try
            {
                // No profile and no metadata blocks: a raw capture carries neither an ICC profile nor
                // the WIC blocks an in-box decode hands back. Its colour lives in the camera matrix the
                // develop pipeline applies, not in a profile on the revision.
                rev0 = BuildInitialRevision(image);
                // Ownership handoff, exactly as OpenThroughDecodeAsync does it: the revision AddRef'd
                // every ingested tile in its constructor, so the decoder's transient refs go now.
                delta.ReleaseAfters();
            }
            catch
            {
                delta.ReleaseAfters();
                rev0?.Release();
                delta.Dispose();
                throw;
            }
            delta.Dispose(); // the Before pre-images (all uniform here => no-op)

            Document? doc = null;
            try
            {
                doc = new Document(_runtime, DocumentId.New(), rev0);
                // Seeded BEFORE the document is published, so nothing can ever observe a raw document
                // without the source that says what its camera-space pixels mean.
                doc.SeedDevelopSource(new Develop.RawFileSource(path, sha, image.Surface, color));
                _docs[doc.Id] = doc;
                Changed?.Invoke(this, new DocumentLifecycleEventArgs(doc, DocumentLifecycle.Opened));
            }
            catch
            {
                await RollbackRegistrationAsync(doc, rev0).ConfigureAwait(false);
                throw;
            }
            progress?.Report(new OperationProgress(1.0, "Done"));
            return new OpenResult { Document = doc };
        }

        private static string? MissingRawReader(string path)
        {
            using IByteSource file = ByteSource.FromFile(path);
            return Formats.Raw.RawFormats.MissingReader(file);
        }

        // Everything the probe alone decides (doc 10 §Probe funnel): the app's own containers and camera raw are told
        // apart by content (and, for raw, the extension) before any codec is asked, and a camera-raw source diverts to
        // doc 15's Develop entry before any decode is attempted. Place runs through this too, so that divert is
        // decided in one place.
        internal static DocumentKind ProbeForDecode(string path, IByteSource source, IProgress<OperationProgress>? progress)
        {
            progress?.Report(new OperationProgress(0.0, "Probing"));
            var kind = DocumentFormatSniffer.Sniff(source, ExtensionOf(path));
            if (kind == DocumentKind.CameraRaw)
                throw new NeedsDevelopException(path); // RAW => doc 15 Develop (app OpenRouter catches)
            return kind;
        }

        // THE hardened decode: a probed source in, decoded tiles out. A PSD composite decodes through this build's
        // own reader and every other format through the engine's codec registry, which checks the declared size
        // against the document limits before allocating (NFR-10) and reports any failure as a FileFormatException.
        // Open and Place share it precisely so a second, unhardened probing path cannot appear beside it — the
        // failure the ClipboardCodec CF_HDROP comment also guards.
        //
        // A file whose profile cannot be a working profile (gray, CMYK, Lab, XYZ or lookup-table RGB) is
        // converted through that profile into sRGB as its rows arrive, and the result carries the warning.
        //
        // Ownership travels with the result: the returned TileDeltaSet carries the writer's fresh tile
        // references and the caller must adopt or release them, never discard them.
        internal async Task<HardenedDecode> DecodeToSurfaceAsync(
            string path,
            DocumentKind kind,
            IByteSource? source,
            IProgress<OperationProgress>? progress,
            CancellationToken ct
        )
        {
            if (kind == DocumentKind.Psd)
            {
                byte[] bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                progress?.Report(new OperationProgress(null, "Decoding"));
                var psd = Formats.Psd.PsdCodec.DecodeToSurface(bytes, _runtime.Store, out var psdDelta, ct);
                return new HardenedDecode(psd, psdDelta, null, null);
            }

            IByteSource input = source ?? throw new ArgumentNullException(nameof(source));
            progress?.Report(new OperationProgress(null, "Decoding"));
            var request = new CodecDecodeRequest { Limits = ImageLimits };
            // Decoding is synchronous CPU work, so it leaves the caller's thread as the file read before it used to.
            return await Task.Run(
                    () =>
                    {
                        string extension = ExtensionOf(path);
                        var conversion = ConversionOnDecode(input, request.Limits, extension, ct);
                        DecodedImage image;
                        TileDeltaSet delta;
                        CodecImageInfo info;
                        ImportWarning? converted = null;
                        using (var sink = new Formats.Ingest.TileRasterSink(_runtime.Store))
                        {
                            if (conversion is var (profile, options))
                            {
                                var colour = new ColorConvertingSink(sink, ColorProfile.SRgb, options, ct);
                                info = _runtime.Codecs.Decode(input, request, colour, extension, ct);
                                if (colour.Outcome == ColorConversionOutcome.Converted)
                                {
                                    converted = new ImportWarning(
                                        ImportWarningKind.ProfileConverted,
                                        $"'{Path.GetFileName(path)}' was converted from its embedded profile "
                                            + $"'{ProfileText.Printable(profile.Description)}' to sRGB."
                                    );
                                }
                            }
                            else
                            {
                                info = _runtime.Codecs.Decode(input, request, sink.AsCodecSink(), extension, ct);
                            }
                            image = sink.Complete(out delta);
                        }
                        // Converted pixels are sRGB, so the file's profile no longer describes them.
                        byte[]? icc = converted is null ? info.IccProfile : null;
                        return new HardenedDecode(image with { IccProfile = icc }, delta, info, converted);
                    },
                    ct
                )
                .ConfigureAwait(false);
        }

        // The profile to convert from while decoding, with the options of that conversion, or null when the
        // decode runs as it always has: no profile, a matrix RGB profile (it becomes the working profile), or
        // one the colour-converting sink would set aside (unreadable, for another colour model than the
        // pixels', or with no conversion from its device values). A file the codec cannot identify is left
        // to the decode, which reports what is wrong with it.
        private (ColorProfile Profile, ColorConversionOptions Options)? ConversionOnDecode(
            IByteSource input,
            CodecDecodeLimits limits,
            string extension,
            CancellationToken ct
        )
        {
            try
            {
                CodecImageInfo identified = _runtime.Codecs.Identify(input, limits, extension, ct);
                if (identified.IccProfile is not { Length: > 0 } icc)
                    return null;
                var options = new ColorConversionOptions
                {
                    // The depth TileRasterSink.AsCodecSink keeps for an unconverted decode.
                    TargetFormat =
                        identified.PixelFormat.SampleType == Pixels.SampleType.UInt16
                            ? Pixels.PixelFormat.Bgra16
                            : Pixels.PixelFormat.Bgra8,
                    Limits = ColorProfileLimits.From(limits),
                };
                ColorProfile profile = ColorProfile.Parse(icc, options.Limits, ct);
                bool converts =
                    !profile.IsMatrixShaper
                    && identified.PixelFormat.Layout == Pixels.PixelLayout.Interleaved
                    && ColorConvertingSink.Describes(profile, identified.PixelFormat)
                    && profile.CanBeSource(options.Intent);
                return converts ? (profile, options) : null;
            }
            catch (FileFormatException)
            {
                return null;
            }
        }

        private static string ExtensionOf(string path) => Path.GetExtension(path).ToLowerInvariant();

        // The .dfp open path (doc 10 §Open flow): unlike a flat image, the container carries the whole
        // layer tree, so the reader reconstructs the revision itself and this only supplies the stream.
        // The reconstruction is synchronous CPU work (it seeks the zip central directory and inflates
        // tiles), so it runs on the thread pool rather than blocking the caller.
        /// <summary>Opens a <c>.dfp</c> document.</summary>
        /// <exception cref="FileFormatException">The file cannot be read.</exception>
        public Task<OpenResult> OpenDfpAsync(
            string path,
            IProgress<OperationProgress>? progress = null,
            CancellationToken ct = default
        ) => ReadDfpAsync(path, slices: null, progress, ct);

        private async Task<OpenResult> ReadDfpAsync(
            string path,
            ImmutableArray<Slice>? slices,
            IProgress<OperationProgress>? progress,
            CancellationToken ct
        )
        {
            ArgumentNullException.ThrowIfNull(path);
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 64 * 1024,
                useAsync: false
            );
            return await Task.Run(() => new Formats.Dfp.DfpReader().ReadAsync(stream, _runtime, progress, ct, slices), ct)
                .ConfigureAwait(false);
        }

        // The layered PSD open path (doc 10 §PSD import tier 1). Like OpenDfpAsync, and unlike the WIC /
        // WebP / composite-PSD path, the container carries its own layer tree, so the importer
        // reconstructs the revision itself instead of going through DecodeToSurfaceAsync — which returns
        // exactly one surface and remains what Place consumes. Which tier a given .psd opens at is doc
        // 10's three-tier policy and is not decided here.
        //
        // ReadStructure takes the whole file as a span, so the bytes are materialized up front exactly as
        // the composite path does. The reconstruction is synchronous CPU work, so it runs on the thread
        // pool rather than blocking the caller.
        /// <summary>Opens a PSD file with its layers.</summary>
        /// <exception cref="FileFormatException">The file cannot be read.</exception>
        public async Task<OpenResult> OpenPsdLayeredAsync(
            string path,
            IProgress<OperationProgress>? progress = null,
            CancellationToken ct = default
        )
        {
            ArgumentNullException.ThrowIfNull(path);
            progress?.Report(new OperationProgress(0.0, "Opening"));
            byte[] bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            progress?.Report(new OperationProgress(null, "Decoding"));

            var (revision, warnings) = await BuildPsdLayersAsync(bytes, ct).ConfigureAwait(false);

            // AdoptAsync takes ownership: a failure inside it rolls the whole registration back and
            // releases the revision, so this must not release it again.
            var doc = await AdoptAsync(revision, null).ConfigureAwait(false);
            progress?.Report(new OperationProgress(1.0, "Done"));
            return new OpenResult { Document = doc, Warnings = [.. warnings] };
        }

        /// <summary>
        /// Opens a PSD as its flattened composite, skipping the layered tiers — D26's "open flattened
        /// instead" action, which the import-warnings panel (doc 12) offers after a tier-2 degradation.
        /// Deliberately carries NO <c>CompositeFallback</c> warning: that warning means the ladder
        /// degraded on the caller's behalf, and nothing was degraded behind the back of a caller who
        /// asked for this.
        /// </summary>
        public async Task<OpenResult> OpenPsdFlattenedAsync(
            string path,
            IProgress<OperationProgress>? progress = null,
            CancellationToken ct = default
        )
        {
            ArgumentNullException.ThrowIfNull(path);
            using (var source = ByteSource.FromFile(path))
            {
                if (ProbeForDecode(path, source, progress) != DocumentKind.Psd)
                {
                    Span<byte> header = stackalloc byte[KnownSignatures.Length];
                    string format = KnownSignatures.Match(header[..source.ReadAt(0, header)]) ?? "not a recognised image";
                    throw new UnsupportedFormatException(
                        $"'{Path.GetFileName(path)}' is {format}, not a PSD; the flattened PSD open "
                            + "path decodes only PSD composites."
                    );
                }
            }
            return await OpenThroughDecodeAsync(path, DocumentKind.Psd, null, [], progress, ct).ConfigureAwait(false);
        }

        // Doc 10's three-tier degradation ladder (FR-FILE-06). Tier 1 is the layered parse and tier 2 is
        // the per-layer degradation inside it, both PsdLayerImporter's; this walks down to tier 3 — the
        // flattened composite, the guaranteed no-crash floor — when the layers cannot carry the file.
        //
        // The tier is decided BEFORE the document is registered. Adopting a tier-1 revision and then
        // discarding it would raise Opened for a document that is thrown away, and Changed's subscribers
        // are app code that builds a workspace tab off that event.
        private async Task<OpenResult> OpenPsdTieredAsync(
            string path,
            IProgress<OperationProgress>? progress,
            CancellationToken ct,
            ImmutableArray<Slice>? slices = null
        )
        {
            byte[] bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            progress?.Report(new OperationProgress(null, "Decoding"));

            DocumentRevision? revision = null;
            List<ImportWarning> warnings = [];
            string? fellBackBecause = null;
            try
            {
                (revision, warnings) = await BuildPsdLayersAsync(bytes, ct).ConfigureAwait(false);
            }
            catch (FileFormatException ex)
            {
                // Only a format failure degrades. A cancellation is not a degradation: widening this to
                // Exception would hand a user who cancelled a flattened document instead.
                fellBackBecause = $"its layer section could not be read ({ex.Message})";
            }

            if (
                revision is not null
                && warnings.Any(w => w.Kind == ImportWarningKind.LayerPlaceholder)
                && !RendersSomething(revision.Root, parentVisible: true)
            )
            {
                // D33, narrowed 2026-08-10 after review: a file whose every layer DEGRADED to a hidden
                // placeholder parses perfectly and renders blank, and a blank document is a wrong answer
                // rather than a degradation.
                //
                // ⚠ THE PLACEHOLDER CHECK IS WHAT KEEPS THIS FROM FIRING ON AN AUTHORED FILE. Blankness
                // alone cannot tell "tier 2 threw everything away" apart from "the author saved it with
                // every layer switched off", which is ordinary for templates and variants — and that file
                // parsed perfectly, so flattening it would destroy a layer tree for no reason. Only a
                // degradation this import actually performed counts.
                revision.Release(); // sole owner: nothing has adopted it
                revision = null;
                fellBackBecause = "every layer in it degraded to a placeholder with no visible pixels";
            }

            if (revision is null)
            {
                // The tier-2 warnings describe a tree that no longer exists, so they are dropped rather
                // than reported against a document that has none of those layers.
                return await OpenThroughDecodeAsync(
                        path,
                        DocumentKind.Psd,
                        null,
                        [
                            new ImportWarning(
                                ImportWarningKind.CompositeFallback,
                                $"'{Path.GetFileName(path)}' was imported as a single flattened layer "
                                    + $"because {fellBackBecause}."
                            ),
                        ],
                        progress,
                        ct,
                        slices
                    )
                    .ConfigureAwait(false);
            }

            var doc = await AdoptAsync(revision, null, slices: slices).ConfigureAwait(false);
            progress?.Report(new OperationProgress(1.0, "Done"));
            return new OpenResult { Document = doc, Warnings = [.. warnings] };
        }

        // Whether anything in the tree would actually appear on canvas. Visibility is INHERITED: a
        // visible raster inside a hidden group renders nothing, so a flat scan for one visible raster
        // would call a blank document sighted.
        private static bool RendersSomething(LayerNode node, bool parentVisible)
        {
            if (!parentVisible || !node.IsVisible)
                return false;
            if (node is GroupLayer group)
                return group
                    .Children.Where((_, i) => !TreeOps.IsCutToNothing(group.Children, i))
                    .Any(child => RendersSomething(child, parentVisible: true));
            return true;
        }

        private async Task<(DocumentRevision Revision, List<ImportWarning> Warnings)> BuildPsdLayersAsync(
            byte[] bytes,
            CancellationToken ct
        )
        {
            var warnings = new List<ImportWarning>();
            var revision = await Task.Run(
                    () => Formats.Psd.PsdLayerImporter.BuildRevision(bytes, _runtime.Store, DefaultPpi, warnings.Add, ct),
                    ct
                )
                .ConfigureAwait(false);
            return (revision, warnings);
        }

        // Registers a reconstructed revision as a live document (doc 10 §Open flow). The .dfp reader has
        // already completed the tile-ownership handoff, so the revision arrives sole owner of its
        // surfaces and this only wires identity: the unknown-node sidecar rides along so a later save
        // re-emits the file's forward-compat nodes, and — because those nodes are absent from the live
        // tree — it also seeds the layer-id allocator above their ids (see Document's constructor).
        internal async Task<Document> AdoptAsync(
            DocumentRevision revision,
            Formats.Dfp.DfpUnknownNodeSidecar? unknownNodes,
            string? sourceFingerprint = null,
            ImmutableArray<Slice>? slices = null
        )
        {
            Document? doc = null;
            try
            {
                revision = DocumentRevision.ReplaceSlices(revision, slices);
                doc = new Document(_runtime, DocumentId.New(), revision, unknownNodes, sourceFingerprint: sourceFingerprint);
                _docs[doc.Id] = doc;
                Changed?.Invoke(this, new DocumentLifecycleEventArgs(doc, DocumentLifecycle.Opened));
                return doc;
            }
            catch
            {
                await RollbackRegistrationAsync(doc, revision).ConfigureAwait(false);
                throw;
            }
        }

        // The document's blocks of a source the metadata module reads (spec §7): the module's blocks in place of the
        // codec's, so that JPEG extended XMP is joined and PNG raw profiles are read, with one warning per block it
        // could not read. Null blocks keep the codec's: a source the module does not read, or one whose locating
        // structure it refuses although the codec decoded it, which gets one warning so the fallback is not silent.
        internal static (CodecImageMetadata? Blocks, ImmutableArray<ImportWarning> Warnings) ReadModuleMetadata(
            IByteSource? source,
            CancellationToken ct
        )
        {
            if (source is null)
                return (null, []);
            Span<byte> header = stackalloc byte[ContainerSniffer.HeaderLength];
            if (ContainerSniffer.Identify(header[..source.ReadAt(0, header)]) is null)
                return (null, []);
            MetadataSet set;
            try
            {
                set = MetadataReader.Read(source, cancellationToken: ct);
            }
            catch (FileFormatException ex)
            {
                return (null, [new ImportWarning(ImportWarningKind.MetadataUnreadable, $"Container: {ex.Message}")]);
            }

            var warnings = ImmutableArray.CreateBuilder<ImportWarning>(set.Warnings.Count);
            foreach (var warning in set.Warnings)
            {
                warnings.Add(
                    new ImportWarning(
                        ImportWarningKind.MetadataUnreadable,
                        $"{warning.Kind} at {warning.Offset}: {warning.Message}"
                    )
                );
            }
            return (set.ToBlocks(), warnings.MoveToImmutable());
        }

        internal static ImmutableArray<ImportWarning> BuildWarnings(
            string path,
            CodecImageInfo? info,
            ImportWarning? profileConverted = null
        )
        {
            var warnings = ImmutableArray.CreateBuilder<ImportWarning>();
            int frameCount = info?.FrameCount ?? 1;
            if (frameCount > 1)
                warnings.Add(
                    new ImportWarning(
                        ImportWarningKind.FirstFrameOnly,
                        $"'{Path.GetFileName(path)}' has {frameCount} frames; only the first was imported."
                    )
                );
            foreach (var warning in info?.Warnings ?? [])
                warnings.Add(new ImportWarning(ImportWarningKind.RecoveredCorruptData, $"{warning.Code}: {warning.Message}"));
            if (profileConverted is not null)
                warnings.Add(profileConverted);
            return warnings.ToImmutable();
        }

        // An embedded matrix RGB profile becomes the document's working profile; anything the colour
        // engine refuses (an exotic colour space, corrupt bytes) leaves the document sRGB rather than
        // failing the open, because a readable image with a suspect profile is still worth opening.
        // A lookup-table RGB, CMYK or Gray profile parses but is never a document's own profile
        // (doc 03, ProfileCommandRules): the decode converted the pixels through it into sRGB, or set it
        // aside and handed over RGB pixels, so it leaves the document sRGB too.
        private ColorProfileId ResolveEmbeddedProfile(byte[]? iccBytes)
        {
            if (iccBytes is null || iccBytes.Length == 0)
            {
                return ColorProfileId.SRgb;
            }

            try
            {
                var profile = ColorEngine.LoadProfile(iccBytes);
                if (!profile.IsMatrixShaper)
                {
                    return ColorProfileId.SRgb;
                }
                return _runtime.Color.EnsureRegistered(profile).Id;
            }
            catch (Exception ex) when (ex is FileFormatException)
            {
                return ColorProfileId.SRgb;
            }
        }

        private static DocumentRevision BuildInitialRevision(
            DecodedImage decoded,
            ColorProfileId? profile = null,
            CodecImageInfo? info = null,
            CodecImageMetadata? blocks = null
        )
        {
            var size = decoded.Surface.Size;
            var depth = DepthMath.FromTileFormat(decoded.Format);
            // Single background raster under the root, mirroring CreateAsync: LayerId(1) is fixed because the
            // RevisionChain that owns NextLayerId does not exist until Document is constructed (it seeds from
            // this tree, so the next allocated id is 2). Doc 10/02 prescribe no import name; "Background"
            // keeps the flattened-open document identical in shape to a freshly created one.
            var background = new RasterLayer(
                new LayerCommon(
                    new LayerId(1),
                    "Background",
                    true,
                    1f,
                    1f,
                    BlendMode.Normal,
                    LayerLocks.None,
                    false,
                    null,
                    LayerEffectStack.Empty,
                    0
                ),
                decoded.Surface,
                new PointI(0, 0)
            );
            var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(background));
            // Depth follows the decoded surface (8bpc vs 16bpc); profile is sRGB (doc 03 M1 import slice).
            // The orientation the decoder baked is recorded rather than discarded: the pixels are
            // upright either way, but only the tag says what was applied to get them there.
            return DocumentRevision.CreateInitial(
                new RevisionId(0),
                size,
                DefaultPpi,
                depth,
                profile ?? ColorProfileId.SRgb,
                root,
                new DocumentMetadata
                {
                    ExifOrientation = decoded.ExifOrientation,
                    ExifBlock = (blocks is null ? info?.Exif : blocks.Exif) ?? ReadOnlyMemory<byte>.Empty,
                    XmpBlock = (blocks is null ? info?.Xmp : blocks.Xmp) ?? ReadOnlyMemory<byte>.Empty,
                    IptcBlock = (blocks is null ? info?.Iptc : blocks.Iptc) ?? ReadOnlyMemory<byte>.Empty,
                }
            );
        }
    }
}

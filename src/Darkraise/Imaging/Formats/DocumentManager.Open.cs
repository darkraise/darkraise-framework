using System.Collections.Immutable;
using System.Security.Cryptography;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Formats
{
    // ConvertToWorkingProfile is honoured from Stage 7, when the decoder surfaces embedded ICC bytes and
    // doc 03's ResolveImportColor runs. The M1 slice assumes/keeps sRGB, so both settings behave identically.
    // Slices, when given, replaces whatever slices the file stored before the document is published, so the
    // document opens clean with no history entry for them; null keeps what the file holds.
    public sealed record OpenOptions(bool ConvertToWorkingProfile = true, ImmutableArray<Slice>? Slices = null);

    // What the one hardened decode step hands back: the decoded pixels, the delta carrying their fresh
    // tile references (the caller owns it and must never discard it), and the source's frame count.
    internal readonly record struct HardenedDecode(
        DecodedImage Image,
        Darkraise.Imaging.Tiles.TileDeltaSet Delta,
        int FrameCount,
        ReadOnlyMemory<byte> MetadataBlocks,
        MetadataBlocks Blocks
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

        public CodecRegistry Codecs { get; }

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

            var probe = await ProbeForDecodeAsync(path, progress, ct).ConfigureAwait(false);
            if (probe.Format == FileFormat.Dfp)
                return await ReadDfpAsync(path, slices, progress, ct).ConfigureAwait(false);
            if (probe.Format == FileFormat.Psd)
                return await OpenPsdTieredAsync(path, probe, progress, ct, slices).ConfigureAwait(false);

            return await OpenThroughDecodeAsync(path, probe, [], progress, ct, slices).ConfigureAwait(false);
        }

        // The single-surface open: a probed path in, a one-raster document out. Every format except
        // .dfp and .psd arrives here directly; the PSD ladder arrives here as its tier-3 floor, which is
        // what `extraWarnings` carries — the composite is decoded identically either way, and only the
        // reason for reaching it differs.
        private async Task<OpenResult> OpenThroughDecodeAsync(
            string path,
            ProbeResult probe,
            ImmutableArray<ImportWarning> extraWarnings,
            IProgress<OperationProgress>? progress,
            CancellationToken ct,
            ImmutableArray<Slice>? slices = null
        )
        {
            var (decoded, delta, frameCount, metadataBlocks, blocks) = await DecodeToSurfaceAsync(path, probe, progress, ct)
                .ConfigureAwait(false);

            DocumentRevision? rev0 = null;
            ImmutableArray<ImportWarning> warnings;
            try
            {
                warnings = extraWarnings.AddRange(BuildWarnings(path, frameCount));
                rev0 = BuildInitialRevision(decoded, ResolveEmbeddedProfile(decoded.IccProfile), metadataBlocks, blocks);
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
        public async Task<OpenResult> OpenRawAsync(
            string path,
            IProgress<OperationProgress>? progress = null,
            CancellationToken ct = default
        )
        {
            ArgumentNullException.ThrowIfNull(path);
            // Before the read and the hash: a build with no raw decoder refuses without touching the file.
            var decoder =
                _runtime.RawDecoder ?? throw new CodecUnavailableException("No camera raw decoder is available in this build.");
            progress?.Report(new OperationProgress(0.0, "Reading"));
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
            using (var sink = new Formats.Ingest.TileRasterSink(_runtime.Store))
            {
                color = decoder.DecodeCameraSpace(bytes, sink, ct);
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

        // Everything the probe alone decides (doc 10 §Probe funnel): the format comes from the leading
        // bytes, never the extension, and a camera-raw source diverts to doc 15's Develop entry before any
        // decode is attempted. Place runs through this too, so that divert is decided in one place.
        internal async Task<ProbeResult> ProbeForDecodeAsync(
            string path,
            IProgress<OperationProgress>? progress,
            CancellationToken ct
        )
        {
            progress?.Report(new OperationProgress(0.0, "Probing"));
            var probe = await Codecs.ProbeAsync(path, ct).ConfigureAwait(false);
            if (probe.NeedsDevelop)
                throw new NeedsDevelopException(path); // RAW => doc 15 Develop (app OpenRouter catches)
            return probe;
        }

        // THE hardened decode: a probed path in, decoded tiles out. WebP decodes through a registered
        // codec plug-in, PSD, PNG and BMP through this build's own readers and JPEG/TIFF/GIF through the
        // host's system codecs, but all of them run the same declared-dimension check before allocating
        // (NFR-10) and report a failure as a FileFormatException rather than a codec-specific error. Open
        // and Place share it precisely so a second, unhardened probing path cannot appear beside it — the
        // failure the ClipboardCodec CF_HDROP comment also guards.
        //
        // Ownership travels with the result: the returned TileDeltaSet carries the writer's fresh tile
        // references and the caller must adopt or release them, never discard them.
        internal async Task<HardenedDecode> DecodeToSurfaceAsync(
            string path,
            ProbeResult probe,
            IProgress<OperationProgress>? progress,
            CancellationToken ct
        )
        {
            var plugin = Codecs.PluginFor(probe.Format, probe.PluginId);
            var system = _runtime.SystemCodecs;
            // PNG and BMP stay the engine's own even if a backend lists them (spec §3.4).
            bool systemDecodes = !IsBuiltIn(probe.Format) && system is not null && system.DecodeFormats.Contains(probe.Format);
            if (plugin is null && probe.Format != FileFormat.Psd && !IsBuiltIn(probe.Format) && !systemDecodes)
                throw new CodecUnavailableException($"No decoder is available for {probe.Format} in this build.");

            byte[] bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            progress?.Report(new OperationProgress(null, "Decoding"));

            if (plugin is not null)
            {
                DecodedImage image;
                TileDeltaSet pluginDelta;
                using (var sink = new Formats.Ingest.TileRasterSink(_runtime.Store))
                {
                    try
                    {
                        plugin.Decode(bytes, sink, ct);
                    }
                    catch (Exception ex) when (ex is not (OperationCanceledException or FileFormatException))
                    {
                        throw new FileFormatException($"The '{plugin.FormatId}' plug-in failed while decoding the file.", ex);
                    }
                    image = sink.Complete(out pluginDelta);
                }
                return new HardenedDecode(image, pluginDelta, FrameCount: 1, MetadataBlocks: default, Blocks: default);
            }

            if (probe.Format == FileFormat.Psd)
            {
                var psd = Formats.Psd.PsdCodec.DecodeToSurface(bytes, _runtime.Store, out var psdDelta);
                return new HardenedDecode(psd, psdDelta, FrameCount: 1, MetadataBlocks: default, Blocks: default);
            }

            if (systemDecodes)
            {
                Formats.DecodedImage image;
                TileDeltaSet systemDelta;
                SystemDecodeResult result;
                using (var sink = new Formats.Ingest.TileRasterSink(_runtime.Store))
                {
                    try
                    {
                        result = system!.Decode(bytes, probe.Format, sink, ct);
                    }
                    catch (Exception ex) when (ex is not (OperationCanceledException or FileFormatException))
                    {
                        throw new FileFormatException("The system codec backend failed while decoding the file.", ex);
                    }
                    image = sink.Complete(out systemDelta);
                }
                return new HardenedDecode(
                    image with
                    {
                        IccProfile = result.IccProfile,
                    },
                    systemDelta,
                    result.FrameCount,
                    result.MetadataCarrier,
                    result.Blocks
                );
            }

            DecodedImage decoded;
            TileDeltaSet delta;
            Codecs.ImageInfo? png = null;
            using (var builtInSink = new Formats.Ingest.TileRasterSink(_runtime.Store))
            {
                if (probe.Format == FileFormat.Png)
                    png = new Codecs.Png.PngCodec().Decode(
                        Darkraise.IO.ByteSource.FromMemory(bytes),
                        // The sink's DocumentLimits check decides, so an over-limit PNG stays MalformedFileException.
                        new Codecs.DecodeRequest
                        {
                            Limits = Darkraise.Imaging.Codecs.DecodeLimits.Default with
                            {
                                MaxWidth = int.MaxValue,
                                MaxHeight = int.MaxValue,
                                MaxPixels = long.MaxValue,
                                MaxDecompressedBytes = long.MaxValue,
                            },
                        },
                        builtInSink.AsCodecSink(),
                        ct
                    );
                else
                    Formats.Bmp.BmpDecoder.Decode(bytes, builtInSink, ct);
                decoded = builtInSink.Complete(out delta);
            }
            return new HardenedDecode(
                decoded with
                {
                    IccProfile = png?.IccProfile,
                },
                delta,
                FrameCount: 1,
                MetadataBlocks: default,
                Blocks: png is null ? default : new MetadataBlocks(png.Exif, png.Xmp)
            );
        }

        // The .dfp open path (doc 10 §Open flow): unlike a flat image, the container carries the whole
        // layer tree, so the reader reconstructs the revision itself and this only supplies the stream.
        // The reconstruction is synchronous CPU work (it seeks the zip central directory and inflates
        // tiles), so it runs on the thread pool rather than blocking the caller.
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
            var probe = await ProbeForDecodeAsync(path, progress, ct).ConfigureAwait(false);
            if (probe.Format != FileFormat.Psd)
            {
                throw new UnsupportedFormatException(
                    $"'{Path.GetFileName(path)}' is {probe.Format}, not a PSD; the flattened PSD open "
                        + "path decodes only PSD composites."
                );
            }
            return await OpenThroughDecodeAsync(path, probe, [], progress, ct).ConfigureAwait(false);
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
            ProbeResult probe,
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
                        probe,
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
                return group.Children.Any(child => RendersSomething(child, parentVisible: true));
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

        internal static ImmutableArray<ImportWarning> BuildWarnings(string path, int frameCount)
        {
            if (frameCount <= 1)
                return [];
            return
            [
                new ImportWarning(
                    ImportWarningKind.FirstFrameOnly,
                    $"'{Path.GetFileName(path)}' has {frameCount} frames; only the first was imported."
                ),
            ];
        }

        // An embedded RGB profile the colour engine can parse becomes the document's working profile;
        // anything it refuses (LUT-based, an exotic colour space, corrupt bytes) leaves the document
        // sRGB rather than failing the open, because a readable image with a suspect profile is
        // still worth opening. A CMYK or Gray profile parses but is never a document's own profile
        // (doc 03, ProfileCommandRules), and the decoder has already handed over RGB pixels, so it
        // leaves the document sRGB too.
        private ColorProfileId ResolveEmbeddedProfile(byte[]? iccBytes)
        {
            if (iccBytes is null || iccBytes.Length == 0)
            {
                return ColorProfileId.SRgb;
            }

            try
            {
                var profile = ColorEngine.LoadProfile(iccBytes);
                if (profile.ColorSpace != ColorSpaceClass.Rgb)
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
            ReadOnlyMemory<byte> metadataBlocks = default,
            MetadataBlocks blocks = default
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
                    MetadataBlocks = metadataBlocks,
                    ExifBlock = blocks.Exif ?? ReadOnlyMemory<byte>.Empty,
                    XmpBlock = blocks.Xmp ?? ReadOnlyMemory<byte>.Empty,
                }
            );
        }

        // PNG and BMP are the engine's own managed codecs; JPEG/TIFF/GIF go to EngineOptions.SystemCodecs.
        private static bool IsBuiltIn(FileFormat format) => format is FileFormat.Png or FileFormat.Bmp;
    }
}

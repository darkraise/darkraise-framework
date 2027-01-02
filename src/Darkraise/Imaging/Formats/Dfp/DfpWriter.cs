using System.IO.Compression;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Formats.Dfp;

/// <summary>How a document is saved.</summary>
/// <param name="PreviewMaxEdge">The longer side of the preview inside the file, in pixels.</param>
public sealed record DfpSaveOptions(int PreviewMaxEdge = 2048)
{
    /// <summary>
    /// Writes a flattened copy beside the .dfp (modder-adoption spec §3.2, D-MA10). Runs on the engine
    /// worker that runs the save, after the revision is pinned and before the .dfp is written, with that
    /// revision's pixels as <see cref="ExportService.FlattenToRgba8"/> returns them.
    /// The image is Width × Height × 4 bytes, allocated while the save holds the pinned revision and the
    /// .dfp's buffers; budget about four bytes per document pixel on top of a plain save
    /// (64 MiB for a 4,096-pixel square texture, 800 MB at the engine's 200-megapixel limit).
    /// Returns the fingerprint the manifest stores as <c>sourceFingerprint</c>, or null for none. It must not
    /// wait on the UI thread or on engine work (a command, another save): it holds a Background worker. Throw
    /// <see cref="SaveRefusedException"/> to refuse with a message; any throw leaves the save point where it
    /// was and the .dfp unwritten.
    /// </summary>
    public Func<FlattenedImage, CancellationToken, string?>? WriteFlattened { get; init; }
}

// Assembles the .dfp Zip64 container (doc 10 §The .dfp container). Entry order is BINDING and fixed:
//   1. mimetype      STORED, first — "application/x-darkfoto" (externally inspectable)
//   2. manifest.json Deflate — the DTO graph, written with FINAL tile offsets
//   3. preview.png   STORED — already PNG-compressed
//   4. profiles/<hash>.icc + metadata/{exif.bin,xmp.xml,iptc.bin} — when present (absent in M1)
//   5. tiles/000001.bin … STORED chunks — tiles are individually Deflate-compressed inside
//
// Offset finalization: the serializer streams every non-uniform tile through ChunkCollector, which assigns a
// CHUNK-RELATIVE (chunk, offset, length, crc32) as each tile lands. ToManifest therefore returns a manifest
// whose tile map is already final, so the writer serializes first, then places the chunks, and never patches
// the manifest — a reader resolves a tile by opening tiles/{chunk+1:D6}.bin and seeking to the offset.
//
// Zip64 auto-enables on the seekable output (documents can exceed 4 GiB). The tile store (for the flattened
// composite) is injected — SaveAsync supplies the engine's real instance.
internal sealed class DfpWriter
{
    private readonly TileStore _store;
    private readonly Darkraise.Imaging.Color.ColorEngine _color;
    private readonly ITextBackend? _text;
    private readonly long _manifestCap;

    public DfpWriter(
        TileStore store,
        Darkraise.Imaging.Color.ColorEngine color,
        ITextBackend? text,
        long manifestCap = FormatCaps.ManifestBytes
    )
    {
        ArgumentNullException.ThrowIfNull(store);
        _manifestCap = manifestCap;
        _store = store;
        _color = color;
        _text = text;
    }

    public SaveResult Write(
        Stream output,
        DocumentRevision revision,
        DfpSaveOptions options,
        DfpUnknownNodeSidecar? unknownNodes,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    ) => Write(output, revision, options, unknownNodes, sourceFingerprint: null, progress, ct);

    public SaveResult Write(
        Stream output,
        DocumentRevision revision,
        DfpSaveOptions options,
        DfpUnknownNodeSidecar? unknownNodes,
        string? sourceFingerprint,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(revision);
        ArgumentNullException.ThrowIfNull(options);
        if (!output.CanSeek)
            throw new FileFormatException("The .dfp container requires a seekable output stream.");

        long startPos = output.Position;

        // Phase 1 — serialize: the collector fills the manifest's chunk-relative tile offsets as it stages
        // chunks. The document's unknown-node sidecar is threaded so a .dfp opened and re-saved re-emits its
        // forward-compat nodes verbatim (doc 10 §Versioning round-trip promise).
        var collector = new ChunkCollector(new DeflateTileCodec(), progress, ct);
        var manifest = new DfpDocumentSerializer().ToManifest(revision, collector, unknownNodes) with
        {
            SourceFingerprint = sourceFingerprint,
        };
        RefuseUnreadable(manifest);
        var chunks = collector.FinishChunks();

        // Phase 2 — preview: composite the flattened document and box-downscale to <= maxEdge. The Compositor
        // is disposed before returning so its regenerable composite cache releases every pool ref, leaving the
        // tile pool balanced.
        progress?.Report(new OperationProgress(null, "Rendering preview"));
        byte[] preview;
        using (var compositor = new Compositor(new LayerTreeCompositeProvider(_text), _store))
        {
            var sampler = new CompositeSampler(compositor, _text);
            preview = DfpPreview.RenderPng(revision, options.PreviewMaxEdge, sampler, ct);
        }

        // Phase 3 — place: entries in the mandated order; the manifest offsets are already final.
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteStored(zip, "mimetype", "application/x-darkfoto"u8);
            using (var entry = new CappedStream(zip.CreateEntry("manifest.json", CompressionLevel.Optimal).Open(), _manifestCap))
                WriteManifest(entry, manifest);
            WriteStored(zip, "preview.png", preview);
            WriteProfilesAndMetadata(zip, manifest, revision.Metadata);

            int n = 1;
            foreach (var chunk in chunks)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(new OperationProgress((double)n / chunks.Count, "Writing tiles"));
                using var e = zip.CreateEntry($"tiles/{n:D6}.bin", CompressionLevel.NoCompression).Open();
                e.Write(chunk);
                n++;
            }
        }

        progress?.Report(new OperationProgress(1.0, "Done"));
        return new SaveResult(output.Position - startPos, collector.TileCount, WasIncremental: false);
    }

    // A save replaces the file before it, so what the reader refuses is refused here, while that file still stands.
    private static void RefuseUnreadable(DfpManifest manifest)
    {
        try
        {
            DfpDocumentSerializer.CheckReadable(manifest);
        }
        catch (Exception ex) when (ex is MalformedFileException || DfpReader.IsManifestDataError(ex))
        {
            throw Unreadable(ex.Message);
        }
    }

    // What a newer version wrote is kept unread, and moving its group may have nested it too deep.
    private static void WriteManifest(Stream output, DfpManifest manifest)
    {
        try
        {
            JsonSerializer.Serialize(output, manifest, DfpJsonContext.Default.DfpManifest);
        }
        catch (JsonException ex)
        {
            throw Unreadable(ex.InnerException?.Message ?? ex.Message);
        }
    }

    private static SaveRefusedException Unreadable(string why) =>
        new($"The document was not saved, because the file could not be opened again: {why}");

    private static void WriteCapped(ZipArchive zip, string name, ReadOnlySpan<byte> content, long cap)
    {
        if (content.Length > cap)
            throw Unreadable($"'{name}' is {content.Length} bytes, over the {cap}-byte cap.");
        WriteStored(zip, name, content);
    }

    private static void WriteStored(ZipArchive zip, string name, ReadOnlySpan<byte> content)
    {
        using var entry = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
        entry.Write(content);
    }

    // profiles/<hash>.icc and metadata/{exif.bin,xmp.xml,iptc.bin} occupy this slot in the entry order (doc 10).
    //
    // The ICC half is now live. Without it a reopened document carried a profile REFERENCE that nothing
    // could resolve — the id is a content hash of bytes the container did not hold — so the canvas fell
    // back to sRGB and every embedded-profile document came back desaturated with no warning.
    //
    // The metadata half writes the RAW blocks (owner decision, 2026-08-10): a .dfp entry has to mean what doc 10
    // says it means, so another tool can read exif.bin, xmp.xml and iptc.bin (bare IPTC-IIM datasets).
    private void WriteProfilesAndMetadata(ZipArchive zip, DfpManifest manifest, DocumentMetadata metadata)
    {
        if (!metadata.ExifBlock.IsEmpty)
        {
            WriteCapped(zip, "metadata/exif.bin", metadata.ExifBlock.Span, FormatCaps.ExifBlockBytes);
        }
        if (!metadata.XmpBlock.IsEmpty)
        {
            WriteCapped(zip, "metadata/xmp.xml", metadata.XmpBlock.Span, FormatCaps.XmpPacketBytes);
        }
        if (!metadata.IptcBlock.IsEmpty)
        {
            WriteCapped(zip, "metadata/iptc.bin", metadata.IptcBlock.Span, FormatCaps.IptcBlockBytes);
        }

        if (!ProfileEntryName(manifest.Canvas.ProfileRef, out string? name))
        {
            return; // a built-in: its id names it outright and it carries no bytes to store
        }
        if (!_color.TryGetProfile(new ColorProfileId(manifest.Canvas.ProfileRef), out var profile))
        {
            return; // unresolvable at save time; the reference is written either way
        }
        WriteCapped(zip, name!, profile.IccBytes.Span, FormatCaps.IccBytes);
    }

    // Embedded profiles are identified by a content hash written as "icc:<hex>"; the hex is the entry
    // name, so a reader can find the bytes from the reference alone with no manifest addition.
    internal static bool ProfileEntryName(string profileRef, out string? name)
    {
        const string prefix = "icc:";
        if (!profileRef.StartsWith(prefix, StringComparison.Ordinal))
        {
            name = null;
            return false;
        }
        name = $"profiles/{profileRef[prefix.Length..]}.icc";
        return true;
    }

    private sealed class CappedStream(Stream output, long cap) : Stream
    {
        private long _written;

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _written;
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            _written += buffer.Length;
            if (_written > cap)
                throw Unreadable($"the manifest is over the {cap}-byte cap.");
            output.Write(buffer);
        }

        public override void Flush() => output.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                output.Dispose();
            base.Dispose(disposing);
        }
    }
}

using System.Buffers;
using System.Collections.Immutable;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Dfp;

// Reads the .dfp Zip64 container back into a live Document (doc 10 §The .dfp container, §Versioning
// policy, §hardening) — the exact inverse of DfpWriter, and the engine's trust boundary for the format.
//
// This is UNTRUSTED input (NFR-10), so the funnel is ordered so each stage runs only over input the
// previous one bounded:
//   1. mimetype        — is this a .dfp at all
//   2. manifest.json   — capped at FormatCaps.ManifestBytes BEFORE the parser sees a byte
//   3. minReader/F32   — version gates, before any pixel work
//   4. dimensions      — canvas AND every declared surface, before any allocation
//   5. layer count     — every node in the parsed DTO tree (known and unknown alike) against
//                        DocumentLimits.MaxLayers, before FromManifest builds the live LayerNode tree
//   6. tiles           — crc32-verified, decoded into the fixed BytesPerTile buffer, bounded per surface
// Every failure leaves as a typed MalformedFileException or UnsupportedFormatVersionException; a raw
// exception from the BCL (Enum.Parse, JSON, zip) must never escape ReadAsync.
internal sealed class DfpReader
{
    // The reader capability level this build implements; a manifest demanding more is rejected by name
    // rather than misread (doc 10 §Versioning policy). It is a constructor parameter rather than a bare
    // constant so the gate can be evaluated at any support level, not only this build's.
    private const int CurrentReader = 2;
    private const long MimetypeCapBytes = 256;

    private static ReadOnlySpan<byte> Mimetype => "application/x-darkfoto"u8;

    // The tile codec is the reader's one dependency (the writer's mirror image: DfpWriter takes its
    // encoder and store). v1 stores Raw/Deflate, so the shipped Deflate codec is the default.
    private readonly ITileCodec _codec;
    private readonly int _supportedReader;
    private readonly FormatReadLimits _limits;

    public DfpReader()
        : this(new DeflateTileCodec()) { }

    public DfpReader(ITileCodec codec)
        : this(codec, CurrentReader) { }

    internal DfpReader(ITileCodec codec, int supportedReader, FormatReadLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(codec);
        _codec = codec;
        _supportedReader = supportedReader;
        _limits = limits ?? FormatReadLimits.Default;
    }

    public async Task<OpenResult> ReadAsync(
        Stream input,
        EngineRuntime runtime,
        IProgress<OperationProgress>? progress,
        CancellationToken ct,
        ImmutableArray<Slice>? slices = null
    )
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(runtime);

        progress?.Report(new OperationProgress(0.0, "Opening"));
        using var zip = OpenArchive(input);
        ValidateMimetype(zip);

        var manifest = ReadManifest(zip, ct);
        ValidateVersion(manifest);
        ValidateDimensions(manifest);
        ValidateLayerCount(manifest);

        // Re-register the embedded profile BEFORE the revision is rebuilt, so the canvas's profile id
        // resolves to the real primaries and curve instead of silently falling back to sRGB.
        var warnings = new List<ImportWarning>();
        RestoreEmbeddedProfile(zip, manifest, runtime, warnings, ct);
        var blocks = ReadMetadataBlocks(zip, warnings, ct);

        ct.ThrowIfCancellationRequested();
        progress?.Report(new OperationProgress(null, "Reading tiles"));

        DocumentRevision revision;
        DfpUnknownNodeSidecar sidecar;
        using (var resolver = new ZipTileResolver(zip, manifest, runtime.Store, _codec, ct, _limits))
            revision = Rebuild(manifest, resolver, warnings, blocks, runtime.CameraProfiles, runtime.RawDecoder, out sidecar, ct);
        // The resolver dropped its own surface refs on dispose, so the revision — which AddRef'd every
        // surface in its constructor — is now sole owner. A throw inside the using frees them instead.

        try
        {
            CheckDevelopSource(manifest.Develop, warnings, ct);
            revision = DocumentRevision.ReplaceSlices(revision, slices);
        }
        catch
        {
            revision.Release(); // never leak the AddRef'd tree while we are still its only owner
            throw;
        }

        // AdoptAsync takes ownership: from here the Document holds the revision, so a later failure must
        // NOT release it here — that would double-free the tree the manager now points at, and a failure
        // inside the adoption itself already rolls the whole registration back. It also seeds the
        // layer-id allocator above the sidecar's ids as well as the live tree's, so a subsequent edit
        // cannot mint an id that collides with a preserved unknown node.
        var doc = await runtime.Documents.AdoptAsync(revision, sidecar, manifest.SourceFingerprint).ConfigureAwait(false);
        progress?.Report(new OperationProgress(1.0, "Done"));
        return new OpenResult { Document = doc, Warnings = [.. warnings] };
    }

    private static ZipArchive OpenArchive(Stream input)
    {
        ZipArchive? zip = null;
        try
        {
            zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
            // The central directory is read when the entries are first asked for.
            _ = zip.Entries;
            return zip;
        }
        // Truncation surfaces as either depending on WHERE the archive was cut: a damaged central
        // directory reads as invalid data, a cut-short one runs off the end of the stream. Both are the
        // same user-facing fact. EndOfStreamException is matched specifically rather than its IOException
        // base, so a genuine disk fault still propagates as an IO error instead of a "malformed file".
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            zip?.Dispose();
            throw new MalformedFileException("The file is not a readable .dfp container (corrupt or truncated archive).", ex);
        }
    }

    // mimetype is STORED and first so the container is identifiable without inflating anything.
    // The raw EXIF/XMP the container carries (doc 10's metadata entries). Reading them back is what
    // keeps a saved document's metadata alive across a reopen.
    private static (byte[]? Exif, byte[]? Xmp, byte[]? Iptc) ReadMetadataBlocks(
        ZipArchive zip,
        List<ImportWarning> warnings,
        CancellationToken ct
    ) =>
        (
            BareExif(ReadBlock(zip, "metadata/exif.bin", FormatCaps.ExifBlockBytes, "EXIF", warnings, ct)),
            ReadBlock(zip, "metadata/xmp.xml", FormatCaps.XmpPacketBytes, "XMP", warnings, ct),
            ReadBlock(zip, "metadata/iptc.bin", FormatCaps.IptcBlockBytes, "IPTC", warnings, ct)
        );

    // A document saved before the codec registry stored a JPEG's EXIF with its APP1 "Exif\0\0" prefix; an open now
    // gives the block from its byte-order mark, so the prefix is cut to reopen both alike.
    private static byte[]? BareExif(byte[]? exif) =>
        exif is not null && exif.AsSpan().StartsWith("Exif\0\0"u8) ? (exif.Length == 6 ? null : exif[6..]) : exif;

    // Two different failures with two different answers (doc 10 §Error handling): an entry OVER its cap is
    // hostile and fails the open naming the cap, while a merely CORRUPT one loses the metadata and keeps the
    // document. ReadCapped raises MalformedFileException, which is not an InvalidDataException, so the cap
    // violation travels straight past the corrupt-entry catch below.
    private static byte[]? ReadBlock(
        ZipArchive zip,
        string name,
        long cap,
        string block,
        List<ImportWarning> warnings,
        CancellationToken ct
    )
    {
        var entry = zip.GetEntry(name);
        if (entry is null)
        {
            return null;
        }
        if (entry.Length > cap)
        {
            throw new MalformedFileException($"'{name}' declares {entry.Length} bytes, over the {cap}-byte cap.");
        }
        try
        {
            using var stream = entry.OpenRead();
            byte[] bytes = ReadCapped(stream, cap, name, ct);
            return bytes.Length == 0 ? null : bytes;
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            // A corrupt entry loses metadata, never the document; the next save writes the file without the block.
            warnings.Add(
                new ImportWarning(
                    ImportWarningKind.MetadataUnreadable,
                    $"The document's stored {block} metadata is damaged and was left out; saving over the file removes it."
                )
            );
            return null;
        }
    }

    // Best-effort: a document whose profile bytes are missing or unreadable still opens, and still
    // falls back to sRGB — the same behaviour as before, just no longer the ONLY behaviour.
    private static void RestoreEmbeddedProfile(
        ZipArchive zip,
        DfpManifest manifest,
        EngineRuntime runtime,
        List<ImportWarning> warnings,
        CancellationToken ct
    )
    {
        if (!DfpWriter.ProfileEntryName(manifest.Canvas.ProfileRef, out string? name))
        {
            return;
        }
        var entry = zip.GetEntry(name!);
        if (entry is null)
        {
            return;
        }
        // Capped before the inflate, and the cap violation is deliberately NOT swallowed by the fallback
        // below: MalformedFileException derives from FileFormatException, so reading inside that catch
        // would turn a zip bomb into a silent sRGB fallback (doc 10 §Error handling wants it named).
        if (entry.Length > FormatCaps.IccBytes)
        {
            throw new MalformedFileException($"'{name}' declares {entry.Length} bytes, over the {FormatCaps.IccBytes}-byte cap.");
        }
        byte[] icc;
        try
        {
            using var stream = entry.OpenRead();
            icc = ReadCapped(stream, FormatCaps.IccBytes, name!, ct);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            // a corrupt entry leaves the document on the sRGB fallback
            warnings.Add(
                new ImportWarning(
                    ImportWarningKind.ProfileDiscarded,
                    "The document's stored colour profile is corrupt; its pixels are interpreted as sRGB."
                )
            );
            return;
        }
        try
        {
            runtime.Color.RegisterProfile(icc);
        }
        catch (Exception ex) when (ex is FileFormatException or InvalidDataException or IOException)
        {
            // an unparseable profile, or one that is not a matrix RGB profile (UnsupportedFormatException),
            // leaves the document on the sRGB fallback rather than failing the open
            warnings.Add(
                new ImportWarning(
                    ImportWarningKind.ProfileDiscarded,
                    "The document's stored colour profile cannot be a working profile; its pixels are interpreted as sRGB."
                )
            );
        }
    }

    private static void ValidateMimetype(ZipArchive zip)
    {
        var entry = zip.GetEntry("mimetype") ?? throw new MalformedFileException("Not a .dfp: the mimetype entry is missing.");
        byte[] bytes = ReadEntryCapped(entry, MimetypeCapBytes, "mimetype");
        if (!bytes.AsSpan().SequenceEqual(Mimetype))
            throw new MalformedFileException("Not a .dfp: unexpected mimetype content.");
    }

    private static DfpManifest ReadManifest(ZipArchive zip, CancellationToken ct)
    {
        var entry = zip.GetEntry("manifest.json") ?? throw new MalformedFileException("The .dfp container has no manifest.");
        byte[] bytes = ReadEntryCapped(entry, FormatCaps.ManifestBytes, "manifest.json", ct);
        try
        {
            return DfpJson.Read(bytes, DfpJsonContext.Default.DfpManifest);
        }
        catch (JsonException ex)
        {
            throw new MalformedFileException("The .dfp manifest is not valid JSON.", ex);
        }
    }

    // The cap must hold BEFORE the entry is materialized (NFR-10 — a hostile manifest entry is rejected
    // pre-parse), and it must not rest on a number the file itself supplies. ZipArchiveEntry.Length is the
    // central directory's DECLARED uncompressed size and is attacker-controlled, so it is only a cheap
    // early reject for an honestly-huge entry; ReadCapped below is the authoritative bound.
    //
    // On .NET the two together are belt and braces: ZipArchive hands the inflate its declared uncompressed
    // size and truncates the output there, so an entry that UNDER-declares arrives short (and fails the
    // parser) rather than inflating without bound. ReadCapped does not lean on that implementation detail.
    internal static byte[] ReadEntryCapped(ZipArchiveEntry entry, long cap, string what, CancellationToken ct = default)
    {
        if (entry.Length > cap)
            throw new MalformedFileException($"'{what}' declares {entry.Length} bytes, over the {cap}-byte cap.");
        try
        {
            using var source = entry.OpenRead();
            return ReadCapped(source, cap, what, ct);
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            throw new MalformedFileException($"'{what}' is corrupt.", ex);
        }
    }

    // Counted read: bounds what the stream ACTUALLY produces, never what it claimed it would. Stops the
    // moment the next block would cross the cap, so an over-producing source is refused after at most one
    // buffer of overshoot instead of being drained into memory.
    internal static byte[] ReadCapped(Stream source, long cap, string what, CancellationToken ct = default)
    {
        byte[] rented = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            using var buffer = new MemoryStream();
            int read;
            while ((read = source.Read(rented, 0, rented.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                if (buffer.Length + read > cap)
                    throw new MalformedFileException($"'{what}' exceeds the {cap}-byte cap.");
                buffer.Write(rented, 0, read);
            }
            return buffer.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private void ValidateVersion(DfpManifest manifest)
    {
        if (manifest.MinReader > _supportedReader)
            throw new UnsupportedFormatVersionException(manifest.MinReader, _supportedReader);
        // D4 headroom: the schema accepts "F32" structurally so a v2 canvas header round-trips, but a v1
        // reader has no float pixel path — reject rather than misread the tile payload as integer.
        if (string.Equals(manifest.Canvas.PixelDepth, "F32", StringComparison.Ordinal))
            throw new UnsupportedFormatVersionException(_supportedReader + 1, _supportedReader);
    }

    private void ValidateDimensions(DfpManifest manifest)
    {
        _limits.CheckDimensions(manifest.Canvas.Width, manifest.Canvas.Height);
        // Each declared surface is allocated at ITS OWN recorded extent (a sub-canvas crop/paste, a
        // super-canvas rotate), so a hostile surface row needs its own bound — the canvas check above
        // would not catch it.
        foreach (var surface in manifest.Surfaces)
            _limits.CheckDimensions(surface.Width, surface.Height);
    }

    // doc 10 §hardening line 339 mandates the 1,000-layer DocumentLimits cap "before allocation" for every
    // format. A node count is not a declared header field the way width/height are, so the earliest this can
    // fire is right here: the manifest's own bytes are already bounded by FormatCaps.ManifestBytes (so the
    // DTO graph JSON just deserialized cannot itself be unbounded), but nothing yet stops a manifest packed
    // with millions of tiny sibling nodes under that cap from amplifying into a live LayerNode tree that
    // every command path assumes is capped at MaxLayers. Counting the DTO tree BEFORE FromManifest runs
    // means a hostile node count is rejected before the live tree — and the per-node work FromManifest does
    // (tile resolution, immutable-array construction) — ever starts.
    //
    // Unknown nodes count too: DfpUnknownDto is preserved via the sidecar rather than mapped into a
    // LayerNode, but it is still one node in the tree, so a hostile file cannot dodge the cap by declaring
    // nonsense "kind" values.
    private void ValidateLayerCount(DfpManifest manifest) => _limits.CheckLayerCount(CountNodes(manifest.Root));

    internal static int CountNodes(DfpNodeDto node)
    {
        int count = 1;
        if (node is DfpGroupDto group)
            foreach (var child in group.Children)
                count += CountNodes(child);
        return count;
    }

    private static DocumentRevision Rebuild(
        DfpManifest manifest,
        ITileResolver resolver,
        List<ImportWarning> warnings,
        (byte[]? Exif, byte[]? Xmp, byte[]? Iptc) blocks,
        Dcp.ICameraProfileResolver? cameraProfiles,
        Raw.IRawDecoder? rawDecoder,
        out DfpUnknownNodeSidecar sidecar,
        CancellationToken ct
    )
    {
        try
        {
            return new DfpDocumentSerializer().FromManifest(
                manifest,
                resolver,
                warnings.Add,
                out sidecar,
                new DocumentMetadata
                {
                    ExifBlock = blocks.Exif ?? ReadOnlyMemory<byte>.Empty,
                    XmpBlock = blocks.Xmp ?? ReadOnlyMemory<byte>.Empty,
                    IptcBlock = blocks.Iptc ?? ReadOnlyMemory<byte>.Empty,
                },
                cameraProfiles,
                rawDecoder,
                ct
            );
        }
        catch (Exception ex) when (IsManifestDataError(ex))
        {
            throw new MalformedFileException("The .dfp manifest describes an unreadable document.", ex);
        }
    }

    // The mapping layer (Task 8) maps a WELL-FORMED manifest; it does not defend against adversarial
    // content. A garbage enum token, a truncated opaque payload, or an out-of-range number surfaces from
    // the BCL as an untyped exception (Enum.Parse throws ArgumentException, STJ throws JsonException).
    // The reader is the trust boundary, so each of those becomes a typed MalformedFileException here —
    // MalformedFileException/UnsupportedFormatVersionException (ImagingException) and
    // OperationCanceledException deliberately fall outside this filter and propagate unchanged.
    internal static bool IsManifestDataError(Exception ex) =>
        ex
            is ArgumentException
                or FormatException
                or JsonException
                or NotSupportedException
                or KeyNotFoundException
                or IndexOutOfRangeException
                or OverflowException
                or InvalidOperationException;

    // FR-DEV-03 / D30: a develop document stores its RAW source by reference (path + SHA-256), never by
    // value. On open, report whether that external file still matches. These are WARNINGS, not
    // failures: opening never fails over this file's absence or mismatch, because the pristine pixels
    // a raw recipe needs are embedded in the container itself (Task 3).
    //
    // This check speaks ONLY to the negative's PROVENANCE -- whether the external file is still where
    // it was and still the one this document was developed from -- and says NOTHING about whether the
    // recipe itself survived. That is ReadDevelop's question (DfpDocumentSerializer), decided by
    // IsUsableCameraColor and its sibling give-up gates, not by this method's cheaper DTO check: a
    // persisted Camera block being PRESENT only means a colour block was written, not that ReadDevelop
    // found it usable, so a malformed one (a wrong-length RgbCam, say) still fails ReadDevelop's check
    // and drops the recipe while this method's own read of the DTO is untouched by that. A version of
    // this warning that branched on DTO presence to claim the recipe survived was tried and reverted
    // (Task 5 fix round 1): it produced two DevelopSourceMissing warnings on the SAME open that flatly
    // contradicted each other -- this one saying the recipe loaded, ReadDevelop's saying it did not.
    // Two independently-true, narrower warnings compose correctly; synchronising one wide one against
    // the method that actually decides the recipe's fate does not.
    private static void CheckDevelopSource(DfpDevelopDto? develop, List<ImportWarning> warnings, CancellationToken ct)
    {
        if (develop?.Source is not { } source)
            return;
        // An embedded source persists its pristine pixels as an ordinary surface in the tile map, so
        // there is no external file to verify.
        if (!string.Equals(source.Kind, "raw", StringComparison.Ordinal) || string.IsNullOrEmpty(source.Path))
            return;

        switch (CheckRawSource(source.Path, source.Sha256, ct))
        {
            case DevelopSourceState.Missing:
                warnings.Add(
                    new ImportWarning(
                        ImportWarningKind.DevelopSourceMissing,
                        $"The develop source '{source.Path}' can no longer be found; the link between "
                            + "this document and that negative is broken."
                    )
                );
                break;
            case DevelopSourceState.Changed:
                warnings.Add(
                    new ImportWarning(
                        ImportWarningKind.DevelopSourceChanged,
                        $"The develop source '{source.Path}' has changed since this document was "
                            + "saved; the file at this path is no longer the negative this document "
                            + "was developed from."
                    )
                );
                break;
        }
    }

    internal enum DevelopSourceState
    {
        Ok,
        Missing,
        Changed,
    }

    // Kept separate from the warning plumbing so the hash compare itself is directly testable. An
    // unreadable path reports Missing rather than throwing: a develop source on a disconnected drive or
    // behind a permission denial must degrade to a warning, never stop the document from opening.
    internal static DevelopSourceState CheckRawSource(string path, string? expectedSha256, CancellationToken ct = default)
    {
        try
        {
            if (!File.Exists(path))
                return DevelopSourceState.Missing;
            // The document supplies the path. A device, a pipe and the like exist with no length, and reading one can
            // wait or run without end.
            // Nor does a document get to have a file of any size read through.
            if (new FileInfo(path).Length is 0 or > FormatCaps.RawFileBytes)
                return DevelopSourceState.Changed;
            if (string.IsNullOrEmpty(expectedSha256))
                return DevelopSourceState.Ok; // nothing recorded to compare against
            using var stream = File.OpenRead(path);
            string actual = Convert.ToHexString(HashOf(stream, ct));
            return string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase)
                ? DevelopSourceState.Ok
                : DevelopSourceState.Changed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DevelopSourceState.Missing;
        }
    }

    private static byte[] HashOf(Stream stream, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] rented = ArrayPool<byte>.Shared.Rent(1 << 20);
        try
        {
            int read;
            while ((read = stream.Read(rented, 0, rented.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                hash.AppendData(rented, 0, read);
            }
            return hash.GetHashAndReset();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }
}

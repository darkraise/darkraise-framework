using System.IO.Compression;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Metadata.Exif;
using Darkraise.Imaging.Metadata.Iptc;
using Darkraise.Imaging.Metadata.Xmp;
using Darkraise.IO;

namespace Darkraise.Imaging.Metadata.Containers;

// Where one container element (segment, chunk, box) holding a block of Kind sits, and whether that kind parsed whole.
// IsRead is false for a further block of a kind of which the set holds another one.
internal readonly record struct BlockLocation(MetadataKinds Kind, long Offset, long Length, bool Parsed, bool IsRead);

// One adapter's read: the set, where its blocks sit, whether a sequence failure cut the walk short, and the adapter's
// own walk result in State.
internal sealed record ContainerScan(
    IByteSource Source,
    MetadataSet Set,
    IReadOnlyList<BlockLocation> Blocks,
    bool HasContainerWarning,
    object? State
)
{
    // Where the blocks start that the set was read from.
    public HashSet<long> ReadOffsets() => [.. Blocks.Where(block => block.IsRead).Select(block => block.Offset)];
}

// Turns the blocks an adapter (or MetadataReader.Parse) finds into a MetadataSet under the read's limits: a block over
// MaxBlockBytes or failing to parse becomes one warning (or throws in strict mode), MaxTotalBytes counts every block
// loaded and throws in both modes. Warnings of the block readers, which report offset 0, are moved to the block's
// offset; Parse's offsets stay block-relative.
internal sealed class BlockCollector(IByteSource source, MetadataReadOptions options, CancellationToken cancellationToken)
{
    private const ushort IptcResource = 0x0404;
    private const ushort IptcDigestResource = 0x0425;

    private readonly MetadataLimits _limits = options.Limits;
    private readonly List<(MetadataKinds Kind, long Offset, long Length)> _locations = [];
    private readonly List<EmbeddedThumbnail> _thumbnails = [];
    private readonly HashSet<long> _xmpAt = [];
    private long? _exifAt;
    private long _total;
    private ExifData? _exif;
    private ExifData? _propertyExif;
    private byte[]? _exifBlock;
    private XmpPacket? _xmp;
    private IptcData? _iptc;
    private IccBlock? _icc;
    private byte[]? _storedExif;
    private byte[]? _storedXmp;
    private byte[]? _storedIptc;
    private byte[]? _storedIcc;
    private IptcDigestState _digest;
    private bool _iptcStandard;

    // A resource block that parsed without an IPTC resource: there is no IPTC to read, and an edit may add one.
    private bool _irbWithoutIptc;
    private int? _orientation;

    public List<MetadataWarning> Warnings { get; } = [];

    public bool HasContainerWarning { get; private set; }

    public CancellationToken CancellationToken => cancellationToken;

    // The bytes counted against MaxTotalBytes so far.
    public long TotalBytes => _total;

    public void Locate(MetadataKinds kind, long offset, long length) => _locations.Add((kind, offset, length));

    // Whether a block of this size may be loaded: false (with a warning) over MaxBlockBytes in a lenient read; an
    // ImageLimitExceededException past MaxTotalBytes in either mode.
    public bool Admit(MetadataWarningKind kind, long length, long offset)
    {
        if (length > _limits.MaxBlockBytes)
        {
            Fail(
                kind,
                offset,
                new ImageLimitExceededException(
                    $"The {kind} block at {offset} takes {length} bytes, more than the MaxBlockBytes limit of {_limits.MaxBlockBytes}."
                )
            );
            return false;
        }

        Charge(kind, length, offset);
        return true;
    }

    // Counts bytes against MaxTotalBytes alone, such as those a decompression produced; throws past it in either mode.
    public void Charge(MetadataWarningKind kind, long length, long offset)
    {
        if (length > _limits.MaxTotalBytes - _total)
        {
            throw new ImageLimitExceededException(
                $"The metadata blocks take more than the MaxTotalBytes limit of {_limits.MaxTotalBytes}; the {kind} block at {offset} adds {length} bytes."
            );
        }

        _total += length;
    }

    // A per-block failure: a warning in a lenient read, the exception in a strict one.
    public void Fail(MetadataWarningKind kind, long offset, Exception exception)
    {
        if (options.Strict)
        {
            throw exception;
        }

        Warnings.Add(new MetadataWarning(kind, offset, exception.GetType().Name, exception.Message));
    }

    // A failure of the element sequence after the locating structure: the blocks found so far are kept.
    public void ContainerFailure(long offset, MalformedFileException exception)
    {
        if (options.Strict)
        {
            throw exception;
        }

        HasContainerWarning = true;
        Warnings.Add(new MetadataWarning(MetadataWarningKind.Container, offset, exception.GetType().Name, exception.Message));
    }

    // An EXIF block stored whole in the source, from its byte-order mark; Admit has charged it.
    public void AddExif(long tiffStart, long length, long offset)
    {
        byte[] stored = Read(tiffStart, length);
        _exifAt = offset;
        _storedExif = stored;
        _exifBlock = null;
        _exif = _propertyExif = ExifReader.Read(
            source,
            tiffStart,
            length,
            options,
            isTiffFamily: false,
            Warnings,
            cancellationToken
        );
        if (_exif is not null)
        {
            ListThumbnail(_exif, tiffStart, length, offset);
        }
    }

    // An EXIF block that is not stored as such in the source (decoded, or a block of Parse): offsets of its warnings
    // and thumbnails are relative to the block, then moved by offset.
    public void AddExifBytes(byte[] tiff, long offset, bool listThumbnails)
    {
        _exifAt = offset;
        _storedExif = tiff;
        _exifBlock = tiff;
        using var block = ByteSource.FromMemory(tiff);
        int first = Warnings.Count;
        _exif = _propertyExif = ExifReader.Read(block, 0, tiff.Length, options, isTiffFamily: false, Warnings, cancellationToken);
        Rebase(first, offset);
        if (_exif is not null && listThumbnails)
        {
            ListThumbnail(_exif, 0, tiff.Length, offset);
        }
    }

    // An EXIF model the adapter assembled itself (a TIFF-family file, CR3's CMT boxes, RW2's JpgFromRaw), with the
    // block ToBlocks carries for it, and the model Properties read: ExifTool builds MWG composites from the main
    // document only, so an RW2's properties come from its own IFDs, not the JpgFromRaw EXIF. Deferred values of both
    // sit in the source.
    public void SetExif(ExifData? exif, byte[]? stored, ExifData? propertyExif)
    {
        _exifAt = null;
        _exif = exif;
        _propertyExif = propertyExif;
        _storedExif = stored;
        _exifBlock = null;
    }

    public void AddThumbnail(EmbeddedThumbnail thumbnail) => _thumbnails.Add(thumbnail);

    public void AddXmp(byte[] packet, long offset) => AddXmp(packet, [], offset);

    // A JPEG's main packet and its extended-XMP chunks; the joined packet is what ToBlocks carries.
    public void AddXmp(byte[] main, IReadOnlyList<(long Offset, ReadOnlyMemory<byte> Data)> chunks, long offset)
    {
        int first = Warnings.Count;
        _xmpAt.Clear();
        _xmpAt.Add(offset);
        if (chunks.Count == 0)
        {
            _xmp = XmpReader.Read(main, options, Warnings, cancellationToken);
        }
        else
        {
            _xmp = ExtendedXmp.Join(main, [.. chunks.Select(chunk => chunk.Data)], options, Warnings, out string? guid);
            _xmpAt.UnionWith(chunks.Where(chunk => ExtendedXmp.BelongsTo(chunk.Data.Span, guid)).Select(chunk => chunk.Offset));
        }

        Rebase(first, offset);
        _storedXmp = chunks.Count > 0 && _xmp is { IsIncomplete: false } ? _xmp.ToBytes() : main;
    }

    // A Photoshop image resource block; its 0x0404 resource is the IPTC block. Standard is where ExifTool counts the
    // IPTC as the file's own (IPTC.pm's isStandardIPTC: a JPEG's APP13, a TIFF's IPTC-NAA tag, Parse's block): only
    // standard IPTC feeds Properties.
    public void AddIrb(ReadOnlySpan<byte> irb, long offset, bool standard)
    {
        IrbBlock block;
        try
        {
            block = IrbBlock.Parse(irb);
        }
        catch (MalformedFileException e)
        {
            // Spec §2: ToBlocks carries a block that did not parse as stored, here the IIM read whole before the defect.
            if (IrbBlock.ParseBeforeDefect(irb).Get(IptcResource) is { } stored)
            {
                _storedIptc = stored.ToArray();
            }

            Fail(MetadataWarningKind.Iptc, offset, e);
            return;
        }

        _irbWithoutIptc = block.Get(IptcResource) is null;
        if (block.Get(IptcResource) is { } iim)
        {
            AddIim(iim.ToArray(), offset, standard);
            if (block.Get(IptcDigestResource) is { } digest)
            {
                _digest = digest.Span.SequenceEqual(IrbBlock.Digest(iim.Span)) ? IptcDigestState.Match : IptcDigestState.Mismatch;
            }
        }
    }

    public void AddIim(byte[] iim, long offset, bool standard)
    {
        _storedIptc = iim;
        _digest = IptcDigestState.None;
        _iptcStandard = standard;
        int first = Warnings.Count;
        _iptc = IimCodec.Read(iim, options, Warnings);
        Rebase(first, offset);
    }

    public void AddIcc(byte[] profile)
    {
        _storedIcc = profile;
        _icc = new IccBlock(profile);
    }

    // A zlib stream inflated under MaxBlockBytes; null (with a warning of kind) when it is corrupt or too large.
    public byte[]? Inflate(ReadOnlySpan<byte> compressed, MetadataWarningKind kind, long offset)
    {
        try
        {
            using var input = new MemoryStream(compressed.ToArray(), writable: false);
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            byte[] buffer = new byte[16_384];
            int read;
            while ((read = zlib.Read(buffer)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (output.Length + read > _limits.MaxBlockBytes)
                {
                    throw new ImageLimitExceededException(
                        $"The compressed {kind} block at {offset} inflates past the MaxBlockBytes limit of {_limits.MaxBlockBytes}."
                    );
                }

                output.Write(buffer, 0, read);
            }

            return output.ToArray();
        }
        // zlib's own errors (a preset dictionary, an unexpected return code) arrive as ZLibException, an IOException;
        // the input is a MemoryStream, so no other IOException can occur.
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            Fail(
                kind,
                offset,
                new MalformedFileException($"The compressed {kind} block at {offset} is not a valid zlib stream.", e)
            );
            return null;
        }
        catch (ImageLimitExceededException e)
        {
            Fail(kind, offset, e);
            return null;
        }
    }

    // The orientation a container's decoders apply (HEIF irot/imir, the JPEG XL header): it replaces EXIF's.
    public void SetOrientation(int orientation) => _orientation = orientation;

    public byte[] Read(long offset, long length)
    {
        cancellationToken.ThrowIfCancellationRequested();
        byte[] bytes = new byte[length];
        Read(offset, bytes);
        return bytes;
    }

    public void Read(long offset, Span<byte> destination)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (source.ReadAt(offset, destination) != destination.Length)
        {
            throw new MalformedFileException(
                $"The block at {offset} declares {destination.Length} bytes, past the end of the source."
            );
        }
    }

    public MetadataSet Build(string? containerId)
    {
        using var exifBlock = _exifBlock is null ? null : ByteSource.FromMemory(_exifBlock);
        var properties = MwgReader.Read(
            _propertyExif,
            exifBlock ?? source,
            _limits.MaxBlockBytes,
            _xmp,
            _iptcStandard ? _iptc : null,
            _iptcStandard ? _digest : IptcDigestState.None,
            _orientation,
            Warnings
        );
        return new(
            containerId,
            _exif,
            _xmp,
            _iptc,
            _icc,
            _thumbnails.OrderBy(t => t.Offset).ToList(),
            Warnings,
            new ImageMetadata(_storedIcc, _storedExif, _storedXmp, _storedIptc),
            properties
        );
    }

    public ContainerScan Scan(string containerId, object? state)
    {
        var set = Build(containerId);
        var blocks = _locations
            .Select(l => new BlockLocation(l.Kind, l.Offset, l.Length, Parsed(l.Kind), IsRead(l.Kind, l.Offset)))
            .ToList();
        return new ContainerScan(source, set, blocks, HasContainerWarning, state);
    }

    private bool IsRead(MetadataKinds kind, long offset) =>
        kind switch
        {
            MetadataKinds.Exif => _exifAt is null || _exifAt == offset,
            MetadataKinds.Xmp => _xmpAt.Count == 0 || _xmpAt.Contains(offset),
            _ => true,
        };

    private bool Parsed(MetadataKinds kind) =>
        kind switch
        {
            MetadataKinds.Exif => _exif is { IsIncomplete: false },
            MetadataKinds.Xmp => _xmp is { IsIncomplete: false },
            MetadataKinds.Iptc => _iptc is not null || _irbWithoutIptc,
            MetadataKinds.Icc => _icc is not null,
            _ => true,
        };

    private void Rebase(int first, long offset)
    {
        for (int i = first; i < Warnings.Count; i++)
        {
            Warnings[i] = Warnings[i] with { Offset = Warnings[i].Offset + offset };
        }
    }

    // IFD1's JPEGInterchangeFormat thumbnail, located in the source (tiffStart and length bound the EXIF block).
    private void ListThumbnail(ExifData exif, long tiffStart, long length, long offset)
    {
        if (
            exif.Ifd1?.Find(ExifTags.JpegInterchangeFormat) is not { } start
            || exif.Ifd1.Find(ExifTags.JpegInterchangeFormatLength) is not { } size
            || !TryGetSingle(start, out ulong at)
            || !TryGetSingle(size, out ulong bytes)
        )
        {
            return;
        }

        if (at > (ulong)length || bytes > (ulong)length - at)
        {
            Fail(
                MetadataWarningKind.Thumbnail,
                offset,
                new MalformedFileException(
                    $"The IFD1 thumbnail at {at} takes {bytes} bytes, past the end of the {length}-byte EXIF block."
                )
            );
            return;
        }

        if (bytes > 0)
        {
            _thumbnails.Add(
                new EmbeddedThumbnail(ThumbnailSource.ExifIfd1, "jpeg", null, null, tiffStart + (long)at, (long)bytes)
            );
        }
    }

    private static bool TryGetSingle(ExifEntry entry, out ulong value)
    {
        value = 0;
        if (entry.Count != 1)
        {
            return false;
        }

        if (entry.TryGetUInt32s(out uint[] longs))
        {
            value = longs[0];
            return true;
        }

        if (entry.TryGetUInt16s(out ushort[] shorts))
        {
            value = shorts[0];
            return true;
        }

        return false;
    }
}

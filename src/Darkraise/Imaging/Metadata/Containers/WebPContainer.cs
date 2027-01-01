using System.Buffers.Binary;
using Darkraise.Imaging.Metadata.Exif;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Metadata.Containers;

// The WebP walk: every top-level chunk (up to the sequence failure) and the VP8X flags when the file has a VP8X.
internal sealed record WebPScan(IReadOnlyList<RiffChunk> Chunks, byte? Vp8xFlags);

// WebP (spec §4) through RiffReader: the VP8X flags, ICCP, EXIF (with or without a leading Exif\0\0) and XMP.
internal sealed class WebPContainer : IMetadataContainer
{
    private const uint Webp = 0x50424557; // WEBP
    private const uint Vp8x = 0x58385056; // VP8X
    private const uint Iccp = 0x50434349; // ICCP
    private const uint Exif = 0x46495845; // EXIF
    private const uint Xmp = 0x20504D58; // "XMP "
    private const uint Vp8 = 0x20385056; // "VP8 "
    private const uint Vp8l = 0x4C385056; // VP8L
    private const uint Alpha = 0x48504C41; // ALPH
    private const byte IccFlag = 0x20;
    private const byte AlphaFlag = 0x10;
    private const byte ExifFlag = 0x08;
    private const byte XmpFlag = 0x04;
    private const int Vp8xSize = 10;

    private static ReadOnlySpan<byte> ExifPrefix => "Exif\0\0"u8;

    public string Id => "webp";

    public ContainerScan Read(IByteSource source, MetadataReadOptions options, CancellationToken cancellationToken)
    {
        var collector = new BlockCollector(source, options, cancellationToken);
        var limits = options.Limits;
        var reader = RiffReader.Open(
            source,
            new ContainerLimits(
                MaxNestingDepth: limits.MaxNestingDepth,
                MaxChainLength: limits.MaxIfds,
                MaxValueBytes: limits.MaxBlockBytes,
                MaxTotalBytes: limits.MaxTotalBytes,
                MaxEntries: limits.MaxBoxes
            ),
            cancellationToken
        );
        if (reader.FormType != Webp)
        {
            throw new MalformedFileException("The RIFF file is not a WebP.");
        }

        var chunks = new List<RiffChunk>();
        try
        {
            foreach (var chunk in reader.Chunks())
            {
                chunks.Add(chunk);
            }
        }
        catch (MalformedFileException e)
        {
            long at = chunks.Count == 0 ? 12 : chunks[^1].DataOffset + chunks[^1].Size + (chunks[^1].Size & 1);
            collector.ContainerFailure(at, e);
        }

        byte? flags = null;
        bool exif = false,
            icc = false,
            xmp = false;
        Span<byte> prefix = stackalloc byte[6];
        foreach (var chunk in chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long offset = chunk.DataOffset - 8;
            switch (chunk.Id)
            {
                case Vp8x when flags is null && chunk.Size >= 1:
                    flags = collector.Read(chunk.DataOffset, 1)[0];
                    break;
                case Iccp when !icc:
                    icc = true;
                    collector.Locate(MetadataKinds.Icc, offset, chunk.Size + 8);
                    if (collector.Admit(MetadataWarningKind.Icc, chunk.Size, offset))
                    {
                        collector.AddIcc(collector.Read(chunk.DataOffset, chunk.Size));
                    }

                    break;
                case Exif when !exif:
                    exif = true;
                    collector.Locate(MetadataKinds.Exif, offset, chunk.Size + 8);
                    int skip = reader.ReadData(chunk, prefix) == 6 && prefix.SequenceEqual(ExifPrefix) ? 6 : 0;
                    if (collector.Admit(MetadataWarningKind.Exif, chunk.Size - skip, offset))
                    {
                        collector.AddExif(chunk.DataOffset + skip, chunk.Size - skip, offset);
                    }

                    break;
                case Xmp when !xmp:
                    xmp = true;
                    collector.Locate(MetadataKinds.Xmp, offset, chunk.Size + 8);
                    if (collector.Admit(MetadataWarningKind.Xmp, chunk.Size, offset))
                    {
                        collector.AddXmp(collector.Read(chunk.DataOffset, chunk.Size), offset);
                    }

                    break;
            }
        }

        return collector.Scan(Id, new WebPScan(chunks, flags));
    }

    public MakerNoteOutcome? Rewrite(
        ContainerScan scan,
        ResolvedEdit edit,
        Stream output,
        MetadataWriteOptions options,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        var source = scan.Source;
        var chunks = ((WebPScan)scan.State!).Chunks;
        Span<byte> declared = stackalloc byte[4];
        source.ReadAt(4, declared);
        long riffEnd = 8 + (long)BinaryPrimitives.ReadUInt32LittleEndian(declared);
        if (source.Length > riffEnd)
        {
            warnings.Add(
                new MetadataWarning(
                    MetadataWarningKind.Container,
                    riffEnd,
                    nameof(MalformedFileException),
                    $"The {source.Length - riffEnd} bytes after the RIFF data are not part of the WebP and are not carried."
                )
            );
        }

        // Every chunk is built before the first byte is written.
        MakerNoteOutcome? outcome = null;
        byte[]? icc = edit.Icc.Value is { Length: > 0 } profile ? Chunk(Iccp, profile) : null;
        byte[]? exif = null;
        if (edit.Exif.Value is { } data)
        {
            (byte[] block, outcome) = ExifLayout.Write(data, ExifLayoutMode.KeepBase, source, warnings);
            exif = Chunk(Exif, block);
        }

        byte[]? xmp = edit.Xmp.Value is { } packet ? Chunk(Xmp, packet.ToBytes()) : null;
        bool Rewritten(uint id) =>
            id switch
            {
                Iccp => edit.Icc.Action != BlockAction.Keep,
                Exif => edit.Exif.Action != BlockAction.Keep,
                Xmp => edit.Xmp.Action != BlockAction.Keep,
                _ => false,
            };
        bool Present(uint id, byte[]? replacement) => Rewritten(id) ? replacement is not null : chunks.Any(c => c.Id == id);
        bool hasIcc = Present(Iccp, icc),
            hasExif = Present(Exif, exif),
            hasXmp = Present(Xmp, xmp);

        // The VP8X goes first, its metadata flags set from what the output holds; a simple file gains one only when
        // the output holds metadata. A new profile follows it; new EXIF and XMP take their old chunks' places, or go
        // at the end, EXIF before any XMP. Every old chunk of a rewritten kind is dropped.
        int extended = IndexOf(chunks, Vp8x);
        byte[]? header =
            extended >= 0 ? Vp8xOf(source, chunks[extended], cancellationToken)
            : hasIcc || hasExif || hasXmp ? NewVp8x(source, chunks, cancellationToken)
            : null;
        var pieces = new List<Piece>();
        if (header is not null)
        {
            header[0] = (byte)(
                (header[0] & ~(IccFlag | ExifFlag | XmpFlag))
                | (hasIcc ? IccFlag : 0)
                | (hasExif ? ExifFlag : 0)
                | (hasXmp ? XmpFlag : 0)
            );
            pieces.Add(new Piece(Chunk(Vp8x, header)));
        }

        if (icc is not null)
        {
            pieces.Add(new Piece(icc));
        }

        var read = scan.ReadOffsets();
        int exifAt = Rewritten(Exif) ? IndexOf(chunks, Exif) : -1;
        int xmpAt = Rewritten(Xmp) ? IndexOf(chunks, Xmp) : -1;
        for (int i = 0; i < chunks.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunk = chunks[i];
            if (exif is not null && (i == exifAt || (exifAt < 0 && chunk.Id == Xmp)))
            {
                pieces.Add(new Piece(exif));
                exif = null;
            }

            if (xmp is not null && i == xmpAt)
            {
                pieces.Add(new Piece(xmp));
                xmp = null;
            }

            MetadataKinds kind = chunk.Id switch
            {
                Exif => MetadataKinds.Exif,
                Xmp => MetadataKinds.Xmp,
                _ => MetadataKinds.None,
            };
            if (chunk.Id != Vp8x && !Rewritten(chunk.Id) && !edit.DropsUnread(kind, chunk.DataOffset - 8, read))
            {
                pieces.Add(new Piece(chunk));
            }
        }

        foreach (byte[]? added in new[] { exif, xmp })
        {
            if (added is not null)
            {
                pieces.Add(new Piece(added));
            }
        }

        long size = 4 + pieces.Sum(p => p.Length);
        if (size > uint.MaxValue)
        {
            throw new ImageLimitExceededException($"The rewritten WebP would take {size} bytes, more than a RIFF size holds.");
        }

        Span<byte> riff = stackalloc byte[12];
        "RIFF"u8.CopyTo(riff);
        BinaryPrimitives.WriteUInt32LittleEndian(riff[4..], (uint)size);
        "WEBP"u8.CopyTo(riff[8..]);
        output.Write(riff);
        foreach (var piece in pieces)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (piece.Bytes is { } bytes)
            {
                output.Write(bytes);
                continue;
            }

            var chunk = piece.Source;
            RewriteCopy.Copy(source, chunk.DataOffset - 8, chunk.Size + 8, output, cancellationToken);
            if ((chunk.Size & 1) != 0)
            {
                output.WriteByte(0);
            }
        }

        return outcome;
    }

    // One chunk of the output: new bytes (header, data and padding), or a source chunk copied and padded.
    private readonly record struct Piece(byte[]? Bytes, RiffChunk Source)
    {
        public Piece(byte[] bytes)
            : this(bytes, default) { }

        public Piece(RiffChunk chunk)
            : this(null, chunk) { }

        public long Length => Bytes?.Length ?? 8 + Source.Size + (Source.Size & 1);
    }

    private static int IndexOf(IReadOnlyList<RiffChunk> chunks, uint id)
    {
        for (int i = 0; i < chunks.Count; i++)
        {
            if (chunks[i].Id == id)
            {
                return i;
            }
        }

        return -1;
    }

    private static byte[] Vp8xOf(IByteSource source, RiffChunk chunk, CancellationToken cancellationToken)
    {
        if (chunk.Size < Vp8xSize)
        {
            throw new MalformedFileException(
                $"The VP8X chunk at {chunk.DataOffset - 8} holds {chunk.Size} bytes, fewer than 10."
            );
        }

        return RewriteCopy.Read(source, chunk.DataOffset, Vp8xSize, cancellationToken);
    }

    // A VP8X for a simple file: the canvas from the VP8 key frame or VP8L header, the alpha flag from an ALPH chunk
    // or the VP8L header's alpha bit.
    private static byte[] NewVp8x(IByteSource source, IReadOnlyList<RiffChunk> chunks, CancellationToken cancellationToken)
    {
        int at = IndexOf(chunks, Vp8);
        int lossless = IndexOf(chunks, Vp8l);
        if (at < 0 || (lossless >= 0 && lossless < at))
        {
            at = lossless;
        }

        if (at < 0)
        {
            throw new MalformedFileException("The WebP holds no VP8 or VP8L bitstream to take a VP8X canvas from.");
        }

        var chunk = chunks[at];
        long offset = chunk.DataOffset - 8;
        int width,
            height;
        bool alpha;
        if (chunk.Id == Vp8)
        {
            byte[] frame = chunk.Size >= 10 ? RewriteCopy.Read(source, chunk.DataOffset, 10, cancellationToken) : [];
            if (frame.Length < 10 || (frame[0] & 1) != 0 || frame[3] != 0x9D || frame[4] != 0x01 || frame[5] != 0x2A)
            {
                throw new MalformedFileException($"The VP8 chunk at {offset} does not start with a key frame header.");
            }

            width = BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(6)) & 0x3FFF;
            height = BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(8)) & 0x3FFF;
            alpha = IndexOf(chunks, Alpha) >= 0;
        }
        else
        {
            byte[] bits = chunk.Size >= 5 ? RewriteCopy.Read(source, chunk.DataOffset, 5, cancellationToken) : [];
            if (bits.Length < 5 || bits[0] != 0x2F)
            {
                throw new MalformedFileException($"The VP8L chunk at {offset} does not start with its signature.");
            }

            uint value = BinaryPrimitives.ReadUInt32LittleEndian(bits.AsSpan(1));
            width = (int)(value & 0x3FFF) + 1;
            height = (int)((value >> 14) & 0x3FFF) + 1;
            alpha = ((value >> 28) & 1) != 0;
        }

        if (width == 0 || height == 0)
        {
            throw new MalformedFileException($"The bitstream at {offset} declares an empty canvas.");
        }

        byte[] header = new byte[Vp8xSize];
        header[0] = alpha ? AlphaFlag : (byte)0;
        WriteUInt24(header.AsSpan(4), width - 1);
        WriteUInt24(header.AsSpan(7), height - 1);
        return header;
    }

    private static void WriteUInt24(Span<byte> destination, int value)
    {
        destination[0] = (byte)value;
        destination[1] = (byte)(value >> 8);
        destination[2] = (byte)(value >> 16);
    }

    // Id, little-endian size, data and a zero pad byte after odd-sized data.
    private static byte[] Chunk(uint id, ReadOnlySpan<byte> data)
    {
        byte[] chunk = new byte[8 + data.Length + (data.Length & 1)];
        BinaryPrimitives.WriteUInt32LittleEndian(chunk, id);
        BinaryPrimitives.WriteUInt32LittleEndian(chunk.AsSpan(4), (uint)data.Length);
        data.CopyTo(chunk.AsSpan(8));
        return chunk;
    }
}

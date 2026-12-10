using Darkraise.IO;

namespace Darkraise.Imaging.Metadata.Containers;

// One GIF block after the logical screen: its introducer (0x21 extension, 0x2C image), its label (extensions), where
// it starts, where its data sub-blocks start and where its block terminator sits.
internal readonly record struct GifBlock(byte Introducer, byte Label, long Offset, long DataOffset, long Terminator)
{
    public long End => Terminator + 1;
}

// The GIF walk: the end of the logical screen and global colour table, then every block up to the trailer.
internal sealed record GifScan(long HeaderEnd, IReadOnlyList<GifBlock> Blocks);

// GIF (spec §4): the application extensions "XMP DataXMP" (the packet stored raw across the sub-blocks, followed by
// the 258-byte magic trailer) and "ICCRGBG1012" (the profile in the sub-blocks' data).
internal sealed class GifContainer : IMetadataContainer
{
    private const int ApplicationIdLength = 11;
    private const int MagicTrailerLength = 257;

    private static ReadOnlySpan<byte> XmpId => "XMP DataXMP"u8;
    private static ReadOnlySpan<byte> IccId => "ICCRGBG1012"u8;

    public string Id => "gif";

    public ContainerScan Read(IByteSource source, MetadataReadOptions options, CancellationToken cancellationToken)
    {
        var collector = new BlockCollector(source, options, cancellationToken);
        Span<byte> screen = stackalloc byte[13];
        if (source.ReadAt(0, screen) != 13 || !(screen[..6].SequenceEqual("GIF87a"u8) || screen[..6].SequenceEqual("GIF89a"u8)))
        {
            throw new MalformedFileException("The GIF header or logical screen descriptor is missing.");
        }

        long headerEnd = 13 + ((screen[10] & 0x80) != 0 ? 3 << (1 + (screen[10] & 7)) : 0);
        var blocks = Walk(source, headerEnd, options, collector, cancellationToken);
        bool xmp = false,
            icc = false;
        Span<byte> id = stackalloc byte[ApplicationIdLength];
        foreach (var block in blocks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (block.Introducer != 0x21 || block.Label != 0xFF || block.DataOffset - block.Offset != 3 + ApplicationIdLength)
            {
                continue;
            }

            source.ReadAt(block.Offset + 3, id);
            if (!xmp && id.SequenceEqual(XmpId))
            {
                xmp = true;
                collector.Locate(MetadataKinds.Xmp, block.Offset, block.End - block.Offset);
                ReadXmp(collector, block);
            }
            else if (!icc && id.SequenceEqual(IccId))
            {
                icc = true;
                collector.Locate(MetadataKinds.Icc, block.Offset, block.End - block.Offset);
                ReadIcc(source, collector, block);
            }
        }

        return collector.Scan(Id, new GifScan(headerEnd, blocks));
    }

    public MakerNoteOutcome? Rewrite(
        ContainerScan scan,
        ResolvedEdit edit,
        Stream output,
        MetadataWriteOptions options,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("Rewriting GIF metadata is not supported yet.");

    private static List<GifBlock> Walk(
        IByteSource source,
        long position,
        MetadataReadOptions options,
        BlockCollector collector,
        CancellationToken cancellationToken
    )
    {
        var blocks = new List<GifBlock>();
        Span<byte> head = stackalloc byte[10];
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (source.ReadAt(position, head[..1]) != 1)
                {
                    throw new MalformedFileException($"The GIF ends at {position} before its trailer.");
                }

                long start = position;
                long data;
                byte label = 0;
                switch (head[0])
                {
                    case 0x3B:
                        return blocks;
                    case 0x21:
                        if (source.ReadAt(position + 1, head[..2]) != 2)
                        {
                            throw new MalformedFileException($"The GIF extension at {position} ends inside its header.");
                        }

                        label = head[0];
                        // An extension's first sub-block is its fixed header (11 bytes for an application extension).
                        data =
                            label == 0xFF && head[1] == ApplicationIdLength ? position + 3 + ApplicationIdLength : position + 2;
                        break;
                    case 0x2C:
                        if (source.ReadAt(position + 1, head[..10]) != 10)
                        {
                            throw new MalformedFileException($"The GIF image at {position} ends inside its descriptor.");
                        }

                        int localTable = (head[8] & 0x80) != 0 ? 3 << (1 + (head[8] & 7)) : 0;
                        data = position + 10 + localTable + 1;
                        break;
                    default:
                        throw new MalformedFileException($"The GIF has an unknown block 0x{head[0]:X2} at {position}.");
                }

                if (blocks.Count >= options.Limits.MaxBoxes)
                {
                    throw new ImageLimitExceededException(
                        $"The GIF holds more than {options.Limits.MaxBoxes} blocks, over the MaxBoxes limit."
                    );
                }

                long terminator = SkipSubBlocks(source, data, cancellationToken);
                blocks.Add(new GifBlock(head[0] == 0x2C ? (byte)0x2C : (byte)0x21, label, start, data, terminator));
                position = terminator + 1;
            }
        }
        catch (MalformedFileException e)
        {
            collector.ContainerFailure(position, e);
            return blocks;
        }
    }

    // The offset of the zero-length sub-block that ends a chain starting at position.
    private static long SkipSubBlocks(IByteSource source, long position, CancellationToken cancellationToken)
    {
        Span<byte> size = stackalloc byte[1];
        int count = 0;
        while (true)
        {
            if (source.ReadAt(position, size) != 1)
            {
                throw new MalformedFileException($"The GIF ends at {position} inside a sub-block chain.");
            }

            if (size[0] == 0)
            {
                return position;
            }

            if (++count % 4_096 == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            position += 1 + size[0];
        }
    }

    // The packet is the raw bytes from the first sub-block to the terminator, its length bytes being packet bytes,
    // less the magic trailer (0x01, then 0xFF down to 0x00) that makes a GIF reader skip it.
    private static void ReadXmp(BlockCollector collector, GifBlock block)
    {
        long length = block.Terminator - block.DataOffset;
        if (!collector.Admit(MetadataWarningKind.Xmp, length, block.Offset))
        {
            return;
        }

        byte[] raw = collector.Read(block.DataOffset, length);
        int packet = raw.Length;
        if (raw.Length >= MagicTrailerLength && IsMagicTrailer(raw.AsSpan(raw.Length - MagicTrailerLength)))
        {
            packet -= MagicTrailerLength;
        }

        collector.AddXmp(raw[..packet], block.Offset);
    }

    private static bool IsMagicTrailer(ReadOnlySpan<byte> tail)
    {
        if (tail[0] != 0x01)
        {
            return false;
        }

        for (int i = 1; i < tail.Length; i++)
        {
            if (tail[i] != (byte)(0x100 - i))
            {
                return false;
            }
        }

        return true;
    }

    private static void ReadIcc(IByteSource source, BlockCollector collector, GifBlock block)
    {
        Span<byte> size = stackalloc byte[1];
        long total = 0;
        for (long at = block.DataOffset; at < block.Terminator; at += 1 + size[0])
        {
            source.ReadAt(at, size);
            total += size[0];
        }

        if (!collector.Admit(MetadataWarningKind.Icc, total, block.Offset))
        {
            return;
        }

        byte[] profile = new byte[total];
        int written = 0;
        for (long at = block.DataOffset; at < block.Terminator; at += 1 + size[0])
        {
            source.ReadAt(at, size);
            collector.Read(at + 1, size[0]).CopyTo(profile, written);
            written += size[0];
        }

        collector.AddIcc(profile);
    }
}

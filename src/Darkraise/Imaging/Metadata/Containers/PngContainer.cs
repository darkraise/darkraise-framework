using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Darkraise.IO;

namespace Darkraise.Imaging.Metadata.Containers;

// One PNG chunk: its type, the offset of its length field and its data length.
internal readonly record struct PngChunk(uint Type, long Offset, long Length)
{
    public long DataOffset => Offset + 8;

    public long End => Offset + 12 + Length;
}

// The PNG walk: every chunk up to IEND (or the sequence failure).
internal sealed record PngScan(IReadOnlyList<PngChunk> Chunks);

// PNG and APNG (spec §4): eXIf, iTXt XML:com.adobe.xmp and iCCP, and ImageMagick's "Raw profile type exif, iptc,
// xmp, icc" text chunks for a kind no standard chunk holds.
internal sealed class PngContainer : IMetadataContainer
{
    private const uint Exif = 0x65584966; // eXIf
    private const uint InternationalText = 0x69545874; // iTXt
    private const uint Text = 0x74455874; // tEXt
    private const uint CompressedText = 0x7A545874; // zTXt
    private const uint Icc = 0x69434350; // iCCP
    private const uint End = 0x49454E44; // IEND
    private const int MaxKeyword = 79;

    private static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static ReadOnlySpan<byte> ExifPrefix => "Exif\0\0"u8;
    private static ReadOnlySpan<byte> PhotoshopPrefix => "Photoshop 3.0\0"u8;

    public string Id => "png";

    public ContainerScan Read(IByteSource source, MetadataReadOptions options, CancellationToken cancellationToken)
    {
        var collector = new BlockCollector(source, options, cancellationToken);
        Span<byte> signature = stackalloc byte[8];
        if (source.ReadAt(0, signature) != 8 || !signature.SequenceEqual(Signature))
        {
            throw new MalformedFileException("The PNG signature is missing.");
        }

        var chunks = Walk(source, options, collector, cancellationToken);
        var rawProfiles = new List<(string Kind, PngChunk Chunk)>();
        var standard = MetadataKinds.None;
        foreach (var chunk in chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (chunk.Type)
            {
                case Exif when (standard & MetadataKinds.Exif) == 0:
                    standard |= MetadataKinds.Exif;
                    collector.Locate(MetadataKinds.Exif, chunk.Offset, chunk.End - chunk.Offset);
                    if (collector.Admit(MetadataWarningKind.Exif, chunk.Length, chunk.Offset))
                    {
                        collector.AddExif(chunk.DataOffset, chunk.Length, chunk.Offset);
                    }

                    break;
                case Icc when (standard & MetadataKinds.Icc) == 0:
                    standard |= MetadataKinds.Icc;
                    collector.Locate(MetadataKinds.Icc, chunk.Offset, chunk.End - chunk.Offset);
                    ReadIcc(collector, chunk);
                    break;
                case InternationalText or Text or CompressedText:
                    string keyword = Keyword(source, chunk);
                    if (chunk.Type == InternationalText && keyword == "XML:com.adobe.xmp" && (standard & MetadataKinds.Xmp) == 0)
                    {
                        standard |= MetadataKinds.Xmp;
                        collector.Locate(MetadataKinds.Xmp, chunk.Offset, chunk.End - chunk.Offset);
                        ReadXmp(collector, chunk);
                    }
                    else if (keyword.StartsWith("Raw profile type ", StringComparison.Ordinal))
                    {
                        rawProfiles.Add((keyword["Raw profile type ".Length..], chunk));
                    }

                    break;
            }
        }

        foreach (var (kind, chunk) in rawProfiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadRawProfile(collector, kind, chunk, ref standard);
        }

        return collector.Scan(Id, new PngScan(chunks));
    }

    public MakerNoteOutcome? Rewrite(
        ContainerScan scan,
        ResolvedEdit edit,
        Stream output,
        MetadataWriteOptions options,
        List<MetadataWarning> warnings,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("Rewriting PNG metadata is not supported yet.");

    private static List<PngChunk> Walk(
        IByteSource source,
        MetadataReadOptions options,
        BlockCollector collector,
        CancellationToken cancellationToken
    )
    {
        var chunks = new List<PngChunk>();
        Span<byte> header = stackalloc byte[8];
        long position = 8;
        try
        {
            while (position < source.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (source.ReadAt(position, header) != 8)
                {
                    throw new MalformedFileException($"The PNG chunk at {position} ends inside its header.");
                }

                uint length = BinaryPrimitives.ReadUInt32BigEndian(header);
                uint type = BinaryPrimitives.ReadUInt32BigEndian(header[4..]);
                if (length > int.MaxValue || position + 12 + length > source.Length)
                {
                    throw new MalformedFileException(
                        $"The PNG chunk at {position} declares {length} bytes, past the end of the file."
                    );
                }

                if (chunks.Count >= options.Limits.MaxBoxes)
                {
                    throw new ImageLimitExceededException(
                        $"The PNG holds more than {options.Limits.MaxBoxes} chunks, over the MaxBoxes limit."
                    );
                }

                var chunk = new PngChunk(type, position, length);
                chunks.Add(chunk);
                position = chunk.End;
                if (type == End)
                {
                    break;
                }
            }
        }
        catch (MalformedFileException e)
        {
            collector.ContainerFailure(position, e);
        }

        return chunks;
    }

    // The Latin-1 keyword before the first NUL of a text or iCCP chunk; empty when it has none.
    private static string Keyword(IByteSource source, PngChunk chunk)
    {
        Span<byte> head = stackalloc byte[MaxKeyword + 1];
        int read = source.ReadAt(chunk.DataOffset, head[..(int)Math.Min(head.Length, chunk.Length)]);
        int nul = head[..read].IndexOf((byte)0);
        return nul < 0 ? "" : Encoding.Latin1.GetString(head[..nul]);
    }

    // iCCP: keyword, NUL, compression method 0, then the zlib-compressed profile.
    private static void ReadIcc(BlockCollector collector, PngChunk chunk)
    {
        if (!collector.Admit(MetadataWarningKind.Icc, chunk.Length, chunk.Offset))
        {
            return;
        }

        byte[] data = collector.Read(chunk.DataOffset, chunk.Length);
        int nul = Array.IndexOf(data, (byte)0, 0, Math.Min(data.Length, MaxKeyword + 1));
        if (nul < 1 || nul + 1 >= data.Length || data[nul + 1] != 0)
        {
            collector.Fail(
                MetadataWarningKind.Icc,
                chunk.Offset,
                new MalformedFileException($"The iCCP chunk at {chunk.Offset} has no keyword or compression method 0.")
            );
            return;
        }

        if (collector.Inflate(data.AsSpan(nul + 2), MetadataWarningKind.Icc, chunk.Offset) is { } profile)
        {
            collector.AddIcc(profile);
        }
    }

    // iTXt: keyword, NUL, compression flag, compression method, language tag, NUL, translated keyword, NUL, text.
    private static void ReadXmp(BlockCollector collector, PngChunk chunk)
    {
        if (!collector.Admit(MetadataWarningKind.Xmp, chunk.Length, chunk.Offset))
        {
            return;
        }

        byte[] data = collector.Read(chunk.DataOffset, chunk.Length);
        if (TextStart(data, international: true) is not var (start, compressed))
        {
            collector.Fail(
                MetadataWarningKind.Xmp,
                chunk.Offset,
                new MalformedFileException($"The iTXt chunk at {chunk.Offset} ends inside its header.")
            );
            return;
        }

        byte[]? packet = compressed
            ? collector.Inflate(data.AsSpan(start), MetadataWarningKind.Xmp, chunk.Offset)
            : data[start..];
        if (packet is not null)
        {
            collector.AddXmp(packet, chunk.Offset);
        }
    }

    // Where a text chunk's text starts and whether it is compressed; null when the header is cut short.
    private static (int Start, bool Compressed)? TextStart(byte[] data, bool international)
    {
        int keywordEnd = Array.IndexOf(data, (byte)0);
        if (keywordEnd < 0)
        {
            return null;
        }

        if (!international)
        {
            return (keywordEnd + 1, false);
        }

        int at = keywordEnd + 3;
        if (at > data.Length)
        {
            return null;
        }

        bool compressed = data[keywordEnd + 1] != 0;
        for (int field = 0; field < 2; field++)
        {
            int nul = at < data.Length ? Array.IndexOf(data, (byte)0, at) : -1;
            if (nul < 0)
            {
                return null;
            }

            at = nul + 1;
        }

        return (at, compressed);
    }

    // ImageMagick's raw profile: "\n<name>\n<length>\n" then the profile as hex digits, in a tEXt, zTXt or iTXt chunk.
    // The first raw profile of a kind no standard chunk holds; later ones are ignored like repeated standard chunks.
    private static void ReadRawProfile(BlockCollector collector, string kind, PngChunk chunk, ref MetadataKinds standard)
    {
        (MetadataKinds Kind, MetadataWarningKind Warning)? target = kind switch
        {
            "exif" or "APP1" => (MetadataKinds.Exif, MetadataWarningKind.Exif),
            "iptc" => (MetadataKinds.Iptc, MetadataWarningKind.Iptc),
            "xmp" => (MetadataKinds.Xmp, MetadataWarningKind.Xmp),
            "icc" or "icm" => (MetadataKinds.Icc, MetadataWarningKind.Icc),
            _ => null,
        };
        if (target is not var (blockKinds, blockKind) || (standard & blockKinds) != 0)
        {
            return;
        }

        standard |= blockKinds;
        collector.Locate(blockKinds, chunk.Offset, chunk.End - chunk.Offset);
        if (!collector.Admit(blockKind, chunk.Length, chunk.Offset))
        {
            return;
        }

        byte[] data = collector.Read(chunk.DataOffset, chunk.Length);
        (int Start, bool Compressed)? text =
            chunk.Type == CompressedText ? ZtxtStart(data) : TextStart(data, chunk.Type == InternationalText);
        if (text is not var (start, compressed))
        {
            collector.Fail(
                blockKind,
                chunk.Offset,
                new MalformedFileException($"The raw profile chunk at {chunk.Offset} ends inside its header.")
            );
            return;
        }

        byte[]? body = compressed ? collector.Inflate(data.AsSpan(start), blockKind, chunk.Offset) : data[start..];
        if (body is null)
        {
            return;
        }

        byte[] profile;
        try
        {
            profile = DecodeRawProfile(body, chunk.Offset);
        }
        catch (MalformedFileException e)
        {
            collector.Fail(blockKind, chunk.Offset, e);
            return;
        }

        switch (blockKind)
        {
            case MetadataWarningKind.Exif:
                int skip = profile.AsSpan().StartsWith(ExifPrefix) ? ExifPrefix.Length : 0;
                collector.AddExifBytes(profile[skip..], chunk.Offset, listThumbnails: false);
                break;
            case MetadataWarningKind.Iptc:
                if (profile.AsSpan().StartsWith(PhotoshopPrefix))
                {
                    collector.AddIrb(profile.AsSpan(PhotoshopPrefix.Length), chunk.Offset, standard: false);
                }
                else if (profile.AsSpan().StartsWith("8BIM"u8))
                {
                    collector.AddIrb(profile, chunk.Offset, standard: false);
                }
                else
                {
                    collector.AddIim(profile, chunk.Offset, standard: false);
                }

                break;
            case MetadataWarningKind.Xmp:
                collector.AddXmp(profile, chunk.Offset);
                break;
            default:
                collector.AddIcc(profile);
                break;
        }
    }

    // zTXt: keyword, NUL, compression method, then the compressed text.
    private static (int Start, bool Compressed)? ZtxtStart(byte[] data)
    {
        int nul = Array.IndexOf(data, (byte)0);
        return nul < 0 || nul + 2 > data.Length ? null : (nul + 2, true);
    }

    private static byte[] DecodeRawProfile(byte[] text, long offset)
    {
        // Line 1 is empty, line 2 the profile name, line 3 the decimal length; the hex digits follow.
        int at = 0;
        for (int line = 0; line < 3; line++)
        {
            int newline = Array.IndexOf(text, (byte)'\n', at);
            if (newline < 0)
            {
                throw new MalformedFileException($"The raw profile at {offset} ends inside its header.");
            }

            if (line == 2)
            {
                string digits = Encoding.ASCII.GetString(text, at, newline - at).Trim();
                if (!long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out long declared))
                {
                    throw new MalformedFileException($"The raw profile at {offset} has no length.");
                }

                if (declared > text.Length / 2)
                {
                    throw new MalformedFileException(
                        $"The raw profile at {offset} declares {declared} bytes, more than its text holds."
                    );
                }

                at = newline + 1;
                return Hex(text.AsSpan(at), (int)declared, offset);
            }

            at = newline + 1;
        }

        throw new MalformedFileException($"The raw profile at {offset} ends inside its header.");
    }

    private static byte[] Hex(ReadOnlySpan<byte> text, int length, long offset)
    {
        byte[] profile = new byte[length];
        int nibbles = 0;
        foreach (byte c in text)
        {
            if (nibbles == length * 2)
            {
                break;
            }

            int value = c switch
            {
                >= (byte)'0' and <= (byte)'9' => c - '0',
                >= (byte)'a' and <= (byte)'f' => c - 'a' + 10,
                >= (byte)'A' and <= (byte)'F' => c - 'A' + 10,
                (byte)'\n' or (byte)'\r' or (byte)' ' or (byte)'\t' => -1,
                _ => throw new MalformedFileException($"The raw profile at {offset} holds a byte that is not a hex digit."),
            };
            if (value < 0)
            {
                continue;
            }

            profile[nibbles / 2] |= (byte)((nibbles & 1) == 0 ? value << 4 : value);
            nibbles++;
        }

        if (nibbles != length * 2)
        {
            throw new MalformedFileException($"The raw profile at {offset} holds fewer than its {length} declared bytes.");
        }

        return profile;
    }
}

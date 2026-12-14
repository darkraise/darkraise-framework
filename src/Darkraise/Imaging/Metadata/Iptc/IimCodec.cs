using System.Buffers.Binary;

namespace Darkraise.Imaging.Metadata.Iptc;

// Reads and writes IPTC-IIM datasets (spec §3): the 0x1C marker, record, number and a 15-bit length, or with the
// high bit set the number of following bytes that hold the length (the extended form). Trailing zeros end the block.
internal static class IimCodec
{
    private const byte Marker = 0x1C;

    public static IptcData? Read(ReadOnlySpan<byte> iim, MetadataReadOptions options, List<MetadataWarning> warnings)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(warnings);
        try
        {
            return new IptcData(Parse(iim, options.Limits));
        }
        catch (Exception e) when (e is MalformedFileException or ImageLimitExceededException && !options.Strict)
        {
            warnings.Add(new MetadataWarning(MetadataWarningKind.Iptc, 0, e.GetType().Name, e.Message));
            return null;
        }
    }

    public static byte[] Write(IReadOnlyList<IptcDataSet> dataSets)
    {
        long size = 0;
        foreach (var set in dataSets)
        {
            size += (set.Value.Length < 0x8000 ? 5 : 9) + set.Value.Length;
        }

        if (size > Array.MaxLength)
        {
            throw new ImageLimitExceededException($"The IPTC block would take {size} bytes, more than one array can hold.");
        }

        var bytes = new byte[size];
        int at = 0;
        foreach (var set in dataSets)
        {
            bytes[at] = Marker;
            bytes[at + 1] = set.Record;
            bytes[at + 2] = set.Number;
            if (set.Value.Length < 0x8000)
            {
                BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(at + 3), (ushort)set.Value.Length);
                at += 5;
            }
            else
            {
                BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(at + 3), 0x8004);
                BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(at + 5), (uint)set.Value.Length);
                at += 9;
            }

            set.Value.Span.CopyTo(bytes.AsSpan(at));
            at += set.Value.Length;
        }

        return bytes;
    }

    // 1:90 holds ISO 2022 escapes; ESC % G (and the ESC % / G, H, I levels) select UTF-8.
    public static bool DeclaresUtf8(IReadOnlyList<IptcDataSet> dataSets)
    {
        foreach (var set in dataSets)
        {
            if (set.Record == 1 && set.Number == 90)
            {
                var value = set.Value.Span;
                return value.SequenceEqual("\u001B%G"u8)
                    || value.SequenceEqual("\u001B%/G"u8)
                    || value.SequenceEqual("\u001B%/H"u8)
                    || value.SequenceEqual("\u001B%/I"u8);
            }
        }

        return false;
    }

    // The datasets whose values are text in the coded character set; the rest (versions, formats, the character set
    // itself, previews) are binary.
    public static bool IsText(byte record, byte number) =>
        record switch
        {
            1 => number is not (0 or 20 or 22 or 90 or 120 or 122),
            2 => number is not (0 or 200 or 201 or 202),
            _ => false,
        };

    private static List<IptcDataSet> Parse(ReadOnlySpan<byte> iim, MetadataLimits limits)
    {
        if (iim.Length > limits.MaxBlockBytes)
        {
            throw new ImageLimitExceededException(
                $"The IPTC block holds {iim.Length} bytes, over the MaxBlockBytes cap of {limits.MaxBlockBytes}."
            );
        }

        var sets = new List<IptcDataSet>();
        int pos = 0;
        while (pos < iim.Length)
        {
            if (iim[pos] != Marker)
            {
                if (!iim[pos..].ContainsAnyExcept((byte)0))
                {
                    break;
                }

                throw new MalformedFileException($"IPTC byte {pos} is 0x{iim[pos]:X2}, not the dataset marker 0x1C.");
            }

            if (iim.Length - pos < 5)
            {
                throw new MalformedFileException($"The IPTC dataset at {pos} ends inside its header.");
            }

            byte record = iim[pos + 1];
            byte number = iim[pos + 2];
            int start = pos;
            ushort declared = BinaryPrimitives.ReadUInt16BigEndian(iim[(pos + 3)..]);
            pos += 5;
            long length = declared;
            if ((declared & 0x8000) != 0)
            {
                int lengthBytes = declared & 0x7FFF;
                if (lengthBytes is 0 or > 4 || iim.Length - pos < lengthBytes)
                {
                    throw new MalformedFileException(
                        $"The IPTC dataset {record}:{number} at {start} has an extended length of {lengthBytes} bytes that does not fit."
                    );
                }

                length = 0;
                for (int i = 0; i < lengthBytes; i++)
                {
                    length = (length << 8) | iim[pos + i];
                }

                pos += lengthBytes;
            }

            if (length > iim.Length - pos)
            {
                throw new MalformedFileException(
                    $"The IPTC dataset {record}:{number} at {start} declares {length} bytes, past the end of the {iim.Length}-byte block."
                );
            }

            if (sets.Count >= limits.MaxIptcDataSets)
            {
                throw new ImageLimitExceededException(
                    $"The IPTC dataset at {start} is dataset number {sets.Count + 1}, over the MaxIptcDataSets cap of {limits.MaxIptcDataSets}."
                );
            }

            sets.Add(new IptcDataSet(record, number, iim.Slice(pos, (int)length).ToArray()));
            pos += (int)length;
        }

        return sets;
    }
}

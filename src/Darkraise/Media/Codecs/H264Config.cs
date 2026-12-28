using Darkraise.IO.Bits;

namespace Darkraise.Media.Codecs;

/// <summary>What a decoder of H.264 needs first (ISO/IEC 14496-15, 5.3.3), and the size of its pictures.</summary>
internal static class H264Config
{
    internal const int SequenceSet = 7;
    internal const int PictureSet = 8;
    internal const int Delimiter = 9;
    internal const int KeySlice = 5;

    internal static int KindOf(byte first) => first & 31;

    /// <summary>How many bytes the length before a unit has.</summary>
    internal static int LengthSizeOf(ReadOnlySpan<byte> config) => config.Length > 4 ? (config[4] & 3) + 1 : NalUnits.LengthSize;

    /// <summary>Makes the record of the sets that a stream begins with.</summary>
    internal static byte[] Create(IReadOnlyList<byte[]> sequences, IReadOnlyList<byte[]> pictures)
    {
        byte[] first = sequences[0];
        List<byte> data = [1, first[1], first[2], first[3], 0xFF, (byte)(0xE0 | sequences.Count)];
        Add(sequences);
        data.Add((byte)pictures.Count);
        Add(pictures);
        if (first[1] is 100 or 110 or 122 or 144 && ReadSequence(first) is { } sequence)
            data.AddRange([
                (byte)(0xFC | sequence.Chroma),
                (byte)(0xF8 | sequence.LumaBits - 8),
                (byte)(0xF8 | sequence.ChromaBits - 8),
                0,
            ]);
        return [.. data];

        void Add(IReadOnlyList<byte[]> sets)
        {
            foreach (byte[] set in sets)
                data.AddRange([(byte)(set.Length >> 8), (byte)set.Length, .. set]);
        }
    }

    /// <summary>The sets of a record.</summary>
    internal static List<byte[]> SetsOf(ReadOnlySpan<byte> config)
    {
        var sets = new List<byte[]>();
        if (config.Length < 6)
            return sets;
        var reader = new MediaBytes(config[5..], "the description of H.264");
        for (int count = reader.U8() & 31; count > 0; count--)
            sets.Add(reader.Take(reader.U16()).ToArray());
        for (int count = reader.U8(); count > 0; count--)
            sets.Add(reader.Take(reader.U16()).ToArray());
        return sets;
    }

    /// <param name="Width">The width of the pictures.</param>
    /// <param name="Height">Their height.</param>
    /// <param name="Chroma">How colours are sampled.</param>
    /// <param name="LumaBits">The bits of a sample of brightness.</param>
    /// <param name="ChromaBits">The bits of a sample of colour.</param>
    /// <param name="Reordered">How many pictures at most come before one that is shown earlier.</param>
    internal readonly record struct Sequence(int Width, int Height, int Chroma, int LumaBits, int ChromaBits, int Reordered);

    /// <summary>Reads a sequence parameter set (ITU-T H.264, 7.3.2.1.1); null when it is damaged.</summary>
    internal static Sequence? ReadSequence(ReadOnlySpan<byte> unit)
    {
        const int MostSide = 1 << 16;
        var bits = new MsbBitReader(NalUnits.Unescape(unit));
        try
        {
            bits.Read(8);
            uint profile = bits.Read(8);
            bits.Read(16);
            bits.ReadUe();
            uint chroma = 1,
                lumaBits = 8,
                chromaBits = 8;
            bool isApart = false;
            if (profile is 100 or 110 or 122 or 244 or 44 or 83 or 86 or 118 or 128 or 138 or 139 or 134 or 135)
            {
                chroma = bits.ReadUe();
                if (chroma == 3)
                    isApart = bits.Read(1) == 1;
                lumaBits += bits.ReadUe();
                chromaBits += bits.ReadUe();
                bits.Read(1);
                if (bits.Read(1) == 1)
                {
                    for (int i = 0; i < (chroma == 3 ? 12 : 8); i++)
                    {
                        if (bits.Read(1) == 1)
                            SkipScalingList(ref bits, i < 6 ? 16 : 64);
                    }
                }
            }

            bits.ReadUe();
            uint order = bits.ReadUe();
            if (order == 0)
                bits.ReadUe();
            else if (order == 1)
            {
                bits.Read(1);
                bits.ReadSe();
                bits.ReadSe();
                for (uint left = Math.Min(bits.ReadUe(), 255); left > 0; left--)
                    bits.ReadSe();
            }

            uint references = bits.ReadUe();
            bits.Read(1);
            long width = 16L * (bits.ReadUe() + 1L),
                height = 16L * (bits.ReadUe() + 1L);
            // Fields are half as high as their frame.
            bool isFrame = bits.Read(1) == 1;
            if (!isFrame)
            {
                height *= 2;
                bits.Read(1);
            }

            bits.Read(1);
            if (bits.Read(1) == 1)
            {
                int across = !isApart && chroma is 1 or 2 ? 2 : 1,
                    down = (!isApart && chroma == 1 ? 2 : 1) * (isFrame ? 1 : 2);
                width -= across * ((long)bits.ReadUe() + bits.ReadUe());
                height -= down * ((long)bits.ReadUe() + bits.ReadUe());
            }

            return
                bits.OverrunBits > 0
                || width is <= 0 or > MostSide
                || height is <= 0 or > MostSide
                || lumaBits > 14
                || chromaBits > 14
                || chroma > 3
                ? null
                : new Sequence(
                    (int)width,
                    (int)height,
                    (int)chroma,
                    (int)lumaBits,
                    (int)chromaBits,
                    // Pictures of the third order and those of the baseline come as they are shown.
                    order == 2
                    || profile == 66
                        ? 0
                        : (int)Math.Min(ReadReordered(ref bits) ?? references, DecodeTimes.MostDepth)
                );
        }
        catch (Darkraise.Imaging.MalformedFileException)
        {
            return null;
        }
    }

    // What the set tells about playing (annex E), of which the last part is wanted; null when it does not have it.
    private static uint? ReadReordered(ref MsbBitReader bits)
    {
        const uint OwnShape = 255;
        if (bits.Read(1) == 0)
            return null;
        if (bits.Read(1) == 1 && bits.Read(8) == OwnShape)
            bits.Read(32);
        if (bits.Read(1) == 1)
            bits.Read(1);
        if (bits.Read(1) == 1)
        {
            bits.Read(4);
            if (bits.Read(1) == 1)
                bits.Read(24);
        }

        if (bits.Read(1) == 1)
        {
            bits.ReadUe();
            bits.ReadUe();
        }

        if (bits.Read(1) == 1)
        {
            bits.Read(32);
            bits.Read(32);
            bits.Read(1);
        }

        bool hasRates = false;
        for (int i = 0; i < 2; i++)
        {
            if (bits.Read(1) == 0)
                continue;
            hasRates = true;
            uint count = Math.Min(bits.ReadUe(), 31) + 1;
            bits.Read(8);
            for (; count > 0; count--)
            {
                bits.ReadUe();
                bits.ReadUe();
                bits.Read(1);
            }

            bits.Read(20);
        }

        if (hasRates)
            bits.Read(1);
        bits.Read(1);
        if (bits.Read(1) == 0)
            return null;
        bits.Read(1);
        for (int i = 0; i < 4; i++)
            bits.ReadUe();
        uint reordered = bits.ReadUe();
        return bits.OverrunBits > 0 ? null : reordered;
    }

    private static void SkipScalingList(ref MsbBitReader bits, int size)
    {
        int last = 8,
            next = 8;
        for (int i = 0; i < size; i++)
        {
            if (next != 0)
                next = (last + bits.ReadSe()) & 255;
            last = next == 0 ? last : next;
        }
    }
}

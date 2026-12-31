using Darkraise.IO.Bits;

namespace Darkraise.Media.Codecs;

/// <summary>What a decoder of HEVC needs first (ISO/IEC 14496-15, 8.3.3), and the size of its pictures.</summary>
internal static class HevcConfig
{
    internal const int VideoSet = 32;
    internal const int SequenceSet = 33;
    internal const int PictureSet = 34;
    internal const int Delimiter = 35;

    private const int ProfileLength = 12;
    private const int BeforeSets = 22;

    internal static int KindOf(byte first) => first >> 1 & 63;

    /// <summary>Whether a unit is a slice with which decoding can begin.</summary>
    internal static bool IsKeySlice(int kind) => kind is >= 16 and <= 23;

    /// <summary>How many bytes the length before a unit has.</summary>
    internal static int LengthSizeOf(ReadOnlySpan<byte> config) =>
        config.Length > 21 ? (config[21] & 3) + 1 : NalUnits.LengthSize;

    /// <summary>Makes the record of the sets that a stream begins with; null when these are damaged.</summary>
    internal static byte[]? Create(IReadOnlyList<byte[]> videos, IReadOnlyList<byte[]> sequences, IReadOnlyList<byte[]> pictures)
    {
        if (ReadSequence(sequences[0]) is not { } sequence)
            return null;
        List<byte> data =
        [
            1,
            .. sequence.Profile,
            0xF0,
            0,
            0xFC,
            (byte)(0xFC | sequence.Chroma),
            (byte)(0xF8 | sequence.LumaBits - 8),
            (byte)(0xF8 | sequence.ChromaBits - 8),
            0,
            0,
            (byte)(sequence.Layers << 3 | (sequence.IsNested ? 4 : 0) | NalUnits.LengthSize - 1),
            3,
        ];
        foreach (
            (int kind, IReadOnlyList<byte[]> sets) in ((int, IReadOnlyList<byte[]>)[])
                [(VideoSet, videos), (SequenceSet, sequences), (PictureSet, pictures)]
        )
        {
            data.AddRange([(byte)(0x80 | kind), 0, (byte)sets.Count]);
            foreach (byte[] set in sets)
                data.AddRange([(byte)(set.Length >> 8), (byte)set.Length, .. set]);
        }

        return [.. data];
    }

    /// <summary>The sets of a record.</summary>
    internal static List<byte[]> SetsOf(ReadOnlySpan<byte> config)
    {
        var sets = new List<byte[]>();
        if (config.Length <= BeforeSets)
            return sets;
        var reader = new MediaBytes(config[BeforeSets..], "the description of HEVC");
        for (int kinds = reader.U8(); kinds > 0; kinds--)
        {
            reader.U8();
            for (int count = reader.U16(); count > 0; count--)
                sets.Add(reader.Take(reader.U16()).ToArray());
        }

        return sets;
    }

    internal sealed record Sequence(
        int Width,
        int Height,
        int Chroma,
        int LumaBits,
        int ChromaBits,
        int Layers,
        bool IsNested,
        byte[] Profile,
        int Reordered
    );

    /// <summary>Reads a sequence parameter set (ITU-T H.265, 7.3.2.2.1); null when it is damaged.</summary>
    internal static Sequence? ReadSequence(ReadOnlySpan<byte> unit)
    {
        const int MostSide = 1 << 16,
            At = 3;
        byte[] plain = NalUnits.Unescape(unit);
        if (plain.Length < At + ProfileLength)
            return null;
        byte[] profile = plain.AsSpan(At, ProfileLength).ToArray();
        var bits = new MsbBitReader(plain);
        try
        {
            bits.Read(20);
            int layers = (int)bits.Read(3) + 1;
            bool isNested = bits.Read(1) == 1;
            for (int i = 0; i < ProfileLength; i++)
                bits.Read(8);
            Span<bool> has = stackalloc bool[16];
            for (int i = 0; i < 2 * (layers - 1); i++)
                has[i] = bits.Read(1) == 1;
            for (int i = layers - 1; i is > 0 and < 8; i++)
                bits.Read(2);
            for (int i = 0; i < layers - 1; i++)
            {
                for (int left = (has[2 * i] ? 11 : 0) + (has[2 * i + 1] ? 1 : 0); left > 0; left--)
                    bits.Read(8);
            }

            bits.ReadUe();
            uint chroma = bits.ReadUe();
            if (chroma == 3)
                bits.Read(1);
            long width = bits.ReadUe(),
                height = bits.ReadUe();
            if (bits.Read(1) == 1)
            {
                int across = chroma is 1 or 2 ? 2 : 1,
                    down = chroma == 1 ? 2 : 1;
                width -= across * ((long)bits.ReadUe() + bits.ReadUe());
                height -= down * ((long)bits.ReadUe() + bits.ReadUe());
            }

            uint lumaBits = 8 + bits.ReadUe(),
                chromaBits = 8 + bits.ReadUe();
            bits.ReadUe();
            uint reordered = 0;
            for (int left = bits.Read(1) == 1 ? layers : 1; left > 0; left--)
            {
                bits.ReadUe();
                reordered = bits.ReadUe();
                bits.ReadUe();
            }

            return
                bits.OverrunBits > 0
                || width is <= 0 or > MostSide
                || height is <= 0 or > MostSide
                || lumaBits > 15
                || chromaBits > 15
                || chroma > 3
                || layers > 7
                ? null
                : new Sequence(
                    (int)width,
                    (int)height,
                    (int)chroma,
                    (int)lumaBits,
                    (int)chromaBits,
                    layers,
                    isNested,
                    profile,
                    (int)Math.Min(reordered, DecodeTimes.MostDepth)
                );
        }
        catch (Darkraise.Imaging.MalformedFileException)
        {
            return null;
        }
    }
}

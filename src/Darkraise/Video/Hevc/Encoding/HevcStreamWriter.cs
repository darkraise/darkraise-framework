using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Media.Codecs;

namespace Darkraise.Video.Hevc.Encoding;

/// <summary>What stands before the blocks of a picture. Other pictures are told by how much later they are shown.</summary>
internal sealed record HevcSlicePlan
{
    /// <summary>One of the kinds of <see cref="HevcSliceHeader"/>.</summary>
    internal int Kind { get; init; } = HevcSliceHeader.TypeI;

    internal bool IsKey { get; init; }

    /// <summary>Whether others are made from the picture.</summary>
    internal bool IsReference { get; init; }

    /// <summary>When it is shown, counted from the last key picture.</summary>
    internal int Order { get; init; }

    /// <summary>All pictures that are still held: those for this picture, and for later ones.</summary>
    internal int[] Held { get; init; } = [];

    /// <summary>For both lists the pictures it is made from.</summary>
    internal int[][] References { get; init; } =
    [
        [],
        [],
    ];

    /// <summary>In which list the picture is whose motion this one follows, and which it is there; null for none.</summary>
    internal (int List, int Index)? Collocated { get; init; }

    internal int Quantizer { get; init; }
}

/// <summary>Writes what stands before the blocks of HEVC (ITU-T H.265, 7.3.2 and 7.3.6), and puts the units together.</summary>
internal sealed class HevcStreamWriter
{
    internal const int MergeCandidates = 5;

    private const int OrderBits = 8,
        // The quantizer from which those of slices differ.
        UsualQuantizer = 26;

    private readonly HevcVideoLevel _level;
    private readonly bool _isHigh;
    private readonly int _bits;

    internal HevcStreamWriter(
        int width,
        int height,
        int bits,
        CicpColour color,
        HevcVideoLevel level,
        bool isHigh,
        int kept,
        int reordered
    )
    {
        (_level, _isHigh, _bits) = (level, isHigh, bits);
        byte[] video = WriteVideoSet(kept, reordered),
            sequence = WriteSequence(width, height, color, kept, reordered),
            pictures = WritePictureSet();
        Configuration = HevcConfig.Create([video], [sequence], [pictures])!;
        var headers = new HevcHeaderReader(isVideo: true);
        foreach (byte[] set in (byte[][])[video, sequence, pictures])
            headers.Accept(HevcNalUnit.Parse(set), CancellationToken.None);
        Set = headers.Pps(0)!;
    }

    /// <summary>What a decoder needs first, as files have it.</summary>
    internal byte[] Configuration { get; }

    /// <summary>What a decoder reads of it.</summary>
    internal HevcPps Set { get; }

    internal HevcSps Sequence => Set.Sps;

    /// <summary>A side in whole blocks of the smallest size.</summary>
    internal static int RoundUp(int side) => side + 7 & ~7;

    private byte[] WriteVideoSet(int kept, int reordered)
    {
        var bits = new HevcBitWriter();
        bits.WriteBits(0, 4);
        // One layer without parts, whose pictures may all be left out in turn.
        bits.WriteBits(0b11, 2);
        bits.WriteBits(0, 6 + 3);
        bits.WriteBits(1, 1);
        bits.WriteBits(0xFFFF, 16);
        WriteProfile(bits);
        WriteOrdering(bits, kept, reordered);
        bits.WriteBits(0, 6);
        bits.WriteUnsignedExpGolomb(0);
        // Nothing of time, and nothing further.
        bits.WriteBits(0, 2);
        bits.WriteTrailingBits();
        return bits.ToNalUnit(HevcConfig.VideoSet);
    }

    private void WriteProfile(HevcBitWriter bits)
    {
        const int Main = 1,
            Main10 = 2;
        bits.WriteBits(0, 2);
        bits.WriteBits(_isHigh ? 1u : 0, 1);
        bits.WriteBits((uint)(_bits == 8 ? Main : Main10), 5);
        // What decodes Main 10 decodes Main too.
        bits.WriteBits(_bits == 8 ? 1u << 31 - Main | 1u << 31 - Main10 : 1u << 31 - Main10, 32);
        // Whole pictures, not halves of rows.
        bits.WriteBits(0b1011, 4);
        bits.WriteBits(0, 32);
        bits.WriteBits(0, 12);
        bits.WriteBits((uint)_level.Number, 8);
    }

    private static void WriteOrdering(HevcBitWriter bits, int kept, int reordered)
    {
        bits.WriteBits(1, 1);
        bits.WriteUnsignedExpGolomb((uint)kept);
        bits.WriteUnsignedExpGolomb((uint)reordered);
        bits.WriteUnsignedExpGolomb(0);
    }

    private byte[] WriteSequence(int width, int height, CicpColour color, int kept, int reordered)
    {
        var bits = new HevcBitWriter();
        bits.WriteBits(0, 4 + 3);
        bits.WriteBits(1, 1);
        WriteProfile(bits);
        bits.WriteUnsignedExpGolomb(0);
        // 4:2:0.
        bits.WriteUnsignedExpGolomb(1);
        int right = RoundUp(width) - width,
            below = RoundUp(height) - height;
        bits.WriteUnsignedExpGolomb((uint)(width + right));
        bits.WriteUnsignedExpGolomb((uint)(height + below));
        bits.WriteBits(right + below > 0 ? 1u : 0, 1);
        if (right + below > 0)
        {
            bits.WriteUnsignedExpGolomb(0);
            bits.WriteUnsignedExpGolomb((uint)right / 2);
            bits.WriteUnsignedExpGolomb(0);
            bits.WriteUnsignedExpGolomb((uint)below / 2);
        }

        bits.WriteUnsignedExpGolomb((uint)_bits - 8);
        bits.WriteUnsignedExpGolomb((uint)_bits - 8);
        bits.WriteUnsignedExpGolomb(OrderBits - 4);
        WriteOrdering(bits, kept, reordered);
        // Blocks of 8 to 64 pixels, transforms of 4 to 32, which are cut once more than the blocks.
        bits.WriteUnsignedExpGolomb(0);
        bits.WriteUnsignedExpGolomb(3);
        bits.WriteUnsignedExpGolomb(0);
        bits.WriteUnsignedExpGolomb(3);
        bits.WriteUnsignedExpGolomb(1);
        bits.WriteUnsignedExpGolomb(1);
        // No weights of coefficients; uneven halves; offsets of samples; no plain samples.
        bits.WriteBits(0b0110, 4);
        // The sets of references stand in the slices, and none is held for long.
        bits.WriteUnsignedExpGolomb(0);
        bits.WriteBits(0, 1);
        // Motion follows that of another picture; edges of large blocks are smoothed.
        bits.WriteBits(0b11, 2);

        // How it is to be shown: nothing of the shape of pixels or what may be cut off, but what the colours mean.
        const uint AnyVideo = 5;
        bits.WriteBits(1, 1);
        bits.WriteBits(0b00_1, 3);
        bits.WriteBits(AnyVideo, 3);
        bits.WriteBits(color.FullRange ? 1u : 0, 1);
        bits.WriteBits(1, 1);
        bits.WriteBits((uint)color.Primaries, 8);
        bits.WriteBits((uint)color.Transfer, 8);
        bits.WriteBits((uint)color.Matrix, 8);
        // Nothing of where colours lie, of half pictures, of time, or of limits; and nothing further.
        bits.WriteBits(0, 7 + 1);
        bits.WriteTrailingBits();
        return bits.ToNalUnit(HevcConfig.SequenceSet);
    }

    private static byte[] WritePictureSet()
    {
        var bits = new HevcBitWriter();
        bits.WriteUnsignedExpGolomb(0);
        bits.WriteUnsignedExpGolomb(0);
        // Of the first flags only that signs are hidden is set.
        bits.WriteBits(0b0000010, 7);
        bits.WriteUnsignedExpGolomb(0);
        bits.WriteUnsignedExpGolomb(0);
        bits.WriteSignedExpGolomb(0);
        bits.WriteBits(0, 3);
        bits.WriteSignedExpGolomb(0);
        bits.WriteSignedExpGolomb(0);
        // No offsets in slices, weights, untouched blocks or tiles, but every row of blocks by itself.
        bits.WriteBits(0b000001, 6);
        // One slice, usual smoothing, no weights of coefficients, but lists in another order.
        bits.WriteBits(0b0001, 4);
        bits.WriteUnsignedExpGolomb(0);
        bits.WriteBits(0, 2);
        bits.WriteTrailingBits();
        return bits.ToNalUnit(HevcConfig.PictureSet);
    }

    /// <summary>What a decoder reads of the beginning of a slice.</summary>
    internal static HevcSliceHeader MakeHeader(HevcSlicePlan plan)
    {
        int[] entries0 = EntriesOf(plan, 0),
            entries1 = EntriesOf(plan, 1);
        return new HevcSliceHeader
        {
            Type = plan.Kind,
            NalType = KindOf(plan),
            PicOrderCntLsb = plan.Order & (1 << OrderBits) - 1,
            SaoLuma = true,
            SaoChroma = true,
            QpY = plan.Quantizer,
            Inter =
                plan.Kind == HevcSliceHeader.TypeI
                    ? null
                    : new HevcInterHeader
                    {
                        ActiveReferences = [plan.References[0].Length, plan.References[1].Length],
                        ListEntries = [IsUsual(entries0) ? null : entries0, IsUsual(entries1) ? null : entries1],
                        TemporalMvpEnabled = plan.Collocated is not null,
                        CollocatedFromL0 = plan.Collocated is null or { List: 0 },
                        CollocatedRefIdx = plan.Collocated?.Index ?? 0,
                        MaxNumMergeCand = MergeCandidates,
                    },
        };

        bool IsUsual(int[] entries)
        {
            int used = UsedBy(plan).Length;
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i] != i % used)
                    return false;
            }

            return true;
        }
    }

    // Those that the picture is made from, in the order of the first list: before it from near to far, then behind it.
    private static int[] UsedBy(HevcSlicePlan plan)
    {
        IEnumerable<int> used = plan.References[0].Concat(plan.References[1]).Distinct();
        return [.. used.Where(one => one < 0).OrderDescending(), .. used.Where(one => one > 0).Order()];
    }

    private static int[] EntriesOf(HevcSlicePlan plan, int list)
    {
        int[] used = UsedBy(plan);
        if (list == 1)
            used = [.. used.Where(one => one > 0), .. used.Where(one => one < 0)];
        return [.. plan.References[list].Select(one => Array.IndexOf(used, one))];
    }

    private static int KindOf(HevcSlicePlan plan) =>
        plan.IsKey ? HevcNalTypes.IdrWRadl
        : plan.IsReference ? 1
        : 0;

    /// <summary>Puts a picture together, with the length before it as files have it.</summary>
    /// <param name="plan">What it is.</param>
    /// <param name="header">What a decoder reads of that.</param>
    /// <param name="rows">Its rows of blocks.</param>
    internal byte[] Finish(HevcSlicePlan plan, HevcSliceHeader header, HevcBitWriter[] rows)
    {
        var bits = new HevcBitWriter();
        bits.WriteBits(1, 1);
        if (plan.IsKey)
            bits.WriteBits(0, 1);
        bits.WriteUnsignedExpGolomb(0);
        bits.WriteUnsignedExpGolomb((uint)header.Type);
        if (!plan.IsKey)
        {
            bits.WriteBits((uint)header.PicOrderCntLsb, OrderBits);
            WriteHeld(bits, plan);
            bits.WriteBits(plan.Collocated is null ? 0u : 1, 1);
        }

        bits.WriteBits(0b11, 2);
        if (header.Inter is { } inter)
            WriteInter(bits, plan, inter);
        bits.WriteSignedExpGolomb(header.QpY - UsualQuantizer);
        WriteLengths(bits, rows);
        bits.WriteTrailingBits();

        long symbols = 0;
        foreach (HevcBitWriter row in rows)
        {
            bits.Append(row);
            symbols += row.Bins;
        }

        bits.Bins = symbols;
        bits.BinsForSize = (long)Sequence.Width * Sequence.Height * 3 / 2 * _bits / 32;
        byte[] unit = bits.ToNalUnit(header.NalType);
        var data = new byte[NalUnits.LengthSize + unit.Length];
        BinaryPrimitives.WriteInt32BigEndian(data, unit.Length);
        unit.CopyTo(data, NalUnits.LengthSize);
        return data;
    }

    private static void WriteHeld(HevcBitWriter bits, HevcSlicePlan plan)
    {
        int[] used = UsedBy(plan),
            before = [.. plan.Held.Where(one => one < 0).OrderDescending()],
            behind = [.. plan.Held.Where(one => one > 0).Order()];
        bits.WriteBits(0, 1);
        bits.WriteUnsignedExpGolomb((uint)before.Length);
        bits.WriteUnsignedExpGolomb((uint)behind.Length);
        foreach (int[] side in (int[][])[before, behind])
        {
            int last = 0;
            foreach (int one in side)
            {
                bits.WriteUnsignedExpGolomb((uint)Math.Abs(one - last) - 1);
                bits.WriteBits(Array.IndexOf(used, one) >= 0 ? 1u : 0, 1);
                last = one;
            }
        }
    }

    private static void WriteInter(HevcBitWriter bits, HevcSlicePlan plan, HevcInterHeader inter)
    {
        int lists = plan.Kind == HevcSliceHeader.TypeB ? 2 : 1,
            used = UsedBy(plan).Length;
        bits.WriteBits(1, 1);
        for (int list = 0; list < lists; list++)
            bits.WriteUnsignedExpGolomb((uint)inter.ActiveReferences[list] - 1);
        for (int list = 0; list < lists && used > 1; list++)
        {
            int[]? entries = inter.ListEntries[list];
            bits.WriteBits(entries is null ? 0u : 1, 1);
            foreach (int entry in entries ?? [])
                bits.WriteBits((uint)entry, 32 - int.LeadingZeroCount(used - 1));
        }

        // Both vectors of a block are told.
        if (lists == 2)
            bits.WriteBits(0, 1);
        if (inter.TemporalMvpEnabled)
        {
            if (lists == 2)
                bits.WriteBits(inter.CollocatedFromL0 ? 1u : 0, 1);
            if (inter.ActiveReferences[inter.CollocatedFromL0 ? 0 : 1] > 1)
                bits.WriteUnsignedExpGolomb((uint)inter.CollocatedRefIdx);
        }

        bits.WriteUnsignedExpGolomb(5 - MergeCandidates);
    }

    // Where the rows begin, counted as they stand in the unit.
    private static void WriteLengths(HevcBitWriter bits, HevcBitWriter[] rows)
    {
        bits.WriteUnsignedExpGolomb((uint)rows.Length - 1);
        if (rows.Length == 1)
            return;
        long most = 0;
        foreach (HevcBitWriter row in rows.AsSpan(0, rows.Length - 1))
            most = Math.Max(most, row.EscapedLength());
        int length = Math.Max(32 - int.LeadingZeroCount((int)most - 1), 1);
        bits.WriteUnsignedExpGolomb((uint)length - 1);
        foreach (HevcBitWriter row in rows.AsSpan(0, rows.Length - 1))
            bits.WriteBits((uint)row.EscapedLength() - 1, length);
    }
}

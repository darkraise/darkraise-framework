using System.Buffers;
using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.IO.Bits;
using Darkraise.Media.Codecs;

namespace Darkraise.Video.H264.Encoding;

/// <summary>What stands before the macroblocks of a picture.</summary>
internal sealed record H264SlicePlan
{
    internal H264SliceKind Kind { get; init; }

    internal bool IsKey { get; init; }

    /// <summary>A number that the key picture before has not.</summary>
    internal int Key { get; init; }

    /// <summary>Whether others are made from the picture.</summary>
    internal bool IsReference { get; init; }

    /// <summary>Which picture it is since the last key picture, among those that others are made from.</summary>
    internal int Number { get; init; }

    /// <summary>When it is shown, counted from the last key picture.</summary>
    internal int Order { get; init; }

    /// <summary>For both lists the numbers of the references, and when they are shown.</summary>
    internal (int Number, int Order)[][] References { get; init; } =
    [
        [],
        [],
    ];

    /// <summary>All pictures that are kept when it is decoded.</summary>
    internal (int Number, int Order)[] Kept { get; init; } = [];

    /// <summary>The numbers of those that are no longer kept behind it.</summary>
    internal int[] Dropped { get; init; } = [];

    internal int Quantizer { get; init; }
}

/// <summary>Writes what stands before the macroblocks of H.264 (ITU-T H.264, 7.3.2 and 7.3.3).</summary>
internal sealed class H264StreamWriter
{
    internal const int Profile = 100;

    private const int NumberBits = 8,
        OrderBits = 8,
        // The quantizer from which those of slices differ.
        UsualQuantizer = 26,
        // How many bits a vector has at most; older versions of the standard allowed 16.
        LongestVector = 15;

    private const int KeyUnit = 5,
        OtherUnit = 1;

    internal H264StreamWriter(int width, int height, CicpColour color, H264Level level, int kept, int reordered)
    {
        (Columns, Rows) = (width + 15 >> 4, height + 15 >> 4);
        byte[] sequence = Unit(3 << 5 | H264Config.SequenceSet, WriteSequence(width, height, color, level, kept, reordered)),
            pictures = Unit(3 << 5 | H264Config.PictureSet, WritePictureSet());
        Configuration = H264Config.Create([sequence], [pictures]);
        var bits = new H264Bits();
        bits.Load(sequence.AsSpan(1));
        Sequence = H264Sequence.Read(bits);
        bits.Load(pictures.AsSpan(1));
        Set = H264PictureSet.Read(bits, [Sequence], out _);
    }

    /// <summary>How many macroblocks a row has.</summary>
    internal int Columns { get; }

    /// <summary>How many rows of macroblocks there are.</summary>
    internal int Rows { get; }

    /// <summary>What a decoder needs first, as files have it.</summary>
    internal byte[] Configuration { get; }

    internal H264Sequence Sequence { get; }

    internal H264PictureSet Set { get; }

    private byte[] WriteSequence(int width, int height, CicpColour color, H264Level level, int kept, int reordered)
    {
        var bits = new Bits();
        bits.Write(Profile, 8);
        bits.Write(0, 8);
        bits.Write(level.Number, 8);
        bits.WriteUnsigned(0);
        // 4:2:0 with 8 bits, no weights of coefficients.
        bits.WriteUnsigned(1);
        bits.WriteUnsigned(0);
        bits.WriteUnsigned(0);
        bits.Write(0, 2);
        bits.WriteUnsigned(NumberBits - 4);
        bits.WriteUnsigned(0);
        bits.WriteUnsigned(OrderBits - 4);
        bits.WriteUnsigned(kept);
        bits.Write(0, 1);
        bits.WriteUnsigned(Columns - 1);
        bits.WriteUnsigned(Rows - 1);
        // Only frames, and motion that is not told is that of quarters.
        bits.Write(0b11, 2);
        int right = Columns * 16 - width,
            below = Rows * 16 - height;
        bits.Write(right + below > 0 ? 1 : 0, 1);
        if (right + below > 0)
        {
            bits.WriteUnsigned(0);
            bits.WriteUnsigned(right / 2);
            bits.WriteUnsigned(0);
            bits.WriteUnsigned(below / 2);
        }

        // How it is to be shown: nothing of the shape of pixels or what may be cut off, but what the colours mean.
        const int AnyVideo = 5;
        bits.Write(1, 1);
        bits.Write(0b00_1, 3);
        bits.Write(AnyVideo, 3);
        bits.Write(color.FullRange ? 1 : 0, 1);
        bits.Write(1, 1);
        bits.Write(color.Primaries, 8);
        bits.Write(color.Transfer, 8);
        bits.Write(color.Matrix, 8);
        // Nothing of where colours lie, of time, or of rates; whether pictures come in another order than they are shown.
        bits.Write(0b00000_1, 6);
        bits.Write(1, 1);
        bits.WriteUnsigned(0);
        bits.WriteUnsigned(0);
        bits.WriteUnsigned(LongestVector);
        bits.WriteUnsigned(LongestVector);
        bits.WriteUnsigned(reordered);
        bits.WriteUnsigned(kept);
        return bits.Finish();
    }

    private static byte[] WritePictureSet()
    {
        var bits = new Bits();
        bits.WriteUnsigned(0);
        bits.WriteUnsigned(0);
        // By arithmetic, one group of macroblocks, one reference in each list unless a slice says otherwise, no weights.
        bits.Write(0b10, 2);
        bits.WriteUnsigned(0);
        bits.WriteUnsigned(0);
        bits.WriteUnsigned(0);
        bits.Write(0, 3);
        bits.WriteSigned(0);
        bits.WriteSigned(0);
        bits.WriteSigned(0);
        bits.Write(0, 3);
        // Transforms of 8 by 8.
        bits.Write(0b10, 2);
        bits.WriteSigned(0);
        return bits.Finish();
    }

    /// <summary>Writes the beginning of a slice, and reads it as a decoder does.</summary>
    internal H264Slice Begin(H264SlicePlan plan, out byte[] data)
    {
        const int AllAlike = 5;
        var bits = new Bits();
        bits.WriteUnsigned(0);
        bits.WriteUnsigned(AllAlike + (int)plan.Kind);
        bits.WriteUnsigned(0);
        bits.Write(plan.Number & (1 << NumberBits) - 1, NumberBits);
        if (plan.IsKey)
            bits.WriteUnsigned(plan.Key & 1);
        bits.Write(plan.Order & (1 << OrderBits) - 1, OrderBits);
        if (plan.Kind == H264SliceKind.B)
            bits.Write(1, 1);
        if (plan.Kind != H264SliceKind.I)
            WriteReferences(bits, plan);
        if (plan.IsKey)
            bits.Write(0, 2);
        else if (plan.IsReference)
            WriteDropped(bits, plan);
        if (plan.Kind != H264SliceKind.I)
            bits.WriteUnsigned(0);
        bits.WriteSigned(plan.Quantizer - UsualQuantizer);
        data = bits.FinishWithOnes();
        var reader = new H264Bits();
        reader.Load([.. data, 0x80]);
        return H264Slice.Read(reader, plan.IsKey ? KeyUnit : OtherUnit, plan.IsReference ? 1 : 0, [Sequence], [Set]);
    }

    private static void WriteReferences(Bits bits, H264SlicePlan plan)
    {
        int lists = plan.Kind == H264SliceKind.B ? 2 : 1;
        bits.Write(1, 1);
        for (int list = 0; list < lists; list++)
            bits.WriteUnsigned(plan.References[list].Length - 1);
        for (int list = 0; list < lists; list++)
        {
            (int Number, int Order)[] wanted = plan.References[list];
            bool isUsual = wanted.AsSpan().SequenceEqual(UsualOrder(plan, list).AsSpan(0, wanted.Length));
            bits.Write(isUsual ? 0 : 1, 1);
            if (isUsual)
                continue;
            const int Less = 0,
                More = 1,
                End = 3;
            int last = plan.Number;
            foreach ((int number, _) in wanted)
            {
                bits.WriteUnsigned(number < last ? Less : More);
                bits.WriteUnsigned(Math.Abs(number - last) - 1);
                last = number;
            }

            bits.WriteUnsigned(End);
        }
    }

    // The order that a decoder takes when it is not told another (8.2.4.2).
    private static (int Number, int Order)[] UsualOrder(H264SlicePlan plan, int list)
    {
        if (plan.Kind == H264SliceKind.P)
            return [.. plan.Kept.OrderByDescending(one => one.Number)];
        (int Number, int Order)[] before =
            [.. plan.Kept.Where(one => one.Order < plan.Order).OrderByDescending(one => one.Order)],
            behind = [.. plan.Kept.Where(one => one.Order > plan.Order).OrderBy(one => one.Order)];
        if (list == 0)
            return [.. before, .. behind];
        (int Number, int Order)[] second = [.. behind, .. before];
        // Both lists are not to be the same.
        if (second.Length > 1 && (before.Length == 0 || behind.Length == 0))
            (second[0], second[1]) = (second[1], second[0]);
        return second;
    }

    private static void WriteDropped(Bits bits, H264SlicePlan plan)
    {
        const int Drop = 1,
            End = 0;
        bits.Write(plan.Dropped.Length > 0 ? 1 : 0, 1);
        if (plan.Dropped.Length == 0)
            return;
        foreach (int number in plan.Dropped)
        {
            bits.WriteUnsigned(Drop);
            bits.WriteUnsigned(plan.Number - number - 1);
        }

        bits.WriteUnsigned(End);
    }

    /// <summary>Puts a slice together, with the length before it as files have it.</summary>
    /// <param name="plan">What it is.</param>
    /// <param name="head">What stands before its macroblocks.</param>
    /// <param name="blocks">Its macroblocks.</param>
    /// <param name="symbols">How many symbols these have.</param>
    internal byte[] Finish(H264SlicePlan plan, byte[] head, ReadOnlySpan<byte> blocks, long symbols)
    {
        int weight =
            plan.IsKey ? 3
            : plan.IsReference ? 2
            : 0;
        byte[] unit = Unit(weight << 5 | (plan.IsKey ? KeyUnit : OtherUnit), [.. head, .. blocks]);
        // 32 symbols may stand in 3 bytes beside 96 for each macroblock; more need words of zeros behind the slice (7.4.2.10).
        const int FreeSymbols = 96;
        ReadOnlySpan<byte> word = [0, 0, 3];
        long missing = (3 * (symbols - (long)FreeSymbols * Columns * Rows) + 31) / 32 - unit.Length;
        int words = (int)Math.Max((missing + word.Length - 1) / word.Length, 0),
            length = unit.Length + words * word.Length;
        var data = new byte[4 + length];
        BinaryPrimitives.WriteInt32BigEndian(data, length);
        unit.CopyTo(data, 4);
        for (int i = 0; i < words; i++)
            word.CopyTo(data.AsSpan(4 + unit.Length + i * word.Length));
        return data;
    }

    // No three bytes are to look like the beginning of a unit (7.4.1).
    private static byte[] Unit(int first, ReadOnlySpan<byte> data)
    {
        var unit = new byte[data.Length + data.Length / 2 + 2];
        unit[0] = (byte)first;
        int count = 1,
            zeros = 0;
        foreach (byte one in data)
        {
            if (zeros == 2 && one <= 3)
                (unit[count++], zeros) = (3, 0);
            unit[count++] = one;
            zeros = one == 0 ? zeros + 1 : 0;
        }

        return unit[..count];
    }

    private sealed class Bits
    {
        private readonly ArrayBufferWriter<byte> _data = new();
        private readonly MsbBitWriter _writer;

        internal Bits() => _writer = new MsbBitWriter(_data);

        internal void Write(int value, int count) => _writer.Write((uint)value, count);

        internal void WriteUnsigned(int value)
        {
            int length = 31 - int.LeadingZeroCount(value + 1);
            _writer.Write(0, length);
            _writer.Write((uint)(value + 1), length + 1);
        }

        internal void WriteSigned(int value) => WriteUnsigned(value > 0 ? 2 * value - 1 : -2 * value);

        internal byte[] Finish()
        {
            Write(1, 1);
            _writer.PadToByte(false);
            _writer.Flush();
            return _data.WrittenSpan.ToArray();
        }

        internal byte[] FinishWithOnes()
        {
            _writer.PadToByte(true);
            _writer.Flush();
            return _data.WrittenSpan.ToArray();
        }
    }
}

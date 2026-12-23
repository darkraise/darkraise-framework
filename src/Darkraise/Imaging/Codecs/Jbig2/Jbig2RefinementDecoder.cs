// Origin: https://pdfium.googlesource.com/pdfium/ (core/fxcodec/jbig2/jbig2_grrd_proc.cpp)
// Version: 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Darkraise.Imaging.Codecs.Jbig2;

// How a run of refinements is coded: the contexts they share, the template, and its adaptive pixels where it has them.
internal readonly record struct Jbig2RefinementCoding(byte[] Contexts, int Template, Jbig2At[] Adaptive);

// The size of a refinement's result, in which the reference's pixel (0, 0) lies at (OffsetX, OffsetY).
internal readonly record struct Jbig2RefinedBitmap(Jbig2Bitmap Reference, int Width, int Height, int OffsetX, int OffsetY);

// The generic refinement region decoding procedure (6.3).
//
// The context of a pixel is, from bit 0 up: the reference's pixels in the row below, the same row and the row above, the
// pixel before it in its own row and the pixels of the row above. Template 0 has an adaptive pixel at the end of the
// reference's row above and one at the end of the bitmap's.
internal static class Jbig2RefinementDecoder
{
    public static int ContextCount(int template) => template == 0 ? Template0.ContextCount : Template1.ContextCount;

    // Typical prediction is only for a reference of the result's size at (0, 0), as refinement regions have it.
    public static Jbig2Bitmap Decode(
        ref Jbig2ArithmeticDecoder decoder,
        in Jbig2RefinementCoding coding,
        in Jbig2RefinedBitmap refined,
        bool typicalPrediction,
        Jbig2Work work
    ) =>
        coding.Template == 0
            ? Decode<Template0>(ref decoder, in coding, in refined, typicalPrediction, work)
            : Decode<Template1>(ref decoder, in coding, in refined, typicalPrediction, work);

    private static Jbig2Bitmap Decode<T>(
        ref Jbig2ArithmeticDecoder decoder,
        in Jbig2RefinementCoding coding,
        in Jbig2RefinedBitmap refined,
        bool typicalPrediction,
        Jbig2Work work
    )
        where T : struct, ITemplate
    {
        // The unchecked reads of DecodeRow rest on this.
        ArgumentOutOfRangeException.ThrowIfLessThan(coding.Contexts.Length, T.ContextCount, nameof(coding));
        Jbig2Bitmap reference = refined.Reference;
        Jbig2Bitmap bitmap = Jbig2GenericDecoder.White(refined.Width, refined.Height, work);
        if (refined.Width == 0 || refined.Height == 0)
        {
            return bitmap;
        }

        Jbig2GenericDecoder.ChargeSlow(refined.Width, refined.Height, work);

        // Empty for template 1, which has none and no context bits for them, and at their nominal places.
        Jbig2At[] adaptive =
            coding.Template != 0 || Array.TrueForAll(coding.Adaptive, at => at is { X: -1, Y: -1 }) ? [] : coding.Adaptive;
        int typical = 0;
        for (int y = 0; y < refined.Height; y++)
        {
            work.Check(Jbig2Checkpoint.Row, y);
            if (typicalPrediction)
            {
                typical ^= decoder.Decode(ref coding.Contexts[T.TypicalContext]);
            }

            long at = (long)y - refined.OffsetY;
            var rows = new Rows
            {
                Coded = bitmap.Row(y),
                CodedAbove = RowOrWhite(bitmap, y - 1),
                Above = RowOrWhite(reference, at - 1),
                Same = RowOrWhite(reference, at),
                Below = RowOrWhite(reference, at + 1),
                OffsetX = refined.OffsetX,
                Typical = typical != 0,
            };
            if (adaptive.Length > 0)
            {
                rows.CodedAdaptive = RowOrWhite(bitmap, (long)y + adaptive[0].Y);
                rows.ReferenceAdaptive = RowOrWhite(reference, at + adaptive[1].Y);
            }

            DecodeRow<T>(ref decoder, coding.Contexts, in rows, refined.Width, adaptive);
        }

        return bitmap;
    }

    private static ReadOnlySpan<byte> RowOrWhite(Jbig2Bitmap bitmap, long y) =>
        y >= 0 && y < bitmap.Height ? bitmap.Row((int)y) : [];

    // A context is made of T's masks and the adaptive pixels' two bits, so it is always below T.ContextCount, which
    // contexts is at least as long as.
    private static void DecodeRow<T>(
        ref Jbig2ArithmeticDecoder shared,
        byte[] contexts,
        in Rows rows,
        int width,
        Jbig2At[] adaptive
    )
        where T : struct, ITemplate
    {
        // A copy the compiler can keep in registers.
        Jbig2ArithmeticDecoder decoder = shared;
        ref byte states = ref MemoryMarshal.GetArrayDataReference(contexts);
        long origin = -(long)rows.OffsetX;
        uint coded = 0;
        uint context =
            ((Pixels(rows.CodedAbove, -1) >> 5) << T.CodedAboveShift)
            | (((Pixels(rows.Above, origin + T.AboveAhead - 3) >> 5) << T.AboveShift) & T.AboveMask)
            | ((Pixels(rows.Same, origin - 1) >> 5) << T.SameShift)
            | ((Pixels(rows.Below, origin - 1) >> 5) & T.BelowMask);
        for (int x = 0; x < width; x += 8)
        {
            // The pixels that come into the context after each of these eight.
            uint codedAbove = Pixels(rows.CodedAbove, x + 2);
            uint above = Pixels(rows.Above, origin + x + T.AboveAhead);
            uint same = Pixels(rows.Same, origin + x + 2);
            uint below = Pixels(rows.Below, origin + x + 2);
            int count = Math.Min(8, width - x);

            // Eight pixels whose contexts are all white or all black, once the pixels themselves are.
            if (count == 8 && adaptive.Length == 0 && !rows.Typical && (context == 0 || context == T.ContextCount - 1))
            {
                uint all = context == 0 ? 0u : 0xFF;
                byte state = Unsafe.Add(ref states, context);
                if (
                    codedAbove == all
                    && above == all
                    && same == all
                    && below == all
                    && (state & 1) == (context & 1)
                    && decoder.TryDecodeRun(state, 8)
                )
                {
                    rows.Coded[x >> 3] = (byte)all;
                    continue;
                }
            }

            uint adaptiveCoded = 0;
            uint adaptiveReference = 0;
            if (adaptive.Length > 0)
            {
                adaptiveCoded = ReachesIntoTheEight(adaptive[0]) ? 0 : Pixels(rows.CodedAdaptive, x + adaptive[0].X);
                adaptiveReference = Pixels(rows.ReferenceAdaptive, origin + x + adaptive[1].X);
            }

            uint typical = rows.Typical ? TypicalPixels(in rows, x) : 0;
            uint predicted = rows.Typical ? Pixels(rows.Same, x) : 0;
            codedAbove <<= T.CodedAboveShift;
            above <<= T.AboveShift;
            same <<= T.SameShift;
            uint value = 0;
            for (int k = 7; k > 7 - count; k--)
            {
                uint bit;
                if (((typical >> k) & 1) != 0)
                {
                    bit = (predicted >> k) & 1;
                }
                else
                {
                    uint full = context;
                    if (adaptive.Length > 0)
                    {
                        uint pixel = ReachesIntoTheEight(adaptive[0]) ? coded >> (-adaptive[0].X - 1) : adaptiveCoded >> k;
                        full =
                            (context & ~(CodedAdaptiveBit | ReferenceAdaptiveBit))
                            | ((pixel & 1) * CodedAdaptiveBit)
                            | (((adaptiveReference >> k) & 1) * ReferenceAdaptiveBit);
                    }

                    bit = (uint)decoder.Decode(ref Unsafe.Add(ref states, full));
                }

                coded = (coded << 1) | bit;
                value |= bit << k;
                context =
                    ((context & T.Kept) << 1)
                    | (bit << T.CodedShift)
                    | ((codedAbove >> k) & (1u << T.CodedAboveShift))
                    | ((above >> k) & (1u << T.AboveShift))
                    | ((same >> k) & (1u << T.SameShift))
                    | ((below >> k) & 1);
            }

            rows.Coded[x >> 3] = (byte)value;
        }

        shared = decoder;
    }

    // Whether an adaptive pixel can be one of the eight being decoded, which are not yet in their row.
    private static bool ReachesIntoTheEight(Jbig2At at) => at.Y == 0 && at.X > -8;

    // 6.3.5.6, step 3 d): those of the eight pixels from x on whose three by three pixels in the reference are all alike.
    private static uint TypicalPixels(in Rows rows, long x)
    {
        uint black = 0xFF;
        uint white = 0;
        for (int i = -1; i <= 1; i++)
        {
            uint above = Pixels(rows.Above, x + i);
            uint same = Pixels(rows.Same, x + i);
            uint below = Pixels(rows.Below, x + i);
            black &= above & same & below;
            white |= above | same | below;
        }

        return black | (~white & 0xFF);
    }

    private static uint Pixels(ReadOnlySpan<byte> row, long x) => Jbig2GenericDecoder.EightPixels(row, x);

    private const uint ReferenceAdaptiveBit = 1u << 8;
    private const uint CodedAdaptiveBit = 1u << 12;

    // The rows one row of the result is decoded from; one outside its bitmap is empty, which reads as white.
    private ref struct Rows
    {
        public Span<byte> Coded;
        public ReadOnlySpan<byte> CodedAbove;
        public ReadOnlySpan<byte> Above;
        public ReadOnlySpan<byte> Same;
        public ReadOnlySpan<byte> Below;
        public ReadOnlySpan<byte> CodedAdaptive;
        public ReadOnlySpan<byte> ReferenceAdaptive;
        public int OffsetX;
        public bool Typical;
    }

    // Figures 12 to 15. Kept are the context bits that stay when the template moves on by a pixel.
    private interface ITemplate
    {
        static abstract int ContextCount { get; }
        static abstract int TypicalContext { get; }
        static abstract uint Kept { get; }
        static abstract int CodedAboveShift { get; }
        static abstract int CodedShift { get; }
        static abstract int AboveShift { get; }
        static abstract uint AboveMask { get; }

        // How far right of a pixel the one lies that its successor's context takes from the reference's row above.
        static abstract int AboveAhead { get; }
        static abstract int SameShift { get; }
        static abstract uint BelowMask { get; }
    }

    private readonly struct Template0 : ITemplate
    {
        public static int ContextCount => 1 << 13;
        public static int TypicalContext => 0x0010;
        public static uint Kept => 0x0CDB;
        public static int CodedAboveShift => 10;
        public static int CodedShift => 9;
        public static int AboveShift => 6;
        public static uint AboveMask => 0x01C0;
        public static int AboveAhead => 2;
        public static int SameShift => 3;
        public static uint BelowMask => 0x0007;
    }

    private readonly struct Template1 : ITemplate
    {
        public static int ContextCount => 1 << 10;
        public static int TypicalContext => 0x0008;
        public static uint Kept => 0x018D;
        public static int CodedAboveShift => 7;
        public static int CodedShift => 6;
        public static int AboveShift => 5;
        public static uint AboveMask => 0x0020;
        public static int AboveAhead => 1;
        public static int SameShift => 2;
        public static uint BelowMask => 0x0003;
    }
}

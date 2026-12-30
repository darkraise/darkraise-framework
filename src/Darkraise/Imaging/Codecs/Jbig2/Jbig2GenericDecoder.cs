// Origin: https://pdfium.googlesource.com/pdfium/ (core/fxcodec/jbig2/jbig2_grd_proc.cpp)
// Version: 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.IO;
using Darkraise.IO.Compression;

namespace Darkraise.Imaging.Codecs.Jbig2;

// The generic region decoding procedure (6.2).
//
// The context of a pixel is, from bit 0 up: the pixels before it in its row, the first adaptive pixel, the row above's
// pixels, adaptive pixels 2 and 3 (template 0), the pixels of the row above that and adaptive pixel 4 (template 0). At
// their nominal places the adaptive pixels extend the rows' runs, which is the layout the fast decoder shifts along.
internal static class Jbig2GenericDecoder
{
    // How many times the units of its rows and pixels a bitmap costs, by the time it takes, whose contexts cannot just be
    // shifted along the rows: one with a moved adaptive pixel or skipped pixels, and every refinement.
    private const int SlowTimes = 4;

    // Pixels of one row, in bytes. Symbols or patterns side by side can make a row of hundreds of millions of pixels.
    private const int BytesBetweenChecks = 8192;

    // A line's runs past those its data can code: the ones that complete it, and those looked at ahead in the line above.
    private const int SpareRuns = 16;

    // An adaptive pixel's place. Jbig2At cannot hold the one a pattern dictionary has at its pattern's width (Table 27).
    internal readonly record struct Adaptive(int X, int Y);

    // Table 2. Skip holds a black pixel where a pixel is white without being coded.
    internal readonly record struct Region(
        int Width,
        int Height,
        int Template,
        Adaptive[] Adaptive,
        bool TypicalPrediction = false,
        Jbig2Bitmap? Skip = null
    );

    public static int ContextCount(int template) =>
        template switch
        {
            0 => Template0.ContextCount,
            1 => Template1.ContextCount,
            2 => Template2.ContextCount,
            _ => Template3.ContextCount,
        };

    // Where template 0's four adaptive pixels, or the only one of the others, stand by default (6.2.5.4).
    public static Adaptive[] Nominal(int template) =>
        template switch
        {
            0 => [new(3, -1), new(-3, -1), new(2, -2), new(-2, -2)],
            1 => [new(3, -1)],
            _ => [new(2, -1)],
        };

    public static Adaptive[] Convert(Jbig2At[] adaptive) => Array.ConvertAll(adaptive, at => new Adaptive(at.X, at.Y));

    public static Jbig2Bitmap Decode(ref Jbig2ArithmeticDecoder decoder, byte[] contexts, in Region region, Jbig2Work work) =>
        Decode(ref decoder, contexts, in region, White(region.Width, region.Height, work), work);

    // Fills a new bitmap of the region's size and gives it back.
    public static Jbig2Bitmap Decode(
        ref Jbig2ArithmeticDecoder decoder,
        byte[] contexts,
        in Region region,
        Jbig2Bitmap bitmap,
        Jbig2Work work
    ) =>
        region.Template switch
        {
            0 => Decode<Template0>(ref decoder, contexts, in region, bitmap, work),
            1 => Decode<Template1>(ref decoder, contexts, in region, bitmap, work),
            2 => Decode<Template2>(ref decoder, contexts, in region, bitmap, work),
            _ => Decode<Template3>(ref decoder, contexts, in region, bitmap, work),
        };

    // 6.2.6: fills a new bitmap from data coded as T.6 codes it, and gives it back.
    public static Jbig2Bitmap DecodeMmr(ReadOnlyMemory<byte> data, Jbig2Bitmap bitmap, Jbig2Work work) =>
        bitmap.Data.Length == 0 ? bitmap : DecodeMmr(NewMmrDecoder(data, bitmap.Width, work), bitmap, work);

    // The same from a decoder made for the bitmap's width, which stands at its first line.
    public static Jbig2Bitmap DecodeMmr(CcittFaxDecoder decoder, Jbig2Bitmap bitmap, Jbig2Work work)
    {
        for (int y = 0; y < bitmap.Height; y++)
        {
            work.Check(Jbig2Checkpoint.Row, y);
            if (decoder.ReadLine(bitmap.Row(y)) != CcittFaxLine.Whole)
            {
                throw new MalformedFileException($"Row {y} of a JBIG2 bitmap's MMR data is damaged: {decoder.Problem}.");
            }
        }

        return bitmap;
    }

    // Charges the runs the fax decoder holds, of two lines, before it is made. The width does not bound them alone: a
    // few bytes can declare millions of patterns side by side. But no run takes less than a bit. The width is at least 1.
    public static CcittFaxDecoder NewMmrDecoder(ReadOnlyMemory<byte> data, int width, Jbig2Work work)
    {
        if (width > Array.MaxLength / 4)
        {
            throw new ImageLimitExceededException($"A row of {width} pixels is too wide for JBIG2's MMR coding.");
        }

        int runs = (int)Math.Min((2L * width) + 64, (8L * data.Length) + SpareRuns);
        work.Charge(2L * sizeof(uint) * Jbig2Work.UnitsPerByte * runs);
        return new CcittFaxDecoder(data, new CcittFaxOptions(CcittFaxCoding.Group4), width, runs);
    }

    // Charges what a slow bitmap costs beside Jbig2Work.ChargeBitmap.
    public static void ChargeSlow(int width, int height, Jbig2Work work) =>
        work.Charge((SlowTimes - 1) * (Jbig2Work.BitmapCost(width, height) - Jbig2Work.BitmapUnits));

    public static Jbig2Bitmap White(int width, int height, Jbig2Work work)
    {
        work.ChargeBitmap(width, height);
        return new Jbig2Bitmap(width, height);
    }

    // Many symbols or patterns side by side are wider than the widest image the limits allow, and none of them is, so the
    // bitmap they are coded in is held only to the pixels and the work the limits allow.
    public static Jbig2Bitmap WhiteCollective(long width, int height, Jbig2Work work)
    {
        if (width > int.MaxValue || width * height > work.Limits.MaxPixels)
        {
            throw new ImageLimitExceededException(
                $"A JBIG2 dictionary codes {width} by {height} pixels as one bitmap; the limit is {work.Limits.MaxPixels} pixels."
            );
        }

        work.Charge(Jbig2Work.BitmapCost((int)width, height));
        return new Jbig2Bitmap((int)width, height);
    }

    private static Jbig2Bitmap Decode<T>(
        ref Jbig2ArithmeticDecoder decoder,
        byte[] contexts,
        in Region region,
        Jbig2Bitmap bitmap,
        Jbig2Work work
    )
        where T : struct, ITemplate
    {
        // The unchecked reads of DecodeRow rest on this.
        ArgumentOutOfRangeException.ThrowIfLessThan(contexts.Length, T.ContextCount, nameof(contexts));
        if (region.Width == 0 || region.Height == 0)
        {
            return bitmap;
        }

        bool nominal = region.Skip is null && region.Adaptive.AsSpan().SequenceEqual(T.Nominal);
        if (!nominal)
        {
            ChargeSlow(region.Width, region.Height, work);
        }

        byte[] white = AllocationHook.Allocate<byte>(bitmap.Stride);
        int typical = 0;
        for (int y = 0; y < region.Height; y++)
        {
            work.Check(Jbig2Checkpoint.Row, y);
            Span<byte> row = bitmap.Row(y);
            ReadOnlySpan<byte> above = y > 0 ? bitmap.Row(y - 1) : white;
            if (region.TypicalPrediction)
            {
                typical ^= decoder.Decode(ref contexts[T.TypicalContext]);
                if (typical != 0)
                {
                    above.CopyTo(row);
                    continue;
                }
            }

            ReadOnlySpan<byte> aboveThat = y > 1 ? bitmap.Row(y - 2) : white;
            if (nominal)
            {
                DecodeRow<T>(ref decoder, contexts, aboveThat, above, row, region.Width, y, work);
            }
            else
            {
                DecodeRow<T>(ref decoder, contexts, in region, bitmap, y, aboveThat, above, work);
            }
        }

        return bitmap;
    }

    // A row with the adaptive pixels at their nominal places. A context is made of T's masks alone, so it is always
    // below T.ContextCount, which contexts is at least as long as.
    private static void DecodeRow<T>(
        ref Jbig2ArithmeticDecoder shared,
        byte[] contexts,
        ReadOnlySpan<byte> aboveThat,
        ReadOnlySpan<byte> above,
        Span<byte> row,
        int width,
        int y,
        Jbig2Work work
    )
        where T : struct, ITemplate
    {
        // A copy the compiler can keep in registers.
        Jbig2ArithmeticDecoder decoder = shared;
        ref byte states = ref MemoryMarshal.GetArrayDataReference(contexts);
        uint allBlack = (T.Kept << 1) | 1 | T.Row2Bit | T.Row1Bit;
        uint next2 = T.Row2Bit * 0xFF;
        uint next1 = (T.Row1Bit << T.Row1Shift) * 0xFF;
        uint row2 = (uint)aboveThat[0] << T.Row2Shift;
        uint row1 = above[0];
        uint context = (row2 & T.Row2Mask) | ((row1 >> T.Row1Shift) & T.Row1Mask);
        int last = (width - 1) >> 3;
        for (int i = 0; i < last; i++)
        {
            if (i % BytesBetweenChecks == BytesBetweenChecks - 1)
            {
                work.Check(Jbig2Checkpoint.Row, y);
            }

            row2 = (row2 << 8) | ((uint)aboveThat[i + 1] << T.Row2Shift);
            row1 = (row1 << 8) | above[i + 1];

            // Eight pixels whose contexts are all white or all black, once the pixels themselves are.
            if (
                context == 0
                    ? (row2 & next2) == 0 && (row1 & next1) == 0
                    : context == allBlack && (row2 & next2) == next2 && (row1 & next1) == next1
            )
            {
                byte state = Unsafe.Add(ref states, context);
                if ((state & 1) == (context & 1) && decoder.TryDecodeRun(state, 8))
                {
                    row[i] = (byte)-(int)(context & 1);
                    continue;
                }
            }

            uint value = 0;
            for (int k = 7; k >= 0; k--)
            {
                uint bit = (uint)decoder.Decode(ref Unsafe.Add(ref states, context));
                value = (value << 1) | bit;
                context = ((context & T.Kept) << 1) | bit | ((row2 >> k) & T.Row2Bit) | ((row1 >> (k + T.Row1Shift)) & T.Row1Bit);
            }

            row[i] = (byte)value;
        }

        row2 <<= 8;
        row1 <<= 8;
        uint tail = 0;
        for (int k = 7; k > 7 - (width - (last * 8)); k--)
        {
            uint bit = (uint)decoder.Decode(ref Unsafe.Add(ref states, context));
            tail |= bit << k;
            context = ((context & T.Kept) << 1) | bit | ((row2 >> k) & T.Row2Bit) | ((row1 >> (k + T.Row1Shift)) & T.Row1Bit);
        }

        row[last] = (byte)tail;
        shared = decoder;
    }

    // A row with the adaptive pixels anywhere, or with skipped pixels.
    private static void DecodeRow<T>(
        ref Jbig2ArithmeticDecoder shared,
        byte[] contexts,
        in Region region,
        Jbig2Bitmap bitmap,
        int y,
        ReadOnlySpan<byte> aboveThat,
        ReadOnlySpan<byte> above,
        Jbig2Work work
    )
        where T : struct, ITemplate
    {
        Jbig2ArithmeticDecoder decoder = shared;
        ReadOnlySpan<Adaptive> adaptive = region.Adaptive;
        ReadOnlySpan<byte> skip = region.Skip is null ? [] : region.Skip.Row(y);
        ReadOnlySpan<uint> places = T.AdaptiveBits;
        uint moved = 0;
        foreach (uint place in places)
        {
            moved |= place;
        }

        Span<byte> row = bitmap.Row(y);
        Span<uint> windows = stackalloc uint[4];
        uint row2 = (uint)aboveThat[0] << T.Row2Shift;
        uint row1 = above[0];
        uint context = (row2 & T.Row2Mask) | ((row1 >> T.Row1Shift) & T.Row1Mask);
        uint coded = 0;
        for (int x = 0; x < bitmap.Width; x += 8)
        {
            int i = x >> 3;
            if (i % BytesBetweenChecks == BytesBetweenChecks - 1)
            {
                work.Check(Jbig2Checkpoint.Row, y);
            }

            row2 = (row2 << 8) | (i + 1 < row.Length ? (uint)aboveThat[i + 1] << T.Row2Shift : 0);
            row1 = (row1 << 8) | (i + 1 < row.Length ? above[i + 1] : 0u);

            // The eight pixels each adaptive pixel passes over. One that reaches into these eight is read from coded.
            for (int n = 0; n < places.Length; n++)
            {
                (int atX, int atY) = adaptive[n];
                windows[n] = y + atY < 0 || (atY == 0 && atX > -8) ? 0 : EightPixels(bitmap.Row(y + atY), (long)x + atX);
            }

            uint skipped = skip.IsEmpty ? 0u : skip[i];
            uint value = 0;
            int last = 7 - Math.Min(7, bitmap.Width - 1 - x);
            for (int k = 7; k >= last; k--)
            {
                uint bit = 0;
                if (((skipped >> k) & 1) == 0)
                {
                    uint full = context & ~moved;
                    for (int n = 0; n < places.Length; n++)
                    {
                        (int atX, int atY) = adaptive[n];
                        uint pixel = atY == 0 && atX > -8 ? coded >> (-atX - 1) : windows[n] >> k;
                        full |= (0 - (pixel & 1)) & places[n];
                    }

                    bit = (uint)decoder.Decode(ref contexts[full]);
                }

                coded = (coded << 1) | bit;
                value |= bit << k;
                context = ((context & T.Kept) << 1) | bit | ((row2 >> k) & T.Row2Bit) | ((row1 >> (k + T.Row1Shift)) & T.Row1Bit);
            }

            row[i] = (byte)value;
        }

        shared = decoder;
    }

    // The pixels of a row from x to x + 7, the first highest. A pixel outside the row is white.
    internal static uint EightPixels(ReadOnlySpan<byte> row, long x)
    {
        if (x <= -8 || x >= row.Length * 8L)
        {
            return 0;
        }

        int i = (int)(x >> 3);
        uint first = (uint)i < (uint)row.Length ? row[i] : 0u;
        uint second = (uint)(i + 1) < (uint)row.Length ? row[i + 1] : 0u;
        return (((first << 8) | second) >> (8 - (int)(x & 7))) & 0xFF;
    }

    // Figures 3 to 6 and 8 to 11. Kept are the context bits that stay when the template moves on by a pixel.
    private interface ITemplate
    {
        static abstract int ContextCount { get; }
        static abstract int TypicalContext { get; }
        static abstract uint Kept { get; }
        static abstract int Row1Shift { get; }
        static abstract uint Row1Mask { get; }
        static abstract uint Row1Bit { get; }
        static abstract int Row2Shift { get; }
        static abstract uint Row2Mask { get; }
        static abstract uint Row2Bit { get; }

        // The context bits of the adaptive pixels.
        static abstract ReadOnlySpan<uint> AdaptiveBits { get; }
        static abstract Adaptive[] Nominal { get; }
    }

    private readonly struct Template0 : ITemplate
    {
        public static int ContextCount => 1 << 16;
        public static int TypicalContext => 0x9B25;
        public static uint Kept => 0x7BF7;
        public static int Row1Shift => 0;
        public static uint Row1Mask => 0x07F0;
        public static uint Row1Bit => 0x0010;
        public static int Row2Shift => 6;
        public static uint Row2Mask => 0xF800;
        public static uint Row2Bit => 0x0800;
        public static ReadOnlySpan<uint> AdaptiveBits => [0x0010, 0x0400, 0x0800, 0x8000];
        public static Adaptive[] Nominal { get; } = Nominal(0);
    }

    private readonly struct Template1 : ITemplate
    {
        public static int ContextCount => 1 << 13;
        public static int TypicalContext => 0x0795;
        public static uint Kept => 0x0EFB;
        public static int Row1Shift => 1;
        public static uint Row1Mask => 0x01F8;
        public static uint Row1Bit => 0x0008;
        public static int Row2Shift => 4;
        public static uint Row2Mask => 0x1E00;
        public static uint Row2Bit => 0x0200;
        public static ReadOnlySpan<uint> AdaptiveBits => [0x0008];
        public static Adaptive[] Nominal { get; } = Nominal(1);
    }

    private readonly struct Template2 : ITemplate
    {
        public static int ContextCount => 1 << 10;
        public static int TypicalContext => 0x00E5;
        public static uint Kept => 0x01BD;
        public static int Row1Shift => 3;
        public static uint Row1Mask => 0x007C;
        public static uint Row1Bit => 0x0004;
        public static int Row2Shift => 1;
        public static uint Row2Mask => 0x0380;
        public static uint Row2Bit => 0x0080;
        public static ReadOnlySpan<uint> AdaptiveBits => [0x0004];
        public static Adaptive[] Nominal { get; } = Nominal(2);
    }

    // One row above only.
    private readonly struct Template3 : ITemplate
    {
        public static int ContextCount => 1 << 10;
        public static int TypicalContext => 0x0195;
        public static uint Kept => 0x01F7;
        public static int Row1Shift => 1;
        public static uint Row1Mask => 0x03F0;
        public static uint Row1Bit => 0x0010;
        public static int Row2Shift => 0;
        public static uint Row2Mask => 0;
        public static uint Row2Bit => 0;
        public static ReadOnlySpan<uint> AdaptiveBits => [0x0010];
        public static Adaptive[] Nominal { get; } = Nominal(3);
    }
}

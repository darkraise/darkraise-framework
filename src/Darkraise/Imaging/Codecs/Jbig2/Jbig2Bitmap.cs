// Origin: https://pdfium.googlesource.com/pdfium/ (core/fxcodec/jbig2/jbig2_image.cpp)
// Version: 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jbig2;

// T.88's combination operators, by the numbers region segments and page information give them. A value above Replace is
// malformed and refused where it is read.
internal enum Jbig2Operator : byte
{
    Or = 0,
    And = 1,
    Xor = 2,
    Xnor = 3,
    Replace = 4,
}

// A one-bit image: Stride = (Width + 7) / 8 bytes a row without a gap, the first pixel in the highest bit, 1 black. The
// bits past the width are always 0, so rows compare and hash as they are. Width or Height may be 0 for a symbol.
//
// The object owns Data. A bitmap handed on as a symbol, a pattern, a refinement's reference or a decoded page is never
// written again, and one symbol's bitmap may be shared by several dictionaries.
internal sealed class Jbig2Bitmap
{
    // Rows are read and written up to 64 pixels at a time, and a count of pixels goes up to that far past the width less one.
    public const int MaxWidth = int.MaxValue - 63;

    // Allocates a white bitmap. The caller has charged its size to Jbig2Work.
    public Jbig2Bitmap(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        if (width > MaxWidth)
        {
            throw new ImageLimitExceededException($"A JBIG2 bitmap is {width} pixels wide; none may pass {MaxWidth}.");
        }

        Width = width;
        Height = height;
        Stride = (int)((width + 7L) >> 3);
        if ((long)Stride * height > Array.MaxLength)
        {
            throw new ImageLimitExceededException($"A JBIG2 bitmap of {width} by {height} pixels does not fit in memory.");
        }

        Data = AllocationHook.Allocate<byte>((long)Stride * height);
    }

    public int Width { get; }

    public int Height { get; }

    public int Stride { get; }

    public byte[] Data { get; }

    public Span<byte> Row(int y) => Data.AsSpan(y * Stride, Stride);

    // Sets every pixel, leaving the bits past the width 0.
    public void Fill(bool black)
    {
        Data.AsSpan().Fill(black ? (byte)0xFF : (byte)0);
        if (black && (Width & 7) != 0)
        {
            byte mask = (byte)(0xFF00 >> (Width & 7));
            for (int y = 0; y < Height; y++)
            {
                Row(y)[^1] = mask;
            }
        }
    }

    // Combines source onto this bitmap with source's top left pixel at (x, y), clipped to this bitmap: any x and y,
    // negative or far outside included. source is another object. The rows drawn and the bytes covered are charged.
    public void Compose(Jbig2Bitmap source, int x, int y, Jbig2Operator op, Jbig2Work work)
    {
        if (TryClip(source, x, y, out int left, out _, out int width, out int height))
        {
            work.Charge(height * (Jbig2Work.DrawnRowUnits + ((left + width - 1L) >> 3) - (left >> 3) + 1));
            Compose(source, x, y, op);
        }
    }

    // The same without a charge, for a bitmap whose own charge covers it.
    public void Compose(Jbig2Bitmap source, int x, int y, Jbig2Operator op)
    {
        if (!TryClip(source, x, y, out int left, out int top, out int width, out int height))
        {
            return;
        }

        int sourceX = left - x;
        int sourceY = top - y;
        switch (op)
        {
            case Jbig2Operator.Or:
                Combine<OrRule>(source, sourceX, sourceY, left, top, width, height);
                break;
            case Jbig2Operator.And:
                Combine<AndRule>(source, sourceX, sourceY, left, top, width, height);
                break;
            case Jbig2Operator.Xor:
                Combine<XorRule>(source, sourceX, sourceY, left, top, width, height);
                break;
            case Jbig2Operator.Xnor:
                Combine<XnorRule>(source, sourceX, sourceY, left, top, width, height);
                break;
            case Jbig2Operator.Replace:
                Combine<ReplaceRule>(source, sourceX, sourceY, left, top, width, height);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(op));
        }
    }

    // A copy of the columns from x on, which lie within this bitmap. The caller has charged its size.
    public Jbig2Bitmap Columns(int x, int width)
    {
        var columns = new Jbig2Bitmap(width, Height);
        columns.Compose(this, -x, 0, Jbig2Operator.Replace);
        return columns;
    }

    private bool TryClip(Jbig2Bitmap source, int x, int y, out int left, out int top, out int width, out int height)
    {
        left = Math.Max(x, 0);
        top = Math.Max(y, 0);
        width = (int)Math.Clamp(Math.Min((long)x + source.Width, Width) - left, 0, int.MaxValue);
        height = (int)Math.Clamp(Math.Min((long)y + source.Height, Height) - top, 0, int.MaxValue);
        return width > 0 && height > 0;
    }

    // Up to 64 pixels at a time: the first word ends at a byte boundary of this bitmap, so the later ones begin at one.
    private void Combine<TRule>(Jbig2Bitmap source, int sourceX, int sourceY, int x, int y, int width, int height)
        where TRule : struct, IRule
    {
        ReadOnlySpan<byte> from = source.Data;
        Span<byte> to = Data;
        int lead = x & 7;
        int first = Math.Min(width, 64 - lead);
        ulong firstMask = (ulong.MaxValue << (64 - first)) >> lead;
        for (int row = 0; row < height; row++)
        {
            int read = ((sourceY + row) * source.Stride) + (sourceX >> 3);
            int write = ((y + row) * Stride) + (x >> 3);
            ulong pixels = Load(from, read, sourceX & 7);
            Store(to, write, TRule.Combine(pixels >> lead, Load(to, write, 0)), firstMask);
            for (int done = first; done < width; done += 64)
            {
                int bit = sourceX + done;
                pixels = Load(from, ((sourceY + row) * source.Stride) + (bit >> 3), bit & 7);
                int at = write + ((lead + done) >> 3);
                Store(to, at, TRule.Combine(pixels, Load(to, at, 0)), ulong.MaxValue << Math.Max(0, 64 - (width - done)));
            }
        }
    }

    // The 64 pixels from a bit of data[at] on, zeros past the array's end.
    private static ulong Load(ReadOnlySpan<byte> data, int at, int shift)
    {
        if (at <= data.Length - 9)
        {
            return (BinaryPrimitives.ReadUInt64BigEndian(data[at..]) << shift) | ((uint)data[at + 8] >> (8 - shift));
        }

        ulong pixels = 0;
        for (int i = 0; i < data.Length - at; i++)
        {
            pixels |= i < 8 ? (ulong)data[at + i] << (56 - (8 * i) + shift) : 0;
        }

        return pixels;
    }

    private static void Store(Span<byte> data, int at, ulong pixels, ulong mask)
    {
        if (at <= data.Length - 8)
        {
            Span<byte> word = data[at..];
            ulong old = BinaryPrimitives.ReadUInt64BigEndian(word);
            BinaryPrimitives.WriteUInt64BigEndian(word, old ^ ((old ^ pixels) & mask));
            return;
        }

        for (int i = at; i < data.Length; i++)
        {
            int shift = 56 - (8 * (i - at));
            data[i] ^= (byte)((data[i] ^ (byte)(pixels >> shift)) & (byte)(mask >> shift));
        }
    }

    private interface IRule
    {
        static abstract ulong Combine(ulong source, ulong target);
    }

    private readonly struct OrRule : IRule
    {
        public static ulong Combine(ulong source, ulong target) => source | target;
    }

    private readonly struct AndRule : IRule
    {
        public static ulong Combine(ulong source, ulong target) => source & target;
    }

    private readonly struct XorRule : IRule
    {
        public static ulong Combine(ulong source, ulong target) => source ^ target;
    }

    private readonly struct XnorRule : IRule
    {
        public static ulong Combine(ulong source, ulong target) => ~(source ^ target);
    }

    private readonly struct ReplaceRule : IRule
    {
        public static ulong Combine(ulong source, ulong target) => source;
    }
}

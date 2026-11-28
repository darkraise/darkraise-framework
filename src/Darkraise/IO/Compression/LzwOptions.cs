using Darkraise.IO.Bits;

namespace Darkraise.IO.Compression;

// The LZW flavours differ in bit order, in when codes widen (early change 1 widens one code sooner) and in the
// minimum code size; every flavour's maximum code size is 12.
internal readonly record struct LzwOptions(BitOrder BitOrder, int EarlyChange, int MinimumCodeSize)
{
    public static LzwOptions Tiff => new(BitOrder.Msb, 1, 8);

    public static LzwOptions TiffLegacy => new(BitOrder.Lsb, 0, 8);

    public static LzwOptions Gif(int minimumCodeSize) => new(BitOrder.Lsb, 0, minimumCodeSize);

    public static LzwOptions Pdf(int earlyChange)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(earlyChange);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(earlyChange, 1);
        return new(BitOrder.Msb, earlyChange, 8);
    }
}

internal enum LzwStatus
{
    End,
    OutputFull,
    InputExhausted,
    Corrupt,
}

internal readonly record struct LzwResult(int Written, LzwStatus Status);

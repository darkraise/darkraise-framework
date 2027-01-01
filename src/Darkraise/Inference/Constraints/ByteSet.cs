namespace Darkraise.Inference.Constraints;

/// <summary>Any number of the 256 bytes.</summary>
internal readonly record struct ByteSet(UInt128 Low, UInt128 High)
{
    internal static ByteSet Between(byte first, byte last)
    {
        ByteSet set = default;
        for (int value = first; value <= last; value++)
            set = set.With((byte)value);
        return set;
    }

    internal ByteSet With(byte value) =>
        value < 128
            ? this with
            {
                Low = Low | (UInt128.One << value),
            }
            : this with
            {
                High = High | (UInt128.One << (value - 128)),
            };

    internal ByteSet Without(byte value) =>
        value < 128
            ? this with
            {
                Low = Low & ~(UInt128.One << value),
            }
            : this with
            {
                High = High & ~(UInt128.One << (value - 128)),
            };

    internal bool Contains(byte value) => (((value < 128 ? Low : High) >> (value & 127)) & UInt128.One) != UInt128.Zero;
}

namespace Darkraise.Imaging.Pixels;

internal static class SampleDepth
{
    public static ushort Expand8To16(byte v) => (ushort)(v * 257);

    public static byte Reduce16To8(ushort v) => (byte)((v * 255 + 32767) / 65535);

    public static byte ScaleToByte(int value, int bits) =>
        bits switch
        {
            1 => (byte)(value * 255),
            2 => (byte)(value * 85),
            4 => (byte)(value * 17),
            8 => (byte)value,
            _ => throw new ArgumentOutOfRangeException(nameof(bits), bits, "Only 1, 2, 4 and 8 bits scale to a byte."),
        };
}

using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jbig2;

namespace Darkraise.Tests.Imaging.Codecs.Jbig2.Procedures;

// Data written by hand from T.88's code tables.
internal static class Jbig2CodedBits
{
    // Digits first bit highest, spaces ignored, the last byte padded with zeros.
    public static byte[] Bytes(string bits)
    {
        bits = bits.Replace(" ", "", StringComparison.Ordinal);
        var bytes = new byte[(bits.Length + 7) / 8];
        for (int i = 0; i < bits.Length; i++)
        {
            bytes[i >> 3] |= (byte)(bits[i] == '1' ? 0x80 >> (i & 7) : 0);
        }

        return bytes;
    }

    public static string Binary(uint value, int digits) => Convert.ToString(value, 2).PadLeft(digits, '0');

    public static Jbig2Work Work(long units = 1 << 20) =>
        new(new DecodeLimits { MaxDecompressedBytes = units }, TestContext.Current.CancellationToken);
}

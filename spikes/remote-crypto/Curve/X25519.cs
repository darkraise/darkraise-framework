using System.Security.Cryptography;

namespace RemoteCryptoSpike.Curve;

/// <summary>
/// X25519 of RFC 7748, written once per field candidate so each is measured and read as its own code.
/// </summary>
internal static class X25519
{
    public const int Size = 32;

    private static ReadOnlySpan<byte> BasePoint =>
        [9, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    /// <summary>The public key of a scalar: the ladder on the base point 9.</summary>
    public static void PublicKey(ReadOnlySpan<byte> scalar, Span<byte> output) => ScalarMult51(scalar, BasePoint, output);

    public static void PublicKey26(ReadOnlySpan<byte> scalar, Span<byte> output) => ScalarMult26(scalar, BasePoint, output);

    public static void ScalarMult51(ReadOnlySpan<byte> scalar, ReadOnlySpan<byte> u, Span<byte> output)
    {
        Span<byte> k = stackalloc byte[Size];
        Clamp(scalar, k);

        Field51 x1 = Field51.FromBytes(u);
        Field51 x2 = Field51.One;
        Field51 z2 = Field51.Zero;
        Field51 x3 = x1;
        Field51 z3 = Field51.One;
        ulong swap = 0;

        for (int t = 254; t >= 0; t--)
        {
            ulong bit = (ulong)(k[t >> 3] >> (t & 7)) & 1;
            swap ^= bit;
            Field51.CSwap(ref x2, ref x3, swap);
            Field51.CSwap(ref z2, ref z3, swap);
            swap = bit;
            LadderStep51(in x1, ref x2, ref z2, ref x3, ref z3);
        }

        Field51.CSwap(ref x2, ref x3, swap);
        Field51.CSwap(ref z2, ref z3, swap);

        Field51 result = Field51.Mul(x2, Field51.Invert(z2));
        Field51.ToBytes(result, output);
        CryptographicOperations.ZeroMemory(k);
    }

    public static void ScalarMult26(ReadOnlySpan<byte> scalar, ReadOnlySpan<byte> u, Span<byte> output)
    {
        Span<byte> k = stackalloc byte[Size];
        Clamp(scalar, k);

        Field26 x1 = Field26.FromBytes(u);
        Field26 x2 = Field26.One;
        Field26 z2 = Field26.Zero;
        Field26 x3 = x1;
        Field26 z3 = Field26.One;
        ulong swap = 0;

        for (int t = 254; t >= 0; t--)
        {
            ulong bit = (ulong)(k[t >> 3] >> (t & 7)) & 1;
            swap ^= bit;
            Field26.CSwap(ref x2, ref x3, swap);
            Field26.CSwap(ref z2, ref z3, swap);
            swap = bit;
            LadderStep26(in x1, ref x2, ref z2, ref x3, ref z3);
        }

        Field26.CSwap(ref x2, ref x3, swap);
        Field26.CSwap(ref z2, ref z3, swap);

        Field26 result = Field26.Mul(x2, Field26.Invert(z2));
        Field26.ToBytes(result, output);
        CryptographicOperations.ZeroMemory(k);
    }

    // One step of the Montgomery ladder of RFC 7748 section 5: (x2, z2) doubles and (x3, z3) is their sum.
    private static void LadderStep51(in Field51 x1, ref Field51 x2, ref Field51 z2, ref Field51 x3, ref Field51 z3)
    {
        Field51 a = Field51.Add(x2, z2);
        Field51 aa = Field51.Square(a);
        Field51 b = Field51.Sub(x2, z2);
        Field51 bb = Field51.Square(b);
        Field51 e = Field51.Sub(aa, bb);
        Field51 c = Field51.Add(x3, z3);
        Field51 d = Field51.Sub(x3, z3);
        Field51 da = Field51.Mul(d, a);
        Field51 cb = Field51.Mul(c, b);

        x3 = Field51.Square(Field51.Add(da, cb));
        z3 = Field51.Mul(x1, Field51.Square(Field51.Sub(da, cb)));
        x2 = Field51.Mul(aa, bb);
        z2 = Field51.Mul(e, Field51.Add(aa, Field51.Mul121665(e)));
    }

    private static void LadderStep26(in Field26 x1, ref Field26 x2, ref Field26 z2, ref Field26 x3, ref Field26 z3)
    {
        Field26 a = Field26.Add(x2, z2);
        Field26 aa = Field26.Square(a);
        Field26 b = Field26.Sub(x2, z2);
        Field26 bb = Field26.Square(b);
        Field26 e = Field26.Sub(aa, bb);
        Field26 c = Field26.Add(x3, z3);
        Field26 d = Field26.Sub(x3, z3);
        Field26 da = Field26.Mul(d, a);
        Field26 cb = Field26.Mul(c, b);

        x3 = Field26.Square(Field26.Add(da, cb));
        z3 = Field26.Mul(x1, Field26.Square(Field26.Sub(da, cb)));
        x2 = Field26.Mul(aa, bb);
        z2 = Field26.Mul(e, Field26.Add(aa, Field26.Mul121665(e)));
    }

    private static void Clamp(ReadOnlySpan<byte> scalar, Span<byte> k)
    {
        scalar[..Size].CopyTo(k);
        k[0] &= 248;
        k[31] &= 127;
        k[31] |= 64;
    }
}

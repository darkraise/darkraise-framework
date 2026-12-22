using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Darkraise.Remote.Cryptography;

// X25519, the key agreement of RFC 7748 section 5 that SSH's curve25519-sha256 and mlkem768x25519-sha256 use. A private key is
// 32 random bytes, kept as they are: each use clamps a copy. The time depends on no key.
internal static class X25519
{
    public const int KeySize = 32;

    // The u coordinate 9.
    private static ReadOnlySpan<byte> BasePoint =>
        [9, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    public static void GeneratePrivateKey(Span<byte> privateKey)
    {
        CheckLength(privateKey, nameof(privateKey));
        RandomNumberGenerator.Fill(privateKey);
    }

    public static void PublicKey(ReadOnlySpan<byte> privateKey, Span<byte> publicKey)
    {
        CheckLength(privateKey, nameof(privateKey));
        CheckLength(publicKey, nameof(publicKey));
        Multiply(privateKey, BasePoint, publicKey);
    }

    // Writes the secret both sides of an exchange reach. Returns false, with sharedSecret all zero, when the peer sent a point
    // of small order: the result is then zero for every private key, and no secret. Any other 32 bytes are a point, read
    // without the top bit and modulo p, as RFC 7748 says.
    public static bool TryAgree(ReadOnlySpan<byte> privateKey, ReadOnlySpan<byte> peerPublicKey, Span<byte> sharedSecret)
    {
        CheckLength(privateKey, nameof(privateKey));
        CheckLength(peerPublicKey, nameof(peerPublicKey));
        CheckLength(sharedSecret, nameof(sharedSecret));
        return Multiply(privateKey, peerPublicKey, sharedSecret) == 0;
    }

    // Writes scalar * point and returns 1 when that is zero. Every step does the same work, and a bit of the scalar decides
    // nothing but the mask of a swap.
    private static uint Multiply(ReadOnlySpan<byte> scalar, ReadOnlySpan<byte> point, Span<byte> product)
    {
        Span<byte> k = stackalloc byte[KeySize];
        scalar.CopyTo(k);
        k[0] &= 248;
        k[31] &= 127;
        k[31] |= 64;

        Field25519.FromBytes(point, out Field25519 x1);
        var ladder = new Ladder
        {
            X2 = Field25519.One,
            X3 = x1,
            Z3 = Field25519.One,
        };
        uint swap = 0;
        for (int t = 254; t >= 0; t--)
        {
            uint bit = (uint)(k[t >> 3] >> (t & 7)) & 1;
            ladder.Swap(swap ^ bit);
            swap = bit;
            ladder.Step(x1);
        }

        ladder.Swap(swap);

        // x = X / Z, and zero when Z is zero.
        Field25519.Invert(ladder.Z2, out ladder.Z2);
        Field25519.Mul(ladder.X2, ladder.Z2, out ladder.X2);
        Field25519.ToBytes(ladder.X2, product);
        uint isZero = Field25519.IsZero(ladder.X2);
        CryptographicOperations.ZeroMemory(k);
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(new Span<Ladder>(ref ladder)));
        return isZero;
    }

    private static void CheckLength(ReadOnlySpan<byte> span, string name)
    {
        if (span.Length != KeySize)
        {
            throw new ArgumentException("An X25519 key or secret has 32 bytes.", name);
        }
    }

    // Two multiples of the point whose difference is the point itself, each as x = X / Z. The values within a step are named as
    // in RFC 7748 section 5 and are fields too, so that clearing the ladder clears them.
    internal struct Ladder
    {
        public Field25519 X2;
        public Field25519 Z2;
        public Field25519 X3;
        public Field25519 Z3;
        private Field25519 _a;
        private Field25519 _aa;
        private Field25519 _b;
        private Field25519 _bb;
        private Field25519 _e;
        private Field25519 _c;
        private Field25519 _d;
        private Field25519 _da;
        private Field25519 _cb;

        public void Swap(uint swap)
        {
            Field25519.CSwap(ref X2, ref X3, swap);
            Field25519.CSwap(ref Z2, ref Z3, swap);
        }

        // Doubles the first multiple and puts the sum of both in place of the second.
        public void Step(in Field25519 x1)
        {
            Field25519.Add(X2, Z2, out _a);
            Field25519.Square(_a, out _aa);
            Field25519.Sub(X2, Z2, out _b);
            Field25519.Square(_b, out _bb);
            Field25519.Sub(_aa, _bb, out _e);
            Field25519.Add(X3, Z3, out _c);
            Field25519.Sub(X3, Z3, out _d);
            Field25519.Mul(_d, _a, out _da);
            Field25519.Mul(_c, _b, out _cb);

            Field25519.Add(_da, _cb, out X3);
            Field25519.Square(X3, out X3);
            Field25519.Sub(_da, _cb, out Z3);
            Field25519.Square(Z3, out Z3);
            Field25519.Mul(x1, Z3, out Z3);
            Field25519.Mul(_aa, _bb, out X2);
            Field25519.Mul121665(_e, out Z2);
            Field25519.Add(_aa, Z2, out Z2);
            Field25519.Mul(_e, Z2, out Z2);
        }
    }
}

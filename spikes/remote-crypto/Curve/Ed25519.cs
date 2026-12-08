using System.Buffers.Binary;
using System.Security.Cryptography;

namespace RemoteCryptoSpike.Curve;

/// <summary>
/// Ed25519 of RFC 8032 over <see cref="Field51"/>, in extended coordinates. Signing reads a fixed-base table by
/// scanning every entry with a mask and reduces scalars without a branch on their value; verifying works on public
/// values and uses a plain double-and-add.
/// </summary>
internal static class Ed25519
{
    public const int SeedSize = 32;
    public const int PublicKeySize = 32;
    public const int SignatureSize = 64;

    private const int Windows = 64;
    private const int WindowEntries = 16;

    // L = 2^252 + 27742317777372353535851937790883648493, the order of the base point, and floor(2^512 / L).
    private static readonly ulong[] Order = [0x5812631A5CF5D3EDUL, 0x14DEF9DEA2F79CD6UL, 0UL, 0x1000000000000000UL];

    private static readonly ulong[] OrderReciprocal =
    [
        0xED9CE5A30A2C131BUL,
        0x2106215D086329A7UL,
        0xFFFFFFFFFFFFFFEBUL,
        0xFFFFFFFFFFFFFFFFUL,
        0x000000000000000FUL,
    ];

    private static readonly Field51 D = Field51.Mul(
        Field51.Neg(Field51.FromUInt32(121665)),
        Field51.Invert(Field51.FromUInt32(121666))
    );

    private static readonly Field51 D2 = Field51.Mul(D, Field51.FromUInt32(2));

    // 2^((p - 1) / 4), a square root of -1.
    private static readonly Field51 SqrtMinusOne = Field51.Mul(
        Field51.Square(Field51.PowP58(Field51.FromUInt32(2))),
        Field51.FromUInt32(2)
    );

    private static readonly Point BasePoint = DecompressBasePoint();

    // Entry [16 * i + j] is j * 16^i * B, so a scalar's i-th nibble selects one addend and no doubling is needed.
    private static readonly Point[] BaseTable = BuildBaseTable();

    private struct Point
    {
        public Field51 X,
            Y,
            Z,
            T;

        public static Point Identity => new() { Y = Field51.One, Z = Field51.One };
    }

    public static void PublicKey(ReadOnlySpan<byte> seed, Span<byte> publicKey)
    {
        Span<byte> hash = stackalloc byte[64];
        Span<ulong> a = stackalloc ulong[4];
        ExpandSeed(seed, hash, a);
        Encode(ScalarMultBase(a), publicKey);
        CryptographicOperations.ZeroMemory(hash);
        a.Clear();
    }

    public static void Sign(
        ReadOnlySpan<byte> seed,
        ReadOnlySpan<byte> publicKey,
        ReadOnlySpan<byte> message,
        Span<byte> signature
    )
    {
        Span<byte> hash = stackalloc byte[64];
        Span<ulong> a = stackalloc ulong[4];
        ExpandSeed(seed, hash, a);

        Span<byte> digest = stackalloc byte[64];
        Span<ulong> r = stackalloc ulong[4];
        using (var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA512))
        {
            hasher.AppendData(hash[32..]);
            hasher.AppendData(message);
            hasher.GetHashAndReset(digest);
            Reduce(digest, r);

            Encode(ScalarMultBase(r), signature[..32]);

            hasher.AppendData(signature[..32]);
            hasher.AppendData(publicKey);
            hasher.AppendData(message);
            hasher.GetHashAndReset(digest);
        }

        Span<ulong> k = stackalloc ulong[4];
        Reduce(digest, k);

        Span<ulong> s = stackalloc ulong[4];
        MulAdd(k, a, r, s);
        for (int i = 0; i < 4; i++)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(signature[(32 + 8 * i)..], s[i]);
        }

        CryptographicOperations.ZeroMemory(hash);
        a.Clear();
        r.Clear();
    }

    public static bool Verify(ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature)
    {
        if (publicKey.Length != PublicKeySize || signature.Length != SignatureSize)
        {
            return false;
        }

        Span<ulong> s = stackalloc ulong[4];
        for (int i = 0; i < 4; i++)
        {
            s[i] = BinaryPrimitives.ReadUInt64LittleEndian(signature[(32 + 8 * i)..]);
        }

        if (!IsBelowOrder(s) || !TryDecompress(publicKey, out Point a))
        {
            return false;
        }

        Span<byte> digest = stackalloc byte[64];
        using (var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA512))
        {
            hasher.AppendData(signature[..32]);
            hasher.AppendData(publicKey);
            hasher.AppendData(message);
            hasher.GetHashAndReset(digest);
        }

        Span<ulong> k = stackalloc ulong[4];
        Reduce(digest, k);

        // R' = S * B - k * A, and the signature holds when R' encodes to the signature's R.
        Point negA = a;
        negA.X = Field51.Neg(a.X);
        negA.T = Field51.Neg(a.T);

        Point q = Point.Identity;
        for (int bit = 252; bit >= 0; bit--)
        {
            q = Double(q);
            if (((s[bit >> 6] >> (bit & 63)) & 1) != 0)
            {
                q = Add(q, BasePoint);
            }

            if (((k[bit >> 6] >> (bit & 63)) & 1) != 0)
            {
                q = Add(q, negA);
            }
        }

        Span<byte> encoded = stackalloc byte[32];
        Encode(q, encoded);
        return encoded.SequenceEqual(signature[..32]);
    }

    private static void ExpandSeed(ReadOnlySpan<byte> seed, Span<byte> hash, Span<ulong> a)
    {
        SHA512.HashData(seed[..SeedSize], hash);
        hash[0] &= 248;
        hash[31] &= 127;
        hash[31] |= 64;
        for (int i = 0; i < 4; i++)
        {
            a[i] = BinaryPrimitives.ReadUInt64LittleEndian(hash[(8 * i)..]);
        }
    }

    // scalar * B: one table entry per nibble, chosen by a scan of all sixteen with a mask.
    private static Point ScalarMultBase(ReadOnlySpan<ulong> scalar)
    {
        Point q = Point.Identity;
        for (int window = 0; window < Windows; window++)
        {
            ulong nibble = (scalar[window >> 4] >> ((window & 15) * 4)) & 15;
            Point selected = Point.Identity;
            for (int entry = 0; entry < WindowEntries; entry++)
            {
                ulong difference = nibble ^ (ulong)entry;
                ulong equal = (difference - 1) >> 63;
                ref readonly Point candidate = ref BaseTable[window * WindowEntries + entry];
                Field51.CMove(ref selected.X, candidate.X, equal);
                Field51.CMove(ref selected.Y, candidate.Y, equal);
                Field51.CMove(ref selected.Z, candidate.Z, equal);
                Field51.CMove(ref selected.T, candidate.T, equal);
            }

            q = Add(q, selected);
        }

        return q;
    }

    // The unified addition of Hisil, Wong, Carter and Dawson for a = -1; it also adds the identity and doubles.
    private static Point Add(in Point p, in Point q)
    {
        Field51 a = Field51.Mul(Field51.Sub(p.Y, p.X), Field51.Sub(q.Y, q.X));
        Field51 b = Field51.Mul(Field51.Add(p.Y, p.X), Field51.Add(q.Y, q.X));
        Field51 c = Field51.Mul(Field51.Mul(p.T, D2), q.T);
        Field51 zz = Field51.Mul(p.Z, q.Z);
        Field51 d = Field51.Add(zz, zz);
        Field51 e = Field51.Sub(b, a);
        Field51 f = Field51.Sub(d, c);
        Field51 g = Field51.Add(d, c);
        Field51 h = Field51.Add(b, a);

        Point r;
        r.X = Field51.Mul(e, f);
        r.Y = Field51.Mul(g, h);
        r.Z = Field51.Mul(f, g);
        r.T = Field51.Mul(e, h);
        return r;
    }

    private static Point Double(in Point p)
    {
        Field51 a = Field51.Square(p.X);
        Field51 b = Field51.Square(p.Y);
        Field51 zz = Field51.Square(p.Z);
        Field51 c = Field51.Add(zz, zz);
        Field51 h = Field51.Add(a, b);
        Field51 e = Field51.Sub(h, Field51.Square(Field51.Add(p.X, p.Y)));
        Field51 g = Field51.Sub(a, b);
        Field51 f = Field51.Add(c, g);

        Point r;
        r.X = Field51.Mul(e, f);
        r.Y = Field51.Mul(g, h);
        r.Z = Field51.Mul(f, g);
        r.T = Field51.Mul(e, h);
        return r;
    }

    private static void Encode(in Point p, Span<byte> output)
    {
        Field51 inverse = Field51.Invert(p.Z);
        Span<byte> x = stackalloc byte[32];
        Field51.ToBytes(Field51.Mul(p.X, inverse), x);
        Field51.ToBytes(Field51.Mul(p.Y, inverse), output);
        output[31] |= (byte)((x[0] & 1) << 7);
    }

    private static bool TryDecompress(ReadOnlySpan<byte> bytes, out Point point)
    {
        point = default;
        Field51 y = Field51.FromBytes(bytes);
        int sign = bytes[31] >> 7;

        // x^2 = (y^2 - 1) / (d * y^2 + 1), with the root taken as u * v^3 * (u * v^7)^((p - 5) / 8).
        Field51 yy = Field51.Square(y);
        Field51 u = Field51.Sub(yy, Field51.One);
        Field51 v = Field51.Add(Field51.Mul(D, yy), Field51.One);
        Field51 v3 = Field51.Mul(Field51.Square(v), v);
        Field51 v7 = Field51.Mul(Field51.Square(v3), v);
        Field51 x = Field51.Mul(Field51.Mul(u, v3), Field51.PowP58(Field51.Mul(u, v7)));

        // u is an uncarried difference, so -u is not formed: v * x^2 = -u is tested as v * x^2 + u = 0.
        Field51 check = Field51.Mul(v, Field51.Square(x));
        if (!AreEqual(check, u))
        {
            if (!AreEqual(Field51.Add(check, u), Field51.Zero))
            {
                return false;
            }

            x = Field51.Mul(x, SqrtMinusOne);
        }

        Span<byte> encoded = stackalloc byte[32];
        Field51.ToBytes(x, encoded);
        if (IsZero(encoded) && sign == 1)
        {
            return false;
        }

        if ((encoded[0] & 1) != sign)
        {
            x = Field51.Mul(Field51.Neg(x), Field51.One);
        }

        point.X = x;
        point.Y = y;
        point.Z = Field51.One;
        point.T = Field51.Mul(x, y);
        return true;
    }

    private static bool AreEqual(in Field51 a, in Field51 b)
    {
        Span<byte> left = stackalloc byte[32];
        Span<byte> right = stackalloc byte[32];
        Field51.ToBytes(a, left);
        Field51.ToBytes(b, right);
        return left.SequenceEqual(right);
    }

    private static bool IsZero(ReadOnlySpan<byte> bytes) => bytes.IndexOfAnyExcept((byte)0) < 0;

    private static Point DecompressBasePoint()
    {
        Span<byte> encoded = stackalloc byte[32];
        encoded.Fill(0x66);
        encoded[0] = 0x58;
        if (!TryDecompress(encoded, out Point basePoint))
        {
            throw new InvalidOperationException("The Ed25519 base point did not decompress.");
        }

        return basePoint;
    }

    private static Point[] BuildBaseTable()
    {
        var table = new Point[Windows * WindowEntries];
        Point unit = BasePoint;
        for (int window = 0; window < Windows; window++)
        {
            table[window * WindowEntries] = Point.Identity;
            for (int entry = 1; entry < WindowEntries; entry++)
            {
                table[window * WindowEntries + entry] = Add(table[window * WindowEntries + entry - 1], unit);
            }

            unit = Double(Double(Double(Double(unit))));
        }

        return table;
    }

    private static bool IsBelowOrder(ReadOnlySpan<ulong> s)
    {
        for (int i = 3; i >= 0; i--)
        {
            if (s[i] != Order[i])
            {
                return s[i] < Order[i];
            }
        }

        return false;
    }

    // result = (k * a + r) mod L
    private static void MulAdd(ReadOnlySpan<ulong> k, ReadOnlySpan<ulong> a, ReadOnlySpan<ulong> r, Span<ulong> result)
    {
        Span<ulong> wide = stackalloc ulong[8];
        r.CopyTo(wide);
        for (int i = 0; i < 4; i++)
        {
            ulong carry = 0;
            for (int j = 0; j < 4; j++)
            {
                UInt128 t = (UInt128)k[i] * a[j] + wide[i + j] + carry;
                wide[i + j] = (ulong)t;
                carry = (ulong)(t >> 64);
            }

            wide[i + 4] = carry;
        }

        Reduce(wide, result);
        wide.Clear();
    }

    private static void Reduce(ReadOnlySpan<byte> bytes, Span<ulong> result)
    {
        Span<ulong> wide = stackalloc ulong[8];
        for (int i = 0; i < 8; i++)
        {
            wide[i] = BinaryPrimitives.ReadUInt64LittleEndian(bytes[(8 * i)..]);
        }

        Reduce(wide, result);
        wide.Clear();
    }

    // Barrett reduction of a 512-bit value modulo L with 64-bit limbs (Handbook of Applied Cryptography 14.42).
    // Every loop bound is fixed and the two final subtractions are selected by a mask.
    private static void Reduce(ReadOnlySpan<ulong> x, Span<ulong> result)
    {
        // q2 = floor(x / 2^192) * floor(2^512 / L), of which only the limbs from 2^320 up are used.
        Span<ulong> q2 = stackalloc ulong[10];
        q2.Clear();
        for (int i = 0; i < 5; i++)
        {
            ulong carry = 0;
            for (int j = 0; j < 5; j++)
            {
                UInt128 t = (UInt128)x[3 + i] * OrderReciprocal[j] + q2[i + j] + carry;
                q2[i + j] = (ulong)t;
                carry = (ulong)(t >> 64);
            }

            q2[i + 5] = carry;
        }

        // r2 = (q3 * L) mod 2^320, with q3 = q2 / 2^320.
        Span<ulong> r2 = stackalloc ulong[5];
        r2.Clear();
        for (int i = 0; i < 5; i++)
        {
            ulong carry = 0;
            for (int j = 0; j < 4 && i + j < 5; j++)
            {
                UInt128 t = (UInt128)q2[5 + i] * Order[j] + r2[i + j] + carry;
                r2[i + j] = (ulong)t;
                carry = (ulong)(t >> 64);
            }

            if (i == 0)
            {
                r2[4] = carry;
            }
        }

        // r = (x mod 2^320) - r2 mod 2^320, which is below 3 * L.
        Span<ulong> r = stackalloc ulong[5];
        ulong borrow = 0;
        for (int i = 0; i < 5; i++)
        {
            UInt128 t = (UInt128)x[i] - r2[i] - borrow;
            r[i] = (ulong)t;
            borrow = (ulong)(t >> 64) & 1;
        }

        SubtractOrderIfNotBelow(r);
        SubtractOrderIfNotBelow(r);
        r[..4].CopyTo(result);

        q2.Clear();
        r2.Clear();
        r.Clear();
    }

    private static void SubtractOrderIfNotBelow(Span<ulong> r)
    {
        Span<ulong> difference = stackalloc ulong[5];
        ulong borrow = 0;
        for (int i = 0; i < 5; i++)
        {
            ulong subtrahend = i < 4 ? Order[i] : 0;
            UInt128 t = (UInt128)r[i] - subtrahend - borrow;
            difference[i] = (ulong)t;
            borrow = (ulong)(t >> 64) & 1;
        }

        // No borrow means r was at least L, and the difference replaces it.
        ulong keep = 0UL - borrow;
        for (int i = 0; i < 5; i++)
        {
            r[i] = (r[i] & keep) | (difference[i] & ~keep);
        }
    }
}

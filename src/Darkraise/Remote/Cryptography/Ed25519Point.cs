using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Darkraise.Remote.Cryptography;

// A point of Ed25519's curve, -x^2 + y^2 = 1 + d x^2 y^2, kept as the four factors that the formulas of RFC 8032 section 5.1.4
// end with: x = E / G and y = H / F. The extended coordinates are their products, X = EF, Y = GH, Z = FG and T = EH. An
// operation multiplies out those it reads, so a doubling does not pay for T.
//
// The formulas hold for every pair of points, equal, opposite or the identity, and so need no branch. The limbs of E, F, G
// and H reach 4, 5, 3 and 2 times a carried element's.
internal struct Ed25519Point
{
    public const int EncodedSize = 32;

    // P, 3P and so on to 15P: what the digits of Ed25519Scalar.ToNonAdjacentForm name.
    private const int OddMultipleCount = 8;

    public Field25519 E;
    public Field25519 F;
    public Field25519 G;
    public Field25519 H;

    // The coordinates and what a formula makes of them. They are fields so that Clear reaches them.
    private Field25519 _x;
    private Field25519 _y;
    private Field25519 _z;
    private Field25519 _t;

    public static Ed25519Point Identity =>
        new()
        {
            F = Field25519.One,
            G = Field25519.One,
            H = Field25519.One,
        };

    // Reads an encoding by RFC 8032 section 5.1.3. False when y is not below p, when no point of the curve has it, and when x
    // is zero with the sign bit set, so a point has one encoding. The time depends on the bytes: for public values only.
    public static bool TryDecode(ReadOnlySpan<byte> bytes, out Ed25519Point point)
    {
        point = Identity;
        Field25519.FromBytes(bytes, out Field25519 y);
        uint sign = (uint)bytes[31] >> 7;
        Span<byte> canonical = stackalloc byte[EncodedSize];
        Field25519.ToBytes(y, canonical);
        canonical[31] |= (byte)(sign << 7);
        if (!canonical.SequenceEqual(bytes))
        {
            return false;
        }

        // x^2 = u / v with u = y^2 - 1 and v = d y^2 + 1, and the candidate for x is u v^3 (u v^7)^((p - 5) / 8).
        Field25519.Square(y, out Field25519 yy);
        Field25519.Sub(yy, Field25519.One, out Field25519 u);
        Field25519.Mul(yy, Constants.D, out Field25519 v);
        Field25519.Add(v, Field25519.One, out v);
        Field25519.Square(v, out Field25519 v3);
        Field25519.Mul(v3, v, out v3);
        Field25519.Square(v3, out Field25519 uv7);
        Field25519.Mul(uv7, v, out uv7);
        Field25519.Mul(uv7, u, out uv7);
        Field25519.PowP58(uv7, out Field25519 x);
        Field25519.Mul(x, v3, out x);
        Field25519.Mul(x, u, out x);

        // v x^2 is u for a root, -u for a root that lacks the factor whose square is -1, and neither when there is no root.
        Field25519.Square(x, out Field25519 vxx);
        Field25519.Mul(vxx, v, out vxx);
        Field25519.Sub(u, vxx, out Field25519 difference);
        if (Field25519.IsZero(difference) == 0)
        {
            Field25519.Add(u, vxx, out Field25519 sum);
            if (Field25519.IsZero(sum) == 0)
            {
                return false;
            }

            Field25519.Mul(x, Constants.SquareRootOfMinusOne, out x);
        }

        if (Field25519.IsNegative(x) != sign)
        {
            if (Field25519.IsZero(x) == 1)
            {
                return false;
            }

            Field25519.Neg(x, out x);
        }

        point.E = x;
        point.H = y;
        return true;
    }

    // Writes y with the sign of x in its top bit.
    public void Encode(Span<byte> bytes)
    {
        Field25519.Mul(F, G, out _z);
        Field25519.Invert(_z, out _z);
        Field25519.Mul(E, F, out _x);
        Field25519.Mul(_x, _z, out _x);
        Field25519.Mul(G, H, out _y);
        Field25519.Mul(_y, _z, out _y);
        Field25519.ToBytes(_y, bytes);
        bytes[31] |= (byte)(Field25519.IsNegative(_x) << 7);
    }

    public void Double()
    {
        Field25519.Mul(E, F, out _x);
        Field25519.Mul(G, H, out _y);
        Field25519.Mul(F, G, out _z);

        Field25519.Add(_x, _y, out _t);
        Field25519.Square(_t, out _t);
        Field25519.Square(_x, out _x);
        Field25519.Square(_y, out _y);
        Field25519.Square(_z, out _z);
        Field25519.Add(_z, _z, out _z);

        Field25519.Add(_x, _y, out H);
        Field25519.Sub(H, _t, out E);
        Field25519.Sub(_x, _y, out G);
        Field25519.Add(_z, G, out F);
    }

    // Adds a point, or subtracts it when subtract is 1, which only masks see. The opposite point has Y + X and Y - X swapped,
    // here in the caller's addend, and T negated, which swaps F and G of the result.
    public void Add(ref Addend addend, uint subtract)
    {
        Field25519.CSwap(ref addend.YPlusX, ref addend.YMinusX, subtract);
        Field25519.Mul(E, F, out _x);
        Field25519.Mul(G, H, out _y);
        Field25519.Mul(F, G, out _z);
        Field25519.Mul(E, H, out _t);

        // The A, B, C and D of RFC 8032 take the places of X, Y, T and Z.
        Field25519.Sub(_y, _x, out E);
        Field25519.Add(_y, _x, out H);
        Field25519.Mul(E, addend.YMinusX, out _x);
        Field25519.Mul(H, addend.YPlusX, out _y);
        Field25519.Mul(_t, addend.T2D, out _t);
        Field25519.Mul(_z, addend.Z2, out _z);

        Field25519.Sub(_y, _x, out E);
        Field25519.Sub(_z, _t, out F);
        Field25519.Add(_z, _t, out G);
        Field25519.Add(_y, _x, out H);
        Field25519.CSwap(ref F, ref G, subtract);
    }

    public void ToAddend(out Addend addend)
    {
        Field25519.Mul(E, F, out _x);
        Field25519.Mul(G, H, out _y);
        Field25519.Mul(F, G, out _z);
        Field25519.Mul(E, H, out _t);
        Field25519.Add(_y, _x, out addend.YPlusX);
        Field25519.Sub(_y, _x, out addend.YMinusX);
        Field25519.Add(_z, _z, out addend.Z2);
        Field25519.Mul(_t, Constants.TwoD, out addend.T2D);
    }

    public void Clear() => CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(new Span<Ed25519Point>(ref this)));

    // scalar * B for the base point B and any scalar of eight limbs, a secret one included: the same operations read the same
    // memory for all of them. The caller clears the product, whose coordinates tell more of the scalar than the point does.
    public static void MultiplyBase(ReadOnlySpan<uint> scalar, out Ed25519Point product)
    {
        // The scalar is a sum of all powers of two up to 2^255, each added or subtracted. The table holds sums of four of them,
        // 2^8 apart within a limb, so eight additions take care of one place in every byte and seven doublings reach the rest.
        Span<uint> bits = stackalloc uint[Ed25519Scalar.LimbCount];
        Ed25519Scalar.ToSignedBits(scalar, bits);
        ReadOnlySpan<Addend> table = BaseSums.Table;
        Addend addend = default;
        product = Identity;
        for (int place = 7; place >= 0; place--)
        {
            if (place < 7)
            {
                product.Double();
            }

            for (int limb = 0; limb < bits.Length; limb++)
            {
                uint signs = (bits[limb] >> place) & 0x01010101;
                signs = (signs | (signs >> 7) | (signs >> 14) | (signs >> 21)) & 15;

                // The table has the sums in which the highest power is added. A sum in which it is subtracted is the opposite of
                // the one with every sign turned.
                uint subtract = (signs >> 3) ^ 1;
                uint index = (signs ^ (0U - subtract)) & 7;
                Select(table.Slice(BaseSums.PerLimb * limb, BaseSums.PerLimb), index, ref addend);
                product.Add(ref addend, subtract);
            }
        }

        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(bits));
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(new Span<Addend>(ref addend)));
    }

    // s * B - k * point, which a verifier compares with a signature's R, for scalars below the order of B. The time depends on
    // all three: for public values only.
    public static void SubtractMultiple(
        ReadOnlySpan<uint> s,
        ReadOnlySpan<uint> k,
        in Ed25519Point point,
        out Ed25519Point difference
    )
    {
        Span<sbyte> baseDigits = stackalloc sbyte[256];
        Span<sbyte> pointDigits = stackalloc sbyte[256];
        Ed25519Scalar.ToNonAdjacentForm(s, baseDigits);
        Ed25519Scalar.ToNonAdjacentForm(k, pointDigits);
        Span<Addend> multiples = stackalloc Addend[OddMultipleCount];
        FillOddMultiples(point, multiples);

        difference = Identity;
        bool isIdentity = true;
        for (int place = baseDigits.Length - 1; place >= 0; place--)
        {
            isIdentity &= baseDigits[place] == 0 && pointDigits[place] == 0;
            if (!isIdentity)
            {
                difference.Double();
                difference.AddMultiple(BasePoint.OddMultiples, baseDigits[place]);
                difference.AddMultiple(multiples, -pointDigits[place]);
            }
        }
    }

    private void AddMultiple(ReadOnlySpan<Addend> oddMultiples, int digit)
    {
        if (digit != 0)
        {
            Addend multiple = oddMultiples[Math.Abs(digit) >> 1];
            Add(ref multiple, digit < 0 ? 1U : 0U);
        }
    }

    private static void FillOddMultiples(in Ed25519Point point, Span<Addend> oddMultiples)
    {
        Ed25519Point multiple = point;
        multiple.Double();
        multiple.ToAddend(out Addend twice);
        multiple = point;
        multiple.ToAddend(out oddMultiples[0]);
        for (int i = 1; i < oddMultiples.Length; i++)
        {
            multiple.Add(ref twice, 0);
            multiple.ToAddend(out oddMultiples[i]);
        }
    }

    // Copies the entry a secret index names: every entry is read, and a mask keeps one.
    private static void Select(ReadOnlySpan<Addend> entries, uint index, ref Addend selected)
    {
        for (int i = 0; i < entries.Length; i++)
        {
            uint isIndex = (((uint)i ^ index) - 1) >> 31;
            Field25519.CMove(ref selected.YPlusX, entries[i].YPlusX, isIndex);
            Field25519.CMove(ref selected.YMinusX, entries[i].YMinusX, isIndex);
            Field25519.CMove(ref selected.Z2, entries[i].Z2, isIndex);
            Field25519.CMove(ref selected.T2D, entries[i].T2D, isIndex);
        }
    }

    // The second operand of an addition: Y + X, Y - X, 2Z and 2dT, whose limbs reach 3, 3, 2 and 1 times a carried element's, the
    // first two alike because a subtraction swaps them.
    internal struct Addend
    {
        public Field25519 YPlusX;
        public Field25519 YMinusX;
        public Field25519 Z2;
        public Field25519 T2D;
    }

    private static class Constants
    {
        // The d of the curve's equation, -121665 / 121666.
        public static readonly Field25519 D;
        public static readonly Field25519 TwoD;

        // 2^((p - 1) / 4), whose square is -1 because 2 is not a square modulo p.
        public static readonly Field25519 SquareRootOfMinusOne;

        static Constants()
        {
            Field25519.Neg(new Field25519 { L0 = 121665 }, out Field25519 numerator);
            Field25519.Invert(new Field25519 { L0 = 121666 }, out Field25519 inverse);
            Field25519.Mul(numerator, inverse, out D);
            Field25519.Add(D, D, out TwoD);

            var two = new Field25519 { L0 = 2 };
            Field25519.PowP58(two, out Field25519 root);
            Field25519.Square(root, out root);
            Field25519.Mul(root, two, out SquareRootOfMinusOne);
        }
    }

    // The base point, whose y is 4 / 5 and whose x is even, with the multiples a verification reads.
    private static class BasePoint
    {
        public static readonly Ed25519Point Point = Decode();

        public static readonly Addend[] OddMultiples = Build();

        private static Ed25519Point Decode()
        {
            Span<byte> encoded = stackalloc byte[EncodedSize];
            encoded.Fill(0x66);
            encoded[0] = 0x58;
            TryDecode(encoded, out Ed25519Point point);
            return point;
        }

        private static Addend[] Build()
        {
            var multiples = new Addend[OddMultipleCount];
            FillOddMultiples(Point, multiples);
            return multiples;
        }
    }

    // What a multiplication of the base point reads, made at the first one: for each limb of the scalar, with q = 2^(32 limb), the
    // eight sums of 2^24 q B and plus or minus 2^16 q B, 2^8 q B and q B. Bit i of an index is set where 2^(8 i) q B is added.
    private static class BaseSums
    {
        public const int PerLimb = 8;

        public static readonly Addend[] Table = Build();

        private static Addend[] Build()
        {
            var table = new Addend[PerLimb * Ed25519Scalar.LimbCount];
            var terms = new Addend[3];
            Ed25519Point power = BasePoint.Point;
            for (int limb = 0; limb < Ed25519Scalar.LimbCount; limb++)
            {
                for (int i = 0; i < terms.Length; i++)
                {
                    power.ToAddend(out terms[i]);
                    MultiplyBy256(ref power);
                }

                for (int index = 0; index < PerLimb; index++)
                {
                    Ed25519Point sum = power;
                    for (int i = 0; i < terms.Length; i++)
                    {
                        Addend term = terms[i];
                        sum.Add(ref term, (uint)(~index >> i) & 1);
                    }

                    sum.ToAddend(out table[(PerLimb * limb) + index]);
                }

                MultiplyBy256(ref power);
            }

            return table;
        }

        private static void MultiplyBy256(ref Ed25519Point point)
        {
            for (int i = 0; i < 8; i++)
            {
                point.Double();
            }
        }
    }
}

// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/enc/histogram_enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Codecs.WebP;

// Also ports the scalar (*_C) entropy, log2 and vector helpers of src/dsp/lossless_enc.c, the prefix coding and
// fixed-point helpers of src/dsp/lossless_common.h and BitsLog2Floor of src/utils/utils.h.

internal struct Vp8LStreaks
{
    // counts[2] and streaks[2][2] of VP8LStreaks: index 0 is a zero streak, 1 a non-zero one; the second streak index
    // is (streak > 3).
    public int Counts0;
    public int Counts1;
    public int Streaks00;
    public int Streaks01;
    public int Streaks10;
    public int Streaks11;
}

internal struct Vp8LBitEntropy
{
    public ulong Entropy;
    public uint Sum;
    public int Nonzeros;
    public uint MaxVal;
    public uint NonzeroCode;
}

internal static class Vp8LEntropy
{
    public const int NumLiteralCodes = 256;
    public const int NumLengthCodes = 24;
    public const int NumDistanceCodes = 40;
    public const int CodeLengthCodes = 19;
    public const int Log2PrecisionBits = 23;
    public const int LogLookupIdxMax = 256;
    public const int ApproxLogWithCorrectionMax = 65536;
    public const int ApproxLogMax = 4096;
    public const int PrefixLookupIdxMax = 512;

    // The most counts of one kind: literals, lengths and the largest cache of colours.
    private const int MostSymbols = NumLiteralCodes + NumLengthCodes + (1 << Vp8LBackwardRefs.MaxColorCacheBits);
    public const ushort NonTrivialSym = 0xffff;
    public const long Int64Max = long.MaxValue;
    private const double Log2ReciprocalFixedDouble = 12102203.161561485379934310913085937500;
    private const ulong Log2ReciprocalFixed = 12102203;

    public static int SubSampleSize(int size, int samplingBits) => (int)(((uint)size + (1u << samplingBits) - 1) >> samplingBits);

    // 31 ^ clz(n), as libwebp builds it with __builtin_clz; n is never 0 at its call sites.
    public static int BitsLog2Floor(uint n) => 31 ^ System.Numerics.BitOperations.LeadingZeroCount(n);

    public static long DivRound(long a, long b) => ((a < 0) == (b < 0)) ? ((a + b / 2) / b) : ((a - b / 2) / b);

    public static void PrefixEncodeBitsNoLut(int distance, out int code, out int extraBits)
    {
        int highestBit = BitsLog2Floor((uint)--distance);
        int secondHighestBit = (distance >> (highestBit - 1)) & 1;
        extraBits = highestBit - 1;
        code = 2 * highestBit + secondHighestBit;
    }

    public static void PrefixEncodeNoLut(int distance, out int code, out int extraBits, out int extraBitsValue)
    {
        int highestBit = BitsLog2Floor((uint)--distance);
        int secondHighestBit = (distance >> (highestBit - 1)) & 1;
        extraBits = highestBit - 1;
        extraBitsValue = distance & ((1 << extraBits) - 1);
        code = 2 * highestBit + secondHighestBit;
    }

    public static void PrefixEncodeBits(int distance, out int code, out int extraBits)
    {
        if (distance < PrefixLookupIdxMax)
        {
            code = PrefixEncodeCodeTable[distance];
            extraBits = PrefixEncodeExtraBitsTable[distance];
        }
        else
        {
            PrefixEncodeBitsNoLut(distance, out code, out extraBits);
        }
    }

    public static void PrefixEncode(int distance, out int code, out int extraBits, out int extraBitsValue)
    {
        if (distance < PrefixLookupIdxMax)
        {
            code = PrefixEncodeCodeTable[distance];
            extraBits = PrefixEncodeExtraBitsTable[distance];
            extraBitsValue = PrefixEncodeExtraBitsValueTable[distance];
        }
        else
        {
            PrefixEncodeNoLut(distance, out code, out extraBits, out extraBitsValue);
        }
    }

    public static uint FastLog2(uint v) => v < LogLookupIdxMax ? Log2Table[(int)v] : FastLog2Slow(v);

    public static ulong FastSLog2(uint v) => v < LogLookupIdxMax ? SLog2Table[(int)v] : FastSLog2Slow(v);

    public static ulong FastSLog2Slow(uint v)
    {
        if (v < ApproxLogWithCorrectionMax)
        {
            ulong origV = v;
            ulong logCnt = (ulong)(BitsLog2Floor(v) - 7);
            uint y = (uint)(1 << (int)logCnt);
            v >>= (int)logCnt;
            ulong correction = Log2ReciprocalFixed * (origV & (y - 1));
            return origV * (Log2Table[(int)v] + (logCnt << Log2PrecisionBits)) + correction;
        }
        return (ulong)(Log2ReciprocalFixedDouble * v * WebPMath.Log(v) + .5);
    }

    public static uint FastLog2Slow(uint v)
    {
        if (v < ApproxLogWithCorrectionMax)
        {
            uint origV = v;
            uint logCnt = (uint)(BitsLog2Floor(v) - 7);
            uint y = (uint)(1 << (int)logCnt);
            v >>= (int)logCnt;
            uint log2 = Log2Table[(int)v] + (logCnt << Log2PrecisionBits);
            if (origV >= ApproxLogMax)
            {
                ulong correction = Log2ReciprocalFixed * (origV & (y - 1));
                log2 += (uint)DivRound((long)correction, origV);
            }
            return log2;
        }
        return (uint)(Log2ReciprocalFixedDouble * WebPMath.Log(v) + .5);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static ulong CombinedShannonEntropy(ReadOnlySpan<uint> x, ReadOnlySpan<uint> y)
    {
        ref uint xs = ref MemoryMarshal.GetReference(x[..256]),
            ys = ref MemoryMarshal.GetReference(y[..256]);
        ulong retval = 0;
        uint sumX = 0,
            sumXY = 0;
        for (int i = 0; i < 256; i += 16)
        {
            uint used = NonzerosOf16(ref Unsafe.Add(ref xs, i), ref Unsafe.Add(ref ys, i));
            for (; used != 0; used &= used - 1)
            {
                int at = i + BitOperations.TrailingZeroCount(used);
                uint xi = Unsafe.Add(ref xs, at),
                    xy = xi + Unsafe.Add(ref ys, at);
                sumX += xi;
                sumXY += xy;
                // That of 0 is 0.
                retval += FastSLog2(xi) + FastSLog2(xy);
            }
        }

        return FastSLog2(sumX) + FastSLog2(sumXY) - retval;
    }

    public static ulong ShannonEntropy(ReadOnlySpan<uint> x, int n)
    {
        ulong retval = 0;
        uint sumX = 0;
        foreach (uint xi in x[..n])
        {
            if (xi != 0)
            {
                sumX += xi;
                retval += FastSLog2(xi);
            }
        }

        return FastSLog2(sumX) - retval;
    }

    // A bit for each of 16 places where one of two counts is not 0.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint NonzerosOf16(ref uint x, ref uint y)
    {
        return ~MaskOf16(Zeros(ref x, ref y, 0), Zeros(ref x, ref y, 4), Zeros(ref x, ref y, 8), Zeros(ref x, ref y, 12))
            & 0xFFFF;

        static Vector128<uint> Zeros(ref uint x, ref uint y, nuint at) =>
            Vector128.Equals(Vector128.LoadUnsafe(ref x, at) | Vector128.LoadUnsafe(ref y, at), Vector128<uint>.Zero);
    }

    // A bit for each of 16 places where a count is not that before it.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint ChangesOf16(ref uint x)
    {
        return ~MaskOf16(Same(ref x, 0), Same(ref x, 4), Same(ref x, 8), Same(ref x, 12)) & 0xFFFF;

        static Vector128<uint> Same(ref uint x, nuint at) =>
            Vector128.Equals(Vector128.LoadUnsafe(ref x, at), Vector128.LoadUnsafe(ref Unsafe.Subtract(ref x, 1), at));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint MaskOf16(Vector128<uint> a, Vector128<uint> b, Vector128<uint> c, Vector128<uint> d) =>
        Vector128.Narrow(Vector128.Narrow(a, b), Vector128.Narrow(c, d)).ExtractMostSignificantBits();

    public static void BitEntropyInit(out Vp8LBitEntropy entropy)
    {
        entropy.Entropy = 0;
        entropy.Sum = 0;
        entropy.Nonzeros = 0;
        entropy.MaxVal = 0;
        entropy.NonzeroCode = NonTrivialSym;
    }

    public static void BitsEntropyUnrefined(ReadOnlySpan<uint> array, int n, out Vp8LBitEntropy entropy)
    {
        BitEntropyInit(out entropy);
        for (int i = 0; i < n; ++i)
        {
            if (array[i] != 0)
            {
                entropy.Sum += array[i];
                entropy.NonzeroCode = (uint)i;
                ++entropy.Nonzeros;
                entropy.Entropy += FastSLog2(array[i]);
                if (entropy.MaxVal < array[i])
                {
                    entropy.MaxVal = array[i];
                }
            }
        }
        entropy.Entropy = FastSLog2(entropy.Sum) - entropy.Entropy;
    }

    private static void GetEntropyUnrefinedHelper(
        uint val,
        int i,
        ref uint valPrev,
        ref int iPrev,
        ref Vp8LBitEntropy bitEntropy,
        ref Vp8LStreaks stats
    )
    {
        int streak = i - iPrev;
        if (valPrev != 0)
        {
            bitEntropy.Sum += valPrev * (uint)streak;
            bitEntropy.Nonzeros += streak;
            bitEntropy.NonzeroCode = (uint)iPrev;
            bitEntropy.Entropy += FastSLog2(valPrev) * (ulong)streak;
            if (bitEntropy.MaxVal < valPrev)
            {
                bitEntropy.MaxVal = valPrev;
            }
            stats.Counts1 += streak > 3 ? 1 : 0;
            if (streak > 3)
            {
                stats.Streaks11 += streak;
            }
            else
            {
                stats.Streaks10 += streak;
            }
        }
        else
        {
            stats.Counts0 += streak > 3 ? 1 : 0;
            if (streak > 3)
            {
                stats.Streaks01 += streak;
            }
            else
            {
                stats.Streaks00 += streak;
            }
        }
        valPrev = val;
        iPrev = i;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void GetEntropyUnrefined(ReadOnlySpan<uint> x, int length, out Vp8LBitEntropy bitEntropy, out Vp8LStreaks stats)
    {
        int i;
        int iPrev = 0;
        x = x[..length];
        ref uint first = ref MemoryMarshal.GetReference(x);
        uint xPrev = x[0];
        stats = default;
        BitEntropyInit(out bitEntropy);
        for (i = 1; i + 16 <= length; i += 16)
        {
            for (uint changes = ChangesOf16(ref Unsafe.Add(ref first, i)); changes != 0; changes &= changes - 1)
            {
                int at = i + BitOperations.TrailingZeroCount(changes);
                GetEntropyUnrefinedHelper(Unsafe.Add(ref first, at), at, ref xPrev, ref iPrev, ref bitEntropy, ref stats);
            }
        }

        for (; i < length; ++i)
        {
            uint xi = x[i];
            if (xi != xPrev)
            {
                GetEntropyUnrefinedHelper(xi, i, ref xPrev, ref iPrev, ref bitEntropy, ref stats);
            }
        }
        GetEntropyUnrefinedHelper(0, i, ref xPrev, ref iPrev, ref bitEntropy, ref stats);
        bitEntropy.Entropy = FastSLog2(bitEntropy.Sum) - bitEntropy.Entropy;
    }

    [SkipLocalsInit]
    public static void GetCombinedEntropyUnrefined(
        ReadOnlySpan<uint> x,
        ReadOnlySpan<uint> y,
        int length,
        out Vp8LBitEntropy bitEntropy,
        out Vp8LStreaks stats
    )
    {
        Span<uint> sums = stackalloc uint[MostSymbols];
        AddVector(x, y, sums, length);
        GetEntropyUnrefined(sums, length, out bitEntropy, out stats);
    }

    public static uint ExtraCost(ReadOnlySpan<uint> population, int length)
    {
        uint cost = population[4] + population[5];
        for (int i = 2; i < length / 2 - 1; ++i)
        {
            cost += (uint)i * (population[2 * i + 2] + population[2 * i + 3]);
        }
        return cost;
    }

    public static void AddVector(ReadOnlySpan<uint> a, ReadOnlySpan<uint> b, Span<uint> output, int size)
    {
        ref uint from = ref MemoryMarshal.GetReference(a[..size]),
            other = ref MemoryMarshal.GetReference(b[..size]),
            to = ref MemoryMarshal.GetReference(output[..size]);
        int i = 0;
        for (; i + 4 <= size; i += 4)
            (Vector128.LoadUnsafe(ref from, (nuint)i) + Vector128.LoadUnsafe(ref other, (nuint)i)).StoreUnsafe(ref to, (nuint)i);
        for (; i < size; ++i)
            Unsafe.Add(ref to, i) = Unsafe.Add(ref from, i) + Unsafe.Add(ref other, i);
    }

    public static void AddVectorEq(ReadOnlySpan<uint> a, Span<uint> output, int size) => AddVector(a, output, output, size);

    public static int VectorMismatch(ReadOnlySpan<uint> array1, ReadOnlySpan<uint> array2, int length) =>
        array1[..length].CommonPrefixLength(array2[..length]);

    // histogram_enc.c's BitsEntropyRefine.
    public static ulong BitsEntropyRefine(in Vp8LBitEntropy entropy)
    {
        ulong mix;
        if (entropy.Nonzeros < 5)
        {
            if (entropy.Nonzeros <= 1)
            {
                return 0;
            }
            if (entropy.Nonzeros == 2)
            {
                return (ulong)DivRound((long)(99 * ((ulong)entropy.Sum << Log2PrecisionBits) + entropy.Entropy), 100);
            }
            mix = entropy.Nonzeros == 3 ? 950UL : 700UL;
        }
        else
        {
            mix = 627;
        }
        // 2 * sum - max_val wraps in 32 bits before the widening, as in C.
        ulong minLimit = (ulong)(2u * entropy.Sum - entropy.MaxVal) << Log2PrecisionBits;
        minLimit = (ulong)DivRound((long)(mix * minLimit + (1000 - mix) * entropy.Entropy), 1000);
        return entropy.Entropy < minLimit ? minLimit : entropy.Entropy;
    }

    // VP8LBitsEntropy (histogram_enc.c).
    public static ulong BitsEntropy(ReadOnlySpan<uint> array, int n)
    {
        BitsEntropyUnrefined(array, n, out Vp8LBitEntropy entropy);
        return BitsEntropyRefine(entropy);
    }

    // csharpier-ignore
    private static ReadOnlySpan<uint> Log2Table =>
    [
        0, 0, 8388608, 13295629, 16777216, 19477745, 21684237, 23549800,
        25165824, 26591258, 27866353, 29019816, 30072845, 31041538, 31938408, 32773374,
        33554432, 34288123, 34979866, 35634199, 36254961, 36845429, 37408424, 37946388,
        38461453, 38955489, 39430146, 39886887, 40327016, 40751698, 41161982, 41558811,
        41943040, 42315445, 42676731, 43027545, 43368474, 43700062, 44022807, 44337167,
        44643569, 44942404, 45234037, 45518808, 45797032, 46069003, 46334996, 46595268,
        46850061, 47099600, 47344097, 47583753, 47818754, 48049279, 48275495, 48497560,
        48715624, 48929828, 49140306, 49347187, 49550590, 49750631, 49947419, 50141058,
        50331648, 50519283, 50704053, 50886044, 51065339, 51242017, 51416153, 51587818,
        51757082, 51924012, 52088670, 52251118, 52411415, 52569616, 52725775, 52879946,
        53032177, 53182516, 53331012, 53477707, 53622645, 53765868, 53907416, 54047327,
        54185640, 54322389, 54457611, 54591338, 54723604, 54854440, 54983876, 55111943,
        55238669, 55364082, 55488208, 55611074, 55732705, 55853126, 55972361, 56090432,
        56207362, 56323174, 56437887, 56551524, 56664103, 56775645, 56886168, 56995691,
        57104232, 57211808, 57318436, 57424133, 57528914, 57632796, 57735795, 57837923,
        57939198, 58039632, 58139239, 58238033, 58336027, 58433234, 58529666, 58625336,
        58720256, 58814437, 58907891, 59000628, 59092661, 59183999, 59274652, 59364632,
        59453947, 59542609, 59630625, 59718006, 59804761, 59890898, 59976426, 60061354,
        60145690, 60229443, 60312620, 60395229, 60477278, 60558775, 60639726, 60720140,
        60800023, 60879382, 60958224, 61036555, 61114383, 61191714, 61268554, 61344908,
        61420785, 61496188, 61571124, 61645600, 61719620, 61793189, 61866315, 61939001,
        62011253, 62083076, 62154476, 62225457, 62296024, 62366182, 62435935, 62505289,
        62574248, 62642816, 62710997, 62778797, 62846219, 62913267, 62979946, 63046260,
        63112212, 63177807, 63243048, 63307939, 63372484, 63436687, 63500551, 63564080,
        63627277, 63690146, 63752690, 63814912, 63876816, 63938405, 63999682, 64060650,
        64121313, 64181673, 64241734, 64301498, 64360969, 64420148, 64479040, 64537646,
        64595970, 64654014, 64711782, 64769274, 64826495, 64883447, 64940132, 64996553,
        65052711, 65108611, 65164253, 65219641, 65274776, 65329662, 65384299, 65438691,
        65492840, 65546747, 65600416, 65653847, 65707044, 65760008, 65812741, 65865245,
        65917522, 65969575, 66021404, 66073013, 66124403, 66175575, 66226531, 66277275,
        66327806, 66378127, 66428240, 66478146, 66527847, 66577345, 66626641, 66675737,
        66724635, 66773336, 66821842, 66870154, 66918274, 66966204, 67013944, 67061497,
    ];

    // csharpier-ignore
    private static ReadOnlySpan<ulong> SLog2Table =>
    [
        0, 0, 16777216, 39886887, 67108864, 97388723,
        130105423, 164848600, 201326592, 239321324, 278663526, 319217973,
        360874141, 403539997, 447137711, 491600606, 536870912, 582898099,
        629637592, 677049776, 725099212, 773754010, 822985323, 872766924,
        923074875, 973887230, 1025183802, 1076945958, 1129156447, 1181799249,
        1234859451, 1288323135, 1342177280, 1396409681, 1451008871, 1505964059,
        1561265072, 1616902301, 1672866655, 1729149526, 1785742744, 1842638548,
        1899829557, 1957308741, 2015069397, 2073105127, 2131409817, 2189977618,
        2248802933, 2307880396, 2367204859, 2426771383, 2486575220, 2546611805,
        2606876748, 2667365819, 2728074942, 2789000187, 2850137762, 2911484006,
        2973035382, 3034788471, 3096739966, 3158886666, 3221225472, 3283753383,
        3346467489, 3409364969, 3472443085, 3535699182, 3599130679, 3662735070,
        3726509920, 3790452862, 3854561593, 3918833872, 3983267519, 4047860410,
        4112610476, 4177515704, 4242574127, 4307783833, 4373142952, 4438649662,
        4504302186, 4570098787, 4636037770, 4702117480, 4768336298, 4834692645,
        4901184974, 4967811774, 5034571569, 5101462912, 5168484389, 5235634615,
        5302912235, 5370315922, 5437844376, 5505496324, 5573270518, 5641165737,
        5709180782, 5777314477, 5845565671, 5913933235, 5982416059, 6051013057,
        6119723161, 6188545324, 6257478518, 6326521733, 6395673979, 6464934282,
        6534301685, 6603775250, 6673354052, 6743037185, 6812823756, 6882712890,
        6952703725, 7022795412, 7092987118, 7163278025, 7233667324, 7304154222,
        7374737939, 7445417707, 7516192768, 7587062379, 7658025806, 7729082328,
        7800231234, 7871471825, 7942803410, 8014225311, 8085736859, 8157337394,
        8229026267, 8300802839, 8372666477, 8444616560, 8516652476, 8588773618,
        8660979393, 8733269211, 8805642493, 8878098667, 8950637170, 9023257446,
        9095958945, 9168741125, 9241603454, 9314545403, 9387566451, 9460666086,
        9533843800, 9607099093, 9680431471, 9753840445, 9827325535, 9900886263,
        9974522161, 10048232765, 10122017615, 10195876260, 10269808253, 10343813150,
        10417890516, 10492039919, 10566260934, 10640553138, 10714916116, 10789349456,
        10863852751, 10938425600, 11013067604, 11087778372, 11162557513, 11237404645,
        11312319387, 11387301364, 11462350205, 11537465541, 11612647010, 11687894253,
        11763206912, 11838584638, 11914027082, 11989533899, 12065104750, 12140739296,
        12216437206, 12292198148, 12368021795, 12443907826, 12519855920, 12595865759,
        12671937032, 12748069427, 12824262637, 12900516358, 12976830290, 13053204134,
        13129637595, 13206130381, 13282682202, 13359292772, 13435961806, 13512689025,
        13589474149, 13666316903, 13743217014, 13820174211, 13897188225, 13974258793,
        14051385649, 14128568535, 14205807192, 14283101363, 14360450796, 14437855239,
        14515314443, 14592828162, 14670396151, 14748018167, 14825693972, 14903423326,
        14981205995, 15059041743, 15136930339, 15214871554, 15292865160, 15370910930,
        15449008641, 15527158071, 15605359001, 15683611210, 15761914485, 15840268608,
        15918673369, 15997128556, 16075633960, 16154189373, 16232794589, 16311449405,
        16390153617, 16468907026, 16547709431, 16626560636, 16705460444, 16784408661,
        16863405094, 16942449552, 17021541845, 17100681785,
    ];

    // csharpier-ignore
    private static ReadOnlySpan<byte> PrefixEncodeCodeTable =>
    [
        0, 0, 1, 2, 3, 4, 4, 5, 5, 6, 6, 6, 6, 7, 7, 7,
        7, 8, 8, 8, 8, 8, 8, 8, 8, 9, 9, 9, 9, 9, 9, 9,
        9, 10, 10, 10, 10, 10, 10, 10, 10, 10, 10, 10, 10, 10, 10, 10,
        10, 11, 11, 11, 11, 11, 11, 11, 11, 11, 11, 11, 11, 11, 11, 11,
        11, 12, 12, 12, 12, 12, 12, 12, 12, 12, 12, 12, 12, 12, 12, 12,
        12, 12, 12, 12, 12, 12, 12, 12, 12, 12, 12, 12, 12, 12, 12, 12,
        12, 13, 13, 13, 13, 13, 13, 13, 13, 13, 13, 13, 13, 13, 13, 13,
        13, 13, 13, 13, 13, 13, 13, 13, 13, 13, 13, 13, 13, 13, 13, 13,
        13, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14,
        14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14,
        14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14,
        14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14, 14,
        14, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15,
        15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15,
        15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15,
        15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15,
        15, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16,
        16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16,
        16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16,
        16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16,
        16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16,
        16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16,
        16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16,
        16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16,
        16, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17,
        17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17,
        17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17,
        17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17,
        17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17,
        17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17,
        17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17,
        17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17, 17,
    ];

    // csharpier-ignore
    private static ReadOnlySpan<byte> PrefixEncodeExtraBitsTable =>
    [
        0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 2, 2, 2,
        2, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
        3, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4,
        4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4,
        4, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5,
        5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5,
        5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5,
        5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5,
        5, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6,
        6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6,
        6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6,
        6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6,
        6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6,
        6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6,
        6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6,
        6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6,
        6, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
        7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
        7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
        7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
        7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
        7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
        7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
        7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
        7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
        7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
        7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
        7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
        7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
        7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
        7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
        7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
    ];

    // csharpier-ignore
    private static ReadOnlySpan<byte> PrefixEncodeExtraBitsValueTable =>
    [
        0, 0, 0, 0, 0, 0, 1, 0, 1, 0, 1, 2, 3, 0, 1, 2,
        3, 0, 1, 2, 3, 4, 5, 6, 7, 0, 1, 2, 3, 4, 5, 6,
        7, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14,
        15, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14,
        15, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14,
        15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30,
        31, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14,
        15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30,
        31, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14,
        15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30,
        31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46,
        47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62,
        63, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14,
        15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30,
        31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46,
        47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62,
        63, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14,
        15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30,
        31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46,
        47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62,
        63, 64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78,
        79, 80, 81, 82, 83, 84, 85, 86, 87, 88, 89, 90, 91, 92, 93, 94,
        95, 96, 97, 98, 99, 100, 101, 102, 103, 104, 105, 106, 107, 108, 109, 110,
        111, 112, 113, 114, 115, 116, 117, 118, 119, 120, 121, 122, 123, 124, 125, 126,
        127, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14,
        15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30,
        31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46,
        47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62,
        63, 64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78,
        79, 80, 81, 82, 83, 84, 85, 86, 87, 88, 89, 90, 91, 92, 93, 94,
        95, 96, 97, 98, 99, 100, 101, 102, 103, 104, 105, 106, 107, 108, 109, 110,
        111, 112, 113, 114, 115, 116, 117, 118, 119, 120, 121, 122, 123, 124, 125, 126,
    ];
}

internal sealed class Vp8LHistogram
{
    public uint[] Literal;
    public uint[] Red = new uint[Vp8LEntropy.NumLiteralCodes];
    public uint[] Blue = new uint[Vp8LEntropy.NumLiteralCodes];
    public uint[] Alpha = new uint[Vp8LEntropy.NumLiteralCodes];
    public uint[] Distance = new uint[Vp8LEntropy.NumDistanceCodes];
    public int PaletteCodeBits;

    // Only used within GetHistoImageSymbols.
    public readonly ushort[] TrivialSymbol = new ushort[5];
    public ulong BitCost;
    public readonly ulong[] Costs = new ulong[5];
    public readonly bool[] IsUsed = new bool[5];
    public ushort BinId;

    private const int LiteralIndex = 0;
    private const int RedIndex = 1;
    private const int BlueIndex = 2;
    private const int AlphaIndex = 3;
    private const int DistanceIndex = 4;
    private const int NumPartitions = 4;
    private const int BinSize = NumPartitions * NumPartitions * NumPartitions;
    private const int MaxHistoGreedy = 100;

    // The literal array is sized for 'cacheBits' (VP8LAllocateHistogram); a smaller PaletteCodeBits uses its prefix.
    public Vp8LHistogram(int cacheBits)
    {
        Literal = new uint[NumCodes(cacheBits)];
        Init(cacheBits, initArrays: false);
    }

    public static int NumCodes(int paletteCodeBits) =>
        Vp8LEntropy.NumLiteralCodes + Vp8LEntropy.NumLengthCodes + ((paletteCodeBits > 0) ? (1 << paletteCodeBits) : 0);

    private void StatsClear()
    {
        for (int i = 0; i < 5; ++i)
        {
            TrivialSymbol[i] = Vp8LEntropy.NonTrivialSym;
            IsUsed[i] = true;
        }
        BitCost = 0;
        Array.Clear(Costs);
    }

    // memset of the struct and its literal array: every statistic is zero too.
    internal void ZeroAll()
    {
        Array.Clear(Literal, 0, NumCodes(PaletteCodeBits));
        Array.Clear(Red);
        Array.Clear(Blue);
        Array.Clear(Alpha);
        Array.Clear(Distance);
        Array.Clear(TrivialSymbol);
        BitCost = 0;
        Array.Clear(Costs);
        Array.Clear(IsUsed);
        BinId = 0;
    }

    private void HistogramClear()
    {
        ZeroAll();
        StatsClear();
    }

    private static void HistogramCopy(Vp8LHistogram src, Vp8LHistogram dst)
    {
        int literalSize = NumCodes(dst.PaletteCodeBits);
        dst.PaletteCodeBits = src.PaletteCodeBits;
        Array.Copy(src.Red, dst.Red, Vp8LEntropy.NumLiteralCodes);
        Array.Copy(src.Blue, dst.Blue, Vp8LEntropy.NumLiteralCodes);
        Array.Copy(src.Alpha, dst.Alpha, Vp8LEntropy.NumLiteralCodes);
        Array.Copy(src.Distance, dst.Distance, Vp8LEntropy.NumDistanceCodes);
        Array.Copy(src.TrivialSymbol, dst.TrivialSymbol, 5);
        dst.BitCost = src.BitCost;
        Array.Copy(src.Costs, dst.Costs, 5);
        Array.Copy(src.IsUsed, dst.IsUsed, 5);
        dst.BinId = src.BinId;
        Array.Copy(src.Literal, dst.Literal, literalSize);
    }

    // VP8LHistogramCreate: a negative paletteCodeBits keeps the current one.
    public static void Create(Vp8LHistogram h, Vp8LBackwardRefs refs, int paletteCodeBits)
    {
        if (paletteCodeBits >= 0)
        {
            h.PaletteCodeBits = paletteCodeBits;
        }
        h.HistogramClear();
        StoreRefs(refs, h);
    }

    // VP8LHistogramInit.
    public void Init(int paletteCodeBits, bool initArrays)
    {
        PaletteCodeBits = paletteCodeBits;
        if (initArrays)
        {
            HistogramClear();
        }
        else
        {
            StatsClear();
        }
    }

    private static void HistogramAddSinglePixOrCopy(
        Vp8LHistogram histo,
        in PixOrCopy v,
        Func<int, int, int>? distanceModifier,
        int distanceModifierArg0
    )
    {
        if (v.Mode == PixOrCopyMode.Literal)
        {
            ++histo.Alpha[v.Literal(3)];
            ++histo.Red[v.Literal(2)];
            ++histo.Literal[v.Literal(1)];
            ++histo.Blue[v.Literal(0)];
        }
        else if (v.Mode == PixOrCopyMode.CacheIdx)
        {
            int literalIx = Vp8LEntropy.NumLiteralCodes + Vp8LEntropy.NumLengthCodes + (int)v.CacheIdx;
            ++histo.Literal[literalIx];
        }
        else
        {
            Vp8LEntropy.PrefixEncodeBits(v.Len, out int code, out _);
            ++histo.Literal[Vp8LEntropy.NumLiteralCodes + code];
            if (distanceModifier == null)
            {
                Vp8LEntropy.PrefixEncodeBits((int)v.Distance, out code, out _);
            }
            else
            {
                Vp8LEntropy.PrefixEncodeBits(distanceModifier(distanceModifierArg0, (int)v.Distance), out code, out _);
            }
            ++histo.Distance[code];
        }
    }

    public static void StoreRefs(Vp8LBackwardRefs refs, Vp8LHistogram histogram) => StoreRefs(refs, null, 0, histogram);

    public static void StoreRefs(
        Vp8LBackwardRefs refs,
        Func<int, int, int>? distanceModifier,
        int distanceModifierArg0,
        Vp8LHistogram histogram
    )
    {
        foreach (ref readonly PixOrCopy v in refs.AsSpan())
        {
            HistogramAddSinglePixOrCopy(histogram, v, distanceModifier, distanceModifierArg0);
        }
    }

    private static ulong InitialHuffmanCost()
    {
        const ulong HuffmanCodeOfHuffmanCodeSize = Vp8LEntropy.CodeLengthCodes * 3;
        return (HuffmanCodeOfHuffmanCodeSize << Vp8LEntropy.Log2PrecisionBits)
            - (ulong)Vp8LEntropy.DivRound(91L << Vp8LEntropy.Log2PrecisionBits, 10);
    }

    private static ulong FinalHuffmanCost(in Vp8LStreaks stats)
    {
        ulong retval = InitialHuffmanCost();
        uint retvalExtra = (uint)(stats.Counts0 * 1600 + 240 * stats.Streaks01);
        retvalExtra += (uint)(stats.Counts1 * 2640 + 720 * stats.Streaks11);
        retvalExtra += (uint)(1840 * stats.Streaks00);
        retvalExtra += (uint)(3360 * stats.Streaks10);
        return retval + ((ulong)retvalExtra << (Vp8LEntropy.Log2PrecisionBits - 10));
    }

    private static ulong PopulationCost(ReadOnlySpan<uint> population, int length, out ushort trivialSym, out bool isUsed)
    {
        Vp8LEntropy.GetEntropyUnrefined(population, length, out Vp8LBitEntropy bitEntropy, out Vp8LStreaks stats);
        trivialSym = bitEntropy.Nonzeros == 1 ? (ushort)bitEntropy.NonzeroCode : Vp8LEntropy.NonTrivialSym;
        isUsed = stats.Streaks10 != 0 || stats.Streaks11 != 0;
        return Vp8LEntropy.BitsEntropyRefine(bitEntropy) + FinalHuffmanCost(stats);
    }

    // GetPopulationInfo: the population of symbol kind 'index' and, as its length, the symbol count.
    private static Span<uint> Population(Vp8LHistogram histo, int index) =>
        index switch
        {
            LiteralIndex => histo.Literal.AsSpan(0, NumCodes(histo.PaletteCodeBits)),
            RedIndex => histo.Red,
            BlueIndex => histo.Blue,
            AlphaIndex => histo.Alpha,
            _ => histo.Distance,
        };

    private static ulong GetCombinedEntropy(Vp8LHistogram h1, Vp8LHistogram h2, int index)
    {
        bool isH1Used = h1.IsUsed[index];
        bool isH2Used = h2.IsUsed[index];
        bool isTrivial =
            h1.TrivialSymbol[index] != Vp8LEntropy.NonTrivialSym && h1.TrivialSymbol[index] == h2.TrivialSymbol[index];
        if (isTrivial || !isH1Used || !isH2Used)
        {
            return isH1Used ? h1.Costs[index] : h2.Costs[index];
        }
        Span<uint> x = Population(h1, index);
        Span<uint> y = Population(h2, index);
        Vp8LEntropy.GetCombinedEntropyUnrefined(x, y, y.Length, out Vp8LBitEntropy bitEntropy, out Vp8LStreaks stats);
        return Vp8LEntropy.BitsEntropyRefine(bitEntropy) + FinalHuffmanCost(stats);
    }

    // VP8LHistogramEstimateBits: entropy, Huffman and block overhead estimate.
    public static ulong EstimateBits(Vp8LHistogram h)
    {
        ulong cost = 0;
        for (int i = 0; i < 5; ++i)
        {
            Span<uint> population = Population(h, i);
            cost += PopulationCost(population, population.Length, out _, out _);
        }
        cost +=
            (ulong)(
                Vp8LEntropy.ExtraCost(h.Literal.AsSpan(Vp8LEntropy.NumLiteralCodes), Vp8LEntropy.NumLengthCodes)
                + Vp8LEntropy.ExtraCost(h.Distance, Vp8LEntropy.NumDistanceCodes)
            ) << Vp8LEntropy.Log2PrecisionBits;
        return cost;
    }

    // Sets a + b in b, saturating at INT64_MAX.
    private static void SaturateAdd(ulong a, ref long b)
    {
        if (b < 0 || (long)a <= Vp8LEntropy.Int64Max - b)
        {
            b += (long)a;
        }
        else
        {
            b = Vp8LEntropy.Int64Max;
        }
    }

    // Returns false, with a partial cost, as soon as the cost reaches the threshold.
    private static bool GetCombinedHistogramEntropy(
        Vp8LHistogram a,
        Vp8LHistogram b,
        long costThresholdIn,
        out ulong cost,
        Span<ulong> costs
    )
    {
        ulong costThreshold = (ulong)costThresholdIn;
        cost = 0;
        if (costThresholdIn <= 0)
        {
            return false;
        }
        for (int i = 0; i < 5; ++i)
        {
            costs[i] = GetCombinedEntropy(a, b, i);
            cost += costs[i];
            if (cost >= costThreshold)
            {
                return false;
            }
        }
        return true;
    }

    private static void HistogramAdd(Vp8LHistogram h1, Vp8LHistogram h2, Vp8LHistogram hout)
    {
        for (int i = 0; i < 5; ++i)
        {
            Span<uint> p1 = Population(h1, i);
            Span<uint> p2 = Population(h2, i);
            Span<uint> pout = Population(hout, i);
            int length = pout.Length;
            if (ReferenceEquals(h2, hout))
            {
                if (h1.IsUsed[i])
                {
                    if (hout.IsUsed[i])
                    {
                        Vp8LEntropy.AddVectorEq(p1, pout, length);
                    }
                    else
                    {
                        p1[..length].CopyTo(pout);
                    }
                }
            }
            else
            {
                if (h1.IsUsed[i])
                {
                    if (h2.IsUsed[i])
                    {
                        Vp8LEntropy.AddVector(p1, p2, pout, length);
                    }
                    else
                    {
                        p1[..length].CopyTo(pout);
                    }
                }
                else if (h2.IsUsed[i])
                {
                    p2[..length].CopyTo(pout);
                }
                else
                {
                    pout[..length].Clear();
                }
            }
        }
        for (int i = 0; i < 5; ++i)
        {
            hout.TrivialSymbol[i] = h1.TrivialSymbol[i] == h2.TrivialSymbol[i] ? h1.TrivialSymbol[i] : Vp8LEntropy.NonTrivialSym;
            hout.IsUsed[i] = h1.IsUsed[i] || h2.IsUsed[i];
        }
    }

    private static void UpdateHistogramCost(ulong bitCost, ReadOnlySpan<ulong> costs, Vp8LHistogram h)
    {
        h.BitCost = bitCost;
        for (int i = 0; i < 5; ++i)
        {
            h.Costs[i] = costs[i];
        }
    }

    // out = a + b when C(a + b) - C(a) - C(b) is below the threshold; returns false otherwise, leaving out unchanged.
    private static bool HistogramAddEval(Vp8LHistogram a, Vp8LHistogram b, Vp8LHistogram output, long costThreshold)
    {
        ulong sumCost = a.BitCost + b.BitCost;
        Span<ulong> costs = stackalloc ulong[5];
        SaturateAdd(sumCost, ref costThreshold);
        if (!GetCombinedHistogramEntropy(a, b, costThreshold, out ulong bitCost, costs))
        {
            return false;
        }
        HistogramAdd(a, b, output);
        UpdateHistogramCost(bitCost, costs, output);
        return true;
    }

    // C(a + b) - C(a) when below the threshold; C(b) is the same for every candidate a.
    private static bool HistogramAddThresh(Vp8LHistogram a, Vp8LHistogram b, long costThreshold, out long costOut)
    {
        Span<ulong> costs = stackalloc ulong[5];
        SaturateAdd(a.BitCost, ref costThreshold);
        if (!GetCombinedHistogramEntropy(a, b, costThreshold, out ulong cost, costs))
        {
            costOut = 0;
            return false;
        }
        costOut = (long)cost - (long)a.BitCost;
        return true;
    }

    private struct DominantCostRange
    {
        public ulong LiteralMax;
        public ulong LiteralMin;
        public ulong RedMax;
        public ulong RedMin;
        public ulong BlueMax;
        public ulong BlueMin;
    }

    private static void UpdateDominantCostRange(Vp8LHistogram h, ref DominantCostRange c)
    {
        if (c.LiteralMax < h.Costs[LiteralIndex])
        {
            c.LiteralMax = h.Costs[LiteralIndex];
        }
        if (c.LiteralMin > h.Costs[LiteralIndex])
        {
            c.LiteralMin = h.Costs[LiteralIndex];
        }
        if (c.RedMax < h.Costs[RedIndex])
        {
            c.RedMax = h.Costs[RedIndex];
        }
        if (c.RedMin > h.Costs[RedIndex])
        {
            c.RedMin = h.Costs[RedIndex];
        }
        if (c.BlueMax < h.Costs[BlueIndex])
        {
            c.BlueMax = h.Costs[BlueIndex];
        }
        if (c.BlueMin > h.Costs[BlueIndex])
        {
            c.BlueMin = h.Costs[BlueIndex];
        }
    }

    private static void ComputeHistogramCost(Vp8LHistogram h)
    {
        for (int i = 0; i < 5; ++i)
        {
            Span<uint> population = Population(h, i);
            h.Costs[i] = PopulationCost(population, population.Length, out h.TrivialSymbol[i], out h.IsUsed[i]);
        }
        h.BitCost = h.Costs[LiteralIndex] + h.Costs[RedIndex] + h.Costs[BlueIndex] + h.Costs[AlphaIndex] + h.Costs[DistanceIndex];
    }

    private static int GetBinIdForEntropy(ulong min, ulong max, ulong val)
    {
        ulong range = max - min;
        if (range > 0)
        {
            ulong delta = val - min;
            return (int)((NumPartitions - 1e-6) * delta / range);
        }
        return 0;
    }

    private static int GetHistoBinIndex(Vp8LHistogram h, in DominantCostRange c, bool lowEffort)
    {
        int binId = GetBinIdForEntropy(c.LiteralMin, c.LiteralMax, h.Costs[LiteralIndex]);
        if (!lowEffort)
        {
            binId = binId * NumPartitions + GetBinIdForEntropy(c.RedMin, c.RedMax, h.Costs[RedIndex]);
            binId = binId * NumPartitions + GetBinIdForEntropy(c.BlueMin, c.BlueMax, h.Costs[BlueIndex]);
        }
        return binId;
    }

    private static void HistogramBuild(
        int xsize,
        int histoBits,
        Vp8LBackwardRefs backwardRefs,
        Vp8LHistogramSet imageHisto,
        CancellationToken cancellationToken
    )
    {
        int x = 0,
            y = 0;
        int histoXSize = Vp8LEntropy.SubSampleSize(xsize, histoBits);
        imageHisto.Clear();
        Vp8LHistogram?[] histograms = imageHisto.Histograms;
        var cadence = new Vp8LPixelCadence();
        foreach (ref readonly PixOrCopy v in backwardRefs.AsSpan())
        {
            cadence.Check((long)y * xsize + x, cancellationToken);
            int ix = (y >> histoBits) * histoXSize + (x >> histoBits);
            HistogramAddSinglePixOrCopy(histograms[ix]!, v, null, 0);
            x += v.Len;
            while (x >= xsize)
            {
                x -= xsize;
                ++y;
            }
        }
    }

    private static void HistogramCopyAndAnalyze(
        Vp8LHistogramSet origHisto,
        Vp8LHistogramSet imageHisto,
        CancellationToken cancellationToken
    )
    {
        Vp8LHistogram?[] origHistograms = origHisto.Histograms;
        Vp8LHistogram?[] histograms = imageHisto.Histograms;
        imageHisto.Size = 0;
        for (int i = 0; i < origHisto.MaxSize; ++i)
        {
            CheckIteration(i, cancellationToken);
            Vp8LHistogram histo = origHistograms[i]!;
            ComputeHistogramCost(histo);
            // Tiles with no information (skipped by LZ77) get no histogram; the first one is always used.
            if (
                !histo.IsUsed[LiteralIndex]
                && !histo.IsUsed[RedIndex]
                && !histo.IsUsed[BlueIndex]
                && !histo.IsUsed[AlphaIndex]
                && !histo.IsUsed[DistanceIndex]
            )
            {
                origHistograms[i] = null;
            }
            else
            {
                HistogramCopy(histo, histograms[imageHisto.Size]!);
                ++imageHisto.Size;
            }
        }
    }

    private static void HistogramAnalyzeEntropyBin(Vp8LHistogramSet imageHisto, bool lowEffort)
    {
        Vp8LHistogram?[] histograms = imageHisto.Histograms;
        int histoSize = imageHisto.Size;
        var costRange = new DominantCostRange
        {
            LiteralMax = 0,
            LiteralMin = ulong.MaxValue,
            RedMax = 0,
            RedMin = ulong.MaxValue,
            BlueMax = 0,
            BlueMin = ulong.MaxValue,
        };
        for (int i = 0; i < histoSize; ++i)
        {
            UpdateDominantCostRange(histograms[i]!, ref costRange);
        }
        for (int i = 0; i < histoSize; ++i)
        {
            histograms[i]!.BinId = (ushort)GetHistoBinIndex(histograms[i]!, costRange, lowEffort);
        }
    }

    // Merges histograms of the same bin when it pays. 'curCombo' is a scratch histogram that gets swapped into the set
    // on a successful merge (HistogramSwap), the displaced slot becoming the scratch one.
    private static void HistogramCombineEntropyBin(
        Vp8LHistogramSet imageHisto,
        Vp8LHistogram curCombo,
        int numBins,
        int combineCostFactor,
        bool lowEffort,
        CancellationToken cancellationToken
    )
    {
        Vp8LHistogram?[] histograms = imageHisto.Histograms;
        Span<short> binFirst = stackalloc short[BinSize];
        Span<ushort> binNumCombineFailures = stackalloc ushort[BinSize];
        for (int idx = 0; idx < numBins; ++idx)
        {
            binFirst[idx] = -1;
            binNumCombineFailures[idx] = 0;
        }
        long iteration = 0;
        for (int idx = 0; idx < imageHisto.Size; )
        {
            CheckIteration(iteration++, cancellationToken);
            int binId = histograms[idx]!.BinId;
            int first = binFirst[binId];
            if (first == -1)
            {
                binFirst[binId] = (short)idx;
                ++idx;
            }
            else if (lowEffort)
            {
                HistogramAdd(histograms[idx]!, histograms[first]!, histograms[first]!);
                imageHisto.RemoveHistogram(idx);
            }
            else
            {
                ulong bitCost = histograms[idx]!.BitCost;
                long bitCostThresh = -Vp8LEntropy.DivRound((long)bitCost * combineCostFactor, 100);
                if (HistogramAddEval(histograms[first]!, histograms[idx]!, curCombo, bitCostThresh))
                {
                    const int MaxCombineFailures = 32;
                    // Merge only if the combo is trivial or both candidates are already non-trivial; after too many
                    // failures, merge anyway to keep the header small.
                    bool tryCombine =
                        curCombo.TrivialSymbol[RedIndex] != Vp8LEntropy.NonTrivialSym
                        && curCombo.TrivialSymbol[BlueIndex] != Vp8LEntropy.NonTrivialSym
                        && curCombo.TrivialSymbol[AlphaIndex] != Vp8LEntropy.NonTrivialSym;
                    if (!tryCombine)
                    {
                        Vp8LHistogram hIdx = histograms[idx]!;
                        Vp8LHistogram hFirst = histograms[first]!;
                        tryCombine =
                            hIdx.TrivialSymbol[RedIndex] == Vp8LEntropy.NonTrivialSym
                            || hIdx.TrivialSymbol[BlueIndex] == Vp8LEntropy.NonTrivialSym
                            || hIdx.TrivialSymbol[AlphaIndex] == Vp8LEntropy.NonTrivialSym;
                        tryCombine &=
                            hFirst.TrivialSymbol[RedIndex] == Vp8LEntropy.NonTrivialSym
                            || hFirst.TrivialSymbol[BlueIndex] == Vp8LEntropy.NonTrivialSym
                            || hFirst.TrivialSymbol[AlphaIndex] == Vp8LEntropy.NonTrivialSym;
                    }
                    if (tryCombine || binNumCombineFailures[binId] >= MaxCombineFailures)
                    {
                        (curCombo, histograms[first]) = (histograms[first]!, curCombo);
                        imageHisto.RemoveHistogram(idx);
                    }
                    else
                    {
                        ++binNumCombineFailures[binId];
                        ++idx;
                    }
                }
                else
                {
                    ++idx;
                }
            }
        }
        if (lowEffort)
        {
            for (int idx = 0; idx < imageHisto.Size; ++idx)
            {
                ComputeHistogramCost(histograms[idx]!);
            }
        }
    }

    // Lehmer generator, multiplier 48271, modulo 2^31 - 1 (MyRand).
    private static uint MyRand(ref uint seed)
    {
        seed = (uint)(((ulong)seed * 48271u) % 2147483647u);
        return seed;
    }

    [System.Runtime.CompilerServices.InlineArray(5)]
    private struct PairCosts
    {
        private ulong element0;
    }

    // A pair of histograms; a negative Idx1 means the pair is out of date.
    private struct HistogramPair
    {
        public int Idx1;
        public int Idx2;
        public long CostDiff;
        public ulong CostCombo;
        public PairCosts Costs;
    }

    private sealed class HistoQueue
    {
        // One slot more than MaxSize, as libwebp allocates it.
        public readonly HistogramPair[] Queue;
        public int Size;
        public readonly int MaxSize;

        public HistoQueue(int maxSize)
        {
            MaxSize = maxSize;
            Queue = new HistogramPair[maxSize + 1];
        }

        public void PopPair(int index)
        {
            Queue[index] = Queue[Size - 1];
            --Size;
        }

        public void UpdateHead(int index)
        {
            if (Queue[index].CostDiff < Queue[0].CostDiff)
            {
                (Queue[0], Queue[index]) = (Queue[index], Queue[0]);
            }
        }
    }

    private static void HistoQueueFixPair(int badId, int goodId, ref HistogramPair pair)
    {
        if (pair.Idx1 == badId)
        {
            pair.Idx1 = goodId;
        }
        if (pair.Idx2 == badId)
        {
            pair.Idx2 = goodId;
        }
        if (pair.Idx1 > pair.Idx2)
        {
            (pair.Idx1, pair.Idx2) = (pair.Idx2, pair.Idx1);
        }
    }

    private static bool HistoQueueUpdatePair(Vp8LHistogram h1, Vp8LHistogram h2, long costThreshold, ref HistogramPair pair)
    {
        long sumCost = (long)(h1.BitCost + h2.BitCost);
        SaturateAdd((ulong)sumCost, ref costThreshold);
        if (!GetCombinedHistogramEntropy(h1, h2, costThreshold, out pair.CostCombo, pair.Costs))
        {
            return false;
        }
        pair.CostDiff = (long)pair.CostCombo - sumCost;
        return true;
    }

    // Queues the pair if its cost is below 'threshold' (a negative entropy); returns that cost, or 0.
    private static long HistoQueuePush(HistoQueue histoQueue, Vp8LHistogram?[] histograms, int idx1, int idx2, long threshold)
    {
        if (histoQueue.Size == histoQueue.MaxSize)
        {
            return 0;
        }
        if (idx1 > idx2)
        {
            (idx1, idx2) = (idx2, idx1);
        }
        var pair = new HistogramPair { Idx1 = idx1, Idx2 = idx2 };
        if (!HistoQueueUpdatePair(histograms[idx1]!, histograms[idx2]!, threshold, ref pair))
        {
            return 0;
        }
        histoQueue.Queue[histoQueue.Size++] = pair;
        histoQueue.UpdateHead(histoQueue.Size - 1);
        return pair.CostDiff;
    }

    private static void HistogramCombineGreedy(Vp8LHistogramSet imageHisto, CancellationToken cancellationToken)
    {
        int imageHistoSize = imageHisto.Size;
        Vp8LHistogram?[] histograms = imageHisto.Histograms;
        var histoQueue = new HistoQueue(imageHistoSize * imageHistoSize);
        for (int i = 0; i < imageHistoSize; ++i)
        {
            CheckIteration(i, cancellationToken);
            for (int j = i + 1; j < imageHistoSize; ++j)
            {
                HistoQueuePush(histoQueue, histograms, i, j, 0);
            }
        }
        long iteration = 0;
        while (histoQueue.Size > 0)
        {
            CheckIteration(iteration++, cancellationToken);
            int idx1 = histoQueue.Queue[0].Idx1;
            int idx2 = histoQueue.Queue[0].Idx2;
            HistogramAdd(histograms[idx2]!, histograms[idx1]!, histograms[idx1]!);
            UpdateHistogramCost(histoQueue.Queue[0].CostCombo, histoQueue.Queue[0].Costs, histograms[idx1]!);
            imageHisto.RemoveHistogram(idx2);
            for (int i = 0; i < histoQueue.Size; )
            {
                ref HistogramPair p = ref histoQueue.Queue[i];
                if (p.Idx1 == idx1 || p.Idx2 == idx1 || p.Idx1 == idx2 || p.Idx2 == idx2)
                {
                    histoQueue.PopPair(i);
                }
                else
                {
                    HistoQueueFixPair(imageHisto.Size, idx2, ref p);
                    histoQueue.UpdateHead(i);
                    ++i;
                }
            }
            for (int i = 0; i < imageHisto.Size; ++i)
            {
                if (i == idx1)
                {
                    continue;
                }
                HistoQueuePush(histoQueue, imageHisto.Histograms, idx1, i, 0);
            }
        }
    }

    // Returns whether a greedy pass should follow.
    private static bool HistogramCombineStochastic(
        Vp8LHistogramSet imageHisto,
        int minClusterSize,
        CancellationToken cancellationToken
    )
    {
        uint seed = 1;
        int triesWithNoSuccess = 0;
        int outerIters = imageHisto.Size;
        int numTriesNoSuccess = outerIters / 2;
        Vp8LHistogram?[] histograms = imageHisto.Histograms;
        const int HistoQueueSize = 9;
        if (imageHisto.Size < minClusterSize)
        {
            return true;
        }
        var histoQueue = new HistoQueue(HistoQueueSize);
        for (
            int iter = 0;
            iter < outerIters && imageHisto.Size >= minClusterSize && ++triesWithNoSuccess < numTriesNoSuccess;
            ++iter
        )
        {
            CheckIteration(iter, cancellationToken);
            long bestCost = histoQueue.Size == 0 ? 0 : histoQueue.Queue[0].CostDiff;
            uint randRange = (uint)((imageHisto.Size - 1) * imageHisto.Size);
            int numTries = imageHisto.Size / 2;
            for (int j = 0; imageHisto.Size >= 2 && j < numTries; ++j)
            {
                uint tmp = MyRand(ref seed) % randRange;
                uint idx1 = tmp / (uint)(imageHisto.Size - 1);
                uint idx2 = tmp % (uint)(imageHisto.Size - 1);
                if (idx2 >= idx1)
                {
                    ++idx2;
                }
                long currCost = HistoQueuePush(histoQueue, histograms, (int)idx1, (int)idx2, bestCost);
                if (currCost < 0)
                {
                    bestCost = currCost;
                    if (histoQueue.Size == histoQueue.MaxSize)
                    {
                        break;
                    }
                }
            }
            if (histoQueue.Size == 0)
            {
                continue;
            }
            int bestIdx1 = histoQueue.Queue[0].Idx1;
            int bestIdx2 = histoQueue.Queue[0].Idx2;
            HistogramAdd(histograms[bestIdx2]!, histograms[bestIdx1]!, histograms[bestIdx1]!);
            UpdateHistogramCost(histoQueue.Queue[0].CostCombo, histoQueue.Queue[0].Costs, histograms[bestIdx1]!);
            imageHisto.RemoveHistogram(bestIdx2);
            for (int j = 0; j < histoQueue.Size; )
            {
                ref HistogramPair p = ref histoQueue.Queue[j];
                bool isIdx1Best = p.Idx1 == bestIdx1 || p.Idx1 == bestIdx2;
                bool isIdx2Best = p.Idx2 == bestIdx1 || p.Idx2 == bestIdx2;
                // A random pick can duplicate the front pair.
                if (isIdx1Best && isIdx2Best)
                {
                    histoQueue.PopPair(j);
                    continue;
                }
                if (isIdx1Best || isIdx2Best)
                {
                    HistoQueueFixPair(bestIdx2, bestIdx1, ref p);
                    if (!HistoQueueUpdatePair(histograms[p.Idx1]!, histograms[p.Idx2]!, 0, ref p))
                    {
                        histoQueue.PopPair(j);
                        continue;
                    }
                }
                HistoQueueFixPair(imageHisto.Size, bestIdx2, ref p);
                histoQueue.UpdateHead(j);
                ++j;
            }
            triesWithNoSuccess = 0;
        }
        return imageHisto.Size <= minClusterSize;
    }

    // Maps each input histogram to its best cluster, then rebuilds the clusters from the inputs; out's BitCost must be
    // current on entry.
    private static void HistogramRemap(
        Vp8LHistogramSet input,
        Vp8LHistogramSet output,
        Span<uint> symbols,
        CancellationToken cancellationToken
    )
    {
        Vp8LHistogram?[] inHisto = input.Histograms;
        Vp8LHistogram?[] outHisto = output.Histograms;
        int inSize = output.MaxSize;
        int outSize = output.Size;
        if (outSize > 1)
        {
            for (int i = 0; i < inSize; ++i)
            {
                CheckIteration(i, cancellationToken);
                int bestOut = 0;
                long bestBits = Vp8LEntropy.Int64Max;
                if (inHisto[i] == null)
                {
                    // Arbitrarily the previous value, to help later LZ77.
                    symbols[i] = symbols[i - 1];
                    continue;
                }
                for (int k = 0; k < outSize; ++k)
                {
                    if (HistogramAddThresh(outHisto[k]!, inHisto[i]!, bestBits, out long curBits))
                    {
                        bestBits = curBits;
                        bestOut = k;
                    }
                }
                symbols[i] = (uint)bestOut;
            }
        }
        else
        {
            for (int i = 0; i < inSize; ++i)
            {
                symbols[i] = 0;
            }
        }

        output.Clear();
        output.Size = outSize;
        for (int i = 0; i < inSize; ++i)
        {
            CheckIteration(i, cancellationToken);
            if (inHisto[i] == null)
            {
                continue;
            }
            int idx = (int)symbols[i];
            HistogramAdd(inHisto[i]!, outHisto[idx]!, outHisto[idx]!);
        }
    }

    private static int GetCombineCostFactor(int histoSize, int quality)
    {
        int combineCostFactor = 16;
        if (quality < 90)
        {
            if (histoSize > 256)
            {
                combineCostFactor /= 2;
            }
            if (histoSize > 512)
            {
                combineCostFactor /= 2;
            }
            if (histoSize > 1024)
            {
                combineCostFactor /= 2;
            }
            if (quality <= 50)
            {
                combineCostFactor /= 2;
            }
        }
        return combineCostFactor;
    }

    // Every iteration, not a few of many: one goes through whole histograms, and one of HistogramRemap's through all the
    // clusters, which can take a millisecond.
    private static void CheckIteration(long iteration, CancellationToken cancellationToken) =>
        WebPCheckpoints.Check(WebPCheckpoint.EncodePixels, iteration, cancellationToken);

    // VP8LGetHistoImageSymbols. On return every slot of imageHisto is its own histogram again (HistogramRemap clears the
    // set, which re-points each slot at its own storage), so no slot aliases another or tmpHisto.
    public static void GetHistoImageSymbols(
        int xsize,
        int ysize,
        Vp8LBackwardRefs refs,
        int quality,
        bool lowEffort,
        int histogramBits,
        int cacheBits,
        Vp8LHistogramSet imageHisto,
        Vp8LHistogram tmpHisto,
        Span<uint> histogramSymbols,
        CancellationToken cancellationToken
    )
    {
        int histoXSize = histogramBits != 0 ? Vp8LEntropy.SubSampleSize(xsize, histogramBits) : 1;
        int histoYSize = histogramBits != 0 ? Vp8LEntropy.SubSampleSize(ysize, histogramBits) : 1;
        int imageHistoRawSize = histoXSize * histoYSize;
        var origHisto = new Vp8LHistogramSet(imageHistoRawSize, cacheBits);
        // No bin partition for few histograms (the bin map would be sparse) or at quality 100.
        int entropyCombineNumBins = lowEffort ? NumPartitions : BinSize;

        HistogramBuild(xsize, histogramBits, refs, origHisto, cancellationToken);
        HistogramCopyAndAnalyze(origHisto, imageHisto, cancellationToken);
        bool entropyCombine = imageHisto.Size > entropyCombineNumBins * 2 && quality < 100;

        if (entropyCombine)
        {
            int combineCostFactor = GetCombineCostFactor(imageHistoRawSize, quality);
            HistogramAnalyzeEntropyBin(imageHisto, lowEffort);
            HistogramCombineEntropyBin(
                imageHisto,
                tmpHisto,
                entropyCombineNumBins,
                combineCostFactor,
                lowEffort,
                cancellationToken
            );
        }

        if (!lowEffort || !entropyCombine)
        {
            // Cubic ramp between 1 and MaxHistoGreedy.
            int thresholdSize = (int)(
                1 + Vp8LEntropy.DivRound(quality * quality * quality * (MaxHistoGreedy - 1), 100 * 100 * 100)
            );
            if (HistogramCombineStochastic(imageHisto, thresholdSize, cancellationToken))
            {
                HistogramCombineGreedy(imageHisto, cancellationToken);
            }
        }

        HistogramRemap(origHisto, imageHisto, histogramSymbols, cancellationToken);
    }
}

// A fixed-capacity set of histograms (VP8LHistogramSet). Each slot owns a histogram, but a slot can temporarily hold
// another one (HistogramSwap, HistogramSetRemoveHistogram) until Clear re-points every slot at its own.
internal sealed class Vp8LHistogramSet
{
    private readonly Vp8LHistogram[] owned;
    internal readonly Vp8LHistogram?[] Histograms;

    public Vp8LHistogramSet(int size, int cacheBits)
    {
        owned = new Vp8LHistogram[size];
        Histograms = new Vp8LHistogram?[size];
        for (int i = 0; i < size; ++i)
        {
            owned[i] = new Vp8LHistogram(cacheBits);
            Histograms[i] = owned[i];
        }
        MaxSize = size;
        Size = size;
    }

    public int Size { get; internal set; }

    public int MaxSize { get; }

    public Vp8LHistogram this[int index] => Histograms[index]!;

    // VP8LHistogramSetClear: the cache bits come from whatever slot 0 holds, as in C.
    public void Clear()
    {
        int cacheBits = Histograms[0]!.PaletteCodeBits;
        for (int i = 0; i < MaxSize; ++i)
        {
            Vp8LHistogram h = owned[i];
            h.PaletteCodeBits = cacheBits;
            h.ZeroAll();
            Histograms[i] = h;
        }
        Size = MaxSize;
    }

    // HistogramSetRemoveHistogram: the last slot moves into 'i' and also stays where it was, past Size.
    internal void RemoveHistogram(int i)
    {
        Histograms[i] = Histograms[Size - 1];
        --Size;
    }
}

// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/ac_context.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Modular;

namespace Darkraise.Imaging.Codecs.JpegXl.VarDct;

// BlockCtxMap and its reader (entropy_coder.cc's DecodeBlockCtxMap): a block's context from its channel, order kind,
// quantisation field and DC bucket, and the contexts of its non-zero count and coefficients.
internal sealed class JxlBlockContextMap
{
    public const int NonZeroBuckets = 37;
    public const int ZeroDensityContextCount = 458;
    public const int ZeroDensityContextLimit = 474;

    private static readonly JxlU32 DcThreshold0 = JxlU32.BitsOffset(4, 0);
    private static readonly JxlU32 DcThreshold1 = JxlU32.BitsOffset(8, 16);
    private static readonly JxlU32 DcThreshold2 = JxlU32.BitsOffset(16, 272);
    private static readonly JxlU32 DcThreshold3 = JxlU32.BitsOffset(32, 65808);
    private static readonly JxlU32 QfThreshold0 = JxlU32.BitsOffset(2, 0);
    private static readonly JxlU32 QfThreshold1 = JxlU32.BitsOffset(3, 4);
    private static readonly JxlU32 QfThreshold2 = JxlU32.BitsOffset(5, 12);
    private static readonly JxlU32 QfThreshold3 = JxlU32.BitsOffset(8, 44);

    private static ReadOnlySpan<byte> DefaultCtxMap =>
        [
            0,
            1,
            2,
            2,
            3,
            3,
            4,
            5,
            6,
            6,
            6,
            6,
            6,
            7,
            8,
            9,
            9,
            10,
            11,
            12,
            13,
            14,
            14,
            14,
            14,
            14,
            7,
            8,
            9,
            9,
            10,
            11,
            12,
            13,
            14,
            14,
            14,
            14,
            14,
        ];

    private static ReadOnlySpan<ushort> CoeffFreqContext =>
        [
            0xBAD,
            0,
            1,
            2,
            3,
            4,
            5,
            6,
            7,
            8,
            9,
            10,
            11,
            12,
            13,
            14,
            15,
            15,
            16,
            16,
            17,
            17,
            18,
            18,
            19,
            19,
            20,
            20,
            21,
            21,
            22,
            22,
            23,
            23,
            23,
            23,
            24,
            24,
            24,
            24,
            25,
            25,
            25,
            25,
            26,
            26,
            26,
            26,
            27,
            27,
            27,
            27,
            28,
            28,
            28,
            28,
            29,
            29,
            29,
            29,
            30,
            30,
            30,
            30,
        ];

    private static ReadOnlySpan<ushort> CoeffNumNonzeroContext =>
        [
            0xBAD,
            0,
            31,
            62,
            62,
            93,
            93,
            93,
            93,
            123,
            123,
            123,
            123,
            152,
            152,
            152,
            152,
            152,
            152,
            152,
            152,
            180,
            180,
            180,
            180,
            180,
            180,
            180,
            180,
            180,
            180,
            180,
            180,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
            206,
        ];

    private JxlBlockContextMap(int[][] dcThresholds, uint[] qfThresholds, byte[] ctxMap, int numCtxs, int numDcCtxs)
    {
        DcThresholds = dcThresholds;
        QfThresholds = qfThresholds;
        _ctxMap = ctxMap;
        NumCtxs = numCtxs;
        NumDcCtxs = numDcCtxs;
    }

    private readonly byte[] _ctxMap;

    public int[][] DcThresholds { get; }

    public uint[] QfThresholds { get; }

    public int NumCtxs { get; }

    public int NumDcCtxs { get; }

    public int NumAcContexts => NumCtxs * (NonZeroBuckets + ZeroDensityContextCount);

    public static JxlBlockContextMap Default =>
        new(
            [
                [],
                [],
                [],
            ],
            [],
            DefaultCtxMap.ToArray(),
            15,
            1
        );

    public static JxlBlockContextMap Read(JxlBitReader reader)
    {
        if (reader.ReadBool())
        {
            return Default;
        }

        int numDcCtxs = 1;
        var dc = new int[3][];
        for (int j = 0; j < 3; j++)
        {
            dc[j] = new int[reader.ReadBits(4)];
            numDcCtxs *= dc[j].Length + 1;
            for (int i = 0; i < dc[j].Length; i++)
            {
                uint packed = reader.ReadU32(DcThreshold0, DcThreshold1, DcThreshold2, DcThreshold3);
                dc[j][i] = (int)JxlMaTree.UnpackSigned(packed);
            }
        }

        var qf = new uint[reader.ReadBits(4)];
        for (int i = 0; i < qf.Length; i++)
        {
            qf[i] = reader.ReadU32(QfThreshold0, QfThreshold1, QfThreshold2, QfThreshold3) + 1;
        }

        if (numDcCtxs * (qf.Length + 1) > 64)
        {
            throw new MalformedFileException("A JPEG XL block context map is too big.");
        }

        var map = new byte[3 * JxlCoeffOrder.NumOrders * numDcCtxs * (qf.Length + 1)];
        int numCtxs = JxlEntropyCode.ReadContextMap(reader, map, map.Length);
        if (numCtxs > 16)
        {
            throw new MalformedFileException("A JPEG XL block context map has more than 16 contexts.");
        }

        return new JxlBlockContextMap(dc, qf, map, numCtxs, numDcCtxs);
    }

    public int Context(int dcIndex, int qf, int order, int channel)
    {
        int qfIndex = 0;
        foreach (uint t in QfThresholds)
        {
            if ((uint)qf > t)
            {
                qfIndex++;
            }
        }

        int idx = channel < 2 ? channel ^ 1 : 2;
        idx = (idx * JxlCoeffOrder.NumOrders) + order;
        idx = (idx * (QfThresholds.Length + 1)) + qfIndex;
        idx = (idx * NumDcCtxs) + dcIndex;
        return _ctxMap[idx];
    }

    public int ZeroDensityContextsOffset(int blockCtx) => (NumCtxs * NonZeroBuckets) + (ZeroDensityContextCount * blockCtx);

    public int NonZeroContext(int nonZeros, int blockCtx)
    {
        if (nonZeros >= 64)
        {
            nonZeros = 64;
        }

        int ctx = nonZeros < 8 ? nonZeros : 4 + (nonZeros / 2);
        return (ctx * NumCtxs) + blockCtx;
    }

    public static int ZeroDensityContext(int nonzerosLeft, int k, int coveredBlocks, int log2CoveredBlocks, int prev)
    {
        nonzerosLeft = (nonzerosLeft + coveredBlocks - 1) >> log2CoveredBlocks;
        k >>= log2CoveredBlocks;
        return ((CoeffNumNonzeroContext[nonzerosLeft] + CoeffFreqContext[k]) * 2) + prev;
    }
}

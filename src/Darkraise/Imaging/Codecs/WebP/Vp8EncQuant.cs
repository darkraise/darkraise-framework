// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/enc/quant_enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;

using System.Runtime.CompilerServices;

namespace Darkraise.Imaging.Codecs.WebP;

// VP8ModeScore. YAcLevels is [16][16] and UvLevels [8][16], flattened; Derr is [u/v][block 1..3].
internal sealed class Vp8ModeScore
{
    public long D;
    public long SD;
    public long H;
    public long R;
    public long Score;
    public readonly short[] YDcLevels = new short[16];
    public readonly short[] YAcLevels = new short[16 * 16];
    public readonly short[] UvLevels = new short[8 * 16];
    public int ModeI16;
    public readonly byte[] ModesI4 = new byte[16];
    public int ModeUv;
    public uint Nz;
    public readonly sbyte[] Derr = new sbyte[2 * 3];

    public void CopyFrom(Vp8ModeScore src)
    {
        D = src.D;
        SD = src.SD;
        H = src.H;
        R = src.R;
        Score = src.Score;
        src.YDcLevels.CopyTo(YDcLevels, 0);
        src.YAcLevels.CopyTo(YAcLevels, 0);
        src.UvLevels.CopyTo(UvLevels, 0);
        ModeI16 = src.ModeI16;
        src.ModesI4.CopyTo(ModesI4, 0);
        ModeUv = src.ModeUv;
        Nz = src.Nz;
        src.Derr.CopyTo(Derr, 0);
    }
}

// VP8Residual of enc/cost_enc.h.
internal ref struct Vp8Residual
{
    public int First;
    public int Last;
    public ReadOnlySpan<short> Coeffs;
    public int CoeffType;
    public Vp8EncProba Proba;
}

// Also ports enc/cost_enc.c (level costs, mode costs, residual costs and statistics), the C functions and tables of
// dsp/cost.c, and VP8FilterStrengthFromDelta of enc/filter_enc.c. DO_TRELLIS_UV is 0 in libwebp, so the chroma trellis
// branch of ReconstructUV is not ported; QualityToJPEGCompression only runs with emulate_jpeg_size.
internal static class Vp8EncQuant
{
    public const long MaxCost = 0x7fffffffffffffL;
    public const int NumBModes = 10;
    public const int NumPredModes = 4;

    private const int MidAlpha = 64;
    private const int MinAlpha = 30;
    private const int MaxAlpha = 100;
    private const double SnsToDq = 0.9;
    private const int FlatnessLimitI16 = 0;
    private const int FlatnessLimitI4 = 3;
    private const int FlatnessLimitUv = 2;
    private const int FlatnessPenalty = 140;
    private const int RdDistoMult = 256;
    private const int SharpenBits = 11;
    private const int MaxDqUv = 6;
    private const int MinDqUv = -4;
    private const int FStrengthCutoff = 2;
    private const int MaxDeltaSize = 64;
    private const int MinDelta = 0;
    private const int MaxDelta = 1;
    private const int NumNodes = MinDelta + 1 + MaxDelta;
    public const int TypeI16Ac = 0;
    public const int TypeI16Dc = 1;
    public const int TypeChromaA = 2;
    public const int TypeI4Ac = 3;
    private const int Bps = Vp8EncDsp.Bps;

    private static ReadOnlySpan<byte> BiasMatrices => [96, 110, 96, 108, 110, 115];

    private static ReadOnlySpan<byte> FreqSharpening => [0, 30, 60, 90, 30, 60, 90, 90, 60, 90, 90, 90, 90, 90, 90, 90];

    public static ReadOnlySpan<ushort> I16ModeOffsets =>
        [Vp8EncDsp.I16DC16, Vp8EncDsp.I16TM16, Vp8EncDsp.I16VE16, Vp8EncDsp.I16HE16];

    public static ReadOnlySpan<ushort> UvModeOffsets => [Vp8EncDsp.C8DC8, Vp8EncDsp.C8TM8, Vp8EncDsp.C8VE8, Vp8EncDsp.C8HE8];

    // csharpier-ignore
    private static ReadOnlySpan<ushort> I4ModeOffsets =>
    [
        Vp8EncDsp.I4DC4, Vp8EncDsp.I4TM4, Vp8EncDsp.I4VE4, Vp8EncDsp.I4HE4, Vp8EncDsp.I4RD4,
        Vp8EncDsp.I4VR4, Vp8EncDsp.I4LD4, Vp8EncDsp.I4VL4, Vp8EncDsp.I4HD4, Vp8EncDsp.I4HU4,
    ];

    // VP8Scan.
    // csharpier-ignore
    public static ReadOnlySpan<ushort> Scan =>
    [
        0 + 0 * Bps, 4 + 0 * Bps, 8 + 0 * Bps, 12 + 0 * Bps,
        0 + 4 * Bps, 4 + 4 * Bps, 8 + 4 * Bps, 12 + 4 * Bps,
        0 + 8 * Bps, 4 + 8 * Bps, 8 + 8 * Bps, 12 + 8 * Bps,
        0 + 12 * Bps, 4 + 12 * Bps, 8 + 12 * Bps, 12 + 12 * Bps,
    ];

    // csharpier-ignore
    private static ReadOnlySpan<ushort> ScanUv =>
    [
        0 + 0 * Bps, 4 + 0 * Bps, 0 + 4 * Bps, 4 + 4 * Bps,
        8 + 0 * Bps, 12 + 0 * Bps, 8 + 4 * Bps, 12 + 4 * Bps,
    ];

    private static ReadOnlySpan<ushort> WeightY => [38, 32, 20, 9, 32, 28, 17, 7, 20, 17, 10, 4, 9, 7, 4, 2];

    private static ReadOnlySpan<ushort> WeightTrellis => [30, 27, 19, 11, 27, 24, 17, 10, 19, 17, 12, 8, 11, 10, 8, 6];

    public static ReadOnlySpan<ushort> FixedCostsUv => [302, 984, 439, 642];

    public static ReadOnlySpan<ushort> FixedCostsI16 => [663, 919, 872, 919];

    private static int Clip(int v, int m, int mm) =>
        v < m ? m
        : v > mm ? mm
        : v;

    //------------------------------------------------------------------------------
    // Quantization matrices

    // Returns the average quantizer.
    private static int ExpandMatrix(Vp8Matrix m, int type)
    {
        int i,
            sum;
        for (i = 0; i < 2; ++i)
        {
            int isAcCoeff = i > 0 ? 1 : 0;
            int bias = BiasMatrices[type * 2 + isAcCoeff];
            m.IQ[i] = (ushort)((1 << Vp8EncDsp.QFix) / m.Q[i]);
            m.Bias[i] = (uint)(bias << (Vp8EncDsp.QFix - 8));
            m.ZThresh[i] = ((1u << Vp8EncDsp.QFix) - 1 - m.Bias[i]) / m.IQ[i];
        }
        for (i = 2; i < 16; ++i)
        {
            m.Q[i] = m.Q[1];
            m.IQ[i] = m.IQ[1];
            m.Bias[i] = m.Bias[1];
            m.ZThresh[i] = m.ZThresh[1];
        }
        for (sum = 0, i = 0; i < 16; ++i)
        {
            if (type == 0)
            {
                m.Sharpen[i] = (ushort)((FreqSharpening[i] * m.Q[i]) >> SharpenBits);
            }
            else
            {
                m.Sharpen[i] = 0;
            }
            sum += m.Q[i];
        }
        return (sum + 8) >> 4;
    }

    private static int CheckLambdaValue(int v) => v < 1 ? 1 : v;

    private static void SetupMatrices(Vp8EncContext enc)
    {
        int tlambdaScale = enc.Method >= 4 ? enc.SnsStrength : 0;
        int numSegments = enc.SegmentHdr.NumSegments;
        ReadOnlySpan<byte> dcTable = Vp8Tables.DcTable;
        ReadOnlySpan<ushort> acTable = Vp8Tables.AcTable;
        for (int i = 0; i < numSegments; ++i)
        {
            Vp8SegmentInfo m = enc.Dqm[i];
            int q = m.Quant;
            m.Y1.Q[0] = dcTable[Clip(q + enc.DqY1Dc, 0, 127)];
            m.Y1.Q[1] = acTable[Clip(q, 0, 127)];

            m.Y2.Q[0] = (ushort)(dcTable[Clip(q + enc.DqY2Dc, 0, 127)] * 2);
            m.Y2.Q[1] = AcTable2[Clip(q + enc.DqY2Ac, 0, 127)];

            m.Uv.Q[0] = dcTable[Clip(q + enc.DqUvDc, 0, 117)];
            m.Uv.Q[1] = acTable[Clip(q + enc.DqUvAc, 0, 127)];

            int qI4 = ExpandMatrix(m.Y1, 0);
            int qI16 = ExpandMatrix(m.Y2, 1);
            int qUv = ExpandMatrix(m.Uv, 2);

            m.LambdaI4 = (3 * qI4 * qI4) >> 7;
            m.LambdaI16 = 3 * qI16 * qI16;
            m.LambdaUv = (3 * qUv * qUv) >> 6;
            m.LambdaMode = (1 * qI4 * qI4) >> 7;
            m.LambdaTrellisI4 = (7 * qI4 * qI4) >> 3;
            m.LambdaTrellisI16 = (qI16 * qI16) >> 2;
            m.LambdaTrellisUv = (qUv * qUv) << 1;
            m.TLambda = (tlambdaScale * qI4) >> 5;

            m.LambdaI4 = CheckLambdaValue(m.LambdaI4);
            m.LambdaI16 = CheckLambdaValue(m.LambdaI16);
            m.LambdaUv = CheckLambdaValue(m.LambdaUv);
            m.LambdaMode = CheckLambdaValue(m.LambdaMode);
            m.LambdaTrellisI4 = CheckLambdaValue(m.LambdaTrellisI4);
            m.LambdaTrellisI16 = CheckLambdaValue(m.LambdaTrellisI16);
            m.LambdaTrellisUv = CheckLambdaValue(m.LambdaTrellisUv);
            m.TLambda = CheckLambdaValue(m.TLambda);

            m.MinDisto = 20 * m.Y1.Q[0];
            m.MaxEdge = 0;

            m.I4Penalty = 1000 * qI4 * qI4;
        }
    }

    // VP8FilterStrengthFromDelta of enc/filter_enc.c.
    public static int FilterStrengthFromDelta(int sharpness, int delta)
    {
        int pos = delta < MaxDeltaSize ? delta : MaxDeltaSize - 1;
        return LevelsFromDeltaTable[sharpness * MaxDeltaSize + pos];
    }

    private static void SetupFilterStrength(Vp8EncContext enc)
    {
        int level0 = 5 * enc.FilterStrength;
        for (int i = 0; i < Vp8EncContext.NumMbSegments; ++i)
        {
            Vp8SegmentInfo m = enc.Dqm[i];
            int qstep = Vp8Tables.AcTable[Clip(m.Quant, 0, 127)] >> 2;
            int baseStrength = FilterStrengthFromDelta(enc.FilterHdr.Sharpness, qstep);
            int f = baseStrength * level0 / (256 + m.Beta);
            m.FStrength =
                f < FStrengthCutoff ? 0
                : f > 63 ? 63
                : f;
        }
        enc.FilterHdr.Level = enc.Dqm[0].FStrength;
        enc.FilterHdr.Simple = enc.FilterType == 0;
        enc.FilterHdr.Sharpness = enc.FilterSharpness;
    }

    private static double QualityToCompression(double c)
    {
        double linearC = c < 0.75 ? c * (2.0 / 3.0) : 2.0 * c - 1.0;
        return WebPMath.Pow(linearC, 1 / 3.0);
    }

    private static double QualityToJpegCompression(double c, double alpha)
    {
        const double amin = 0.30;
        const double amax = 0.85;
        const double expMin = 0.4;
        const double expMax = 0.9;
        const double slope = (expMin - expMax) / (amax - amin);
        double expn =
            alpha > amax ? expMin
            : alpha < amin ? expMax
            : expMax + slope * (alpha - amin);
        return WebPMath.Pow(c, expn);
    }

    private static bool SegmentsAreEquivalent(Vp8SegmentInfo s1, Vp8SegmentInfo s2) =>
        s1.Quant == s2.Quant && s1.FStrength == s2.FStrength;

    private static void SimplifySegments(Vp8EncContext enc)
    {
        Span<int> map = [0, 1, 2, 3];
        int numSegments =
            enc.SegmentHdr.NumSegments < Vp8EncContext.NumMbSegments ? enc.SegmentHdr.NumSegments : Vp8EncContext.NumMbSegments;
        int numFinalSegments = 1;
        for (int s1 = 1; s1 < numSegments; ++s1)
        {
            Vp8SegmentInfo segment1 = enc.Dqm[s1];
            bool found = false;
            int s2;
            for (s2 = 0; s2 < numFinalSegments; ++s2)
            {
                if (SegmentsAreEquivalent(segment1, enc.Dqm[s2]))
                {
                    found = true;
                    break;
                }
            }
            map[s1] = s2;
            if (!found)
            {
                if (numFinalSegments != s1)
                {
                    enc.Dqm[numFinalSegments].CopyFrom(enc.Dqm[s1]);
                }
                ++numFinalSegments;
            }
        }
        if (numFinalSegments < numSegments)
        {
            int i = enc.MbW * enc.MbH;
            while (i-- > 0)
            {
                enc.MbInfo[i].Segment = (byte)map[enc.MbInfo[i].Segment];
            }
            enc.SegmentHdr.NumSegments = numFinalSegments;
            for (i = numFinalSegments; i < numSegments; ++i)
            {
                enc.Dqm[i].CopyFrom(enc.Dqm[numFinalSegments - 1]);
            }
        }
    }

    // VP8SetSegmentParams.
    public static void SetSegmentParams(Vp8EncContext enc, float quality)
    {
        int numSegments = enc.SegmentHdr.NumSegments;
        double amp = SnsToDq * enc.SnsStrength / 100.0 / 128.0;
        double q = quality / 100.0;
        double cBase = enc.EmulateJpegSize ? QualityToJpegCompression(q, enc.Alpha / 255.0) : QualityToCompression(q);
        for (int i = 0; i < numSegments; ++i)
        {
            double expn = 1.0 - amp * enc.Dqm[i].Alpha;
            double c = WebPMath.Pow(cBase, expn);
            int qi = (int)(127.0 * (1.0 - c));
            enc.Dqm[i].Quant = Clip(qi, 0, 127);
        }

        enc.BaseQuant = enc.Dqm[0].Quant;

        for (int i = numSegments; i < Vp8EncContext.NumMbSegments; ++i)
        {
            enc.Dqm[i].Quant = enc.BaseQuant;
        }

        int dqUvAc = (enc.UvAlpha - MidAlpha) * (MaxDqUv - MinDqUv) / (MaxAlpha - MinAlpha);
        dqUvAc = dqUvAc * enc.SnsStrength / 100;
        dqUvAc = Clip(dqUvAc, MinDqUv, MaxDqUv);
        int dqUvDc = -4 * enc.SnsStrength / 100;
        dqUvDc = Clip(dqUvDc, -15, 15);

        enc.DqY1Dc = 0;
        enc.DqY2Dc = 0;
        enc.DqY2Ac = 0;
        enc.DqUvDc = dqUvDc;
        enc.DqUvAc = dqUvAc;

        SetupFilterStrength(enc);

        if (numSegments > 1)
        {
            SimplifySegments(enc);
        }

        SetupMatrices(enc);
    }

    //------------------------------------------------------------------------------
    // Predictions

    // VP8MakeLuma16Preds.
    public static void MakeLuma16Preds(Vp8EncIterator it)
    {
        byte[]? left = it.X != 0 ? it.Left : null;
        byte[]? top = it.Y != 0 ? it.YTop : null;
        Vp8EncDsp.EncPredLuma16(it.YuvP, left, Vp8EncIterator.YLeftOffset, top, it.YTopOffset);
    }

    // VP8MakeChroma8Preds.
    public static void MakeChroma8Preds(Vp8EncIterator it)
    {
        byte[]? left = it.X != 0 ? it.Left : null;
        byte[]? top = it.Y != 0 ? it.UvTop : null;
        Vp8EncDsp.EncPredChroma8(it.YuvP, left, Vp8EncIterator.ULeftOffset, top, it.UvTopOffset);
    }

    private static void MakeIntra4Preds(Vp8EncIterator it) => Vp8EncDsp.EncPredLuma4(it.YuvP, it.I4Boundary, it.I4Top);

    //------------------------------------------------------------------------------
    // Scores

    private static void InitScore(Vp8ModeScore rd)
    {
        rd.D = 0;
        rd.SD = 0;
        rd.R = 0;
        rd.H = 0;
        rd.Nz = 0;
        rd.Score = MaxCost;
    }

    private static void CopyScore(Vp8ModeScore dst, Vp8ModeScore src)
    {
        dst.D = src.D;
        dst.SD = src.SD;
        dst.R = src.R;
        dst.H = src.H;
        dst.Nz = src.Nz;
        dst.Score = src.Score;
    }

    private static void AddScore(Vp8ModeScore dst, Vp8ModeScore src)
    {
        dst.D += src.D;
        dst.SD += src.SD;
        dst.R += src.R;
        dst.H += src.H;
        dst.Nz |= src.Nz;
        dst.Score += src.Score;
    }

    private static void SetRDScore(int lambda, Vp8ModeScore rd) =>
        rd.Score = (rd.R + rd.H) * lambda + RdDistoMult * (rd.D + rd.SD);

    private static long RDScoreTrellis(int lambda, long rate, long distortion) => rate * lambda + RdDistoMult * distortion;

    private static int Mult8B(int a, int b) => (a * b + 128) >> 8;

    // IsFlat_C and IsFlatSource16 of dsp/quant.h.
    private static bool IsFlat(ReadOnlySpan<short> levels, int numBlocks, int thresh)
    {
        int score = 0;
        while (numBlocks-- > 0)
        {
            score += BitOperations.PopCount(Vp8EncDsp.NonZero(levels) & 0xFFFE);
            if (score > thresh)
            {
                return false;
            }
            levels = levels[16..];
        }
        return true;
    }

    private static bool IsFlatSource16(ReadOnlySpan<byte> src)
    {
        byte v = src[0];
        for (int i = 0; i < 16; ++i)
        {
            for (int k = 0; k < 16; ++k)
            {
                if (src[i * Bps + k] != v)
                {
                    return false;
                }
            }
        }
        return true;
    }

    //------------------------------------------------------------------------------
    // Trellis quantization

    private struct Node
    {
        public sbyte Prev;
        public sbyte Sign;
        public short Level;
    }

    private struct ScoreState
    {
        public long Score;
        public int Costs;
    }

    private static int TrellisQuantizeBlock(
        Vp8EncContext enc,
        Span<short> input,
        Span<short> output,
        int ctx0,
        int coeffType,
        Vp8Matrix mtx,
        int lambda
    )
    {
        Vp8EncProba proba = enc.Proba;
        byte[] probas = proba.Coeffs;
        ushort[] levelCost = proba.LevelCost;
        int[] costs = proba.RemappedCosts;
        ReadOnlySpan<byte> bands = Vp8Tables.Bands;
        ReadOnlySpan<byte> zigzag = Vp8Tables.Zigzag;
        int first = coeffType == TypeI16Ac ? 1 : 0;
        Span<Node> nodes = stackalloc Node[16 * NumNodes];
        Span<ScoreState> scoreStates = stackalloc ScoreState[2 * NumNodes];
        int ssCur = 0 * NumNodes + MinDelta;
        int ssPrev = 1 * NumNodes + MinDelta;
        Span<int> bestPath = [-1, -1, -1];
        long bestScore;
        int n,
            m,
            p,
            last;

        {
            int thresh = mtx.Q[1] * mtx.Q[1] / 4;
            int lastProba = probas[Vp8EncProba.ProbaIndex(coeffType, bands[first], ctx0)];

            last = first - 1;
            for (n = 15; n >= first; --n)
            {
                int j = zigzag[n];
                int err = input[j] * input[j];
                if (err > thresh)
                {
                    last = n;
                    break;
                }
            }
            if (last < 15)
            {
                ++last;
            }

            long cost = BitCost(0, lastProba);
            bestScore = RDScoreTrellis(lambda, cost, 0);

            for (m = -MinDelta; m <= MaxDelta; ++m)
            {
                long rate = ctx0 == 0 ? BitCost(1, lastProba) : 0;
                scoreStates[ssCur + m].Score = RDScoreTrellis(lambda, rate, 0);
                scoreStates[ssCur + m].Costs = costs[Vp8EncProba.RemappedIndex(coeffType, first, ctx0)];
            }
        }

        for (n = first; n <= last; ++n)
        {
            int j = zigzag[n];
            uint q = mtx.Q[j];
            uint iQ = mtx.IQ[j];
            const uint b = 0x00 << (Vp8EncDsp.QFix - 8);
            bool sign = input[j] < 0;
            uint coeff0 = (uint)((sign ? -input[j] : input[j]) + mtx.Sharpen[j]);
            int level0 = Vp8EncDsp.QuantDiv(coeff0, iQ, b);
            int threshLevel = Vp8EncDsp.QuantDiv(coeff0, iQ, 0x80 << (Vp8EncDsp.QFix - 8));
            if (threshLevel > Vp8EncDsp.MaxLevel)
            {
                threshLevel = Vp8EncDsp.MaxLevel;
            }
            if (level0 > Vp8EncDsp.MaxLevel)
            {
                level0 = Vp8EncDsp.MaxLevel;
            }

            (ssCur, ssPrev) = (ssPrev, ssCur);

            for (m = -MinDelta; m <= MaxDelta; ++m)
            {
                ref Node cur = ref nodes[n * NumNodes + m + MinDelta];
                int level = level0 + m;
                int ctx = level > 2 ? 2 : level;
                int band = bands[n + 1];
                long baseScore;
                long bestCurScore;
                int bestPrev;
                long cost,
                    score;

                // libwebp reads costs[16][ctx] past its map at n == 15; that pointer is never used, so -1 stands in.
                scoreStates[ssCur + m].Costs = n + 1 < 16 ? costs[Vp8EncProba.RemappedIndex(coeffType, n + 1, ctx)] : -1;
                if (level < 0 || level > threshLevel)
                {
                    scoreStates[ssCur + m].Score = MaxCost;
                    continue;
                }

                {
                    int newError = (int)(coeff0 - (uint)level * q);
                    int deltaError = (int)(WeightTrellis[j] * ((uint)(newError * newError) - coeff0 * coeff0));
                    baseScore = RDScoreTrellis(lambda, 0, deltaError);
                }

                cost = LevelCost(levelCost, scoreStates[ssPrev - MinDelta].Costs, level);
                bestCurScore = scoreStates[ssPrev - MinDelta].Score + RDScoreTrellis(lambda, cost, 0);
                bestPrev = -MinDelta;
                for (p = -MinDelta + 1; p <= MaxDelta; ++p)
                {
                    cost = LevelCost(levelCost, scoreStates[ssPrev + p].Costs, level);
                    score = scoreStates[ssPrev + p].Score + RDScoreTrellis(lambda, cost, 0);
                    if (score < bestCurScore)
                    {
                        bestCurScore = score;
                        bestPrev = p;
                    }
                }
                bestCurScore += baseScore;
                cur.Sign = (sbyte)(sign ? 1 : 0);
                cur.Level = (short)level;
                cur.Prev = (sbyte)bestPrev;
                scoreStates[ssCur + m].Score = bestCurScore;

                if (level != 0 && bestCurScore < bestScore)
                {
                    long lastPosCost = n < 15 ? BitCost(0, probas[Vp8EncProba.ProbaIndex(coeffType, band, ctx)]) : 0;
                    long lastPosScore = RDScoreTrellis(lambda, lastPosCost, 0);
                    score = bestCurScore + lastPosScore;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestPath[0] = n;
                        bestPath[1] = m;
                        bestPath[2] = bestPrev;
                    }
                }
            }
        }

        if (coeffType == TypeI16Ac)
        {
            input.Slice(1, 15).Clear();
            output.Slice(1, 15).Clear();
        }
        else
        {
            input[..16].Clear();
            output[..16].Clear();
        }
        if (bestPath[0] == -1)
        {
            return 0;
        }

        {
            int nz = 0;
            int bestNode = bestPath[1];
            n = bestPath[0];
            nodes[n * NumNodes + bestNode + MinDelta].Prev = (sbyte)bestPath[2];

            for (; n >= first; --n)
            {
                Node node = nodes[n * NumNodes + bestNode + MinDelta];
                int j = zigzag[n];
                output[n] = (short)(node.Sign != 0 ? -node.Level : node.Level);
                nz |= (ushort)node.Level;
                input[j] = (short)(output[n] * mtx.Q[j]);
                bestNode = node.Prev;
            }
            return nz != 0 ? 1 : 0;
        }
    }

    //------------------------------------------------------------------------------
    // Reconstruction

    private static int ReconstructIntra16(Vp8EncIterator it, Vp8ModeScore rd, byte[] yuvOut, int yuvOutOff, int mode)
    {
        Vp8EncContext enc = it.Enc;
        ReadOnlySpan<byte> reference = it.YuvP.AsSpan(I16ModeOffsets[mode]);
        ReadOnlySpan<byte> src = it.YuvIn.AsSpan(Vp8EncDsp.YOff);
        Vp8SegmentInfo dqm = enc.Dqm[it.Mb.Segment];
        int nz = 0;
        int n;
        Span<short> tmp = stackalloc short[16 * 16];
        Span<short> dcTmp = stackalloc short[16];
        ReadOnlySpan<ushort> scan = Scan;

        for (n = 0; n < 16; n += 2)
        {
            Vp8EncDsp.FTransform2(src[scan[n]..], reference[scan[n]..], tmp[(n * 16)..]);
        }
        Vp8EncDsp.FTransformWHT(tmp, dcTmp);
        nz |= Vp8EncDsp.QuantizeBlock(dcTmp, rd.YDcLevels, dqm.Y2) << 24;

        if (it.DoTrellis)
        {
            int x,
                y;
            it.NzToBytes();
            for (y = 0, n = 0; y < 4; ++y)
            {
                for (x = 0; x < 4; ++x, ++n)
                {
                    int ctx = it.TopNz[x] + it.LeftNz[y];
                    int nonZero = TrellisQuantizeBlock(
                        enc,
                        tmp.Slice(n * 16, 16),
                        rd.YAcLevels.AsSpan(n * 16, 16),
                        ctx,
                        TypeI16Ac,
                        dqm.Y1,
                        dqm.LambdaTrellisI16
                    );
                    it.TopNz[x] = it.LeftNz[y] = nonZero;
                    rd.YAcLevels[n * 16] = 0;
                    nz |= nonZero << n;
                }
            }
        }
        else
        {
            for (n = 0; n < 16; n += 2)
            {
                tmp[n * 16] = tmp[(n + 1) * 16] = 0;
                nz |= Vp8EncDsp.Quantize2Blocks(tmp[(n * 16)..], rd.YAcLevels.AsSpan(n * 16), dqm.Y1) << n;
            }
        }

        Vp8EncDsp.TransformWHT(dcTmp, tmp);
        for (n = 0; n < 16; n += 2)
        {
            Vp8EncDsp.ITransform(reference[scan[n]..], tmp[(n * 16)..], yuvOut.AsSpan(yuvOutOff + scan[n]), true);
        }

        return nz;
    }

    private static int ReconstructIntra4(
        Vp8EncIterator it,
        Span<short> levels,
        ReadOnlySpan<byte> src,
        Span<byte> yuvOut,
        int mode
    )
    {
        Vp8EncContext enc = it.Enc;
        ReadOnlySpan<byte> reference = it.YuvP.AsSpan(I4ModeOffsets[mode]);
        Vp8SegmentInfo dqm = enc.Dqm[it.Mb.Segment];
        int nz;
        Span<short> tmp = stackalloc short[16];

        Vp8EncDsp.FTransform(src, reference, tmp);
        if (it.DoTrellis)
        {
            int x = it.I4 & 3,
                y = it.I4 >> 2;
            int ctx = it.TopNz[x] + it.LeftNz[y];
            nz = TrellisQuantizeBlock(enc, tmp, levels, ctx, TypeI4Ac, dqm.Y1, dqm.LambdaTrellisI4);
        }
        else
        {
            nz = Vp8EncDsp.QuantizeBlock(tmp, levels, dqm.Y1);
        }
        Vp8EncDsp.ITransform(reference, tmp, yuvOut, false);
        return nz;
    }

    //------------------------------------------------------------------------------
    // DC-error diffusion

    private const int C1 = 7;
    private const int C2 = 8;
    private const int DShift = 4;
    private const int DScale = 1;

    // Quantizes as usual and returns the quantization error, already divided by DSCALE.
    private static int QuantizeSingle(ref short v, Vp8Matrix mtx)
    {
        int value = v;
        bool sign = value < 0;
        if (sign)
        {
            value = -value;
        }
        if (value > (int)mtx.ZThresh[0])
        {
            int qV = Vp8EncDsp.QuantDiv((uint)value, mtx.IQ[0], mtx.Bias[0]) * mtx.Q[0];
            int err = value - qV;
            v = (short)(sign ? -qV : qV);
            return (sign ? -err : err) >> DScale;
        }
        v = 0;
        return (sign ? -value : value) >> DScale;
    }

    private static void CorrectDCValues(Vp8EncIterator it, Vp8Matrix mtx, Span<short> tmp, Vp8ModeScore rd)
    {
        sbyte[] topDerr = it.TopDerr!;
        for (int ch = 0; ch <= 1; ++ch)
        {
            int top = (it.X * 2 + ch) * 2;
            int left = ch * 2;
            Span<short> c = tmp[(ch * 4 * 16)..];
            int err0,
                err1,
                err2,
                err3;
            c[0 * 16] += (short)((C1 * topDerr[top + 0] + C2 * it.LeftDerr[left + 0]) >> (DShift - DScale));
            err0 = QuantizeSingle(ref c[0 * 16], mtx);
            c[1 * 16] += (short)((C1 * topDerr[top + 1] + C2 * err0) >> (DShift - DScale));
            err1 = QuantizeSingle(ref c[1 * 16], mtx);
            c[2 * 16] += (short)((C1 * err0 + C2 * it.LeftDerr[left + 1]) >> (DShift - DScale));
            err2 = QuantizeSingle(ref c[2 * 16], mtx);
            c[3 * 16] += (short)((C1 * err1 + C2 * err2) >> (DShift - DScale));
            err3 = QuantizeSingle(ref c[3 * 16], mtx);
            rd.Derr[ch * 3 + 0] = (sbyte)err1;
            rd.Derr[ch * 3 + 1] = (sbyte)err2;
            rd.Derr[ch * 3 + 2] = (sbyte)err3;
        }
    }

    private static void StoreDiffusionErrors(Vp8EncIterator it, Vp8ModeScore rd)
    {
        sbyte[] topDerr = it.TopDerr!;
        for (int ch = 0; ch <= 1; ++ch)
        {
            int top = (it.X * 2 + ch) * 2;
            int left = ch * 2;
            it.LeftDerr[left + 0] = rd.Derr[ch * 3 + 0];
            it.LeftDerr[left + 1] = (sbyte)((3 * rd.Derr[ch * 3 + 2]) >> 2);
            topDerr[top + 0] = rd.Derr[ch * 3 + 1];
            topDerr[top + 1] = (sbyte)(rd.Derr[ch * 3 + 2] - it.LeftDerr[left + 1]);
        }
    }

    private static int ReconstructUv(Vp8EncIterator it, Vp8ModeScore rd, byte[] yuvOut, int yuvOutOff, int mode)
    {
        Vp8EncContext enc = it.Enc;
        ReadOnlySpan<byte> reference = it.YuvP.AsSpan(UvModeOffsets[mode]);
        ReadOnlySpan<byte> src = it.YuvIn.AsSpan(Vp8EncDsp.UOff);
        Vp8SegmentInfo dqm = enc.Dqm[it.Mb.Segment];
        int nz = 0;
        int n;
        Span<short> tmp = stackalloc short[8 * 16];
        ReadOnlySpan<ushort> scanUv = ScanUv;

        for (n = 0; n < 8; n += 2)
        {
            Vp8EncDsp.FTransform2(src[scanUv[n]..], reference[scanUv[n]..], tmp[(n * 16)..]);
        }
        if (it.TopDerr != null)
        {
            CorrectDCValues(it, dqm.Uv, tmp, rd);
        }

        for (n = 0; n < 8; n += 2)
        {
            nz |= Vp8EncDsp.Quantize2Blocks(tmp[(n * 16)..], rd.UvLevels.AsSpan(n * 16), dqm.Uv) << n;
        }

        for (n = 0; n < 8; n += 2)
        {
            Vp8EncDsp.ITransform(reference[scanUv[n]..], tmp[(n * 16)..], yuvOut.AsSpan(yuvOutOff + scanUv[n]), true);
        }
        return nz << 16;
    }

    //------------------------------------------------------------------------------
    // RD-opt decision

    private static void StoreMaxDelta(Vp8SegmentInfo dqm, ReadOnlySpan<short> dcs)
    {
        int v0 = Math.Abs((int)dcs[1]);
        int v1 = Math.Abs((int)dcs[2]);
        int v2 = Math.Abs((int)dcs[4]);
        int maxV = v1 > v0 ? v1 : v0;
        maxV = v2 > maxV ? v2 : maxV;
        if (maxV > dqm.MaxEdge)
        {
            dqm.MaxEdge = maxV;
        }
    }

    private static void SwapOut(Vp8EncIterator it) => (it.YuvOut, it.YuvOut2) = (it.YuvOut2, it.YuvOut);

    private static void PickBestIntra16(Vp8EncIterator it, Vp8ModeScore rd)
    {
        const int kNumBlocks = 16;
        Vp8SegmentInfo dqm = it.Enc.Dqm[it.Mb.Segment];
        int lambda = dqm.LambdaI16;
        int tlambda = dqm.TLambda;
        ReadOnlySpan<byte> src = it.YuvIn.AsSpan(Vp8EncDsp.YOff);
        Vp8ModeScore rdCur = it.ScoreI16;
        Vp8ModeScore rdBest = rd;
        bool isFlat = IsFlatSource16(it.YuvIn.AsSpan(Vp8EncDsp.YOff));

        rd.ModeI16 = -1;
        for (int mode = 0; mode < NumPredModes; ++mode)
        {
            byte[] tmpDst = it.YuvOut2;
            rdCur.ModeI16 = mode;

            rdCur.Nz = (uint)ReconstructIntra16(it, rdCur, tmpDst, Vp8EncDsp.YOff, mode);

            rdCur.D = Vp8EncDsp.SSE16x16(src, tmpDst.AsSpan(Vp8EncDsp.YOff));
            rdCur.SD = tlambda != 0 ? Mult8B(tlambda, Vp8EncDsp.TDisto16x16(src, tmpDst.AsSpan(Vp8EncDsp.YOff), WeightY)) : 0;
            rdCur.H = FixedCostsI16[mode];
            rdCur.R = GetCostLuma16(it, rdCur);
            if (isFlat)
            {
                isFlat = IsFlat(rdCur.YAcLevels, kNumBlocks, FlatnessLimitI16);
                if (isFlat)
                {
                    rdCur.D *= 2;
                    rdCur.SD *= 2;
                }
            }

            SetRDScore(lambda, rdCur);
            if (mode == 0 || rdCur.Score < rdBest.Score)
            {
                (rdCur, rdBest) = (rdBest, rdCur);
                SwapOut(it);
            }
        }
        if (rdBest != rd)
        {
            rd.CopyFrom(rdBest);
        }
        SetRDScore(dqm.LambdaMode, rd);
        it.SetIntra16Mode(rd.ModeI16);

        if ((rd.Nz & 0x100ffff) == 0x1000000 && rd.D > dqm.MinDisto)
        {
            StoreMaxDelta(dqm, rd.YDcLevels);
        }
    }

    // Returns the offset in FixedCostsI4 of the cost row for the surrounding prediction modes.
    private static int GetCostModeI4(Vp8EncIterator it, ReadOnlySpan<byte> modes)
    {
        int predsW = it.Enc.PredsW;
        byte[] preds = it.Enc.Preds;
        int x = it.I4 & 3,
            y = it.I4 >> 2;
        int left = x == 0 ? preds[it.PredsOffset + y * predsW - 1] : modes[it.I4 - 1];
        int top = y == 0 ? preds[it.PredsOffset - predsW + x] : modes[it.I4 - 4];
        return (top * NumBModes + left) * NumBModes;
    }

    private static bool PickBestIntra4(Vp8EncIterator it, Vp8ModeScore rd)
    {
        Vp8EncContext enc = it.Enc;
        Vp8SegmentInfo dqm = enc.Dqm[it.Mb.Segment];
        int lambda = dqm.LambdaI4;
        int tlambda = dqm.TLambda;
        const int src0 = Vp8EncDsp.YOff;
        byte[] bestBlocks = it.YuvOut2;
        const int bestBlocksOff = Vp8EncDsp.YOff;
        int totalHeaderBits = 0;
        Vp8ModeScore rdBest = it.ScoreI4Best;
        ReadOnlySpan<ushort> fixedCostsI4 = FixedCostsI4Table;
        Span<short> tmpLevels = stackalloc short[16];
        Span<short> pairLevels = stackalloc short[32];
        Span<byte> pairRebuilt = stackalloc byte[3 * Bps + 8];
        Vp8EncDsp.Trial trial = default,
            secondTrial = default;

        if (enc.MaxI4HeaderBits == 0)
        {
            return false;
        }

        InitScore(rdBest);
        rdBest.H = 211;
        SetRDScore(dqm.LambdaMode, rdBest);
        it.StartI4();
        do
        {
            const int kNumBlocks = 1;
            Vp8ModeScore rdI4 = it.ScoreI4;
            int bestMode = -1;
            ReadOnlySpan<byte> src = it.YuvIn.AsSpan(src0 + Scan[it.I4]);
            int modeCosts = GetCostModeI4(it, rd.ModesI4);
            byte[] bestBlock = bestBlocks;
            int bestBlockOff = bestBlocksOff + Scan[it.I4];
            byte[] tmpDst = it.YuvP;
            int tmpDstOff = Vp8EncDsp.I4TMP;

            InitScore(rdI4);
            MakeIntra4Preds(it);
            bool pairs = Vp8Dsp.Vectors && !it.DoTrellis;
            int sourceTexture = pairs && tlambda != 0 ? Vp8EncDsp.Texture(src, WeightY) : 0;
            for (int mode = 0; pairs && mode < NumBModes; ++mode)
            {
                int side = mode & 1;
                if (side == 0)
                    Vp8EncDsp.TryPair(
                        src,
                        it.YuvP.AsSpan(I4ModeOffsets[mode]),
                        it.YuvP.AsSpan(I4ModeOffsets[mode + 1]),
                        dqm.Y1,
                        sourceTexture,
                        tlambda != 0 ? WeightY : default,
                        pairLevels,
                        pairRebuilt,
                        out trial,
                        out secondTrial
                    );
                else
                    trial = secondTrial;

                // ScoreI4Mode without the object: the same sums, and most modes end at the first score.
                Span<short> levels = pairLevels.Slice(16 * side, 16);
                long distortion = trial.Error + (tlambda != 0 ? Mult8B(tlambda, trial.Texture) : 0);
                long header = fixedCostsI4[modeCosts + mode];
                long rate = mode > 0 && IsFlat(levels, kNumBlocks, FlatnessLimitI4) ? FlatnessPenalty * kNumBlocks : 0;
                if (bestMode >= 0 && (rate + header) * lambda + RdDistoMult * distortion >= rdI4.Score)
                    continue;
                rate += GetCostLuma4(it, levels);
                long score = (rate + header) * lambda + RdDistoMult * distortion;
                if (bestMode >= 0 && score >= rdI4.Score)
                    continue;
                rdI4.D = trial.Error;
                rdI4.SD = distortion - trial.Error;
                rdI4.R = rate;
                rdI4.H = header;
                rdI4.Nz = (uint)(trial.NonZero << it.I4);
                rdI4.Score = score;
                bestMode = mode;
                Vp8EncDsp.Copy4x4(pairRebuilt[(4 * side)..], bestBlock.AsSpan(bestBlockOff));
                levels.CopyTo(rdBest.YAcLevels.AsSpan(it.I4 * 16, 16));
            }

            for (int mode = 0; !pairs && mode < NumBModes; ++mode)
            {
                Vp8ModeScore rdTmp = it.ScoreI4Mode;

                rdTmp.Nz = (uint)(ReconstructIntra4(it, tmpLevels, src, tmpDst.AsSpan(tmpDstOff), mode) << it.I4);

                rdTmp.D = Vp8EncDsp.SSE4x4(src, tmpDst.AsSpan(tmpDstOff));
                rdTmp.SD = tlambda != 0 ? Mult8B(tlambda, Vp8EncDsp.TDisto4x4(src, tmpDst.AsSpan(tmpDstOff), WeightY)) : 0;
                rdTmp.H = fixedCostsI4[modeCosts + mode];

                if (mode > 0 && IsFlat(tmpLevels, kNumBlocks, FlatnessLimitI4))
                {
                    rdTmp.R = FlatnessPenalty * kNumBlocks;
                }
                else
                {
                    rdTmp.R = 0;
                }

                SetRDScore(lambda, rdTmp);
                if (bestMode >= 0 && rdTmp.Score >= rdI4.Score)
                {
                    continue;
                }

                rdTmp.R += GetCostLuma4(it, tmpLevels);
                SetRDScore(lambda, rdTmp);

                if (bestMode < 0 || rdTmp.Score < rdI4.Score)
                {
                    CopyScore(rdI4, rdTmp);
                    bestMode = mode;
                    (tmpDst, bestBlock) = (bestBlock, tmpDst);
                    (tmpDstOff, bestBlockOff) = (bestBlockOff, tmpDstOff);
                    tmpLevels.CopyTo(rdBest.YAcLevels.AsSpan(it.I4 * 16, 16));
                }
            }
            SetRDScore(dqm.LambdaMode, rdI4);
            AddScore(rdBest, rdI4);
            if (rdBest.Score >= rd.Score)
            {
                return false;
            }
            totalHeaderBits += (int)rdI4.H;
            if (totalHeaderBits > enc.MaxI4HeaderBits)
            {
                return false;
            }
            if (bestBlock != bestBlocks || bestBlockOff != bestBlocksOff + Scan[it.I4])
            {
                Vp8EncDsp.Copy4x4(bestBlock.AsSpan(bestBlockOff), bestBlocks.AsSpan(bestBlocksOff + Scan[it.I4]));
            }
            rd.ModesI4[it.I4] = (byte)bestMode;
            it.TopNz[it.I4 & 3] = it.LeftNz[it.I4 >> 2] = rdI4.Nz != 0 ? 1 : 0;
        } while (it.RotateI4(bestBlocks, bestBlocksOff));

        CopyScore(rd, rdBest);
        it.SetIntra4Mode(rd.ModesI4);
        SwapOut(it);
        rdBest.YAcLevels.CopyTo(rd.YAcLevels, 0);
        return true;
    }

    private static void PickBestUv(Vp8EncIterator it, Vp8ModeScore rd)
    {
        const int kNumBlocks = 8;
        Vp8SegmentInfo dqm = it.Enc.Dqm[it.Mb.Segment];
        int lambda = dqm.LambdaUv;
        ReadOnlySpan<byte> src = it.YuvIn.AsSpan(Vp8EncDsp.UOff);
        byte[] tmpDst = it.YuvOut2;
        byte[] dst0 = it.YuvOut;
        byte[] dst = dst0;
        Vp8ModeScore rdBest = it.ScoreUvBest;

        rd.ModeUv = -1;
        InitScore(rdBest);
        for (int mode = 0; mode < NumPredModes; ++mode)
        {
            Vp8ModeScore rdUv = it.ScoreUv;

            rdUv.Nz = (uint)ReconstructUv(it, rdUv, tmpDst, Vp8EncDsp.UOff, mode);

            rdUv.D = Vp8EncDsp.SSE16x8(src, tmpDst.AsSpan(Vp8EncDsp.UOff));
            rdUv.SD = 0;
            rdUv.H = FixedCostsUv[mode];
            rdUv.R = GetCostUv(it, rdUv);
            if (mode > 0 && IsFlat(rdUv.UvLevels, kNumBlocks, FlatnessLimitUv))
            {
                rdUv.R += FlatnessPenalty * kNumBlocks;
            }

            SetRDScore(lambda, rdUv);
            if (mode == 0 || rdUv.Score < rdBest.Score)
            {
                CopyScore(rdBest, rdUv);
                rd.ModeUv = mode;
                rdUv.UvLevels.CopyTo(rd.UvLevels, 0);
                if (it.TopDerr != null)
                {
                    rdUv.Derr.CopyTo(rd.Derr, 0);
                }
                (dst, tmpDst) = (tmpDst, dst);
            }
        }
        it.SetIntraUVMode(rd.ModeUv);
        AddScore(rd, rdBest);
        if (dst != dst0)
        {
            Vp8EncDsp.Copy16x8(dst.AsSpan(Vp8EncDsp.UOff), dst0.AsSpan(Vp8EncDsp.UOff));
        }
        if (it.TopDerr != null)
        {
            StoreDiffusionErrors(it, rd);
        }
    }

    private static void SimpleQuantize(Vp8EncIterator it, Vp8ModeScore rd)
    {
        Vp8EncContext enc = it.Enc;
        bool isI16 = it.Mb.Type == 1;
        int nz = 0;

        if (isI16)
        {
            nz = ReconstructIntra16(it, rd, it.YuvOut, Vp8EncDsp.YOff, enc.Preds[it.PredsOffset]);
        }
        else
        {
            it.StartI4();
            do
            {
                int mode = enc.Preds[it.PredsOffset + (it.I4 & 3) + (it.I4 >> 2) * enc.PredsW];
                ReadOnlySpan<byte> src = it.YuvIn.AsSpan(Vp8EncDsp.YOff + Scan[it.I4]);
                Span<byte> dst = it.YuvOut.AsSpan(Vp8EncDsp.YOff + Scan[it.I4]);
                MakeIntra4Preds(it);
                nz |= ReconstructIntra4(it, rd.YAcLevels.AsSpan(it.I4 * 16, 16), src, dst, mode) << it.I4;
            } while (it.RotateI4(it.YuvOut, Vp8EncDsp.YOff));
        }

        nz |= ReconstructUv(it, rd, it.YuvOut, Vp8EncDsp.UOff, it.Mb.UvMode);
        rd.Nz = (uint)nz;
    }

    // Refines the intra16 / intra4 sub-modes on distortion only (not rate).
    private static void RefineUsingDistortion(Vp8EncIterator it, bool tryBothModes, bool refineUvMode, Vp8ModeScore rd)
    {
        long bestScore = MaxCost;
        int nz = 0;
        int mode;
        bool isI16 = tryBothModes || it.Mb.Type == 1;

        Vp8SegmentInfo dqm = it.Enc.Dqm[it.Mb.Segment];
        const int lambdaDI16 = 106;
        const int lambdaDI4 = 11;
        const int lambdaDUv = 120;
        long scoreI4 = dqm.I4Penalty;
        long i4BitSum = 0;
        long bitLimit = tryBothModes ? it.Enc.MbHeaderLimit : MaxCost;
        ReadOnlySpan<ushort> fixedCostsI4 = FixedCostsI4Table;

        if (isI16)
        {
            int bestMode = -1;
            ReadOnlySpan<byte> src = it.YuvIn.AsSpan(Vp8EncDsp.YOff);
            for (mode = 0; mode < NumPredModes; ++mode)
            {
                ReadOnlySpan<byte> reference = it.YuvP.AsSpan(I16ModeOffsets[mode]);
                long score = (long)Vp8EncDsp.SSE16x16(src, reference) * RdDistoMult + FixedCostsI16[mode] * lambdaDI16;
                if (mode > 0 && FixedCostsI16[mode] > bitLimit)
                {
                    continue;
                }

                if (score < bestScore)
                {
                    bestMode = mode;
                    bestScore = score;
                }
            }
            if (it.X == 0 || it.Y == 0)
            {
                // Avoids starting a checkerboard resonance from the border (libwebp bug #432).
                if (IsFlatSource16(src))
                {
                    bestMode = it.X == 0 ? 0 : 2;
                    tryBothModes = false;
                }
            }
            it.SetIntra16Mode(bestMode);
        }

        if (tryBothModes || !isI16)
        {
            isI16 = false;
            it.StartI4();
            do
            {
                int bestI4Mode = -1;
                long bestI4Score = MaxCost;
                ReadOnlySpan<byte> src = it.YuvIn.AsSpan(Vp8EncDsp.YOff + Scan[it.I4]);
                int modeCosts = GetCostModeI4(it, rd.ModesI4);

                MakeIntra4Preds(it);
                for (mode = 0; mode < NumBModes; ++mode)
                {
                    ReadOnlySpan<byte> reference = it.YuvP.AsSpan(I4ModeOffsets[mode]);
                    long score = Vp8EncDsp.SSE4x4(src, reference) * RdDistoMult + fixedCostsI4[modeCosts + mode] * lambdaDI4;
                    if (score < bestI4Score)
                    {
                        bestI4Mode = mode;
                        bestI4Score = score;
                    }
                }
                i4BitSum += fixedCostsI4[modeCosts + bestI4Mode];
                rd.ModesI4[it.I4] = (byte)bestI4Mode;
                scoreI4 += bestI4Score;
                if (scoreI4 >= bestScore || i4BitSum > bitLimit)
                {
                    isI16 = true;
                    break;
                }
                else
                {
                    Span<byte> tmpDst = it.YuvOut2.AsSpan(Vp8EncDsp.YOff + Scan[it.I4]);
                    nz |= ReconstructIntra4(it, rd.YAcLevels.AsSpan(it.I4 * 16, 16), src, tmpDst, bestI4Mode) << it.I4;
                }
            } while (it.RotateI4(it.YuvOut2, Vp8EncDsp.YOff));
        }

        if (!isI16)
        {
            it.SetIntra4Mode(rd.ModesI4);
            SwapOut(it);
            bestScore = scoreI4;
        }
        else
        {
            nz = ReconstructIntra16(it, rd, it.YuvOut, Vp8EncDsp.YOff, it.Enc.Preds[it.PredsOffset]);
        }

        if (refineUvMode)
        {
            int bestMode = -1;
            long bestUvScore = MaxCost;
            ReadOnlySpan<byte> src = it.YuvIn.AsSpan(Vp8EncDsp.UOff);
            for (mode = 0; mode < NumPredModes; ++mode)
            {
                ReadOnlySpan<byte> reference = it.YuvP.AsSpan(UvModeOffsets[mode]);
                long score = Vp8EncDsp.SSE16x8(src, reference) * RdDistoMult + FixedCostsUv[mode] * lambdaDUv;
                if (score < bestUvScore)
                {
                    bestMode = mode;
                    bestUvScore = score;
                }
            }
            it.SetIntraUVMode(bestMode);
        }
        nz |= ReconstructUv(it, rd, it.YuvOut, Vp8EncDsp.UOff, it.Mb.UvMode);

        rd.Nz = (uint)nz;
        rd.Score = bestScore;
    }

    // VP8Decimate: returns whether the macroblock is skipped (no non-zero coefficient).
    public static bool Decimate(Vp8EncIterator it, Vp8ModeScore rd, Vp8RdLevel rdOpt)
    {
        ArgumentNullException.ThrowIfNull(it);
        ArgumentNullException.ThrowIfNull(rd);
        int method = it.Enc.Method;

        InitScore(rd);

        MakeLuma16Preds(it);
        MakeChroma8Preds(it);

        if (rdOpt > Vp8RdLevel.None)
        {
            it.DoTrellis = rdOpt >= Vp8RdLevel.TrellisAll;
            PickBestIntra16(it, rd);
            if (method >= 2)
            {
                PickBestIntra4(it, rd);
            }
            PickBestUv(it, rd);
            if (rdOpt == Vp8RdLevel.Trellis)
            {
                it.DoTrellis = true;
                SimpleQuantize(it, rd);
            }
        }
        else
        {
            RefineUsingDistortion(it, method >= 2, method >= 1, rd);
        }
        bool isSkipped = rd.Nz == 0;
        it.SetSkip(isSkipped);
        return isSkipped;
    }

    //------------------------------------------------------------------------------
    // Costs (enc/cost_enc.c, dsp/cost.c)

    public static int BitCost(int bit, int proba) => bit == 0 ? EntropyCostTable[proba] : EntropyCostTable[255 - proba];

    // VP8LevelCost: table is the offset of a level-cost table in levelCost.
    private static int LevelCost(ushort[] levelCost, int table, int level) =>
        LevelFixedCostsTable[level]
        + levelCost[table + (level > Vp8EncProba.MaxVariableLevel ? Vp8EncProba.MaxVariableLevel : level)];

    private static int VariableLevelCost(int level, ReadOnlySpan<byte> probas)
    {
        int pattern = LevelCodesTable[(level - 1) * 2 + 0];
        int bits = LevelCodesTable[(level - 1) * 2 + 1];
        int cost = 0;
        for (int i = 2; pattern != 0; ++i)
        {
            if ((pattern & 1) != 0)
            {
                cost += BitCost(bits & 1, probas[i]);
            }
            bits >>= 1;
            pattern >>= 1;
        }
        return cost;
    }

    // VP8CalculateLevelCosts.
    public static void CalculateLevelCosts(Vp8EncProba proba)
    {
        ArgumentNullException.ThrowIfNull(proba);
        if (!proba.Dirty)
        {
            return;
        }
        ReadOnlySpan<byte> bands = Vp8Tables.Bands;
        for (int ctype = 0; ctype < Vp8EncProba.NumTypes; ++ctype)
        {
            for (int band = 0; band < Vp8EncProba.NumBands; ++band)
            {
                for (int ctx = 0; ctx < Vp8EncProba.NumCtx; ++ctx)
                {
                    ReadOnlySpan<byte> p = proba.Coeffs.AsSpan(Vp8EncProba.ProbaIndex(ctype, band, ctx), Vp8EncProba.NumProbas);
                    Span<ushort> table = proba.LevelCost.AsSpan(
                        Vp8EncProba.LevelCostIndex(ctype, band, ctx),
                        Vp8EncProba.LevelCostSize
                    );
                    int cost0 = ctx > 0 ? BitCost(1, p[0]) : 0;
                    int costBase = BitCost(1, p[1]) + cost0;
                    table[0] = (ushort)(BitCost(0, p[1]) + cost0);
                    for (int v = 1; v <= Vp8EncProba.MaxVariableLevel; ++v)
                    {
                        table[v] = (ushort)(costBase + VariableLevelCost(v, p));
                    }
                }
            }
            for (int n = 0; n < 16; ++n)
            {
                for (int ctx = 0; ctx < Vp8EncProba.NumCtx; ++ctx)
                {
                    proba.RemappedCosts[Vp8EncProba.RemappedIndex(ctype, n, ctx)] = Vp8EncProba.LevelCostIndex(
                        ctype,
                        bands[n],
                        ctx
                    );
                }
            }
        }
        proba.Dirty = false;
    }

    // VP8InitResidual.
    public static Vp8Residual InitResidual(int first, int coeffType, Vp8EncContext enc) =>
        new()
        {
            CoeffType = coeffType,
            Proba = enc.Proba,
            First = first,
            Last = -1,
        };

    // VP8SetResidualCoeffs (SetResidualCoeffs_C).
    public static void SetResidualCoeffs(ReadOnlySpan<short> coeffs, ref Vp8Residual res)
    {
        res.Last = 31 - BitOperations.LeadingZeroCount(Vp8EncDsp.NonZero(coeffs));
        res.Coeffs = coeffs;
    }

    // VP8GetResidualCost (GetResidualCost_C).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static int GetResidualCost(int ctx0, ref Vp8Residual res)
    {
        int n = res.First;
        int type = res.CoeffType;
        byte[] prob = res.Proba.Coeffs;
        ushort[] levelCost = res.Proba.LevelCost;
        int[] costs = res.Proba.RemappedCosts;
        ReadOnlySpan<byte> bands = Vp8Tables.Bands;
        int p0 = prob[Vp8EncProba.ProbaIndex(type, n, ctx0)];
        int t = costs[Vp8EncProba.RemappedIndex(type, n, ctx0)];
        // bit_cost(1, p0) is already in the t[] tables, but only for ctx != 0.
        int cost = ctx0 == 0 ? BitCost(1, p0) : 0;

        if (res.Last < 0)
        {
            return BitCost(0, p0);
        }
        // No branch on a level or its sign, which cannot be predicted.
        ReadOnlySpan<short> coeffs = res.Coeffs[..16];
        ReadOnlySpan<ushort> fixedCosts = LevelFixedCostsTable;
        int next = Vp8EncProba.RemappedIndex(type, n + 1, 0);
        for (; n < res.Last; ++n)
        {
            int sign = coeffs[n] >> 31;
            int v = (coeffs[n] ^ sign) - sign;
            cost += fixedCosts[v] + levelCost[t + Math.Min(v, Vp8EncProba.MaxVariableLevel)];
            t = costs[next + Math.Min(v, 2)];
            next += Vp8EncProba.NumCtx;
        }
        {
            int v = Math.Abs((int)coeffs[n]);
            cost += LevelCost(levelCost, t, v);
            if (n < 15)
            {
                int b = bands[n + 1];
                int ctx = v == 1 ? 1 : 2;
                int lastP0 = prob[Vp8EncProba.ProbaIndex(type, b, ctx)];
                cost += BitCost(0, lastP0);
            }
        }
        return cost;
    }

    // VP8GetCostLuma4.
    public static int GetCostLuma4(Vp8EncIterator it, ReadOnlySpan<short> levels)
    {
        int x = it.I4 & 3,
            y = it.I4 >> 2;
        Vp8Residual res = InitResidual(0, TypeI4Ac, it.Enc);
        int r = 0;
        int ctx = it.TopNz[x] + it.LeftNz[y];
        SetResidualCoeffs(levels, ref res);
        r += GetResidualCost(ctx, ref res);
        return r;
    }

    // VP8GetCostLuma16.
    public static int GetCostLuma16(Vp8EncIterator it, Vp8ModeScore rd)
    {
        int r = 0;

        it.NzToBytes();

        Vp8Residual res = InitResidual(0, TypeI16Dc, it.Enc);
        SetResidualCoeffs(rd.YDcLevels, ref res);
        r += GetResidualCost(it.TopNz[8] + it.LeftNz[8], ref res);

        res = InitResidual(1, TypeI16Ac, it.Enc);
        for (int y = 0; y < 4; ++y)
        {
            for (int x = 0; x < 4; ++x)
            {
                int ctx = it.TopNz[x] + it.LeftNz[y];
                SetResidualCoeffs(rd.YAcLevels.AsSpan((x + y * 4) * 16, 16), ref res);
                r += GetResidualCost(ctx, ref res);
                it.TopNz[x] = it.LeftNz[y] = res.Last >= 0 ? 1 : 0;
            }
        }
        return r;
    }

    // VP8GetCostUV.
    public static int GetCostUv(Vp8EncIterator it, Vp8ModeScore rd)
    {
        int r = 0;

        it.NzToBytes();

        Vp8Residual res = InitResidual(0, TypeChromaA, it.Enc);
        for (int ch = 0; ch <= 2; ch += 2)
        {
            for (int y = 0; y < 2; ++y)
            {
                for (int x = 0; x < 2; ++x)
                {
                    int ctx = it.TopNz[4 + ch + x] + it.LeftNz[4 + ch + y];
                    SetResidualCoeffs(rd.UvLevels.AsSpan((ch * 2 + x + y * 2) * 16, 16), ref res);
                    r += GetResidualCost(ctx, ref res);
                    it.TopNz[4 + ch + x] = it.LeftNz[4 + ch + y] = res.Last >= 0 ? 1 : 0;
                }
            }
        }
        return r;
    }

    // VP8RecordStats: the lower 16 bits count the 1s, the upper 16 bits the events.
    internal static int RecordStats(int bit, uint[] stats, int index)
    {
        uint p = stats[index];
        // Halves both counts before p + 1 could overflow.
        if (p >= 0xfffe0000u)
        {
            p = ((p + 1u) >> 1) & 0x7fff7fffu;
        }
        p += 0x00010000u + (uint)bit;
        stats[index] = p;
        return bit;
    }

    // VP8RecordCoeffs.
    public static int RecordCoeffs(int ctx, ref Vp8Residual res)
    {
        int n = res.First;
        int type = res.CoeffType;
        uint[] stats = res.Proba.Stats;
        ReadOnlySpan<byte> bands = Vp8Tables.Bands;
        int s = Vp8EncProba.ProbaIndex(type, n, ctx);
        if (res.Last < 0)
        {
            RecordStats(0, stats, s + 0);
            return 0;
        }
        while (n <= res.Last)
        {
            int v;
            RecordStats(1, stats, s + 0);
            while ((v = res.Coeffs[n++]) == 0)
            {
                RecordStats(0, stats, s + 1);
                s = Vp8EncProba.ProbaIndex(type, bands[n], 0);
            }
            RecordStats(1, stats, s + 1);
            if (RecordStats(2u < (uint)(v + 1) ? 1 : 0, stats, s + 2) == 0)
            {
                s = Vp8EncProba.ProbaIndex(type, bands[n], 1);
            }
            else
            {
                v = Math.Abs(v);
                if (v > Vp8EncProba.MaxVariableLevel)
                {
                    v = Vp8EncProba.MaxVariableLevel;
                }

                {
                    int bits = LevelCodesTable[(v - 1) * 2 + 1];
                    int pattern = LevelCodesTable[(v - 1) * 2 + 0];
                    for (int i = 0; (pattern >>= 1) != 0; ++i)
                    {
                        int mask = 2 << i;
                        if ((pattern & 1) != 0)
                        {
                            RecordStats((bits & mask) != 0 ? 1 : 0, stats, s + 3 + i);
                        }
                    }
                }
                s = Vp8EncProba.ProbaIndex(type, bands[n], 2);
            }
        }
        if (n < 16)
        {
            RecordStats(0, stats, s + 0);
        }
        return 1;
    }

    //------------------------------------------------------------------------------
    // Tables

    // VP8LevelCodes[level - 1]: the pattern of contexts used to code a level and the bit coded in each.
    // csharpier-ignore
    private static ReadOnlySpan<ushort> LevelCodesTable =>
    [
        1, 0, 7, 1, 15, 5, 15, 13, 51, 3, 51, 3, 51, 35, 51, 35,
        51, 35, 51, 35, 211, 19, 211, 19, 211, 19, 211, 19, 211, 19, 211, 19,
        211, 19, 211, 19, 211, 147, 211, 147, 211, 147, 211, 147, 211, 147, 211, 147,
        211, 147, 211, 147, 211, 147, 211, 147, 211, 147, 211, 147, 211, 147, 211, 147,
        211, 147, 211, 147, 339, 83, 339, 83, 339, 83, 339, 83, 339, 83, 339, 83,
        339, 83, 339, 83, 339, 83, 339, 83, 339, 83, 339, 83, 339, 83, 339, 83,
        339, 83, 339, 83, 339, 83, 339, 83, 339, 83, 339, 83, 339, 83, 339, 83,
        339, 83, 339, 83, 339, 83, 339, 83, 339, 83, 339, 83, 339, 83, 339, 83,
        339, 83, 339, 83, 339, 339
    ];

    // VP8EntropyCost: the bit-cost, in 1/256 bits, of coding a 0 with each probability.
    // csharpier-ignore
    private static ReadOnlySpan<ushort> EntropyCostTable =>
    [
        1792, 1792, 1792, 1536, 1536, 1408, 1366, 1280, 1280, 1216, 1178, 1152, 1110, 1076, 1061, 1024,
        1024, 992, 968, 951, 939, 911, 896, 878, 871, 854, 838, 820, 811, 794, 786, 768,
        768, 752, 740, 732, 720, 709, 704, 690, 683, 672, 666, 655, 647, 640, 631, 622,
        615, 607, 598, 592, 586, 576, 572, 564, 559, 555, 547, 541, 534, 528, 522, 512,
        512, 504, 500, 494, 488, 483, 477, 473, 467, 461, 458, 452, 448, 443, 438, 434,
        427, 424, 419, 415, 410, 406, 403, 399, 394, 390, 384, 384, 377, 374, 370, 366,
        362, 359, 355, 351, 347, 342, 342, 336, 333, 330, 326, 323, 320, 316, 312, 308,
        305, 302, 299, 296, 293, 288, 287, 283, 280, 277, 274, 272, 268, 266, 262, 256,
        256, 256, 251, 248, 245, 242, 240, 237, 234, 232, 228, 226, 223, 221, 218, 216,
        214, 211, 208, 205, 203, 201, 198, 196, 192, 191, 188, 187, 183, 181, 179, 176,
        175, 171, 171, 168, 165, 163, 160, 159, 156, 154, 152, 150, 148, 146, 144, 142,
        139, 138, 135, 133, 131, 128, 128, 125, 123, 121, 119, 117, 115, 113, 111, 110,
        107, 105, 103, 102, 100, 98, 96, 94, 92, 91, 89, 86, 86, 83, 82, 80,
        77, 76, 74, 73, 71, 69, 67, 66, 64, 63, 61, 59, 57, 55, 54, 52,
        51, 49, 47, 46, 44, 43, 41, 40, 38, 36, 35, 33, 32, 30, 29, 27,
        25, 24, 22, 21, 19, 18, 16, 15, 13, 12, 10, 9, 7, 6, 4, 3
    ];

    // VP8LevelFixedCosts: the part of a level's cost that does not depend on the probabilities.
    // csharpier-ignore
    private static ReadOnlySpan<ushort> LevelFixedCostsTable =>
    [
        0, 256, 256, 256, 256, 432, 618, 630, 731, 640, 640, 828, 901, 948, 1021, 1101,
        1174, 1221, 1294, 1042, 1085, 1115, 1158, 1202, 1245, 1275, 1318, 1337, 1380, 1410, 1453, 1497,
        1540, 1570, 1613, 1280, 1295, 1317, 1332, 1358, 1373, 1395, 1410, 1454, 1469, 1491, 1506, 1532,
        1547, 1569, 1584, 1601, 1616, 1638, 1653, 1679, 1694, 1716, 1731, 1775, 1790, 1812, 1827, 1853,
        1868, 1890, 1905, 1727, 1733, 1742, 1748, 1759, 1765, 1774, 1780, 1800, 1806, 1815, 1821, 1832,
        1838, 1847, 1853, 1878, 1884, 1893, 1899, 1910, 1916, 1925, 1931, 1951, 1957, 1966, 1972, 1983,
        1989, 1998, 2004, 2027, 2033, 2042, 2048, 2059, 2065, 2074, 2080, 2100, 2106, 2115, 2121, 2132,
        2138, 2147, 2153, 2178, 2184, 2193, 2199, 2210, 2216, 2225, 2231, 2251, 2257, 2266, 2272, 2283,
        2289, 2298, 2304, 2168, 2174, 2183, 2189, 2200, 2206, 2215, 2221, 2241, 2247, 2256, 2262, 2273,
        2279, 2288, 2294, 2319, 2325, 2334, 2340, 2351, 2357, 2366, 2372, 2392, 2398, 2407, 2413, 2424,
        2430, 2439, 2445, 2468, 2474, 2483, 2489, 2500, 2506, 2515, 2521, 2541, 2547, 2556, 2562, 2573,
        2579, 2588, 2594, 2619, 2625, 2634, 2640, 2651, 2657, 2666, 2672, 2692, 2698, 2707, 2713, 2724,
        2730, 2739, 2745, 2540, 2546, 2555, 2561, 2572, 2578, 2587, 2593, 2613, 2619, 2628, 2634, 2645,
        2651, 2660, 2666, 2691, 2697, 2706, 2712, 2723, 2729, 2738, 2744, 2764, 2770, 2779, 2785, 2796,
        2802, 2811, 2817, 2840, 2846, 2855, 2861, 2872, 2878, 2887, 2893, 2913, 2919, 2928, 2934, 2945,
        2951, 2960, 2966, 2991, 2997, 3006, 3012, 3023, 3029, 3038, 3044, 3064, 3070, 3079, 3085, 3096,
        3102, 3111, 3117, 2981, 2987, 2996, 3002, 3013, 3019, 3028, 3034, 3054, 3060, 3069, 3075, 3086,
        3092, 3101, 3107, 3132, 3138, 3147, 3153, 3164, 3170, 3179, 3185, 3205, 3211, 3220, 3226, 3237,
        3243, 3252, 3258, 3281, 3287, 3296, 3302, 3313, 3319, 3328, 3334, 3354, 3360, 3369, 3375, 3386,
        3392, 3401, 3407, 3432, 3438, 3447, 3453, 3464, 3470, 3479, 3485, 3505, 3511, 3520, 3526, 3537,
        3543, 3552, 3558, 2816, 2822, 2831, 2837, 2848, 2854, 2863, 2869, 2889, 2895, 2904, 2910, 2921,
        2927, 2936, 2942, 2967, 2973, 2982, 2988, 2999, 3005, 3014, 3020, 3040, 3046, 3055, 3061, 3072,
        3078, 3087, 3093, 3116, 3122, 3131, 3137, 3148, 3154, 3163, 3169, 3189, 3195, 3204, 3210, 3221,
        3227, 3236, 3242, 3267, 3273, 3282, 3288, 3299, 3305, 3314, 3320, 3340, 3346, 3355, 3361, 3372,
        3378, 3387, 3393, 3257, 3263, 3272, 3278, 3289, 3295, 3304, 3310, 3330, 3336, 3345, 3351, 3362,
        3368, 3377, 3383, 3408, 3414, 3423, 3429, 3440, 3446, 3455, 3461, 3481, 3487, 3496, 3502, 3513,
        3519, 3528, 3534, 3557, 3563, 3572, 3578, 3589, 3595, 3604, 3610, 3630, 3636, 3645, 3651, 3662,
        3668, 3677, 3683, 3708, 3714, 3723, 3729, 3740, 3746, 3755, 3761, 3781, 3787, 3796, 3802, 3813,
        3819, 3828, 3834, 3629, 3635, 3644, 3650, 3661, 3667, 3676, 3682, 3702, 3708, 3717, 3723, 3734,
        3740, 3749, 3755, 3780, 3786, 3795, 3801, 3812, 3818, 3827, 3833, 3853, 3859, 3868, 3874, 3885,
        3891, 3900, 3906, 3929, 3935, 3944, 3950, 3961, 3967, 3976, 3982, 4002, 4008, 4017, 4023, 4034,
        4040, 4049, 4055, 4080, 4086, 4095, 4101, 4112, 4118, 4127, 4133, 4153, 4159, 4168, 4174, 4185,
        4191, 4200, 4206, 4070, 4076, 4085, 4091, 4102, 4108, 4117, 4123, 4143, 4149, 4158, 4164, 4175,
        4181, 4190, 4196, 4221, 4227, 4236, 4242, 4253, 4259, 4268, 4274, 4294, 4300, 4309, 4315, 4326,
        4332, 4341, 4347, 4370, 4376, 4385, 4391, 4402, 4408, 4417, 4423, 4443, 4449, 4458, 4464, 4475,
        4481, 4490, 4496, 4521, 4527, 4536, 4542, 4553, 4559, 4568, 4574, 4594, 4600, 4609, 4615, 4626,
        4632, 4641, 4647, 3515, 3521, 3530, 3536, 3547, 3553, 3562, 3568, 3588, 3594, 3603, 3609, 3620,
        3626, 3635, 3641, 3666, 3672, 3681, 3687, 3698, 3704, 3713, 3719, 3739, 3745, 3754, 3760, 3771,
        3777, 3786, 3792, 3815, 3821, 3830, 3836, 3847, 3853, 3862, 3868, 3888, 3894, 3903, 3909, 3920,
        3926, 3935, 3941, 3966, 3972, 3981, 3987, 3998, 4004, 4013, 4019, 4039, 4045, 4054, 4060, 4071,
        4077, 4086, 4092, 3956, 3962, 3971, 3977, 3988, 3994, 4003, 4009, 4029, 4035, 4044, 4050, 4061,
        4067, 4076, 4082, 4107, 4113, 4122, 4128, 4139, 4145, 4154, 4160, 4180, 4186, 4195, 4201, 4212,
        4218, 4227, 4233, 4256, 4262, 4271, 4277, 4288, 4294, 4303, 4309, 4329, 4335, 4344, 4350, 4361,
        4367, 4376, 4382, 4407, 4413, 4422, 4428, 4439, 4445, 4454, 4460, 4480, 4486, 4495, 4501, 4512,
        4518, 4527, 4533, 4328, 4334, 4343, 4349, 4360, 4366, 4375, 4381, 4401, 4407, 4416, 4422, 4433,
        4439, 4448, 4454, 4479, 4485, 4494, 4500, 4511, 4517, 4526, 4532, 4552, 4558, 4567, 4573, 4584,
        4590, 4599, 4605, 4628, 4634, 4643, 4649, 4660, 4666, 4675, 4681, 4701, 4707, 4716, 4722, 4733,
        4739, 4748, 4754, 4779, 4785, 4794, 4800, 4811, 4817, 4826, 4832, 4852, 4858, 4867, 4873, 4884,
        4890, 4899, 4905, 4769, 4775, 4784, 4790, 4801, 4807, 4816, 4822, 4842, 4848, 4857, 4863, 4874,
        4880, 4889, 4895, 4920, 4926, 4935, 4941, 4952, 4958, 4967, 4973, 4993, 4999, 5008, 5014, 5025,
        5031, 5040, 5046, 5069, 5075, 5084, 5090, 5101, 5107, 5116, 5122, 5142, 5148, 5157, 5163, 5174,
        5180, 5189, 5195, 5220, 5226, 5235, 5241, 5252, 5258, 5267, 5273, 5293, 5299, 5308, 5314, 5325,
        5331, 5340, 5346, 4604, 4610, 4619, 4625, 4636, 4642, 4651, 4657, 4677, 4683, 4692, 4698, 4709,
        4715, 4724, 4730, 4755, 4761, 4770, 4776, 4787, 4793, 4802, 4808, 4828, 4834, 4843, 4849, 4860,
        4866, 4875, 4881, 4904, 4910, 4919, 4925, 4936, 4942, 4951, 4957, 4977, 4983, 4992, 4998, 5009,
        5015, 5024, 5030, 5055, 5061, 5070, 5076, 5087, 5093, 5102, 5108, 5128, 5134, 5143, 5149, 5160,
        5166, 5175, 5181, 5045, 5051, 5060, 5066, 5077, 5083, 5092, 5098, 5118, 5124, 5133, 5139, 5150,
        5156, 5165, 5171, 5196, 5202, 5211, 5217, 5228, 5234, 5243, 5249, 5269, 5275, 5284, 5290, 5301,
        5307, 5316, 5322, 5345, 5351, 5360, 5366, 5377, 5383, 5392, 5398, 5418, 5424, 5433, 5439, 5450,
        5456, 5465, 5471, 5496, 5502, 5511, 5517, 5528, 5534, 5543, 5549, 5569, 5575, 5584, 5590, 5601,
        5607, 5616, 5622, 5417, 5423, 5432, 5438, 5449, 5455, 5464, 5470, 5490, 5496, 5505, 5511, 5522,
        5528, 5537, 5543, 5568, 5574, 5583, 5589, 5600, 5606, 5615, 5621, 5641, 5647, 5656, 5662, 5673,
        5679, 5688, 5694, 5717, 5723, 5732, 5738, 5749, 5755, 5764, 5770, 5790, 5796, 5805, 5811, 5822,
        5828, 5837, 5843, 5868, 5874, 5883, 5889, 5900, 5906, 5915, 5921, 5941, 5947, 5956, 5962, 5973,
        5979, 5988, 5994, 5858, 5864, 5873, 5879, 5890, 5896, 5905, 5911, 5931, 5937, 5946, 5952, 5963,
        5969, 5978, 5984, 6009, 6015, 6024, 6030, 6041, 6047, 6056, 6062, 6082, 6088, 6097, 6103, 6114,
        6120, 6129, 6135, 6158, 6164, 6173, 6179, 6190, 6196, 6205, 6211, 6231, 6237, 6246, 6252, 6263,
        6269, 6278, 6284, 6309, 6315, 6324, 6330, 6341, 6347, 6356, 6362, 6382, 6388, 6397, 6403, 6414,
        6420, 6429, 6435, 3515, 3521, 3530, 3536, 3547, 3553, 3562, 3568, 3588, 3594, 3603, 3609, 3620,
        3626, 3635, 3641, 3666, 3672, 3681, 3687, 3698, 3704, 3713, 3719, 3739, 3745, 3754, 3760, 3771,
        3777, 3786, 3792, 3815, 3821, 3830, 3836, 3847, 3853, 3862, 3868, 3888, 3894, 3903, 3909, 3920,
        3926, 3935, 3941, 3966, 3972, 3981, 3987, 3998, 4004, 4013, 4019, 4039, 4045, 4054, 4060, 4071,
        4077, 4086, 4092, 3956, 3962, 3971, 3977, 3988, 3994, 4003, 4009, 4029, 4035, 4044, 4050, 4061,
        4067, 4076, 4082, 4107, 4113, 4122, 4128, 4139, 4145, 4154, 4160, 4180, 4186, 4195, 4201, 4212,
        4218, 4227, 4233, 4256, 4262, 4271, 4277, 4288, 4294, 4303, 4309, 4329, 4335, 4344, 4350, 4361,
        4367, 4376, 4382, 4407, 4413, 4422, 4428, 4439, 4445, 4454, 4460, 4480, 4486, 4495, 4501, 4512,
        4518, 4527, 4533, 4328, 4334, 4343, 4349, 4360, 4366, 4375, 4381, 4401, 4407, 4416, 4422, 4433,
        4439, 4448, 4454, 4479, 4485, 4494, 4500, 4511, 4517, 4526, 4532, 4552, 4558, 4567, 4573, 4584,
        4590, 4599, 4605, 4628, 4634, 4643, 4649, 4660, 4666, 4675, 4681, 4701, 4707, 4716, 4722, 4733,
        4739, 4748, 4754, 4779, 4785, 4794, 4800, 4811, 4817, 4826, 4832, 4852, 4858, 4867, 4873, 4884,
        4890, 4899, 4905, 4769, 4775, 4784, 4790, 4801, 4807, 4816, 4822, 4842, 4848, 4857, 4863, 4874,
        4880, 4889, 4895, 4920, 4926, 4935, 4941, 4952, 4958, 4967, 4973, 4993, 4999, 5008, 5014, 5025,
        5031, 5040, 5046, 5069, 5075, 5084, 5090, 5101, 5107, 5116, 5122, 5142, 5148, 5157, 5163, 5174,
        5180, 5189, 5195, 5220, 5226, 5235, 5241, 5252, 5258, 5267, 5273, 5293, 5299, 5308, 5314, 5325,
        5331, 5340, 5346, 4604, 4610, 4619, 4625, 4636, 4642, 4651, 4657, 4677, 4683, 4692, 4698, 4709,
        4715, 4724, 4730, 4755, 4761, 4770, 4776, 4787, 4793, 4802, 4808, 4828, 4834, 4843, 4849, 4860,
        4866, 4875, 4881, 4904, 4910, 4919, 4925, 4936, 4942, 4951, 4957, 4977, 4983, 4992, 4998, 5009,
        5015, 5024, 5030, 5055, 5061, 5070, 5076, 5087, 5093, 5102, 5108, 5128, 5134, 5143, 5149, 5160,
        5166, 5175, 5181, 5045, 5051, 5060, 5066, 5077, 5083, 5092, 5098, 5118, 5124, 5133, 5139, 5150,
        5156, 5165, 5171, 5196, 5202, 5211, 5217, 5228, 5234, 5243, 5249, 5269, 5275, 5284, 5290, 5301,
        5307, 5316, 5322, 5345, 5351, 5360, 5366, 5377, 5383, 5392, 5398, 5418, 5424, 5433, 5439, 5450,
        5456, 5465, 5471, 5496, 5502, 5511, 5517, 5528, 5534, 5543, 5549, 5569, 5575, 5584, 5590, 5601,
        5607, 5616, 5622, 5417, 5423, 5432, 5438, 5449, 5455, 5464, 5470, 5490, 5496, 5505, 5511, 5522,
        5528, 5537, 5543, 5568, 5574, 5583, 5589, 5600, 5606, 5615, 5621, 5641, 5647, 5656, 5662, 5673,
        5679, 5688, 5694, 5717, 5723, 5732, 5738, 5749, 5755, 5764, 5770, 5790, 5796, 5805, 5811, 5822,
        5828, 5837, 5843, 5868, 5874, 5883, 5889, 5900, 5906, 5915, 5921, 5941, 5947, 5956, 5962, 5973,
        5979, 5988, 5994, 5858, 5864, 5873, 5879, 5890, 5896, 5905, 5911, 5931, 5937, 5946, 5952, 5963,
        5969, 5978, 5984, 6009, 6015, 6024, 6030, 6041, 6047, 6056, 6062, 6082, 6088, 6097, 6103, 6114,
        6120, 6129, 6135, 6158, 6164, 6173, 6179, 6190, 6196, 6205, 6211, 6231, 6237, 6246, 6252, 6263,
        6269, 6278, 6284, 6309, 6315, 6324, 6330, 6341, 6347, 6356, 6362, 6382, 6388, 6397, 6403, 6414,
        6420, 6429, 6435, 5303, 5309, 5318, 5324, 5335, 5341, 5350, 5356, 5376, 5382, 5391, 5397, 5408,
        5414, 5423, 5429, 5454, 5460, 5469, 5475, 5486, 5492, 5501, 5507, 5527, 5533, 5542, 5548, 5559,
        5565, 5574, 5580, 5603, 5609, 5618, 5624, 5635, 5641, 5650, 5656, 5676, 5682, 5691, 5697, 5708,
        5714, 5723, 5729, 5754, 5760, 5769, 5775, 5786, 5792, 5801, 5807, 5827, 5833, 5842, 5848, 5859,
        5865, 5874, 5880, 5744, 5750, 5759, 5765, 5776, 5782, 5791, 5797, 5817, 5823, 5832, 5838, 5849,
        5855, 5864, 5870, 5895, 5901, 5910, 5916, 5927, 5933, 5942, 5948, 5968, 5974, 5983, 5989, 6000,
        6006, 6015, 6021, 6044, 6050, 6059, 6065, 6076, 6082, 6091, 6097, 6117, 6123, 6132, 6138, 6149,
        6155, 6164, 6170, 6195, 6201, 6210, 6216, 6227, 6233, 6242, 6248, 6268, 6274, 6283, 6289, 6300,
        6306, 6315, 6321, 6116, 6122, 6131, 6137, 6148, 6154, 6163, 6169, 6189, 6195, 6204, 6210, 6221,
        6227, 6236, 6242, 6267, 6273, 6282, 6288, 6299, 6305, 6314, 6320, 6340, 6346, 6355, 6361, 6372,
        6378, 6387, 6393, 6416, 6422, 6431, 6437, 6448, 6454, 6463, 6469, 6489, 6495, 6504, 6510, 6521,
        6527, 6536, 6542, 6567, 6573, 6582, 6588, 6599, 6605, 6614, 6620, 6640, 6646, 6655, 6661, 6672,
        6678, 6687, 6693, 6557, 6563, 6572, 6578, 6589, 6595, 6604, 6610, 6630, 6636, 6645, 6651, 6662,
        6668, 6677, 6683, 6708, 6714, 6723, 6729, 6740, 6746, 6755, 6761, 6781, 6787, 6796, 6802, 6813,
        6819, 6828, 6834, 6857, 6863, 6872, 6878, 6889, 6895, 6904, 6910, 6930, 6936, 6945, 6951, 6962,
        6968, 6977, 6983, 7008, 7014, 7023, 7029, 7040, 7046, 7055, 7061, 7081, 7087, 7096, 7102, 7113,
        7119, 7128, 7134, 6392, 6398, 6407, 6413, 6424, 6430, 6439, 6445, 6465, 6471, 6480, 6486, 6497,
        6503, 6512, 6518, 6543, 6549, 6558, 6564, 6575, 6581, 6590, 6596, 6616, 6622, 6631, 6637, 6648,
        6654, 6663, 6669, 6692, 6698, 6707, 6713, 6724, 6730, 6739, 6745, 6765, 6771, 6780, 6786, 6797,
        6803, 6812, 6818, 6843, 6849, 6858, 6864, 6875, 6881, 6890, 6896, 6916, 6922, 6931, 6937, 6948,
        6954, 6963, 6969, 6833, 6839, 6848, 6854, 6865, 6871, 6880, 6886, 6906, 6912, 6921, 6927, 6938,
        6944, 6953, 6959, 6984, 6990, 6999, 7005, 7016, 7022, 7031, 7037, 7057, 7063, 7072, 7078, 7089,
        7095, 7104, 7110, 7133, 7139, 7148, 7154, 7165, 7171, 7180, 7186, 7206, 7212, 7221, 7227, 7238,
        7244, 7253, 7259, 7284, 7290, 7299, 7305, 7316, 7322, 7331, 7337, 7357, 7363, 7372, 7378, 7389,
        7395, 7404, 7410, 7205, 7211, 7220, 7226, 7237, 7243, 7252, 7258, 7278, 7284, 7293, 7299, 7310,
        7316, 7325, 7331, 7356, 7362, 7371, 7377, 7388, 7394, 7403, 7409, 7429, 7435, 7444, 7450, 7461,
        7467, 7476, 7482, 7505, 7511, 7520, 7526, 7537, 7543, 7552, 7558, 7578, 7584, 7593, 7599, 7610,
        7616, 7625, 7631, 7656, 7662, 7671, 7677, 7688, 7694, 7703, 7709, 7729, 7735, 7744, 7750, 7761
    ];

    // VP8FixedCostsI4[top][left][mode].
    // csharpier-ignore
    private static ReadOnlySpan<ushort> FixedCostsI4Table =>
    [
        40, 1151, 1723, 1874, 2103, 2019, 1628, 1777, 2226, 2137,
        192, 469, 1296, 1308, 1849, 1794, 1781, 1703, 1713, 1522,
        142, 910, 762, 1684, 1849, 1576, 1460, 1305, 1801, 1657,
        559, 641, 1370, 421, 1182, 1569, 1612, 1725, 863, 1007,
        299, 1059, 1256, 1108, 636, 1068, 1581, 1883, 869, 1142,
        277, 1111, 707, 1362, 1089, 672, 1603, 1541, 1545, 1291,
        214, 781, 1609, 1303, 1632, 2229, 726, 1560, 1713, 918,
        152, 1037, 1046, 1759, 1983, 2174, 1358, 742, 1740, 1390,
        512, 1046, 1420, 753, 752, 1297, 1486, 1613, 460, 1207,
        424, 827, 1362, 719, 1462, 1202, 1199, 1476, 1199, 538,
        240, 402, 1134, 1491, 1659, 1505, 1517, 1555, 1979, 2099,
        467, 242, 960, 1232, 1714, 1620, 1834, 1570, 1676, 1391,
        500, 455, 463, 1507, 1699, 1282, 1564, 982, 2114, 2114,
        672, 643, 1372, 331, 1589, 1667, 1453, 1938, 996, 876,
        458, 783, 1037, 911, 738, 968, 1165, 1518, 859, 1033,
        504, 815, 504, 1139, 1219, 719, 1506, 1085, 1268, 1268,
        333, 630, 1445, 1239, 1883, 3672, 799, 1548, 1865, 598,
        399, 644, 746, 1342, 1856, 1350, 1493, 613, 1855, 1015,
        622, 749, 1205, 608, 1066, 1408, 1290, 1406, 546, 971,
        500, 753, 1041, 668, 1230, 1617, 1297, 1425, 1383, 523,
        394, 553, 523, 1502, 1536, 981, 1608, 1142, 1666, 2181,
        655, 430, 375, 1411, 1861, 1220, 1677, 1135, 1978, 1553,
        690, 640, 245, 1954, 2070, 1194, 1528, 982, 1972, 2232,
        559, 834, 741, 867, 1131, 980, 1225, 852, 1092, 784,
        690, 875, 516, 959, 673, 894, 1056, 1190, 1528, 1126,
        740, 951, 384, 1277, 1177, 492, 1579, 1155, 1846, 1513,
        323, 775, 1062, 1776, 3062, 1274, 813, 1188, 1372, 655,
        488, 971, 484, 1767, 1515, 1775, 1115, 503, 1539, 1461,
        740, 1006, 998, 709, 851, 1230, 1337, 788, 741, 721,
        522, 1073, 573, 1045, 1346, 887, 1046, 1146, 1203, 697,
        105, 864, 1442, 1009, 1934, 1840, 1519, 1920, 1673, 1579,
        534, 305, 1193, 683, 1388, 2164, 1802, 1894, 1264, 1170,
        305, 518, 877, 1108, 1426, 3215, 1425, 1064, 1320, 1242,
        683, 732, 1927, 257, 1493, 2048, 1858, 1552, 1055, 947,
        394, 814, 1024, 660, 959, 1556, 1282, 1289, 893, 1047,
        528, 615, 996, 940, 1201, 635, 1094, 2515, 803, 1358,
        347, 614, 1609, 1187, 3133, 1345, 1007, 1339, 1017, 667,
        218, 740, 878, 1605, 3650, 3650, 1345, 758, 1357, 1617,
        672, 750, 1541, 558, 1257, 1599, 1870, 2135, 402, 1087,
        592, 684, 1161, 430, 1092, 1497, 1475, 1489, 1095, 822,
        228, 1056, 1059, 1368, 752, 982, 1512, 1518, 987, 1782,
        494, 514, 818, 942, 965, 892, 1610, 1356, 1048, 1363,
        512, 648, 591, 1042, 761, 991, 1196, 1454, 1309, 1463,
        683, 749, 1043, 676, 841, 1396, 1133, 1138, 654, 939,
        622, 1101, 1126, 994, 361, 1077, 1203, 1318, 877, 1219,
        631, 1068, 857, 1650, 651, 477, 1650, 1419, 828, 1170,
        555, 727, 1068, 1335, 3127, 1339, 820, 1331, 1077, 429,
        504, 879, 624, 1398, 889, 889, 1392, 808, 891, 1406,
        683, 1602, 1289, 977, 578, 983, 1280, 1708, 406, 1122,
        399, 865, 1433, 1070, 1072, 764, 968, 1477, 1223, 678,
        333, 760, 935, 1638, 1010, 529, 1646, 1410, 1472, 2219,
        512, 494, 750, 1160, 1215, 610, 1870, 1868, 1628, 1169,
        572, 646, 492, 1934, 1208, 603, 1580, 1099, 1398, 1995,
        786, 789, 942, 581, 1018, 951, 1599, 1207, 731, 768,
        690, 1015, 672, 1078, 582, 504, 1693, 1438, 1108, 2897,
        768, 1267, 571, 2005, 1243, 244, 2881, 1380, 1786, 1453,
        452, 899, 1293, 903, 1311, 3100, 465, 1311, 1319, 813,
        394, 927, 942, 1103, 1358, 1104, 946, 593, 1363, 1109,
        559, 1005, 1007, 1016, 658, 1173, 1021, 1164, 623, 1028,
        564, 796, 632, 1005, 1014, 863, 2316, 1268, 938, 764,
        266, 606, 1098, 1228, 1497, 1243, 948, 1030, 1734, 1461,
        366, 585, 901, 1060, 1407, 1247, 876, 1134, 1620, 1054,
        452, 565, 542, 1729, 1479, 1479, 1016, 886, 2938, 1150,
        555, 1088, 1533, 950, 1354, 895, 834, 1019, 1021, 496,
        704, 815, 1193, 971, 973, 640, 1217, 2214, 832, 578,
        672, 1245, 579, 871, 875, 774, 872, 1273, 1027, 949,
        296, 1134, 2050, 1784, 1636, 3425, 442, 1550, 2076, 722,
        342, 982, 1259, 1846, 1848, 1848, 622, 568, 1847, 1052,
        555, 1064, 1304, 828, 746, 1343, 1075, 1329, 1078, 494,
        288, 1167, 1285, 1174, 1639, 1639, 833, 2254, 1304, 509,
        342, 719, 767, 1866, 1757, 1270, 1246, 550, 1746, 2151,
        483, 653, 694, 1509, 1459, 1410, 1218, 507, 1914, 1266,
        488, 757, 447, 2979, 1813, 1268, 1654, 539, 1849, 2109,
        522, 1097, 1085, 851, 1365, 1111, 851, 901, 961, 605,
        709, 716, 841, 728, 736, 945, 941, 862, 2845, 1057,
        512, 1323, 500, 1336, 1083, 681, 1342, 717, 1604, 1350,
        452, 1155, 1372, 1900, 1501, 3290, 311, 944, 1919, 922,
        403, 1520, 977, 2132, 1733, 3522, 1076, 276, 3335, 1547,
        559, 1374, 1101, 615, 673, 2462, 974, 795, 984, 984,
        547, 1122, 1062, 812, 1410, 951, 1140, 622, 1268, 651,
        165, 982, 1235, 938, 1334, 1366, 1659, 1578, 964, 1612,
        592, 422, 925, 847, 1139, 1112, 1387, 2036, 861, 1041,
        403, 837, 732, 770, 941, 1658, 1250, 809, 1407, 1407,
        896, 874, 1071, 381, 1568, 1722, 1437, 2192, 480, 1035,
        640, 1098, 1012, 1032, 684, 1382, 1581, 2106, 416, 865,
        559, 1005, 819, 914, 710, 770, 1418, 920, 838, 1435,
        415, 1258, 1245, 870, 1278, 3067, 770, 1021, 1287, 522,
        406, 990, 601, 1009, 1265, 1265, 1267, 759, 1017, 1277,
        968, 1182, 1329, 788, 1032, 1292, 1705, 1714, 203, 1403,
        732, 877, 1279, 471, 901, 1161, 1545, 1294, 755, 755,
        111, 931, 1378, 1185, 1933, 1648, 1148, 1714, 1873, 1307,
        406, 414, 1030, 1023, 1910, 1404, 1313, 1647, 1509, 793,
        342, 640, 575, 1088, 1241, 1349, 1161, 1350, 1756, 1502,
        559, 766, 1185, 357, 1682, 1428, 1329, 1897, 1219, 802,
        473, 909, 1164, 771, 719, 2508, 1427, 1432, 722, 782,
        342, 892, 785, 1145, 1150, 794, 1296, 1550, 973, 1057,
        208, 1036, 1326, 1343, 1606, 3395, 815, 1455, 1618, 712,
        228, 928, 890, 1046, 3499, 1711, 994, 829, 1720, 1318,
        768, 724, 1058, 636, 991, 1075, 1319, 1324, 616, 825,
        305, 1167, 1358, 899, 1587, 1587, 987, 1988, 1332, 501
    ];

    // kAcTable2.
    // csharpier-ignore
    private static ReadOnlySpan<ushort> AcTable2 =>
    [
        8, 8, 9, 10, 12, 13, 15, 17, 18, 20, 21, 23, 24, 26, 27, 29,
        31, 32, 34, 35, 37, 38, 40, 41, 43, 44, 46, 48, 49, 51, 52, 54,
        55, 57, 58, 60, 62, 63, 65, 66, 68, 69, 71, 72, 74, 75, 77, 79,
        80, 82, 83, 85, 86, 88, 89, 93, 96, 99, 102, 105, 108, 111, 114, 117,
        120, 124, 127, 130, 133, 136, 139, 142, 145, 148, 151, 155, 158, 161, 164, 167,
        170, 173, 176, 179, 184, 189, 193, 198, 203, 207, 212, 217, 221, 226, 230, 235,
        240, 244, 249, 254, 258, 263, 268, 274, 280, 286, 292, 299, 305, 311, 317, 323,
        330, 336, 342, 348, 354, 362, 370, 379, 385, 393, 401, 409, 416, 424, 432, 440
    ];

    // kLevelsFromDelta[sharpness][delta] of enc/filter_enc.c.
    // csharpier-ignore
    private static ReadOnlySpan<byte> LevelsFromDeltaTable =>
    [
        0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15,
        16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31,
        32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47,
        48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62, 63,
        0, 1, 2, 3, 5, 6, 7, 8, 9, 11, 12, 13, 14, 15, 17, 18,
        20, 21, 23, 24, 26, 27, 29, 30, 32, 33, 35, 36, 38, 39, 41, 42,
        44, 45, 47, 48, 50, 51, 53, 54, 56, 57, 59, 60, 62, 63, 63, 63,
        63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63,
        0, 1, 2, 3, 5, 6, 7, 8, 9, 11, 12, 13, 14, 16, 17, 19,
        20, 22, 23, 25, 26, 28, 29, 31, 32, 34, 35, 37, 38, 40, 41, 43,
        44, 46, 47, 49, 50, 52, 53, 55, 56, 58, 59, 61, 62, 63, 63, 63,
        63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63,
        0, 1, 2, 3, 5, 6, 7, 8, 9, 11, 12, 13, 15, 16, 18, 19,
        21, 22, 24, 25, 27, 28, 30, 31, 33, 34, 36, 37, 39, 40, 42, 43,
        45, 46, 48, 49, 51, 52, 54, 55, 57, 58, 60, 61, 63, 63, 63, 63,
        63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63,
        0, 1, 2, 3, 5, 6, 7, 8, 9, 11, 12, 14, 15, 17, 18, 20,
        21, 23, 24, 26, 27, 29, 30, 32, 33, 35, 36, 38, 39, 41, 42, 44,
        45, 47, 48, 50, 51, 53, 54, 56, 57, 59, 60, 62, 63, 63, 63, 63,
        63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63,
        0, 1, 2, 4, 5, 7, 8, 9, 11, 12, 13, 15, 16, 17, 19, 20,
        22, 23, 25, 26, 28, 29, 31, 32, 34, 35, 37, 38, 40, 41, 43, 44,
        46, 47, 49, 50, 52, 53, 55, 56, 58, 59, 61, 62, 63, 63, 63, 63,
        63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63,
        0, 1, 2, 4, 5, 7, 8, 9, 11, 12, 13, 15, 16, 18, 19, 21,
        22, 24, 25, 27, 28, 30, 31, 33, 34, 36, 37, 39, 40, 42, 43, 45,
        46, 48, 49, 51, 52, 54, 55, 57, 58, 60, 61, 63, 63, 63, 63, 63,
        63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63,
        0, 1, 2, 4, 5, 7, 8, 9, 11, 12, 14, 15, 17, 18, 20, 21,
        23, 24, 26, 27, 29, 30, 32, 33, 35, 36, 38, 39, 41, 42, 44, 45,
        47, 48, 50, 51, 53, 54, 56, 57, 59, 60, 62, 63, 63, 63, 63, 63,
        63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63
    ];
}

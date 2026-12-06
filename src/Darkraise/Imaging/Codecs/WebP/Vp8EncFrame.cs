// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/enc/frame_enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers;
using Darkraise.IO.Compression;

namespace Darkraise.Imaging.Codecs.WebP;

// One token partition: VP8BitWriter's bytes reach Output when the partition is finished.
internal sealed class Vp8EncPartition
{
    public Vp8EncPartition(int initialSize)
    {
        Output = new ArrayBufferWriter<byte>(Math.Max(initialSize, 1));
        Writer = new BoolEncoder(Output);
    }

    public ArrayBufferWriter<byte> Output { get; }

    public BoolEncoder Writer { get; }
}

// frame_enc.c. Without a target size or PSNR (do_search is 0) no pass changes q: ComputeNextQ, GetPSNR and the
// size-search branches (VP8EstimateTokenSize) are never reached and are not ported, and |dq| keeps its initial 10, so
// only the pass count and the partition 0 limit end the loops. ResetSSE, StoreSideInfo and ResetSideInfo only fill
// statistics WebPEncode is not asked for; VP8IteratorExport and VP8IteratorProgress do nothing here (no
// show_compressed, no progress hook), and VP8InitFilter and VP8StoreFilterStats nothing without autofilter
// (Vp8EncFilter).
internal static class Vp8EncFrame
{
    private const int SkipProbaThreshold = 250;

    // PARTITION0_SIZE_LIMIT: VP8_MAX_PARTITION0_SIZE less 2k of head-room, in 1/2048 bytes.
    private const ulong Partition0SizeLimit = ((1UL << 19) - 2048UL) << 11;

    // Minimum number of macroblocks before the token loop refreshes its statistics.
    private const int MinCount = 96;

    private static ReadOnlySpan<byte> AverageBytesPerMb => [50, 24, 16, 9, 7, 5, 3, 2];

    private static float Clamp(float v, float min, float max) =>
        v < min ? min
        : v > max ? max
        : v;

    private static void ResetStats(Vp8EncContext enc)
    {
        Vp8EncProba proba = enc.Proba;
        Vp8EncQuant.CalculateLevelCosts(proba);
        proba.NbSkip = 0;
    }

    public static int CalcSkipProba(ulong nb, ulong total) => (int)(total != 0 ? (total - nb) * 255 / total : 255);

    // Returns the bit-cost of coding the skip probability.
    public static int FinalizeSkipProba(Vp8EncContext enc)
    {
        ArgumentNullException.ThrowIfNull(enc);
        Vp8EncProba proba = enc.Proba;
        int nbMbs = enc.MbW * enc.MbH;
        int nbEvents = proba.NbSkip;
        int size;
        proba.SkipProba = (byte)CalcSkipProba((ulong)nbEvents, (ulong)nbMbs);
        proba.UseSkipProba = proba.SkipProba < SkipProbaThreshold;
        size = 256;
        if (proba.UseSkipProba)
        {
            size +=
                nbEvents * Vp8EncQuant.BitCost(1, proba.SkipProba) + (nbMbs - nbEvents) * Vp8EncQuant.BitCost(0, proba.SkipProba);
            size += 8 * 256;
        }
        return size;
    }

    public static int CalcTokenProba(int nb, int total) => nb != 0 ? 255 - nb * 255 / total : 255;

    // Cost of coding nb 1s and total - nb 0s with probability proba.
    public static int BranchCost(int nb, int total, int proba) =>
        nb * Vp8EncQuant.BitCost(1, proba) + (total - nb) * Vp8EncQuant.BitCost(0, proba);

    public static void ResetTokenStats(Vp8EncContext enc)
    {
        ArgumentNullException.ThrowIfNull(enc);
        enc.Proba.Stats.AsSpan().Clear();
    }

    // Deduces the probabilities for the next pass; returns the bit-cost of the probability updates.
    public static int FinalizeTokenProbas(Vp8EncProba proba)
    {
        ArgumentNullException.ThrowIfNull(proba);
        ReadOnlySpan<byte> updateProbas = Vp8Tables.CoefficientUpdateProbabilities;
        ReadOnlySpan<byte> defaultProbas = Vp8Tables.CoefficientProbabilities;
        bool hasChanged = false;
        int size = 0;
        for (int i = 0; i < proba.Stats.Length; ++i)
        {
            uint stats = proba.Stats[i];
            int nb = (int)((stats >> 0) & 0xffff);
            int total = (int)((stats >> 16) & 0xffff);
            int updateProba = updateProbas[i];
            int oldP = defaultProbas[i];
            int newP = CalcTokenProba(nb, total);
            int oldCost = BranchCost(nb, total, oldP) + Vp8EncQuant.BitCost(0, updateProba);
            int newCost = BranchCost(nb, total, newP) + Vp8EncQuant.BitCost(1, updateProba) + 8 * 256;
            bool useNewP = oldCost > newCost;
            size += Vp8EncQuant.BitCost(useNewP ? 1 : 0, updateProba);
            if (useNewP)
            {
                proba.Coeffs[i] = (byte)newP;
                hasChanged |= newP != oldP;
                size += 8 * 256;
            }
            else
            {
                proba.Coeffs[i] = (byte)oldP;
            }
        }
        proba.Dirty = hasChanged;
        return size;
    }

    public static int GetProba(int a, int b)
    {
        int total = a + b;
        return total == 0 ? 255 : (255 * a + total / 2) / total;
    }

    public static void ResetSegments(Vp8EncContext enc)
    {
        ArgumentNullException.ThrowIfNull(enc);
        for (int n = 0; n < enc.MbW * enc.MbH; ++n)
        {
            enc.MbInfo[n].Segment = 0;
        }
    }

    public static void SetSegmentProbas(Vp8EncContext enc)
    {
        ArgumentNullException.ThrowIfNull(enc);
        Span<int> p = stackalloc int[Vp8EncContext.NumMbSegments];

        for (int n = 0; n < enc.MbW * enc.MbH; ++n)
        {
            ++p[enc.MbInfo[n].Segment];
        }
        if (enc.SegmentHdr.NumSegments > 1)
        {
            byte[] probas = enc.Proba.Segments;
            probas[0] = (byte)GetProba(p[0] + p[1], p[2] + p[3]);
            probas[1] = (byte)GetProba(p[0], p[1]);
            probas[2] = (byte)GetProba(p[2], p[3]);

            enc.SegmentHdr.UpdateMap = probas[0] != 255 || probas[1] != 255 || probas[2] != 255;
            if (!enc.SegmentHdr.UpdateMap)
            {
                ResetSegments(enc);
            }
            enc.SegmentHdr.Size =
                p[0] * (Vp8EncQuant.BitCost(0, probas[0]) + Vp8EncQuant.BitCost(0, probas[1]))
                + p[1] * (Vp8EncQuant.BitCost(0, probas[0]) + Vp8EncQuant.BitCost(1, probas[1]))
                + p[2] * (Vp8EncQuant.BitCost(1, probas[0]) + Vp8EncQuant.BitCost(0, probas[2]))
                + p[3] * (Vp8EncQuant.BitCost(1, probas[0]) + Vp8EncQuant.BitCost(1, probas[2]));
        }
        else
        {
            enc.SegmentHdr.UpdateMap = false;
            enc.SegmentHdr.Size = 0;
        }
    }

    // SetLoopParams: q is clamped to [0, 100].
    public static void SetLoopParams(Vp8EncContext enc, float q)
    {
        ArgumentNullException.ThrowIfNull(enc);
        q = Clamp(q, 0f, 100f);

        Vp8EncQuant.SetSegmentParams(enc, q);
        SetSegmentProbas(enc);

        ResetStats(enc);
    }

    // Same as CodeResiduals, but only records the event distribution.
    public static void RecordResiduals(Vp8EncIterator it, Vp8ModeScore rd)
    {
        ArgumentNullException.ThrowIfNull(it);
        ArgumentNullException.ThrowIfNull(rd);
        Vp8EncContext enc = it.Enc;
        Vp8Residual res;

        it.NzToBytes();

        if (it.Mb.Type == 1)
        {
            res = Vp8EncQuant.InitResidual(0, Vp8EncQuant.TypeI16Dc, enc);
            Vp8EncQuant.SetResidualCoeffs(rd.YDcLevels, ref res);
            it.TopNz[8] = it.LeftNz[8] = Vp8EncQuant.RecordCoeffs(it.TopNz[8] + it.LeftNz[8], ref res);
            res = Vp8EncQuant.InitResidual(1, Vp8EncQuant.TypeI16Ac, enc);
        }
        else
        {
            res = Vp8EncQuant.InitResidual(0, Vp8EncQuant.TypeI4Ac, enc);
        }

        for (int y = 0; y < 4; ++y)
        {
            for (int x = 0; x < 4; ++x)
            {
                int ctx = it.TopNz[x] + it.LeftNz[y];
                Vp8EncQuant.SetResidualCoeffs(rd.YAcLevels.AsSpan((x + y * 4) * 16, 16), ref res);
                it.TopNz[x] = it.LeftNz[y] = Vp8EncQuant.RecordCoeffs(ctx, ref res);
            }
        }

        res = Vp8EncQuant.InitResidual(0, Vp8EncQuant.TypeChromaA, enc);
        for (int ch = 0; ch <= 2; ch += 2)
        {
            for (int y = 0; y < 2; ++y)
            {
                for (int x = 0; x < 2; ++x)
                {
                    int ctx = it.TopNz[4 + ch + x] + it.LeftNz[4 + ch + y];
                    Vp8EncQuant.SetResidualCoeffs(rd.UvLevels.AsSpan((ch * 2 + x + y * 2) * 16, 16), ref res);
                    it.TopNz[4 + ch + x] = it.LeftNz[4 + ch + y] = Vp8EncQuant.RecordCoeffs(ctx, ref res);
                }
            }
        }

        it.BytesToNz();
    }

    // PutCoeffs.
    private static bool PutBit(BoolEncoder bw, bool bit, int prob)
    {
        bw.WriteBool(bit, prob);
        return bit;
    }

    private static int PutCoeffs(BoolEncoder bw, int ctx, ref Vp8Residual res)
    {
        int n = res.First;
        int type = res.CoeffType;
        byte[] probas = res.Proba.Coeffs;
        ReadOnlySpan<byte> bands = Vp8Tables.Bands;
        // should be prob[VP8EncBands[n]], but it's equivalent for n=0 or 1
        int p = Vp8EncProba.ProbaIndex(type, n, ctx);
        if (!PutBit(bw, res.Last >= 0, probas[p]))
        {
            return 0;
        }

        while (n < 16)
        {
            int c = res.Coeffs[n++];
            bool sign = c < 0;
            int v = sign ? -c : c;
            if (!PutBit(bw, v != 0, probas[p + 1]))
            {
                p = Vp8EncProba.ProbaIndex(type, bands[n], 0);
                continue;
            }
            if (!PutBit(bw, v > 1, probas[p + 2]))
            {
                p = Vp8EncProba.ProbaIndex(type, bands[n], 1);
            }
            else
            {
                if (!PutBit(bw, v > 4, probas[p + 3]))
                {
                    if (PutBit(bw, v != 2, probas[p + 4]))
                    {
                        PutBit(bw, v == 4, probas[p + 5]);
                    }
                }
                else if (!PutBit(bw, v > 10, probas[p + 6]))
                {
                    if (!PutBit(bw, v > 6, probas[p + 7]))
                    {
                        PutBit(bw, v == 6, 159);
                    }
                    else
                    {
                        PutBit(bw, v >= 9, 165);
                        PutBit(bw, (v & 1) == 0, 145);
                    }
                }
                else
                {
                    int mask;
                    ReadOnlySpan<byte> tab;
                    if (v < 3 + (8 << 1))
                    {
                        PutBit(bw, false, probas[p + 8]);
                        PutBit(bw, false, probas[p + 9]);
                        v -= 3 + (8 << 0);
                        mask = 1 << 2;
                        tab = Vp8Tables.Cat3;
                    }
                    else if (v < 3 + (8 << 2))
                    {
                        PutBit(bw, false, probas[p + 8]);
                        PutBit(bw, true, probas[p + 9]);
                        v -= 3 + (8 << 1);
                        mask = 1 << 3;
                        tab = Vp8Tables.Cat4;
                    }
                    else if (v < 3 + (8 << 3))
                    {
                        PutBit(bw, true, probas[p + 8]);
                        PutBit(bw, false, probas[p + 10]);
                        v -= 3 + (8 << 2);
                        mask = 1 << 4;
                        tab = Vp8Tables.Cat5;
                    }
                    else
                    {
                        PutBit(bw, true, probas[p + 8]);
                        PutBit(bw, true, probas[p + 10]);
                        v -= 3 + (8 << 3);
                        mask = 1 << 10;
                        tab = Vp8Tables.Cat6;
                    }
                    int t = 0;
                    while (mask != 0)
                    {
                        PutBit(bw, (v & mask) != 0, tab[t++]);
                        mask >>= 1;
                    }
                }
                p = Vp8EncProba.ProbaIndex(type, bands[n], 2);
            }
            PutBit(bw, sign, 128);
            if (n == 16 || !PutBit(bw, n <= res.Last, probas[p]))
            {
                return 1;
            }
        }
        return 1;
    }

    // CodeResiduals; luma_bits, uv_bits and bit_count feed only the statistics and are not kept.
    private static void CodeResiduals(BoolEncoder bw, Vp8EncIterator it, Vp8ModeScore rd)
    {
        Vp8EncContext enc = it.Enc;
        Vp8Residual res;
        bool i16 = it.Mb.Type == 1;

        it.NzToBytes();

        if (i16)
        {
            res = Vp8EncQuant.InitResidual(0, Vp8EncQuant.TypeI16Dc, enc);
            Vp8EncQuant.SetResidualCoeffs(rd.YDcLevels, ref res);
            it.TopNz[8] = it.LeftNz[8] = PutCoeffs(bw, it.TopNz[8] + it.LeftNz[8], ref res);
            res = Vp8EncQuant.InitResidual(1, Vp8EncQuant.TypeI16Ac, enc);
        }
        else
        {
            res = Vp8EncQuant.InitResidual(0, Vp8EncQuant.TypeI4Ac, enc);
        }

        for (int y = 0; y < 4; ++y)
        {
            for (int x = 0; x < 4; ++x)
            {
                int ctx = it.TopNz[x] + it.LeftNz[y];
                Vp8EncQuant.SetResidualCoeffs(rd.YAcLevels.AsSpan((x + y * 4) * 16, 16), ref res);
                it.TopNz[x] = it.LeftNz[y] = PutCoeffs(bw, ctx, ref res);
            }
        }

        res = Vp8EncQuant.InitResidual(0, Vp8EncQuant.TypeChromaA, enc);
        for (int ch = 0; ch <= 2; ch += 2)
        {
            for (int y = 0; y < 2; ++y)
            {
                for (int x = 0; x < 2; ++x)
                {
                    int ctx = it.TopNz[4 + ch + x] + it.LeftNz[4 + ch + y];
                    Vp8EncQuant.SetResidualCoeffs(rd.UvLevels.AsSpan((ch * 2 + x + y * 2) * 16, 16), ref res);
                    it.TopNz[4 + ch + x] = it.LeftNz[4 + ch + y] = PutCoeffs(bw, ctx, ref res);
                }
            }
        }

        it.BytesToNz();
    }

    // RecordTokens.
    private static void RecordTokens(Vp8EncIterator it, Vp8ModeScore rd, Vp8TokenBuffer tokens)
    {
        Vp8EncContext enc = it.Enc;
        Vp8Residual res;

        it.NzToBytes();
        if (it.Mb.Type == 1)
        {
            int ctx = it.TopNz[8] + it.LeftNz[8];
            res = Vp8EncQuant.InitResidual(0, Vp8EncQuant.TypeI16Dc, enc);
            Vp8EncQuant.SetResidualCoeffs(rd.YDcLevels, ref res);
            it.TopNz[8] = it.LeftNz[8] = Vp8EncTokens.RecordCoeffTokens(ctx, ref res, tokens);
            res = Vp8EncQuant.InitResidual(1, Vp8EncQuant.TypeI16Ac, enc);
        }
        else
        {
            res = Vp8EncQuant.InitResidual(0, Vp8EncQuant.TypeI4Ac, enc);
        }

        for (int y = 0; y < 4; ++y)
        {
            for (int x = 0; x < 4; ++x)
            {
                int ctx = it.TopNz[x] + it.LeftNz[y];
                Vp8EncQuant.SetResidualCoeffs(rd.YAcLevels.AsSpan((x + y * 4) * 16, 16), ref res);
                it.TopNz[x] = it.LeftNz[y] = Vp8EncTokens.RecordCoeffTokens(ctx, ref res, tokens);
            }
        }

        res = Vp8EncQuant.InitResidual(0, Vp8EncQuant.TypeChromaA, enc);
        for (int ch = 0; ch <= 2; ch += 2)
        {
            for (int y = 0; y < 2; ++y)
            {
                for (int x = 0; x < 2; ++x)
                {
                    int ctx = it.TopNz[4 + ch + x] + it.LeftNz[4 + ch + y];
                    Vp8EncQuant.SetResidualCoeffs(rd.UvLevels.AsSpan((ch * 2 + x + y * 2) * 16, 16), ref res);
                    it.TopNz[4 + ch + x] = it.LeftNz[4 + ch + y] = Vp8EncTokens.RecordCoeffTokens(ctx, ref res, tokens);
                }
            }
        }
        it.BytesToNz();
    }

    // OneStatPass: returns size_p0. Its size and distortion sums are read only by the size or PSNR search.
    private static ulong OneStatPass(Vp8EncContext enc, Vp8RdLevel rdOpt, int nbMbs, float q, CancellationToken ct)
    {
        ulong sizeP0 = 0;
        var it = new Vp8EncIterator(enc, ct);
        var info = new Vp8ModeScore();
        SetLoopParams(enc, q);
        do
        {
            it.Import();
            if (Vp8EncQuant.Decimate(it, info, rdOpt))
            {
                // Just record the number of skips and act like skip_proba is not used.
                ++enc.Proba.NbSkip;
            }
            RecordResiduals(it, info);
            sizeP0 += (ulong)info.H;
            it.SaveBoundary();
        } while (it.Next() && --nbMbs > 0);

        sizeP0 += (ulong)enc.SegmentHdr.Size;
        return sizeP0;
    }

    // InitPassStats' q: the quality clamped to [qmin, qmax], WebPConfigInit's 0 and 100.
    private static float PassQuality(Vp8EncContext enc) => Clamp(enc.ConfigQuality, 0f, 100f);

    // StatLoop: collects statistics only (skips, token usage) to decide the probabilities.
    private static void StatLoop(Vp8EncContext enc, CancellationToken ct)
    {
        int method = enc.Method;
        bool doSearch = enc.DoSearch;
        bool fastProbe = (method == 0 || method == 3) && !doSearch;
        int numPassLeft = enc.Pass;
        Vp8RdLevel rdOpt = method >= 3 || doSearch ? Vp8RdLevel.Basic : Vp8RdLevel.None;
        int nbMbs = enc.MbW * enc.MbH;
        float q = PassQuality(enc);

        ResetTokenStats(enc);

        // Fast mode: quick analysis pass over few mbs. Better than nothing.
        if (fastProbe)
        {
            if (method == 3)
            {
                nbMbs = nbMbs > 200 ? nbMbs >> 1 : 100;
            }
            else
            {
                nbMbs = nbMbs > 200 ? nbMbs >> 2 : 50;
            }
        }

        while (numPassLeft-- > 0)
        {
            bool isLastPass = numPassLeft == 0 || enc.MaxI4HeaderBits == 0;
            ulong sizeP0 = OneStatPass(enc, rdOpt, nbMbs, q, ct);
            // At RdLevel.None VP8Decimate leaves every header cost at 0, so a picture with one segment (no map cost)
            // returns here and keeps its probabilities unfinalized, as libwebp does.
            if (sizeP0 == 0)
            {
                return;
            }
            if (enc.MaxI4HeaderBits > 0 && sizeP0 > Partition0SizeLimit)
            {
                ++numPassLeft;
                enc.MaxI4HeaderBits >>= 1; // strengthen header bit limitation...
                continue; // ...and start over
            }
            if (isLastPass)
            {
                break;
            }
        }
        FinalizeSkipProba(enc);
        FinalizeTokenProbas(enc.Proba);
        Vp8EncQuant.CalculateLevelCosts(enc.Proba); // finalize costs
    }

    // PreLoopInitialize: one bit writer per partition.
    private static void PreLoopInitialize(Vp8EncContext enc)
    {
        int averageBytesPerMb = AverageBytesPerMb[enc.BaseQuant >> 4];
        int bytesPerParts = enc.MbW * enc.MbH * averageBytesPerMb / enc.NumParts;
        enc.Parts = new Vp8EncPartition[enc.NumParts];
        for (int p = 0; p < enc.NumParts; ++p)
        {
            enc.Parts[p] = new Vp8EncPartition(bytesPerParts);
        }
    }

    // PostLoopFinalize.
    private static void PostLoopFinalize(Vp8EncContext enc)
    {
        for (int p = 0; p < enc.NumParts; ++p)
        {
            enc.Parts[p].Writer.FinishLibWebP();
        }
        Vp8EncFilter.AdjustFilterStrength(enc);
    }

    private static void ResetAfterSkip(Vp8EncIterator it)
    {
        if (it.Mb.Type == 1)
        {
            it.Enc.Nz[it.NzIndex] = 0; // reset all predictors
            it.LeftNz[8] = 0;
        }
        else
        {
            it.Enc.Nz[it.NzIndex] &= 1u << 24; // preserve the dc_nz bit
        }
    }

    // VP8EncLoop: StatLoop, then the final coding pass. The hook hears each macroblock's partition and position.
    public static void EncLoop(Vp8EncContext enc, Action<int, int, long>? hook, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(enc);
        PreLoopInitialize(enc);

        StatLoop(enc, ct);

        var it = new Vp8EncIterator(enc, ct);
        var info = new Vp8ModeScore();
        do
        {
            bool dontUseSkip = !enc.Proba.UseSkipProba;
            Vp8RdLevel rdOpt = enc.RdOptLevel;
            int partition = it.Y & (enc.NumParts - 1);
            BoolEncoder bw = enc.Parts[partition].Writer;

            it.Import();
            hook?.Invoke(partition, it.MbIndex, bw.ByteCountLibWebP);
            // Warning! order is important: first call VP8Decimate() and
            // *then* decide how to code the skip decision if there's one.
            if (!Vp8EncQuant.Decimate(it, info, rdOpt) || dontUseSkip)
            {
                CodeResiduals(bw, it, info);
            }
            else
            {
                ResetAfterSkip(it);
            }
            it.SaveBoundary();
        } while (it.Next());

        PostLoopFinalize(enc);
    }

    // VP8EncTokenLoop: a single partition, no skip probability and rd_opt at least basic.
    public static void TokenLoop(Vp8EncContext enc, Action<int, int, long>? hook, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(enc);
        // Roughly refresh the proba eight times per pass
        int maxCount = (enc.MbW * enc.MbH) >> 3;
        int numPassLeft = enc.Pass;
        Vp8EncProba proba = enc.Proba;
        Vp8RdLevel rdOpt = enc.RdOptLevel;
        float q = PassQuality(enc);
        var starts = new List<int>(enc.MbW * enc.MbH);
        var info = new Vp8ModeScore();

        PreLoopInitialize(enc);

        if (maxCount < MinCount)
            maxCount = MinCount;

        while (numPassLeft-- > 0)
        {
            bool isLastPass = numPassLeft == 0 || enc.MaxI4HeaderBits == 0;
            ulong sizeP0 = 0;
            int cnt = maxCount;
            var it = new Vp8EncIterator(enc, ct);
            SetLoopParams(enc, q);
            if (isLastPass)
            {
                ResetTokenStats(enc);
            }
            enc.Tokens.Clear();
            starts.Clear();
            do
            {
                it.Import();
                if (--cnt < 0)
                {
                    FinalizeTokenProbas(proba);
                    Vp8EncQuant.CalculateLevelCosts(proba); // refresh cost tables for rd-opt
                    cnt = maxCount;
                }
                Vp8EncQuant.Decimate(it, info, rdOpt);
                starts.Add(enc.Tokens.Count);
                RecordTokens(it, info, enc.Tokens);
                sizeP0 += (ulong)info.H;
                it.SaveBoundary();
            } while (it.Next());

            sizeP0 += (ulong)enc.SegmentHdr.Size;
            if (enc.MaxI4HeaderBits > 0 && sizeP0 > Partition0SizeLimit)
            {
                ++numPassLeft;
                enc.MaxI4HeaderBits >>= 1; // strengthen header bit limitation...
                continue; // ...and start over
            }
            if (isLastPass)
            {
                break; // done
            }
        }
        FinalizeTokenProbas(proba);
        Vp8EncTokens.EmitTokens(enc.Tokens, enc.Parts[0].Writer, proba.Coeffs, starts, hook);
        PostLoopFinalize(enc);
    }
}

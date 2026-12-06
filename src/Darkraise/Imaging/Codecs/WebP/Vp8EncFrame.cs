// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/enc/frame_enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.WebP;

// The statistics and probability parts of frame_enc.c. ResetSSE only clears WEBP_DISABLE_STATS accumulators and is
// not ported.
internal static class Vp8EncFrame
{
    private const int SkipProbaThreshold = 250;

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
}

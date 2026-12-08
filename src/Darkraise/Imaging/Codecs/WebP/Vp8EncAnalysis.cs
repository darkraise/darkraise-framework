// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/enc/analysis_enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.WebP;

// VP8EncAnalyze with thread_level 0: one segment job over every row, run on the calling thread.
internal static class Vp8EncAnalysis
{
    private const int MaxItersKMeans = 6;
    private const int MaxAlpha = 255;
    private const int AlphaScale = 2 * MaxAlpha;
    private const int DefaultAlpha = -1;
    private const int MaxIntra16Mode = 2;
    private const int MaxUvMode = 2;

    private static int Clip(int v, int m, int mm) =>
        v < m ? m
        : v > mm ? mm
        : v;

    // Replaces isolated blocks by the majority of their neighbours.
    private static void SmoothSegmentMap(Vp8EncContext enc)
    {
        int w = enc.MbW;
        int h = enc.MbH;
        const int majorityCnt3x3Grid = 5;
        byte[] tmp = new byte[w * h];
        Span<int> cnt = stackalloc int[Vp8EncContext.NumMbSegments];
        Vp8MbInfo[] info = enc.MbInfo;

        for (int y = 1; y < h - 1; ++y)
        {
            for (int x = 1; x < w - 1; ++x)
            {
                cnt.Clear();
                int mb = x + w * y;
                int majoritySeg = info[mb].Segment;
                cnt[info[mb - w - 1].Segment]++;
                cnt[info[mb - w + 0].Segment]++;
                cnt[info[mb - w + 1].Segment]++;
                cnt[info[mb - 1].Segment]++;
                cnt[info[mb + 1].Segment]++;
                cnt[info[mb + w - 1].Segment]++;
                cnt[info[mb + w + 0].Segment]++;
                cnt[info[mb + w + 1].Segment]++;
                for (int n = 0; n < Vp8EncContext.NumMbSegments; ++n)
                {
                    if (cnt[n] >= majorityCnt3x3Grid)
                    {
                        majoritySeg = n;
                        break;
                    }
                }
                tmp[x + y * w] = (byte)majoritySeg;
            }
        }
        for (int y = 1; y < h - 1; ++y)
        {
            for (int x = 1; x < w - 1; ++x)
            {
                info[x + w * y].Segment = tmp[x + y * w];
            }
        }
    }

    private static void SetSegmentAlphas(Vp8EncContext enc, ReadOnlySpan<int> centers, int mid)
    {
        int nb = enc.SegmentHdr.NumSegments;
        int min = centers[0],
            max = centers[0];

        if (nb > 1)
        {
            for (int n = 0; n < nb; ++n)
            {
                if (min > centers[n])
                {
                    min = centers[n];
                }
                if (max < centers[n])
                {
                    max = centers[n];
                }
            }
        }
        if (max == min)
        {
            max = min + 1;
        }
        for (int n = 0; n < nb; ++n)
        {
            int alpha = 255 * (centers[n] - mid) / (max - min);
            int beta = 255 * (centers[n] - min) / (max - min);
            enc.Dqm[n].Alpha = Clip(alpha, -127, 127);
            enc.Dqm[n].Beta = Clip(beta, 0, 255);
        }
    }

    private static int FinalAlphaValue(int alpha)
    {
        alpha = MaxAlpha - alpha;
        return Clip(alpha, 0, MaxAlpha);
    }

    private static int GetAlpha(Vp8Histogram histo)
    {
        // Values outside [0, MAX_ALPHA], mostly noise, are clipped later.
        int maxValue = histo.MaxValue;
        int lastNonZero = histo.LastNonZero;
        return maxValue > 1 ? AlphaScale * lastNonZero / maxValue : 0;
    }

    // A simplified k-means over the alpha histogram.
    private static void AssignSegments(Vp8EncContext enc, ReadOnlySpan<int> alphas)
    {
        int nb =
            enc.SegmentHdr.NumSegments < Vp8EncContext.NumMbSegments ? enc.SegmentHdr.NumSegments : Vp8EncContext.NumMbSegments;
        Span<int> centers = stackalloc int[Vp8EncContext.NumMbSegments];
        int weightedAverage = 0;
        Span<int> map = stackalloc int[MaxAlpha + 1];
        int a,
            n,
            k;
        int minA,
            maxA,
            rangeA;
        Span<int> accum = stackalloc int[Vp8EncContext.NumMbSegments];
        Span<int> distAccum = stackalloc int[Vp8EncContext.NumMbSegments];

        for (n = 0; n <= MaxAlpha && alphas[n] == 0; ++n) { }
        minA = n;
        for (n = MaxAlpha; n > minA && alphas[n] == 0; --n) { }
        maxA = n;
        rangeA = maxA - minA;

        for (k = 0, n = 1; k < nb; ++k, n += 2)
        {
            centers[k] = minA + (n * rangeA) / (2 * nb);
        }

        for (k = 0; k < MaxItersKMeans; ++k)
        {
            int totalWeight;
            int displaced;
            for (n = 0; n < nb; ++n)
            {
                accum[n] = 0;
                distAccum[n] = 0;
            }
            n = 0;
            for (a = minA; a <= maxA; ++a)
            {
                if (alphas[a] != 0)
                {
                    while (n + 1 < nb && Math.Abs(a - centers[n + 1]) < Math.Abs(a - centers[n]))
                    {
                        n++;
                    }
                    map[a] = n;
                    distAccum[n] += a * alphas[a];
                    accum[n] += alphas[a];
                }
            }
            displaced = 0;
            weightedAverage = 0;
            totalWeight = 0;
            for (n = 0; n < nb; ++n)
            {
                if (accum[n] != 0)
                {
                    int newCenter = (distAccum[n] + accum[n] / 2) / accum[n];
                    displaced += Math.Abs(centers[n] - newCenter);
                    centers[n] = newCenter;
                    weightedAverage += newCenter * accum[n];
                    totalWeight += accum[n];
                }
            }
            weightedAverage = (weightedAverage + totalWeight / 2) / totalWeight;
            if (displaced < 5)
            {
                break;
            }
        }

        for (n = 0; n < enc.MbW * enc.MbH; ++n)
        {
            ref Vp8MbInfo mb = ref enc.MbInfo[n];
            int alpha = mb.Alpha;
            mb.Segment = (byte)map[alpha];
            mb.Alpha = (byte)centers[map[alpha]];
        }

        if (nb > 1)
        {
            bool smooth = (enc.Preprocessing & 1) != 0;
            if (smooth)
            {
                SmoothSegmentMap(enc);
            }
        }

        SetSegmentAlphas(enc, centers, weightedAverage);
    }

    private static int MbAnalyzeBestIntra16Mode(Vp8EncIterator it)
    {
        const int maxMode = MaxIntra16Mode;
        int bestAlpha = DefaultAlpha;
        int bestMode = 0;

        Vp8EncQuant.MakeLuma16Preds(it);
        for (int mode = 0; mode < maxMode; ++mode)
        {
            Vp8Histogram histo = Vp8EncDsp.CollectHistogram(
                it.YuvIn.AsSpan(Vp8EncDsp.YOff),
                it.YuvP.AsSpan(Vp8EncQuant.I16ModeOffsets[mode]),
                0,
                16
            );
            int alpha = GetAlpha(histo);
            if (alpha > bestAlpha)
            {
                bestAlpha = alpha;
                bestMode = mode;
            }
        }
        it.SetIntra16Mode(bestMode);
        return bestAlpha;
    }

    private static int FastMbAnalyze(Vp8EncIterator it)
    {
        // Empirical cut-off in [8, 17]: intra4 is favoured at high quality, intra16 at low quality.
        int q = (int)it.Enc.ConfigQuality;
        uint kThreshold = (uint)(8 + (17 - 8) * q / 100);
        Span<uint> dc = stackalloc uint[16];
        uint m,
            m2;
        int k;
        for (k = 0; k < 16; k += 4)
        {
            Vp8EncDsp.Mean16x4(it.YuvIn.AsSpan(Vp8EncDsp.YOff + k * Vp8EncDsp.Bps), dc[k..]);
        }
        for (m = 0, m2 = 0, k = 0; k < 16; ++k)
        {
            m += dc[k];
            m2 += dc[k] * dc[k];
        }
        if (kThreshold * m2 < m * m)
        {
            it.SetIntra16Mode(0);
        }
        else
        {
            Span<byte> modes = stackalloc byte[16];
            it.SetIntra4Mode(modes);
        }
        return 0;
    }

    private static int MbAnalyzeBestUvMode(Vp8EncIterator it)
    {
        int bestAlpha = DefaultAlpha;
        int smallestAlpha = 0;
        int bestMode = 0;
        const int maxMode = MaxUvMode;

        Vp8EncQuant.MakeChroma8Preds(it);
        for (int mode = 0; mode < maxMode; ++mode)
        {
            Vp8Histogram histo = Vp8EncDsp.CollectHistogram(
                it.YuvIn.AsSpan(Vp8EncDsp.UOff),
                it.YuvP.AsSpan(Vp8EncQuant.UvModeOffsets[mode]),
                16,
                16 + 4 + 4
            );
            int alpha = GetAlpha(histo);
            if (alpha > bestAlpha)
            {
                bestAlpha = alpha;
            }
            // The best prediction mode tends to be the one with the smallest alpha.
            if (mode == 0 || alpha < smallestAlpha)
            {
                smallestAlpha = alpha;
                bestMode = mode;
            }
        }
        it.SetIntraUVMode(bestMode);
        return bestAlpha;
    }

    private static void MbAnalyze(Vp8EncIterator it, Span<int> alphas, ref int alpha, ref int uvAlpha)
    {
        Vp8EncContext enc = it.Enc;
        int bestAlpha,
            bestUvAlpha;

        it.SetIntra16Mode(0);
        it.SetSkip(false);
        it.SetSegment(0);

        if (enc.Method <= 1)
        {
            bestAlpha = FastMbAnalyze(it);
        }
        else
        {
            bestAlpha = MbAnalyzeBestIntra16Mode(it);
        }
        bestUvAlpha = MbAnalyzeBestUvMode(it);

        bestAlpha = (3 * bestAlpha + bestUvAlpha + 2) >> 2;
        bestAlpha = FinalAlphaValue(bestAlpha);
        alphas[bestAlpha]++;
        it.Mb.Alpha = (byte)bestAlpha;

        alpha += bestAlpha;
        uvAlpha += bestUvAlpha;
    }

    private static void DefaultMbInfo(ref Vp8MbInfo mb)
    {
        mb.Type = 1;
        mb.UvMode = 0;
        mb.Skip = false;
        mb.Segment = 0;
        mb.Alpha = 0;
    }

    private static void ResetAllMbInfo(Vp8EncContext enc)
    {
        for (int n = 0; n < enc.MbW * enc.MbH; ++n)
        {
            DefaultMbInfo(ref enc.MbInfo[n]);
        }
        enc.Dqm[0].Alpha = 0;
        enc.Dqm[0].Beta = 0;
        enc.Alpha = 0;
        enc.UvAlpha = 0;
    }

    // VP8EncAnalyze.
    public static void Analyze(Vp8EncContext enc, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(enc);
        bool doSegments = enc.EmulateJpegSize || enc.SegmentHdr.NumSegments > 1 || enc.Method <= 1;
        if (doSegments)
        {
            int lastRow = enc.MbH;
            int totalMb = lastRow * enc.MbW;
            int[] alphas = new int[MaxAlpha + 1];
            int alpha = 0,
                uvAlpha = 0;
            Vp8EncIterator it = new(enc, cancellationToken);
            it.SetRow(0);
            it.SetCountDown(lastRow * enc.MbW);
            if (!it.IsDone)
            {
                byte[] scratch = new byte[32];
                do
                {
                    // Pretends the reconstruction is lossless.
                    it.Import(scratch);
                    MbAnalyze(it, alphas, ref alpha, ref uvAlpha);
                } while (it.Next());
            }
            enc.Alpha = alpha / totalMb;
            enc.UvAlpha = uvAlpha / totalMb;
            AssignSegments(enc, alphas);
        }
        else
        {
            ResetAllMbInfo(enc);
        }
    }
}

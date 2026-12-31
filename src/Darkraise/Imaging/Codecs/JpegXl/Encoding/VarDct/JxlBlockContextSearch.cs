// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_heuristics.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

internal static class JxlBlockContextSearch
{
    private const int MaxQuant = JxlQuantizer.QuantMax;

    // FindBestBlockEntropyModel: block contexts by the order of the transform and, in a large picture, by which side of
    // the median its quant value lies on; the rarest are merged until few enough are left. A small picture and effort 3
    // keep the default map.
    public static JxlBlockContexts Choose(JxlVarDctState state, JxlEncoderParameters parameters)
    {
        int total = state.QuantField.Length;
        int blocksPerContext = (int)((1 << 10) * parameters.Distance);
        if (parameters.Effort < 4 || total < blocksPerContext)
        {
            return JxlBlockContexts.Default;
        }

        int[] orders = new int[JxlCoeffOrder.NumOrders * MaxQuant];
        int[] quants = new int[MaxQuant];
        for (int i = 0; i < total; i++)
        {
            int order = JxlCoeffOrder.StrategyOrder((JxlAcStrategyType)(state.Strategy[i] >> 1));
            int quant = state.QuantField[i] - 1;
            orders[(order * MaxQuant) + quant]++;
            quants[quant]++;
        }

        int segments = total < (int)((1 << 13) * parameters.Distance) ? 1 : 2;
        List<int> thresholds = Split(quants, total, segments);
        int[] counts = CountSegments(orders, thresholds);
        int most = Math.Clamp(total / blocksPerContext / 2, 2, 9);
        int mostChroma = Math.Clamp(total / blocksPerContext / 3, 1, 5);
        int[] luma = Merge(counts, most);
        int lumaContexts = luma.Max() + 1;

        byte[] map = new byte[3 * luma.Length];
        for (int i = 0; i < map.Length; i++)
        {
            int context = luma[i % luma.Length];
            map[i] = (byte)(i < luma.Length ? context : lumaContexts + Math.Min(context, mostChroma - 1));
        }

        return new JxlBlockContexts(
            [
                [],
                [],
                [],
            ],
            [.. thresholds.Select(threshold => (uint)threshold)],
            map,
            map.Max() + 1
        );
    }

    // The quant values that cut the blocks into segments of about equal size.
    private static List<int> Split(int[] quants, int total, int segments)
    {
        List<int> thresholds = [];
        int sum = 0;
        int next = 1;
        int lastCut = MaxQuant;
        int cut = total / segments;
        for (int quant = 0; quant < quants.Length; quant++)
        {
            sum += quants[quant];
            if (sum > cut)
            {
                if (quant != 0)
                {
                    thresholds.Add(quant);
                }

                lastCut = quant;
                while (sum > cut)
                {
                    next++;
                    cut = (int)((long)total * next / segments);
                }
            }
            else if (next > thresholds.Count + 1 && quant - 1 == lastCut && quant != 0)
            {
                thresholds.Add(quant);
            }
        }

        return thresholds;
    }

    // The number of blocks by order, then segment.
    private static int[] CountSegments(int[] orders, List<int> thresholds)
    {
        int segments = thresholds.Count + 1;
        int[] counts = new int[JxlCoeffOrder.NumOrders * segments];
        int segment = 0;
        for (int quant = 0; quant < MaxQuant; quant++)
        {
            if (segment < thresholds.Count && quant == thresholds[segment])
            {
                segment++;
            }

            for (int order = 0; order < JxlCoeffOrder.NumOrders; order++)
            {
                counts[(order * segments) + segment] += orders[(order * MaxQuant) + quant];
            }
        }

        return counts;
    }

    // Merges the rarest entry into the next rarer one until at most `most` are left; gives each entry its cluster's
    // number, in the order the clusters first appear. libjxl's std::sort leaves the order of equal counts open; here the
    // entry with the higher number is the rarer.
    private static int[] Merge(int[] counts, int most)
    {
        int[] target = [.. Enumerable.Range(0, counts.Length)];
        List<int> clusters = [.. target];
        while (clusters.Count > most)
        {
            clusters = [.. clusters.OrderByDescending(cluster => counts[cluster])];
            int rarest = clusters[^1];
            int kept = clusters[^2];
            counts[kept] += counts[rarest];
            counts[rarest] = 0;
            target[rarest] = kept;
            clusters.RemoveAt(clusters.Count - 1);
        }

        int[] number = new int[counts.Length];
        Array.Fill(number, -1);
        int used = 0;
        int[] result = new int[counts.Length];
        for (int i = 0; i < result.Length; i++)
        {
            int cluster = i;
            while (target[cluster] != cluster)
            {
                cluster = target[cluster];
            }

            if (number[cluster] < 0)
            {
                number[cluster] = used++;
            }

            result[i] = number[cluster];
        }

        return result;
    }
}

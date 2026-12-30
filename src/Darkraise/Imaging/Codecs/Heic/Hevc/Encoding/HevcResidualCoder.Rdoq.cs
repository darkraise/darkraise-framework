// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/rdo.c, src/context.c, src/scalinglist.c
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.Imaging.Codecs.Heic.Hevc.Simd;
using Darkraise.Imaging.Codecs.Heic.Hevc.Transform;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// Rate-distortion optimised quantisation (kvz_rdoq) of a block of 8 to 32 samples a side. Every double is computed and
// added in Kvazaar's order, because the last bit of a cost can turn a decision; what is left out is only work whose result
// nothing reads. Rates are in 1/32768 bit.
internal static partial class HevcResidualCoder
{
    private const int OneBit = 1 << 15;
    private const int MaxRice = 4;

    // How many levels of a group code a greater-than-one flag.
    private const int GreaterOneFlags = 8;

    // The chroma contexts follow the luma ones of the same element at these distances.
    private const int ChromaCbf = 5;
    private const int ChromaLast = 15;
    private const int ChromaGroup = 2;
    private const int ChromaSignificance = 28;
    private const int ChromaGreaterOne = 16;
    private const int ChromaGreaterTwo = 4;

    // Significance classes: 0 to 2 are the context increments of a group by a coefficient's place and the neighbouring
    // groups, 4 to 6 the same in the DC group, whose luma contexts are others.
    private const int DcClass = 3;
    private const int DcGroupClasses = 4;
    private const int LastClass = 7;
    private const int ClassCount = 8;

    // sigCtx of 9.3.4.2.5 for blocks above 4x4, before the offsets: by whether the groups to the right (1) and below (2)
    // are coded, then the same for the DC group.
    // csharpier-ignore
    private static ReadOnlySpan<byte> SignificanceClasses =>
    [
        2, 1, 1, 0, 1, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0,
        2, 2, 2, 2, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0,
        2, 1, 0, 0, 2, 1, 0, 0, 2, 1, 0, 0, 2, 1, 0, 0,
        2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2,
        3, 5, 5, 4, 5, 5, 4, 4, 5, 4, 4, 4, 4, 4, 4, 4,
        3, 6, 6, 6, 5, 5, 5, 5, 4, 4, 4, 4, 4, 4, 4, 4,
        3, 5, 4, 4, 6, 5, 4, 4, 6, 5, 4, 4, 6, 5, 4, 4,
        3, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6,
    ];

    // The prefix of last_sig_coeff_x_prefix and _y_prefix by position (g_group_idx).
    private static ReadOnlySpan<byte> LastPrefixes =>
        [0, 1, 2, 3, 4, 4, 5, 5, 6, 6, 6, 6, 7, 7, 7, 7, 8, 8, 8, 8, 8, 8, 8, 8, 9, 9, 9, 9, 9, 9, 9, 9];

    [SkipLocalsInit]
    private static void QuantizeOptimised(
        ReadOnlySpan<short> coefficients,
        Span<short> levels,
        in HevcTuParameters tu,
        ReadOnlySpan<byte> contexts
    )
    {
        ReadOnlySpan<int> bits = HevcEntropyBits.Table;
        bool isLuma = tu.Component == 0;
        int log2Size = tu.Log2Size;
        int size = 1 << log2Size;
        int count = size * size;
        int transformShift = TransformShift(tu);
        int qp = ScaledQp(tu);
        int scale = QuantScales[qp % 6];
        int shift = QuantShift + (qp / 6) + transformShift;
        double lambda = tu.Lambda;
        levels[..count].Clear();

        // A magnitude above this limit has a rounded level above zero.
        ulong significant = HevcEncoderSimd.GroupsAbove(coefficients, size, ((1 << (shift - 1)) - 1) / scale);
        if (significant == 0)
            return;

        // scalinglist_set_err_scale: the divisions keep its order.
        double errorScale = OneBit * Math.ScaleB(1, -2 * transformShift) / scale / scale / (1 << (2 * (tu.BitDepth - 8)));

        Span<double> flagCosts = stackalloc double[2 * ClassCount];
        Span<int> flagRates = stackalloc int[ClassCount];
        SignificanceCosts(contexts, tu, flagCosts, flagRates);
        Span<int> levelRates = stackalloc int[LevelState.RateCount];
        LevelRates(contexts, isLuma, levelRates);
        var costs = new BlockCosts(scale, shift, errorScale, lambda, flagCosts, flagRates, levelRates);

        ReadOnlySpan<byte> scan = HevcScan.Order(tu.Scan, 4);
        ReadOnlySpan<byte> groupScan = HevcScan.Order(tu.Scan, size >> 2);
        ReadOnlySpan<byte> groupContexts = contexts.Slice(HevcContexts.SigCoeffGroupFlag + (isLuma ? 0 : ChromaGroup), 2);

        // By scan position, and only in the significant groups.
        Span<Decision> decisions = stackalloc Decision[count];
        Span<Group> groups = stackalloc Group[groupScan.Length];
        Span<int> scaled = stackalloc int[32];
        Span<double> distortions = stackalloc double[16];

        int lastGroup = groupScan.Length - 1;
        while (((significant >> Cell(groupScan[lastGroup], log2Size)) & 1) == 0)
            lastGroup--;

        var totals = new Totals();
        ulong coded = 0;
        int contextSet = 0;
        int lastPosition = 0;
        for (int g = lastGroup; g >= 0; g--)
        {
            int cell = Cell(groupScan[g], log2Size);
            int neighbours = CodedNeighbours(coded, cell);
            ReadOnlySpan<byte> classes = Classes(neighbours, g);
            HevcEncoderSimd.ScaleGroup(
                coefficients[Corner(cell, size)..],
                size,
                scale,
                shift,
                errorScale,
                scaled[..16],
                scaled[16..],
                distortions
            );
            totals.StartGroup();
            var state = new LevelState(contextSet);
            if (((significant >> cell) & 1) == 0)
            {
                AddZeros(scan, classes, distortions, flagCosts, ref totals);
            }
            else
            {
                int start = 15;
                if (g == lastGroup)
                {
                    while (scaled[16 + scan[start]] == 0)
                        start--;
                    lastPosition = (g << 4) + start;
                    contextSet = lastPosition > 0 && isLuma ? 2 : 0;
                    state = new LevelState(contextSet);
                }

                DecideLevels(
                    costs,
                    scan,
                    classes,
                    scaled,
                    distortions,
                    start,
                    g == lastGroup,
                    ref state,
                    decisions.Slice(g << 4, 16),
                    ref totals
                );
            }

            ref Group group = ref groups[g];
            group.NonZero = (ushort)totals.NonZero;
            group.Odd = (ushort)totals.Odd;
            group.ContextSet = (byte)contextSet;
            group.FlagCost = 0;
            contextSet = (g == 1 || !isLuma ? 0 : 2) + (state.HasGreater ? 1 : 0);
            if (totals.NonZero != 0)
                coded |= 1UL << cell;
            if (g == 0)
                break;

            byte groupContext = groupContexts[neighbours == 0 ? 0 : 1];
            if (totals.NonZero == 0)
            {
                group.FlagCost = lambda * bits[groupContext];
                totals.Base += group.FlagCost - totals.Significance;
            }
            else if (g < lastGroup)
            {
                // A group whose only level is its first coefficient's does not code that coefficient's significance.
                if (totals.NonZero == 1)
                {
                    double first = decisions[g << 4].Significance;
                    totals.Base -= first;
                    totals.Significance -= first;
                }

                double emptyCost = totals.Base;
                group.FlagCost = lambda * bits[groupContext ^ 1];
                totals.Base += group.FlagCost;
                emptyCost += lambda * bits[groupContext];
                emptyCost += totals.CodedDistortion;
                emptyCost -= totals.Coded;
                emptyCost -= totals.Significance;
                if (emptyCost < totals.Base)
                {
                    coded &= ~(1UL << cell);
                    totals.Base = emptyCost;
                    group.FlagCost = lambda * bits[groupContext];
                }
            }
        }

        int end = CheapestEnd(contexts, tu, coded, lastPosition, totals.Base, totals.Uncoded, decisions, groups);
        if (end == 0)
            return;

        // Kvazaar computes this product in 32 bits, where it overflows at the two highest QPs of 10-bit samples.
        int stepSquared = unchecked(InverseQuantScales[qp % 6] * InverseQuantScales[qp % 6] * (1 << (2 * (qp / 6))));
        long lossFactor = (long)((stepSquared / lambda / 16 / (1 << (2 * (tu.BitDepth - 8)))) + 0.5);
        int endGroup = (end - 1) >> 4;
        for (int g = endGroup; g >= 0; g--)
        {
            int cell = Cell(groupScan[g], log2Size);
            if (((coded >> cell) & 1) == 0)
                continue;

            ReadOnlySpan<short> source = coefficients[Corner(cell, size)..];
            Span<short> target = levels[Corner(cell, size)..];
            Span<Decision> group = decisions.Slice(g << 4, 16);
            int kept = g == endGroup ? (2 << ((end - 1) & 15)) - 1 : 0xFFFF;
            int nonZero = groups[g].NonZero & kept;
            int first = BitOperations.TrailingZeroCount(nonZero);
            int last = BitOperations.Log2((uint)nonZero);
            int sign = source[((scan[first] >> 2) * size) + (scan[first] & 3)] < 0 ? 1 : 0;
            if (last - first >= SignHidingDistance && (BitOperations.PopCount((uint)(groups[g].Odd & kept)) & 1) != sign)
            {
                (int position, int change) = CheapestChange(
                    costs,
                    lossFactor,
                    source,
                    size,
                    scan,
                    Classes(CodedNeighbours(coded, cell), g),
                    group,
                    g == lastGroup ? lastPosition & 15 : 15,
                    g == lastGroup,
                    first,
                    g == endGroup ? last : 15,
                    g == endGroup,
                    new LevelState(groups[g].ContextSet)
                );
                group[position].Level += change;
                nonZero |= 1 << position;
            }

            for (; nonZero != 0; nonZero &= nonZero - 1)
            {
                int n = BitOperations.TrailingZeroCount(nonZero);
                int at = ((scan[n] >> 2) * size) + (scan[n] & 3);
                target[at] = (short)(source[at] < 0 ? -group[n].Level : group[n].Level);
            }
        }
    }

    // A group without a significant coefficient.
    private static void AddZeros(
        ReadOnlySpan<byte> scan,
        ReadOnlySpan<byte> classes,
        ReadOnlySpan<double> distortions,
        ReadOnlySpan<double> flagCosts,
        ref Totals totals
    )
    {
        double uncoded = totals.Uncoded;
        double sum = totals.Base;
        double significance = 0;
        for (int n = 15; n >= 0; n--)
        {
            int at = scan[n];
            double cost = flagCosts[classes[at]];
            uncoded += distortions[at];
            sum += distortions[at] + cost;
            significance += cost;
        }

        totals.Uncoded = uncoded;
        totals.Base = sum;
        totals.Significance = significance;
    }

    // Chooses the levels of a group from scan position start down: the rounded one, the next lower one or, below 3, zero,
    // whichever costs least. scaled holds ScaleGroup's magnitudes, then its rounded levels.
    private static void DecideLevels(
        scoped in BlockCosts costs,
        ReadOnlySpan<byte> scan,
        ReadOnlySpan<byte> classes,
        ReadOnlySpan<int> scaled,
        ReadOnlySpan<double> distortions,
        int start,
        bool holdsLast,
        ref LevelState groupState,
        Span<Decision> decisions,
        ref Totals totals
    )
    {
        ReadOnlySpan<double> flagCosts = costs.FlagCosts;
        ReadOnlySpan<int> levelRates = costs.LevelRates;
        double errorScale = costs.ErrorScale;
        double lambda = costs.Lambda;
        int shift = costs.Shift;
        LevelState state = groupState;
        double uncoded = totals.Uncoded;
        double sum = totals.Base;
        double significanceSum = 0;
        double codedSum = 0;
        double codedDistortion = 0;
        int nonZero = 0;
        int odd = 0;
        for (int n = start; n >= 0; n--)
        {
            int at = scan[n];
            int kind = holdsLast ? LastClass : classes[at];
            double distortion = distortions[at];
            double significance = flagCosts[kind];
            double cost = distortion + significance;
            int level = scaled[at + 16];
            uncoded += distortion;
            if (level > 0)
            {
                double codedSignificance = flagCosts[kind + ClassCount];
                double error = scaled[at] - (level << shift);
                double codedCost = (error * error * errorScale) + (lambda * state.Rate(level, levelRates));
                codedCost += codedSignificance;
                bool mayBeZero = level < 3 && !holdsLast;
                if (level > 1)
                {
                    error = scaled[at] - ((level - 1) << shift);
                    double lowerCost = (error * error * errorScale) + (lambda * state.Rate(level - 1, levelRates));
                    lowerCost += codedSignificance;
                    if (lowerCost < codedCost)
                    {
                        codedCost = lowerCost;
                        level--;
                    }
                }

                if (!mayBeZero || codedCost < cost)
                {
                    cost = codedCost;
                    significance = codedSignificance;
                    codedSum += cost - significance;
                    codedDistortion += distortion;
                    nonZero |= 1 << n;
                    odd |= (level & 1) << n;
                    state.Advance(level);
                }
                else
                {
                    level = 0;
                }
            }

            holdsLast = false;
            ref Decision decision = ref decisions[n];
            decision.Cost = cost;
            decision.Significance = significance;
            decision.Distortion = distortion;
            decision.Level = level;
            sum += cost;
            significanceSum += significance;
        }

        groupState = state;
        totals.Uncoded = uncoded;
        totals.Base = sum;
        totals.Significance = significanceSum;
        totals.Coded = codedSum;
        totals.CodedDistortion = codedDistortion;
        totals.NonZero = nonZero;
        totals.Odd = odd;
    }

    // The raster index of a group's first coefficient.
    private static int Corner(int cell, int size) => (((cell >> 3) * size) + (cell & 7)) << 2;

    // The significance classes of a group's coefficients by raster index, from its CodedNeighbours.
    private static ReadOnlySpan<byte> Classes(int neighbours, int group) =>
        SignificanceClasses.Slice((neighbours + (group == 0 ? DcGroupClasses : 0)) << 4, 16);

    // The bit of a group in a 64-bit map, 8 * y + x, from its raster index in the block.
    private static int Cell(int group, int log2Size)
    {
        int log2Side = log2Size - 2;
        return ((group >> log2Side) << 3) | (group & ((1 << log2Side) - 1));
    }

    // 1 when the group to the right is coded, plus 2 when the one below is. A bit that leaves the map comes back in its
    // first column or row, where no such neighbour lies.
    private static int CodedNeighbours(ulong coded, int cell)
    {
        ulong right = (coded & 0xFEFEFEFEFEFEFEFE) >> (cell + 1);
        ulong below = (coded & 0xFFFFFFFFFFFFFF00) >> (cell + 8);
        return (int)((right & 1) | ((below & 1) << 1));
    }

    // By class, lambda times the rate of sig_coeff_flag 0, then of 1, and what 1 costs more than 0. The last position codes
    // no flag.
    private static void SignificanceCosts(
        ReadOnlySpan<byte> contexts,
        in HevcTuParameters tu,
        Span<double> costs,
        Span<int> rates
    )
    {
        ReadOnlySpan<int> bits = HevcEntropyBits.Table;
        bool isLuma = tu.Component == 0;
        contexts = contexts[(HevcContexts.SigFlag + (isLuma ? 0 : ChromaSignificance))..];
        int first =
            tu.Log2Size == 3 ? (tu.Scan == HevcScan.DiagonalIndex ? 9 : 15)
            : isLuma ? 21
            : 12;
        costs.Clear();
        rates.Clear();
        for (int kind = 0; kind < LastClass; kind++)
        {
            int context =
                kind == DcClass ? 0
                : kind > DcClass ? first + kind - DcGroupClasses
                : first + kind + (isLuma ? 3 : 0);
            byte state = contexts[context];
            costs[kind] = tu.Lambda * bits[state];
            costs[kind + ClassCount] = tu.Lambda * bits[state ^ 1];
            rates[kind] = bits[state ^ 1] - bits[state];
        }
    }

    // The last position search: how many scan positions are kept, from the costs of ending after each level of one that
    // follows every larger level, and of coding nothing.
    private static int CheapestEnd(
        ReadOnlySpan<byte> contexts,
        in HevcTuParameters tu,
        ulong coded,
        int lastPosition,
        double baseCost,
        double uncodedCost,
        ReadOnlySpan<Decision> decisions,
        ReadOnlySpan<Group> groups
    )
    {
        ReadOnlySpan<int> bits = HevcEntropyBits.Table;
        ReadOnlySpan<byte> scan = HevcScan.Order(tu.Scan, 4);
        ReadOnlySpan<byte> groupScan = HevcScan.Order(tu.Scan, 1 << (tu.Log2Size - 2));
        bool isLuma = tu.Component == 0;
        double lambda = tu.Lambda;
        Span<int> columnRates = stackalloc int[10];
        Span<int> rowRates = stackalloc int[10];
        LastPrefixRates(contexts[HevcContexts.LastX..], tu.Log2Size, isLuma, columnRates);
        LastPrefixRates(contexts[HevcContexts.LastY..], tu.Log2Size, isLuma, rowRates);

        byte cbf = contexts[HevcContexts.QtCbf + (isLuma ? (tu.TransformDepth == 0 ? 1 : 0) : ChromaCbf + tu.TransformDepth)];
        double bestCost = uncodedCost + (lambda * bits[cbf]);
        baseCost += lambda * bits[cbf ^ 1];
        int end = 0;
        for (int g = lastPosition >> 4; g >= 0; g--)
        {
            baseCost -= groups[g].FlagCost;
            int cell = Cell(groupScan[g], tu.Log2Size);
            if (((coded >> cell) & 1) == 0)
                continue;
            for (int position = Math.Min((g << 4) + 15, lastPosition); position >= g << 4; position--)
            {
                ref readonly Decision decision = ref decisions[position];
                if (decision.Level == 0)
                {
                    baseCost -= decision.Significance;
                    continue;
                }

                int at = scan[position & 15];
                int x = ((cell & 7) << 2) + (at & 3);
                int y = ((cell >> 3) << 2) + (at >> 2);
                if (tu.Scan == HevcScan.VerticalIndex)
                    (x, y) = (y, x);
                double lastCost = lambda * (columnRates[LastPrefixes[x]] + rowRates[LastPrefixes[y]]);
                double totalCost = baseCost + lastCost - decision.Significance;
                if (totalCost < bestCost)
                {
                    end = position + 1;
                    bestCost = totalCost;
                }

                if (decision.Level > 1)
                    return end;
                baseCost -= decision.Cost;
                baseCost += decision.Distortion;
            }
        }

        return end;
    }

    // calc_last_bits, with the bypass coded suffix: what each prefix of last_sig_coeff_x or _y costs.
    private static void LastPrefixRates(ReadOnlySpan<byte> contexts, int log2Size, bool isLuma, Span<int> rates)
    {
        ReadOnlySpan<int> bits = HevcEntropyBits.Table;
        int offset = isLuma ? ((log2Size - 2) * 3) + ((log2Size - 1) >> 2) : ChromaLast;
        int shift = isLuma ? (log2Size + 1) >> 2 : log2Size - 2;
        int longest = LastPrefixes[(1 << log2Size) - 1];
        int ones = 0;
        for (int prefix = 0; prefix <= longest; prefix++)
        {
            rates[prefix] = ones + (prefix > 3 ? ((prefix - 2) >> 1) * OneBit : 0);
            if (prefix == longest)
                break;
            byte state = contexts[offset + (prefix >> shift)];
            rates[prefix] += bits[state];
            ones += bits[state ^ 1];
        }
    }

    // kvz_rdoq_sign_hiding for one group: the scan position in it whose level changes by one, up or down, at the least rate
    // and distortion. The group was coded from start with state, and first is its first level's position. last is its last
    // level's in the group that ends the block, whose later positions no longer count, and 15 in any other.
    private static (int Position, int Change) CheapestChange(
        scoped in BlockCosts costs,
        long lossFactor,
        ReadOnlySpan<short> coefficients,
        int stride,
        ReadOnlySpan<byte> scan,
        ReadOnlySpan<byte> classes,
        ReadOnlySpan<Decision> group,
        int start,
        bool holdsLast,
        int first,
        int last,
        bool isEndGroup,
        LevelState state
    )
    {
        ReadOnlySpan<int> levelRates = costs.LevelRates;
        ReadOnlySpan<int> flagRates = costs.FlagRates;
        int scale = costs.Scale;
        int shift = costs.Shift;
        bool isNegative = coefficients[((scan[first] >> 2) * stride) + (scan[first] & 3)] < 0;
        long bestCost = long.MaxValue;
        int best = 0;
        int change = 0;
        for (int n = start; n >= 0; n--)
        {
            int level = group[n].Level;
            if (n <= last)
            {
                int coefficient = coefficients[((scan[n] >> 2) * stride) + (scan[n] & 3)];
                int kind = holdsLast && n == start ? LastClass : classes[scan[n]];
                long loss = lossFactor * (((Math.Abs(coefficient) * scale) - (level << shift)) >> (shift - 8));
                long cost;
                int step = 1;
                if (level == 0)
                {
                    cost =
                        n < first && coefficient < 0 != isNegative
                            ? long.MaxValue
                            : -Math.Abs(loss) + state.FirstRate(levelRates) + flagRates[kind];
                }
                else
                {
                    int rate = state.Rate(level, levelRates);
                    cost = -loss + state.Rate(level + 1, levelRates) - rate;
                    long lessCost = loss - rate;
                    if (level > 1)
                        lessCost += state.Rate(level - 1, levelRates);
                    else
                        lessCost -= flagRates[kind];
                    // Without the block's last level more positions may go.
                    if (level == 1 && isEndGroup && n == last)
                        lessCost -= 4 * OneBit;

                    // The first level may not go; when that is its cheaper change, its rise is not taken instead.
                    step = cost < lessCost ? 1 : -1;
                    lessCost = level == 1 && n == first ? long.MaxValue : lessCost;
                    cost = step > 0 ? cost : lessCost;
                }

                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = n;
                    change = step;
                }
            }

            if (level > 0)
                state.Advance(level);
        }

        return (best, change);
    }

    // LevelState's rates: of a sign and the flags of a level, by greater-than-one context and level up to 3. The entry of
    // the smallest level with a remainder leaves the remainder out.
    private static void LevelRates(ReadOnlySpan<byte> contexts, bool isLuma, Span<int> rates)
    {
        ReadOnlySpan<int> bits = HevcEntropyBits.Table;
        ReadOnlySpan<byte> greaterOne = contexts[(HevcContexts.OneFlag + (isLuma ? 0 : ChromaGreaterOne))..];
        ReadOnlySpan<byte> greaterTwo = contexts[(HevcContexts.AbsFlag + (isLuma ? 0 : ChromaGreaterTwo))..];
        for (int context = 0; context < (isLuma ? 16 : 8); context++)
        {
            byte one = greaterOne[context];
            byte two = greaterTwo[context >> 2];
            bool codesTwo = (context & 3) != 0;
            int greater = OneBit + bits[one ^ 1];
            rates[(4 * context) + 1] = OneBit + bits[one];
            rates[(4 * context) + 2] = greater + (codesTwo ? bits[two] : 0);
            rates[(4 * context) + 3] = greater + bits[two ^ 1];
        }

        rates[(4 * LevelState.NoFlags) + 1] = OneBit;
    }

    // What a block's levels are weighed with: the quantiser, and SignificanceCosts' and LevelRates' tables.
    private readonly ref struct BlockCosts(
        int scale,
        int shift,
        double errorScale,
        double lambda,
        ReadOnlySpan<double> flagCosts,
        ReadOnlySpan<int> flagRates,
        ReadOnlySpan<int> levelRates
    )
    {
        internal readonly int Scale = scale;
        internal readonly int Shift = shift;
        internal readonly double ErrorScale = errorScale;
        internal readonly double Lambda = lambda;
        internal readonly ReadOnlySpan<double> FlagCosts = flagCosts;
        internal readonly ReadOnlySpan<int> FlagRates = flagRates;
        internal readonly ReadOnlySpan<int> LevelRates = levelRates;
    }

    // A coefficient's magnitude with its cost, how much of that its significance flag takes, and the cost of leaving it zero.
    private struct Decision
    {
        internal double Cost;
        internal double Significance;
        internal double Distortion;
        internal int Level;
    }

    // A coefficient group: the cost of its coded_sub_block_flag, a bit for each scan position with a level and with an odd
    // one, and the context set its levels started with.
    private struct Group
    {
        internal double FlagCost;
        internal ushort NonZero;
        internal ushort Odd;
        internal byte ContextSet;
    }

    // The cost of the block so far, uncoded and as decided, and the sums of the current group: of its significance flags, and
    // of its levels' costs without them and distortions when zero.
    private struct Totals
    {
        internal double Uncoded;
        internal double Base;
        internal double Significance;
        internal double Coded;
        internal double CodedDistortion;
        internal int NonZero;
        internal int Odd;

        internal void StartGroup() => this = new Totals { Uncoded = Uncoded, Base = Base };
    }

    // What selects the contexts and the Rice parameter of a group's next level.
    private struct LevelState(int contextSet)
    {
        // The row of the rates of the levels that code no flag.
        internal const int NoFlags = 16;
        internal const int RateCount = 4 * (NoFlags + 1);

        // Four times the context set plus the context in it, which is 0 from the first level above one on; after that no
        // level codes a greater-than-two flag.
        private int _context = (contextSet << 2) + 1;
        private int _row = (contextSet << 2) + 1;

        // The smallest level with a coded remainder.
        private int _baseLevel = 3;
        private int _count;
        private int _rice;

        internal readonly bool HasGreater => (_context & 3) == 0;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Advance(int level)
        {
            if (level > 3 << _rice)
                _rice = Math.Min(_rice + 1, MaxRice);
            int inSet = _context & 3;
            _context = level > 1 ? _context - inSet : _context + (((inSet + 1) >> 1) & 1);
            _count++;
            _row = _count < GreaterOneFlags ? _context : NoFlags;
            _baseLevel =
                _count >= GreaterOneFlags ? 1
                : HasGreater ? 2
                : 3;
        }

        // The rate of a level of one where none is coded.
        internal readonly int FirstRate(ReadOnlySpan<int> rates) => rates[(4 * _context) + 1];

        // kvz_get_ic_rate: the sign, the greater-than flags and the remainder of a level above zero.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal readonly int Rate(int level, ReadOnlySpan<int> rates)
        {
            int rest = level - _baseLevel;
            if (rest < 0)
                return rates[(4 * _row) + level];
            int rate = rates[(4 * _row) + _baseLevel];
            return rest < 3 << _rice
                ? rate + (((rest >> _rice) + 1 + _rice) << 15)
                : rate + ((4 - _rice + (2 * BitOperations.Log2((uint)(rest - (2 << _rice))))) << 15);
        }
    }
}

namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>Reference-oriented placement preferences for one link-connected Organic island.</summary>
public sealed record OrganicIslandPackingHint(
    bool PreferTop = false,
    bool PreferUpperLeft = false,
    bool PreferRightOrLower = false
);

internal sealed record OrganicIslandPackingItem(
    int Id,
    string StableId,
    int Rank,
    GraphRect Bounds,
    OrganicIslandPackingHint Hint
);

internal sealed record OrganicIslandPackingPrecedence(int BeforeIsland, int AfterIsland);

internal enum OrganicIslandPackingMode
{
    Reference,
    LegacyHorizontal,
    LegacyEdgelessVertical,
}

internal sealed record OrganicIslandPackingDiagnostics(
    int ItemCount,
    int WidthCandidateCount,
    int OrderCandidateCount,
    long CandidateEvaluations,
    long RowComparisons,
    long PartitionProbes
);

internal sealed record OrganicIslandPackingOutcome(
    IReadOnlyDictionary<int, GraphPoint> Translations,
    OrganicIslandPackingDiagnostics Diagnostics
);

internal sealed class OrganicIslandPackingPrecedenceException(string message) : InvalidOperationException(message);

/// <summary>
/// Packs finalized island footprints without changing their contents. Reference packing uses a
/// fixed set of complete-layout width/order trials, logarithmic best-fit row lookup, and bounded
/// small-layer partitions. Precedence layers are hard row barriers, so no scored candidate can
/// reverse a declared order.
/// </summary>
internal static class OrganicIslandPacker
{
    private const int MaxPartitionItems = 10;

    private static readonly float[] WidthFactors =
    [
        0.50f,
        0.60f,
        0.70f,
        0.80f,
        0.90f,
        1.00f,
        1.025f,
        1.05f,
        1.075f,
        1.10f,
        1.125f,
        1.15f,
        1.175f,
        1.20f,
        1.25f,
        1.30f,
        1.35f,
        1.40f,
        1.45f,
        1.50f,
        1.55f,
        1.60f,
        1.65f,
        1.70f,
        1.80f,
        1.90f,
        2.00f,
        2.10f,
        2.25f,
        2.50f,
    ];

    private static readonly PackingOrder[] PackingOrders =
    [
        PackingOrder.AreaDescending,
        PackingOrder.HeightDescending,
        PackingOrder.WidthDescending,
        PackingOrder.MaxDimensionDescending,
    ];

    private enum PackingOrder
    {
        AreaDescending,
        HeightDescending,
        WidthDescending,
        MaxDimensionDescending,
    }

    private sealed class Row(int id)
    {
        internal int Id { get; } = id;
        internal float UsedWidth { get; set; }
        internal float Height { get; set; }
        internal List<OrganicIslandPackingItem> Items { get; } = [];
    }

    private readonly record struct RowCapacity(float Remaining, int RowId);

    private sealed class CountingRowCapacityComparer : IComparer<RowCapacity>
    {
        internal long Comparisons { get; private set; }

        public int Compare(RowCapacity left, RowCapacity right)
        {
            Comparisons++;
            int byRemaining = left.Remaining.CompareTo(right.Remaining);
            return byRemaining != 0 ? byRemaining : left.RowId.CompareTo(right.RowId);
        }
    }

    private sealed record Candidate(
        IReadOnlyDictionary<int, GraphPoint> Translations,
        double Score,
        int OrderIndex,
        int WidthIndex
    );

    private sealed record PackingAttempt(Candidate? Candidate, long RowComparisons, long PartitionProbes);

    internal static IReadOnlyDictionary<int, GraphPoint> Pack(
        IReadOnlyList<OrganicIslandPackingItem> islands,
        IReadOnlyList<OrganicIslandPackingPrecedence> precedence,
        float gapX,
        float gapY,
        float targetAspect,
        OrganicIslandPackingMode mode = OrganicIslandPackingMode.Reference
    ) => PackDetailed(islands, precedence, gapX, gapY, targetAspect, mode).Translations;

    internal static OrganicIslandPackingOutcome PackDetailed(
        IReadOnlyList<OrganicIslandPackingItem> islands,
        IReadOnlyList<OrganicIslandPackingPrecedence> precedence,
        float gapX,
        float gapY,
        float targetAspect,
        OrganicIslandPackingMode mode = OrganicIslandPackingMode.Reference
    )
    {
        ArgumentNullException.ThrowIfNull(islands);
        ArgumentNullException.ThrowIfNull(precedence);

        gapX = NonNegativeFinite(gapX);
        gapY = NonNegativeFinite(gapY);
        targetAspect = PositiveFinite(targetAspect, 1.25f);
        ValidateItems(islands);
        if (islands.Count == 0)
        {
            return new OrganicIslandPackingOutcome(
                new Dictionary<int, GraphPoint>(),
                new OrganicIslandPackingDiagnostics(0, 0, 0, 0, 0, 0)
            );
        }

        var stable = islands
            .OrderBy(island => island.Rank)
            .ThenBy(island => island.StableId, StringComparer.Ordinal)
            .ThenBy(island => island.Id)
            .ToArray();
        if (mode != OrganicIslandPackingMode.Reference)
        {
            var translations = PackLegacy(stable, gapX, gapY, mode);
            return new OrganicIslandPackingOutcome(
                translations,
                new OrganicIslandPackingDiagnostics(islands.Count, 0, 0, 0, 0, 0)
            );
        }

        var layers = PrecedenceLayers(islands, precedence);
        var top = stable.Where(island => island.Hint.PreferTop).ToArray();
        var normal = islands.Where(island => !island.Hint.PreferTop).ToArray();

        var topIds = top.Select(island => island.Id).ToHashSet();
        OrganicIslandPackingPrecedence? impossibleRibbon = precedence
            .Where(edge => edge.BeforeIsland != edge.AfterIsland)
            .Where(edge => topIds.Contains(edge.AfterIsland) && !topIds.Contains(edge.BeforeIsland))
            .OrderBy(edge => edge.BeforeIsland)
            .ThenBy(edge => edge.AfterIsland)
            .FirstOrDefault();
        if (impossibleRibbon is not null)
        {
            throw new OrganicIslandPackingPrecedenceException(
                $"Organic island precedence {impossibleRibbon.BeforeIsland}->{impossibleRibbon.AfterIsland} conflicts with the top ribbon."
            );
        }

        // Ribbon cards and their gaps contribute to the global trial width. Wrapping is therefore
        // selected by the score of the complete sheet, not treated as a fixed horizontal prefix.
        double paddedArea = islands.Sum(island => (double)(island.Bounds.Width + gapX) * (island.Bounds.Height + gapY));
        if (!double.IsFinite(paddedArea) || paddedArea > float.MaxValue)
            throw new ArithmeticException("Organic island packing area exceeds finite graph geometry.");
        float widest = islands.Max(island => island.Bounds.Width);
        float baseWidth = MathF.Max(widest, (float)Math.Sqrt(paddedArea * targetAspect));

        Candidate? best = null;
        long candidateEvaluations = 0;
        long totalRowComparisons = 0;
        long totalPartitionProbes = 0;
        for (int orderIndex = 0; orderIndex < PackingOrders.Length; orderIndex++)
        {
            var orderedNormal = OrderForPacking(normal, layers, PackingOrders[orderIndex]);
            for (int widthIndex = 0; widthIndex < WidthFactors.Length; widthIndex++)
            {
                float targetWidth = MathF.Max(widest, baseWidth * WidthFactors[widthIndex]);
                var attempt = PackAtWidth(
                    islands,
                    top,
                    orderedNormal,
                    layers,
                    precedence,
                    gapX,
                    gapY,
                    targetWidth,
                    targetAspect,
                    orderIndex,
                    widthIndex,
                    useBoundedPartition: false
                );
                totalRowComparisons += attempt.RowComparisons;
                totalPartitionProbes += attempt.PartitionProbes;
                if (attempt.Candidate is { } candidate)
                {
                    candidateEvaluations++;
                    if (
                        best is null
                        || candidate.Score < best.Score
                        || (candidate.Score == best.Score && candidate.OrderIndex < best.OrderIndex)
                        || (
                            candidate.Score == best.Score
                            && candidate.OrderIndex == best.OrderIndex
                            && candidate.WidthIndex < best.WidthIndex
                        )
                    )
                        best = candidate;
                }
            }
        }

        var stableNormal = normal
            .OrderBy(island => layers[island.Id])
            .ThenBy(island => island.Rank)
            .ThenBy(island => island.StableId, StringComparer.Ordinal)
            .ThenBy(island => island.Id)
            .ToArray();
        bool boundedPartitionEligible = stableNormal
            .GroupBy(island => layers[island.Id])
            .All(layer => layer.Count() <= MaxPartitionItems);
        for (int widthIndex = 0; boundedPartitionEligible && widthIndex < WidthFactors.Length; widthIndex++)
        {
            float targetWidth = MathF.Max(widest, baseWidth * WidthFactors[widthIndex]);
            var attempt = PackAtWidth(
                islands,
                top,
                stableNormal,
                layers,
                precedence,
                gapX,
                gapY,
                targetWidth,
                targetAspect,
                PackingOrders.Length,
                widthIndex,
                useBoundedPartition: true
            );
            totalRowComparisons += attempt.RowComparisons;
            totalPartitionProbes += attempt.PartitionProbes;
            if (attempt.Candidate is { } candidate)
            {
                candidateEvaluations++;
                if (
                    best is null
                    || candidate.Score < best.Score
                    || (candidate.Score == best.Score && candidate.OrderIndex < best.OrderIndex)
                    || (
                        candidate.Score == best.Score
                        && candidate.OrderIndex == best.OrderIndex
                        && candidate.WidthIndex < best.WidthIndex
                    )
                )
                    best = candidate;
            }
        }

        if (best is null)
            throw new OrganicIslandPackingPrecedenceException(
                "No deterministic organic island packing satisfies the requested precedence."
            );

        return new OrganicIslandPackingOutcome(
            best.Translations,
            new OrganicIslandPackingDiagnostics(
                islands.Count,
                WidthFactors.Length,
                PackingOrders.Length,
                candidateEvaluations,
                totalRowComparisons,
                totalPartitionProbes
            )
        );
    }

    private static OrganicIslandPackingItem[] OrderForPacking(
        IReadOnlyList<OrganicIslandPackingItem> islands,
        IReadOnlyDictionary<int, int> layers,
        PackingOrder order
    ) =>
        islands
            .OrderBy(island => layers[island.Id])
            .ThenBy(
                island => island,
                Comparer<OrganicIslandPackingItem>.Create((left, right) => CompareForPacking(left, right, order))
            )
            .ToArray();

    private static int CompareForPacking(OrganicIslandPackingItem left, OrganicIslandPackingItem right, PackingOrder order)
    {
        int byShape = order switch
        {
            PackingOrder.AreaDescending => ((double)right.Bounds.Width * right.Bounds.Height).CompareTo(
                (double)left.Bounds.Width * left.Bounds.Height
            ),
            PackingOrder.HeightDescending => right.Bounds.Height.CompareTo(left.Bounds.Height),
            PackingOrder.WidthDescending => right.Bounds.Width.CompareTo(left.Bounds.Width),
            PackingOrder.MaxDimensionDescending => MathF
                .Max(right.Bounds.Width, right.Bounds.Height)
                .CompareTo(MathF.Max(left.Bounds.Width, left.Bounds.Height)),
            _ => 0,
        };
        if (byShape != 0)
            return byShape;
        int byRank = left.Rank.CompareTo(right.Rank);
        if (byRank != 0)
            return byRank;
        int byStableId = StringComparer.Ordinal.Compare(left.StableId, right.StableId);
        return byStableId != 0 ? byStableId : left.Id.CompareTo(right.Id);
    }

    private static IReadOnlyDictionary<int, GraphPoint> PackLegacy(
        IReadOnlyList<OrganicIslandPackingItem> islands,
        float gapX,
        float gapY,
        OrganicIslandPackingMode mode
    )
    {
        var boxes = new Dictionary<int, GraphRect>(islands.Count);
        float cursor = 0f;
        foreach (var island in islands)
        {
            float x = mode == OrganicIslandPackingMode.LegacyHorizontal ? cursor : 0f;
            float y = mode == OrganicIslandPackingMode.LegacyEdgelessVertical ? cursor : 0f;
            boxes[island.Id] = new GraphRect(x, y, island.Bounds.Width, island.Bounds.Height);
            cursor = Add(
                cursor,
                mode == OrganicIslandPackingMode.LegacyHorizontal ? island.Bounds.Width + gapX : island.Bounds.Height + gapY
            );
        }
        return ToTranslations(islands, boxes);
    }

    private static PackingAttempt PackAtWidth(
        IReadOnlyList<OrganicIslandPackingItem> all,
        IReadOnlyList<OrganicIslandPackingItem> top,
        IReadOnlyList<OrganicIslandPackingItem> normal,
        IReadOnlyDictionary<int, int> layers,
        IReadOnlyList<OrganicIslandPackingPrecedence> precedence,
        float gapX,
        float gapY,
        float targetWidth,
        float targetAspect,
        int orderIndex,
        int widthIndex,
        bool useBoundedPartition
    )
    {
        var normalLayers = normal
            .GroupBy(island => layers[island.Id])
            .OrderBy(group => group.Key)
            .Select(group => group.ToArray())
            .ToArray();
        if (useBoundedPartition && normalLayers.Any(layer => layer.Length > MaxPartitionItems))
            return new PackingAttempt(null, 0, 0);

        var boxes = new Dictionary<int, GraphRect>(all.Count);
        float cursorX = 0f;
        float cursorY = 0f;
        float ribbonRowHeight = 0f;
        foreach (
            var island in top.OrderBy(island => layers[island.Id])
                .ThenBy(island => island.Rank)
                .ThenBy(island => island.StableId, StringComparer.Ordinal)
                .ThenBy(island => island.Id)
        )
        {
            if (cursorX > 0f && cursorX + island.Bounds.Width > targetWidth + GraphGeometry.Epsilon)
            {
                cursorY = Add(cursorY, ribbonRowHeight + gapY);
                cursorX = 0f;
                ribbonRowHeight = 0f;
            }
            boxes[island.Id] = new GraphRect(cursorX, cursorY, island.Bounds.Width, island.Bounds.Height);
            cursorX = Add(cursorX, island.Bounds.Width + gapX);
            ribbonRowHeight = MathF.Max(ribbonRowHeight, island.Bounds.Height);
        }

        float ribbonBottom = top.Count == 0 ? 0f : Add(cursorY, ribbonRowHeight);
        float contentTop = top.Count == 0 ? 0f : Add(ribbonBottom, 2f * gapY);
        float nextY = contentTop;
        long rowComparisons = 0;
        long partitionProbes = 0;

        foreach (var layer in normalLayers)
        {
            List<Row>? rows;
            if (useBoundedPartition)
            {
                rows = PartitionRows(layer, gapX, gapY, targetWidth, targetAspect, ref partitionProbes);
                if (rows is null)
                    return new PackingAttempt(null, rowComparisons, partitionProbes);
            }
            else
            {
                rows = BestFitRows(layer, gapX, targetWidth, out long comparisons);
                rowComparisons += comparisons;
            }

            foreach (var row in rows)
            {
                float x = 0f;
                foreach (var island in row.Items)
                {
                    boxes[island.Id] = new GraphRect(x, nextY, island.Bounds.Width, island.Bounds.Height);
                    x = Add(x, island.Bounds.Width + gapX);
                }
                nextY = Add(nextY, row.Height + gapY);
            }
        }

        foreach (var edge in precedence)
        {
            if (
                !boxes.TryGetValue(edge.BeforeIsland, out var before)
                || !boxes.TryGetValue(edge.AfterIsland, out var after)
                || edge.BeforeIsland == edge.AfterIsland
            )
                continue;
            if (!RepositoryOrdered(before, after))
                return new PackingAttempt(null, rowComparisons, partitionProbes);
        }

        float minX = boxes.Values.Min(box => box.X);
        float minY = boxes.Values.Min(box => box.Y);
        float maxX = boxes.Values.Max(box => box.Right);
        float maxY = boxes.Values.Max(box => box.Bottom);
        float width = maxX - minX;
        float height = maxY - minY;
        double aspect = height > 0f ? width / height : targetAspect;
        double aspectPenalty = Math.Abs(Math.Log(Math.Max(aspect, 1e-9d) / targetAspect));
        double occupiedArea = all.Sum(item => (double)item.Bounds.Width * item.Bounds.Height);
        double waste = width > 0f && height > 0f ? (((double)width * height) - occupiedArea) / Math.Max(1d, occupiedArea) : 0d;
        double hintPenalty = normal.Sum(island =>
        {
            var box = boxes[island.Id];
            double penalty = island.Hint.PreferUpperLeft ? box.X + (box.Y - contentTop) : 0d;
            if (island.Hint.PreferRightOrLower && box.X == 0f && box.Y == contentTop)
                penalty += 100d;
            return penalty;
        });

        return new PackingAttempt(
            new Candidate(
                ToTranslations(all, boxes),
                (aspectPenalty * 1_000_000d) + (waste * 10d) + hintPenalty,
                orderIndex,
                widthIndex
            ),
            rowComparisons,
            partitionProbes
        );
    }

    private static List<Row> BestFitRows(
        IReadOnlyList<OrganicIslandPackingItem> islands,
        float gapX,
        float targetWidth,
        out long comparisons
    )
    {
        var rows = new List<Row>();
        var capacityComparer = new CountingRowCapacityComparer();
        var capacity = new SortedSet<RowCapacity>(capacityComparer);
        foreach (var island in islands)
        {
            float needed = island.Bounds.Width + gapX;
            var view = capacity.GetViewBetween(
                new RowCapacity(needed, int.MinValue),
                new RowCapacity(float.PositiveInfinity, int.MaxValue)
            );
            Row row;
            using var matches = view.GetEnumerator();
            if (matches.MoveNext())
            {
                var slot = matches.Current;
                capacity.Remove(slot);
                row = rows[slot.RowId];
            }
            else
            {
                row = new Row(rows.Count);
                rows.Add(row);
            }

            AddToRow(row, island, gapX);
            capacity.Add(new RowCapacity(MathF.Max(0f, targetWidth - row.UsedWidth), row.Id));
        }
        comparisons = capacityComparer.Comparisons;
        return rows;
    }

    private static List<Row>? PartitionRows(
        IReadOnlyList<OrganicIslandPackingItem> islands,
        float gapX,
        float gapY,
        float targetWidth,
        float targetAspect,
        ref long probes
    )
    {
        // The first stable item is fixed in row zero, eliminating complementary duplicates.
        // MaxPartitionItems makes the 2^(C-1) search a compile-time constant (at most 512
        // probes per layer/width), while larger layers stay on the O(C log C) row set path.
        int assignmentCount = 1 << Math.Max(0, islands.Count - 1);
        int bestAssignment = -1;
        double bestScore = double.PositiveInfinity;
        double occupiedArea = islands.Sum(item => (double)item.Bounds.Width * item.Bounds.Height);
        for (int assignment = 0; assignment < assignmentCount; assignment++)
        {
            probes++;
            float width0 = 0f;
            float width1 = 0f;
            float height0 = 0f;
            float height1 = 0f;
            int count0 = 0;
            int count1 = 0;
            bool valid = true;
            for (int index = 0; index < islands.Count; index++)
            {
                var island = islands[index];
                bool secondRow = index > 0 && (assignment & (1 << (index - 1))) != 0;
                if (secondRow)
                {
                    width1 = count1 == 0 ? island.Bounds.Width : Add(width1, gapX + island.Bounds.Width);
                    height1 = MathF.Max(height1, island.Bounds.Height);
                    count1++;
                    valid &= width1 <= targetWidth + GraphGeometry.Epsilon;
                }
                else
                {
                    width0 = count0 == 0 ? island.Bounds.Width : Add(width0, gapX + island.Bounds.Width);
                    height0 = MathF.Max(height0, island.Bounds.Height);
                    count0++;
                    valid &= width0 <= targetWidth + GraphGeometry.Epsilon;
                }
            }
            if (!valid)
                continue;

            float width = MathF.Max(width0, width1);
            float height = count1 == 0 ? height0 : Add(height0, gapY + height1);
            double aspect = height > 0f ? width / height : targetAspect;
            double aspectPenalty = Math.Abs(Math.Log(Math.Max(aspect, 1e-9d) / targetAspect));
            double waste =
                width > 0f && height > 0f ? (((double)width * height) - occupiedArea) / Math.Max(1d, occupiedArea) : 0d;
            double score = (aspectPenalty * 1_000_000d) + (waste * 10d);
            if (score < bestScore || (score == bestScore && assignment < bestAssignment))
            {
                bestAssignment = assignment;
                bestScore = score;
            }
        }
        if (bestAssignment < 0)
            return null;

        var first = new Row(0);
        var second = new Row(1);
        for (int index = 0; index < islands.Count; index++)
        {
            bool secondRow = index > 0 && (bestAssignment & (1 << (index - 1))) != 0;
            AddToRow(secondRow ? second : first, islands[index], gapX);
        }
        return second.Items.Count == 0 ? [first] : [first, second];
    }

    private static void AddToRow(Row row, OrganicIslandPackingItem island, float gapX)
    {
        row.UsedWidth = row.Items.Count == 0 ? island.Bounds.Width : Add(row.UsedWidth, gapX + island.Bounds.Width);
        row.Height = MathF.Max(row.Height, island.Bounds.Height);
        row.Items.Add(island);
    }

    private static IReadOnlyDictionary<int, int> PrecedenceLayers(
        IReadOnlyList<OrganicIslandPackingItem> islands,
        IReadOnlyList<OrganicIslandPackingPrecedence> precedence
    )
    {
        var ids = islands.Select(island => island.Id).ToHashSet();
        int[] selfCycles = precedence
            .Where(edge => edge.BeforeIsland == edge.AfterIsland && ids.Contains(edge.BeforeIsland))
            .Select(edge => edge.BeforeIsland)
            .Distinct()
            .OrderBy(id => id)
            .ToArray();
        if (selfCycles.Length > 0)
        {
            throw new OrganicIslandPackingPrecedenceException(
                $"Cyclic organic island precedence is not packable: {string.Join(",", selfCycles)}."
            );
        }
        var outgoing = islands.ToDictionary(island => island.Id, _ => new List<int>());
        var inDegree = islands.ToDictionary(island => island.Id, _ => 0);
        foreach (
            var edge in precedence
                .Where(edge => edge.BeforeIsland != edge.AfterIsland)
                .Where(edge => ids.Contains(edge.BeforeIsland) && ids.Contains(edge.AfterIsland))
                .Distinct()
                .OrderBy(edge => edge.BeforeIsland)
                .ThenBy(edge => edge.AfterIsland)
        )
        {
            outgoing[edge.BeforeIsland].Add(edge.AfterIsland);
            inDegree[edge.AfterIsland]++;
        }

        var layer = islands.ToDictionary(island => island.Id, _ => 0);
        var ready = new SortedSet<int>(inDegree.Where(pair => pair.Value == 0).Select(pair => pair.Key));
        int visited = 0;
        while (ready.Count > 0)
        {
            int current = ready.Min;
            ready.Remove(current);
            visited++;
            foreach (int next in outgoing[current])
            {
                layer[next] = Math.Max(layer[next], layer[current] + 1);
                if (--inDegree[next] == 0)
                    ready.Add(next);
            }
        }

        if (visited != islands.Count)
        {
            string cycle = string.Join(",", inDegree.Where(pair => pair.Value > 0).Select(pair => pair.Key).OrderBy(id => id));
            throw new OrganicIslandPackingPrecedenceException($"Cyclic organic island precedence is not packable: {cycle}.");
        }
        return layer;
    }

    private static bool RepositoryOrdered(GraphRect before, GraphRect after) =>
        after.Y > before.Y || (after.Y == before.Y && after.X > before.X);

    private static IReadOnlyDictionary<int, GraphPoint> ToTranslations(
        IReadOnlyList<OrganicIslandPackingItem> islands,
        IReadOnlyDictionary<int, GraphRect> boxes
    )
    {
        var translations = new Dictionary<int, GraphPoint>(islands.Count);
        foreach (var island in islands)
        {
            var box = boxes[island.Id];
            translations[island.Id] = new GraphPoint(box.X - island.Bounds.X, box.Y - island.Bounds.Y);
        }
        return translations;
    }

    private static void ValidateItems(IReadOnlyList<OrganicIslandPackingItem> islands)
    {
        var ids = new HashSet<int>();
        foreach (var island in islands)
        {
            if (!ids.Add(island.Id))
                throw new ArgumentException($"Duplicate island id {island.Id}.", nameof(islands));
            Validate(island.Bounds);
        }
    }

    private static float Add(float left, float right)
    {
        float result = left + right;
        if (!float.IsFinite(result))
            throw new ArithmeticException("Organic island packing produced non-finite geometry.");
        return result;
    }

    private static void Validate(GraphRect bounds)
    {
        if (
            !float.IsFinite(bounds.X)
            || !float.IsFinite(bounds.Y)
            || !float.IsFinite(bounds.Width)
            || !float.IsFinite(bounds.Height)
            || !float.IsFinite(bounds.Right)
            || !float.IsFinite(bounds.Bottom)
            || bounds.Width < 0f
            || bounds.Height < 0f
        )
            throw new ArgumentOutOfRangeException(nameof(bounds));
    }

    private static float NonNegativeFinite(float value) => float.IsFinite(value) && value >= 0f ? value : 0f;

    private static float PositiveFinite(float value, float fallback) => float.IsFinite(value) && value > 0f ? value : fallback;
}

namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

/// <summary>Reference-oriented placement preferences for one link-connected Organic island.</summary>
public sealed record OrganicIslandPackingHint(
    bool PreferTop = false,
    bool PreferUpperLeft = false,
    bool PreferRightOrLower = false);

internal sealed record OrganicIslandPackingItem(
    int Id,
    string StableId,
    int Rank,
    GraphRect Bounds,
    OrganicIslandPackingHint Hint);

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
    long RowComparisons);

internal sealed record OrganicIslandPackingOutcome(
    IReadOnlyDictionary<int, GraphPoint> Translations,
    OrganicIslandPackingDiagnostics Diagnostics);

internal sealed class OrganicIslandPackingPrecedenceException(string message)
    : InvalidOperationException(message);

/// <summary>
/// Packs finalized island footprints without changing their contents. Reference packing uses a
/// fixed set of complete-layout width/order trials and logarithmic best-fit row lookup. Precedence
/// layers are hard row barriers, so no scored candidate can reverse a declared order.
/// </summary>
internal static class OrganicIslandPacker
{
    private static readonly float[] WidthFactors =
    [
        0.50f, 0.60f, 0.70f, 0.80f, 0.90f,
        1.00f, 1.025f, 1.05f, 1.075f, 1.10f, 1.125f, 1.15f, 1.175f,
        1.20f, 1.25f, 1.30f, 1.35f, 1.40f, 1.45f, 1.50f, 1.55f,
        1.60f, 1.65f, 1.70f, 1.80f, 1.90f, 2.00f, 2.10f, 2.25f, 2.50f,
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
        int WidthIndex,
        long RowComparisons);

    internal static IReadOnlyDictionary<int, GraphPoint> Pack(
        IReadOnlyList<OrganicIslandPackingItem> islands,
        IReadOnlyList<OrganicIslandPackingPrecedence> precedence,
        float gapX,
        float gapY,
        float targetAspect,
        OrganicIslandPackingMode mode = OrganicIslandPackingMode.Reference) =>
        PackDetailed(islands, precedence, gapX, gapY, targetAspect, mode).Translations;

    internal static OrganicIslandPackingOutcome PackDetailed(
        IReadOnlyList<OrganicIslandPackingItem> islands,
        IReadOnlyList<OrganicIslandPackingPrecedence> precedence,
        float gapX,
        float gapY,
        float targetAspect,
        OrganicIslandPackingMode mode = OrganicIslandPackingMode.Reference)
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
                new OrganicIslandPackingDiagnostics(0, 0, 0, 0));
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
                new OrganicIslandPackingDiagnostics(islands.Count, 0, 0, 0));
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
                $"Organic island precedence {impossibleRibbon.BeforeIsland}->{impossibleRibbon.AfterIsland} conflicts with the top ribbon.");
        }

        // Ribbon cards and their gaps contribute to the global trial width. Wrapping is therefore
        // selected by the score of the complete sheet, not treated as a fixed horizontal prefix.
        double paddedArea = islands.Sum(island =>
            (double)(island.Bounds.Width + gapX) * (island.Bounds.Height + gapY));
        if (!double.IsFinite(paddedArea) || paddedArea > float.MaxValue)
            throw new ArithmeticException("Organic island packing area exceeds finite graph geometry.");
        float widest = islands.Max(island => island.Bounds.Width);
        float baseWidth = MathF.Max(widest, (float)Math.Sqrt(paddedArea * targetAspect));

        Candidate? best = null;
        long totalRowComparisons = 0;
        for (int orderIndex = 0; orderIndex < PackingOrders.Length; orderIndex++)
        {
            var orderedNormal = OrderForPacking(normal, layers, PackingOrders[orderIndex]);
            for (int widthIndex = 0; widthIndex < WidthFactors.Length; widthIndex++)
            {
                float targetWidth = MathF.Max(widest, baseWidth * WidthFactors[widthIndex]);
                var candidate = PackAtWidth(
                    islands, top, orderedNormal, layers, precedence,
                    gapX, gapY, targetWidth, targetAspect, orderIndex, widthIndex);
                totalRowComparisons += candidate?.RowComparisons ?? 0;
                if (candidate is not null
                    && (best is null
                        || candidate.Score < best.Score
                        || (candidate.Score == best.Score && candidate.OrderIndex < best.OrderIndex)
                        || (candidate.Score == best.Score && candidate.OrderIndex == best.OrderIndex
                            && candidate.WidthIndex < best.WidthIndex)))
                    best = candidate;
            }
        }

        if (best is null)
            throw new OrganicIslandPackingPrecedenceException("No deterministic organic island packing satisfies the requested precedence.");

        return new OrganicIslandPackingOutcome(
            best.Translations,
            new OrganicIslandPackingDiagnostics(
                islands.Count,
                WidthFactors.Length,
                PackingOrders.Length,
                totalRowComparisons));
    }

    private static OrganicIslandPackingItem[] OrderForPacking(
        IReadOnlyList<OrganicIslandPackingItem> islands,
        IReadOnlyDictionary<int, int> layers,
        PackingOrder order) =>
        islands
            .OrderBy(island => layers[island.Id])
            .ThenBy(island => island, Comparer<OrganicIslandPackingItem>.Create(
                (left, right) => CompareForPacking(left, right, order)))
            .ToArray();

    private static int CompareForPacking(
        OrganicIslandPackingItem left,
        OrganicIslandPackingItem right,
        PackingOrder order)
    {
        int byShape = order switch
        {
            PackingOrder.AreaDescending => ((double)right.Bounds.Width * right.Bounds.Height)
                .CompareTo((double)left.Bounds.Width * left.Bounds.Height),
            PackingOrder.HeightDescending => right.Bounds.Height.CompareTo(left.Bounds.Height),
            PackingOrder.WidthDescending => right.Bounds.Width.CompareTo(left.Bounds.Width),
            PackingOrder.MaxDimensionDescending => MathF.Max(right.Bounds.Width, right.Bounds.Height)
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
        OrganicIslandPackingMode mode)
    {
        var boxes = new Dictionary<int, GraphRect>(islands.Count);
        float cursor = 0f;
        foreach (var island in islands)
        {
            float x = mode == OrganicIslandPackingMode.LegacyHorizontal ? cursor : 0f;
            float y = mode == OrganicIslandPackingMode.LegacyEdgelessVertical ? cursor : 0f;
            boxes[island.Id] = new GraphRect(x, y, island.Bounds.Width, island.Bounds.Height);
            cursor = Add(cursor, mode == OrganicIslandPackingMode.LegacyHorizontal
                ? island.Bounds.Width + gapX
                : island.Bounds.Height + gapY);
        }
        return ToTranslations(islands, boxes);
    }

    private static Candidate? PackAtWidth(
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
        int widthIndex)
    {
        var boxes = new Dictionary<int, GraphRect>(all.Count);
        float cursorX = 0f;
        float cursorY = 0f;
        float ribbonRowHeight = 0f;
        foreach (var island in top
            .OrderBy(island => layers[island.Id])
            .ThenBy(island => island.Rank)
            .ThenBy(island => island.StableId, StringComparer.Ordinal)
            .ThenBy(island => island.Id))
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

        foreach (var layer in normal.GroupBy(island => layers[island.Id]).OrderBy(group => group.Key))
        {
            var rows = new List<Row>();
            var capacityComparer = new CountingRowCapacityComparer();
            var capacity = new SortedSet<RowCapacity>(capacityComparer);

            foreach (var island in layer)
            {
                float needed = island.Bounds.Width + gapX;
                var view = capacity.GetViewBetween(
                    new RowCapacity(needed, int.MinValue),
                    new RowCapacity(float.PositiveInfinity, int.MaxValue));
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

                row.Items.Add(island);
                row.UsedWidth = row.Items.Count == 1
                    ? island.Bounds.Width
                    : Add(row.UsedWidth, gapX + island.Bounds.Width);
                row.Height = MathF.Max(row.Height, island.Bounds.Height);
                capacity.Add(new RowCapacity(MathF.Max(0f, targetWidth - row.UsedWidth), row.Id));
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
            rowComparisons += capacityComparer.Comparisons;
        }

        foreach (var edge in precedence)
        {
            if (!boxes.TryGetValue(edge.BeforeIsland, out var before)
                || !boxes.TryGetValue(edge.AfterIsland, out var after)
                || edge.BeforeIsland == edge.AfterIsland)
                continue;
            if (!RepositoryOrdered(before, after))
                return null;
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
        double waste = width > 0f && height > 0f
            ? (((double)width * height) - occupiedArea) / Math.Max(1d, occupiedArea)
            : 0d;
        double hintPenalty = normal.Sum(island =>
        {
            var box = boxes[island.Id];
            double penalty = island.Hint.PreferUpperLeft ? box.X + (box.Y - contentTop) : 0d;
            if (island.Hint.PreferRightOrLower && box.X == 0f && box.Y == contentTop)
                penalty += 100d;
            return penalty;
        });

        return new Candidate(
            ToTranslations(all, boxes),
            (aspectPenalty * 1_000_000d) + (waste * 10d) + hintPenalty,
            orderIndex,
            widthIndex,
            rowComparisons);
    }

    private static IReadOnlyDictionary<int, int> PrecedenceLayers(
        IReadOnlyList<OrganicIslandPackingItem> islands,
        IReadOnlyList<OrganicIslandPackingPrecedence> precedence)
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
                $"Cyclic organic island precedence is not packable: {string.Join(",", selfCycles)}.");
        }
        var outgoing = islands.ToDictionary(island => island.Id, _ => new List<int>());
        var inDegree = islands.ToDictionary(island => island.Id, _ => 0);
        foreach (var edge in precedence
            .Where(edge => edge.BeforeIsland != edge.AfterIsland)
            .Where(edge => ids.Contains(edge.BeforeIsland) && ids.Contains(edge.AfterIsland))
            .Distinct()
            .OrderBy(edge => edge.BeforeIsland)
            .ThenBy(edge => edge.AfterIsland))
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
            string cycle = string.Join(",", inDegree
                .Where(pair => pair.Value > 0)
                .Select(pair => pair.Key)
                .OrderBy(id => id));
            throw new OrganicIslandPackingPrecedenceException(
                $"Cyclic organic island precedence is not packable: {cycle}.");
        }
        return layer;
    }

    private static bool RepositoryOrdered(GraphRect before, GraphRect after) =>
        after.Y > before.Y || (after.Y == before.Y && after.X > before.X);

    private static IReadOnlyDictionary<int, GraphPoint> ToTranslations(
        IReadOnlyList<OrganicIslandPackingItem> islands,
        IReadOnlyDictionary<int, GraphRect> boxes)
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
        if (!float.IsFinite(bounds.X) || !float.IsFinite(bounds.Y)
            || !float.IsFinite(bounds.Width) || !float.IsFinite(bounds.Height)
            || !float.IsFinite(bounds.Right) || !float.IsFinite(bounds.Bottom)
            || bounds.Width < 0f || bounds.Height < 0f)
            throw new ArgumentOutOfRangeException(nameof(bounds));
    }

    private static float NonNegativeFinite(float value) =>
        float.IsFinite(value) && value >= 0f ? value : 0f;

    private static float PositiveFinite(float value, float fallback) =>
        float.IsFinite(value) && value > 0f ? value : fallback;
}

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

/// <summary>
/// Packs already-finalized island rectangles without changing their contents. Top-preferred
/// islands form a rank-ordered ribbon. Remaining islands use deterministic largest-first skyline
/// shelves; several target widths are scored against the requested drawing aspect so viewport
/// dimensions never enter placement.
/// </summary>
internal static class OrganicIslandPacker
{
    private sealed record Shelf(float Y, float Height, float X);

    private sealed record Candidate(
        IReadOnlyDictionary<int, GraphPoint> Translations,
        double Score,
        int WidthIndex);

    internal static IReadOnlyDictionary<int, GraphPoint> Pack(
        IReadOnlyList<OrganicIslandPackingItem> islands,
        IReadOnlyList<OrganicIslandPackingPrecedence> precedence,
        float gapX,
        float gapY,
        float targetAspect)
    {
        ArgumentNullException.ThrowIfNull(islands);
        ArgumentNullException.ThrowIfNull(precedence);
        if (islands.Count == 0)
            return new Dictionary<int, GraphPoint>();

        gapX = NonNegativeFinite(gapX);
        gapY = NonNegativeFinite(gapY);
        targetAspect = PositiveFinite(targetAspect, 1.25f);

        var ids = new HashSet<int>();
        foreach (var island in islands)
        {
            if (!ids.Add(island.Id))
                throw new ArgumentException($"Duplicate island id {island.Id}.", nameof(islands));
            Validate(island.Bounds);
        }
        double totalArea = islands.Sum(island =>
            (double)(island.Bounds.Width + gapX) * (island.Bounds.Height + gapY));
        if (!double.IsFinite(totalArea) || totalArea > float.MaxValue)
            throw new ArithmeticException("Organic island packing area exceeds finite graph geometry.");

        var top = islands
            .Where(island => island.Hint.PreferTop)
            .OrderBy(island => island.Rank)
            .ThenBy(island => island.StableId, StringComparer.Ordinal)
            .ThenBy(island => island.Id)
            .ToArray();
        var normal = OrderByPrecedence(
            islands.Where(island => !island.Hint.PreferTop).ToArray(),
            precedence);

        var fixedBoxes = new Dictionary<int, GraphRect>(top.Length);
        float ribbonX = 0f;
        float ribbonBottom = 0f;
        foreach (var island in top)
        {
            var box = new GraphRect(ribbonX, 0f, island.Bounds.Width, island.Bounds.Height);
            fixedBoxes[island.Id] = box;
            ribbonX = Add(box.Right, gapX);
            ribbonBottom = MathF.Max(ribbonBottom, box.Bottom);
        }

        if (normal.Length == 0)
            return ToTranslations(islands, fixedBoxes);

        float contentTop = top.Length == 0 ? 0f : Add(ribbonBottom, 2f * gapY);
        double paddedArea = normal.Sum(island =>
            (double)(island.Bounds.Width + gapX) * (island.Bounds.Height + gapY));
        float widest = normal.Max(island => island.Bounds.Width);
        float baseWidth = MathF.Max(widest, (float)Math.Sqrt(paddedArea * targetAspect));
        float[] widthFactors = [0.72f, 0.84f, 0.94f, 1f, 1.08f, 1.18f, 1.32f, 1.5f];

        Candidate? best = null;
        for (int widthIndex = 0; widthIndex < widthFactors.Length; widthIndex++)
        {
            float targetWidth = MathF.Max(widest, baseWidth * widthFactors[widthIndex]);
            var candidate = PackAtWidth(
                islands, normal, fixedBoxes, precedence, gapX, gapY,
                contentTop, ribbonX > 0f ? ribbonX - gapX : 0f,
                targetWidth, targetAspect, widthIndex);
            if (best is null
                || candidate.Score < best.Score
                || (candidate.Score == best.Score && candidate.WidthIndex < best.WidthIndex))
                best = candidate;
        }

        return best!.Translations;
    }

    private static Candidate PackAtWidth(
        IReadOnlyList<OrganicIslandPackingItem> all,
        IReadOnlyList<OrganicIslandPackingItem> normal,
        IReadOnlyDictionary<int, GraphRect> fixedBoxes,
        IReadOnlyList<OrganicIslandPackingPrecedence> precedence,
        float gapX,
        float gapY,
        float contentTop,
        float ribbonWidth,
        float targetWidth,
        float targetAspect,
        int widthIndex)
    {
        var boxes = fixedBoxes.ToDictionary(pair => pair.Key, pair => pair.Value);
        var shelves = new List<Shelf>();
        foreach (var island in normal)
        {
            int chosen = -1;
            double chosenScore = double.PositiveInfinity;
            for (int shelfIndex = 0; shelfIndex < shelves.Count; shelfIndex++)
            {
                var shelf = shelves[shelfIndex];
                if (island.Bounds.Height > shelf.Height + GraphGeometry.Epsilon
                    || shelf.X + island.Bounds.Width > targetWidth + GraphGeometry.Epsilon)
                    continue;

                double rightOrLower = island.Hint.PreferRightOrLower
                    && shelfIndex == 0 && shelf.X == 0f ? 1_000_000d : 0d;
                double upperLeft = island.Hint.PreferUpperLeft
                    ? (10_000d * shelfIndex) + shelf.X : 0d;
                double score = rightOrLower + upperLeft + shelf.Y + (shelf.X * 0.001d);
                if (score < chosenScore)
                {
                    chosen = shelfIndex;
                    chosenScore = score;
                }
            }

            if (chosen < 0)
            {
                float y = shelves.Count == 0
                    ? contentTop
                    : Add(shelves[^1].Y, shelves[^1].Height + gapY);
                shelves.Add(new Shelf(y, island.Bounds.Height, 0f));
                chosen = shelves.Count - 1;
            }

            var selected = shelves[chosen];
            var box = new GraphRect(selected.X, selected.Y, island.Bounds.Width, island.Bounds.Height);
            boxes[island.Id] = box;
            shelves[chosen] = selected with { X = Add(box.Right, gapX) };
        }

        float minX = boxes.Values.Min(box => box.X);
        float minY = boxes.Values.Min(box => box.Y);
        float maxX = boxes.Values.Max(box => box.Right);
        float maxY = boxes.Values.Max(box => box.Bottom);
        float width = maxX - minX;
        float height = maxY - minY;
        double aspect = height > 0f ? width / height : targetAspect;
        double aspectPenalty = Math.Abs(Math.Log(Math.Max(aspect, 1e-9d) / targetAspect));
        double areaPenalty = width > 0f && height > 0f
            ? ((double)width * height) / Math.Max(1d, all.Sum(item => (double)item.Bounds.Width * item.Bounds.Height))
            : 0d;
        double precedencePenalty = 0d;
        foreach (var constraint in precedence)
        {
            if (!boxes.TryGetValue(constraint.BeforeIsland, out var before)
                || !boxes.TryGetValue(constraint.AfterIsland, out var after))
                continue;
            if (before.Y > after.Y || (before.Y == after.Y && before.X >= after.X))
                precedencePenalty += 1_000_000d;
        }

        double hintPenalty = 0d;
        foreach (var island in normal)
        {
            var box = boxes[island.Id];
            if (island.Hint.PreferUpperLeft)
                hintPenalty += (box.X + (box.Y - contentTop)) * 1_000d;
            if (island.Hint.PreferRightOrLower && box.X == 0f && box.Y == contentTop)
                hintPenalty += 100_000d;
        }

        var translations = ToTranslations(all, boxes);
        return new Candidate(
            translations,
            (aspectPenalty * 10_000d) + areaPenalty + precedencePenalty + hintPenalty,
            widthIndex);
    }

    private static OrganicIslandPackingItem[] OrderByPrecedence(
        IReadOnlyList<OrganicIslandPackingItem> islands,
        IReadOnlyList<OrganicIslandPackingPrecedence> precedence)
    {
        var byId = islands.ToDictionary(island => island.Id);
        var outgoing = islands.ToDictionary(island => island.Id, _ => new List<int>());
        var inDegree = islands.ToDictionary(island => island.Id, _ => 0);
        foreach (var constraint in precedence.Distinct())
        {
            if (constraint.BeforeIsland == constraint.AfterIsland
                || !byId.ContainsKey(constraint.BeforeIsland)
                || !byId.ContainsKey(constraint.AfterIsland))
                continue;
            outgoing[constraint.BeforeIsland].Add(constraint.AfterIsland);
            inDegree[constraint.AfterIsland]++;
        }
        foreach (var links in outgoing.Values)
            links.Sort();

        var comparer = Comparer<OrganicIslandPackingItem>.Create((left, right) =>
        {
            int byArea = ((double)right.Bounds.Width * right.Bounds.Height)
                .CompareTo((double)left.Bounds.Width * left.Bounds.Height);
            if (byArea != 0)
                return byArea;
            int byRank = left.Rank.CompareTo(right.Rank);
            if (byRank != 0)
                return byRank;
            int byStableId = StringComparer.Ordinal.Compare(left.StableId, right.StableId);
            return byStableId != 0 ? byStableId : left.Id.CompareTo(right.Id);
        });
        var ready = new SortedSet<OrganicIslandPackingItem>(comparer);
        foreach (var island in islands)
            if (inDegree[island.Id] == 0)
                ready.Add(island);

        var ordered = new List<OrganicIslandPackingItem>(islands.Count);
        while (ready.Count > 0)
        {
            var island = ready.Min!;
            ready.Remove(island);
            ordered.Add(island);
            foreach (int next in outgoing[island.Id])
                if (--inDegree[next] == 0)
                    ready.Add(byId[next]);
        }

        // Collapsing an acyclic card constraint graph to islands can create an island-level cycle.
        // Keep the cycle deterministic; the later exact rigid-order gate decides whether it can
        // be satisfied without deformation.
        if (ordered.Count < islands.Count)
        {
            var placed = ordered.Select(island => island.Id).ToHashSet();
            ordered.AddRange(islands.Where(island => !placed.Contains(island.Id)).Order(comparer));
        }
        return ordered.ToArray();
    }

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

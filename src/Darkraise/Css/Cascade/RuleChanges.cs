using System.Runtime.CompilerServices;
using Darkraise.Css.Selectors;

namespace Darkraise.Css.Cascade;

/// <summary>
/// What makes the rules of a document or a shadow tree others than they were: those that came, went or stand elsewhere among the
/// rest. An element that matches none of them, and names none of the keyframes, has the values it had.
/// </summary>
internal sealed class RuleChanges
{
    private RuleChanges(List<CascadeRule> rules, HashSet<string> keyframes)
    {
        Rules = rules;
        Keyframes = keyframes;
    }

    internal IReadOnlyList<CascadeRule> Rules { get; }

    /// <summary>The names whose keyframes are others.</summary>
    internal IReadOnlySet<string> Keyframes { get; }

    /// <summary>Those of a set that rules were added to.</summary>
    internal static RuleChanges OfAdded(
        List<CascadeRule> rules,
        IReadOnlyDictionary<string, CssKeyframes> before,
        IReadOnlyDictionary<string, CssKeyframes> after
    )
    {
        var keyframes = new HashSet<string>(StringComparer.Ordinal);
        if (!ReferenceEquals(before, after))
        {
            AddOthers(before, after, keyframes);
            AddOthers(after, before, keyframes);
        }
        return new RuleChanges(rules, keyframes);
    }

    /// <summary>The changes, or null where they may reach any element: other registered properties or another order of layers.</summary>
    internal static RuleChanges? Between(CascadeRuleSet before, CascadeRuleSet after, ISelectorMeter? meter)
    {
        if (before.IsQuirky != after.IsQuirky || !before.Registered.Same(after.Registered))
            return null;
        IReadOnlyList<CascadeRule> old = before.InOrder;
        IReadOnlyList<CascadeRule> now = after.InOrder;
        meter?.Step((old.Count + now.Count) / 16);
        LayerPairs? layers = before.HasLayers || after.HasLayers ? new() : null;

        int start = 0;
        for (; start < Math.Min(old.Count, now.Count) && IsSame(old[start], now[start]); start++)
            layers?.Add(old[start], now[start]);
        (int oldEnd, int nowEnd) = (old.Count, now.Count);
        for (; oldEnd > start && nowEnd > start && IsSame(old[oldEnd - 1], now[nowEnd - 1]); oldEnd--, nowEnd--)
            layers?.Add(old[oldEnd - 1], now[nowEnd - 1]);

        var changed = new List<CascadeRule>();
        AddMoved(old, start, oldEnd, now, start, nowEnd, layers, changed);
        meter?.Step(changed.Count);
        if (layers?.IsInOrder == false)
            return null;

        var keyframes = new HashSet<string>(StringComparer.Ordinal);
        AddOthers(before.Keyframes, after.Keyframes, keyframes);
        AddOthers(after.Keyframes, before.Keyframes, keyframes);
        return new RuleChanges(changed, keyframes);
    }

    private static bool IsSame(CascadeRule a, CascadeRule b) =>
        ReferenceEquals(a.Selector, b.Selector)
        && ReferenceEquals(a.Block, b.Block)
        && ReferenceEquals(a.Container, b.Container)
        && a.Origin == b.Origin;

    // Of the rules in both, the longest run that kept its order stands as it was. One that moved is named once.
    private static void AddMoved(
        IReadOnlyList<CascadeRule> old,
        int oldStart,
        int oldEnd,
        IReadOnlyList<CascadeRule> now,
        int nowStart,
        int nowEnd,
        LayerPairs? layers,
        List<CascadeRule> changed
    )
    {
        var places = new Dictionary<(object, object), Queue<int>>(oldEnd - oldStart, PairComparer.Instance);
        if (nowEnd > nowStart)
            for (int i = oldStart; i < oldEnd; i++)
            {
                if (!places.TryGetValue((old[i].Selector, old[i].Block), out Queue<int>? known))
                    places[(old[i].Selector, old[i].Block)] = known = new Queue<int>(1);
                known.Enqueue(i);
            }
        // For each rule of now the place it had, or -1.
        var had = new int[nowEnd - nowStart];
        for (int i = 0; i < had.Length; i++)
        {
            CascadeRule rule = now[nowStart + i];
            had[i] =
                places.TryGetValue((rule.Selector, rule.Block), out Queue<int>? known)
                && known.TryPeek(out int place)
                && IsSame(old[place], rule)
                    ? known.Dequeue()
                    : -1;
        }
        var stands = new bool[oldEnd - oldStart];
        foreach (int i in Rising(had))
        {
            stands[had[i] - oldStart] = true;
            layers?.Add(old[had[i]], now[nowStart + i]);
        }
        for (int i = 0; i < had.Length; i++)
            if (had[i] < 0)
                changed.Add(now[nowStart + i]);
        for (int i = 0; i < stands.Length; i++)
            if (!stands[i])
                changed.Add(old[oldStart + i]);
    }

    // The indexes of a longest rising run among the values that are not negative.
    private static List<int> Rising(int[] values)
    {
        var ends = new List<int>();
        var before = new int[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            if (values[i] < 0)
                continue;
            int at = ends.Count;
            if (at > 0 && values[ends[^1]] > values[i])
            {
                int low = 0;
                while (low < at)
                {
                    int middle = (low + at) / 2;
                    if (values[ends[middle]] < values[i])
                        low = middle + 1;
                    else
                        at = middle;
                }
            }
            before[i] = at > 0 ? ends[at - 1] : -1;
            if (at == ends.Count)
                ends.Add(i);
            else
                ends[at] = i;
        }
        var run = new List<int>(ends.Count);
        for (int i = ends.Count > 0 ? ends[^1] : -1; i >= 0; i = before[i])
            run.Add(i);
        return run;
    }

    private static void AddOthers(
        IReadOnlyDictionary<string, CssKeyframes> of,
        IReadOnlyDictionary<string, CssKeyframes> others,
        HashSet<string> into
    )
    {
        foreach ((string name, CssKeyframes keyframes) in of)
            if (!ReferenceEquals(others.GetValueOrDefault(name), keyframes))
                into.Add(name);
    }

    private sealed class PairComparer : IEqualityComparer<(object, object)>
    {
        internal static readonly PairComparer Instance = new();

        public bool Equals((object, object) x, (object, object) y) =>
            ReferenceEquals(x.Item1, y.Item1) && ReferenceEquals(x.Item2, y.Item2);

        public int GetHashCode((object, object) pair) =>
            HashCode.Combine(RuntimeHelpers.GetHashCode(pair.Item1), RuntimeHelpers.GetHashCode(pair.Item2));
    }

    // Which layer each one of before is now, by the rules that stand in both.
    private sealed class LayerPairs
    {
        private readonly Dictionary<CascadeLayer, CascadeLayer> _pairs = new(ReferenceEqualityComparer.Instance);
        private bool _isTorn;

        internal void Add(CascadeRule old, CascadeRule now) =>
            _isTorn |= !_pairs.TryAdd(old.Layer, now.Layer) && !ReferenceEquals(_pairs[old.Layer], now.Layer);

        // No layer became two, or two one, and none passed another.
        internal bool IsInOrder
        {
            get
            {
                (int before, int after) = (-1, -1);
                foreach ((CascadeLayer old, CascadeLayer now) in _pairs.OrderBy(pair => pair.Key.Rank))
                {
                    if (old.Rank <= before || now.Rank <= after)
                        return false;
                    (before, after) = (old.Rank, now.Rank);
                }
                return !_isTorn;
            }
        }
    }
}

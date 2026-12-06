using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using System.Linq.Expressions;

namespace Darkraise.Data.Query;

/// <summary>One SQL text of a shape: the text, its parameter plans in placeholder order and its row shaper.</summary>
/// <param name="sql">The statement's text.</param>
/// <param name="parameters">The plan of each placeholder, <c>$1</c> first.</param>
/// <param name="shaper">
/// What the executor caches as the row shaper (its private <c>CachedShaper</c>): a <c>QueryShaper&lt;T&gt;</c> of the
/// element type for the operators that read elements, of <see cref="long"/> for Count and LongCount, and of the result type
/// for the other aggregates, with whether the shape tracks.
/// </param>
/// <param name="pagingWarning">The Warning logged when the text is first used, or null.</param>
[Experimental("DRDATA001")]
internal sealed class QueryText(string sql, IReadOnlyList<ParameterPlan> parameters, object shaper, string? pagingWarning)
{
    public string Sql { get; } = sql;

    public IReadOnlyList<ParameterPlan> Parameters { get; } = parameters;

    public object Shaper { get; } = shaper;

    public string? PagingWarning { get; } = pagingWarning;

    /// <summary>Whether the text is a raw SQL text sent alone, whose columns are read by name.</summary>
    public bool UncomposedRaw => Binder is not null;

    /// <summary>For an uncomposed raw text, the binder whose shaper replaces <see cref="Shaper"/>'s for each reader.</summary>
    public RawBinder? Binder { get; init; }

    /// <summary>The slots read as sets, each of which must be a set of the context that runs the text.</summary>
    public IReadOnlyList<int> SetSlots { get; init; } = [];

    /// <summary>
    /// The Warning logged when the text is first used because one level of its includes holds several collections, or null.
    /// </summary>
    public string? IncludeWarning { get; init; }

    /// <summary>For a split query, the statements after this text's own and their shaper; null otherwise (spec §3.8).</summary>
    public SplitText? Split { get; init; }

    private int pagingWarned;

    private int includeWarned;

    /// <summary>True for the first caller only, and only when the text has a paging Warning: it is logged once per text.</summary>
    public bool ClaimPagingWarning() => PagingWarning is not null && Interlocked.Exchange(ref pagingWarned, 1) == 0;

    /// <summary>True for the first caller only, and only when the text has an include Warning: it is logged once per text.</summary>
    public bool ClaimIncludeWarning() => IncludeWarning is not null && Interlocked.Exchange(ref includeWarned, 1) == 0;
}

/// <summary>
/// A model's SQL texts, found by shape and null pattern (spec §3.4). It holds at most <c>capacity</c> texts: an insertion
/// past the bound evicts the least recently used eighth in one sweep, and a shape left with no text is removed with it.
/// Lookups take no lock; insertions and evictions take one.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class QueryCache
{
    private readonly int capacity;
    private readonly Lock gate = new();
    private readonly ConcurrentDictionary<int, Shape[]> shapes = new();
    private readonly QueryMetrics metrics;
    private long hits;
    private long misses;
    private long evictions;
    private long clock;
    private int textCount;
    private int shapeCount;

    /// <summary>Creates an empty cache and its counters.</summary>
    /// <param name="contextTypeName">The context type's full name, the counters' <c>db.context.type</c> tag.</param>
    /// <param name="capacity">The most texts the cache holds.</param>
    public QueryCache(string contextTypeName, int capacity = 1024)
    {
        ArgumentNullException.ThrowIfNull(contextTypeName);
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        this.capacity = capacity;
        metrics = new QueryMetrics(contextTypeName, () => Hits, () => Misses, () => Evictions);
    }

    /// <summary>The number of lookups that found a text.</summary>
    public long Hits => Interlocked.Read(ref hits);

    /// <summary>The number of texts translated.</summary>
    public long Misses => Interlocked.Read(ref misses);

    /// <summary>The number of texts evicted.</summary>
    public long Evictions => Interlocked.Read(ref evictions);

    /// <summary>The number of texts held.</summary>
    public int TextCount => Volatile.Read(ref textCount);

    /// <summary>The number of shapes held; each holds at least one text.</summary>
    public int ShapeCount => Volatile.Read(ref shapeCount);

    /// <summary>The meter publishing the counters.</summary>
    public Meter Meter => metrics.Meter;

    /// <summary>
    /// The text of <paramref name="tree"/>'s shape and null pattern, translated by <paramref name="translate"/> on a miss.
    /// A translation that throws caches nothing.
    /// </summary>
    /// <param name="tree">The query's tree.</param>
    /// <param name="terminal">The operator that executes it.</param>
    /// <param name="translate">Translates a shape for a null pattern; called outside the cache's lock.</param>
    /// <param name="slotValues">The query's slot values, in slot order.</param>
    /// <param name="splitDefault">The running context's splitting default, part of a shape that writes none.</param>
    /// <returns>The text.</returns>
    public QueryText GetOrAdd(
        Expression tree,
        TerminalOperator terminal,
        Func<ShapeKey, ulong[], QueryText> translate,
        out object?[] slotValues,
        bool? splitDefault = null
    )
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(translate);
        Shape? shape = Find(ShapeKey.HashOf(tree, terminal), tree, terminal, splitDefault, out slotValues);
        if (shape is null)
        {
            ShapeKey key = ShapeKey.Capture(tree, terminal, splitDefault);
            if (!key.TryMatch(tree, terminal, out slotValues, splitDefault))
                return Uncached(key, tree, translate, out slotValues);
            shape = new Shape(key);
        }

        ulong[] pattern = NullPattern.Of(shape.Key.Slots, slotValues);
        if (shape.Find(pattern) is { } found)
        {
            Volatile.Write(ref found.Stamp, Interlocked.Increment(ref clock));
            Interlocked.Increment(ref hits);
            return found.Text;
        }

        QueryText text = translate(shape.Key, pattern);
        Interlocked.Increment(ref misses);
        return Add(shape, tree, pattern, text);
    }

    /// <summary>The number of texts of each shape held, for the tests' consistency checks.</summary>
    /// <returns>One count per shape.</returns>
    public IReadOnlyList<int> TextsPerShape()
    {
        lock (gate)
            return [.. shapes.Values.SelectMany(bucket => bucket).Select(shape => shape.Texts.Length)];
    }

    private Shape? Find(int hash, Expression tree, TerminalOperator terminal, bool? splitDefault, out object?[] slotValues)
    {
        if (shapes.TryGetValue(hash, out Shape[]? bucket))
        {
            foreach (Shape shape in bucket)
            {
                if (shape.Key.TryMatch(tree, terminal, out slotValues, splitDefault))
                    return shape;
            }
        }
        slotValues = [];
        return null;
    }

    // A tree its own shape cannot match holds a node kind the comparer does not handle: never cached, never a false hit.
    private QueryText Uncached(
        ShapeKey key,
        Expression tree,
        Func<ShapeKey, ulong[], QueryText> translate,
        out object?[] slotValues
    )
    {
        IReadOnlyList<ValueSlot> slots = ValueSlots.Find(tree);
        slotValues = [.. slots.Select(slot => ParameterEvaluator.Build(slot)(ParameterEvaluator.Collect(slot.Subtree)))];
        QueryText text = translate(key, NullPattern.Of(slots, slotValues));
        Interlocked.Increment(ref misses);
        return text;
    }

    private QueryText Add(Shape shape, Expression tree, ulong[] pattern, QueryText text)
    {
        lock (gate)
        {
            // A new shape, or one evicted while the text was translated: look it up again, so no text is ever held by a
            // shape the table no longer lists.
            if (!shape.Listed)
                shape = Listed(shape.Key, tree);
            if (shape.Find(pattern) is { } existing)
                return existing.Text;

            shape.Texts = [.. shape.Texts, new Entry(pattern, text, Interlocked.Increment(ref clock))];
            Interlocked.Increment(ref textCount);
            if (textCount > capacity)
                Evict();
            return text;
        }
    }

    private Shape Listed(ShapeKey key, Expression tree)
    {
        Shape[] bucket = shapes.TryGetValue(key.Hash, out Shape[]? found) ? found : [];
        foreach (Shape listed in bucket)
        {
            if (listed.Key.Matches(tree, key.Terminal, key.SplitDefault))
                return listed;
        }

        var shape = new Shape(key) { Listed = true };
        shapes[key.Hash] = [.. bucket, shape];
        Interlocked.Increment(ref shapeCount);
        return shape;
    }

    // Under the gate. Stamps written by concurrent hits make the order approximate.
    private void Evict()
    {
        List<(long Stamp, Shape Shape, Entry Entry)> all = new(textCount);
        foreach (Shape[] bucket in shapes.Values)
        {
            foreach (Shape shape in bucket)
            {
                foreach (Entry entry in shape.Texts)
                    all.Add((Volatile.Read(ref entry.Stamp), shape, entry));
            }
        }
        all.Sort(static (a, b) => a.Stamp.CompareTo(b.Stamp));

        int count = Math.Max(1, all.Count / 8);
        HashSet<Entry> removed = [];
        HashSet<Shape> touched = [];
        for (int i = 0; i < count; i++)
        {
            removed.Add(all[i].Entry);
            touched.Add(all[i].Shape);
        }
        foreach (Shape shape in touched)
        {
            shape.Texts = [.. shape.Texts.Where(entry => !removed.Contains(entry))];
            if (shape.Texts.Length == 0)
                Unlist(shape);
        }
        Interlocked.Add(ref textCount, -count);
        Interlocked.Add(ref evictions, count);
    }

    private void Unlist(Shape shape)
    {
        int hash = shape.Key.Hash;
        Shape[] remaining = [.. shapes[hash].Where(listed => listed != shape)];
        if (remaining.Length == 0)
            shapes.TryRemove(hash, out _);
        else
            shapes[hash] = remaining;
        shape.Listed = false;
        Interlocked.Decrement(ref shapeCount);
    }

    private sealed class Shape(ShapeKey key)
    {
        private volatile Entry[] texts = [];

        public ShapeKey Key { get; } = key;

        // Written under the gate, read by lookups without it.
        public Entry[] Texts
        {
            get => texts;
            set => texts = value;
        }

        // False before the shape is listed and once eviction has removed it (the removed mark); used under the gate.
        public bool Listed { get; set; }

        public Entry? Find(ulong[] pattern)
        {
            foreach (Entry entry in texts)
            {
                if (entry.Pattern.AsSpan().SequenceEqual(pattern))
                    return entry;
            }
            return null;
        }
    }

    private sealed class Entry(ulong[] pattern, QueryText text, long stamp)
    {
        public long Stamp = stamp;

        public ulong[] Pattern { get; } = pattern;

        public QueryText Text { get; } = text;
    }
}

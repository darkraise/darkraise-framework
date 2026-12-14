using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using System.Linq.Expressions;
using Darkraise.Data.Sql;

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

    /// <summary>
    /// The Warning logged when the text is first used because one level of its includes holds several collections, or null.
    /// </summary>
    public string? IncludeWarning { get; init; }

    /// <summary>
    /// The Warning logged when the text is first used because its projection joins several collections side by side, or
    /// null.
    /// </summary>
    public string? CollectionWarning { get; init; }

    /// <summary>For a split query, the statements after this text's own and their shaper; null otherwise (spec §3.8).</summary>
    public SplitText? Split { get; init; }

    /// <summary>
    /// The list placeholders of a template text (<see cref="GeneratedQuery.Lists"/>): empty for a text that is sent as it
    /// is.
    /// </summary>
    public IReadOnlyList<SqlListHole> Lists { get; init; } = [];

    /// <summary>Whether this text or a split statement after it is a template that <see cref="PaddedLists"/> finishes.</summary>
    public bool HasLists => Lists.Count > 0 || Split is { Lists.Count: > 0 };

    /// <summary>A template's finished texts.</summary>
    public FinishedTexts Finished => finished ?? Interlocked.CompareExchange(ref finished, new(), null) ?? finished;

    private FinishedTexts? finished;

    private int pagingWarned;

    private int includeWarned;

    private int collectionWarned;

    /// <summary>True for the first caller only, and only when the text has a paging Warning: it is logged once per text.</summary>
    public bool ClaimPagingWarning() => PagingWarning is not null && Interlocked.Exchange(ref pagingWarned, 1) == 0;

    /// <summary>True for the first caller only, and only when the text has an include Warning: it is logged once per text.</summary>
    public bool ClaimIncludeWarning() => IncludeWarning is not null && Interlocked.Exchange(ref includeWarned, 1) == 0;

    /// <summary>True for the first caller only, and only when the text has a collection Warning: it is logged once per text.</summary>
    public bool ClaimCollectionWarning() => CollectionWarning is not null && Interlocked.Exchange(ref collectionWarned, 1) == 0;
}

/// <summary>The slots of a splice shape that hold captured queries, each with the live subtree it matched (spec §3.7).</summary>
/// <param name="Slots">Each slot's index and its subtree in the tree that was matched.</param>
[Experimental("DRDATA001")]
internal sealed record SpliceSlots(IReadOnlyList<(int Slot, Expression Subtree)> Slots);

/// <summary>
/// A model's SQL texts, found by shape and null pattern (spec §3.4). It holds at most <c>capacity</c> entries, each a text
/// or a splice shape (a shape whose slots hold captured queries, which holds no text, spec §3.7): an insertion past the
/// bound evicts the least recently used eighth in one sweep, and a shape left with no text is removed with it. Lookups
/// take no lock; insertions and evictions take one.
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
    private int spliceCount;
    private int shapeCount;

    /// <summary>Creates an empty cache and its counters.</summary>
    /// <param name="contextTypeName">The context type's full name, the counters' <c>db.context.type</c> tag.</param>
    /// <param name="capacity">The most entries the cache holds: texts and splice shapes together.</param>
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

    /// <summary>The number of entries evicted: texts and splice shapes.</summary>
    public long Evictions => Interlocked.Read(ref evictions);

    /// <summary>The number of texts held.</summary>
    public int TextCount => Volatile.Read(ref textCount);

    /// <summary>The number of shapes held; each holds at least one text, or is a splice shape, which holds none.</summary>
    public int ShapeCount => Volatile.Read(ref shapeCount);

    /// <summary>The meter publishing the counters.</summary>
    public Meter Meter => metrics.Meter;

    /// <summary>
    /// The text of <paramref name="tree"/>'s shape and null pattern, translated by <paramref name="translate"/> on a miss.
    /// A translation that throws caches nothing. The tree holds no captured query: the splice has run.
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
        ShapeMatch match = Match(tree, terminal, splitDefault);
        slotValues = match.SlotValues;
        return GetOrAdd(match, tree, translate);
    }

    /// <summary>
    /// The text of the shape <paramref name="match"/> found for <paramref name="tree"/>, translated by
    /// <paramref name="translate"/> on a miss. A translation that throws caches nothing.
    /// </summary>
    /// <param name="match">What <see cref="Match"/> returned for <paramref name="tree"/>: a shape with no captured query.</param>
    /// <param name="tree">The query's tree.</param>
    /// <param name="translate">Translates a shape for a null pattern; called outside the cache's lock.</param>
    /// <returns>The text.</returns>
    public QueryText GetOrAdd(ShapeMatch match, Expression tree, Func<ShapeKey, ulong[], QueryText> translate)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(translate);
        if (match.Splice is not null)
            throw new InvalidOperationException("A tree that holds a captured query is spliced before its text is found.");

        ulong[] pattern = NullPattern.Of(match.Key.Slots, match.SlotValues);
        // A tree its own shape cannot match holds a node kind the comparer does not handle: never cached, never a false hit.
        if (match.Listing is not Shape shape)
        {
            QueryText uncached = translate(match.Key, pattern);
            Interlocked.Increment(ref misses);
            return uncached;
        }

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

    /// <summary>
    /// Finds or captures <paramref name="tree"/>'s shape and evaluates its slots (spec §3.7): a splice shape is listed when
    /// it is first captured and stamped on each match, and its match names the slots to splice; any other shape is listed
    /// when its first text is added.
    /// </summary>
    /// <param name="tree">The query's tree.</param>
    /// <param name="terminal">The operator that executes it.</param>
    /// <param name="splitDefault">The running context's splitting default.</param>
    /// <returns>The shape, its slot values and the slots to splice.</returns>
    public ShapeMatch Match(Expression tree, TerminalOperator terminal, bool? splitDefault = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        if (shapes.TryGetValue(ShapeKey.HashOf(tree, terminal), out Shape[]? bucket))
        {
            foreach (Shape listed in bucket)
            {
                Expression[]? live = listed.Splices.Length == 0 ? null : new Expression[listed.Key.Slots.Count];
                if (listed.Key.TryMatch(tree, terminal, out object?[] values, splitDefault, live))
                {
                    if (live is not null)
                        Volatile.Write(ref listed.Stamp, Interlocked.Increment(ref clock));
                    return Matched(listed, values, live);
                }
            }
        }

        var shape = new Shape(ShapeKey.Capture(tree, terminal, splitDefault));
        Expression[]? captured = shape.Splices.Length == 0 ? null : new Expression[shape.Key.Slots.Count];
        if (!shape.Key.TryMatch(tree, terminal, out object?[] slotValues, splitDefault, captured))
            return Unmatched(shape, tree);
        if (captured is not null)
            shape = ListSplice(shape, tree);
        return Matched(shape, slotValues, captured);
    }

    /// <summary>
    /// The captured queries to splice into <paramref name="tree"/>, or null when its shape holds none (spec §3.7).
    /// </summary>
    /// <param name="tree">The query's tree.</param>
    /// <param name="terminal">The operator that executes it.</param>
    /// <param name="slotValues">The tree's slot values, in slot order.</param>
    /// <param name="splitDefault">The running context's splitting default.</param>
    /// <returns>The slots to splice, or null.</returns>
    public SpliceSlots? FindSplice(
        Expression tree,
        TerminalOperator terminal,
        out object?[] slotValues,
        bool? splitDefault = null
    )
    {
        ShapeMatch match = Match(tree, terminal, splitDefault);
        slotValues = match.SlotValues;
        return match.Splice;
    }

    /// <summary>
    /// The number of texts of each shape held, for the tests' consistency checks; a splice shape holds no text, so its
    /// count is 0.
    /// </summary>
    /// <returns>One count per shape.</returns>
    public IReadOnlyList<int> TextsPerShape()
    {
        lock (gate)
            return [.. shapes.Values.SelectMany(bucket => bucket).Select(shape => shape.Texts.Length)];
    }

    /// <summary>The shape a tree matched or captured, its slot values and the captured queries it holds (spec §3.7).</summary>
    /// <param name="key">The shape.</param>
    /// <param name="slotValues">The tree's slot values, in slot order.</param>
    /// <param name="splice">The slots to splice; null when the shape holds no captured query.</param>
    /// <param name="setSlots">The slots whose static type is <c>DbSet&lt;T&gt;</c>.</param>
    /// <param name="collectionSlots">The slots the null pattern enumerates.</param>
    /// <param name="listing">The cache's own record of the shape; null for a tree its own shape cannot match.</param>
    public readonly struct ShapeMatch(
        ShapeKey key,
        object?[] slotValues,
        SpliceSlots? splice,
        IReadOnlyList<int> setSlots,
        IReadOnlyList<int> collectionSlots,
        object? listing
    )
    {
        /// <summary>The shape.</summary>
        public ShapeKey Key { get; } = key;

        /// <summary>The tree's slot values, in slot order.</summary>
        public object?[] SlotValues { get; } = slotValues;

        /// <summary>The slots to splice; null when the shape holds no captured query and its text can be found.</summary>
        public SpliceSlots? Splice { get; } = splice;

        /// <summary>The slots whose static type is <c>DbSet&lt;T&gt;</c>, each a set of the context that runs the query.</summary>
        public IReadOnlyList<int> SetSlots { get; } = setSlots;

        /// <summary>The slots the null pattern enumerates, whose values must not be queries.</summary>
        public IReadOnlyList<int> CollectionSlots { get; } = collectionSlots;

        internal object? Listing { get; } = listing;
    }

    private static ShapeMatch Matched(Shape shape, object?[] values, Expression[]? live) =>
        new(
            shape.Key,
            values,
            live is null ? null : new SpliceSlots([.. shape.Splices.Select(slot => (slot, live[slot]))]),
            shape.Sets,
            shape.Collections,
            shape
        );

    // The uncached path: the tree's live slots stand for the shape's, in the same walk order, and are spliced as found.
    private static ShapeMatch Unmatched(Shape shape, Expression tree)
    {
        IReadOnlyList<ValueSlot> slots = ValueSlots.Find(tree);
        object?[] values = [.. slots.Select(slot => ParameterEvaluator.Build(slot)(ParameterEvaluator.Collect(slot.Subtree)))];
        SpliceSlots? splice =
            shape.Splices.Length == 0 ? null : new SpliceSlots([.. shape.Splices.Select(slot => (slot, slots[slot].Subtree))]);
        return new ShapeMatch(shape.Key, values, splice, shape.Sets, shape.Collections, null);
    }

    private Shape ListSplice(Shape shape, Expression tree)
    {
        lock (gate)
        {
            Shape listed = Listed(shape, tree);
            Volatile.Write(ref listed.Stamp, Interlocked.Increment(ref clock));
            if (listed == shape)
            {
                spliceCount++;
                if (textCount + spliceCount > capacity)
                    Evict();
            }
            return listed;
        }
    }

    private QueryText Add(Shape shape, Expression tree, ulong[] pattern, QueryText text)
    {
        lock (gate)
        {
            // A new shape, or one evicted while the text was translated: look it up again, so no text is ever held by a
            // shape the table no longer lists.
            if (!shape.Listed)
                shape = Listed(shape, tree);
            if (shape.Find(pattern) is { } existing)
                return existing.Text;

            shape.Texts = [.. shape.Texts, new Entry(pattern, text, Interlocked.Increment(ref clock))];
            Interlocked.Increment(ref textCount);
            if (textCount + spliceCount > capacity)
                Evict();
            return text;
        }
    }

    // The listed shape of the tree, or the given one once listed. Under the gate.
    private Shape Listed(Shape shape, Expression tree)
    {
        ShapeKey key = shape.Key;
        Shape[] bucket = shapes.TryGetValue(key.Hash, out Shape[]? found) ? found : [];
        foreach (Shape listed in bucket)
        {
            if (listed.Key.Matches(tree, key.Terminal, key.SplitDefault))
                return listed;
        }

        shape.Listed = true;
        shapes[key.Hash] = [.. bucket, shape];
        Interlocked.Increment(ref shapeCount);
        return shape;
    }

    // Under the gate. Stamps written by concurrent hits make the order approximate. A splice shape is one entry, stamped
    // on the shape itself.
    private void Evict()
    {
        List<(long Stamp, Shape Shape, Entry? Entry)> all = new(textCount + spliceCount);
        foreach (Shape[] bucket in shapes.Values)
        {
            foreach (Shape shape in bucket)
            {
                if (shape.Splices.Length > 0)
                    all.Add((Volatile.Read(ref shape.Stamp), shape, null));
                foreach (Entry entry in shape.Texts)
                    all.Add((Volatile.Read(ref entry.Stamp), shape, entry));
            }
        }
        all.Sort(static (a, b) => a.Stamp.CompareTo(b.Stamp));

        int count = Math.Max(1, all.Count / 8);
        int texts = 0;
        HashSet<Entry> removed = [];
        HashSet<Shape> touched = [];
        for (int i = 0; i < count; i++)
        {
            if (all[i].Entry is { } entry)
            {
                removed.Add(entry);
                touched.Add(all[i].Shape);
                texts++;
            }
            else
            {
                Unlist(all[i].Shape);
                spliceCount--;
            }
        }
        foreach (Shape shape in touched)
        {
            shape.Texts = [.. shape.Texts.Where(entry => !removed.Contains(entry))];
            if (shape.Texts.Length == 0)
                Unlist(shape);
        }
        Interlocked.Add(ref textCount, -texts);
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

    private sealed class Shape
    {
        private volatile Entry[] texts = [];

        // A splice shape's stamp: refreshed on each match, read by the eviction sweep.
        public long Stamp;

        public Shape(ShapeKey key)
        {
            Key = key;
            List<int> splices = [];
            List<int> sets = [];
            List<int> collections = [];
            foreach (ValueSlot slot in key.Slots)
            {
                if (SlotWalker.SetEntityType(slot.Type) is not null)
                    sets.Add(slot.Index);
                else if (typeof(IQueryable).IsAssignableFrom(slot.Type))
                    splices.Add(slot.Index);
                else if (NullPattern.IsCollection(slot.Type))
                    collections.Add(slot.Index);
            }
            Splices = [.. splices];
            Sets = [.. sets];
            Collections = [.. collections];
        }

        public ShapeKey Key { get; }

        // The slots whose static type is an IQueryable other than DbSet<T>: the shape holds no text when there is one.
        public int[] Splices { get; }

        // The slots whose static type is DbSet<T>.
        public int[] Sets { get; }

        // The slots the null pattern enumerates.
        public int[] Collections { get; }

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

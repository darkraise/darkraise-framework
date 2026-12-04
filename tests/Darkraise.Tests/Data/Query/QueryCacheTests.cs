using System.Diagnostics.Metrics;
using System.Linq.Expressions;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;

namespace Darkraise.Tests.Data.Query;

public sealed class QueryCacheTests
{
    private static readonly string ContextName = typeof(QueryShop).FullName!;

    [Fact]
    public void Hit_after_miss()
    {
        using QueryShop shop = QueryShop.Offline();
        var cache = new QueryCache(ContextName);
        int translated = 0;

        QueryText first = cache.GetOrAdd(ByNickname(shop, "a"), TerminalOperator.ToList, Counting(), out object?[] firstValues);
        QueryText second = cache.GetOrAdd(ByNickname(shop, "b"), TerminalOperator.ToList, Counting(), out object?[] secondValues);

        Assert.Same(first, second);
        Assert.Equal(1, translated);
        Assert.Equal(["a"], firstValues);
        Assert.Equal(["b"], secondValues);
        Assert.Equal(1, cache.Misses);
        Assert.Equal(1, cache.Hits);

        QueryText withNull = cache.GetOrAdd(ByNickname(shop, null), TerminalOperator.ToList, Counting(), out _);
        Assert.NotSame(first, withNull);
        Assert.Equal(2, cache.Misses);
        Assert.Same(withNull, cache.GetOrAdd(ByNickname(shop, null), TerminalOperator.ToList, Counting(), out _));
        Assert.Equal(2, cache.Hits);
        Assert.Equal(2, translated);
        Assert.Equal(1, cache.ShapeCount);
        Assert.Equal(2, cache.TextCount);

        Func<ShapeKey, ulong[], QueryText> Counting() =>
            (key, pattern) =>
            {
                translated++;
                return Text($"q{translated}");
            };
    }

    [Fact]
    public void Bound_and_eviction()
    {
        using QueryShop shop = QueryShop.Offline();
        var cache = new QueryCache(ContextName);

        for (int i = 0; i < 1024; i++)
            Add(cache, shop, i);
        Assert.Equal(1024, cache.TextCount);
        Assert.Equal(0, cache.Evictions);
        QueryText recent = cache.GetOrAdd(Variant(shop, 0), Terminal(0), Refuse, out _);

        for (int i = 1024; i < 1100; i++)
            Add(cache, shop, i);

        Assert.InRange(cache.TextCount, 1, 1024);
        Assert.True(cache.Evictions > 0);
        Assert.Equal(1100, cache.TextCount + cache.Evictions);
        IReadOnlyList<int> perShape = cache.TextsPerShape();
        Assert.All(perShape, count => Assert.True(count > 0));
        Assert.Equal(cache.ShapeCount, perShape.Count);
        Assert.Equal(cache.TextCount, perShape.Sum());

        long hits = cache.Hits;
        Assert.Same(recent, cache.GetOrAdd(Variant(shop, 0), Terminal(0), Refuse, out _));
        Assert.Equal(hits + 1, cache.Hits);
    }

    [Fact]
    public void Concurrent_first_executions()
    {
        using QueryShop shop = QueryShop.Offline();
        var cache = new QueryCache(ContextName);
        using var start = new Barrier(16);
        var results = new QueryText[16];
        // A context is not thread-safe (DbContext.Set<T>() included): the trees are built here, only the cache is raced.
        Expression[] trees = [.. Enumerable.Range(0, 16).Select(i => ByNickname(shop, $"n{i}"))];
        Thread[] threads =
        [
            .. Enumerable
                .Range(0, 16)
                .Select(i => new Thread(() =>
                {
                    Expression tree = trees[i];
                    start.SignalAndWait();
                    results[i] = cache.GetOrAdd(
                        tree,
                        TerminalOperator.ToList,
                        (key, pattern) =>
                        {
                            Thread.Sleep(20);
                            return Text("SELECT 1");
                        },
                        out _
                    );
                })),
        ];

        foreach (Thread thread in threads)
            thread.Start();
        foreach (Thread thread in threads)
            thread.Join();

        Assert.All(results, text => Assert.Equal("SELECT 1", text.Sql));
        Assert.Equal(1, cache.TextCount);
        Assert.Equal(1, cache.ShapeCount);
        Assert.Equal(16, cache.Hits + cache.Misses);
    }

    [Fact]
    public void Tree_its_own_shape_cannot_match_is_never_cached()
    {
        using QueryShop shop = QueryShop.Offline();
        var cache = new QueryCache(ContextName);
        ParameterExpression p = Expression.Parameter(typeof(Patron), "p");
        // The comparer handles no BlockExpression, so the captured shape never matches its own tree.
        Expression<Func<Patron, bool>> blocked = Expression.Lambda<Func<Patron, bool>>(
            Expression.GreaterThan(Expression.Block(Expression.Property(p, nameof(Patron.Age))), Expression.Constant(30)),
            p
        );
        Expression tree = shop.Patrons.Where(blocked).Expression;
        int translated = 0;

        for (int run = 0; run < 2; run++)
        {
            QueryText text = cache.GetOrAdd(
                tree,
                TerminalOperator.ToList,
                (key, pattern) =>
                {
                    translated++;
                    return Text("uncached");
                },
                out object?[] values
            );
            Assert.Equal("uncached", text.Sql);
            Assert.Equal([30], values);
        }

        Assert.Equal(2, translated);
        Assert.Equal(2, cache.Misses);
        Assert.Equal(0, cache.Hits);
        Assert.Equal(0, cache.TextCount);
        Assert.Equal(0, cache.ShapeCount);
    }

    [Fact]
    public void Removed_shape_race()
    {
        using QueryShop shop = QueryShop.Offline();
        var cache = new QueryCache(ContextName, capacity: 8);
        cache.GetOrAdd(ByNickname(shop, "a"), TerminalOperator.ToList, (key, pattern) => Text("a, not null"), out _);
        Assert.Equal(1, cache.ShapeCount);

        QueryText added = cache.GetOrAdd(
            ByNickname(shop, null),
            TerminalOperator.ToList,
            (key, pattern) =>
            {
                for (int i = 0; i < 8; i++)
                    Add(cache, shop, i);
                Assert.Equal(1, cache.Evictions);
                return Text("a, null");
            },
            out _
        );

        long hits = cache.Hits;
        Assert.Same(added, cache.GetOrAdd(ByNickname(shop, null), TerminalOperator.ToList, Refuse, out _));
        Assert.Equal(hits + 1, cache.Hits);
        IReadOnlyList<int> perShape = cache.TextsPerShape();
        Assert.All(perShape, count => Assert.True(count > 0));
        Assert.Equal(cache.ShapeCount, perShape.Count);
        Assert.Equal(cache.TextCount, perShape.Sum());
        Assert.Equal(10, cache.TextCount + cache.Evictions);
    }

    [Fact]
    public void Metrics()
    {
        using QueryShop shop = QueryShop.Offline();
        var cache = new QueryCache(ContextName, capacity: 8);
        for (int i = 0; i < 9; i++)
            Add(cache, shop, i);
        cache.GetOrAdd(Variant(shop, 8), Terminal(8), Refuse, out _);
        var seen = new Dictionary<string, long>();
        var tags = new HashSet<string?>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter == cache.Meter)
                l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>(
            (instrument, value, measurementTags, state) =>
            {
                seen[instrument.Name] = value;
                foreach (KeyValuePair<string, object?> tag in measurementTags)
                {
                    if (tag.Key == "db.context.type")
                        tags.Add(tag.Value as string);
                }
            }
        );
        listener.Start();

        listener.RecordObservableInstruments();

        Assert.Equal("Darkraise.Data", cache.Meter.Name);
        Assert.Equal(cache.Hits, seen["darkraise.data.query.cache_hits"]);
        Assert.Equal(cache.Misses, seen["darkraise.data.query.cache_misses"]);
        Assert.Equal(cache.Evictions, seen["darkraise.data.query.cache_evictions"]);
        Assert.Equal(new long[] { 1, 9, 1 }, new[] { cache.Hits, cache.Misses, cache.Evictions });
        Assert.Equal([ContextName], tags);
    }

    [Fact]
    public void One_cache_per_model()
    {
        using QueryShop first = QueryShop.Offline();
        using QueryShop second = QueryShop.Offline();

        Assert.Same(first.GetQueries(), second.GetQueries());
    }

    private static QueryText Text(string sql) => new(sql, [], new object(), null);

    private static QueryText Refuse(ShapeKey key, ulong[] pattern) => throw new InvalidOperationException("translated");

    private static Expression ByNickname(QueryShop shop, string? nickname) =>
        shop.Patrons.Where(p => p.Nickname == nickname).Expression;

    // Eleven shapes, one per terminal, each with up to 100 texts: i % 100 picks the null pattern of seven nullable slots.
    private static Expression Variant(QueryShop shop, int i)
    {
        string?[] v = [.. Enumerable.Range(0, 7).Select(bit => ((i % 100) >> bit & 1) == 1 ? null : "x")];
        return shop
            .Patrons.Where(p =>
                p.Nickname == v[0]
                && p.Nickname == v[1]
                && p.Nickname == v[2]
                && p.Nickname == v[3]
                && p.Nickname == v[4]
                && p.Nickname == v[5]
                && p.Nickname == v[6]
            )
            .Expression;
    }

    private static TerminalOperator Terminal(int i) => (TerminalOperator)(i / 100);

    private static void Add(QueryCache cache, QueryShop shop, int i)
    {
        long misses = cache.Misses;
        cache.GetOrAdd(Variant(shop, i), Terminal(i), (key, pattern) => Text($"q{i}"), out _);
        Assert.Equal(misses + 1, cache.Misses);
    }
}

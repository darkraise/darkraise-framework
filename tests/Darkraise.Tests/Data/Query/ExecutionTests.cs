using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using Darkraise.Data;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;
using Darkraise.Tests.Data.Saving.Fakes;
using Xunit;

namespace Darkraise.Tests.Data.Query;

public sealed class ExecutionTests
{
    private const string NoElements = "Sequence contains no elements";
    private const string MoreThanOne = "Sequence contains more than one element";

    public sealed class Holder
    {
        public string Name { get; set; } = "Ada";
    }

    public sealed class Unmapped;

    [Fact]
    public async Task Terminals()
    {
        ScriptedSource source = new();
        using QueryShop shop = new(Scripted.Options<QueryShop>(source));
        IQueryable<int> ages = shop.Patrons.Select(p => p.Age);

        await Refused(source, NoElements, () => ages.FirstAsync());
        await Refused(source, NoElements, () => ages.SingleAsync());
        await Refused(source, MoreThanOne, () => ages.SingleAsync(), [1], [2]);
        await Refused(source, MoreThanOne, () => ages.SingleOrDefaultAsync(), [1], [2]);
        Assert.Equal(0, await Answered(source, () => ages.FirstOrDefaultAsync()));
        Assert.Equal(0, await Answered(source, () => ages.SingleOrDefaultAsync()));
        Assert.Equal(4, await Answered(source, () => ages.SingleAsync(), [4]));

        Assert.Equal(0, await Answered(source, () => ages.SumAsync(), new object?[] { null }));
        Assert.Equal(0m, await Answered(source, () => shop.Patrons.SumAsync(p => p.Discount), new object?[] { null }));
        await Refused(source, NoElements, () => ages.MinAsync(), new object?[] { null });
        await Refused(source, NoElements, () => ages.MaxAsync(), new object?[] { null });
        await Refused(source, NoElements, () => ages.AverageAsync(), new object?[] { null });
        Assert.Null(await Answered(source, () => shop.Patrons.MaxAsync(p => p.Discount), new object?[] { null }));
        Assert.Null(await Answered(source, () => shop.Patrons.AverageAsync(p => p.Discount), new object?[] { null }));
        Assert.Equal(2.5, await Answered(source, () => ages.AverageAsync(), [2.5]));

        Assert.Equal(3_000_000_000L, await Answered(source, () => shop.Patrons.LongCountAsync(), [3_000_000_000L]));
        source.Enqueue(
            ScriptStep.Rows(
                new StatementResult(
                    -1,
                    [
                        [3_000_000_000L],
                    ]
                )
            )
        );
        await Assert.ThrowsAsync<OverflowException>(() => shop.Patrons.CountAsync());

        Assert.Equal(new[] { 1, 2 }, await Answered(source, () => ages.ToArrayAsync(), [1], [2]));
        Assert.Equal([1, 2], await Answered(source, () => ages.ToListAsync(), [1], [2]));

        Assert.Equal(
            5,
            await Composed(
                source,
                shop,
                () => shop.Patrons.CountAsync(p => p.IsActive),
                shop.Patrons.Where(p => p.IsActive),
                TerminalOperator.Count,
                [5L]
            )
        );
        Assert.True(
            await Composed(
                source,
                shop,
                () => shop.Patrons.AnyAsync(p => p.IsActive),
                shop.Patrons.Where(p => p.IsActive),
                TerminalOperator.Any,
                [true]
            )
        );
        Assert.False(
            await Composed(
                source,
                shop,
                () => shop.Patrons.AllAsync(p => p.IsActive),
                shop.Patrons.Where(p => p.IsActive),
                TerminalOperator.All,
                [false]
            )
        );
        Assert.Equal(9, await Composed(source, shop, () => shop.Patrons.SumAsync(p => p.Age), ages, TerminalOperator.Sum, [9]));
        Assert.Equal(7, await Composed(source, shop, () => shop.Patrons.MinAsync(p => p.Age), ages, TerminalOperator.Min, [7]));
        Assert.Equal(
            3,
            await Composed(
                source,
                shop,
                () => ages.FirstOrDefaultAsync(a => a > 2),
                ages.Where(a => a > 2),
                TerminalOperator.FirstOrDefault,
                [3]
            )
        );
    }

    [Fact]
    public async Task Foreign_source()
    {
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new List<Patron>().AsQueryable().ToListAsync()
        );

        Assert.Equal(
            "The source is not a query of a Darkraise.Data context: ToListAsync applies only to a DbSet<T> or a query composed from one.",
            error.Message
        );
    }

    [Fact]
    public async Task Second_operation_refused()
    {
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ScriptedSource source = new(
            ScriptStep.Block(
                release.Task,
                ScriptStep.Rows(
                    new StatementResult(
                        -1,
                        [
                            [1],
                            [2],
                        ]
                    )
                ),
                reached
            )
        );
        using QueryShop shop = new(Scripted.Options<QueryShop>(source));

        Task<List<int>> first = shop.Patrons.Select(p => p.Age).ToListAsync(TestContext.Current.CancellationToken);
        await reached.Task;
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            shop.Patrons.Select(p => p.Age).CountAsync(TestContext.Current.CancellationToken)
        );
        release.SetResult();

        Assert.Contains("'ToListAsync'", error.Message, StringComparison.Ordinal);
        Assert.Equal([1, 2], await first);
    }

    [Fact]
    public async Task Cancellation()
    {
        ScriptedSource source = new();
        using QueryShop shop = new(Scripted.Options<QueryShop>(source));
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            shop.Patrons.Select(p => p.Age).ToListAsync(cancelled.Token)
        );
        Assert.Equal(0, source.RoundTrips);

        using CancellationTokenSource reading = new();
        source.Enqueue(
            ScriptStep.CancelThen(
                reading,
                ScriptStep.BareCancelBuffered(
                    ScriptStep.Rows(
                        new StatementResult(
                            -1,
                            [
                                [1],
                                [2],
                            ]
                        )
                    )
                )
            )
        );
        Exception error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            shop.Patrons.Select(p => p.Age).ToListAsync(reading.Token)
        );
        Assert.Equal(typeof(OperationCanceledException), error.GetType());
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Inside_a_user_transaction()
    {
        ScriptedSource source = new(
            ScriptStep.Rows(
                new StatementResult(
                    -1,
                    [
                        [1],
                        [2],
                    ]
                )
            ),
            ScriptStep.Ok()
        );
        using QueryShop shop = new(Scripted.Options<QueryShop>(source));

        await using (await shop.Database.BeginTransactionAsync(TestContext.Current.CancellationToken))
            Assert.Equal([1, 2], await shop.Patrons.Select(p => p.Age).ToListAsync(TestContext.Current.CancellationToken));

        Assert.Equal(1, source.Rented);
        Assert.Equal(["BEGIN"], source.Sent[0].Take(1));
    }

    [Fact]
    public async Task Translation_failures_open_nothing()
    {
        ScriptedSource source = new();
        using QueryShop shop = new(Scripted.Options<QueryShop>(source));
        DateTime local = new(2026, 12, 4, 10, 0, 0, DateTimeKind.Local);
        IQueryable<Unmapped> unmapped = shop.QueryProvider.CreateQuery<Unmapped>(new QueryRootExpression<Unmapped>());

        await Assert.ThrowsAsync<NotSupportedException>(() => shop.Patrons.Select(p => p.Name.Substring(1)).ToListAsync());
        InvalidOperationException notInModel = await Assert.ThrowsAsync<InvalidOperationException>(() => unmapped.ToListAsync());
        Assert.Equal($"The entity type {nameof(Unmapped)} is not in the model.", notInModel.Message);
        await Assert.ThrowsAsync<ArgumentException>(() => shop.Patrons.Where(p => p.Created == local).ToListAsync());

        Assert.Equal(0, source.Rented);
    }

    [Fact]
    public async Task Cached_shape_keeps_no_value()
    {
        ScriptedSource source = new();
        DbContextOptions<QueryShop> options = Scripted.Options<QueryShop>(source);

        (WeakReference holder, WeakReference context) = await RunOnceAsync(source, options);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(holder.IsAlive);
        Assert.False(context.IsAlive);
        using QueryShop fresh = new(options);
        Assert.True(fresh.GetQueries().ShapeCount >= 1);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<(WeakReference Holder, WeakReference Context)> RunOnceAsync(
        ScriptedSource source,
        DbContextOptions<QueryShop> options
    )
    {
        source.Enqueue(
            ScriptStep.Rows(
                new StatementResult(
                    -1,
                    [
                        [1],
                    ]
                )
            )
        );
        Holder holder = new();
        QueryShop shop = new(options);
        Assert.Equal([1], await shop.Patrons.Where(p => p.Name == holder.Name).Select(p => p.Age).ToListAsync());
        shop.Dispose();
        return (new WeakReference(holder), new WeakReference(shop));
    }

    private static async Task Refused<T>(ScriptedSource source, string message, Func<Task<T>> run, params object?[][] rows)
    {
        source.Enqueue(ScriptStep.Rows(new StatementResult(-1, rows)));
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(run);
        Assert.Equal(message, error.Message);
        Assert.Equal(0, source.InUse);
    }

    private static async Task<T> Answered<T>(ScriptedSource source, Func<Task<T>> run, params object?[][] rows)
    {
        source.Enqueue(ScriptStep.Rows(new StatementResult(-1, rows)));
        T result = await run();
        Assert.Equal(0, source.InUse);
        return result;
    }

    // The overload sends exactly the text of the composed form.
    private static async Task<T> Composed<T>(
        ScriptedSource source,
        QueryShop shop,
        Func<Task<T>> run,
        IQueryable composed,
        TerminalOperator terminal,
        params object?[] row
    )
    {
        T result = await Answered(source, run, row);
        Assert.Equal(shop.QueryProvider.TranslateForTest(composed.Expression, terminal).Sql, source.Sent[^1][0]);
        return result;
    }
}

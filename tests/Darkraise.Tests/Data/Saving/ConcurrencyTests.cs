using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Logging;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Saving;

public sealed class ConcurrencyTests
{
    private static StatementResult Done() => new(0);

    private static StatementResult Stamped() =>
        new(
            1,
            [
                [1L],
            ]
        );

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact]
    public async Task Second_operation_throws()
    {
        TaskCompletionSource release = Signal();
        TaskCompletionSource reached = Signal();
        var source = new ScriptedSource(ScriptStep.Block(release.Task, ScriptStep.Rows(Stamped()), reached));
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var stamp = new Stamp { Id = 1 };
        context.Stamp.Add(stamp);
        EntityEntry<Stamp> entry = context.Entry(stamp);

        Task<int> save = context.SaveChangesAsync();
        await reached.Task;

        Exception[] refused =
        [
            Assert.Throws<InvalidOperationException>(() => context.Stamp.Add(new Stamp { Id = 2 })),
            Assert.Throws<InvalidOperationException>(() => context.Entry(stamp)),
            Assert.Throws<InvalidOperationException>(() => entry.State),
            Assert.Throws<InvalidOperationException>(() => entry.State = EntityState.Modified),
            await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync()),
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await context.Stamp.FindAsync(99)),
            await Assert.ThrowsAsync<InvalidOperationException>(() => context.Database.BeginTransactionAsync()),
        ];
        Assert.All(refused, error => Assert.Contains("'SaveChangesAsync'", error.Message, StringComparison.Ordinal));

        release.SetResult();
        Assert.Equal(1, await save);
        Assert.Equal(1L, stamp.Version);
        Assert.Equal(EntityState.Unchanged, entry.State);
        context.Stamp.Add(new Stamp { Id = 2 });
        Assert.Equal(1, source.Rented);
    }

    [Fact]
    public async Task Stream_stand_in_holds_the_connection()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Stamped()));
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var tracked = new Stamp { Id = 7 };
        context.Stamp.Attach(tracked);

        context.Hold.Take("AsAsyncEnumerable");
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Same(tracked, await context.Stamp.FindAsync(7));
        var added = new Stamp { Id = 1 };
        context.Stamp.Add(added);
        var dropped = new Stamp { Id = 2 };
        context.Stamp.Add(dropped);
        context.Stamp.Remove(dropped);
        Assert.Equal(EntityState.Added, context.Entry(added).State);

        Exception[] refused =
        [
            await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync()),
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await context.Stamp.FindAsync(99)),
            await Assert.ThrowsAsync<InvalidOperationException>(() => context.Database.BeginTransactionAsync()),
        ];
        Assert.All(refused, error => Assert.Contains("'AsAsyncEnumerable'", error.Message, StringComparison.Ordinal));
        Assert.Equal(0, source.Rented);
        Assert.Equal(EntityState.Added, context.Entry(added).State);

        context.Hold.Release();
        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.Equal(EntityState.Unchanged, context.Entry(added).State);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Disposal_during_a_save(bool disposeAsync, bool inTransaction)
    {
        TaskCompletionSource release = Signal();
        TaskCompletionSource reached = Signal();
        ScriptStep answer = inTransaction ? ScriptStep.Rows(Done(), Stamped(), Stamped()) : ScriptStep.Rows(Stamped(), Stamped());
        var source = new ScriptedSource(ScriptStep.Block(release.Task, answer, reached), ScriptStep.Ok());
        var context = new SavingContext(Scripted.Options<SavingContext>(source));
        if (inTransaction)
            await context.Database.BeginTransactionAsync();
        context.Stamp.AddRange(new Stamp { Id = 1 }, new Stamp { Id = 2 });

        Task<int> save = context.SaveChangesAsync();
        await reached.Task;
        if (disposeAsync)
            await context.DisposeAsync();
        else
            context.Dispose();

        Assert.False(save.IsCompleted);
        Assert.Equal(1, source.InUse);
        release.SetResult();
        Assert.Equal(2, await save);

        Assert.Equal(0, source.InUse);
        Assert.Equal([inTransaction ? "ROLLBACK" : "COMMIT"], source.Sent[^1]);
        Assert.Null(context.Database.CurrentTransaction);
        Assert.Throws<ObjectDisposedException>(() => context.Add(new Stamp { Id = 3 }));
    }

    [Fact]
    public async Task Disposal_with_an_open_transaction()
    {
        // DisposeAsync rolls the transaction back and returns its connection; a second disposal does nothing.
        var source = new ScriptedSource(ScriptStep.Rows(Done(), Stamped()), ScriptStep.Ok());
        var context = await SavedInTransactionAsync(source, logger: null);
        await context.DisposeAsync();
        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        Assert.Equal(0, source.InUse);
        int sent = source.RoundTrips;
        await context.DisposeAsync();
        context.Dispose();
        Assert.Equal(sent, source.RoundTrips);
        Assert.Null(context.BackgroundDisposal);

        // Dispose() returns before the rollback completes; the connection reaches the pool afterwards.
        TaskCompletionSource release = Signal();
        TaskCompletionSource reached = Signal();
        source = new ScriptedSource(ScriptStep.Rows(Done(), Stamped()), ScriptStep.Block(release.Task, ScriptStep.Ok(), reached));
        context = await SavedInTransactionAsync(source, logger: null);
        context.Dispose();
        await reached.Task;
        Task disposal = Assert.IsAssignableFrom<Task>(context.BackgroundDisposal);
        Assert.False(disposal.IsCompleted);
        Assert.Equal(1, source.InUse);
        release.SetResult();
        await disposal;
        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        Assert.Equal(0, source.InUse);
        context.Dispose();
        await context.DisposeAsync();

        // A failed background rollback throws nothing and logs one Warning.
        var logger = new RecordingLogger();
        source = new ScriptedSource(ScriptStep.Rows(Done(), Stamped()), ScriptStep.Fail(Errors.Broken()));
        context = await SavedInTransactionAsync(source, logger);
        context.Dispose();
        await Assert.IsAssignableFrom<Task>(context.BackgroundDisposal);
        Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Disposal_during_a_synchronous_member()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Done(), Stamped()), ScriptStep.Ok());
        SavingContext context = await SavedInTransactionAsync(source, logger: null);

        // A member such as Add running on another thread holds the detector while Dispose() runs.
        var scope = context.StateManager.Enter("Add");
        context.Dispose();
        Assert.Null(context.BackgroundDisposal);
        Assert.Equal(1, source.InUse);

        scope.Dispose();
        await Assert.IsAssignableFrom<Task>(context.BackgroundDisposal);
        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Disposed_context_members_throw()
    {
        var source = new ScriptedSource();
        var context = new SavingContext(Scripted.Options<SavingContext>(source));
        DbSet<Stamp> set = context.Stamp;
        var stamp = new Stamp { Id = 1 };
        set.Attach(stamp);
        EntityEntry<Stamp> entry = context.Entry(stamp);
        await context.DisposeAsync();

        var other = new Stamp { Id = 2 };
        Assert.Throws<ObjectDisposedException>(() => set.Add(other));
        Assert.Throws<ObjectDisposedException>(() => set.AddRange(other));
        Assert.Throws<ObjectDisposedException>(() => set.Attach(other));
        Assert.Throws<ObjectDisposedException>(() => set.Update(other));
        Assert.Throws<ObjectDisposedException>(() => set.Remove(stamp));
        Assert.Throws<ObjectDisposedException>(() => set.RemoveRange(stamp));
        Assert.Throws<ObjectDisposedException>(() => context.Add(other));
        Assert.Throws<ObjectDisposedException>(() => context.Attach(other));
        Assert.Throws<ObjectDisposedException>(() => context.Update(other));
        Assert.Throws<ObjectDisposedException>(() => context.Remove(stamp));
        Assert.Throws<ObjectDisposedException>(() => context.AddRange(other));
        Assert.Throws<ObjectDisposedException>(() => context.RemoveRange(stamp));
        Assert.Throws<ObjectDisposedException>(() => context.Entry(stamp));
        Assert.Throws<ObjectDisposedException>(() => entry.State);
        Assert.Throws<ObjectDisposedException>(() => entry.State = EntityState.Modified);
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await set.FindAsync(1));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await context.FindAsync<Stamp>(1));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => context.SaveChangesAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => context.Database.BeginTransactionAsync());
        Assert.Equal(0, source.Rented);
    }

    private static async Task<SavingContext> SavedInTransactionAsync(ScriptedSource source, ISimpleLogger? logger)
    {
        var builder = new DbContextOptionsBuilder<SavingContext>().UseProvider(new ScriptedProvider(source));
        if (logger is not null)
            builder.UseLogger(logger);
        var context = new SavingContext(builder.Options);
        await context.Database.BeginTransactionAsync();
        context.Stamp.Add(new Stamp { Id = 1 });
        await context.SaveChangesAsync();
        return context;
    }

    private sealed class RecordingLogger : ISimpleLogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public string CategoryName => "test";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null) => Entries.Add((level, message));

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent) { }
    }
}

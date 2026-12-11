using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Saving;

public sealed class CancellationTests
{
    private static StatementResult Stamped(long version = 1) =>
        new(
            1,
            [
                [version],
            ]
        );

    [Fact]
    public async Task Cancel_between_steps()
    {
        using var caller = new CancellationTokenSource();
        var source = new ScriptedSource(
            ScriptStep.CancelThen(caller, ScriptStep.Rows([.. Enumerable.Range(0, 1000).Select(_ => Stamped())])),
            ScriptStep.Ok()
        );
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        Stamp[] stamps = [.. Enumerable.Range(1, 1001).Select(i => new Stamp { Id = i })];
        context.Stamp.AddRange(stamps);

        Exception error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => context.SaveChangesAsync(caller.Token));

        Assert.IsNotType<DbUpdateException>(error);
        Assert.Equal(2, source.RoundTrips);
        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        Assert.All(stamps, stamp => Assert.Equal(EntityState.Added, context.Entry(stamp).State));
        Assert.All(stamps, stamp => Assert.Equal(0L, stamp.Version));
    }

    [Fact]
    public async Task Cancel_answered_by_the_server()
    {
        var answered = new OperationCanceledException("The server cancelled the statement.", Errors.Server("57014", 0));
        var source = new ScriptedSource(ScriptStep.Throw(answered), ScriptStep.Ok());
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var first = new Stamp { Id = 1 };
        context.Stamp.AddRange(first, new Stamp { Id = 2 });

        OperationCanceledException error = await Assert.ThrowsAsync<OperationCanceledException>(() => context.SaveChangesAsync());

        Assert.Same(answered, error);
        Assert.Equal(EntityState.Added, context.Entry(first).State);
        Assert.Equal(0L, first.Version);
    }

    [Fact]
    public async Task Lone_statement_answer_read_after_cancel()
    {
        using var caller = new CancellationTokenSource();
        var source = new ScriptedSource(
            ScriptStep.CancelThen(
                caller,
                ScriptStep.BareCancelBuffered(
                    ScriptStep.Rows(
                        new StatementResult(
                            1,
                            [
                                [41],
                            ]
                        )
                    )
                )
            )
        );
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var touchy = new Touchy { Body = "a" };
        context.Touchy.Add(touchy);

        Assert.Equal(1, await context.SaveChangesAsync(caller.Token));
        Assert.Equal(EntityState.Unchanged, context.Entry(touchy).State);
        Assert.Equal(41, touchy.Id);

        DatabaseServerException stopped = Errors.Server("57014", null);
        using var second = new CancellationTokenSource();
        source.Enqueue(ScriptStep.CancelThen(second, ScriptStep.BareCancelBuffered(ScriptStep.Fail(stopped))));
        var other = new Touchy { Body = "b" };
        context.Touchy.Add(other);
        OperationCanceledException answered = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            context.SaveChangesAsync(second.Token)
        );
        Assert.Same(stopped, answered.InnerException);
        Assert.Equal(EntityState.Added, context.Entry(other).State);

        using var third = new CancellationTokenSource();
        source.Enqueue(ScriptStep.CancelThen(third, ScriptStep.BareCancelBuffered(ScriptStep.Fail(Errors.Broken()))));
        OperationCanceledException broken = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            context.SaveChangesAsync(third.Token)
        );
        Assert.True(Assert.IsAssignableFrom<DatabaseException>(broken.InnerException).OutcomeUnknown);
        Assert.Equal(EntityState.Added, context.Entry(other).State);
    }

    [Fact]
    public async Task Batch_completed_despite_cancel()
    {
        using var caller = new CancellationTokenSource();
        var source = new ScriptedSource(ScriptStep.CancelThen(caller, ScriptStep.RowsThenBroken(Stamped(), Stamped())));
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var first = new Stamp { Id = 1 };
        context.Stamp.AddRange(first, new Stamp { Id = 2 });

        Exception error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => context.SaveChangesAsync(caller.Token));

        Assert.IsNotType<DbUpdateException>(error);
        Assert.DoesNotContain(source.Sent, sent => sent.Contains("COMMIT"));
        Assert.Equal(EntityState.Added, context.Entry(first).State);
    }

    [Fact]
    public async Task Commit_completed_despite_cancel_returns()
    {
        using var caller = new CancellationTokenSource();
        var source = new ScriptedSource(ScriptStep.Rows(Stamped(5), Stamped(6)), ScriptStep.CancelThen(caller, ScriptStep.Ok()));
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var first = new Stamp { Id = 1 };
        context.Stamp.AddRange(first, new Stamp { Id = 2 });

        Assert.Equal(2, await context.SaveChangesAsync(caller.Token));
        Assert.True(caller.IsCancellationRequested);
        Assert.Equal(EntityState.Unchanged, context.Entry(first).State);
        Assert.Equal(5L, first.Version);
    }
}

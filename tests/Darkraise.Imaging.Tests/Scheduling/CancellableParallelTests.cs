using Darkraise.Imaging.Scheduling;
using Xunit;

namespace Darkraise.Imaging.Tests.Scheduling;

#pragma warning disable xUnit1051 // the token under test is the loop's own, not the test run's

public sealed class CancellableParallelTests
{
    private static ParallelOptions Serial(CancellationToken ct) => new() { CancellationToken = ct, MaxDegreeOfParallelism = 1 };

    // Plain Parallel.For hands the caller the body's own exception instance (ReduceToSingleCancellationException),
    // which proves it left the body and was caught inside the BCL, where Just My Code reports it as user-unhandled.
    [Fact]
    public void BodyCancellation_IsCaughtInsideTheBody_NotHandedThroughByParallel()
    {
        using var cts = new CancellationTokenSource();
        OperationCanceledException? fromBody = null;

        var thrown = Assert.ThrowsAny<OperationCanceledException>(() =>
            CancellableParallel.For(
                0,
                4,
                Serial(cts.Token),
                i =>
                {
                    if (i != 0)
                        return;
                    cts.Cancel();
                    fromBody = new OperationCanceledException(cts.Token);
                    throw fromBody;
                }
            )
        );

        Assert.NotNull(fromBody);
        Assert.NotSame(fromBody, thrown);
        Assert.Equal(cts.Token, thrown.CancellationToken);
    }

    [Fact]
    public void ForeignCancellation_WhileTokenIsLive_StillFailsTheLoop()
    {
        using var cts = new CancellationTokenSource();
        using var foreign = new CancellationTokenSource();
        foreign.Cancel();

        var thrown = Assert.Throws<AggregateException>(() =>
            CancellableParallel.For(0, 4, Serial(cts.Token), _ => foreign.Token.ThrowIfCancellationRequested())
        );

        Assert.All(thrown.InnerExceptions, e => Assert.Equal(foreign.Token, ((OperationCanceledException)e).CancellationToken));
    }

    [Fact]
    public void BodyFailure_PropagatesAsAggregate()
    {
        using var cts = new CancellationTokenSource();

        var thrown = Assert.Throws<AggregateException>(() =>
            CancellableParallel.For(0, 4, Serial(cts.Token), _ => throw new InvalidOperationException("boom"))
        );

        Assert.IsType<InvalidOperationException>(thrown.InnerExceptions[0]);
    }

    [Fact]
    public void Uncancelled_RunsEveryIteration()
    {
        int sum = 0;

        CancellableParallel.For(0, 100, new ParallelOptions(), i => Interlocked.Add(ref sum, i));

        Assert.Equal(4950, sum);
    }
}

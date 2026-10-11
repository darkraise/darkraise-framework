namespace Darkraise.Imaging.Scheduling;

/// <summary>
/// <see cref="Parallel.For(int, int, ParallelOptions, Action{int})"/> for bodies that cancel by throwing on
/// <c>options.CancellationToken</c>. A cancellation surfaces as one <see cref="OperationCanceledException"/>
/// carrying that token; any other failure, including a foreign token's cancellation while this one is live,
/// still arrives as an <see cref="AggregateException"/>.
/// </summary>
internal static class CancellableParallel
{
    public static void For(int fromInclusive, int toExclusive, ParallelOptions options, Action<int> body)
    {
        var ct = options.CancellationToken;
        Parallel.For(
            fromInclusive,
            toExclusive,
            options,
            i =>
            {
                // Catching here keeps the exception from leaving user code: Parallel's replicas catch body
                // exceptions inside the BCL, which a Debug-referenced engine's Just My Code reports as
                // user-unhandled on every superseded render. Removing the catch changes no result, only
                // brings that debugger break back.
                try
                {
                    body(i);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            }
        );
        // Parallel.For throws its own cancellation only if its token callback ran before the loop finished.
        // A body can observe the cancel first and return early, so without this a loop that skipped work
        // could return as if it had completed.
        ct.ThrowIfCancellationRequested();
    }
}

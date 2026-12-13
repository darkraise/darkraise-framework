namespace Darkraise.Win32UI.Core;

using System.Runtime.CompilerServices;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;

/// <summary>
/// Bounded background processing for a UI consuming ordered pages of data. Internal until a host
/// needs it: nothing in the framework calls it yet.
/// </summary>
internal static class UiDataPipeline
{
    /// <summary>
    /// Reads a stream off the UI thread, transforms one batch at a time in parallel,
    /// and delivers the results in input order. The next batch waits until the UI has applied this one.
    /// </summary>
    /// <remarks>
    /// Only <paramref name="applyBatch"/> runs on the dispatcher. Keep it short and synchronous.
    /// Each page owns its result array and can be retained. A partial page is delivered at end of stream.
    /// Workers must be thread-safe. A degree of zero selects up to four workers with CPU headroom where possible.
    /// Cancel when the view closes or the dispatcher stops. Cancellation skips pending callbacks and
    /// lets an already running UI callback finish. Exceptions stop the operation and propagate to the caller.
    /// A dispatcher that stops without that cancellation never runs the queued callback, and the task never completes.
    /// </remarks>
    internal static Task ProcessBatchesAsync<TInput, TResult>(
        this IUIDispatcher dispatcher,
        IAsyncEnumerable<TInput> source,
        Func<TInput, CancellationToken, ValueTask<TResult>> transform,
        Action<ReadOnlyMemory<TResult>> applyBatch,
        int batchSize = 128,
        int maxDegreeOfParallelism = 0,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(transform);
        ArgumentNullException.ThrowIfNull(applyBatch);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);
        ArgumentOutOfRangeException.ThrowIfNegative(maxDegreeOfParallelism);
        int workers = maxDegreeOfParallelism == 0 ? Math.Clamp(Environment.ProcessorCount - 1, 1, 4) : maxDegreeOfParallelism;

        // Even getting the enumerator and reading synchronously completed items can be expensive.
        return Task.Run(
            async () =>
            {
                var options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = cancellationToken };
                var input = new TInput[batchSize];
                await using var reader = source.GetAsyncEnumerator(cancellationToken);
                while (true)
                {
                    int count = 0;
                    while (count < input.Length)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!await reader.MoveNextAsync().ConfigureAwait(false))
                            break;
                        input[count++] = reader.Current;
                    }
                    if (count == 0)
                        break;

                    var results = new TResult[count];
                    if (workers == 1 || count == 1)
                    {
                        for (int i = 0; i < count; i++)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            results[i] = await transform(input[i], cancellationToken).ConfigureAwait(false);
                        }
                    }
                    else
                    {
                        await Parallel
                            .ForAsync(
                                0,
                                count,
                                options,
                                async (i, token) =>
                                {
                                    results[i] = await transform(input[i], token).ConfigureAwait(false);
                                }
                            )
                            .ConfigureAwait(false);
                    }
                    if (RuntimeHelpers.IsReferenceOrContainsReferences<TInput>())
                        Array.Clear(input, 0, count);
                    cancellationToken.ThrowIfCancellationRequested();
                    var delivery = new Delivery(() => applyBatch(results));
                    await delivery.PostAsync(dispatcher, cancellationToken).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (count < input.Length)
                        break;
                }
            },
            cancellationToken
        );
    }

    // The queue can outlive a closed view. Whichever side claims the callback
    // first releases its captured results and is responsible for completion.
    private sealed class Delivery(Action apply)
    {
        private Action? _pending = apply;
        private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal async Task PostAsync(IUIDispatcher dispatcher, CancellationToken token)
        {
            using var registration = token.UnsafeRegister(
                static (state, ct) =>
                {
                    var delivery = (Delivery)state!;
                    if (Interlocked.Exchange(ref delivery._pending, null) is not null)
                        delivery._done.TrySetCanceled(ct);
                },
                this
            );
            if (!_done.Task.IsCompleted)
                dispatcher.BeginInvoke(Run);
            await _done.Task.ConfigureAwait(false);
        }

        private void Run()
        {
            var callback = Interlocked.Exchange(ref _pending, null);
            if (callback is null)
                return;
            try
            {
                Control.BatchHostLayouts(callback);
                _done.SetResult();
            }
            catch (Exception error)
            {
                _done.SetException(error);
            }
        }
    }
}

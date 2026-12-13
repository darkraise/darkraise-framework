# Large data sets in Win32UI

Keep the amount of work on the UI thread proportional to what the user can see. For a million rows, keep a bounded page cache or a summary on screen. Avoid building a million controls. A grid can draw a viewport cheaply while its source, sort order and your own row objects still consume memory.

## Process a stream

Pass the application's `IUIDispatcher` and a cancellation token tied to the view or query. This example computes a running total without keeping the stream. A real transform can perform asynchronous I/O with the supplied worker token or compute a result from an independent input record.

```csharp
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

static Task ShowTotalAsync(
    IUIDispatcher dispatcher,
    IAsyncEnumerable<(decimal Price, int Quantity)> orders,
    Label status,
    CancellationToken viewLifetime)
{
    decimal total = 0;
    return dispatcher.ProcessBatchesAsync(
        orders,
        static (row, token) => ValueTask.FromResult(row.Price * row.Quantity),
        page =>
        {
            foreach (var amount in page.Span)
                total += amount;
            status.Text = total.ToString("N2");
        },
        batchSize: 256,
        maxDegreeOfParallelism: 1,
        cancellationToken: viewLifetime);
}
```

Await the returned task. Cancel before replacing the query, disposing the view or stopping the dispatcher. A queued callback becomes a no-op after cancellation. A callback already running finishes before the task completes. Source, transform and UI exceptions propagate to the caller. Previously applied pages stay applied.

## Choose the limits

- Enumeration and transformation run on the thread pool. Pass a source safe to enumerate there. Keep control and binding access inside the synchronous UI callback. Avoid `async void` callbacks.
- The default batch holds 128 records. One invocation reads a page, transforms it in parallel, then queues one UI callback. It waits for that callback and its batched host layouts before reading again. Result order follows input order. Each result page has independent storage. Keeping every page grows memory with the data set.
- A partial page flushes when the stream ends. Use a batch size of one for sparse streams that must display each arrival immediately, or use a source that produces time-bounded pages. Source prefetching and buffers inside the transform are outside this limit.
- Use one worker for cheap operations or shared non-thread-safe resources. Independent, costly transforms can use more. The default of zero chooses one to four workers based on the logical processor count. Each invocation has its own limit. Multiple concurrent loads share CPU, memory bandwidth and garbage collection with rendering.
- Keep each UI callback short. For large grids, page or sort at the source and use the grid's external sort mode (`SortsItems = false`). Calling `SortBy` with local sorting enabled still sorts on the calling thread. A captured `DisplayOrder` keeps its original index order after a resort. Release old snapshots when you finish using them.

See the [memory and rendering measurements](reviews/2026-12-13-memory-and-background-work.md) for the tested workloads and their limits.

# Large data sets in Win32UI

Keep the amount of work on the UI thread proportional to what the user can see. For a million rows, keep a bounded page cache or a summary on screen. Avoid building a million controls. A grid can draw a viewport cheaply while its source, sort order and your own row objects still consume memory.

## Load off the UI thread

- Read and transform the data on the thread pool. Hand the UI one bounded page at a time through the application's `IUIDispatcher`, and wait until that page is applied before producing the next, so a fast source cannot queue pages faster than the UI drains them.
- Keep control and binding access inside the synchronous UI callback, and keep that callback short. Avoid `async void` callbacks.
- Tie the load to a cancellation token of the view or the query. Cancel before replacing the query, disposing the view or stopping the dispatcher. A callback queued on a dispatcher that has stopped never runs, so a load that waits for it without cancellation never completes.
- Use one worker for cheap operations or shared non-thread-safe resources. Independent, costly transforms can use more. Concurrent loads share CPU, memory bandwidth and garbage collection with rendering.
- Keeping every page grows memory with the data set. Keep a summary or a bounded cache.

The framework holds a helper for this pattern, `UiDataPipeline.ProcessBatchesAsync` in `Darkraise.Win32UI.Core`. It is internal until a host needs it; the measurements below were taken with it.

## Grids

For large grids, page or sort at the source and use the grid's external sort mode (`SortsItems = false`). Calling `SortBy` with local sorting enabled still sorts on the calling thread. A captured `DisplayOrder` keeps its original index order after a resort. Release old snapshots when you finish using them.

See the [memory and rendering measurements](reviews/2026-12-13-memory-and-background-work.md) for the tested workloads and their limits.

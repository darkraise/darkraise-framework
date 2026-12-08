# Framework audit: aggregated findings

**Date:** 2026-12-05. **Commit:** every claim was reviewed at `a9f07b16d` (`master`). Analysis A read `master` earlier the same day, starting from `ed143217f`; X and G read `a9f07b16d`.
**Question:** what to improve and polish across all modules (performance and memory included), what to adopt from Rust frameworks, and which modules to add or polish for six planned apps.

## How this was produced

Three analyses ran independently on the same request, none seeing another's findings:

- **A**: this Claude Code session, through six read-only Opus subagents, one per module group.
- **X**: Codex CLI, model `gpt-6-astra`, read-only sandbox.
- **G**: agy CLI, model `gemini-4-carbon-high`, plan mode with a read-only command allow-list.

Each finding below lists the analyses that reported it. Nothing was built or run, so every performance and memory figure is an estimate from reading code; no speed-up is measured. Paths are relative to `src/`, except P33's, which is relative to the repository root. Section 10 records the review: every D and P claim was re-checked against the code at the commit above, and the wording and line numbers below are the corrected ones.

## 1. Defects and hazards

### Jobs

- **D1** A corrupt `jobs.json` is read as an empty dictionary and the next write persists it, so the queue is lost. The `.corrupted` copy is overwritten each time. `Darkraise/Jobs/Storage/FileJobStorage.cs:333-355`. Sources: A, X, G.
- **D2** The abandoned-job sweep decides from `StartedAt` alone, with no lease or heartbeat. A job that runs longer than `AbandonedJobTimeout` is re-enqueued while still running and can execute twice. With the defaults (30-minute job timeout, 1-hour abandoned timeout) this needs a job that ignores cancellation or carries a `[JobTimeout]` above one hour, which a long backup would. `Darkraise/Jobs/Server/MaintenanceTask.cs:108-117`. Source: X.
- **D3** A stale worker can complete a job another worker has re-claimed: `UpdateJobAsync` compares only the state (`Darkraise/Jobs/Storage/FileJobStorage.cs:57-67`), and `MarkSucceeded` discards the update's boolean result before writing history and starting continuations (`Darkraise/Jobs/Server/JobExecutor.cs:192-215`). Source: X.
- **D4** Recurring jobs can fire twice when two servers share a store. The scheduler upserts unconditionally and nothing compares `NextExecutionAt`. `Darkraise/Jobs/Server/RecurringJobScheduler.cs:60-68,111-138`. Source: A.
- **D5** `FailContinuationsAsync` fails only direct continuations; deeper ones stay in `AwaitingParent` forever. `Darkraise/Jobs/Server/JobExecutor.cs:369-397`. Source: G.
- **D6** `JobServer.StopAsync` cancels running jobs at once and has no timeout, so a job that ignores cancellation blocks shutdown. `Darkraise/Jobs/Server/JobServer.cs:164-205`. Source: A.
- **D7** With the EF Core store every worker targets the same oldest `Enqueued` row; after five lost races a worker returns null and sleeps while jobs wait. `Darkraise.Jobs.EFCore/EfCoreJobStorage.cs:114-146`. Sources: A, G.

### Settings, dependency injection, shared utilities

- **D8** `settings.json` is written in place with `File.WriteAllText`. A crash mid-write leaves invalid JSON and the next load falls back to defaults. `Darkraise/Settings/SettingsStore.cs:240` (fallback at `:175-178`). `JsonConfigFileProvider` already writes a temporary file and renames. Sources: A, X, G.
- **D9** The constructor cache is static across containers, but selection depends on the calling container's registrations, so one container can reuse another's choice. `Darkraise/DependencyInjection/ServiceContainer.cs:25,449-478`. Sources: A, X, G.
- **D10** `ServiceScope.GetOrCreate` holds one scope-wide lock while it runs the factory. The lock is re-entrant and already-created services return before it is taken, so the deadlock needs a constructor that blocks on another thread which resolves a not-yet-created scoped service of the same scope. `Darkraise/DependencyInjection/ServiceContainer.cs:613-635`. Source: G.
- **D11** `DebounceDispatcher`: a call that arrives while the first action is running replaces the stored delegate and receives the first call's task; the replaced action never runs. Only the first caller's token is honoured. `Darkraise/DebounceDispatcher.cs:28-69`. Sources: G (A noted the token part).
- **D12** `PauseTokenSource.Resume` never completes the pause acknowledgement task, so `await PauseAsync()` can hang when `Resume` runs before a worker acknowledges. `Darkraise/PauseTokenSource.cs:30-66`. A paused worker is not woken by cancellation because `WaitForResumeAsync` takes no token (`Darkraise/InterruptionToken.cs:24-53`). Source: G.
- **D13** `PathHelper.CopyFileSafe` throws when the destination has no directory part, and silently skips the copy when the destination is a root path. `Darkraise/Helpers/PathHelper.cs:39-44`. Source: G; the root-path case was found in review.

### Text and documents

- **D14** `TextEncryptor.Decrypt` falls through to the old unauthenticated AES-CBC format whenever authenticated decryption fails. A wrong key or tampered value reaches the unauthenticated path. `Darkraise/Text/TextEncryptor.cs:67-76`. Sources: A, G. G rates this the most severe finding (padding oracle); exploitability depends on whether an attacker can submit ciphertexts and observe failures.
- **D15** HTML text is serialised without escaping. The parser decodes entities by default, `HtmlTextNode.InnerHtml` and `OuterHtml` return that decoded text raw, and `InnerText` decodes a second time (`Darkraise/Text/Html/Core/HtmlTextNode.cs:29-35`). `HtmlDocument.ToHtml` and `Save` go through `OuterHtml` (`Darkraise/Text/Html/Core/HtmlDocument.cs:371-410`), so whole documents are written unescaped; only `HtmlWriter` encodes text. Source: A; the document-level reach was found in review.
- **D16** XPath results are not returned in document order: de-duplication keeps discovery order, so reverse axes stay reversed, and union appends the right side after the left. `Darkraise/Text/Html/XPath/Expressions/LocationPath.cs:220-240`, `UnionExpression.cs:64-83`. The attribute axis yields no nodes; a single-step `@name` (as in a predicate) returns the value as a string, so `[@class]` works but `//a/@href` returns nothing (`LocationPath.cs:54-58,166-169`). Source: A.
- **D17** `EpubReader.Read` opens packages with unlimited size options, then materialises every resource. `Darkraise/Documents/Epub/EpubReader.cs:7-12`, `EpubPackage.cs:162-200`. Sources: A, X, G.
- **D18** `EpubWriter` writes the `mimetype` entry with default compression; the format requires it stored. `Darkraise/Documents/Epub/EpubWriter.cs:421`. Source: A.
- **D19** `EpubArchive` opens the file with the default share mode, so a second reader fails. `Darkraise/Documents/Epub/EpubArchive.cs:22`. Source: G.

### Net, mailing, API

- **D20** When a retry policy is configured, POST and PATCH are replayed on 5xx, 408, 429 and transport errors. Retries are opt-in (`Options.Retry`, `Darkraise/Net/Http/RestClient.cs:44`). `Darkraise/Net/Http/Retry/RetryPolicy.cs:50,66-73`. Sources: A, X.
- **D21** Transport failures are reported as HTTP 500, and there is no response size cap. `Darkraise/Net/Http/RestClient.cs:119-127`. Sources: A, G.
- **D22** The HTTP handler sets no connection lifetime, so a long-lived client misses DNS changes. `Darkraise/Net/Http/RestClient.cs:47-63`. Source: A.
- **D23** `PingWatcher.Dispose` cancels, disposes and nulls the token source without waiting for the watch task, whose loop still reads it (`Darkraise/Net/Watching/PingWatcher.cs:169-176`, reads at `:71,80,104`); `HttpProxyProviderBase.FetchStringAsync` does not dispose the response and its bare `catch` returns null on cancellation too (`Darkraise/Net/ProxyProviders/HttpProxyProviderBase.cs:36-48`). Source: A.
- **D24** SMTP: the plaintext `StreamReader` created before `STARTTLS` is discarded after the upgrade, so bytes it buffered past the 220 reply are dropped silently instead of being rejected. It cannot consume handshake bytes, because the server sends none before the client's first message; G's stronger wording was not upheld. `Host` goes into `Message-ID` without CR/LF validation, though the same value must first resolve as the connection host. `Darkraise/Mailing/DefaultSmtpClient.cs:60-61,90-128,435`. Source: G; low severity after review.
- **D25** `RateLimiter` accepts negative counts and unchecked addition. `Darkraise/RateLimitation/RateLimiter.cs:26`. Source: X.
- **D26** The Telegram poller advances its offset past updates whose handler failed, so they are never redelivered; a comment says this is deliberate. `Darkraise/Telegram/Polling/UpdatePoller.cs:26-44`. Source: X.
- **D27** Swagger UI is mapped in every environment by default. `Darkraise.Api/DarkraiseApiOptions.cs:23`, `DarkraiseApiBuilder.cs:269-275`. Source: A.
- **D28** EF Core bridge: the rollback after a failed save uses the caller's token (`Darkraise.DataProvider.EFCore/Repository/DataContext.cs:131-135`); the model cache key is the context type plus a design-time flag, so two registrations of one type with different `ConfigureModel` share a model (`ModelCacheKeyFactory.cs:11-15`). Source: A.

### Games

- **D29** `KtexDecoder` accepts 16384×16384 before checking the data length, so a header-only file allocates about 1 GiB in `DecodeBc1` and another 1 GiB in the flip. `Darkraise/Games/DontStarve/Formats/Ktex.cs:60-74`, `BlockCompression.cs:13`. Source: G.
- **D30** Space Rangers zlib expands into an unbounded `MemoryStream` and ignores the size field in the header. `Darkraise/Games/SpaceRanger/Cryptography/Zlib.cs:16-28`. Source: X.
- **D31** The mod comparator treats a changed `.pkg` as unchanged when its length matches. `Darkraise/Games/SpaceRanger/Services/ModComparator.cs:175`. Source: A.

### Win32UI

- **D32** A sorted `DataGrid` never observes collection changes and indexes `_sortedIndices` without a length check, so appending to a sorted source can throw during paint. `Darkraise.Win32UI/Controls/DataGrid.cs:967,719-725`. Source: A.
- **D33** `DataGrid` cell controls are not pruned when rows scroll out of view. `Darkraise.Win32UI/Controls/DataGrid.CellHost.cs:12,38-63`. Source: G.
- **D34** Bindings: the `applyToSource` argument is ignored and writes go through `PropertyInfo.SetValue`; a null or empty `PropertyName` is ignored (`Darkraise.Win32UI/Binding/Binding.cs:41,51,84`). G's claim that the NativeAOT trimmer can remove the setter is unverified; only a NativeAOT publish and run would settle it. Bound controls are rooted in a static dictionary until disposed (`BindingExtensions.cs:9`). Sources: A, G.
- **D35** Text formats hard-code the `en-us` locale. `Darkraise.Win32UI/Graphics/Direct2D/Direct2DDrawingContext.cs:748`, `DWriteTextMeasurer.cs:207`; `DirectWriteShaper.cs:37` does the same. Source: A.
- **D36** Each automation overlay registers a window class and never unregisters it; `OsdRect` names its class from the tick count. `Darkraise.Win32UI/Automation/Os/Osd.cs:43,71,165`, `OsdRect.cs:172-181`; `PopupMenu.cs:92-95` has the same pattern. Source: A.
- **D37** Moving a hovered toast to another position detaches it without resuming its dwell timer. `Darkraise.Win32UI/Controls/Toast.cs:104-109`. Source: G.

### Imaging

- **D38** Eleven PSD blend modes (Dissolve, LinearBurn, DarkerColor, LighterColor, VividLight, LinearLight, PinLight, HardMix, Exclusion, Subtract, Divide) are imported but composited as Normal. `Darkraise/Imaging/Formats/Psd/PsdBlendKeyTable.cs:15-36`, `Darkraise/Imaging/Compositing/BlendMath.cs:65`. Source: A.
- **D39** The resampler computes its intermediate buffer length in `int` (`destW * srcH * 4`). It overflows once destW·srcH reaches 2^29 (about 23,171 squared), which the document limits allow, for example a 6,103×32,768 source resized to 32,768×6,103. `Darkraise/Imaging/Transforms/Resampler.cs:212`. Source: A; the threshold was corrected in review.
- **D40** The scratch file reuses free slots only at the exact byte size and never merges or shrinks them. Every spill is a whole tile buffer, so sizes are a few fixed values, not arbitrary lengths; the waste appears when the mix of tile formats changes, and the file only grows. `Darkraise/Imaging/Memory/ScratchFile.cs:14,103-130`. Source: G; narrowed in review (G described variable-size spills).

### Documentation and project structure

- **D41** Withdrawn. A reported that `GifCodec` only encodes, which was true at `ed143217f` when A read it. `master` has since gained GIF decoding: at `a9f07b16d` the codec decodes and encodes and is in the default registry, as `CLAUDE.md` says (`Darkraise/Imaging/Codecs/Gif/GifCodec.cs:28-32,79-174`).
- **D42** `Darkraise.WpfEx.MaterialDesign` is in neither the solution nor any project reference. Source: A.

## 2. Performance and memory

### Win32UI

- **P1** Every invalidation marks the whole client area (`Darkraise.Win32UI/Controls/Window.cs:1081-1086`; controls without their own window reach it through `Control.cs:1934-1949`) and the renderer walks the whole tree, culling only `GraphNodeHost` (`Darkraise.Win32UI/Graphics/VisualTreeRenderer.cs:45-63`). Sources: A (G suspected the culling half).
- **P2** Text is drawn with `DrawText`, which shapes it again on every call. `Darkraise.Win32UI/Graphics/Direct2D/Direct2DDrawingContext.cs:804-806`. Source: A.
- **P3** `Control.Measure` has no cache (`Darkraise.Win32UI/Controls/Control.cs:1646`), `StackLayout.Arrange` measures each child again (`Darkraise.Win32UI/Layout/StackLayout.cs:115`), and `DWriteTextMeasurer.MeasureText` creates a text layout per call (`Darkraise.Win32UI/Graphics/Direct2D/DWriteTextMeasurer.cs:48-89`). Sources: A, G. Review settled the growth rate: a leaf under nested stack layouts is measured once per ancestor level per pass (linear in depth); under nested grids whose column and row are both `Auto` (or both unbounded `Star`) the count doubles per level, because `GridLayout.Measure` and `Arrange` each size columns and rows separately (`Darkraise.Win32UI/Layout/GridLayout.cs:36-37,66-67,162,185`).
- **P4** `ContainerControl` lays out on every insert and remove (`Darkraise.Win32UI/Controls/ContainerControl.cs:54-110`), and `CollectionBinding` changes one child at a time (`Darkraise.Win32UI/Binding/CollectionBinding.cs:72-95`), so populating a container is quadratic. Sources: A, G.
- **P5** Every inline icon draw through `IconPainter` parses its SVG path and creates a new path geometry; the `Icon` control caches its geometry per kind and scale. `Darkraise.Win32UI/Controls/IconPainter.cs:55-111`, `Icon.cs:107-113`. Source: G; narrowed in review.
- **P6** A blurred shadow is drawn as up to 64 rounded-rectangle fills per frame (8 to 64 layers, faint slices skipped), with no cache. `Darkraise.Win32UI/Graphics/Direct2D/Direct2DDrawingContext.cs:2016-2061`. Source: A.
- **P7** `DataGrid` sorting calls the value getter inside the comparison. `Darkraise.Win32UI/Controls/DataGrid.cs:983-1024`. Sources: A, X, G.
- **P8** `CodeDocument.ReplaceRange` joins the whole document into one string on every edit. `Darkraise.Win32UI/Controls/CodeDocument.cs:146`. Sources: A, X, G.
- **P9** `TreeView` rebuilds its flattened row list on every expand or collapse. `Darkraise.Win32UI/Controls/TreeView.cs:1094-1138`. Source: A.
- **P10** Animations tick from an 8 ms timer against a present that waits for vsync (`Darkraise.Win32UI/Graphics/FrameScheduler.cs:117-131`, `Direct2D/D2DRenderTargetManager.cs:87`). The mechanism is confirmed; whether it costs frames is unmeasured. Source: A.
- **P11** Setting an image path decodes on the UI thread through GDI+: the whole source is loaded, then resampled to at most 4096 px on the long side, not to the control's size. A managed BGRA copy is kept beside the GPU bitmap. `Darkraise.Win32UI/Graphics/ImageDecoder.cs:41-62,145-210`, `Darkraise.Win32UI/Controls/Image.cs:74`. Source: A; corrected in review (not full size).
- **P12** `DataGrid` recomputes column widths on every mouse move and paint, allocating arrays and measuring every header with no cache. `Darkraise.Win32UI/Controls/DataGrid.cs:344,1207,1246,1320` (method at `:1083-1162`). Source: A.
- **P13** The 256-entry text-measure cache evicts by dictionary enumeration order. `Darkraise.Win32UI/Graphics/Direct2D/Direct2DDrawingContext.cs:899-915`. Source: A.
- **P14** `DruiGenerator` combines each parsed markup file with the whole compilation, so every file's code generation reruns on any edit in the project; the parse itself is cached. `Darkraise.Win32UI.Generators/DruiGenerator.cs:162-197`. Source: G; narrowed in review.

### Imaging

- **P15** Freed and spilled tile arrays go into an unbounded per-format queue and are subtracted from resident accounting; `Dispose` releases nothing. `Darkraise/Imaging/Tiles/TileBufferPool.cs:85,178,213,222`. Sources: A, X.
- **P16** Export reads the full canvas and copies it again (`Darkraise/Imaging/Formats/Export/ExportService.cs:425-433`), and encodes into a `MemoryStream` that is copied once more (`:244-246`). Depth conversion, forced opacity and sRGB conversion can each add another whole-image copy. Sources: A, X.
- **P17** Resize allocates a whole-image float buffer and writes tiles on one thread. `Darkraise/Imaging/Transforms/Resampler.cs:212,306`. Source: A.
- **P18** The WIC codecs read each file into a managed array, copy it into a native stream, and ignore the requested target size. `Darkraise.Win32UI/Imaging/Codecs/WicCodec.cs:56,68,150`, `Darkraise.Win32UI/Imaging/Wic/WicDecoder.cs:299`. Source: A.
- **P19** PNG decode reads all image data twice (`Darkraise/Imaging/Codecs/Png/PngCodec.cs:206,223`) and its filters are scalar loops (`PngFilters.cs:23-40,83`). Source: A.
- **P20** Only the Normal blend mode has a vector path; other modes, groups and adjustments blend per pixel (`Darkraise/Imaging/Compositing/LayerCompositor.cs:907-1035`). The compositor also rebuilds its item list for every tile (`:224-260`). Sources: A, G.
- **P21** Composite-cache eviction credits every tile at 16-bit size, so on an 8-bit document it reports twice the bytes it frees. `Darkraise/Imaging/Compositing/Compositor.cs:171`. Source: A.
- **P22** PSD import reads the whole file into one array. `Darkraise/Imaging/Formats/DocumentManager.Open.cs:232,317`. Source: A.
- **P23** `PixelBuffer.Allocate` rents a pooled, power-of-two array and clears the requested length of every plane even when the decoder overwrites it. `Darkraise/Imaging/Pixels/PixelBuffer.cs:90-92`. Sources: A, G.
- **P24** The worker pool's queues are unbounded and always serve the higher priority first (`Darkraise/Imaging/Scheduling/WorkerPool.cs:9,52`). The mechanism is confirmed; whether queues grow or starve in practice is unmeasured. Source: X.
- **P25** Undo keeps whole tiles uncompressed, and the scratch file runs spill, read-back and free under one lock. `Darkraise/Imaging/Memory/ScratchFile.cs:48,74`. Source: A.

### Data

- **P26** EF Core bridge: a save opens a transaction before checking for changes (`Darkraise.DataProvider.EFCore/Repository/DataContext.cs:58-59,113-114`), scans every tracked entry even with no interceptor (`ChangeSetTracker.cs:23-26`), dispatches interceptors with `DynamicInvoke` (`DataEvent.Trigger.cs:70-103`), and the raw SQL helper reflects per row (`DbExecutor.cs:173-205`). Source: A.
- **P27** Constructor and anonymous-type projections pass every argument per row as `object`, boxing each value-typed one. `Darkraise/Data/Query/ProjectionShaper.cs:76-105`. Sources: A, X, G.
- **P28** Each query execution, cache hit included, walks the expression tree twice (hash, then match) and allocates a slot array and a null-pattern array. `Darkraise/Data/Query/QueryCache.cs:100-114`, `ShapeKey.cs:152-158,175-189`. Sources: A, G.
- **P29** Tracking snapshots are `ScalarValue[]`, and a `ScalarValue` (16-byte payload, a reference, a kind and a flag) pads to 32 bytes, so tracking keeps about 32 bytes per column per entity. `Darkraise/Data/Metadata/ScalarValue.cs:17-29`. Source: A.
- **P30** A tracked query reads the key several times and takes the snapshot in a second pass. `Darkraise/Data/Query/EntityShaper.cs:113-129`, `Darkraise/Data/ChangeTracking/StateManager.cs:121-413`. Sources: A, G.
- **P31** The pool has no maximum connection lifetime, warm-up or keepalive. `Darkraise/Data/Drivers/Pooling/ConnectionPool.cs:403`. Source: A.
- **P32** `bytea` columns are returned only as a full `byte[]` copy. `Darkraise/Data/Drivers/Postgres/Types/ByteaCodec.cs:12`. Source: X.
- **P33** `tests/Darkraise.Benchmarks/results.jsonl` holds no Darkraise data timings; only the EF Core reference times are recorded. Source: A.

### Core infrastructure

- **P34** `FileJobStorage` reads one file holding every job on each operation, including each idle worker poll, and rewrites the whole file on every change. `Darkraise/Jobs/Storage/FileJobStorage.cs:96-112,333-364`. Sources: A, X, G.
- **P35** Logging: `ISimpleLogger` takes a plain string, so a disabled level still pays for formatting (`Darkraise/Logging/ISimpleLogger.cs:46-62`); the dispatcher builds two debug strings and a stopwatch per call (`Darkraise/Business/Cqrs/Dispatcher.cs:39-55`); sinks write synchronously under a lock (`Darkraise/Logging/SimpleFileSink.cs:79-107`); each event allocates two lists (`Darkraise/Logging/SimpleLogger.cs:160-161`). Sources: A, X, G.
- **P36** Dependency injection calls `GetParameters` and `ConstructorInfo.Invoke` on every transient resolve; only the constructor choice is cached (`Darkraise/DependencyInjection/ServiceContainer.cs:401-441`). `DisposableTracker.Track` scans linearly (`DisposableTracker.cs:12-28`). Sources: A, X, G.
- **P37** `ConfigureAwait(false)` is absent in Jobs (142 awaits), Mailing (32) and Telegram (33), and present on 15 of 64 awaits in Net. Win32UI installs a UI synchronization context (`Darkraise.Win32UI/Core/MessageLoop.cs:79`), so calls from the UI thread resume through the message loop. Source: A (counted with `rg`).
- **P38** SMTP opens a new connection, TLS session and login per message. `Darkraise/Mailing/DefaultSmtpClient.cs:31-60`. Sources: A, X.
- **P39** The crawler's per-host map never evicts (`Darkraise/Crawling/CrawlClient.cs:302`) and the body is copied three times (`:366-386`). Sources: A, G.
- **P40** `InterruptionToken.WaitForCancelOrPause` runs `Task.Run(...).GetAwaiter().GetResult()` on every call, and `Wait` does on every step of a wait longer than one second, paused or not; the async methods do not. `Darkraise/InterruptionToken.cs:30-54`. Source: A; narrowed in review.

### Text, Net and IO

- **P41** The HTML tokenizer allocates one token per text character. `Darkraise/Text/Html/Parsing/HtmlTokenizer.cs:321-325`. Sources: A, G.
- **P42** XPath `//name` visits every node and builds a list per context node; `SelectSingleNode` evaluates the full set. `Darkraise/Text/Html/XPath/Expressions/LocationPath.cs:82-118`. Source: A.
- **P43** A typed REST call holds the body as bytes, as a string, and as the parsed object. `Darkraise/Net/Http/RestClient.cs:148,404-408`. Sources: A, X, G.
- **P44** A streamed download creates a linked cancellation source per read whenever a read timeout is set, which is the default. `Darkraise/Net/Http/Internal/DeadlineReadStream.cs:60-73`. Source: A.
- **P45** `StructuredTextReader` nests one iterator per block and links blocks to parents quadratically. `Darkraise/Text/Structured/StructuredTextReader.cs:94-187`. Source: A.
- **P46** CRC-32 runs one byte at a time on the PNG and `.dfp` path (`Darkraise/IO/Crc32.cs:17-22`), and Space Rangers has a second implementation (`Darkraise/Games/SpaceRanger/Cryptography/CRC32.cs`). Source: A.

### Git, Games and Automation

- **P47** The history walk builds an object per reachable commit, keyed by 40-character strings, before returning the first row. `Darkraise/Git/Log/HistoryWalker.cs:9-22,54-68,120,158-168`. Source: A.
- **P48** Each history load opens a new object database, so every pack index is read whole and re-verified. `Darkraise/Git/Log/GitHistory.cs:237`, `Darkraise/Git/Objects/PackIndex.cs:65-131`. Sources: A, X.
- **P49** The repository watcher counts writes under build output folders as working-tree changes (`Darkraise/Git/Watching/RepositoryChangeClassifier.cs:157-170`) and calls `Directory.Exists` inside the watcher callback (`RepositoryWatcher.cs:158-161`). Sources: A, G.
- **P50** `GitRunner.RunAsync` buffers git's output whole (`Darkraise/Git/Execution/GitRunner.cs:28-37`) and callers decode and split it as strings, although `RunStreamingAsync` exists; opening a conflict starts five processes in sequence (`Darkraise/Git/Conflicts/GitConflicts.cs:80-96,223-238`). Source: A.
- **P51** Loading a Space Rangers DAT file copies the data six or more times across the loader, the cryptor and zlib. `Darkraise/Games/SpaceRanger/Loaders/DatFileLoader.cs:19,30-40`. Source: A.
- **P52** Screen capture allocates a device context, bitmap and pixel array per call (`Darkraise.Win32UI/Automation/Screen/ScreenCapture.cs:274-341`), and pixel search is scalar (`ImageFinder.cs:456-553`). Source: A.

## 3. Polish and API gaps

- **Business:** the dispatcher has no pipeline for validation, transactions, permissions or metrics. Sources: A, G.
- **Mvvm:** `AsyncRelayCommand` exists only in WpfEx; core `Darkraise.Mvvm` has none. `DarkraiseScreen.IsBusy` is a flag, not a counter. Sources: G, A.
- **Mailing:** no attachments, templates, connection reuse or DKIM. Sources: A, G.
- **Data drivers:** the reader exposes column names but not type, source table or nullability; arrays, ranges, full-precision numerics and composite types cannot be read; no `COPY`, no `LISTEN/NOTIFY`, no client certificates. Sources: A, X, G.
- **Data pool and bridge:** no context pooling in the EF Core bridge; no integration of `Darkraise.Api` with the new data module. Source: A.
- **DataGrid:** no column resize, reorder, pinning or horizontal scrolling; no copy as CSV. Sources: A, G.
- **Win32UI shell:** `FileBrowserView` and its logic are internal to the dialogs. Source: G.
- **Benchmarks:** portable performance ratios are informational, not gated; no memory or interaction-latency criteria exist. Source: X.
- **Publishing:** no sample sets `OptimizationPreference`, `IlcInstructionSet` or `InvariantGlobalization`. Source: A.
- **Duplicates:** two CRC-32 implementations; `IPkgByteSource` beside core `IByteSource`; `.qmm` parsed in two places; WpfEx copies of `RelayCommand`, icon data and `ColorHelper`. Sources: A, G.

## 4. Lessons from Rust frameworks

X states it checked its claims against the crates' documentation; A and G wrote from memory.

- **tower** (A, X, G): one "service plus layers" contract with request-aware retry policies and retry budgets. Apply to the REST client's retry policy (D20) and to a dispatcher pipeline.
- **sqlx** (A, X, G): typed row decoding with no boxing, generated at compile time. Apply to projection shapers (P27) and the tracked-entity path (P30).
- **ropey and Zed's sum tree** (X, G): a chunked rope with line metrics. Apply to `CodeDocument` (P8).
- **taffy** (G) and **GPUI** (A): per-node measure cache with dirty propagation, a retained scene, cached shaped text, vsync-paced presentation. Apply to P1, P2, P3 and P10.
- **tracing** (A, G) and **tokio bounded channels** (X): check the level before formatting; write through a bounded queue with a stated overflow rule. Apply to P35 and P24.
- **gitoxide** (A, G): memory-mapped packs, object ids as inline 20-byte values, graph walks by integer position. Apply to P47 and P48.
- **memchr, html5ever, lol_html** (A, G): scan runs with vector search and emit spans. Apply to P41.
- **walkdir and ignore** (X, G): a bounded directory iterator that reports per-entry errors and prunes ignored subtrees before any system call. Apply to P49 and to the new storage module.
- **OpenDAL, fastcdc, rustic** (A, G): one storage operator over many backends, content-defined chunking, an encrypted content-addressed repository. Apply to the storage and sync modules.
- **bytes** (X): shared slices with explicit ownership. Apply to Space Rangers HAI frames and to borrowed database field views.
- **Bevy's asset server** (A) and **wgpu** (X): loaders registered per format with handles; graphics contracts separated from backend resources. Apply to the asset browser.
- **Pingora and arc-swap** (G): immutable routing snapshots swapped atomically. Apply to the proxy manager's configuration reload.

## 5. Modules for the six apps

Capability statements here come from the audits and were not all re-checked.

- **File explorer.** Reusable: tree, breadcrumb, grid, tabs, command palette, incoming file drops, git status. Add: storage module; a virtualised tile and thumbnail view; Windows shell integration (icons, thumbnails, context menus, `IFileOperation`, recycle bin, drag out of the app); thumbnail cache; fast indexed search. Polish: P1 to P5, D32, D33, DataGrid columns.
- **Database client.** Reusable: PostgreSQL driver, code editor with SQL highlighting and pluggable completion, charts, node graph for diagrams. Add: MySQL, SQL Server and SQLite drivers (planned, data programme); untyped results with column metadata; schema introspection (a stated non-goal of the current data spec); SQL statement splitter and schema-aware completion; export and import; SSH tunnel. Polish: P8, P7, P32, DataGrid columns.
- **Game-asset browser.** Reusable: image engine, BC1/BC3 decoder and atlas code under `Games`, Space Rangers and Klei formats, image viewer. Add: an importer contract; DDS, KTX2, BC4 to BC7; mesh formats (glTF, OBJ, FBX); a Direct3D viewport; audio preview; archive mounting. Polish: D29, P15, generalise the block-compression code.
- **Nginx Proxy Manager fork.** Reusable: jobs, REST client, API host, mail and Telegram alerts. Add: ACME client and certificate store; nginx configuration model with validation, atomic deploy and rollback; DNS provider clients; identity; audit. A web UI layer does not exist. Polish: D27, D1 to D6.
- **CRM and ERP.** Reusable: CQRS, business actions, jobs, mailing, audit interceptor base, forms, charts. Add: relationships, migrations, query filters and concurrency tokens (planned, data programme); identity, permissions and tenancy; outbox and workflow; localisation; reporting; money and ledger types. Polish: dispatcher pipeline, mail attachments.
- **Sync and backup tool.** Reusable: jobs, REST streaming download, settings, alerts. Add: storage module with SFTP, S3-compatible, WebDAV and Google Drive backends; OAuth2 with token storage; chunking, hashing and streaming encryption; snapshots with retention and verified restore; resumable uploads; bandwidth limits. Polish: D2, D3, D8, D12, streaming request bodies.

**Shared new modules** (all three analyses name the first three):

1. Storage: a virtual file system, enumeration, copy engine, hashing, watching, remote backends. Used by the explorer, sync tool and asset browser.
2. Data administration: schema introspection, untyped streaming results, export and import. Used by the database client and CRM/ERP.
3. Identity and secrets: users, roles, tenancy, OAuth2/OIDC, protected credential storage. Used by CRM/ERP, the proxy manager, the sync tool and the database client.
4. Win32UI views: virtualised tile view, docking, DataGrid columns, UI Automation providers. Used by the three desktop apps.
5. SSH: tunnels and SFTP. Used by the database client and sync tool. Large under the zero-dependency rule.
6. 3D assets and viewport. Used by the asset browser only.

## 6. Recommended order of work

1. Fix the defects in section 1, starting with data loss (D1 to D5, D8), then D9, D14, D15, D17, D29.
2. Add benchmarks before performance work: frame time, large-directory listing, large-file editing, 100,000-row sort, retained memory after closing a document (X's point; every cost here is unmeasured).
3. Win32UI frame and layout pipeline: P1 to P5, P8.
4. Storage module, with the explorer or the sync tool as the first consumer.
5. Data programme as planned, plus the data administration items.
6. Identity, then the proxy manager and CRM/ERP modules. 3D assets and SSH are the largest isolated items.

The analyses differ on steps 3 to 5: X puts benchmarks and memory first, G finishes the data and media programmes before app modules and builds the sync tool first, A starts with Win32UI and the explorer.

## 7. Disagreements between the analyses

- **Layout growth (P3).** G called re-measurement exponential in tree depth; A read it as linear. Review found both right for different layouts: linear under nested stack layouts, doubling per level under nested grids with `Auto` on both axes. See P3.
- **TGA and QOI.** G lists them as existing codecs. `Darkraise/Imaging/Codecs` has only Bmp, Dct, Gif, Jpeg, Png, Tiff and WebP folders.
- **Severity of D14.** G ranks it first; A ranked it lower. The fix is the same.
- **Proxy data plane.** A and X keep nginx as the traffic engine; G lists an in-process proxy as an option.

## 8. Decisions for the owner

- Proxy manager: control plane over nginx, or an in-process proxy.
- CRM/ERP and proxy manager user interface: desktop on Win32UI, or web (no web UI layer exists).
- Sync tool: share storage backends with darkcloud or keep them separate.
- First app to build, which fixes the order of steps 3 to 5.

**Owner's rulings, 2026-12-05:**

- Proxy manager: control plane over nginx.
- CRM/ERP and proxy manager user interface: web for both.
- Sync tool: storage backends are shared, written in the framework; darkcloud can adopt them later.
- First app: the sync and backup tool. Clarified 2026-12-06: no app is built now. The work is on the framework: performance, bug fixes, code optimization and design adoption from Rust first, then new modules that the apps will need later. This pick only orders the new-module work.

## 9. Coverage and limits

- A read every module group but sampled inside the large ones (Win32UI controls, imaging kernels, Games).
- X reports it did not reach most imaging codecs, most Win32UI controls and layout, XPath, INI, the generators or the testing platform.
- G reports it did not reach the imaging codec kernels, `IO` compression and containers, the node-graph layout internals or most editor tools.
- No analysis ran code. Absence of a finding in an unread area says nothing about that area.

Source reports for X and G were written to the session scratchpad (`codex-astra-report.md`, `agy-carbon-report.md`); A's subagent reports exist only in the session transcript.

## 10. Review record

Four independent read-only reviewers (Opus) each opened the cited code for one block of claims at `a9f07b16d` and judged the mechanism by reading; nothing was run. The corrections are folded into the text above.

| Block | Confirmed | Partly right, reworded | Wrong |
|---|---|---|---|
| D1 to D16 | 14 | 2 (D10, D16) | 0 |
| D17 to D42 | 21 | 4 (D24, D34, D39, D40) | 1 (D41, withdrawn) |
| P1 to P25 | 20 | 5 (P5, P6, P11, P14, P23) | 0 |
| P26 to P52 | 22 | 5 (P27, P34, P36, P40, P50) | 0 |

- **Withdrawn:** D41. `master` moved 57 commits during the session (the GIF codec merge), which made A's finding obsolete.
- **Weakened:** D24 (no handshake bytes can be consumed), D34 (trimming claim unverified), D40 (fixed slot sizes, not variable), P5 (the `Icon` control caches), P11 (capped at 4096 px), P14 (parse is cached), P40 (not every method).
- **Strengthened:** D15 (whole-document serialisation is affected), D13 (root-path case), D39 (overflow starts far below 32768 squared), P3 (grid doubling confirmed).
- **Line or path corrections only:** D3, D4, D6, D23, D26, D30, P12, P16, P28, P39, P44, P46, P47.
- **Not covered by this review:** sections 3 to 5 (API gaps, Rust lessons, capability statements). They are as reported by the analyses, except the TGA and QOI correction in section 7.
- **Limits:** a confirmed claim means the described code behaviour exists. No cost was measured, and D34's trimming question and D14's exploitability need a run or a threat model to settle.

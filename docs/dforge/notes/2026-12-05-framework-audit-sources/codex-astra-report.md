## Summary

Darkraise has substantial reusable infrastructure, especially imaging, Windows UI, Git, and PostgreSQL access.  
The highest priorities are persistence safety, job ownership, and bounded memory—not additional codecs or controls.  
Confirmed hazards include destructive recovery from corrupt job storage, non-atomic settings writes, and unsafe replay of HTTP mutations when retries are enabled.  
The imaging tile pool retains buffers after subtracting them from resident-memory accounting.  
Large-document editing, image export, and file-backed job processing contain avoidable work proportional to entire documents or stores.  
The six apps chiefly need storage operations, database administration, asset indexing/3D, proxy orchestration, and enterprise application services.  
The existing media and data programmes already plan several missing capabilities; they should not be duplicated.  
This was a sampled, read-only analysis: no files changed, builds, tests, or `dotnet` commands ran. **CONFIRMED** means established from inspected code; performance improvements remain unmeasured.

## Defects and hazards

1. **CONFIRMED — Jobs can recover a still-running operation and accept its stale completion.**  
   [MaintenanceTask.cs:108](/root/repositories/darkraise-framework/src/Darkraise/Jobs/Server/MaintenanceTask.cs:108) identifies abandonment solely from `StartedAt`, then re-enqueues the job. A backup configured to run longer than the abandonment timeout can therefore execute twice. [FileJobStorage.cs:57](/root/repositories/darkraise-framework/src/Darkraise/Jobs/Storage/FileJobStorage.cs:57) compares only state, so an old worker can update a newly claimed `Processing` record. Furthermore, [JobExecutor.cs:192](/root/repositories/darkraise-framework/src/Darkraise/Jobs/Server/JobExecutor.cs:192) ignores the update’s Boolean result before recording success and triggering continuations. Add renewable leases, a monotonically changing claim token, and conditional completion/history transitions. External side effects still need idempotency.

2. **CONFIRMED — Corrupt job storage becomes an apparently empty queue.**  
   [FileJobStorage.cs:333](/root/repositories/darkraise-framework/src/Darkraise/Jobs/Storage/FileJobStorage.cs:333) catches malformed JSON, attempts a best-effort `.corrupted` copy, and returns an empty dictionary. The next enqueue reads that dictionary and replaces the live store at [line 40](/root/repositories/darkraise-framework/src/Darkraise/Jobs/Storage/FileJobStorage.cs:40). Pending work can disappear from normal operation. Fail closed, preserve the original, and expose an explicit recovery procedure. Temporary-file replacement already exists, but [line 358](/root/repositories/darkraise-framework/src/Darkraise/Jobs/Storage/FileJobStorage.cs:358) does not explicitly flush data to stable storage before replacement.

3. **CONFIRMED — Settings saves can destroy the previous valid configuration.**  
   [SettingsStore.cs:240](/root/repositories/darkraise-framework/src/Darkraise/Settings/SettingsStore.cs:240) calls `File.WriteAllText` on the destination. Interruption or disk exhaustion after truncation can leave invalid JSON; loading subsequently substitutes defaults at [line 175](/root/repositories/darkraise-framework/src/Darkraise/Settings/SettingsStore.cs:175). Reuse the temporary-file-and-flush approach already implemented in [JsonConfigFileProvider.cs:25](/root/repositories/darkraise-framework/src/Darkraise/Configurations/JsonConfigFileProvider.cs:25), with backup/recovery and an explicit cross-process update policy.

4. **CONFIRMED — Opting into REST retries also opts mutations into replay.**  
   [RestClient.cs:89](/root/repositories/darkraise-framework/src/Darkraise/Net/Http/RestClient.cs:89) applies the configured retry policy without considering HTTP method or operation identity. [RetryPolicy.cs:50](/root/repositories/darkraise-framework/src/Darkraise/Net/Http/Retry/RetryPolicy.cs:50) retries transport exceptions, and [line 66](/root/repositories/darkraise-framework/src/Darkraise/Net/Http/Retry/RetryPolicy.cs:66) retries selected statuses. A server may commit a POST before its response is lost. Require an explicit replay policy, idempotency support, and replayable request content. Retries are optional, so this is not the default behaviour of every client.

5. **CONFIRMED — Legacy import entry points bypass practical decompression limits.**  
   [EpubReader.cs:7](/root/repositories/darkraise-framework/src/Darkraise/Documents/Epub/EpubReader.cs:7) substitutes effectively unlimited package limits; [EpubPackage.cs:162](/root/repositories/darkraise-framework/src/Darkraise/Documents/Epub/EpubPackage.cs:162) then materializes every manifest resource. Separately, [Zlib.cs:16](/root/repositories/darkraise-framework/src/Darkraise/Games/SpaceRanger/Cryptography/Zlib.cs:16) expands into an unrestricted `MemoryStream`, reached by [DatFileLoader.cs:28](/root/repositories/darkraise-framework/src/Darkraise/Games/SpaceRanger/Loaders/DatFileLoader.cs:28). Downloaded books or mods can exhaust memory. Apply bounded defaults at these public entry points, including actual expanded-byte counts and cancellation.

6. **CONFIRMED — DI constructor selection leaks between containers.**  
   [ServiceContainer.cs:25](/root/repositories/darkraise-framework/src/Darkraise/DependencyInjection/ServiceContainer.cs:25) declares a static cache keyed only by implementation type. [Line 453](/root/repositories/darkraise-framework/src/Darkraise/DependencyInjection/ServiceContainer.cs:453) returns its result without rechecking registrations, although selection at line 467 depends on the current container. Resolving a multi-constructor type in container A can make container B choose an unavailable dependency or an unnecessarily short constructor. Cache constructor metadata globally, but cache selection per registration configuration—or freeze registrations before generating activation plans.

## Performance and memory

**Imaging and editor**

1. **CONFIRMED — Released/spilled tile memory remains strongly retained but stops being counted.**  
   [TileBufferPool.cs:84](/root/repositories/darkraise-framework/src/Darkraise/Imaging/Tiles/TileBufferPool.cs:84) subtracts resident bytes and enqueues the backing array in a private pool. Spill does the same at [line 177](/root/repositories/darkraise-framework/src/Darkraise/Imaging/Tiles/TileBufferPool.cs:177). The pool has no trimming implementation: `TryRelease` returns zero at line 220. Consequently, a large editing session can retain its peak arrays while reported resident usage falls. Track active and cached bytes separately, cap cached capacity, and release cached arrays under pressure.

2. **CONFIRMED — Export and size estimation materialize avoidable whole-image copies.**  
   [ExportService.cs:411](/root/repositories/darkraise-framework/src/Darkraise/Imaging/Formats/Export/ExportService.cs:411) reads the whole composite and copies its lease into an array. [Line 244](/root/repositories/darkraise-framework/src/Darkraise/Imaging/Formats/Export/ExportService.cs:244) encodes into `MemoryStream`, then copies the encoded output again. Size estimation runs this full path at line 114. One 24-megapixel BGRA8 image alone occupies approximately 96 MB per full copy. Encode to an atomic temporary-file stream; estimate through a counting stream; progressively introduce row/tile export where codecs permit it.

3. **SUSPECTED — Queue growth and priority starvation under sustained editing.**  
   [WorkerPool.cs:9](/root/repositories/darkraise-framework/src/Darkraise/Imaging/Scheduling/WorkerPool.cs:9) uses unbounded queues; line 52 always selects higher-priority work first. Measure queue age, retained job bytes, and background completion latency during sustained interactive work before introducing admission limits, supersession, and fairness.

**Win32UI and WpfEx**

1. **CONFIRMED — Every text edit rebuilds the entire document string.**  
   [CodeDocument.cs:146](/root/repositories/darkraise-framework/src/Darkraise.Win32UI/Controls/CodeDocument.cs:146) executes `string.Join` after each replacement. Large SQL scripts and configuration files incur whole-document allocation per keystroke. Use a piece table or rope, incremental line indexing, and lazy full-text materialization.

2. **CONFIRMED — Grid sorting repeatedly computes keys across the full dataset.**  
   [DataGrid.cs:1004](/root/repositories/darkraise-framework/src/Darkraise.Win32UI/Controls/DataGrid.cs:1004) invokes value/key getters inside the comparison callback. Cache keys once per sort or delegate sorting to the data source through the existing `SortsItems=false` path. Painting is already virtualized at [line 719](/root/repositories/darkraise-framework/src/Darkraise.Win32UI/Controls/DataGrid.cs:719); replacing it wholesale would miss the actual bottleneck.

3. **CONFIRMED — Optional WPF page caching has no capacity bound.**  
   [ListViewModelBase.cs:169](/root/repositories/darkraise-framework/src/Darkraise.WpfEx/ViewModels/ListViewModelBase.cs:169) retains each visited page until invalidation. Add an LRU/page-byte limit and request cancellation. This affects callers enabling `useCache`, not the default configuration.

**Jobs**

- **CONFIRMED — File storage performs whole-store I/O under one exclusive lock.**  
  Fetching one job reads all records at [FileJobStorage.cs:96](/root/repositories/darkraise-framework/src/Darkraise/Jobs/Storage/FileJobStorage.cs:96); updating it serializes every record at line 358. Workers also repeat reads while idle. This will dominate large sync queues and ERP background workloads. Keep this backend for small installations; prioritize transactional indexed storage. The core database-backed backend is already **planned**, data programme R32.

**Data and DI**

1. **CONFIRMED — Binary fields require a complete allocation and copy.**  
   [ByteaCodec.cs:12](/root/repositories/darkraise-framework/src/Darkraise/Data/Drivers/Postgres/Types/ByteaCodec.cs:12) calls `ToArray`; the public [RowReader.cs:101](/root/repositories/darkraise-framework/src/Darkraise/Data/Drivers/RowReader.cs:101) exposes only `byte[]` retrieval. Add bounded copy/stream APIs and avoid fetching large fields for grid previews.

2. **SUSPECTED — Constructor-based projection overhead matters for wide exports.**  
   [ProjectionShaper.cs:76](/root/repositories/darkraise-framework/src/Darkraise/Data/Query/ProjectionShaper.cs:76) uses boxed argument shapers and allocates an argument array for constructors exceeding four parameters. Measure allocations and rows/second for representative 5–20-column projections before adding generated materializers. Existing scalar and typed-property paths should remain the baseline.

3. **SUSPECTED — Transient DI activation merits specialization.**  
   [ServiceContainer.cs:408](/root/repositories/darkraise-framework/src/Darkraise/DependencyInjection/ServiceContainer.cs:408) obtains parameter metadata, creates an argument array, and invokes reflection per construction. Compare factory registration against constructor injection on actual request/job graphs after fixing cache correctness.

**IO, Git, Games, Documents and Text**

- **CONFIRMED — Several browsing paths eagerly retain complete inputs.** [ByteSource.cs:36](/root/repositories/darkraise-framework/src/Darkraise/IO/ByteSource.cs:36) grows an in-memory buffer for non-seekable streams; [HaiReader.cs:70](/root/repositories/darkraise-framework/src/Darkraise/Games/SpaceRanger/Res/Formats/Hai/HaiReader.cs:70) copies individual frames and then the complete source; [HtmlParser.cs:272](/root/repositories/darkraise-framework/src/Darkraise/Text/Html/Parsing/HtmlParser.cs:272) buffers bytes before constructing text and a DOM. Add disk-backed spooling, lazy frame slices, and bounded parsing APIs.
- **CONFIRMED — Git indexes scale with total object count.** [PackIndex.cs:76](/root/repositories/darkraise-framework/src/Darkraise/Git/Objects/PackIndex.cs:76) reads the complete index into an array. Consider mapped/paged access for very large repositories; measure cold-open latency and working set before changing the simple small-repository path.

**Net and Logging**

- **CONFIRMED — Buffered REST responses retain both bytes and decoded text.** [RestClient.cs:404](/root/repositories/darkraise-framework/src/Darkraise/Net/Http/RestClient.cs:404) creates both even for binary responses. Use existing `OpenResponseAsync` for transfers; add a bounded JSON streaming path.
- **CONFIRMED — File logging blocks the calling thread.** [SimpleFileSink.cs:87](/root/repositories/darkraise-framework/src/Darkraise/Logging/SimpleFileSink.cs:87) performs writes, rotation and error-level flushing under a lock; `EmitAsync` calls that synchronous path at line 107. Offer an explicitly bounded asynchronous sink with documented overflow and shutdown behaviour.

## Polish and API gaps

**Data / EF adapters — partial.** PostgreSQL access and basic ORM queries exist. The public [RowReader.cs:31](/root/repositories/darkraise-framework/src/Darkraise/Data/Drivers/RowReader.cs:31) provides names and typed getters, but no general column-type metadata or arbitrary-value representation. A database browser needs provider type names, nullability, precision, unknown-type handling, and schema discovery. Relationships, deeper queries, other core providers and migrations are **planned** in [data programme rows 16–27](/root/repositories/darkraise-framework/docs/dforge/registers/2026-11-28-data-programme.md:22).

**Windows UI / Automation — partial.** Incoming OLE file drops **exist** through [Window.cs:1231](/root/repositories/darkraise-framework/src/Darkraise.Win32UI/Controls/Window.cs:1231). Internal drag sessions are explicitly window-local at [DragSession.cs:22](/root/repositories/darkraise-framework/src/Darkraise.Win32UI/Input/DragSession.cs:22). Outgoing shell drags, virtual-file transfer and a general shell-operation service were **absent in the searches performed**. Add these without confusing automation of other applications with accessibility exposure of Darkraise controls; screen-reader behaviour was **not checked**.

**Business / Api / RateLimitation — partial.** JWT validation and authorization hooks **exist** at [AuthenticationExtensions.cs:22](/root/repositories/darkraise-framework/src/Darkraise.Api/Extensions/AuthenticationExtensions.cs:22), and audit-row creation exists at [AuditInterceptor.cs:16](/root/repositories/darkraise-framework/src/Darkraise/Business/Audit/AuditInterceptor.cs:16). Tenant isolation, a transactional outbox and durable workflows were **absent in source searches**. **CONFIRMED:** [RateLimiter.cs:26](/root/repositories/darkraise-framework/src/Darkraise/RateLimitation/RateLimiter.cs:26) accepts negative counts and unchecked addition; its semaphore protects only one instance. Validate reservations and introduce atomic storage-side accounting before using it for shared quotas.

**Mailing / Telegram / Translation — partial.** SMTP transport exists, but [DefaultSmtpClient.cs:34](/root/repositories/darkraise-framework/src/Darkraise/Mailing/DefaultSmtpClient.cs:34) opens a connection per send. Telegram polling advances past failed handlers at [UpdatePoller.cs:42](/root/repositories/darkraise-framework/src/Darkraise/Telegram/Polling/UpdatePoller.cs:42). Enterprise notifications need explicit delivery guarantees, durable retries and dead-letter handling above these transports. [ITranslator.cs:3](/root/repositories/darkraise-framework/src/Darkraise/Translation/ITranslator.cs:3) is a translation-service contract, not a complete application-localization system.

**Testing / diagnostics — exists, with a confirmed gating gap.** Portable performance ratios are currently informational: [benchmark README:46](/root/repositories/darkraise-framework/tests/Darkraise.Benchmarks/README.md:46). The imaging harness compares `Value`, not the separately reported P99/worst values at [BenchmarkHarness.cs:64](/root/repositories/darkraise-framework/tests/Darkraise.Imaging.Benchmarks/BenchmarkHarness.cs:64). Add explicit memory and interaction-latency criteria; do not infer framework-wide performance from codec timings.

## Lessons from Rust frameworks

These project claims were checked against primary documentation; none below relies solely on memory. The proposed adaptations are engineering recommendations, not measured speedups.

- **Tokio: bounded channels and backpressure.** Its bounded MPSC waits when capacity is exhausted. Apply that principle to [WorkerPool.cs:30](/root/repositories/darkraise-framework/src/Darkraise/Imaging/Scheduling/WorkerPool.cs:30), asynchronous logging, and new indexing/transfer pipelines. Use BCL `Channel<T>`, byte-weighted admission, cancellation and explicit shutdown—not unbounded task creation. [Tokio documentation](https://docs.rs/tokio/latest/tokio/sync/mpsc/index.html).

- **`bytes`: shared storage with explicit ownership.** `Bytes` supports inexpensive views sharing a reference-counted allocation. Replace duplicate HAI payload storage at [HaiReader.cs:70](/root/repositories/darkraise-framework/src/Darkraise/Games/SpaceRanger/Res/Formats/Hai/HaiReader.cs:70) with slices of an owned backing store. For database fields, distinguish borrowed views valid until the next read from explicitly owned copies. Pooling alone does not establish ownership or reduce retained memory. [bytes documentation](https://docs.rs/bytes/latest/bytes/).

- **Ropey: chunked text and incremental editing.** Replace [CodeDocument.cs:146](/root/repositories/darkraise-framework/src/Darkraise.Win32UI/Controls/CodeDocument.cs:146)’s full join with a rope/piece table and line metrics. Preserve the current change-event API; define UTF-16, Unicode-scalar and grapheme coordinates explicitly rather than copying Rust’s UTF-8 indexing. [Ropey documentation](https://docs.rs/ropey/latest/ropey/).

- **SQLx: move known query validation and mapping earlier.** SQLx’s query macro checks static SQL and supports offline metadata. Offer optional generated bindings for stable application queries and projection materializers at [ProjectionShaper.cs:76](/root/repositories/darkraise-framework/src/Darkraise/Data/Query/ProjectionShaper.cs:76). Keep dynamic SQL for the database client. Evaluate NativeAOT startup, binary size and allocations together. [SQLx documentation](https://docs.rs/sqlx/latest/sqlx/macro.query.html).

- **Tower: request-aware retry policy and retry budgets.** Its policy receives the request and result and can refuse request cloning. Introduce equivalent replayability and idempotency decisions at [RetryPolicy.cs:5](/root/repositories/darkraise-framework/src/Darkraise/Net/Http/Retry/RetryPolicy.cs:5), plus an overall deadline and retry budget. [Tower policy](https://docs.rs/tower/latest/tower/retry/trait.Policy.html), [retry budgets](https://docs.rs/tower/latest/tower/retry/index.html).

- **walkdir: bounded traversal with explicit error/link semantics.** Replace eager [FileSystemHelper.cs:143](/root/repositories/darkraise-framework/src/Darkraise.Win32UI/Automation/FileSystem/FileSystemHelper.cs:143) directory results with a portable iterator that reports per-entry failures, controls links and mount boundaries, and bounds open handles. Reuse it for Explorer, indexing and backup. [walkdir documentation](https://docs.rs/walkdir/latest/walkdir/struct.WalkDir.html).

- **wgpu: separate portable graphics contracts from backend resources.** For the proposed 3D module beside `Darkraise/Imaging` and its Win32 host, use device/surface/resource ownership boundaries rather than embedding platform calls into asset parsers. A wgpu-based native adapter is an option outside the BCL-only core; it is not required to adopt the design. [wgpu documentation](https://docs.rs/wgpu/latest/wgpu/).

## Modules for the six apps

**1. Windows Explorer replacement**

- **Exists:** virtualized grid/tree painting, Git integration, filesystem helpers, image decoding and incoming shell drops. Evidence includes [TreeView.cs:504](/root/repositories/darkraise-framework/src/Darkraise.Win32UI/Controls/TreeView.cs:504) and `Window.EnableFileDrop` above.
- **Add:** portable `Storage`/`FileOperations` contracts; Windows shell operations, recycle-bin handling, elevation boundaries, outgoing drags, conflict resolution, progress/cancellation, undo and watcher-overflow reconciliation.
- **Polish:** incremental directory loading, sorting, thumbnail budgets, settings durability and large-text previews. Shell namespace coverage is **not checked**.

**2. Multi-provider database client**

- **Exists:** PostgreSQL core driver; external EF/provider bridges for PostgreSQL, SQL Server, MySQL and SQLite. Their `Setup.cs` implementations create provider connections—for example [SQLite:31](/root/repositories/darkraise-framework/src/Darkraise.DataProvider.EFCore.Sqlite/Setup.cs:31).
- **Partial:** the core reader API is suitable for typed application access but lacks a complete arbitrary-result/schema model.
- **Add:** `Data.Admin` for capabilities, catalogs, schema inspection, query sessions, execution plans, transaction controls, export and large-value streaming.
- **Polish:** result paging, cancellation, code editing and secure connection profiles. Core non-PostgreSQL providers are **planned**, not available alternatives today. Assess each external provider’s AOT support separately.

**3. 2D/3D game-asset browser**

- **Exists:** portable codecs, editor components, SpaceRanger formats and DontStarve assets; HAI parsing is demonstrated above.
- **Absent in searches:** a general mesh/material/scene model and glTF pipeline.
- **Add:** `Assets` catalog/indexing, dependency tracking, lazy archive access, glTF/GLB import, mesh/material inspection and an optional 3D renderer.
- **Polish:** importer limits, shared payload ownership, thumbnail scheduling and tile-pool accounting. Additional media support is **planned** across [roadmap M2–M11](/root/repositories/darkraise-framework/docs/dforge/roadmap.md:12); a general 3D stack is not established by that roadmap.

**4. Nginx Proxy Manager fork**

- **Exists:** API/authentication helpers, jobs, settings and HTTP clients.
- **Important boundary:** [ProxyService.cs:40](/root/repositories/darkraise-framework/src/Darkraise/Net/ProxyService.cs:40) selects outbound proxies; it does not manage an inbound reverse proxy.
- **Absent in searches / add:** `ProxyManagement` for configuration generation, validation, atomic deployment, reload/rollback, certificates/ACME, DNS-provider adapters, access policies and service/container supervision.
- **Polish:** credential storage, auditability, retry semantics and durable orchestration. Keep Nginx as the traffic engine unless replacing it becomes an explicit separate project.

**5. Enterprise CRM and ERP**

- **Exists:** CQRS, repositories, audit hooks, entities, API authentication, jobs and notification transports.
- **Planned:** core relationships, richer queries, concurrency tokens, database job storage and migrations—data stages D3–D7.
- **Add:** tenancy and permission enforcement, transactional outbox/inbox, durable workflows, document/attachment services, reporting, localization and extension/versioning contracts.
- **Polish:** audit completeness, money/time handling, optimistic concurrency and operational diagnostics. Domain modules—sales, inventory, purchasing, accounting—should remain separately versioned application packages. Current EF adapters can support initial delivery while the core programme matures.

**6. NAS/VPS/Google Drive synchronization and backup**

- **Exists:** offset-based file access at [ByteSource.cs:95](/root/repositories/darkraise-framework/src/Darkraise/IO/ByteSource.cs:95), HTTP streaming and job scheduling.
- **Absent in searches / add:** provider-neutral storage operations; Google Drive OAuth/change-feed/resumable-transfer adapter; VPS transport; a persistent sync planner with checkpoints, conflict handling, tombstones and rename detection.
- **Backup needs additional semantics:** immutable manifests, checksums, retention, optional encryption/deduplication and verified restore. Replicating deletion is not a sufficient backup policy.
- **Polish:** job leases, crash recovery, bandwidth/concurrency limits, filesystem identity/link handling and bounded traversal. NAS protocol support is **not checked beyond local filesystem access**.

**Shared new modules:** `Storage.Abstractions`, `FileOperations`, `Transfer`, `Secrets`, `Assets.Indexing`, `Data.Admin`, and durable `Workflow/Outbox`. Keep cloud SDKs, native graphics and provider dependencies in adapters; keep portable contracts and BCL implementations in core.

## Recommended order of work

1. Fix job claim ownership, corrupt-store handling, settings replacement and mutation retry semantics. Add focused fault/race tests on an approved host.
2. Fix tile-pool accounting and retention; bound legacy importers. Verify post-workload retained memory, not just allocation totals.
3. Establish representative benchmarks: large SQL editing, 100k-row sorting, large directory traversal, queue growth, concurrent thumbnails and multi-hour transfers. Record P95/P99, peak/retained memory, allocations and cancellation latency.
4. Build shared storage, credentials and durable-operation primitives. Use a small Explorer/backup vertical slice to exercise them.
5. Complete database administration contracts and selected data-programme stages; use existing external adapters where they satisfy deployment requirements.
6. Add asset indexing and an isolated 3D renderer; implement proxy management as a separate control-plane module.
7. Build enterprise workflows and domain packages on the stabilized services.

Keep the managed SQLite engine and the full media programme independently gated. Neither needs to block applications that can use the existing adapter boundary.

## Coverage

**Actually read, selectively:** root `CLAUDE.md`; media roadmap; data specification/register; core `Settings`, `Configurations`, `Jobs`, `DependencyInjection`, `Logging`, `Net/Http`, proxy service, `RateLimitation`, `Mailing`, Telegram polling, Crawling, Translation contracts, Modules, Dialogs, MVVM, entity context, Serialization, selected Helpers/Extensions; IO byte sources; EPUB; HTML parser; PostgreSQL protocol/options/TLS and binary handling; query cache/shapers; Business audit; EF repository/job adapters and provider setup.

**Large-module samples:** Imaging memory/tile pools, scheduling, export/atomic writes, pixel buffers, codec contracts/SIMD/JPEG scaling; editor frame pump/canvas; SpaceRanger DAT/HAI; Git pack/index/scanner; Win32UI grid/tree/text document, filesystem automation and OLE input; WPF list models; API builder/authentication; testing runner, benchmark protocols, row declarations and gating.

**Searched but not deeply reviewed:** broader Games/DontStarve, other Git operations, native graphics caches, accessibility-provider symbols, storage/cloud/3D/tenancy/outbox capabilities.

**Not reached in depth:** most imaging codecs/effects/compositing/history/recovery, most controls/layout/automation, most editor tools, Text XPath/INI, remaining data/save/pooling paths, source generators, testing platform/generators, WPF styles/MaterialDesign, remaining utilities and adapter internals.

Existing tests, benchmark results and native binaries were not executed. This report does not establish absence of defects in unsampled code or quantify any proposed speedup.
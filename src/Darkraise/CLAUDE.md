# Darkraise, the core library

The engineering principles of every C# project here, then the core library's parts and its namespaces. The big modules have
guides of their own in their folders: `Data`, `Remote`, `Imaging`, `Git`, `Jobs` and `Text`. Samples of the smaller parts:
`docs/guides/samples.md`.

## Engineering Principles

### Core Tenets
- **DRY** — Extract shared logic into base classes (`Business<TContext>.Action`, `DarkraiseScreen`, `ListViewModelBase<T>`), extension methods, and `*Registration.cs` helpers. Duplication across modules signals a missing abstraction in the core library.
- **YAGNI** — No speculative features. Add capabilities when a concrete consumer requires them, not before. Each module starts minimal and grows by demand.
- **KISS** — Prefer the simplest correct solution. Pure triggers over Storyboards/VSM. Result types over exception hierarchies. Static extension methods over abstract registration frameworks.
- **SOLID**
  - **S** — Single Responsibility: one class = one reason to change. `*Registration.cs` handles only DI wiring; `*Builder` handles only configuration; `*Options` holds only settings.
  - **O** — Open/Closed: extend via `ILogSink`, `IProxyProvider`, `IOcrEngine`, `IJobStorage` implementations without modifying existing code. New database providers are separate projects, not conditionals in the core.
  - **L** — Liskov Substitution: `IRepository<T>` extends `IQueryable<T>` — any repository is usable wherever a queryable is expected. All result types honour their base contracts.
  - **I** — Interface Segregation: `IServiceRegistry` (write) and `IServiceResolver` (read) are separate interfaces on the same `ServiceContainer`. `IDispatcher` has 3 methods, not a god interface.
  - **D** — Dependency Inversion: modules depend on abstractions (`IEmailClient`, `IJobStorage`, `IBoundedContext`). Concrete implementations live in separate projects and are wired at composition root.

### Error Handling & Results
- **Result types over exceptions** — `ActionResult<T>` (class, `Success()`/`Failed()`), `OperationResult<T>` (record, `Ok()`/`Fail()`), `RestResponse<T>`, `GitRunResult`, `SendResult`. Exceptions only for disposal, invalid config, or truly unrecoverable conditions.
- **Init-only result properties** — Result types use `{ get; init; }` and collection expressions for defaults: `IReadOnlyList<string> Output { get; init; } = [];`

### API Design
- **Fluent builders return `this`** — `RestRequestBuilder`, `JobsBuilder`, `SimpleLoggerFactoryBuilder` all chain via `return this;`
- **Options pattern** — Plain classes (`JobsOptions`, `RestClientOptions`, `SmtpOptions`) configured via `Action<TOptions>` delegates
- **Method prefix conventions** — `Add*` = DI registration, `Configure*` = options mutation, `With*` = request/builder chaining, `Use*` = provider/storage selection, `TryAdd*` = idempotent registration

### Interface & Type Design
- **Generic constraints** — `where T : class` on DI methods, `where TEntity : class` on repository
- **Records for data transfer** — `OperationResult`, `GitProgress`, `Reporter`. Classes for mutable results (`ActionResult`, `SendResult`)
- **Nullable reference types** — `<Nullable>enable</Nullable>` in all projects. Guard with `ArgumentNullException.ThrowIfNull()`

### Async Conventions
- **CancellationToken last** — All async methods accept `CancellationToken cancellationToken = default` as final parameter
- **Task for public APIs** — `ValueTask` reserved for hot-path interfaces (`ILogSink.EmitAsync`, `IAuthenticator.AuthenticateAsync`) and `DisposeAsync`
- **No async void** — All async methods return `Task` or `Task<T>`
- **Async suffix** — All async methods end with `Async`

### Module Registration
- **Each feature has a `*Registration.cs`** — Static class with extension methods on `IServiceRegistry` (e.g., `LoggingRegistration.AddLogging()`, `CqrsRegistration.AddQueryHandler<TQuery, TResult, THandler>()`)
- **Explicit registration** — every handler, action and job is registered by its type (`AddQueryHandler<TQuery, TResult, THandler>()`, `AddCommandHandler<TCommand, THandler>()`, `AddBusinessAction<TAction>()`, `AddJob<TJob>()`/`AddJob<TJob, TArgs>()`); nothing scans assemblies, and a type that is only in the container is not dispatched or run
- **Lifetime defaults** — Scoped for handlers/jobs, Singleton for factories/clients/storage, Transient for loggers/stateless utils

### Project Configuration
- **`Nullable enable`** in all `.csproj` files; **`ImplicitUsings enable`** and **`LangVersion latest`** in all except a few outliers (the source generator omits `ImplicitUsings`; `Darkraise.Tests` and `Darkraise.Win32UI.Tests` omit `LangVersion`)
- **File-scoped namespaces** throughout (no block-scoped namespaces)
- **`AllowUnsafeBlocks`** only in projects with pointer code or native/Direct2D/COM interop: `Darkraise` (pointer kernels only; core has no native import), `Darkraise.Win32UI`, `Darkraise.Imaging.Editor`, and the samples and test projects that need it
- **`TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`** in `Darkraise` (engine included), `Darkraise.Win32UI` and the Imaging editor; count what a change adds with `tools/warnings.sh core|win32ui`.

### Core Library (`Darkraise`)

- **DependencyInjection/** - `ServiceContainer` (implements `IServiceRegistry`, `IServiceResolver`, `IServiceScopeFactory`). Extensions: `AddSingleton<T>()`, `AddTransient<T>()`, `AddScoped<T>()`. Supports factory registration, `LazyService<T>`, `IInstantiation` post-construction init.
- **DataProvider/** - Repository pattern: `IBoundedContext`, `IRepository<T>` (extends `IQueryable<T>`), `IRepositoryContext`, `IDbExecutor`. Interceptors: `IDataEvent`, `IPropertyEvent`, `IInterceptor` with `ChangeSet`, `EntityChangeArgs`, `PropertyChangeArgs`.
- **Entities/** - `IEntity`, `EntityBase`, `ISoftDelete`, `Crud` flags. Tracking: `ITrackCreatedTime/By`, `ITrackUpdatedTime/By`, `ITrackDeletedBy`. Context: `IUserContext`, `IAppContext`.
- **Extensions/** - `StringExtensions`, `CollectionExtensions`, `DictionaryExtensions`, `HttpClientExtensions`, `AssemblyExtensions`, `IEnumerableExtension`, `ObjectExtensions`, `DateTimeExtensions`, `ExpressionExtensions`, `GenericExtensions`, `StreamExtensions`
- **Helpers/** - `StringHelper`, `ByteArrayHelpers`, `TaskHelper`, `UrlHelper`, `UuidHelpers`, `PathHelper`
- **Logging/** - `ISimpleLogger`, `ISimpleLoggerFactory`, `ILogSink`, `ILogFormatter`, `ILogEnricher`. Sinks: `SimpleConsoleSink`, `SimpleFileSink`, `SimpleDebugSink`. Formatters: `SimpleTextFormatter`, `SimpleJsonFormatter`. Builder via `LoggingRegistration`. `CrashLog.Install` (first line of a console program's `Main`; both UI application classes call it) writes an unhandled exception to a file and ends the process with -1, without a window.
- **Business/** - CQRS: `IDispatcher`, `IQueryHandler<TQuery,TResult>`, `ICommandHandler<TCommand>`. Actions: `Business<TContext>.Action<TResult>`, `BusinessActionsRegistration`. Audit: `AuditInterceptor<TAudit>`.
- **Configurations/** - `IAppConfig<T>` / `AppConfig<T>` with `IConfigFileProvider` (`JsonConfigFileProvider`, which takes an `IJsonTypeInfoResolver`).
- **Translation/** - `ITranslator`, `ILanguageCodeMapper`, `Languages` (English, Russian, Vietnamese, Chinese, Japanese, Korean, French, German), `TranslationInput`, `TranslationResult`.
- **Mailing/** - Raw SMTP client (zero deps, `TcpClient` + `SslStream`): `IEmailClient`, `DefaultSmtpClient`, `EmailMessage`, `SmtpOptions` (`SmtpSocketType`: Auto/PlainText/StartTls/ImplicitTls), `SendResult`.
- **RateLimitation/** - `RateLimiter`, `ITrackingClient`, `ITrackingCache`, `ITrackingDataProvider`. Notion API provider included.
- **Net/** - Proxy rotation (`IProxyProvider`, `ProxyService`, built-in providers). Route tracing (`RouteTracer`). Ping watching (`PingWatcher`). DNS (`DnsHelper`). **Http/**: REST client (`IRestClient`, `RestClient`, `RestRequestBuilder` with fluent API), Auth (`Bearer/Basic/ApiKey`), Middleware, Retry (`RetryPolicy`, `BackoffStrategy`). **JsonRpc/**: `JsonRpcConnection` (a JSON-RPC 2.0 peer over two streams). **Mcp/**: `McpServer` (tools over stdio). **Sse/**: `SseReader`, `ReadServerSentEventsAsync` on an open response. No await of the folder resumes on the caller's context but those of the two `PollResultsAsync`, which report there on purpose (`ConfigureAwait(true)`): its `.editorconfig` makes CA2007 an error, and `LibraryAwaitTests` holds that line.
- **Telegram/** - Bot API client (zero deps, uses `IRestClient`): `ITelegramBotClient`, `TelegramBotClient`. Models, Keyboards (`InlineKeyboardBuilder`), Polling (`UpdatePoller`), Commands (`CommandDispatcher`, `ICommandHandler`). DI: `AddTelegramBot()`.
- **Settings/** - `SettingsStore` (one sectioned `settings.json`, AOT-safe), `IApplicationSettings<T>`. DI: `AddSettings()`, `AddSettingsSection<T>()`.
- **Games/SpaceRanger/** - Mod management (scan, compare, export), DAT file encryption/decryption. DI: `AddSpaceRanger()`.
- **Mvvm/** - Shared, UI-framework-agnostic MVVM layer consumed by both WpfEx and Win32UI: `DarkraiseScreen` (lifecycle + `Resolve<T>`/`Logger`/`Dialog`/`IsBusy`), `IScreen`, `IConductor`, `OneActiveConductor`, `IApplicationContext`, `IUIDispatcher`, `RelayCommand`. Attributes: `[RootViewModel]`, `[ViewModel]`.
- **Modules/** - `IRegistrationModule` for self-contained, composable DI registration units.
- **Dialogs/** - UI-agnostic dialog abstraction (`IDialogService`, `DialogSettings`, dialog enums) shared by the WpfEx/Win32UI implementations.
- **Documents/** - EPUB (`EpubReader`/`EpubWriter`, namespace `Darkraise.Documents.Epub`).
- **IO/** - `IByteSource` and `ByteSource` (namespace `Darkraise.IO`): thread-safe reads at any offset over memory, files and streams.
- **Audio/** - audio decoding (namespaces `Darkraise.Audio`, `.Wav`, `.Vorbis`): `AudioDecoderRegistry` (`CreateDefault`, `With`, `Find`, `OpenFile`; DI `AddAudio()`), `IAudioDecoder`, `AudioStream` (interleaved float frames, `Read`, frame-exact `Seek`), `AudioDecodeOptions`/`AudioLimits`/`AudioLimitExceededException`; WAV (`WavDecoder`) and Ogg Vorbis (`VorbisDecoder`, libvorbis within 2^-15) portably, MP3 in Win32UI. `src/Darkraise/Audio/README.md`.
- **Models/** - 3D models as plain data (namespaces `Darkraise.Models`, `.Gltf`, `.Wavefront`, `.Fbx`, `.Rendering`, `.Comparing`, `.Building`, `.Painting`, `.Rigging`, `.Polygons`, `.Inspection`): `Model` (nodes, meshes, materials, textures, images, skins, clips, `ModelLoadReport`), `ModelReaderRegistry` (`CreateDefault`, `ReadFile`; DI `AddModels()`) over `IModelReader` (`GltfReader` for glTF 2.0 and GLB, `ObjReader` for OBJ with MTL, `FbxReader` for binary FBX 7.x), `ModelLimits`, `ModelPose` (clip sampling and skinning), `GlbWriter`; `Rendering`: `SoftwareRenderer` (`IModelRenderer`, `IPreparedModel`, `ModelCamera`, `RenderOptions`, `RenderQuality`) and `RenderScene` for another renderer; `Comparing` (`ReferenceSet`, `PictureCutout`, `PictureMeasures`, `OutlineComparison`, `FigureColours`, `ModelPieces`, `MeshFaults`, `PartSpecks`, `ComparisonSheet`, `PictureSheet`) measures reference pictures and holds any `Model` against them, `Building` (`FigureFile`, `FigureBuilder`, `FigureFormat`, `FigureBars`, `BuildLimits`, `RoundLog`) builds a figure from a parts file whose values may have names (`named`, for the mesh file too), `Painting` (`TextureLayout`, `FigurePainter`) lays any model out on one sheet and paints a figure, `Rigging` (`FigureRig`, `WalkClip`, `MotionFaults`, `MotionSheet`) gives it bones and a walk and checks the clip of any skinned model, and `Polygons` (`PolygonMesh`, `PolygonMeshFile`, `PolygonFormat`, `PolygonLimits`, a record for each step, `PolygonWork`, `PolygonModel`, `SurfaceBake`, `PolygonView`) reads, changes and writes a mesh with faces of any size, a finished model too (cut, mended, reduced, unwrapped, its look baked), with its bones and weights (`PolygonSkin`: dropped, renamed, posed; found for a two-legged figure from marks on a picture) and its clips (`PolygonClip`: taken from a file, moved from another skeleton, typed as poses, put on the ground, checked by `ClipCheck` with the checks of `Inspection`), which `Fbx`'s `FbxWriter` writes as FBX; every public type of these five and `FbxWriter` is `[Experimental("DRMODEL001")]`. `src/Darkraise/Models/README.md`.
- **Assets/** - the asset catalogue (namespace `Darkraise.Assets`): `AssetCatalog` (`ScanAsync`/`OpenAsync`/`RefreshAsync`, an index file, `Query(AssetQuery)`, `FindByGuid`, `StartWatching`, `Changed`), `AssetEntry`/`AssetKind`; `ThumbnailService` over `IAssetPreviewProvider` (image, SVG, model, audio providers; disk cache; DI `AddAssets()`); `ImageExport`, `SpriteSlicing`, `ModelExport`; Unity projects: `.meta` GUIDs, `UnitySprites`, `UnityMaterials`. `src/Darkraise/Assets/README.md`; adding a format: `docs/assets/adding-a-format.md`.
- **Css/** (namespace `Darkraise.Css`) - CSS syntax (`StyleSheet`), selectors (`CssSelector`, `HtmlSelectorExtensions`) and the cascade (`StyleEngine`, `ComputedStyle`) over `Darkraise.Text.Html`; internals in `Syntax`, `Selectors`, `Values` and `Cascade`; limits in `CssLimits`. `src/Darkraise/Css/README.md`.
- **Layout/** (namespace `Darkraise.Layout`) - boxes for a styled document (block, inline, flex, grid, tables, positioning, scrolling; text through `ITextMeasurer`) and, in `Painting`, the display list a host draws. `src/Darkraise/Layout/README.md`.
- **Scripting/** (namespace `Darkraise.Scripting`) - the web renderer's JavaScript engine (BCL only): `ScriptEngine` (`Evaluate`, `RunMicrotasks`, `StoppedBy`), `ScriptEngineOptions` (limits, clock, console), `ScriptResult`, `JsValue`, `ScriptLimits` (`TaskTimeout`, `MaxCallDepth`, `MaxTaskAllocation`, `MaxLiveBytes`), `ScriptError`; the internal front end in `Scripting/Parsing` (`ScriptParser.Parse`: lexer, parser, scopes resolved by `ScopeResolver`; `MaxNesting` caps the tree's height, so walks over it are bounded), the bytecode compiler in `Scripting/Compiling` (`Compiler`, `OpCode`, `FunctionTemplate`) and the values and stack machine in `Scripting/Runtime` (`Realm`, `Interpreter`, `JsObject`, `JsArray`, `ScriptFunction`, `NativeFunction`, `Operations`; memory counted by `Heap`: a built-in that loops over a script's data calls `Heap.Step`, and one that makes a string `Heap.Allocate`). `src/Darkraise/Scripting/README.md`.
- **Web/** (namespace `Darkraise.Web`) - the page runtime of the web renderer: `WebPage` (loading, input, selection, form fields, zoom, `Report`), `WebImageStore`, `LocalResourceLoader` (local files and `data:` only, never the network), the SVG sanitizer, and `ManualWebHost` for tests. One owner thread (`IWebHost`). `src/Darkraise/Web/README.md`.
- Common utilities: `ActionResult<T>`, `OperationResult`, `PaginationData`, `PaginationParams`, `PaginationResult<T>`, `DebounceDispatcher`, `PauseToken`/`PauseTokenSource`, `InterruptionToken`/`InterruptionTokenSource`, `DarkraisePropertyChangedBase`, `IBuilder<T>`, `Reporter`, `ProgressStatus`, `Constants` (shared `JsonSerializerOptions`)

## Namespace Conventions

Namespaces follow folder structure. Root: `Darkraise`. Key sub-namespaces:
`DependencyInjection`, `DataProvider` (`.Repository`, `.Interceptor`), `Entities` (`.Tracking`), `Extensions`, `Helpers`, `Logging`, `Business` (`.Cqrs`, `.Actions`, `.Audit`), `Configurations`, `Settings`, `Modules`, `Mvvm` (`.Attributes`), `Dialogs`, `Mailing`, `Translation`, `Text` (`.Ini`, `.Structured`, `.Html`+sub, `.Fonts`+sub, `.Unicode`, `.Shaping`+sub), `Documents.Epub`, `IO`, `Audio` (`.Wav`, `.Vorbis`), `Imaging` (`.Codecs`+sub, `.Pixels`, `.Svg`, +sub), `Models` (`.Gltf`, `.Wavefront`, `.Fbx`, `.Rendering`, `.Comparing`, `.Building`, `.Painting`, `.Rigging`, `.Polygons`, `.Inspection`), `Assets`, `Git` (`.Execution`, `.Layout`, `.Refs`, `.Log`, `.Graph`, `.Objects`, `.Watching`, `.Diff`, `.Blame`, `.Trees`, `.Listing`, `.State`, `.Scanning`, `.Status`, `.Staging`, `.Commits`, `.Remotes`, `.Credentials`, `.Errors`, `.Writing`, `.Branching`, `.Stash`, `.Reflog`, `.Editing`, `.Rebase`, `.Conflicts`, `.Bisect`, `.Undo`, `.Worktrees`, `.Submodules`, `.Lfs`, `.Signing`, `.Flow`, `.Cleaning`, `.Archiving`, `.Patches`, `.Config`, `.Maintenance`), `Net` (`.Http`+sub, `.JsonRpc`, `.Mcp`, `.Sse`, `.Routing`, `.Watching`, `.ProxyProviders`), `Telegram` (+sub), `Jobs` (`.Cron`, `.Storage` (`.Database`), `.Server`, `.Client`), `RateLimitation`, `Games.SpaceRanger` (+sub), `Data` (`.Drivers` (`.Pooling`, `.Postgres`+sub, `.MySql`+sub, `.SqlServer`+sub, `.Sqlite`+sub), `.Sql`, `.Metadata` (`.Builders`), `.ChangeTracking`, `.Providers` (`.Postgres`, `.MySql`, `.SqlServer`), `.Query`; planned: `.Migrations` and the SQLite provider), `Remote` (`.Cryptography`, `.Connections`, `.Ssh` (`.Transport`, `.Keys`, `.KnownHosts`, `.Agent`, `.Authentication`, `.Channels`, `.Forwarding`, `.Configuration`), `.Sftp`, `.Telnet`).

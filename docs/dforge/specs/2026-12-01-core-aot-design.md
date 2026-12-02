# Core NativeAOT — design

**Execution strategy:** sequential — inline execution
**Depth:** full — risk

## Decisions

1. **Next testing epic, scope.** Asked which tests the next epic moves off xUnit. Answer: **"Rest of portable core
   (Recommended)"**: Games/SpaceRanger, Git, Jobs, Net, Documents, Settings, DependencyInjection, Mailing, Crawling,
   Mvvm, Telegram and the small folders move into `Darkraise.Core.Tests`; Imaging, Data, Testing and Aot stay on xUnit.
   Ruling while scoping: `Games/DontStarve` (LFS corpus, changed by the media programme this week) and `Benchmarks`
   stay with Imaging. Register row 7.
2. **Process.** Answer: **"Full dforge flow (Recommended)"**.
3. **Where reflection-dependent tests go.** The owner answered with a question: **"Can we rewrite Jobs, Net, Settings,
   Configuration, Extensions and Business API to be fully NAtiveAOT?"** Assessed feasible, except assembly scanning and
   string-path reflection over `object`.
4. **Sequencing.** Answer: **"AOT epic first (Recommended)"**: this epic makes the six modules NativeAOT-safe; the
   migration (register row 7) follows and puts every moved test in the NativeAOT host.
5. **Worktree.** Answer: **"This testing worktree"**. The epic runs in `../darkraise-framework-testing` on
   `feat/core-aot`.
6. **Replace or keep.** Answer: **"Replace them (Recommended)"**: each reflection path is removed in the change that
   adds its AOT-safe form, no compatibility shims; the obsolete `IniConfigFileProvider`, `ApplicationSettings<T>` and
   `AddApplicationSettings` are deleted, and the unused `ObjectExtensions.GetPropertyValue`/`SetPropertyValue` too.
7. **Assembly scanning.** Answer: **"Explicit registration only (Recommended)"**: the scanning overloads are deleted,
   callers list their handlers, actions and jobs (Win32UI's `RunAot`/`ConfigureAot` precedent), no new project; the
   `Darkraise.Api` scans go too.
8. **JSON type metadata.** Answer: **"Resolver in options (Recommended)"**: as `SettingsStore` does, an options object
   takes an `IJsonTypeInfoResolver` once and generic call sites keep their signatures; a type missing from the context
   fails at run time with a message naming it.
9. **`GetLoadableTypes` (A13, spec review).** Answer: **"Move out of core (Recommended)"**: an internal helper in
   `Darkraise.Win32UI` and `Darkraise.WpfEx`; core keeps no marked member.
10. **`FormUrlEncodedSerializer` (A14, spec review).** Answer: **"Delete it (Recommended)"**.
11. **`Text/Ini/IniFileSerializer` IL2072 (spec review).** Answer: **"Fix in this epic"**, over the recommended
    deferred register row. Register row 8.
12. **How the INI mapper is fixed (spec review).** Answer: **"Delete both generics (Recommended)"**: `Serialize<T>` and
    `Deserialize<T>` are removed, as decision 6 removed the unused `ObjectExtensions` reflection; `IniParser` and
    `Serialize(IniFile)` stay.

Early CI: none

Worktree: in-place

Finish: keep

## 1. Goal

After this epic, no public member of core's Jobs, Net, Settings, Configurations, Extensions and Business modules
needs reflection that NativeAOT cannot serve: no member of `src/Darkraise` carries `RequiresUnreferencedCode` or
`RequiresDynamicCode`, no trimming or AOT warning is suppressed outside the one shared JSON helper (the INI mapper's
IL2072 included, decision 11), and `darkraise-aot` exercises each module natively on every push. A consumer whose
runtime has reflection enabled (`JsonSerializer.IsReflectionEnabledByDefault`, true under the JIT unless the project
sets `PublishAot` or `JsonSerializerIsReflectionEnabledByDefault=false`) and supplies no JSON context keeps today's
reflection-based JSON behaviour. Outside `Net/Http`, the Net module (`Routing`, `Watching`, `ProxyProviders`, the root
files) and `Business/Audit` carry no mark today, are not changed and get no native check, because their code needs the
network or a data provider.

Not in scope:

- Moving tests off xUnit (register row 7, the next epic). This epic's tests stay in `Darkraise.Tests`.
- Win32UI's and WpfEx's reflective bootstrap (`Run()`, `ViewLocator`, `DataTemplateBinder`, `ViewModelDetector`,
  `ScriptScanner`): JIT-only paths beside Win32UI's existing `RunAot`.
- A source generator for registration (decision 7).

## 2. What exists

- `src/Darkraise` is `IsAotCompatible`; the trim and AOT analyzers run with warnings as errors. Members marked
  `RequiresUnreferencedCode`/`RequiresDynamicCode` today, all in the six modules:
  - **Business:** `Dispatcher.Query`/`Execute`/`Execute<TResult>` build `IQueryHandler<,>`/`ICommandHandler<>`/
    `ICommandHandler<,>` with `MakeGenericType` and call `Handle` through `MethodInfo.Invoke`;
    `CqrsRegistration.AddCqrs(Assembly)`/`AddCqrs()` and `BusinessActionsRegistration.AddBusinessActions<TContext>(...)`
    scan assemblies. `AddQueryHandler<THandler>`, `AddCommandHandler<THandler>` and `AddBusinessAction<TAction>` already
    register explicitly with `DynamicallyAccessedMembers` annotations.
  - **Jobs:** `JobClient.EnqueueAsync`/`ScheduleAsync`/`AddRecurringAsync`/`ContinueWithAsync<TJob, TArgs>` serialize
    arguments with reflection-based JSON; `JobTypeResolver` resolves stored names (`"<FullName>, <AssemblyName>"`, or a
    legacy assembly-qualified name with `Version=`) through `Type.GetType`; `JobExecutor` deserializes arguments to the
    resolved type and calls `IJob<TArgs>.ExecuteAsync` through `MethodInfo.Invoke`; `JobWorker`, `JobServer.StartAsync`,
    `RecurringJobScheduler` and `JobClient.TriggerRecurringAsync` inherit the marks; `JobsBuilder.AddJobs(Assembly)`
    scans. `JobsBuilder.AddJob<TJob>()` registers explicitly.
  - **Net:** `IContentSerializer`, `JsonContentSerializer` and `FormUrlEncodedSerializer` (generic methods);
    `RestClient.ExecuteAsync<T>`, `RestRequestBuilder.WithJsonBody<T>`/`ExecuteAsync<T>`. `RestClient` uses
    `JsonContentSerializer` directly; nothing in this repository, darkhold or darkcloud uses `IContentSerializer` or
    `FormUrlEncodedSerializer` (`rg`, 2026-12-01).
  - **Configurations:** `IConfigFileProvider` methods, `JsonConfigFileProvider`, `AppConfig<T>`, and the obsolete,
    unimplemented `IniConfigFileProvider`.
  - **Extensions:** `HttpClientExtensions.GetAsync`/`PostAsync` (4, no caller found), `ObjectExtensions.GetPropertyValue`/
    `SetPropertyValue` (no caller found), `AssemblyExtensions.GetLoadableTypes` (callers: Win32UI 5, WpfEx 2,
    Darkraise.Api 2).
  - **Settings:** the obsolete `ApplicationSettings<T>` and `AddApplicationSettings` overloads; `SettingsStore` is
    AOT-safe through `SettingsOptions.TypeInfoResolver`, with an IL2026/IL3050 suppression on `BuildJsonOptions`, whose
    reflection branch runs only while `JsonSerializer.IsReflectionEnabledByDefault` is true.
- Outside the six modules, `Text/Ini/IniFileSerializer.Deserialize<T>` carries the one other trim suppression in core
  (IL2072: nested section objects are created from `PropertyInfo.PropertyType`, which trimming may strip);
  `Serialize<T>` reflects over an annotated `T`. Neither generic has a caller or a test in this repository, darkhold or
  darkcloud; `GitConfigFile` and `IniFileExtensions.WriteTo` use only `IniParser` and `Serialize(IniFile)` (`rg`,
  2026-12-01).
- The interfaces carry the same marks as their implementations: `IDispatcher` (6), `IAppConfig` (4),
  `IRestClient.ExecuteAsync<T>`, `IJobClient` (11) and `IJobServer` (2); each loses them with its implementation.
- `IServiceRegistry` is write-only; its one implementation, `ServiceContainer`, is also the `IServiceResolver`.
  `AddJobs` returns a new `JobsBuilder` on each call (`Jobs/JobsRegistration.cs`).
- darkhold, a consumer, registers its two typed jobs with plain `Register(typeof(LibraryScanJob), …)`
  (`darkhold/src/Darkhold.Server/Program.cs`), enqueues them with `EnqueueAsync<LibraryScanJob, LibraryScanArgs>` and
  adds a recurring scan; today `JobExecutor` finds any DI-registered job type through `Type.GetType`.
- `TelegramBotClient` builds two `RestClient`s with no resolver and calls only the non-generic `ExecuteAsync`, so it
  runs natively today.
- `RestClient` builds its own `HttpClientHandler`; its only other constructor is internal and takes a `TimeProvider`.
- `CHANGELOG.md` records consumer-facing changes.
- Source-generated contexts already in core: `TelegramJsonContext`, `JobStorageJsonContext`, `ProxyJsonContext`,
  `NotionJsonContext` and the imaging contexts.
- `Darkraise.Api` (ASP.NET Core, MS DI) scans in `CqrsExtensions.AddCqrs` and `BusinessExtensions.AddBusinessActions`
  and builds `new Dispatcher(new ApiServiceProviderAdapter(sp))`.
- `darkraise-aot` (`tests/Darkraise.AotTests`) proves programme modules natively: one `Modules/<Name>Checks.cs` per
  module, `ModuleGuardTests` requires a check per documented module folder, and both workflows pin
  `--minimum-expected-checks` to `CheckRegistry.All.Count` (`AotWorkflowTests`). A check reads no repository file, uses
  no network and writes only under `CheckContext.CreateTempDirectory()`.
- No test covers `Dispatcher` or the business-action registration today.

## 3. Design

### 3.1 One JSON rule

A new internal static class in core (`Darkraise.Serialization.JsonResolution`, `src/Darkraise/Serialization/`) holds
the rule `SettingsStore` uses, so every module applies it the same way:

- `JsonSerializerOptions Create(JsonSerializerOptions template, IJsonTypeInfoResolver? resolver)` copies `template`
  and sets its resolver: when `JsonSerializer.IsReflectionEnabledByDefault` is true, the chain is `resolver`, then the
  template's own resolver, then a `DefaultJsonTypeInfoResolver`; otherwise `resolver`, then the template's own resolver,
  and nothing else. An empty chain becomes `JsonTypeInfoResolver.Combine()` (a resolver that lists nothing), so the
  options always become read-only without error and a missing type fails at the generic call that needs it, never when
  a client is constructed. The result is made read-only and cached per (template, resolver) pair
  (`ConditionalWeakTable` keyed by the template), so repeated calls reuse one instance and its metadata cache. Both
  levels of the cache are weak (template, then resolver), so a resolver built per client does not stay alive under
  `Constants.DefaultSerializerOptions`. A change to a template after its first `Create` is not seen.
- `JsonTypeInfo<T> For<T>(JsonSerializerOptions options)` returns `(JsonTypeInfo<T>)options.GetTypeInfo(typeof(T))`.

`Create` carries the only IL2026/IL3050 suppression in core, with the justification `SettingsStore` uses today.
`Create` takes a third parameter, `bool enumsAsStrings = false`: when reflection is enabled and it is set, the copy also
gets `new JsonStringEnumConverter()`, and the flag is part of the cache key. `SettingsStore` passes one static template
(`WriteIndented`, camelCase) and `enumsAsStrings: true`, and keeps no suppression.
Every serialize or deserialize in the six modules goes through `For<T>` and the `JsonTypeInfo<T>` overloads of
`JsonSerializer`. Under NativeAOT a type the resolver does not list throws `NotSupportedException` from
`System.Text.Json` naming the type and the resolver; nothing catches it to fall back.

### 3.2 Net

- `RestClientOptions` gains `IJsonTypeInfoResolver? TypeInfoResolver`. `RestClient` builds its effective options once,
  `JsonResolution.Create(Options.JsonSerializerOptions ?? Constants.DefaultSerializerOptions, Options.TypeInfoResolver)`.
- `JsonContentSerializer(JsonSerializerOptions? options = null, IJsonTypeInfoResolver? resolver = null)`;
  `IContentSerializer` and `JsonContentSerializer` keep their method signatures and lose their marks.
  `RestRequestBuilder.WithJsonBody<T>(T body, JsonSerializerOptions? options = null)` resolves a per-call `options`
  with the client's resolver; with no per-call `options`, it uses the client's effective options.
- `RestClient` gains an internal constructor `(RestClientOptions?, TimeProvider, HttpMessageHandler)` that the native
  check uses; the public constructors keep building their own `HttpClientHandler`.
- `RestClient.ExecuteAsync<T>` keeps turning a `JsonException` into a failed `RestResponse<T>`; a type missing from the
  resolver throws `NotSupportedException`, a configuration error its XML documentation states.
- `FormUrlEncodedSerializer` is deleted (decision 10): unused, its `Deserialize` throws, and its property reflection
  over an unannotated `T` cannot pass through `IContentSerializer`.

### 3.3 Configurations

`JsonConfigFileProvider(IJsonTypeInfoResolver? resolver = null)` resolves through `Constants.ConfigSerializerOptions`
and the resolver; `IConfigFileProvider` and `AppConfig<T>` keep their signatures and lose their marks.
`IniConfigFileProvider` is deleted.

### 3.4 Extensions and the INI mapper

- `IniFileSerializer.Serialize<T>` and `Deserialize<T>` are deleted with their suppression (decision 12); the class
  keeps its constructor and `Serialize(IniFile)`, and `IniParser` is unchanged.
- `HttpClientExtensions.GetAsync`/`PostAsync` keep their signatures: `options ?? Constants.DefaultSerializerOptions`
  goes through `JsonResolution.Create(…, null)`, so an AOT caller passes options whose resolver lists its types.
- `ObjectExtensions.GetPropertyValue`/`SetPropertyValue` are deleted.
- `AssemblyExtensions.GetLoadableTypes` moves out of core into an internal helper in each of `Darkraise.Win32UI` and
  `Darkraise.WpfEx`, its only callers once the scans are gone (decision 9). `GetLocation` stays;
  `HasClosedGenericBase`, whose only callers are the deleted scans, is deleted with them.

### 3.5 Settings

`ApplicationSettings<T>`, `ApplicationSettingsRegistration` (every `AddApplicationSettings` overload) and their tests
are deleted. `IApplicationSettings<T>`, `SettingsStore` and `AddSettings`/`AddSettingsSection<T>` stay.
`Darkraise.WpfEx.DarkraiseApplication`'s exit handler saves `Container.GetService<SettingsStore>()?.Save()` in place of
the non-generic `IApplicationSettings`, which only the deleted overloads registered. The non-generic interface stays as
the base of `IApplicationSettings<T>`.

### 3.6 Business

- A public sealed `CqrsHandlerMap` holds three tables, one per kind (query, command, command with result), each keyed
  by (request runtime type, result type, `void` for a plain command), so one request type may implement several request
  interfaces with a handler for each. A value is a typed invoker created when its handler is registered:
  `Func<IServiceResolver, IQuery<TResult>, CancellationToken, Task<TResult>>` for a query, and the command forms
  likewise, each stored as `object` and cast back at dispatch with the call's own `TResult`. Its public members are a
  parameterless constructor and `AddQueryHandler<TQuery, TResult, THandler>()`, `AddCommandHandler<TCommand, THandler>()`
  and `AddCommandHandler<TCommand, TResult, THandler>()`, each recording the invoker and `typeof(THandler)` (for the
  same-handler no-op and the different-handler throw); lookup is internal. Core's extensions and the Api's both call
  them. It is a new public type, so gate 8 applies: `src/Darkraise/Business/Cqrs/.editorconfig` makes CS1591 an error
  and that folder's undocumented public members are documented.
- One map per container: the registration extensions read the existing map through the registry's `IServiceResolver`
  (`ServiceContainer` is both) and register a new one with `RegisterInstance` only when there is none; a registry that
  is not an `IServiceResolver` gets `NotSupportedException`. Two containers never share a map.
- Registration states the request and result types: `AddQueryHandler<TQuery, TResult, THandler>()`,
  `AddCommandHandler<TCommand, THandler>()` and `AddCommandHandler<TCommand, TResult, THandler>()`, `THandler`
  constrained to the handler interface. They register the handler as today and add its invoker. Registering the same
  handler again is a no-op, as today; registering a different handler for a request type that already has one throws
  `InvalidOperationException` naming both. The three keep the `ServiceLifetime lifetime = ServiceLifetime.Scoped`
  parameter of the methods they replace.
  `AddQueryHandler<THandler>()`, `AddCommandHandler<THandler>()` and both `AddCqrs` overloads are deleted.
- `Dispatcher(IServiceResolver resolver, CqrsHandlerMap handlers, ISimpleLogger? logger = null)` looks up
  `request.GetType()`; a missing entry throws `InvalidOperationException("No handler registered for query type X")`
  (command: "command type X") as today. The handler is resolved per call, so its lifetime is unchanged, and its own
  exception reaches the caller unwrapped, with today's log lines. A handler that is only in the container (plain
  `Register`, or `AddScoped<IQueryHandler<…>, …>()`), which `Dispatcher` resolves today, is no longer dispatched; the
  missing-entry message keeps today's text and ends with `; register it with AddQueryHandler` (or `AddCommandHandler`).
- `AddBusinessAction<TAction>()` stays; both `AddBusinessActions<TContext>` overloads are deleted.
- `Darkraise.Api`: `AddCqrs` and `AddBusinessActions` on `DarkraiseApiBuilder` are deleted; `AddQueryHandler`,
  `AddCommandHandler` (both forms) are added with the core's type parameters, registering into MS DI and into a
  `CqrsHandlerMap` singleton the dispatcher factory passes in: the extensions take the map from the `CqrsHandlerMap`
  instance descriptor in `builder.Services` and add one when absent, handler services go in with `TryAdd` as the deleted
  scan did, and the dispatcher factory becomes
  `sp => new Dispatcher(new ApiServiceProviderAdapter(sp), sp.GetRequiredService<CqrsHandlerMap>())`. `AddBusinessAction<TAction>` stays and, like core's,
  registers the action under its `IBusinessAction` sub-interfaces (`DynamicallyAccessedMembers(PublicConstructors |
  Interfaces)`), which only the deleted scan did on the Api side.

### 3.7 Jobs

- An internal `JobRegistry` maps a stored job name to an entry: the job `Type` (annotated `PublicConstructors |
  Interfaces`, for DI resolution and `JobAttributeReader`), its stored name (built exactly as
  `JobTypeResolver.BuildTypeName` does today), the arguments' stored name, and an invoker
  `Func<IJob, string?, JobContext, CancellationToken, Task>`. For a typed job the invoker deserializes non-null
  arguments with `JsonTypeInfo<TArgs>` and calls `IJob<TArgs>.ExecuteAsync`.
- Names are compared in normalised form: every `, Version=…, Culture=…, PublicKeyToken=…` run is removed wherever it
  stands, inside a generic type's brackets included. The registry is keyed by the normalised registered name, lookup
  normalises the stored job name, and the stored arguments name is compared normalised. The executor decides in this
  order: no entry, the unregistered path; an untyped entry, or stored arguments that are null or the JSON `null`, or a
  null stored arguments name, the untyped `ExecuteAsync` as today; a typed entry whose normalised stored arguments name
  differs from the entry's, the execution fails naming both (today it ran the untyped method when the name did not
  resolve); otherwise the typed method.
- One registry per container, found and created as `CqrsHandlerMap` is (§3.6); a second `AddJobs` call reuses it, so
  `AddJob` entries made before it stay.
- `JobsBuilder.AddJob<TJob>()` registers an untyped job; when `TJob` implements `IJob<>` it throws
  `InvalidOperationException` naming `AddJob<TJob, TArgs>()` (an `Interfaces`-annotated check, trim-safe).
  `AddJob<TJob, TArgs>()` (`TJob : class, IJob<TArgs>`) registers a typed job. `AddJobs(Assembly)` is deleted. A second
  `AddJob` call with the same type parameters is a no-op, as today; the same `TJob` with another `TArgs` throws
  `InvalidOperationException` naming both.
- `JobClient` and `JobServer` each gain an internal constructor that takes the `JobRegistry`; the `AddJobs` factories
  use them. The public constructors stay. A `JobClient` built with the public constructor has no registry and enqueues
  unchecked: that is the only 'no registry' case. A container that called `AddJobs` always has a registry, so a
  container that only enqueues also registers the job types it enqueues. A `JobServer` built with the public
  constructor reads the registry from a scope of its `IServiceScopeFactory` at `StartAsync`, and with none treats every
  job as unregistered.
- A job type with no entry is made loud where it can be, so a consumer that registered jobs with plain `Register`, as
  darkhold does, finds out at once instead of losing queued work:
  - `EnqueueAsync`, `ScheduleAsync`, `AddRecurringAsync` and `ContinueWithAsync` throw `InvalidOperationException`
    naming the type and `AddJob` when the client's registry has no entry for `TJob`;
  - `JobServer.StartAsync` starts a background task after the workers and returns as today. The task pages
    `GetJobsByStateAsync` over Enqueued, Scheduled, AwaitingParent and Failed records that have a `NextRetryAt`, reads
    `GetAllRecurringJobsAsync`, and logs one Error per distinct stored job name that has no entry. A storage error in
    the scan is logged and does not stop the server;
  - the executor fails such a job with `Cannot resolve job type: X; register it with AddJob` and does not retry it,
    since a retry in the same process cannot succeed; `RequeueAsync` runs it again once the type is registered. The
    record goes to Failed with `NextRetryAt` null and `RetryCount` unchanged, and its continuations fail as for any
    permanent failure; `RequeueAsync` on the parent does not restore them. Every server that shares a store must
    therefore register every job type stored in it: a server that claims a job it has no entry for fails it at once,
    where today it consumed one retry;
  - the recurring scheduler logs that Error once per recurring id per process and does not enqueue;
    `TriggerRecurringAsync` throws `InvalidOperationException` with the same text.
- `JobsOptions` gains `IJsonTypeInfoResolver? TypeInfoResolver`; `JobClient` serializes arguments and `JobExecutor`
  deserializes them through `JsonResolution` over `Constants.DefaultSerializerOptions` and that resolver. Stored records
  keep their format, so files and EF Core rows written before the change run unchanged. A missing arguments type throws
  from the enqueue call; at execution it fails the job with that message and follows the retry policy, as any failure
  does.
- `JobExecutor`, `JobWorker`, `JobServer`, `RecurringJobScheduler` and `JobClient.TriggerRecurringAsync` resolve through
  the registry; `JobTypeResolver.ResolveType` is deleted. The timeout wrapper still invokes the typed `ExecuteAsync`
  inside it (the CLAUDE.md rule).

### 3.8 Documentation

`CLAUDE.md`'s "Assembly scanning" bullet becomes "Explicit registration" (every handler, action and job is registered
by its type; nothing scans), and its CQRS, Business Actions, Background Jobs, Application Settings and Configurations
text follows the new signatures, with the caveat that a `PublishAot` project needs a context even under the JIT;
`src/Darkraise/README.md` likewise. `tests/Darkraise.AotTests/README.md` names the new modules. `CHANGELOG.md` gets one
entry listing each removed member and its replacement (with the changed `Dispatcher` constructor) and each behaviour
change: a different second handler throws, a handler or job that is only in the container is not dispatched or run,
`AddJob<TJob>()` rejects a typed job, enqueueing an unregistered job throws, every server sharing a job store must
register every job type stored in it, the settings object itself is no longer registered as a service, and a
`{AppName}.config` file is not read by `SettingsStore` (moving it is a manual step). It says that jobs must be
registered with `AddJob<TJob>()` or `AddJob<TJob, TArgs>()`; darkhold is the known consumer that must change (its two `Register(typeof(…Job))` calls), a
change in its own repository that this epic does not make.

### 3.9 Tests

- `darkraise-aot` gets one checks class per module: `BusinessChecks` (a query, a command and a command with result
  through explicit registration, and a missing handler, each check's `Module` `Business/Cqrs`; and one check of
  `Module` `Business/Actions`: `AddBusinessAction<TAction>()` for an action over a stub `IBoundedContext`, resolved from
  a scope by its `IBusinessAction` sub-interface and handled), `JobsChecks` (a typed job enqueued through `IJobClient` and
  run by `JobServer` over `FileJobStorage` in a temp directory), `NetChecks` (a request body and a response through
  `RestClient`'s serializer, no socket), `ExtensionsChecks` (`HttpClientExtensions.GetAsync`/`PostAsync` over an
  `HttpClient` built on a stub `HttpMessageHandler`, no socket), `ConfigurationsChecks` (an `AppConfig<T>` file round trip), `SettingsChecks`
  (a `SettingsStore` section round trip) and, in each JSON-using class, an unlisted type: when
  `JsonSerializer.IsReflectionEnabledByDefault` is false it must throw `NotSupportedException`, and when it is true (the
  core suite runs every check under the JIT, `CheckRegistryTests`) it must round-trip. `NetChecks` also builds a
  `RestClient` with no resolver and runs a non-generic request over the stub handler, and builds a `TelegramBotClient`.
  Each class has its own source-generated context, and its checks' `Module` is its folder (`Jobs`, `Net/Http`,
  `Extensions`, `Configurations`, `Settings`). Both workflows' `--minimum-expected-checks` rise with the count, and
  `CheckRegistryTests.RequiredModules` gains the seven modules.
- A check is a synchronous `Action<CheckContext>`, so it blocks on the module's tasks. `JobsChecks` sets
  `PollingInterval` to at most 50 ms, waits on a completion source the job sets with a 30 second limit, and stops the
  server before it returns.
- `CheckIsolationTests.No_check_reaches_the_file_system_or_the_network` changes: types of `System.Net.Http` and
  `System.Net.Http.Headers`, and `System.Net.HttpStatusCode`, are allowed in `NetChecks` and `ExtensionsChecks` only,
  except `HttpClientHandler` and `SocketsHttpHandler`, which stay rejected everywhere; every other `System.Net*` type
  stays rejected everywhere. The AotTests README rule becomes: a check opens no socket, and an `HttpClient` or
  `RestClient` in a check is built on a stub `HttpMessageHandler`.
- `ModuleGuard` (`tests/Darkraise.Tests/Aot/ModuleGuard.cs`), which today derives module folders from `.editorconfig`
  files that make CS1591 an error, gains a fixed list that is not expanded to subfolders: `Business/Cqrs`,
  `Business/Actions`, `Jobs`, `Net/Http`, `Configurations`, `Extensions`, `Settings`; each is covered as a derived folder
  is, by a check in it or below it, so a missing check fails the guard without a documentation pass over those folders
  (`Business/Cqrs` gets its documentation pass from gate 8, §3.6).
- The Api tests live in `tests/Darkraise.Tests/Api/`, and `Darkraise.Tests.csproj` gains a `ProjectReference` to
  `src/Darkraise.Api/Darkraise.Api.csproj`, so every push builds Darkraise.Api.
- `Darkraise.Tests` (xUnit, reflection on): dispatcher tests (new), typed and untyped job registration, stored-name
  resolution including the legacy form, null and mismatched arguments, unregistered jobs at enqueue, start, execution
  and trigger, duplicate and multi-interface handlers, two containers with different handlers for one query type, the
  Api's `AddBusinessAction` resolving by interface, and the JIT fallback with no resolver for `RestClient`,
  `AppConfig<T>` and job arguments. The Settings and Configurations tests of deleted types are deleted with them.
- A guard test in `Darkraise.Tests` inspects the metadata of the core assembly (`CustomAttributes` of every type and
  member) and fails on any `RequiresUnreferencedCode` or `RequiresDynamicCode` attribute, and on any
  `UnconditionalSuppressMessage` whose check id starts with `IL2` or `IL3` (a trimming or AOT warning) outside
  `JsonResolution.Create`, where only IL2026 and IL3050 are allowed.

## Acceptance

A1. [test, high] `src/Darkraise` builds with zero warnings, and no member of it carries `RequiresUnreferencedCode` or `RequiresDynamicCode`; a guard test fails when one is added.
A2. [test, neg, high] No trimming or AOT warning suppression (check id `IL2*` or `IL3*`) exists in `src/Darkraise` outside the one shared JSON helper, which suppresses only IL2026 and IL3050; the guard test of A1 fails on any other.
A3. [test, high] Published with NativeAOT, `darkraise-aot` dispatches a query, a command and a command with a result through explicitly registered handlers and gets each handler's result; registering the same handler twice is accepted.
A4. [test, high] Published with NativeAOT, `darkraise-aot` enqueues a typed job through `IJobClient`, `JobServer` runs it over `FileJobStorage`, and the job receives its arguments as enqueued.
A5. [test, high] Published with NativeAOT, `darkraise-aot` round-trips an object through `RestClient`'s request body and response serializer, `HttpClientExtensions` over a stub handler, an `AppConfig<T>` file and a `SettingsStore` section, each with a source-generated context.
A6. [test, neg, high] Under NativeAOT a type missing from the supplied resolver fails with `NotSupportedException` naming the type; no path falls back to reflection.
A7. [test, high] Where reflection is enabled (`JsonSerializer.IsReflectionEnabledByDefault`), with no resolver configured, `RestClient`, `AppConfig<T>` and typed job arguments serialize and deserialize as they do today.
A8. [test, neg, high] Dispatching a request with no registered handler throws `InvalidOperationException` naming its type; a handler's exception reaches the caller with its own type, not `TargetInvocationException`; registering a different second handler for one request type throws.
A9. [test, high] A job record whose stored type name is `"<FullName>, <AssemblyName>"`, or a legacy assembly-qualified name with `Version=`, `Culture=` and `PublicKeyToken=`, runs when its job type is registered; a typed job whose stored arguments are null runs its untyped `ExecuteAsync`, and one whose stored arguments name differs from the registered one fails naming both; a typed record whose job and arguments names are both in the legacy form runs typed, and so does one whose arguments type is generic and was stored under another assembly version.
A10. [test, neg, high] For a job type with no registration: enqueueing, scheduling, adding it as recurring or as a continuation throws naming the type and `AddJob`; `JobServer.StartAsync` logs an Error naming each such stored name; an execution fails with that message and is not retried; `TriggerRecurringAsync` throws. `AddJob<TJob>()` on a type implementing `IJob<TArgs>` throws at registration naming `AddJob<TJob, TArgs>()`.
A11. [test, high] `Darkraise.Api`'s `AddQueryHandler` and `AddCommandHandler` on `DarkraiseApiBuilder` dispatch through MS DI with the core `Dispatcher`, and an action registered with its `AddBusinessAction<TAction>` resolves by its `IBusinessAction` sub-interface.
A12. [test, high] `tools/ci-dispatch.sh --expect-step Build --expect-step "Win32UI tests" windows=true` is green on the pushed branch, and `tools/build.sh src/Darkraise.Jobs.EFCore/Darkraise.Jobs.EFCore.csproj` is clean on the dev host.
A13. [test, high] `GetLoadableTypes` leaves core and lives as an internal helper in `Darkraise.Win32UI` and `Darkraise.WpfEx`, so core's Extensions module has no reflection-only member; both projects build clean in A12's Windows dispatch.
A14. [test, high] `FormUrlEncodedSerializer` is deleted.
A15. [test, high] `darkraise-aot`'s check count equals both workflows' `--minimum-expected-checks`, and `ModuleGuardTests` fails while any folder of its fixed list (`Business/Cqrs`, `Business/Actions`, `Jobs`, `Net/Http`, `Configurations`, `Extensions`, `Settings`) has no check in it or below it.
A16. [test, neg, high] Published with NativeAOT, a `RestClient` built with no resolver anywhere constructs and completes a non-generic request over a stub handler, and `new TelegramBotClient(...)` constructs; neither throws for want of a resolver.
A17. [test, high] Two `ServiceContainer`s that register different handlers for one query type each dispatch to their own handler; a second `AddJobs` call keeps the jobs registered before it; one request type implementing two request interfaces dispatches to the handler of each.
A18. [demo, high] `CHANGELOG.md` names every removed public member with its replacement and each behaviour change of §3.6 and §3.7.
A19. [test, high] `IniFileSerializer` has no generic `Serialize<T>` or `Deserialize<T>`, and the existing INI and `GitConfigFile` tests pass unchanged.

## Riskiest assumption

That `JsonSerializerOptions.GetTypeInfo(typeof(T))` over a resolver chain built behind `IsReflectionEnabledByDefault`
compiles with no trim or AOT warning, works natively with a source-generated context, fails loudly for an unlisted type
under NativeAOT, and still falls back to reflection for a plain JIT consumer. Verified 2026-12-01 with a probe app
(`PublishAot`, `IsAotCompatible`, warnings as errors): the publish had no warning; native run: context type
round-tripped, unlisted type `NotSupportedException` naming the type and resolver; plain JIT run
(`-p:PublishAot=false`): reflection enabled, unlisted types serialized. Found on the way: a project with
`PublishAot=true` turns reflection off under the JIT as well, so the next epic's tests in `Darkraise.Core.Tests`
must supply contexts. The no-resolver case of A16 was not part of the probe; its check is the first run.

## Critic findings

Critic round 1 (`dforge:judge-opus`, 2026-12-01): 0 Blocker, 5 High, 7 Medium, 4 Nit; every High fixed in the spec.

- [High, fixed] Unregistered job names failed permanently at run time for consumers like darkhold: §3.7 makes them loud at enqueue, server start, execution (no retry) and trigger; §3.8 adds the CHANGELOG entry and names darkhold; A10.
- [High, fixed] An empty resolver chain could throw when a `RestClient` (and `TelegramBotClient`) is constructed under NativeAOT: §3.1 uses an empty resolver; A16.
- [High, fixed] The unlisted-type checks would fail under the JIT run of every check: §3.9 branches on `IsReflectionEnabledByDefault`.
- [High, fixed] `ModuleGuard` derives modules from CS1591 `.editorconfig` files only: §3.9 adds an explicit folder list; A15.
- [High, fixed] No home for the per-container map and job registry on a write-only `IServiceRegistry`: §3.6 and §3.7 read it through `IServiceResolver`; A17.
- [Medium, fixed] Job registry entry lacked the `Type`; typed job with null or mismatched arguments undefined: §3.7; A9.
- [Medium, fixed] Unknown names in the recurring scheduler and `TriggerRecurringAsync` unstated: §3.7; A10.
- [Medium, fixed] Per-call `Create` discarded the metadata cache: §3.1 caches per (template, resolver).
- [Medium, fixed] One key per request type conflated handler kinds: §3.6 keys by kind, request type and result type; A17.
- [Medium, fixed] Api `AddBusinessAction` lacked interface registration: §3.6; A11.
- [Medium, fixed] No socket-free seam on `RestClient`: §3.2 adds an internal constructor taking a handler.
- [Medium, fixed] JIT fallback promise false for `PublishAot` consumers: §1, A7 and §3.8 narrowed to reflection-enabled runtimes.
- [Nit, fixed] Interfaces missing from the inventory: §2.
- [Nit, fixed] Text-matching guard: §3.9 inspects assembly metadata.
- [Nit, settled] A13 and A14 open: settled at the spec review (decisions 9, 10).
- [Nit, fixed] `ExecuteAsync<T>` throwing on missing metadata: §3.2 documents it.

## Review rulings

Fable spec review round 1 (2026-12-01): 29 rulings, 3 undecided, open 0 Blocker 0 High; every ruling applied.

- 1. Decisions 1, 2, 4, 5 stand.
- 2. Decision 3 stands; §1 reworded (no member needs reflection NativeAOT cannot serve) and the unmarked Net and Business/Audit folders named.
- 3. Decision 6 honoured; ApplicationSettings consequences per ruling 21.
- 4. Decision 7 honoured; CQRS consequence per ruling 16.
- 5. Decision 8 honoured; constructor resolvers stand.
- 6. Critic High 1 fixed; refined by rulings 18-20.
- 7. Critic High 2 stands; riskiest-assumption note that A16's no-resolver case is first proven by its check.
- 8. Critic High 3 stands.
- 9. Critic High 4 not fixed in round 0; ruling 13.
- 10. Critic High 5 stands for ServiceContainer; gaps per rulings 17-18.
- 11. Critic Mediums and Nits stand except those refined by rulings 12, 14, 15, 26.
- 12. Job and arguments names compared normalised (every Version/Culture/PublicKeyToken run removed); executor decision order stated; A9 extended.
- 13. ModuleGuard fixed list of seven folders, not expanded; each check's Module stated; a Business/Actions check added; RequiredModules gains the seven; A15 reworded.
- 14. Create takes enumsAsStrings; SettingsStore keeps no suppression.
- 15. CheckIsolationTests allows System.Net.Http types in NetChecks and ExtensionsChecks only, never HttpClientHandler or SocketsHttpHandler.
- 16. Container-only CQRS handlers are no longer dispatched; message hints AddQueryHandler/AddCommandHandler; CHANGELOG says so.
- 17. CqrsHandlerMap public members, kept lifetime parameter, Api wiring through the instance descriptor, gate 8 editorconfig for Business/Cqrs.
- 18. JobClient and JobServer internal constructors take the registry; public constructors keep the unchecked and scope-read behaviour.
- 19. Start scan runs as a background task over pages of the pending states and recurring records; storage errors are logged.
- 20. Unregistered job at execution: Failed, NextRetryAt null, RetryCount unchanged, continuations fail; every server on a store registers every stored type.
- 21. WpfEx exit handler saves SettingsStore; CHANGELOG notes the lost registrations and the config file.
- 22. Api tests in tests/Darkraise.Tests/Api with a ProjectReference; A12 checked by the windows dispatch and the Jobs.EFCore build.
- 23. Same AddJob twice is a no-op; same TJob with another TArgs throws.
- 24. CHANGELOG lists behaviour changes; A18 added.
- 25. JobsChecks mechanics: polling at most 50 ms, 30 second limit, server stopped.
- 26. Cache weak at both levels; WithJsonBody with no options uses the client's options.
- 27. HasClosedGenericBase deleted with the scans.
- 28. A missing arguments type throws at enqueue and fails the job at execution under the retry policy.
- 29. A9, A11, A12, A15 changed by rulings 12, 22, 13; the rest checkable as written.

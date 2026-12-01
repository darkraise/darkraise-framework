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

Worktree: in-place

Finish: keep

## 1. Goal

After this epic, every public member of core's Jobs, Net, Settings, Configurations, Extensions and Business modules
works in a NativeAOT build: no member of `src/Darkraise` carries `RequiresUnreferencedCode` or `RequiresDynamicCode`
(one exception is asked in A13), and `darkraise-aot` exercises each module natively on every push. A consumer whose
runtime has reflection enabled (`JsonSerializer.IsReflectionEnabledByDefault`, true under the JIT unless the project
sets `PublishAot` or `JsonSerializerIsReflectionEnabledByDefault=false`) and supplies no JSON context keeps today's
reflection-based JSON behaviour.

Not in scope:

- Moving tests off xUnit (register row 7, the next epic). This epic's tests stay in `Darkraise.Tests`.
- Win32UI's and WpfEx's reflective bootstrap (`Run()`, `ViewLocator`, `DataTemplateBinder`, `ViewModelDetector`,
  `ScriptScanner`): JIT-only paths beside Win32UI's existing `RunAot`.
- `Text/Ini/IniFileSerializer`, whose IL2072 suppression lets trimming remove nested section types a consumer does not
  preserve; it is outside the six modules (asked at the spec review whether to register it).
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
  (`ConditionalWeakTable` keyed by the template), so repeated calls reuse one instance and its metadata cache.
- `JsonTypeInfo<T> For<T>(JsonSerializerOptions options)` returns `(JsonTypeInfo<T>)options.GetTypeInfo(typeof(T))`.

`Create` carries the only IL2026/IL3050 suppression in core, with the justification `SettingsStore` uses today.
`SettingsStore.BuildJsonOptions` calls it and loses its own suppression; its enum-as-string converter stays its own.
Every serialize or deserialize in the six modules goes through `For<T>` and the `JsonTypeInfo<T>` overloads of
`JsonSerializer`. Under NativeAOT a type the resolver does not list throws `NotSupportedException` from
`System.Text.Json` naming the type and the resolver; nothing catches it to fall back.

### 3.2 Net

- `RestClientOptions` gains `IJsonTypeInfoResolver? TypeInfoResolver`. `RestClient` builds its effective options once,
  `JsonResolution.Create(Options.JsonSerializerOptions ?? Constants.DefaultSerializerOptions, Options.TypeInfoResolver)`.
- `JsonContentSerializer(JsonSerializerOptions? options = null, IJsonTypeInfoResolver? resolver = null)`;
  `IContentSerializer` and `JsonContentSerializer` keep their method signatures and lose their marks.
  `RestRequestBuilder.WithJsonBody<T>(T body, JsonSerializerOptions? options = null)` resolves a per-call `options`
  with the client's resolver.
- `RestClient` gains an internal constructor `(RestClientOptions?, TimeProvider, HttpMessageHandler)` that the native
  check uses; the public constructors keep building their own `HttpClientHandler`.
- `RestClient.ExecuteAsync<T>` keeps turning a `JsonException` into a failed `RestResponse<T>`; a type missing from the
  resolver throws `NotSupportedException`, a configuration error its XML documentation states.
- `FormUrlEncodedSerializer` is deleted (asked in A14): unused, its `Deserialize` throws, and its property reflection
  over an unannotated `T` cannot pass through `IContentSerializer`.

### 3.3 Configurations

`JsonConfigFileProvider(IJsonTypeInfoResolver? resolver = null)` resolves through `Constants.ConfigSerializerOptions`
and the resolver; `IConfigFileProvider` and `AppConfig<T>` keep their signatures and lose their marks.
`IniConfigFileProvider` is deleted.

### 3.4 Extensions

- `HttpClientExtensions.GetAsync`/`PostAsync` keep their signatures: `options ?? Constants.DefaultSerializerOptions`
  goes through `JsonResolution.Create(…, null)`, so an AOT caller passes options whose resolver lists its types.
- `ObjectExtensions.GetPropertyValue`/`SetPropertyValue` are deleted.
- `AssemblyExtensions.GetLoadableTypes` moves out of core into an internal helper in each of `Darkraise.Win32UI` and
  `Darkraise.WpfEx`, its only callers once the scans are gone (asked in A13). `HasClosedGenericBase` and `GetLocation`
  stay.

### 3.5 Settings

`ApplicationSettings<T>`, `ApplicationSettingsRegistration` (every `AddApplicationSettings` overload) and their tests
are deleted. `IApplicationSettings<T>`, `SettingsStore` and `AddSettings`/`AddSettingsSection<T>` stay.

### 3.6 Business

- A public sealed `CqrsHandlerMap` holds three tables, one per kind (query, command, command with result), each keyed
  by (request runtime type, result type, `void` for a plain command), so one request type may implement several request
  interfaces with a handler for each. A value is a typed invoker created when its handler is registered:
  `Func<IServiceResolver, IQuery<TResult>, CancellationToken, Task<TResult>>` for a query, and the command forms
  likewise, each stored as `object` and cast back at dispatch with the call's own `TResult`.
- One map per container: the registration extensions read the existing map through the registry's `IServiceResolver`
  (`ServiceContainer` is both) and register a new one with `RegisterInstance` only when there is none; a registry that
  is not an `IServiceResolver` gets `NotSupportedException`. Two containers never share a map.
- Registration states the request and result types: `AddQueryHandler<TQuery, TResult, THandler>()`,
  `AddCommandHandler<TCommand, THandler>()` and `AddCommandHandler<TCommand, TResult, THandler>()`, `THandler`
  constrained to the handler interface. They register the handler as today and add its invoker. Registering the same
  handler again is a no-op, as today; registering a different handler for a request type that already has one throws
  `InvalidOperationException` naming both.
  `AddQueryHandler<THandler>()`, `AddCommandHandler<THandler>()` and both `AddCqrs` overloads are deleted.
- `Dispatcher(IServiceResolver resolver, CqrsHandlerMap handlers, ISimpleLogger? logger = null)` looks up
  `request.GetType()`; a missing entry throws `InvalidOperationException("No handler registered for query type X")`
  (command: "command type X") as today. The handler is resolved per call, so its lifetime is unchanged, and its own
  exception reaches the caller unwrapped, with today's log lines.
- `AddBusinessAction<TAction>()` stays; both `AddBusinessActions<TContext>` overloads are deleted.
- `Darkraise.Api`: `AddCqrs` and `AddBusinessActions` on `DarkraiseApiBuilder` are deleted; `AddQueryHandler`,
  `AddCommandHandler` (both forms) are added with the core's type parameters, registering into MS DI and into a
  `CqrsHandlerMap` singleton the dispatcher factory passes in. `AddBusinessAction<TAction>` stays and, like core's,
  registers the action under its `IBusinessAction` sub-interfaces (`DynamicallyAccessedMembers(PublicConstructors |
  Interfaces)`), which only the deleted scan did on the Api side.

### 3.7 Jobs

- An internal `JobRegistry` maps a stored job name to an entry: the job `Type` (annotated `PublicConstructors |
  Interfaces`, for DI resolution and `JobAttributeReader`), its stored name (built exactly as
  `JobTypeResolver.BuildTypeName` does today), the arguments' stored name, and an invoker
  `Func<IJob, string?, JobContext, CancellationToken, Task>`. For a typed job the invoker deserializes non-null
  arguments with `JsonTypeInfo<TArgs>` and calls `IJob<TArgs>.ExecuteAsync`; null arguments, or the JSON `null`, call
  the untyped `ExecuteAsync`, as today. A stored arguments name that differs from the entry's fails the execution with a
  message naming both.
- One registry per container, found and created as `CqrsHandlerMap` is (§3.6); a second `AddJobs` call reuses it, so
  `AddJob` entries made before it stay.
- `JobsBuilder.AddJob<TJob>()` registers an untyped job; when `TJob` implements `IJob<>` it throws
  `InvalidOperationException` naming `AddJob<TJob, TArgs>()` (an `Interfaces`-annotated check, trim-safe).
  `AddJob<TJob, TArgs>()` (`TJob : class, IJob<TArgs>`) registers a typed job. `AddJobs(Assembly)` is deleted.
- Lookup takes the stored name as is, then the name cut before `, Version=` (today's legacy rule).
- A job type with no entry is made loud where it can be, so a consumer that registered jobs with plain `Register`, as
  darkhold does, finds out at once instead of losing queued work:
  - `EnqueueAsync`, `ScheduleAsync`, `AddRecurringAsync` and `ContinueWithAsync` throw `InvalidOperationException`
    naming the type and `AddJob` when the container's registry has no entry for `TJob` (when the client runs where no
    registry exists, a client-only process, it enqueues as today);
  - `JobServer.StartAsync` logs one Error per stored job name, among enqueued, scheduled, awaiting-parent and recurring
    records, that has no entry;
  - the executor fails such a job with `Cannot resolve job type: X; register it with AddJob` and does not retry it,
    since a retry in the same process cannot succeed; `RequeueAsync` runs it again once the type is registered;
  - the recurring scheduler logs that Error once per recurring id per process and does not enqueue;
    `TriggerRecurringAsync` throws `InvalidOperationException` with the same text.
- `JobsOptions` gains `IJsonTypeInfoResolver? TypeInfoResolver`; `JobClient` serializes arguments and `JobExecutor`
  deserializes them through `JsonResolution` over `Constants.DefaultSerializerOptions` and that resolver. Stored records
  keep their format, so files and EF Core rows written before the change run unchanged.
- `JobExecutor`, `JobWorker`, `JobServer`, `RecurringJobScheduler` and `JobClient.TriggerRecurringAsync` resolve through
  the registry; `JobTypeResolver.ResolveType` is deleted. The timeout wrapper still invokes the typed `ExecuteAsync`
  inside it (the CLAUDE.md rule).

### 3.8 Documentation

`CLAUDE.md`'s "Assembly scanning" bullet becomes "Explicit registration" (every handler, action and job is registered
by its type; nothing scans), and its CQRS, Business Actions, Background Jobs, Application Settings and Configurations
text follows the new signatures, with the caveat that a `PublishAot` project needs a context even under the JIT;
`src/Darkraise/README.md` likewise. `tests/Darkraise.AotTests/README.md` names the new modules. `CHANGELOG.md` gets one
entry listing each removed member and its replacement, and says that jobs must be registered with `AddJob<TJob>()` or
`AddJob<TJob, TArgs>()`; darkhold is the known consumer that must change (its two `Register(typeof(…Job))` calls), a
change in its own repository that this epic does not make.

### 3.9 Tests

- `darkraise-aot` gets one checks class per module: `BusinessChecks` (a query, a command and a command with result
  through explicit registration, and a missing handler), `JobsChecks` (a typed job enqueued through `IJobClient` and
  run by `JobServer` over `FileJobStorage` in a temp directory), `NetChecks` (a request body and a response through
  `RestClient`'s serializer, no socket), `ExtensionsChecks` (`HttpClientExtensions.GetAsync`/`PostAsync` over an
  `HttpClient` built on a stub `HttpMessageHandler`, no socket), `ConfigurationsChecks` (an `AppConfig<T>` file round trip), `SettingsChecks`
  (a `SettingsStore` section round trip) and, in each JSON-using class, an unlisted type: when
  `JsonSerializer.IsReflectionEnabledByDefault` is false it must throw `NotSupportedException`, and when it is true (the
  core suite runs every check under the JIT, `CheckRegistryTests`) it must round-trip. `NetChecks` also builds a
  `RestClient` with no resolver and runs a non-generic request over the stub handler, and builds a `TelegramBotClient`.
  Each class has its own source-generated context. Both workflows' `--minimum-expected-checks` rise with the count.
- `ModuleGuard` (`tests/Darkraise.Tests/Aot/ModuleGuard.cs`), which today derives module folders from `.editorconfig`
  files that make CS1591 an error, gains an explicit list for this programme: `Business` (`Cqrs`, `Actions`), `Jobs`,
  `Net/Http`, `Configurations`, `Extensions` and `Settings`, each with the subfolders that hold `.cs` files, so a
  missing check fails the guard without a documentation pass over those folders.
- `Darkraise.Tests` (xUnit, reflection on): dispatcher tests (new), typed and untyped job registration, stored-name
  resolution including the legacy form, null and mismatched arguments, unregistered jobs at enqueue, start, execution
  and trigger, duplicate and multi-interface handlers, two containers with different handlers for one query type, the
  Api's `AddBusinessAction` resolving by interface, and the JIT fallback with no resolver for `RestClient`,
  `AppConfig<T>` and job arguments. The Settings and Configurations tests of deleted types are deleted with them.
- A guard test in `Darkraise.Tests` inspects the metadata of the core assembly (`CustomAttributes` of every type and
  member) and fails on any `RequiresUnreferencedCode` or `RequiresDynamicCode` attribute, and on any
  `UnconditionalSuppressMessage` for IL2026 or IL3050 outside `JsonResolution.Create`.

## Acceptance

A1. [test, high] `src/Darkraise` builds with zero warnings, and no member of it carries `RequiresUnreferencedCode` or `RequiresDynamicCode`; a guard test fails when one is added.
A2. [test, neg, high] No IL2026 or IL3050 suppression exists in `src/Darkraise` outside the one shared JSON helper; the guard test of A1 fails on a second.
A3. [test, high] Published with NativeAOT, `darkraise-aot` dispatches a query, a command and a command with a result through explicitly registered handlers and gets each handler's result; registering the same handler twice is accepted.
A4. [test, high] Published with NativeAOT, `darkraise-aot` enqueues a typed job through `IJobClient`, `JobServer` runs it over `FileJobStorage`, and the job receives its arguments as enqueued.
A5. [test, high] Published with NativeAOT, `darkraise-aot` round-trips an object through `RestClient`'s request body and response serializer, `HttpClientExtensions` over a stub handler, an `AppConfig<T>` file and a `SettingsStore` section, each with a source-generated context.
A6. [test, neg, high] Under NativeAOT a type missing from the supplied resolver fails with `NotSupportedException` naming the type; no path falls back to reflection.
A7. [test, high] Where reflection is enabled (`JsonSerializer.IsReflectionEnabledByDefault`), with no resolver configured, `RestClient`, `AppConfig<T>` and typed job arguments serialize and deserialize as they do today.
A8. [test, neg, high] Dispatching a request with no registered handler throws `InvalidOperationException` naming its type; a handler's exception reaches the caller with its own type, not `TargetInvocationException`; registering a different second handler for one request type throws.
A9. [test, high] A job record whose stored type name is `"<FullName>, <AssemblyName>"`, or a legacy assembly-qualified name with `Version=`, `Culture=` and `PublicKeyToken=`, runs when its job type is registered; a typed job whose stored arguments are null runs its untyped `ExecuteAsync`, and one whose stored arguments name differs from the registered one fails naming both.
A10. [test, neg, high] For a job type with no registration: enqueueing, scheduling, adding it as recurring or as a continuation throws naming the type and `AddJob`; `JobServer.StartAsync` logs an Error naming each such stored name; an execution fails with that message and is not retried; `TriggerRecurringAsync` throws. `AddJob<TJob>()` on a type implementing `IJob<TArgs>` throws at registration naming `AddJob<TJob, TArgs>()`.
A11. [test, high] `Darkraise.Api`'s `AddQueryHandler` and `AddCommandHandler` on `DarkraiseApiBuilder` dispatch through MS DI with the core `Dispatcher`, and an action registered with its `AddBusinessAction<TAction>` resolves by its `IBusinessAction` sub-interface.
A12. [test, high] The solution builds: Win32UI, WpfEx, Darkraise.Api, Jobs.EFCore, samples and tests reference no deleted member.
A13. [test, medium] `GetLoadableTypes` leaves core and lives as an internal helper in `Darkraise.Win32UI` and `Darkraise.WpfEx`, so core's Extensions module has no reflection-only member. Q: move it (two 15-line copies), or keep it in core as the one marked member, its test staying on xUnit?
A14. [test, medium] `FormUrlEncodedSerializer` is deleted. Q: delete it (unused, its `Deserialize` throws), or keep form encoding AOT-safe with `DynamicallyAccessedMembers(PublicProperties)` on a non-generic-interface API?
A15. [test, high] `darkraise-aot`'s check count equals both workflows' `--minimum-expected-checks`, and `ModuleGuardTests` fails while any folder of its explicit list (`Business/Cqrs`, `Business/Actions`, `Jobs`, `Net/Http`, `Configurations`, `Extensions`, `Settings` and their subfolders holding `.cs` files) has no check.
A16. [test, neg, high] Published with NativeAOT, a `RestClient` built with no resolver anywhere constructs and completes a non-generic request over a stub handler, and `new TelegramBotClient(...)` constructs; neither throws for want of a resolver.
A17. [test, high] Two `ServiceContainer`s that register different handlers for one query type each dispatch to their own handler; a second `AddJobs` call keeps the jobs registered before it; one request type implementing two request interfaces dispatches to the handler of each.

## Riskiest assumption

That `JsonSerializerOptions.GetTypeInfo(typeof(T))` over a resolver chain built behind `IsReflectionEnabledByDefault`
compiles with no trim or AOT warning, works natively with a source-generated context, fails loudly for an unlisted type
under NativeAOT, and still falls back to reflection for a plain JIT consumer. Verified 2026-12-01 with a probe app
(`PublishAot`, `IsAotCompatible`, warnings as errors): the publish had no warning; native run: context type
round-tripped, unlisted type `NotSupportedException` naming the type and resolver; plain JIT run
(`-p:PublishAot=false`): reflection enabled, unlisted types serialized. Found on the way: a project with
`PublishAot=true` turns reflection off under the JIT as well, so the next epic's tests in `Darkraise.Core.Tests`
must supply contexts.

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
- [Nit] A13 and A14 open: settled at the spec review.
- [Nit, fixed] `ExecuteAsync<T>` throwing on missing metadata: §3.2 documents it.

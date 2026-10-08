# Darkraise

The core of the [Darkraise Framework](https://github.com/darkraise/darkraise-framework) — a modular .NET 10 application
framework written against the BCL alone. No third-party packages, so nothing arrives transitively with it.

```bash
dotnet add package Darkraise
```

## What's inside

| Area | Types |
| --- | --- |
| Dependency injection | `ServiceContainer` (`IServiceRegistry` + `IServiceResolver`), scopes, keyed and factory registrations, `LazyService<T>` |
| Data access | `IBoundedContext`, `IRepository<T>` (extends `IQueryable<T>`), change interceptors, `ChangeSet` |
| CQRS and business actions | `IDispatcher`, `IQueryHandler<,>`, `ICommandHandler<>`, `Business<TContext>.Action<,>`, audit interceptors |
| Logging | `ISimpleLogger` with console, file and debug sinks, text and JSON formatters, enrichers |
| Diagnostics | `CrashDump` — local minidumps of this process (through a helper copy of the executable, answered by `TryRunHelper` in `Main`) or of another process |
| Background jobs | `IJobClient` / `IJobServer`, cron scheduling, recurring and continuation jobs, file-backed storage |
| HTTP and networking | `IRestClient` with a fluent request builder, auth handlers, retry policies, proxy rotation, route tracing, DNS |
| Mail | Raw SMTP client over `TcpClient` + `SslStream` — plaintext, STARTTLS and implicit TLS |
| Telegram | Bot API client, update polling, command dispatch, inline keyboard builder |
| Text | HTML parsing with XPath, INI, EPUB read/write, structured text, encryption |
| Windows automation | Windows, elements, input, screen capture, OCR, triggers, dialogs, registry, processes |
| MVVM | `DarkraiseScreen`, `IConductor` / `OneActiveConductor`, `RelayCommand`, `IUIDispatcher` — UI-framework agnostic |
| Settings and config | `IApplicationSettings<T>`, `IAppConfig<T>` with JSON and INI providers |

Also: `ActionResult<T>` / `OperationResult<T>` result types, pagination, debouncing, pause and interruption tokens, and
Git repository helpers.

## Quick start

```csharp
using Darkraise.DependencyInjection;
using Darkraise.Logging;

var container = new ServiceContainer();
container.AddSingleton<IMyService, MyService>();
container.AddLogging(b => b.MinimumLevel(LogLevel.Debug).AddConsoleSink().AddFileSink("logs/app.log"));

var service = container.GetRequiredService<IMyService>();
using var scope = container.CreateScope();
```

### CQRS

```csharp
container.AddCqrs(typeof(GetUserHandler).Assembly);

var dispatcher = container.GetRequiredService<IDispatcher>();
var user = await dispatcher.Query(new GetUserQuery(userId));
await dispatcher.Execute(new CreateUserCommand(data));
```

### Background jobs

```csharp
container.AddJobs(o => o.WorkerCount = 4)
         .ConfigureFileStorage(f => f.Directory = "data/jobs")
         .AddJob<SendDigestJob>();

await container.GetRequiredService<IJobServer>().StartAsync();

var jobs = container.GetRequiredService<IJobClient>();
await jobs.EnqueueAsync<SendDigestJob>();
await jobs.AddRecurringAsync<SendDigestJob>("daily", CronExpression.Predefined.Daily);
```

### REST client

```csharp
using var client = new RestClient(o => o.BaseUrl = new Uri("https://api.example.com"));

var users = await client.Get("users").AddQueryParameter("page", "1").AcceptJson().ExecuteAsync<UserList>();
var created = await client.Post("users").WithJsonBody(new { Name = "Alice" }).WithBearerToken(token).ExecuteAsync<User>();
```

## Requirements

Targets `net10.0` and runs anywhere .NET 10 does. The `Darkraise.Automation` namespace wraps Win32 APIs and only
functions on Windows — the rest of the library is platform-neutral.

## Related packages

- [`Darkraise.Win32UI`](https://www.nuget.org/packages/Darkraise.Win32UI) — Win32/Direct2D desktop UI framework
- [`Darkraise.WpfEx`](https://www.nuget.org/packages/Darkraise.WpfEx) — WPF framework layer

## License

MIT. See [LICENSE](https://github.com/darkraise/darkraise-framework/blob/master/LICENSE).

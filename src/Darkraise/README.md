# Darkraise

The core of the [Darkraise Framework](https://github.com/darkraise/darkraise-framework) — a modular .NET 11 application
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
| Logging | `ISimpleLogger` with console, file and debug sinks, text and JSON formatters, enrichers; `CrashLog` writes an error nobody caught to a file and ends the process quietly |
| Background jobs | `IJobClient` / `IJobServer`, cron scheduling, recurring and continuation jobs, file-backed storage |
| HTTP and networking | `IRestClient` with a fluent request builder, auth handlers, retry policies, server-sent events, JSON-RPC and MCP over streams, proxy rotation, route tracing, DNS |
| Remote hosts | [SSH 2 client](https://github.com/darkraise/darkraise-framework/blob/master/src/Darkraise/Remote/README.md): shells, commands, SFTP, tunnels, port forwards, jump hosts, agents, certificates, `known_hosts` and `ssh_config`; terminals over Telnet and raw TCP |
| [Language models](Llm/README.md) | One interface for Anthropic, OpenAI, Gemini, Ollama and compatible servers: streaming, answers as .NET types, tools and conversations, pictures and documents, vectors; a translator that keeps tags and terms |
| [Local models](Inference/README.md) | Translators, language models that call tools, embedding models, classifiers and grammar correctors on the processor or a Vulkan graphics card, without Python or a native library (no model is in the package); proofreading of texts and EPUB books |
| Mail | Raw SMTP client over `TcpClient` + `SslStream` — plaintext, STARTTLS and implicit TLS |
| Telegram | Bot API client, update polling, command dispatch, inline keyboard builder |
| Text | [HTML](https://github.com/darkraise/darkraise-framework/blob/master/src/Darkraise/Text/Html/README.md) read as browsers do, with XPath and a sanitizer, INI, structured text, encryption |
| [Documents](https://github.com/darkraise/darkraise-framework/blob/master/src/Darkraise/Documents/README.md) | Books: EPUB read, write and validation, FictionBook 2 read and write, Kindle books (MOBI, KF8 and KFX) and comics read, conversion between them; DjVu pages, text and links; Markdown to a tree and to HTML; Word, Excel and PowerPoint files read and written |
| [Archives](https://github.com/darkraise/darkraise-framework/blob/master/src/Darkraise/Archives/README.md) | ZIP, 7z, RAR and tar archives read under limits |
| [PDF](https://github.com/darkraise/darkraise-framework/blob/master/src/Darkraise/Pdf/README.md) | Files opened, damaged and encrypted ones too, drawn as PDFium draws them, their text read; new files written, pages added and moved; forms, notes, signatures and bookmarks |
| [Imaging](https://github.com/darkraise/darkraise-framework/blob/master/src/Darkraise/Imaging/README.md) | A tiled, layered image engine: documents, layers and history, compositing, colour management, `.dfp` and PSD; portable codecs for PNG, BMP, ICO, CUR, GIF, JPEG, JPEG XL, WebP, TGA, PNM, QOI, DDS, AVIF, HEIC, TIFF, JBIG2 and JPEG 2000; camera raw files, resizing, metadata and a server for pictures; text on any system with `UsePortableText()`. `Darkraise.Win32UI` adds the codecs and the text of Windows |
| [Vector graphics](https://github.com/darkraise/darkraise-framework/blob/master/src/Darkraise/Graphics/README.md) | A canvas for paths, gradients, pictures, masks and blend modes on any system, glyphs on it, and SVG drawn with it |
| [Fonts](https://github.com/darkraise/darkraise-framework/blob/master/src/Darkraise/Text/Fonts/README.md) and [shaping](https://github.com/darkraise/darkraise-framework/blob/master/src/Darkraise/Text/Shaping/README.md) | TrueType, OpenType, Type 1 and WOFF fonts read, subset and found by name or character; text shaped as HarfBuzz does and laid out in lines |
| [Audio](https://github.com/darkraise/darkraise-framework/blob/master/src/Darkraise/Audio/README.md) | WAV, FLAC, MP3, Ogg Vorbis and Opus decoded, AAC on request; FLAC, Opus, Vorbis and AAC encoded; tags, waveforms, loudness and spectrograms |
| [Media containers](https://github.com/darkraise/darkraise-framework/blob/master/src/Darkraise/Media/README.md) | MP4, Matroska and WebM, MPEG transport streams, Ogg and IVF: tracks, packets, seeking and copying |
| [Video](https://github.com/darkraise/darkraise-framework/blob/master/src/Darkraise/Video/README.md) | VP8, VP9 and AV1 decoded to frames, bit for bit as libvpx and libaom do; seeking; VP9 and AV1 encoded; H.264 and HEVC both ways on request |
| [Transcoding](https://github.com/darkraise/darkraise-framework/blob/master/src/Darkraise/Transcoding/README.md) | Media files converted to other codecs, sizes and containers, and to HLS and DASH streams of several sizes |
| [Text recognition](https://github.com/darkraise/darkraise-framework/blob/master/src/Darkraise/Ocr/README.md) | The text of pictures and scans, with the models of Tesseract (not in the package) |
| MVVM | `DarkraiseScreen`, `IConductor` / `OneActiveConductor`, `RelayCommand`, `IUIDispatcher` — UI-framework agnostic |
| Settings and config | `IApplicationSettings<T>` sections of one `settings.json` (`SettingsStore`), `IAppConfig<T>` with a JSON provider |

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
container.AddQueryHandler<GetUserQuery, User, GetUserHandler>();
container.AddCommandHandler<CreateUserCommand, CreateUserHandler>();

using var scope = container.CreateScope();
var dispatcher = scope.Resolver.GetRequiredService<IDispatcher>();
var user = await dispatcher.Query(new GetUserQuery(userId));
await dispatcher.Execute(new CreateUserCommand(data));
```

### Background jobs

```csharp
container.AddJobs(o => o.WorkerCount = 4)
         .ConfigureFileStorage(f => f.Directory = "data/jobs")
         .AddJob<SendDigestJob>()
         .AddJob<ExportJob, ExportArgs>();

await container.GetRequiredService<IJobServer>().StartAsync();

var jobs = container.GetRequiredService<IJobClient>();
await jobs.EnqueueAsync<SendDigestJob>();
await jobs.AddRecurringAsync<SendDigestJob>("daily", CronExpression.Predefined.Daily);
await jobs.EnqueueAsync<ExportJob, ExportArgs>(new ExportArgs("2026-12"));
```

Handlers, business actions (`AddBusinessAction<TAction>()`) and jobs are registered by their type; nothing scans
assemblies, and a job type not registered with `AddJob` throws when enqueued.

### NativeAOT

Core is NativeAOT-compatible (`IsAotCompatible`). JSON goes through the `TypeInfoResolver` of `JobsOptions`,
`RestClientOptions` and `SettingsOptions` (a source-generated `JsonSerializerContext` listing the types); where
reflection is enabled, a type it does not list falls back to reflection. A `PublishAot` project turns reflection-based
JSON off under the JIT too, so it supplies a context either way.

### REST client

```csharp
using var client = new RestClient(o => o.BaseUrl = new Uri("https://api.example.com"));

var users = await client.Get("users").AddQueryParameter("page", "1").AcceptJson().ExecuteAsync<UserList>();
var created = await client.Post("users").WithJsonBody(new { Name = "Alice" }).WithBearerToken(token).ExecuteAsync<User>();
```

## Requirements

Targets `net11.0` and runs on Windows, Linux and macOS. Windows automation and crash dumps live in the
`Darkraise.Win32UI` package.

## Related packages

- [`Darkraise.Win32UI`](https://www.nuget.org/packages/Darkraise.Win32UI) — Win32/Direct2D desktop UI framework
- [`Darkraise.WpfEx`](https://www.nuget.org/packages/Darkraise.WpfEx) — WPF framework layer

## License

MIT. See [LICENSE](https://github.com/darkraise/darkraise-framework/blob/master/LICENSE).

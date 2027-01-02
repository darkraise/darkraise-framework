# Samples

How the core library's smaller parts and the EF Core and CQRS layers are used. The samples of the background jobs are in
`src/Darkraise/Jobs/CLAUDE.md`, those of Git in `src/Darkraise/Git/CLAUDE.md`.

## Common Patterns

### Dependency Injection

```csharp
var container = new ServiceContainer();
container.AddSingleton<IMyService, MyService>();
container.AddTransient<ITransient, TransientImpl>();
container.AddSingleton<IComplex>(r => new Complex(r.GetRequiredService<IDep>()));
container.AddLogging(b => b.MinimumLevel(LogLevel.Debug).AddConsoleSink().AddFileSink("logs/app.log"));
var service = container.GetRequiredService<IMyService>();
using var scope = container.CreateScope();
```

### Business Actions

```csharp
public class CreateUserAction(MyContext context)
    : Business<MyContext>.Action<CreateUserArgs, User>(context)
{
    public override async Task<User> Handle(CreateUserArgs args, CancellationToken ct = default)
    {
        var repo = Repository<User>();
        repo.Add(new User { Name = args.Name });
        await SaveChangesAsync(ct);
        return user;
    }
}
container.AddBusinessAction<CreateUserAction>();  // also resolvable by its IBusinessAction sub-interfaces
```

### BoundedContext Registration

```csharp
registry.AddBoundedContext<MyContext>()
    .UseProvider(SqlServerProvider.Instance)
    .UseConnection(connectionString)
    .ConfigureModel(mb => mb.Entity<User>().ToTable("Users"))
    .AddInterceptor<AuditInterceptor>()
    .Build();
```

### CQRS

```csharp
container.AddQueryHandler<GetUserQuery, User, GetUserHandler>();          // one call per handler; a different second
container.AddCommandHandler<CreateUserCommand, CreateUserHandler>();      // handler for the same request type throws
using var scope = container.CreateScope();                               // the dispatcher and handlers are scoped
var dispatcher = scope.Resolver.GetRequiredService<IDispatcher>();
var result = await dispatcher.Query(new GetUserQuery(userId));
await dispatcher.Execute(new CreateUserCommand(userData));
```

### REST HTTP Client

```csharp
using var client = new RestClient(o => { o.BaseUrl = new Uri("https://api.example.com"); });
var response = await client.Get("users").AddQueryParameter("page", "1").AcceptJson().ExecuteAsync<UserList>();
var created = await client.Post("users").WithJsonBody(new { Name = "Alice" }).WithBearerToken("token").ExecuteAsync<User>();
container.AddRestClient(o => { o.BaseUrl = new Uri("https://api.example.com"); });
```

With a retry policy (`RestClientOptions.Retry`), GET, HEAD, OPTIONS, TRACE, PUT and DELETE replay as before, and any
other request only on 429 or on a failed name lookup or refused connection, unless it is built with
`WithSafeToRetry()`. Such a request is not sent again either once a server has answered it with a 300, 301, 302 or 303,
whatever the page behind that says. The rule is the retry policy's alone: the .NET handler may still resend a request on a dead
pooled connection. `ExecuteAsync` reports a transport failure or timeout as status 0 with the cause in
`ErrorException`. `RestClientOptions.MaxResponseBytes` (64 MiB, counted after decompression, `ExecuteAsync` only)
caps the buffered body: a larger one leaves the status and headers, no content, and an `HttpRequestException` with
`HttpRequestError.ConfigurationLimitExceeded`. `RestClientOptions.PooledConnectionLifetime` (two minutes) closes a
pooled connection that long after it was opened.

With a `BaseUrl`, the client's `Authenticator` goes to that origin alone; for another host give the request its own with
`WithAuthenticator`. A request's `Timeout` replaces the client's, longer, shorter or `Timeout.InfiniteTimeSpan`, and
bounds one attempt, so with a retry policy a call lasts up to `MaxRetries` + 1 of them and the waits between. A client
keeps the cookies servers set; one shared by several users sets `RestClientOptions.UseCookies` to false.

### Language models

```csharp
container.AddAnthropic(options =>
{
    options.ApiKey = apiKey;
    options.Model = "claude-haiku-5-5";
});
var chat = container.GetRequiredService<IChatClient>();
ChatResponse answer = await chat.CompleteAsync("Translate to English: Привет, рейнджер!");
Console.WriteLine(answer.IsSuccessful ? answer.Text : answer.Error.Message);
```

A failure of the provider is in `Error` and is not thrown. The other clients (`AddOpenAi`, `AddOpenAiCompatible`, `AddGemini`,
`AddOllama`), several at once by key, streaming, typed answers, tools and translation:
[the README of the module](../../src/Darkraise/Llm/README.md).

Models on this machine are registered the same way, a language model as an `IChatClient`, a translator as an
`ITranslator` and an embedding model as an `IEmbeddingClient`:

```csharp
container.AddLanguageModel("qwen3-1.7b-q4_k_m.gguf", key: "local");
container.AddMarianTranslator("srhd-translation", SpaceRangerText.Configure);
container.AddEmbeddingModel("bge-m3");
```

What they can do, the files they read and what a native program needs to be fast:
[the README of `Inference`](../../src/Darkraise/Inference/README.md).

### Mailing

```csharp
using var client = new DefaultSmtpClient(new SmtpOptions
{
    Host = "smtp.example.com", Port = 587, SocketType = SmtpSocketType.StartTls,
    Username = "user@example.com", Password = "password",
});
var message = new EmailMessage("Subject", "Body") { From = new MailAddress("sender@example.com") };
message.To.Add(new MailAddress("recipient@example.com"));
var result = await client.SendAsync(message);
```

### HTML Parsing + XPath

```csharp
var doc = HtmlParser.Parse("<html><body><div id='main'>Hello</div></body></html>");
var nodes = doc.SelectNodes("//div[@class='content']");
var div = doc.CreateElement("div");
div.SetAttribute("class", "container");
doc.Body?.AppendChild(div);
var html = doc.ToHtml();
```

### SSH and SFTP

```csharp
var verifier = new KnownHostsVerifier(new KnownHostsFile(knownHosts), AskAboutKeyAsync) { ReadOnlyFiles = [] };
var options = new SshConnectionOptions("build.internal", "deploy", verifier)
{
    Authentication = [new SshAgentAuthentication(), new SshPublicKeyAuthentication([keyFile])],
};
await using SshConnection connection = await SshConnection.ConnectAsync(options, cancellationToken);
SshCommandResult result = await connection.RunCommandAsync("uname -a", cancellationToken: cancellationToken);
```

Nothing is registered in a container. A whole program, SFTP, forwards, jump hosts, reconnecting, Telnet and what to catch:
[the README of the Remote module](../../src/Darkraise/Remote/README.md).

### Telegram Bot

```csharp
container.AddTelegramBot(o => { o.BotToken = "TOKEN"; });
container.AddTelegramPolling();
container.AddTelegramCommand<StartCommand>();
// StartCommand : ICommandHandler { string Command => "start"; Task HandleAsync(CommandContext ctx, CancellationToken ct) {...} }
```

`UpdatePoller` passes an update whose handler throws to `HandleErrorAsync` once and does not deliver it again;
updates of the last batch before a stop can arrive again after a restart. With `TelegramBotOptions.Retry`, only the
`get*` methods are replayed after a failure that may have reached Telegram.

### Application Settings

```csharp
container.AddSettings(o => o.UserFolderName = "MyApp");  // omit for settings.json beside the executable
container.AddSettingsSection<MySettings>();
var settings = container.GetRequiredService<IApplicationSettings<MySettings>>();
settings.Settings.ApiKey = "new-key";
settings.Save();
```

A save replaces `settings.json` through a flushed temporary file and a rename (a symbolic link is written through),
and writes in place only where the system refuses the rename, logged once; on Linux and macOS the new file keeps the
mode bits but takes the saving process's user and group. An unreadable file, a non-object root or an
unreadable section is kept as `settings.json.corrupted-<hash>` before anything replaces it; a save is refused through
`SaveFailed` while that copy cannot be written, and for the whole run when the first read failed with an I/O error. A
process killed mid-save can leave a `settings.json.<hex>.tmp`; the store never removes it or a kept copy.

### Proxy Service

```csharp
container.AddProxyService();
var proxyService = container.GetRequiredService<ProxyService>();
var proxy = await proxyService.GetNewProxyAsync(maxPing: 1000);
```

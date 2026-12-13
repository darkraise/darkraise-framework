using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Darkraise.AotTests;
using Darkraise.Api;
using Darkraise.Api.Extensions;
using Darkraise.Business;
using Darkraise.Business.Cqrs;
using Darkraise.Configurations;
using Darkraise.DependencyInjection;
using Darkraise.Extensions;
using Darkraise.Jobs;
using Darkraise.Jobs.Storage;
using Darkraise.Logging;
using Darkraise.Net.Http;
using Darkraise.Settings;
using Darkraise.Telegram;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using IServiceScope = Darkraise.DependencyInjection.IServiceScope;

namespace Darkraise.Tests.Aot;

public sealed class QaWidget
{
    public string DisplayName { get; set; } = "";
    public int Count { get; set; }
}

public sealed class QaUnlisted
{
    public string Note { get; set; } = "";
}

public sealed class QaArgs
{
    public string Value { get; set; } = "";
}

[JsonSerializable(typeof(QaWidget))]
[JsonSerializable(typeof(QaArgs))]
[JsonSerializable(typeof(List<QaArgs>))]
internal sealed partial class QaContext : JsonSerializerContext { }

// Acceptance tests of the core-aot spec, written from the spec's text. Expected outcomes are literals written here.
// A12's CI-dispatch clause needs a pushed branch and has no test; its local build clause is a command (see the report).
public sealed class CoreAotAcceptanceTests
{
    private const string ReflectionOff = "DARKRAISE_QA_REFLECTION_OFF";
    private const string NativeApp = "DARKRAISE_QA_AOT_APP";

    // ------------------------------------------------------------------ shared helpers

    private static string RepositoryRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Darkraise Framework.slnx")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("The repository root was not found.");
    }

    private static string NewDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), "qa-core-aot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void Delete(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (IOException) { }
    }

    private sealed record Outcome(int Code, string Out, string Err);

    private static Outcome Execute(ProcessStartInfo start, int seconds)
    {
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(seconds * 1000))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"{start.FileName} did not exit within {seconds} s");
        }
        process.WaitForExit();
        return new Outcome(process.ExitCode, output.Result, error.Result);
    }

    private static string DotnetHost() => Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";

    // The check app as a JIT process (its runtime configuration turns reflection-based JSON off), and, when
    // DARKRAISE_QA_AOT_APP names a NativeAOT publish of it, the native binary too.
    private static IEnumerable<Outcome> RunCheckApp(string module)
    {
        ProcessStartInfo jit = new(DotnetHost());
        jit.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "darkraise-aot.dll"));
        jit.ArgumentList.Add("--module");
        jit.ArgumentList.Add(module);
        yield return Execute(jit, 300);

        if (Environment.GetEnvironmentVariable(NativeApp) is { Length: > 0 } native)
        {
            ProcessStartInfo start = new(native);
            start.ArgumentList.Add("--module");
            start.ArgumentList.Add(module);
            yield return Execute(start, 300);
        }
    }

    private static void AssertModulePasses(string module, int expectedChecks, params string[] namesContain)
    {
        foreach (Outcome run in RunCheckApp(module))
        {
            Assert.True(run.Code == 0, run.Out + run.Err);
            string[] passes = [.. run.Out.Split('\n').Where(l => l.StartsWith("pass ", StringComparison.Ordinal))];
            Assert.Equal(expectedChecks, passes.Length);
            Assert.Contains($"result: {expectedChecks} passed, 0 failed", run.Out);
            Assert.DoesNotContain("FAIL", run.Out);
            foreach (string part in namesContain)
                Assert.Contains(passes, line => line.Contains(part, StringComparison.OrdinalIgnoreCase));
        }
    }

    // The test host itself, started with reflection-based JSON switched off in its runtime configuration: how a
    // NativeAOT consumer sees core, without a native build.
    private static void RunWithReflectionOff(string method)
    {
        string baseDirectory = AppContext.BaseDirectory;
        JsonNode config = JsonNode.Parse(
            File.ReadAllText(Path.Combine(baseDirectory, "Darkraise.Acceptance.Tests.runtimeconfig.json"))
        )!;
        JsonObject properties = (JsonObject)config["runtimeOptions"]!["configProperties"]!;
        properties["System.Text.Json.JsonSerializer.IsReflectionEnabledByDefault"] = false;
        string directory = NewDirectory();
        try
        {
            string runtimeConfig = Path.Combine(directory, "reflection-off.runtimeconfig.json");
            File.WriteAllText(runtimeConfig, config.ToJsonString());
            ProcessStartInfo start = new(DotnetHost());
            foreach (
                string argument in new[]
                {
                    "exec",
                    "--runtimeconfig",
                    runtimeConfig,
                    "--depsfile",
                    Path.Combine(baseDirectory, "Darkraise.Acceptance.Tests.deps.json"),
                    Path.Combine(baseDirectory, "Darkraise.Acceptance.Tests.dll"),
                    "--explicit",
                    "only",
                    "--filter-method",
                    "*" + method,
                }
            )
                start.ArgumentList.Add(argument);
            start.Environment[ReflectionOff] = "1";
            Outcome run = Execute(start, 600);
            Assert.True(run.Code == 0, $"exit {run.Code}{Environment.NewLine}{run.Out}{run.Err}");
            Assert.Matches(@"total: 1\b", run.Out);
            Assert.Matches(@"succeeded: 1\b", run.Out);
        }
        finally
        {
            Delete(directory);
        }
    }

    private static void RequireReflectionOff()
    {
        Assert.Equal("1", Environment.GetEnvironmentVariable(ReflectionOff));
        Assert.False(JsonSerializer.IsReflectionEnabledByDefault);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, string?, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            if (body is not null)
                Bodies.Add(body);
            return respond(request, body);
        }
    }

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static RestClient Client(RestClientOptions options, HttpMessageHandler handler)
    {
        options.BaseUrl ??= new Uri("http://stub.invalid/");
        return new RestClient(options, TimeProvider.System, handler);
    }

    // ------------------------------------------------------------------ request and handler types

    public sealed class PingQuery : IQuery<string>;

    public sealed class PingHandler : IQueryHandler<PingQuery, string>
    {
        public Task<string> Handle(PingQuery query, CancellationToken cancellationToken = default) => Task.FromResult("pong");
    }

    public sealed class OtherPingHandler : IQueryHandler<PingQuery, string>
    {
        public Task<string> Handle(PingQuery query, CancellationToken cancellationToken = default) => Task.FromResult("other");
    }

    public sealed class SaveCommand : ICommand;

    public sealed class SaveLog
    {
        public int Saved { get; set; }
    }

    public sealed class SaveHandler(SaveLog log) : ICommandHandler<SaveCommand>
    {
        public Task Handle(SaveCommand command, CancellationToken cancellationToken = default)
        {
            log.Saved++;
            return Task.CompletedTask;
        }
    }

    public sealed class OtherSaveHandler : ICommandHandler<SaveCommand>
    {
        public Task Handle(SaveCommand command, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    public sealed record AddCommand(int A, int B) : ICommand<int>;

    public sealed class SumHandler : ICommandHandler<AddCommand, int>
    {
        public Task<int> Handle(AddCommand command, CancellationToken cancellationToken = default) =>
            Task.FromResult(command.A + command.B);
    }

    public sealed class OtherAddHandler : ICommandHandler<AddCommand, int>
    {
        public Task<int> Handle(AddCommand command, CancellationToken cancellationToken = default) => Task.FromResult(-1);
    }

    public sealed class SyncThrowQuery : IQuery<int>;

    public sealed class SyncThrowHandler : IQueryHandler<SyncThrowQuery, int>
    {
        public Task<int> Handle(SyncThrowQuery query, CancellationToken cancellationToken = default) =>
            throw new ArgumentOutOfRangeException(nameof(query));
    }

    public sealed class AsyncThrowQuery : IQuery<int>;

    public sealed class AsyncThrowHandler : IQueryHandler<AsyncThrowQuery, int>
    {
        public async Task<int> Handle(AsyncThrowQuery query, CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            throw new FormatException("async");
        }
    }

    public sealed class ThrowCommand : ICommand;

    public sealed class ThrowCommandHandler : ICommandHandler<ThrowCommand>
    {
        public Task Handle(ThrowCommand command, CancellationToken cancellationToken = default) =>
            throw new KeyNotFoundException("command");
    }

    public sealed record ThrowResultCommand : ICommand<int>;

    public sealed class ThrowResultHandler : ICommandHandler<ThrowResultCommand, int>
    {
        public Task<int> Handle(ThrowResultCommand command, CancellationToken cancellationToken = default) =>
            throw new DivideByZeroException("result");
    }

    public sealed class UnregisteredQuery : IQuery<int>;

    public sealed class UnregisteredCommand : ICommand;

    public sealed record UnregisteredResultCommand : ICommand<int>;

    public sealed class QueryAndCommand : IQuery<string>, ICommand<int>;

    public sealed class QueryHandlerOfBoth : IQueryHandler<QueryAndCommand, string>
    {
        public Task<string> Handle(QueryAndCommand query, CancellationToken cancellationToken = default) =>
            Task.FromResult("as query");
    }

    public sealed class CommandHandlerOfBoth : ICommandHandler<QueryAndCommand, int>
    {
        public Task<int> Handle(QueryAndCommand command, CancellationToken cancellationToken = default) => Task.FromResult(42);
    }

    public sealed class TwoResults : IQuery<string>, IQuery<int>;

    public sealed class TwoResultsStringHandler : IQueryHandler<TwoResults, string>
    {
        public Task<string> Handle(TwoResults query, CancellationToken cancellationToken = default) => Task.FromResult("text");
    }

    public sealed class TwoResultsIntHandler : IQueryHandler<TwoResults, int>
    {
        public Task<int> Handle(TwoResults query, CancellationToken cancellationToken = default) => Task.FromResult(7);
    }

    public interface IGreetAction : IBusinessAction<string>;

    public sealed class GreetAction : IGreetAction
    {
        public Task<string> Handle(CancellationToken cancellationToken = default) => Task.FromResult("hello");
    }

    // ------------------------------------------------------------------ job types and a host for them

    public sealed class QaLog
    {
        public ConcurrentDictionary<string, string> Ran { get; } = new();

        public QaArgs? Received { get; set; }

        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public sealed class QaPlainJob(QaLog log) : IJob
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
        {
            log.Ran[context.JobId] = "untyped";
            log.Done.TrySetResult();
            return Task.CompletedTask;
        }
    }

    public sealed class QaTypedJob(QaLog log) : IJob<QaArgs>
    {
        public Task ExecuteAsync(QaArgs args, JobContext context, CancellationToken cancellationToken = default)
        {
            log.Received = args;
            log.Ran[context.JobId] = "typed:" + args.Value;
            log.Done.TrySetResult();
            return Task.CompletedTask;
        }

        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
        {
            log.Ran[context.JobId] = "untyped";
            log.Done.TrySetResult();
            return Task.CompletedTask;
        }
    }

    public sealed class QaListJob(QaLog log) : IJob<List<QaArgs>>
    {
        public Task ExecuteAsync(List<QaArgs> args, JobContext context, CancellationToken cancellationToken = default)
        {
            log.Ran[context.JobId] = "typed:" + string.Join(",", args.Select(a => a.Value));
            return Task.CompletedTask;
        }

        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
        {
            log.Ran[context.JobId] = "untyped";
            return Task.CompletedTask;
        }
    }

    public sealed class QaOrphanJob : IJob
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    public sealed class QaOrphanTypedJob : IJob<QaArgs>
    {
        public Task ExecuteAsync(QaArgs args, JobContext context, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    public sealed class QaUnlistedJob : IJob<QaUnlisted>
    {
        public Task ExecuteAsync(QaUnlisted args, JobContext context, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private class RecordingLogger(ConcurrentQueue<(LogLevel Level, string Message)> sink) : ISimpleLogger
    {
        public string CategoryName => "qa";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null) => sink.Enqueue((level, message));

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent) { }
    }

    private sealed class TypedRecordingLogger<T>(ConcurrentQueue<(LogLevel Level, string Message)> sink)
        : RecordingLogger(sink),
            ISimpleLogger<T>;

    private sealed class RecordingLoggerFactory : ISimpleLoggerFactory
    {
        private readonly ConcurrentQueue<(LogLevel Level, string Message)> _entries = new();

        public List<string> Errors => [.. _entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message)];

        public ISimpleLogger CreateLogger(string categoryName) => new RecordingLogger(_entries);

        public ISimpleLogger<T> CreateLogger<T>() => new TypedRecordingLogger<T>(_entries);
    }

    private sealed class JobHost : IAsyncDisposable
    {
        private readonly string _directory = NewDirectory();

        public JobHost(Action<JobsBuilder> register, Action<JobsOptions>? configure = null)
        {
            Container = new ServiceContainer();
            Container.AddSingleton(Log);
            Container.AddSingleton<ISimpleLoggerFactory>(Logs);
            JobsBuilder builder = Container
                .AddJobs(options =>
                {
                    options.WorkerCount = 1;
                    options.PollingInterval = TimeSpan.FromMilliseconds(20);
                    options.SchedulePollingInterval = TimeSpan.FromMilliseconds(20);
                    configure?.Invoke(options);
                })
                .ConfigureFileStorage(files => files.Directory = _directory);
            register(builder);
        }

        public ServiceContainer Container { get; }

        public QaLog Log { get; } = new();

        public RecordingLoggerFactory Logs { get; } = new();

        public IJobStorage Storage => Container.GetRequiredService<IJobStorage>();

        public IJobClient Client => Container.GetRequiredService<IJobClient>();

        public IJobServer Server => Container.GetRequiredService<IJobServer>();

        public async Task StoreAsync(
            string id,
            string jobName,
            string? argsName = null,
            string? args = null,
            JobState state = JobState.Enqueued,
            int maxRetries = 0,
            DateTime? scheduledAt = null,
            DateTime? nextRetryAt = null,
            string? parent = null
        ) =>
            await Storage.CreateJobAsync(
                new JobRecord
                {
                    Id = id,
                    JobTypeName = jobName,
                    ArgsTypeName = argsName,
                    SerializedArgs = args,
                    State = state,
                    CreatedAt = DateTime.UtcNow,
                    ScheduledAt = scheduledAt,
                    NextRetryAt = nextRetryAt,
                    ParentJobId = parent,
                    MaxRetries = maxRetries,
                }
            );

        public async Task<JobRecord> WaitAsync(string id, Func<JobRecord, bool> done)
        {
            DateTime limit = DateTime.UtcNow.AddSeconds(30);
            while (DateTime.UtcNow < limit)
            {
                JobRecord? record = await Storage.GetJobAsync(id);
                if (record is not null && done(record))
                    return record;
                await Task.Delay(20);
            }
            Assert.Fail($"job {id} did not reach the expected state within 30 s");
            return null!;
        }

        public Task<JobRecord> WaitFinishedAsync(string id) =>
            WaitAsync(id, r => r.State is JobState.Succeeded or JobState.Failed);

        public async ValueTask DisposeAsync()
        {
            try
            {
                await Server.StopAsync();
            }
            catch (Exception) { }
            Container.Dispose();
            Delete(_directory);
        }
    }

    private static string StoredName(Type type) => type.FullName + ", " + type.Assembly.GetName().Name;

    private static string OtherVersion(string name)
    {
        string changed = Regex.Replace(name, @"Version=[\d.]+", "Version=9.9.9.9");
        Assert.NotEqual(name, changed);
        return changed;
    }

    // ================================================================== A1, A2

    private static readonly string[] SuppressionAttributes =
    [
        "UnconditionalSuppressMessageAttribute",
        "SuppressMessageAttribute",
    ];

    private static IEnumerable<(string Owner, CustomAttributeData Attribute)> AllAttributes(Assembly assembly)
    {
        const BindingFlags All =
            BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Instance
            | BindingFlags.Static
            | BindingFlags.DeclaredOnly;

        foreach (CustomAttributeData a in assembly.GetCustomAttributesData())
            yield return ("assembly", a);
        foreach (CustomAttributeData a in assembly.ManifestModule.GetCustomAttributesData())
            yield return ("module", a);
        foreach (Type type in assembly.GetTypes())
        {
            string typeName = type.FullName ?? type.Name;
            foreach (CustomAttributeData a in type.GetCustomAttributesData())
                yield return (typeName, a);
            foreach (Type generic in type.IsGenericTypeDefinition ? type.GetGenericArguments() : [])
            foreach (CustomAttributeData a in generic.GetCustomAttributesData())
                yield return (typeName, a);
            foreach (MemberInfo member in type.GetMembers(All))
            {
                string owner = typeName + "." + member.Name;
                if (member is not Type)
                {
                    foreach (CustomAttributeData a in member.GetCustomAttributesData())
                        yield return (owner, a);
                }
                if (member is MethodBase method)
                {
                    foreach (ParameterInfo p in method.GetParameters())
                    foreach (CustomAttributeData a in p.GetCustomAttributesData())
                        yield return (owner, a);
                    if (method is MethodInfo { ReturnParameter: { } ret })
                    {
                        foreach (CustomAttributeData a in ret.GetCustomAttributesData())
                            yield return (owner, a);
                    }
                }
            }
        }
    }

    private static List<(string Owner, string CheckId)> TrimSuppressions(Assembly assembly)
    {
        List<(string, string)> found = [];
        foreach ((string owner, CustomAttributeData attribute) in AllAttributes(assembly))
        {
            if (!SuppressionAttributes.Contains(attribute.AttributeType.Name))
                continue;
            if (attribute.ConstructorArguments.Count >= 2 && attribute.ConstructorArguments[1].Value is string raw)
            {
                string id = raw.Split(':')[0];
                if (id.StartsWith("IL2", StringComparison.Ordinal) || id.StartsWith("IL3", StringComparison.Ordinal))
                    found.Add((owner, id));
            }
        }
        return found;
    }

    private static readonly Regex SourceSuppression = new(
        @"#pragma\s+warning\s+disable[^\r\n]*\bIL[23]\d{3}|SuppressMessage\s*\(\s*""[^""]*""\s*,\s*""IL[23]\d{3}",
        RegexOptions.Compiled
    );

    private static readonly Regex ProjectSuppression = new(
        @"<NoWarn>[^<]*\bIL[23]\d{3}|dotnet_diagnostic\.IL[23]\d{3}\.severity",
        RegexOptions.Compiled
    );

    [Fact(DisplayName = "A1: no member of core carries RequiresUnreferencedCode or RequiresDynamicCode")]
    public void a1_no_requires_attribute_in_core()
    {
        Assembly core = typeof(Dispatcher).Assembly;
        string[] marked =
        [
            .. AllAttributes(core)
                .Where(x =>
                    x.Attribute.AttributeType.Name is "RequiresUnreferencedCodeAttribute" or "RequiresDynamicCodeAttribute"
                )
                .Select(x => x.Owner + " " + x.Attribute.AttributeType.Name)
                .Distinct(),
        ];
        Assert.Empty(marked);

        // The scan reaches attributes of this kind in the assembly: a compiled-away attribute would make it vacuous.
        Assert.Contains(AllAttributes(core), x => x.Attribute.AttributeType.Name == "DynamicallyAccessedMembersAttribute");

        string[] sourceMarks =
        [
            .. Directory
                .EnumerateFiles(Path.Combine(RepositoryRoot(), "src", "Darkraise"), "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                .Where(f => Regex.IsMatch(File.ReadAllText(f), @"\[\s*(\w+\.)*Requires(UnreferencedCode|DynamicCode)\b")),
        ];
        Assert.Empty(sourceMarks);
    }

    [Fact(DisplayName = "A1: the core project builds with warnings as errors under the strict analysis level")]
    public void a1_core_project_treats_warnings_as_errors()
    {
        string project = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Darkraise", "Darkraise.csproj"));
        Assert.Matches(@"<TreatWarningsAsErrors>\s*true\s*</TreatWarningsAsErrors>", project);
        Assert.Matches(@"<IsAotCompatible>\s*true\s*</IsAotCompatible>", project);
        Assert.DoesNotMatch(ProjectSuppression, project);
    }

    [Fact(DisplayName = "A2: only the shared JSON helper suppresses trimming or AOT warnings, and only IL2026 and IL3050")]
    public void a2_only_json_helper_suppresses_trim_warnings()
    {
        List<(string Owner, string CheckId)> found = TrimSuppressions(typeof(Dispatcher).Assembly);

        Assert.DoesNotContain(
            found,
            s => !s.Owner.StartsWith("Darkraise.Serialization.JsonResolution", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(found, s => s.CheckId is not ("IL2026" or "IL3050"));
        Assert.Contains(found, s => s.CheckId == "IL2026");
        Assert.Contains(found, s => s.CheckId == "IL3050");

        string source = Path.Combine(RepositoryRoot(), "src", "Darkraise");
        string[] files =
        [
            .. Directory
                .EnumerateFiles(source, "*", SearchOption.AllDirectories)
                .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")),
        ];

        string[] inSource =
        [
            .. files
                .Where(f => f.EndsWith(".cs", StringComparison.Ordinal))
                .Where(f => SourceSuppression.IsMatch(File.ReadAllText(f)))
                .Select(f => Path.GetRelativePath(source, f).Replace('\\', '/')),
        ];
        Assert.Equal(["Serialization/JsonResolution.cs"], inSource);

        string[] inProjects =
        [
            .. files
                .Where(f =>
                    f.EndsWith(".csproj", StringComparison.Ordinal)
                    || f.EndsWith(".props", StringComparison.Ordinal)
                    || f.EndsWith(".targets", StringComparison.Ordinal)
                    || Path.GetFileName(f).StartsWith(".editorconfig", StringComparison.Ordinal)
                    || f.EndsWith(".globalconfig", StringComparison.Ordinal)
                )
                .Where(f => ProjectSuppression.IsMatch(File.ReadAllText(f)))
                .Select(f => Path.GetRelativePath(source, f).Replace('\\', '/')),
        ];
        Assert.Empty(inProjects);

        string helper = File.ReadAllText(Path.Combine(source, "Serialization", "JsonResolution.cs"));
        string[] ids = [.. Regex.Matches(helper, @"""(IL[23]\d{3})[:""]").Select(m => m.Groups[1].Value).Distinct().Order()];
        Assert.Equal(["IL2026", "IL3050"], ids);
    }

    // ================================================================== A3

    [Fact(DisplayName = "A3: a query, a command and a command with a result dispatch through explicit registration")]
    public async Task a3_explicit_registration_dispatches()
    {
        ServiceContainer container = new();
        SaveLog log = new();
        container.AddSingleton(log);
        container.AddQueryHandler<PingQuery, string, PingHandler>();
        container.AddCommandHandler<SaveCommand, SaveHandler>();
        container.AddCommandHandler<AddCommand, int, SumHandler>();
        // The same handler again is accepted.
        container.AddQueryHandler<PingQuery, string, PingHandler>();
        container.AddCommandHandler<SaveCommand, SaveHandler>();
        container.AddCommandHandler<AddCommand, int, SumHandler>();

        using IServiceScope scope = container.CreateScope();
        IDispatcher dispatcher = scope.Resolver.GetRequiredService<IDispatcher>();

        Assert.Equal("pong", await dispatcher.Query(new PingQuery()));
        await dispatcher.Execute(new SaveCommand());
        Assert.Equal(1, log.Saved);
        Assert.Equal(5, await dispatcher.Execute(new AddCommand(2, 3)));
    }

    [Fact(DisplayName = "A3: darkraise-aot's business checks pass, JIT and native")]
    public void a3_check_app_business_module()
    {
        AssertModulePasses("Business/Cqrs", 4, "query", "command", "command with result", "missing");
        AssertModulePasses("Business/Actions", 1, "action");
    }

    // ================================================================== A4

    [Fact(DisplayName = "A4: a typed job enqueued through IJobClient runs on JobServer over FileJobStorage with its arguments")]
    public async Task a4_typed_job_runs_with_its_arguments()
    {
        await using JobHost host = new(jobs => jobs.AddJob<QaTypedJob, QaArgs>());
        await host.Server.StartAsync();

        string id = await host.Client.EnqueueAsync<QaTypedJob, QaArgs>(new QaArgs { Value = "forty-two" });
        await host.Log.Done.Task.WaitAsync(TimeSpan.FromSeconds(30));
        JobRecord record = await host.WaitFinishedAsync(id);

        Assert.Equal(JobState.Succeeded, record.State);
        Assert.Equal("forty-two", host.Log.Received?.Value);
        Assert.Equal("typed:forty-two", host.Log.Ran[id]);
    }

    [Fact(DisplayName = "A4: darkraise-aot's jobs check passes, JIT and native")]
    public void a4_check_app_jobs_module() => AssertModulePasses("Jobs", 2, "typed job", "FileJobStorage");

    // ================================================================== A5

    [Fact(DisplayName = "A5: RestClient round-trips a request body and a response through a source-generated context")]
    public async Task a5_rest_client_round_trip()
    {
        StubHandler handler = new((_, _) => Json("""{"displayName":"Grace","count":9}"""));
        using RestClient client = Client(new RestClientOptions { TypeInfoResolver = QaContext.Default }, handler);

        RestResponse<QaWidget> response = await client
            .Post("widgets")
            .WithJsonBody(new QaWidget { DisplayName = "Ada", Count = 3 })
            .ExecuteAsync<QaWidget>();

        Assert.Equal(["""{"displayName":"Ada","count":3}"""], handler.Bodies);
        Assert.True(response.IsSuccessful);
        Assert.Equal("Grace", response.Data?.DisplayName);
        Assert.Equal(9, response.Data?.Count);
    }

    [Fact(DisplayName = "A5: HttpClientExtensions round-trip through a source-generated context")]
    public async Task a5_http_client_extensions_round_trip()
    {
        StubHandler handler = new((_, _) => Json("""{"displayName":"Grace","count":9}"""));
        using HttpClient http = new(handler) { BaseAddress = new Uri("http://stub.invalid/") };
        JsonSerializerOptions options = new(JsonSerializerDefaults.Web) { TypeInfoResolver = QaContext.Default };

        QaWidget? got = await http.GetAsync<QaWidget>("widgets/1", options);
        QaWidget? posted = await http.PostAsync<QaWidget, QaWidget>(
            "widgets",
            new QaWidget { DisplayName = "Ada", Count = 3 },
            options
        );

        Assert.Equal("Grace", got?.DisplayName);
        Assert.Equal(9, got?.Count);
        Assert.Equal("Grace", posted?.DisplayName);
        Assert.Equal(["""{"displayName":"Ada","count":3}"""], handler.Bodies);
    }

    [Fact(DisplayName = "A5: an AppConfig file round-trips through a source-generated context")]
    public void a5_app_config_round_trip()
    {
        string directory = NewDirectory();
        try
        {
            string path = Path.Combine(directory, "app.config");
            AppConfig<QaWidget> first = new(new JsonConfigFileProvider(QaContext.Default), path);
            first.Value.DisplayName = "Ada";
            first.Value.Count = 3;
            first.Save();

            AppConfig<QaWidget> second = new(new JsonConfigFileProvider(QaContext.Default), path);

            Assert.Equal("Ada", second.Value.DisplayName);
            Assert.Equal(3, second.Value.Count);
            Assert.Contains("\"DisplayName\": \"Ada\"", File.ReadAllText(path));
        }
        finally
        {
            Delete(directory);
        }
    }

    [Fact(DisplayName = "A5: a SettingsStore section round-trips through a source-generated context")]
    public void a5_settings_store_round_trip()
    {
        string directory = NewDirectory();
        try
        {
            string path = Path.Combine(directory, "settings.json");
            SettingsOptions options = new() { FilePath = path, TypeInfoResolver = QaContext.Default };
            IApplicationSettings<QaWidget> first = new SettingsStore(options).Section<QaWidget>("widget");
            first.Settings.DisplayName = "Ada";
            first.Settings.Count = 3;
            first.Save();

            IApplicationSettings<QaWidget> second = new SettingsStore(options).Section<QaWidget>("widget");

            Assert.Equal("Ada", second.Settings.DisplayName);
            Assert.Equal(3, second.Settings.Count);
        }
        finally
        {
            Delete(directory);
        }
    }

    [Fact(DisplayName = "A5: the four round trips also work with reflection switched off")]
    public void a5_round_trips_without_reflection() => RunWithReflectionOff(nameof(a5_inner_round_trips));

    [Fact(Explicit = true, DisplayName = "A5: inner run, reflection off")]
    public async Task a5_inner_round_trips()
    {
        RequireReflectionOff();
        await a5_rest_client_round_trip();
        await a5_http_client_extensions_round_trip();
        a5_app_config_round_trip();
        a5_settings_store_round_trip();
    }

    [Fact(DisplayName = "A5: darkraise-aot's net, extensions, configurations and settings checks pass, JIT and native")]
    public void a5_check_app_json_modules()
    {
        AssertModulePasses("Net/Http", 4, "RestClient");
        AssertModulePasses("Extensions", 2, "HttpClientExtensions");
        AssertModulePasses("Configurations", 2, "AppConfig");
        AssertModulePasses("Settings", 2, "SettingsStore");
    }

    // ================================================================== A6

    [Fact(DisplayName = "A6: with reflection switched off a type the resolver lacks fails with NotSupportedException naming it")]
    public void a6_unlisted_type_fails_without_reflection() => RunWithReflectionOff(nameof(a6_inner_unlisted_types));

    [Fact(Explicit = true, DisplayName = "A6: inner run, reflection off")]
    public async Task a6_inner_unlisted_types()
    {
        RequireReflectionOff();

        // The listed type works, so the failures below come from the missing type and not from a broken setup.
        StubHandler listed = new((_, _) => Json("""{"displayName":"Grace","count":9}"""));
        using (RestClient ok = Client(new RestClientOptions { TypeInfoResolver = QaContext.Default }, listed))
        {
            RestResponse<QaWidget> response = await ok.Get("w").ExecuteAsync<QaWidget>();
            Assert.Equal("Grace", response.Data?.DisplayName);
        }

        StubHandler handler = new((_, _) => Json("{}"));
        using RestClient client = Client(new RestClientOptions { TypeInfoResolver = QaContext.Default }, handler);
        NotSupportedException body = Assert.Throws<NotSupportedException>(() =>
            client.Post("w").WithJsonBody(new QaUnlisted { Note = "x" })
        );
        Assert.Contains(nameof(QaUnlisted), body.Message);
        NotSupportedException response2 = await Assert.ThrowsAsync<NotSupportedException>(() =>
            client.Get("w").ExecuteAsync<QaUnlisted>()
        );
        Assert.Contains(nameof(QaUnlisted), response2.Message);

        using HttpClient http = new(handler) { BaseAddress = new Uri("http://stub.invalid/") };
        JsonSerializerOptions options = new(JsonSerializerDefaults.Web) { TypeInfoResolver = QaContext.Default };
        NotSupportedException ext = await Assert.ThrowsAsync<NotSupportedException>(() =>
            http.GetAsync<QaUnlisted>("w", options)
        );
        Assert.Contains(nameof(QaUnlisted), ext.Message);

        string directory = NewDirectory();
        try
        {
            NotSupportedException config = Assert.Throws<NotSupportedException>(() =>
                new AppConfig<QaUnlisted>(new JsonConfigFileProvider(QaContext.Default), Path.Combine(directory, "c.config"))
            );
            Assert.Contains(nameof(QaUnlisted), config.Message);

            NotSupportedException section = Assert.Throws<NotSupportedException>(() =>
            {
                IApplicationSettings<QaUnlisted> s = new SettingsStore(
                    new SettingsOptions { FilePath = Path.Combine(directory, "s.json"), TypeInfoResolver = QaContext.Default }
                ).Section<QaUnlisted>("u");
                s.Save();
            });
            Assert.Contains(nameof(QaUnlisted), section.Message);
        }
        finally
        {
            Delete(directory);
        }

        await using JobHost host = new(
            jobs => jobs.AddJob<QaUnlistedJob, QaUnlisted>(),
            options => options.TypeInfoResolver = QaContext.Default
        );
        NotSupportedException job = await Assert.ThrowsAsync<NotSupportedException>(() =>
            host.Client.EnqueueAsync<QaUnlistedJob, QaUnlisted>(new QaUnlisted { Note = "x" })
        );
        Assert.Contains(nameof(QaUnlisted), job.Message);
    }

    // ================================================================== A7

    [Fact(DisplayName = "A7: with reflection enabled and no resolver, RestClient serializes and deserializes as before")]
    public async Task a7_rest_client_without_resolver()
    {
        Assert.True(JsonSerializer.IsReflectionEnabledByDefault);
        StubHandler handler = new((_, _) => Json("""{"displayName":"Grace","count":9}"""));
        using RestClient client = Client(new RestClientOptions(), handler);

        RestResponse<QaUnlisted> response = await client
            .Post("w")
            .WithJsonBody(new QaWidget { DisplayName = "Ada", Count = 3 })
            .ExecuteAsync<QaUnlisted>();
        RestResponse<QaWidget> typed = await client.Get("w").ExecuteAsync<QaWidget>();

        Assert.Equal(["""{"displayName":"Ada","count":3}"""], handler.Bodies);
        Assert.True(response.IsSuccessful);
        Assert.Equal("Grace", typed.Data?.DisplayName);
        Assert.Equal(9, typed.Data?.Count);
    }

    [Fact(DisplayName = "A7: with reflection enabled and no resolver, AppConfig round-trips as before")]
    public void a7_app_config_without_resolver()
    {
        Assert.True(JsonSerializer.IsReflectionEnabledByDefault);
        string directory = NewDirectory();
        try
        {
            string path = Path.Combine(directory, "app.config");
            AppConfig<QaWidget> first = new(new JsonConfigFileProvider(), path);
            first.Value.DisplayName = "Ada";
            first.Value.Count = 3;
            first.Save();

            AppConfig<QaWidget> second = new(new JsonConfigFileProvider(), path);

            Assert.Equal("Ada", second.Value.DisplayName);
            Assert.Equal(3, second.Value.Count);
            Assert.Contains("\"DisplayName\": \"Ada\"", File.ReadAllText(path));
        }
        finally
        {
            Delete(directory);
        }
    }

    [Fact(DisplayName = "A7: with reflection enabled and no resolver, typed job arguments reach the job")]
    public async Task a7_job_arguments_without_resolver()
    {
        Assert.True(JsonSerializer.IsReflectionEnabledByDefault);
        await using JobHost host = new(jobs => jobs.AddJob<QaTypedJob, QaArgs>());
        await host.Server.StartAsync();

        string id = await host.Client.EnqueueAsync<QaTypedJob, QaArgs>(new QaArgs { Value = "plain" });
        JobRecord record = await host.WaitFinishedAsync(id);

        Assert.Equal(JobState.Succeeded, record.State);
        Assert.Equal("""{"value":"plain"}""", record.SerializedArgs);
        Assert.Equal("typed:plain", host.Log.Ran[id]);
    }

    // ================================================================== A8

    [Fact(DisplayName = "A8: dispatching a request with no registered handler throws InvalidOperationException naming its type")]
    public async Task a8_missing_handler()
    {
        ServiceContainer container = new();
        container.AddQueryHandler<PingQuery, string, PingHandler>();
        using IServiceScope scope = container.CreateScope();
        IDispatcher dispatcher = scope.Resolver.GetRequiredService<IDispatcher>();

        InvalidOperationException query = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            dispatcher.Query(new UnregisteredQuery())
        );
        InvalidOperationException command = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            dispatcher.Execute(new UnregisteredCommand())
        );
        InvalidOperationException result = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            dispatcher.Execute(new UnregisteredResultCommand())
        );

        Assert.Contains(nameof(UnregisteredQuery), query.Message);
        Assert.Contains(nameof(UnregisteredCommand), command.Message);
        Assert.Contains(nameof(UnregisteredResultCommand), result.Message);
    }

    [Fact(DisplayName = "A8: a handler's exception reaches the caller with its own type")]
    public async Task a8_handler_exception_is_not_wrapped()
    {
        ServiceContainer container = new();
        container.AddQueryHandler<SyncThrowQuery, int, SyncThrowHandler>();
        container.AddQueryHandler<AsyncThrowQuery, int, AsyncThrowHandler>();
        container.AddCommandHandler<ThrowCommand, ThrowCommandHandler>();
        container.AddCommandHandler<ThrowResultCommand, int, ThrowResultHandler>();
        using IServiceScope scope = container.CreateScope();
        IDispatcher dispatcher = scope.Resolver.GetRequiredService<IDispatcher>();

        // ThrowsAsync demands the exact type, so a TargetInvocationException or an AggregateException fails it.
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => dispatcher.Query(new SyncThrowQuery()));
        await Assert.ThrowsAsync<FormatException>(() => dispatcher.Query(new AsyncThrowQuery()));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => dispatcher.Execute(new ThrowCommand()));
        await Assert.ThrowsAsync<DivideByZeroException>(() => dispatcher.Execute(new ThrowResultCommand()));
    }

    [Fact(DisplayName = "A8: registering a different second handler for one request type throws")]
    public async Task a8_different_second_handler_throws()
    {
        ServiceContainer container = new();
        SaveLog log = new();
        container.AddSingleton(log);
        container.AddQueryHandler<PingQuery, string, PingHandler>();
        container.AddCommandHandler<SaveCommand, SaveHandler>();
        container.AddCommandHandler<AddCommand, int, SumHandler>();

        Assert.Throws<InvalidOperationException>(() => container.AddQueryHandler<PingQuery, string, OtherPingHandler>());
        Assert.Throws<InvalidOperationException>(() => container.AddCommandHandler<SaveCommand, OtherSaveHandler>());
        Assert.Throws<InvalidOperationException>(() => container.AddCommandHandler<AddCommand, int, OtherAddHandler>());

        // The first registration still stands.
        using IServiceScope scope = container.CreateScope();
        IDispatcher dispatcher = scope.Resolver.GetRequiredService<IDispatcher>();
        Assert.Equal("pong", await dispatcher.Query(new PingQuery()));
        Assert.Equal(5, await dispatcher.Execute(new AddCommand(2, 3)));
    }

    // ================================================================== A9

    private static readonly string TypedLegacy = typeof(QaTypedJob).AssemblyQualifiedName!;

    [Fact(
        DisplayName = "A9: a stored job name in FullName, AssemblyName form or in legacy assembly-qualified form runs a registered job"
    )]
    public async Task a9_stored_job_names()
    {
        Assert.Contains("Version=", TypedLegacy);
        Assert.Contains("Culture=", TypedLegacy);
        Assert.Contains("PublicKeyToken=", TypedLegacy);
        await using JobHost host = new(jobs => jobs.AddJob<QaPlainJob>());
        string[] names =
        [
            StoredName(typeof(QaPlainJob)),
            typeof(QaPlainJob).AssemblyQualifiedName!,
            OtherVersion(typeof(QaPlainJob).AssemblyQualifiedName!),
        ];
        string[] ids = [.. names.Select(_ => Guid.NewGuid().ToString("N"))];
        for (int i = 0; i < names.Length; i++)
            await host.StoreAsync(ids[i], names[i]);

        await host.Server.StartAsync();

        foreach (string id in ids)
        {
            JobRecord record = await host.WaitFinishedAsync(id);
            Assert.Equal(JobState.Succeeded, record.State);
            Assert.Equal("untyped", host.Log.Ran[id]);
        }
    }

    [Fact(DisplayName = "A9: a typed job whose stored arguments are null runs its untyped ExecuteAsync")]
    public async Task a9_null_arguments_run_untyped()
    {
        await using JobHost host = new(jobs => jobs.AddJob<QaTypedJob, QaArgs>());
        string noArgs = Guid.NewGuid().ToString("N");
        string jsonNull = Guid.NewGuid().ToString("N");
        await host.StoreAsync(noArgs, StoredName(typeof(QaTypedJob)), StoredName(typeof(QaArgs)), null);
        await host.StoreAsync(jsonNull, StoredName(typeof(QaTypedJob)), StoredName(typeof(QaArgs)), "null");

        await host.Server.StartAsync();

        foreach (string id in new[] { noArgs, jsonNull })
        {
            JobRecord record = await host.WaitFinishedAsync(id);
            Assert.Equal(JobState.Succeeded, record.State);
            Assert.Equal("untyped", host.Log.Ran[id]);
        }
    }

    [Fact(DisplayName = "A9: a typed job whose stored arguments name differs from the registered one fails naming both")]
    public async Task a9_mismatched_arguments_name_fails()
    {
        await using JobHost host = new(jobs => jobs.AddJob<QaTypedJob, QaArgs>());
        const string stored = "Some.Other.Args, Some.Other";
        string id = Guid.NewGuid().ToString("N");
        await host.StoreAsync(id, StoredName(typeof(QaTypedJob)), stored, """{"value":"x"}""");

        await host.Server.StartAsync();
        JobRecord record = await host.WaitFinishedAsync(id);

        Assert.Equal(JobState.Failed, record.State);
        Assert.Contains(stored, record.LastError);
        Assert.Contains(typeof(QaArgs).FullName!, record.LastError);
        Assert.False(host.Log.Ran.ContainsKey(id));
    }

    [Fact(DisplayName = "A9: a typed record with legacy job and arguments names runs typed")]
    public async Task a9_legacy_typed_record_runs_typed()
    {
        await using JobHost host = new(jobs => jobs.AddJob<QaTypedJob, QaArgs>());
        string id = Guid.NewGuid().ToString("N");
        await host.StoreAsync(id, TypedLegacy, typeof(QaArgs).AssemblyQualifiedName, """{"value":"legacy"}""");

        await host.Server.StartAsync();
        JobRecord record = await host.WaitFinishedAsync(id);

        Assert.Equal(JobState.Succeeded, record.State);
        Assert.Equal("typed:legacy", host.Log.Ran[id]);
    }

    [Fact(DisplayName = "A9: a typed record whose generic arguments type was stored under another assembly version runs typed")]
    public async Task a9_generic_arguments_under_another_version_run_typed()
    {
        await using JobHost host = new(jobs => jobs.AddJob<QaListJob, List<QaArgs>>());
        string registered = StoredName(typeof(List<QaArgs>));
        string stored = OtherVersion(registered);
        string id = Guid.NewGuid().ToString("N");
        await host.StoreAsync(id, StoredName(typeof(QaListJob)), stored, """[{"value":"a"},{"value":"b"}]""");

        await host.Server.StartAsync();
        JobRecord record = await host.WaitFinishedAsync(id);

        Assert.Equal(JobState.Succeeded, record.State);
        Assert.Equal("typed:a,b", host.Log.Ran[id]);
    }

    // ================================================================== A10

    private static void AssertNamesTypeAndAddJob(InvalidOperationException exception, Type type)
    {
        Assert.Contains(type.Name, exception.Message);
        Assert.Contains("AddJob", exception.Message);
    }

    [Fact(
        DisplayName = "A10: enqueueing, scheduling, recurring and continuing a job type with no registration throws naming it and AddJob"
    )]
    public async Task a10_client_refuses_unregistered_job_types()
    {
        await using JobHost host = new(jobs => jobs.AddJob<QaPlainJob>());
        IJobClient client = host.Client;
        string parent = await client.EnqueueAsync<QaPlainJob>();

        AssertNamesTypeAndAddJob(
            await Assert.ThrowsAsync<InvalidOperationException>(() => client.EnqueueAsync<QaOrphanJob>()),
            typeof(QaOrphanJob)
        );
        AssertNamesTypeAndAddJob(
            await Assert.ThrowsAsync<InvalidOperationException>(() => client.ScheduleAsync<QaOrphanJob>(TimeSpan.FromHours(1))),
            typeof(QaOrphanJob)
        );
        AssertNamesTypeAndAddJob(
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                client.ScheduleAsync<QaOrphanJob>(DateTime.UtcNow.AddHours(1))
            ),
            typeof(QaOrphanJob)
        );
        AssertNamesTypeAndAddJob(
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                client.AddRecurringAsync<QaOrphanJob>("orphan", "0 0 1 1 *")
            ),
            typeof(QaOrphanJob)
        );
        AssertNamesTypeAndAddJob(
            await Assert.ThrowsAsync<InvalidOperationException>(() => client.ContinueWithAsync<QaOrphanJob>(parent)),
            typeof(QaOrphanJob)
        );
        AssertNamesTypeAndAddJob(
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                client.EnqueueAsync<QaOrphanTypedJob, QaArgs>(new QaArgs())
            ),
            typeof(QaOrphanTypedJob)
        );
        AssertNamesTypeAndAddJob(
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                client.ScheduleAsync<QaOrphanTypedJob, QaArgs>(new QaArgs(), TimeSpan.FromHours(1))
            ),
            typeof(QaOrphanTypedJob)
        );
        AssertNamesTypeAndAddJob(
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                client.AddRecurringAsync<QaOrphanTypedJob, QaArgs>("orphan-typed", "0 0 1 1 *", new QaArgs())
            ),
            typeof(QaOrphanTypedJob)
        );
        AssertNamesTypeAndAddJob(
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                client.ContinueWithAsync<QaOrphanTypedJob, QaArgs>(parent, new QaArgs())
            ),
            typeof(QaOrphanTypedJob)
        );
    }

    [Fact(DisplayName = "A10: JobServer.StartAsync logs an Error naming each stored job name that has no registration")]
    public async Task a10_start_logs_each_unregistered_stored_name()
    {
        await using JobHost host = new(jobs => jobs.AddJob<QaPlainJob>());
        DateTime later = DateTime.UtcNow.AddDays(1);
        string[] names = ["Gone.Scheduled, Gone", "Gone.Waiting, Gone", "Gone.Retry, Gone", "Gone.Recurring, Gone"];
        await host.StoreAsync("s", names[0], state: JobState.Scheduled, scheduledAt: later);
        await host.StoreAsync("w", names[1], state: JobState.AwaitingParent, parent: "nobody");
        await host.StoreAsync("r", names[2], state: JobState.Failed, maxRetries: 3, nextRetryAt: later);
        await host.Storage.UpsertRecurringJobAsync(
            new RecurringJobRecord
            {
                Id = "gone-recurring",
                JobTypeName = names[3],
                CronExpression = "0 0 1 1 *",
                CreatedAt = DateTime.UtcNow,
                NextExecutionAt = later,
            }
        );

        await host.Server.StartAsync();
        DateTime limit = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < limit && !names.All(n => host.Logs.Errors.Any(e => e.Contains(n, StringComparison.Ordinal))))
            await Task.Delay(20);

        foreach (string name in names)
            Assert.Contains(host.Logs.Errors, e => e.Contains(name, StringComparison.Ordinal));
        Assert.DoesNotContain(host.Logs.Errors, e => e.Contains(StoredName(typeof(QaPlainJob)), StringComparison.Ordinal));
    }

    [Fact(DisplayName = "A10: an execution of an unregistered job fails with the message and is not retried")]
    public async Task a10_execution_fails_without_retry()
    {
        await using JobHost host = new(jobs => jobs.AddJob<QaPlainJob>());
        const string name = "Gone.Job, Gone";
        await host.StoreAsync("gone", name, maxRetries: 3);

        await host.Server.StartAsync();
        JobRecord failed = await host.WaitAsync("gone", r => r.State == JobState.Failed);
        await Task.Delay(500);
        JobRecord later = (await host.Storage.GetJobAsync("gone"))!;

        Assert.Contains(name, failed.LastError);
        Assert.Contains("AddJob", failed.LastError);
        Assert.Null(failed.NextRetryAt);
        Assert.Equal(0, failed.RetryCount);
        Assert.Equal(JobState.Failed, later.State);
        Assert.Equal(0, later.RetryCount);
        Assert.Null(later.NextRetryAt);
    }

    [Fact(DisplayName = "A10: TriggerRecurringAsync of a recurring job with no registration throws")]
    public async Task a10_trigger_throws()
    {
        await using JobHost host = new(jobs => jobs.AddJob<QaPlainJob>());
        const string name = "Gone.Recurring, Gone";
        await host.Storage.UpsertRecurringJobAsync(
            new RecurringJobRecord
            {
                Id = "gone",
                JobTypeName = name,
                CronExpression = "0 0 1 1 *",
                CreatedAt = DateTime.UtcNow,
                NextExecutionAt = DateTime.UtcNow.AddDays(1),
            }
        );

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            host.Client.TriggerRecurringAsync("gone")
        );

        Assert.Contains(name, exception.Message);
        Assert.Contains("AddJob", exception.Message);
    }

    [Fact(
        DisplayName = "A10: AddJob<TJob>() on a type implementing IJob<TArgs> throws at registration naming AddJob<TJob, TArgs>()"
    )]
    public void a10_untyped_registration_of_typed_job_throws()
    {
        ServiceContainer container = new();
        JobsBuilder builder = container.AddJobs();

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => builder.AddJob<QaTypedJob>());

        Assert.Contains("AddJob<TJob, TArgs>()", exception.Message);
    }

    // ================================================================== A11

    [Fact(
        DisplayName = "A11: Darkraise.Api's AddQueryHandler and AddCommandHandler dispatch through MS DI with the core Dispatcher"
    )]
    public async Task a11_api_handlers_dispatch()
    {
        DarkraiseApiBuilder builder = DarkraiseApi.CreateBuilder([]);
        SaveLog log = new();
        builder.Services.AddSingleton(log);
        builder.AddQueryHandler<PingQuery, string, PingHandler>();
        builder.AddCommandHandler<SaveCommand, SaveHandler>();
        builder.AddCommandHandler<AddCommand, int, SumHandler>();
        await using ServiceProvider provider = builder.Services.BuildServiceProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();

        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        Assert.IsType<Dispatcher>(dispatcher);
        Assert.Equal("pong", await dispatcher.Query(new PingQuery()));
        await dispatcher.Execute(new SaveCommand());
        Assert.Equal(1, log.Saved);
        Assert.Equal(5, await dispatcher.Execute(new AddCommand(2, 3)));
    }

    [Fact(DisplayName = "A11: an action registered with AddBusinessAction resolves by its IBusinessAction sub-interface")]
    public async Task a11_api_business_action_resolves_by_sub_interface()
    {
        DarkraiseApiBuilder builder = DarkraiseApi.CreateBuilder([]);
        builder.AddBusinessAction<GreetAction>();
        await using ServiceProvider provider = builder.Services.BuildServiceProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();

        IGreetAction action = scope.ServiceProvider.GetRequiredService<IGreetAction>();

        Assert.IsType<GreetAction>(action);
        Assert.Equal("hello", await action.Handle());
    }

    // ================================================================== A13, A14, A19

    [Fact(DisplayName = "A13: GetLoadableTypes is gone from core and is an internal helper in Win32UI and WpfEx")]
    public void a13_get_loadable_types_moved()
    {
        Assembly core = typeof(Dispatcher).Assembly;
        MethodInfo[] inCore =
        [
            .. core.GetTypes()
                .SelectMany(t =>
                    t.GetMethods(
                        BindingFlags.Public
                            | BindingFlags.NonPublic
                            | BindingFlags.Static
                            | BindingFlags.Instance
                            | BindingFlags.DeclaredOnly
                    )
                )
                .Where(m => m.Name == "GetLoadableTypes"),
        ];
        Assert.Empty(inCore);

        Type extensions = core.GetType("Darkraise.Extensions.AssemblyExtensions", throwOnError: true)!;
        Assert.DoesNotContain(
            extensions.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance),
            m =>
                m.GetParameters().Any(p => p.ParameterType == typeof(ReflectionTypeLoadException)) || m.Name == "GetLoadableTypes"
        );

        string src = Path.Combine(RepositoryRoot(), "src");
        foreach (string project in new[] { "Darkraise.Win32UI", "Darkraise.WpfEx" })
        {
            string[] declaring =
            [
                .. Directory
                    .EnumerateFiles(Path.Combine(src, project), "*.cs", SearchOption.AllDirectories)
                    .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                    .Where(f => Regex.IsMatch(File.ReadAllText(f), @"static\s+[\w<>\[\],? ]+\s+GetLoadableTypes\s*\(")),
            ];
            string declaringFile = Assert.Single(declaring);
            string text = File.ReadAllText(declaringFile);
            Assert.Matches(@"internal\s+static\s+class\s+\w+", text);
            Assert.DoesNotMatch(@"public\s+(static\s+)?class", text);
        }

        foreach (string file in Directory.EnumerateFiles(Path.Combine(src, "Darkraise"), "*.cs", SearchOption.AllDirectories))
        {
            if (!file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                Assert.DoesNotContain("GetLoadableTypes", File.ReadAllText(file));
        }
    }

    [Fact(DisplayName = "A14: FormUrlEncodedSerializer is deleted")]
    public void a14_form_url_encoded_serializer_deleted()
    {
        Assert.DoesNotContain(typeof(Dispatcher).Assembly.GetTypes(), t => t.Name == "FormUrlEncodedSerializer");
        string[] mentions =
        [
            .. Directory
                .EnumerateFiles(Path.Combine(RepositoryRoot(), "src"), "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                .Where(f => Regex.IsMatch(File.ReadAllText(f), @"\bFormUrlEncodedSerializer\b")),
        ];
        Assert.Empty(mentions);
    }

    [Fact(DisplayName = "A19: IniFileSerializer has no generic Serialize or Deserialize")]
    public void a19_ini_file_serializer_has_no_generic_members()
    {
        Type serializer = typeof(Dispatcher).Assembly.GetType("Darkraise.Text.Ini.IniFileSerializer", throwOnError: true)!;
        MethodInfo[] methods = serializer.GetMethods(
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly
        );

        Assert.DoesNotContain(methods, m => m.IsGenericMethodDefinition && m.Name is "Serialize" or "Deserialize");
        Assert.DoesNotContain(methods, m => m.IsGenericMethodDefinition);
        Assert.Contains(methods, m => m.Name == "Serialize" && !m.IsGenericMethodDefinition);
    }

    // ================================================================== A15

    [Fact(DisplayName = "A15: darkraise-aot's check count equals both workflows' --minimum-expected-checks")]
    public void a15_check_count_matches_workflows()
    {
        int count = CheckRegistry.All.Count;
        string workflows = Path.Combine(RepositoryRoot(), ".github", "workflows");
        foreach (string file in new[] { "portable-tests.yml", "ci.yml" })
        {
            int[] minimums =
            [
                .. Regex
                    .Matches(File.ReadAllText(Path.Combine(workflows, file)), @"--minimum-expected-checks\s+(\d+)")
                    .Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)),
            ];
            Assert.NotEmpty(minimums);
            Assert.All(minimums, minimum => Assert.Equal(count, minimum));
        }
    }

    [Fact(DisplayName = "A15: ModuleGuard fails while a folder of its fixed list has no check in it or below it")]
    public void a15_module_guard_needs_a_check_per_fixed_folder()
    {
        string[] fixedFolders =
        [
            "Business/Cqrs",
            "Business/Actions",
            "Jobs",
            "Net/Http",
            "Configurations",
            "Extensions",
            "Settings",
        ];
        IReadOnlyList<string> folders = ModuleGuard.Folders(Path.Combine(RepositoryRoot(), "src", "Darkraise"));
        string[] modules = [.. CheckRegistry.All.Select(c => c.Module)];
        Dictionary<string, string> none = [];
        IReadOnlyList<string> baseline = ModuleGuard.Problems(folders, modules, none);

        foreach (string folder in fixedFolders)
        {
            Assert.Contains(folder, folders);
            Assert.DoesNotContain(baseline, p => p.StartsWith(folder + ":", StringComparison.Ordinal));
            Assert.Contains(modules, m => m == folder || m.StartsWith(folder + "/", StringComparison.Ordinal));

            string[] without = [.. modules.Where(m => m != folder && !m.StartsWith(folder + "/", StringComparison.Ordinal))];
            Assert.Contains(
                ModuleGuard.Problems(folders, without, none),
                p => p.StartsWith(folder + ":", StringComparison.Ordinal)
            );

            string[] below = [.. without, folder + "/Deeper"];
            Assert.DoesNotContain(
                ModuleGuard.Problems(folders, below, none),
                p => p.StartsWith(folder + ":", StringComparison.Ordinal)
            );
        }
    }

    // ================================================================== A16

    [Fact(
        DisplayName = "A16: a RestClient with no resolver anywhere completes a non-generic request and TelegramBotClient constructs"
    )]
    public async Task a16_no_resolver_constructs_and_runs()
    {
        StubHandler handler = new((_, _) => Json("""{"ok":true}"""));
        using RestClient client = Client(new RestClientOptions(), handler);

        RestResponse response = await client.Get("ping").ExecuteAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"ok":true}""", response.Content);

        using TelegramBotClient bot = new("123456:qa-token");
        Assert.NotNull(bot);
    }

    [Fact(DisplayName = "A16: with reflection switched off the same RestClient and TelegramBotClient work")]
    public void a16_no_resolver_without_reflection() => RunWithReflectionOff(nameof(a16_inner_no_resolver));

    [Fact(Explicit = true, DisplayName = "A16: inner run, reflection off")]
    public async Task a16_inner_no_resolver()
    {
        RequireReflectionOff();
        StubHandler handler = new((_, _) => Json("""{"ok":true}"""));
        using RestClient client = Client(new RestClientOptions(), handler);

        RestResponse response = await client.Get("ping").ExecuteAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"ok":true}""", response.Content);
        using TelegramBotClient bot = new("123456:qa-token");
        Assert.NotNull(bot);
        using RestClient plain = new();
        Assert.NotNull(plain);
    }

    [Fact(DisplayName = "A16: darkraise-aot builds a RestClient with no resolver and a TelegramBotClient, JIT and native")]
    public void a16_check_app_net_module() => AssertModulePasses("Net/Http", 4, "without a resolver", "TelegramBotClient");

    // ================================================================== A17

    [Fact(DisplayName = "A17: two containers with different handlers for one query type each dispatch to their own")]
    public async Task a17_containers_do_not_share_handlers()
    {
        ServiceContainer first = new();
        ServiceContainer second = new();
        first.AddQueryHandler<PingQuery, string, PingHandler>();
        second.AddQueryHandler<PingQuery, string, OtherPingHandler>();

        using IServiceScope a = first.CreateScope();
        using IServiceScope b = second.CreateScope();

        Assert.Equal("pong", await a.Resolver.GetRequiredService<IDispatcher>().Query(new PingQuery()));
        Assert.Equal("other", await b.Resolver.GetRequiredService<IDispatcher>().Query(new PingQuery()));
    }

    [Fact(DisplayName = "A17: a second AddJobs call keeps the jobs registered before it")]
    public async Task a17_second_add_jobs_keeps_registrations()
    {
        await using JobHost host = new(jobs => jobs.AddJob<QaPlainJob>());
        host.Container.AddJobs().AddJob<QaTypedJob, QaArgs>();

        string plain = await host.Client.EnqueueAsync<QaPlainJob>();
        string typed = await host.Client.EnqueueAsync<QaTypedJob, QaArgs>(new QaArgs { Value = "later" });
        await host.Server.StartAsync();

        Assert.Equal(JobState.Succeeded, (await host.WaitFinishedAsync(plain)).State);
        Assert.Equal(JobState.Succeeded, (await host.WaitFinishedAsync(typed)).State);
        Assert.Equal("untyped", host.Log.Ran[plain]);
        Assert.Equal("typed:later", host.Log.Ran[typed]);
    }

    [Fact(DisplayName = "A17: one request type implementing two request interfaces dispatches to the handler of each")]
    public async Task a17_one_request_type_two_interfaces()
    {
        ServiceContainer container = new();
        container.AddQueryHandler<QueryAndCommand, string, QueryHandlerOfBoth>();
        container.AddCommandHandler<QueryAndCommand, int, CommandHandlerOfBoth>();
        container.AddQueryHandler<TwoResults, string, TwoResultsStringHandler>();
        container.AddQueryHandler<TwoResults, int, TwoResultsIntHandler>();
        using IServiceScope scope = container.CreateScope();
        IDispatcher dispatcher = scope.Resolver.GetRequiredService<IDispatcher>();

        Assert.Equal("as query", await dispatcher.Query<string>(new QueryAndCommand()));
        Assert.Equal(42, await dispatcher.Execute<int>(new QueryAndCommand()));
        Assert.Equal("text", await dispatcher.Query<string>(new TwoResults()));
        Assert.Equal(7, await dispatcher.Query<int>(new TwoResults()));
    }
}

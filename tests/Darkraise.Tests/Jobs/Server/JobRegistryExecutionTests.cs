using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.DependencyInjection;
using Darkraise.Jobs;
using Darkraise.Jobs.Client;
using Darkraise.Jobs.Cron;
using Darkraise.Jobs.Server;
using Darkraise.Jobs.Storage;
using Darkraise.Tests.Serialization;

namespace Darkraise.Tests.Jobs.Server;

[JsonSerializable(typeof(JobRegistryExecutionTests.TypedArgs))]
internal sealed partial class JobRegistryExecutionJsonContext : JsonSerializerContext;

public sealed class JobRegistryExecutionTests : IDisposable
{
    public sealed class JobLog
    {
        public ConcurrentQueue<string> Calls { get; } = new();
    }

    public sealed class PlainJob(JobLog log) : IJob
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
        {
            log.Calls.Enqueue("plain");
            return Task.CompletedTask;
        }
    }

    public sealed class TypedArgs
    {
        public int N { get; set; }
    }

    public sealed class OtherArgs;

    public sealed class GenericArgs<T>
    {
        public T? Value { get; set; }
    }

    public sealed class TypedJob(JobLog log) : IJob<TypedArgs>
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
        {
            log.Calls.Enqueue("untyped");
            return Task.CompletedTask;
        }

        public Task ExecuteAsync(TypedArgs args, JobContext context, CancellationToken cancellationToken = default)
        {
            log.Calls.Enqueue($"typed {args.N}");
            return Task.CompletedTask;
        }
    }

    public sealed class MultiJob : IJob<TypedArgs>, IJob<OtherArgs>
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task ExecuteAsync(TypedArgs args, JobContext context, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task ExecuteAsync(OtherArgs args, JobContext context, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    public sealed class GenericJob(JobLog log) : IJob<GenericArgs<int>>
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
        {
            log.Calls.Enqueue("generic untyped");
            return Task.CompletedTask;
        }

        public Task ExecuteAsync(GenericArgs<int> args, JobContext context, CancellationToken cancellationToken = default)
        {
            log.Calls.Enqueue($"generic {args.Value}");
            return Task.CompletedTask;
        }
    }

    private readonly string _testDir = Path.Combine(
        Path.GetTempPath(),
        "darkraise_registry_exec_" + Guid.NewGuid().ToString("N")[..8]
    );
    private readonly FileJobStorage _storage;
    private readonly JobsOptions _options = new() { MaxRetries = 3, JobTimeout = TimeSpan.FromSeconds(5) };
    private readonly JobLog _log = new();

    public JobRegistryExecutionTests()
    {
        _storage = new FileJobStorage(new FileStorageOptions { Directory = _testDir });
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDir))
        {
            try
            {
                Directory.Delete(_testDir, true);
            }
            catch { }
        }
    }

    private static string ShortName(Type type) => $"{type.FullName}, {type.Assembly.GetName().Name}";

    private static string LegacyName(Type type, string version) =>
        $"{type.FullName}, {type.Assembly.GetName().Name}, Version={version}, Culture=neutral, PublicKeyToken=null";

    private ServiceContainer Container(Action<JobsBuilder> register, Action<JobsOptions>? configure = null)
    {
        var container = new ServiceContainer();
        container.AddSingleton(_log);
        register(container.AddJobs(configure ?? (_ => { })).UseStorage(_storage));
        return container;
    }

    private JobExecutor Executor(ServiceContainer container) =>
        new(container, _storage, _options, null, container.GetRequiredService<JobRegistry>());

    private async Task<JobRecord> StoreAsync(string id, string jobName, string? argsName = null, string? args = null)
    {
        var job = new JobRecord
        {
            Id = id,
            JobTypeName = jobName,
            ArgsTypeName = argsName,
            SerializedArgs = args,
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 3,
        };
        await _storage.CreateJobAsync(job);
        return job;
    }

    private async Task<JobRecord> RunStoredAsync(ServiceContainer container, string id)
    {
        var record = await _storage.GetJobAsync(id);
        Assert.NotNull(record);
        await Executor(container).ExecuteAsync(record, CancellationToken.None);
        var updated = await _storage.GetJobAsync(id);
        Assert.NotNull(updated);
        return updated;
    }

    [Fact]
    public async Task Typed_job_receives_its_arguments()
    {
        var resolver = new RecordingResolver(JobRegistryExecutionJsonContext.Default);
        var container = Container(b => b.AddJob<TypedJob, TypedArgs>(), o => o.TypeInfoResolver = resolver);
        var client = container.GetRequiredService<IJobClient>();

        var id = await client.EnqueueAsync<TypedJob, TypedArgs>(new TypedArgs { N = 7 });
        Assert.Contains(typeof(TypedArgs), resolver.Requested);
        var updated = await RunStoredAsync(container, id);

        Assert.Equal(JobState.Succeeded, updated.State);
        Assert.Equal(["typed 7"], _log.Calls);
    }

    [Fact]
    public async Task Executor_reads_arguments_with_its_own_resolver()
    {
        var container = Container(b => b.AddJob<TypedJob, TypedArgs>());
        await StoreAsync("own", ShortName(typeof(TypedJob)), ShortName(typeof(TypedArgs)), """{"n":4}""");
        var resolver = new RecordingResolver(JobRegistryExecutionJsonContext.Default);
        var options = new JobsOptions { JobTimeout = TimeSpan.FromSeconds(5), TypeInfoResolver = resolver };
        var record = await _storage.GetJobAsync("own");
        Assert.NotNull(record);

        await new JobExecutor(container, _storage, options, null, container.GetRequiredService<JobRegistry>()).ExecuteAsync(
            record,
            CancellationToken.None
        );

        Assert.Equal(["typed 4"], _log.Calls);
        Assert.Contains(typeof(TypedArgs), resolver.Requested);
    }

    [Fact]
    public async Task Loadable_job_not_registered_with_AddJob_fails()
    {
        var container = Container(_ => { });
        container.Register(typeof(PlainJob), typeof(PlainJob), ServiceLifetime.Scoped);
        var name = ShortName(typeof(PlainJob));
        await StoreAsync("loadable", name);

        var updated = await RunStoredAsync(container, "loadable");

        Assert.Equal(JobState.Failed, updated.State);
        Assert.Equal($"Cannot resolve job type: {name}; register it with AddJob", updated.LastError);
        Assert.Empty(_log.Calls);
    }

    [Fact]
    public async Task Public_constructor_server_reads_the_registry_from_a_scope()
    {
        var options = new JobsOptions { WorkerCount = 1, PollingInterval = TimeSpan.FromMilliseconds(50) };

        var registered = new ServiceContainer();
        registered.AddSingleton(_log);
        registered.AddJobs().AddJob<PlainJob>();
        var registeredStorage = new FileJobStorage(new FileStorageOptions { Directory = Path.Combine(_testDir, "registered") });
        var ran = await RunOnServerAsync(registered, registeredStorage, options);
        Assert.Equal(JobState.Succeeded, ran.State);
        Assert.Equal(["plain"], _log.Calls);

        var plain = new ServiceContainer();
        plain.AddSingleton(_log);
        plain.Register(typeof(PlainJob), typeof(PlainJob), ServiceLifetime.Scoped);
        var plainStorage = new FileJobStorage(new FileStorageOptions { Directory = Path.Combine(_testDir, "plain") });
        var failed = await RunOnServerAsync(plain, plainStorage, options);
        Assert.Equal(JobState.Failed, failed.State);
        Assert.Equal($"Cannot resolve job type: {ShortName(typeof(PlainJob))}; register it with AddJob", failed.LastError);
        Assert.Equal(["plain"], _log.Calls);
    }

    private static async Task<JobRecord> RunOnServerAsync(ServiceContainer container, FileJobStorage storage, JobsOptions options)
    {
        var id = await new JobClient(storage, options).EnqueueAsync<PlainJob>();
        await using var server = new JobServer(storage, container, options);
        await server.StartAsync();

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (true)
        {
            var record = await storage.GetJobAsync(id);
            Assert.NotNull(record);
            if (record.State is JobState.Succeeded or JobState.Failed)
            {
                return record;
            }

            Assert.True(DateTime.UtcNow < deadline, $"job {id} still {record.State} after 10 seconds");
            await Task.Delay(TimeSpan.FromMilliseconds(50));
        }
    }

    [Fact]
    public async Task Legacy_names_run_typed_including_generic_arguments()
    {
        var container = Container(b => b.AddJob<TypedJob, TypedArgs>().AddJob<GenericJob, GenericArgs<int>>());
        await StoreAsync(
            "legacy-typed",
            typeof(TypedJob).AssemblyQualifiedName!,
            typeof(TypedArgs).AssemblyQualifiedName!,
            """{"n":3}"""
        );
        await StoreAsync(
            "legacy-generic",
            LegacyName(typeof(GenericJob), "9.9.9.9"),
            LegacyName(typeof(GenericArgs<int>), "9.9.9.9"),
            """{"value":5}"""
        );

        var typed = await RunStoredAsync(container, "legacy-typed");
        var generic = await RunStoredAsync(container, "legacy-generic");

        Assert.Equal(JobState.Succeeded, typed.State);
        Assert.Equal(JobState.Succeeded, generic.State);
        Assert.Equal(["typed 3", "generic 5"], _log.Calls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    public async Task Null_arguments_run_untyped(string? serializedArgs)
    {
        var container = Container(b => b.AddJob<TypedJob, TypedArgs>());
        await StoreAsync("null-args", ShortName(typeof(TypedJob)), ShortName(typeof(TypedArgs)), serializedArgs);

        var updated = await RunStoredAsync(container, "null-args");

        Assert.Equal(JobState.Succeeded, updated.State);
        Assert.Equal(["untyped"], _log.Calls);
    }

    [Fact]
    public async Task Arguments_without_a_stored_type_name_run_untyped()
    {
        var container = Container(b => b.AddJob<TypedJob, TypedArgs>());
        await StoreAsync("no-args-name", ShortName(typeof(TypedJob)), null, """{"n":4}""");

        var updated = await RunStoredAsync(container, "no-args-name");

        Assert.Equal(JobState.Succeeded, updated.State);
        Assert.Equal(["untyped"], _log.Calls);
    }

    [Fact]
    public async Task Mismatched_arguments_name_fails_naming_both()
    {
        var container = Container(b => b.AddJob<TypedJob, TypedArgs>());
        var jobName = ShortName(typeof(TypedJob));
        var stored = ShortName(typeof(OtherArgs));
        await StoreAsync("mismatch", jobName, stored, "{}");

        var updated = await RunStoredAsync(container, "mismatch");

        Assert.Equal(JobState.Failed, updated.State);
        Assert.Equal(
            $"Stored arguments type {stored} does not match registered {ShortName(typeof(TypedArgs))} for job {jobName}",
            updated.LastError
        );
        Assert.Equal(1, updated.RetryCount);
        Assert.NotNull(updated.NextRetryAt);
        Assert.Empty(_log.Calls);
    }

    [Fact]
    public async Task Unregistered_job_fails_without_retry()
    {
        var container = Container(b => b.AddJob<TypedJob, TypedArgs>());
        const string name = "Gone.Job, Gone";
        await StoreAsync("gone", name);
        await _storage.CreateJobAsync(
            new JobRecord
            {
                Id = "gone-child",
                JobTypeName = ShortName(typeof(TypedJob)),
                State = JobState.AwaitingParent,
                ParentJobId = "gone",
                CreatedAt = DateTime.UtcNow,
                MaxRetries = 3,
            }
        );

        var updated = await RunStoredAsync(container, "gone");

        Assert.Equal(JobState.Failed, updated.State);
        Assert.Null(updated.NextRetryAt);
        Assert.Equal(0, updated.RetryCount);
        Assert.Equal($"Cannot resolve job type: {name}; register it with AddJob", updated.LastError);
        var child = await _storage.GetJobAsync("gone-child");
        Assert.NotNull(child);
        Assert.Equal(JobState.Failed, child.State);
    }

    [Fact]
    public async Task Enqueue_of_an_unregistered_job_throws()
    {
        var container = Container(_ => { });
        var client = container.GetRequiredService<IJobClient>();
        var expected = $"Job type {typeof(PlainJob).FullName} is not registered; register it with AddJob";

        var calls = new Func<Task>[]
        {
            () => client.EnqueueAsync<PlainJob>(),
            () => client.ScheduleAsync<PlainJob>(TimeSpan.FromMinutes(1)),
            () => client.AddRecurringAsync<PlainJob>("id", CronExpression.Predefined.Daily),
            () => client.ContinueWithAsync<PlainJob>("parent"),
        };

        foreach (var call in calls)
        {
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(call);
            Assert.Equal(expected, ex.Message);
        }
    }

    [Fact]
    public async Task Enqueue_with_arguments_other_than_the_registered_ones_throws_and_stores_nothing()
    {
        var container = Container(b => b.AddJob<MultiJob, TypedArgs>());
        var client = container.GetRequiredService<IJobClient>();
        var expected =
            $"Job type {typeof(MultiJob).FullName} is registered with arguments {typeof(TypedArgs).FullName}; "
            + $"cannot enqueue it with {typeof(OtherArgs).FullName}";

        var calls = new Func<Task>[]
        {
            () => client.EnqueueAsync<MultiJob, OtherArgs>(new OtherArgs()),
            () => client.ScheduleAsync<MultiJob, OtherArgs>(new OtherArgs(), TimeSpan.FromMinutes(1)),
            () => client.AddRecurringAsync<MultiJob, OtherArgs>("id", CronExpression.Predefined.Daily, new OtherArgs()),
            () => client.ContinueWithAsync<MultiJob, OtherArgs>("parent", new OtherArgs()),
        };

        foreach (var call in calls)
        {
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(call);
            Assert.Equal(expected, ex.Message);
        }

        foreach (var state in new[] { JobState.Enqueued, JobState.Scheduled, JobState.AwaitingParent })
            Assert.Empty(await _storage.GetJobsByStateAsync(state));
        Assert.Empty(await _storage.GetAllRecurringJobsAsync());
    }

    [Fact]
    public async Task No_resolver_round_trips_arguments_by_reflection()
    {
        var container = Container(b => b.AddJob<TypedJob, TypedArgs>());
        Assert.Null(container.GetRequiredService<JobsOptions>().TypeInfoResolver);
        var client = container.GetRequiredService<IJobClient>();

        var id = await client.EnqueueAsync<TypedJob, TypedArgs>(new TypedArgs { N = 7 });
        var updated = await RunStoredAsync(container, id);

        Assert.Equal(JobState.Succeeded, updated.State);
        Assert.Equal(["typed 7"], _log.Calls);
    }
}

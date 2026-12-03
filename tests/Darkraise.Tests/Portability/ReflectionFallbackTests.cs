using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Darkraise.Configurations;
using Darkraise.DependencyInjection;
using Darkraise.Extensions;
using Darkraise.Jobs;
using Darkraise.Jobs.Server;
using Darkraise.Jobs.Storage;
using Darkraise.Net.Http;
using Darkraise.Serialization;

namespace Darkraise.Tests.Portability;

// The framework host runs with reflection-based JSON off, so the tests of the reflection fallback stay on xUnit.
public sealed class ReflectionFallbackTests : IDisposable
{
    private readonly string _directory;
    private readonly FileJobStorage _storage;
    private readonly JobsOptions _options = new() { MaxRetries = 3, JobTimeout = TimeSpan.FromSeconds(5) };
    private readonly JobLog _log = new();

    public ReflectionFallbackTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"darkraise-config-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
        _storage = new FileJobStorage(new FileStorageOptions { Directory = Path.Combine(_directory, "jobs") });
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
        GC.SuppressFinalize(this);
    }

    private string TempPath(string fileName) => Path.Combine(_directory, fileName);

    public sealed class JobLog
    {
        public ConcurrentQueue<string> Calls { get; } = new();
    }

    public sealed class TypedArgs
    {
        public int N { get; set; }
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

    private ServiceContainer Container(Action<JobsBuilder> register, Action<JobsOptions>? configure = null)
    {
        var container = new ServiceContainer();
        container.AddSingleton(_log);
        register(container.AddJobs(configure ?? (_ => { })).UseStorage(_storage));
        return container;
    }

    private JobExecutor Executor(ServiceContainer container) =>
        new(container, _storage, _options, null, container.GetRequiredService<JobRegistry>());

    private async Task<JobRecord> RunStoredAsync(ServiceContainer container, string id)
    {
        var record = await _storage.GetJobAsync(id);
        Assert.NotNull(record);
        await Executor(container).ExecuteAsync(record, CancellationToken.None);
        var updated = await _storage.GetJobAsync(id);
        Assert.NotNull(updated);
        return updated;
    }

    private sealed class RestStubHandler : HttpMessageHandler
    {
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            if (request.Content is not null)
            {
                Body = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"value\":4}", Encoding.UTF8, "application/json"),
            };
        }
    }

    private static RestClient Client(RestClientOptions options, RestStubHandler stub)
    {
        options.BaseUrl = new Uri("http://stub/");
        return new RestClient(options, TimeProvider.System, stub);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            if (request.Content is not null)
            {
                Body = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"value\":7}", Encoding.UTF8, "application/json"),
            };
        }
    }

    [Fact]
    public void No_resolver_round_trips_through_reflection()
    {
        var path = TempPath("reflection.json");
        var first = new AppConfig<PortConfig>(new JsonConfigFileProvider(), path);
        first.Value.Port = 9090;
        first.Save();

        var second = new AppConfig<PortConfig>(new JsonConfigFileProvider(), path);

        Assert.Equal(9090, second.Value.Port);
    }

    [Fact]
    public async Task Null_options_fall_back_to_reflection()
    {
        var stub = new StubHandler();
        using var client = new HttpClient(stub);

        var result = await client.PostAsync<Payload, Payload>("http://stub/x", new Payload { Value = 7 });

        Assert.Equal("{\"value\":7}", stub.Body);
        Assert.Equal(7, result!.Value);
    }

    [Fact]
    public void Reflection_without_resolver_round_trips_an_unlisted_type()
    {
        var options = JsonResolution.Create(new JsonSerializerOptions(), null, false, reflectionEnabled: true);

        var json = JsonSerializer.Serialize(new Unlisted { Name = "a" }, JsonResolution.For<Unlisted>(options));
        var back = JsonSerializer.Deserialize(json, JsonResolution.For<Unlisted>(options));

        Assert.Equal("{\"Name\":\"a\"}", json);
        Assert.Equal("a", back!.Name);
    }

    [Fact]
    public async Task No_resolver_falls_back_to_reflection()
    {
        var stub = new RestStubHandler();
        using var client = Client(new RestClientOptions(), stub);

        var response = await client.Post("x").WithJsonBody(new NetPayload { Value = 3 }).ExecuteAsync<NetPayload>();

        Assert.Contains("3", stub.Body);
        Assert.Equal(4, response.Data!.Value);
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

file sealed class PortConfig
{
    public int Port { get; set; }
}

file sealed class Payload
{
    public int Value { get; set; }
}

file sealed class Unlisted
{
    public string? Name { get; set; }
}

file sealed class NetPayload
{
    public int Value { get; set; }
}

using System.Net;
using System.Text;
using System.Text.Json;
using Darkraise.Configurations;
using Darkraise.Extensions;
using Darkraise.Serialization;

namespace Darkraise.Tests.Portability;

// The framework host runs with reflection-based JSON off, so the tests of the reflection fallback stay on xUnit.
public sealed class ReflectionFallbackTests : IDisposable
{
    private readonly string _directory;

    public ReflectionFallbackTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"darkraise-config-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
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

using System.Text.Json.Serialization;
using Darkraise.Configurations;
using Darkraise.Tests.Serialization;

namespace Darkraise.Tests.Configurations;

public class JsonConfigFileProviderTests : IDisposable
{
    private readonly string _directory;
    private readonly JsonConfigFileProvider _provider = new();

    public JsonConfigFileProviderTests()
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

    private sealed class SampleConfig
    {
        public string Name { get; set; } = "";
        public int Count { get; set; }
    }

    [Fact]
    public async Task WriteConfigAsync_ReadConfigAsync_RoundTrips()
    {
        var path = TempPath("roundtrip.json");
        var config = new SampleConfig { Name = "alpha", Count = 42 };

        await _provider.WriteConfigAsync(path, config);
        var loaded = await _provider.ReadConfigAsync<SampleConfig>(path);

        Assert.Equal(config.Name, loaded.Name);
        Assert.Equal(config.Count, loaded.Count);
    }

    [Fact]
    public async Task WriteConfigAsync_DoesNotLeaveTempFileBehind()
    {
        var path = TempPath("notemp.json");

        await _provider.WriteConfigAsync(path, new SampleConfig());

        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void WriteConfig_ReadConfig_SyncRoundTrips()
    {
        var path = TempPath("sync.json");

        _provider.WriteConfig(path, new SampleConfig { Name = "beta", Count = 7 });
        var loaded = _provider.ReadConfig<SampleConfig>(path);

        Assert.Equal("beta", loaded.Name);
        Assert.Equal(7, loaded.Count);
    }

    [Fact]
    public async Task WriteConfigAsync_CreatesMissingDirectory()
    {
        var path = Path.Combine(_directory, "nested", "deeper", "config.json");

        await _provider.WriteConfigAsync(path, new SampleConfig { Name = "gamma" });

        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task Resolver_round_trips_a_context_type()
    {
        var path = TempPath("context.json");
        var resolver = new RecordingResolver(PortConfigContext.Default);
        var provider = new JsonConfigFileProvider(resolver);

        await provider.WriteConfigAsync(path, new PortConfig { Port = 8080 });
        var loaded = await provider.ReadConfigAsync<PortConfig>(path);

        Assert.Equal(8080, loaded.Port);
        Assert.Contains(typeof(PortConfig), resolver.Requested);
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
}

public sealed class PortConfig
{
    public int Port { get; set; }
}

[JsonSerializable(typeof(PortConfig))]
internal sealed partial class PortConfigContext : JsonSerializerContext;

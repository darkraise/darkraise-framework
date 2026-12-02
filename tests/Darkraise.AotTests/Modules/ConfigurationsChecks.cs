using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.Configurations;

namespace Darkraise.AotTests.Modules;

internal sealed class ListedConfig
{
    public int Port { get; set; }
}

internal sealed class UnlistedConfig
{
    public int Port { get; set; }
}

[JsonSerializable(typeof(ListedConfig))]
internal sealed partial class ConfigurationsChecksContext : JsonSerializerContext;

internal static class ConfigurationsChecks
{
    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Configurations", "AppConfig file round-trips through a context", RoundTrip));
        checks.Add(new("Configurations", "Unlisted config type follows the runtime", Unlisted));
    }

    private static void RoundTrip(CheckContext context)
    {
        string path = Path.Combine(context.CreateTempDirectory(), "listed.json");
        var provider = new JsonConfigFileProvider(ConfigurationsChecksContext.Default);
        var first = new AppConfig<ListedConfig>(provider, path);
        first.Value.Port = 8080;
        first.Save();

        var second = new AppConfig<ListedConfig>(provider, path);
        context.Require(second.Value.Port == 8080, $"read back port {second.Value.Port}, expected 8080");
    }

    private static void Unlisted(CheckContext context)
    {
        string path = Path.Combine(context.CreateTempDirectory(), "unlisted.json");
        var provider = new JsonConfigFileProvider(ConfigurationsChecksContext.Default);
        if (JsonSerializer.IsReflectionEnabledByDefault)
        {
            provider.WriteConfig(path, new UnlistedConfig { Port = 9090 });
            var back = provider.ReadConfig<UnlistedConfig>(path);
            context.Require(back.Port == 9090, $"read back port {back.Port}, expected 9090");
            return;
        }

        try
        {
            provider.WriteConfig(path, new UnlistedConfig { Port = 9090 });
            context.Require(false, "writing an unlisted config type did not throw");
        }
        catch (NotSupportedException ex)
        {
            context.Require(
                ex.Message.Contains(nameof(UnlistedConfig), StringComparison.Ordinal),
                $"message lacks the type: {ex.Message}"
            );
        }
    }
}

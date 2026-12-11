using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.Settings;

namespace Darkraise.AotTests.Modules;

internal sealed class ListedSection
{
    public string Name { get; set; } = "";
}

internal sealed class UnlistedSection
{
    public string Name { get; set; } = "";
}

[JsonSerializable(typeof(ListedSection))]
internal sealed partial class SettingsChecksContext : JsonSerializerContext;

internal static class SettingsChecks
{
    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Settings", "SettingsStore section round-trips through a context", RoundTrip));
        checks.Add(new("Settings", "Unlisted section type follows the runtime", Unlisted));
    }

    private static SettingsStore Store(string path) =>
        new(new SettingsOptions { FilePath = path, TypeInfoResolver = SettingsChecksContext.Default });

    private static void RoundTrip(CheckContext context)
    {
        string path = Path.Combine(context.CreateTempDirectory(), "settings.json");
        var first = Store(path);
        first.Section<ListedSection>().Settings.Name = "native";
        first.Save();

        string name = Store(path).Section<ListedSection>().Settings.Name;
        context.Require(name == "native", $"read back name '{name}', expected 'native'");
    }

    private static void Unlisted(CheckContext context)
    {
        string path = Path.Combine(context.CreateTempDirectory(), "settings.json");
        if (JsonSerializer.IsReflectionEnabledByDefault)
        {
            var first = Store(path);
            first.Section<UnlistedSection>().Settings.Name = "jit";
            first.Save();
            string name = Store(path).Section<UnlistedSection>().Settings.Name;
            context.Require(name == "jit", $"read back name '{name}', expected 'jit'");
            return;
        }

        try
        {
            Store(path).Section<UnlistedSection>();
            context.Require(false, "an unlisted section type did not throw");
        }
        catch (NotSupportedException ex)
        {
            context.Require(
                ex.Message.Contains(nameof(UnlistedSection), StringComparison.Ordinal),
                $"message lacks the type: {ex.Message}"
            );
        }
    }
}

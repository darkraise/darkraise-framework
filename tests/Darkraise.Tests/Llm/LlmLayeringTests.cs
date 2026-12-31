using Darkraise.DependencyInjection;
using Darkraise.Imaging.Tests.Architecture;
using Darkraise.Inference;
using Darkraise.Llm;
using Darkraise.Llm.Anthropic;
using Darkraise.Llm.Http;
using Darkraise.Llm.OpenAi;
using Darkraise.Llm.Schemas;
using Darkraise.Logging;
using Darkraise.Net.Http;
using Darkraise.Net.Sse;
using Darkraise.Telegram;
using Darkraise.Translation;

namespace Darkraise.Tests.Llm;

/// <summary>
/// Which folder of the chat client may name which: the neutral interface needs neither <c>Darkraise.Net</c> nor a provider,
/// so a local engine and a translator work without them, and no provider names another one.
/// </summary>
public sealed class LlmLayeringTests
{
    private const string Llm = "Darkraise.Llm";
    private const string Schemas = "Darkraise.Llm.Schemas";
    private const string Http = "Darkraise.Llm.Http";
    private const string Net = "Darkraise.Net";
    private const string Translation = "Darkraise.Translation";

    // What a folder may name beside itself and everything outside this library. Net stands for the namespaces below it too.
    private static readonly string[] Transport = [Llm, Http, Net, "Darkraise.Logging", "Darkraise.DependencyInjection"];

    private static readonly Dictionary<string, string[]> Allowed = new()
    {
        [Llm] = [Schemas],
        [Schemas] = [Llm],
        [Http] = Transport,
        ["Darkraise.Llm.Anthropic"] = Transport,
        ["Darkraise.Llm.OpenAi"] = Transport,
        ["Darkraise.Llm.OpenAiCompatible"] = Transport,
        ["Darkraise.Llm.Gemini"] = Transport,
        ["Darkraise.Llm.Ollama"] = Transport,
        [Translation] = [Llm, "Darkraise.DependencyInjection"],
    };

    [Fact]
    public void Every_folder_names_only_what_stands_below_it()
    {
        Type[] types = [.. typeof(IChatClient).Assembly.GetTypes().Where(type => IsChecked(type.Namespace))];
        Assert.Equal(
            Allowed.Keys.Order(StringComparer.Ordinal),
            types.Select(type => type.Namespace!).Distinct().Order(StringComparer.Ordinal)
        );

        string[] convictions =
        [
            .. types
                .SelectMany(type =>
                    IlTypeReferences
                        .WithSignatures(type)
                        .Where(referenced => !MayName(type.Namespace!, referenced))
                        .Select(referenced => $"{type.FullName} -> {referenced.FullName}")
                )
                .Distinct()
                .Order(StringComparer.Ordinal),
        ];

        Assert.True(convictions.Length == 0, string.Join("\n", convictions));
    }

    [Fact]
    public void What_a_folder_may_not_name_is_convicted()
    {
        Assert.True(MayName(Llm, typeof(JsonSchemas)));
        Assert.False(MayName(Llm, typeof(RestClient)));
        Assert.False(MayName(Llm, typeof(LlmTransport)));
        Assert.False(MayName(Llm, typeof(ISimpleLogger)));
        Assert.False(MayName(Llm, typeof(ChatTranslator)));
        Assert.False(MayName(Llm, typeof(ModelLoadOptions)));

        Assert.True(MayName(Http, typeof(SseReader)));
        Assert.True(MayName(Http, typeof(IServiceRegistry)));
        Assert.False(MayName(Http, typeof(AnthropicClient)));
        Assert.False(MayName(Http, typeof(TelegramBotClient)));

        Assert.True(MayName("Darkraise.Llm.Anthropic", typeof(LlmTransport)));
        Assert.False(MayName("Darkraise.Llm.Anthropic", typeof(OpenAiClient)));

        Assert.True(MayName(Translation, typeof(IChatClient)));
        Assert.False(MayName(Translation, typeof(AnthropicClient)));
        Assert.False(MayName(Translation, typeof(RestClient)));
    }

    // A new folder below Llm has no line above, which fails the comparison with the folders there are.
    private static bool IsChecked(string? ns) =>
        ns is Llm or Translation || ns?.StartsWith(Llm + ".", StringComparison.Ordinal) == true;

    private static bool MayName(string folder, Type referenced) =>
        referenced.Namespace is not { } ns
        || !(ns == "Darkraise" || ns.StartsWith("Darkraise.", StringComparison.Ordinal))
        || ns == folder
        || Allowed[folder].Any(name => ns == name || (name == Net && ns.StartsWith(Net + ".", StringComparison.Ordinal)));
}

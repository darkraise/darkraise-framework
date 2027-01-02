using Darkraise.DependencyInjection;
using Darkraise.Games.SpaceRanger.Translation;
using Darkraise.Inference;
using Darkraise.Inference.Translation;
using Darkraise.Translation;

namespace Darkraise.AotTests.Modules;

internal static partial class InferenceChecks
{
    private static void RegisterTranslation(List<Check> checks) =>
        checks.Add(
            new(
                "Inference/Translation",
                "a translator from the container keeps the tags and values of a text, or says why it cannot",
                KeepTokens
            )
        );

    private static void KeepTokens(CheckContext context)
    {
        using ServiceContainer container = new();
        container.AddMarianTranslator(WriteMarianModel(context), options =>
        {
            SpaceRangerText.Configure(options);
            options.Threads = 2;
        });
        ITranslator translator = container.GetRequiredService<ITranslator>();
        string[] tokens = ["<Player>", "<clr>", "<clrEnd>", "[p1]"];
        string[] texts =
        [
            .. Enumerable.Range(0, 24).Select(i => $"Дети {tokens[i % 4]} строят {tokens[i / 4 % 4]}дом. Сегодня {i} дней."),
        ];

        TranslationResult[] results = Task.WhenAll(
                texts.Select(text => translator.TranslateAsync(new(Languages.Russian, Languages.English, text)))
            )
            .GetAwaiter()
            .GetResult();

        context.Require(results.Any(result => result.IsSuccessful), "no text was translated");
        foreach (TranslationResult result in results)
        {
            context.Require(
                result.IsSuccessful
                    ? Tokens(result.TargetText!).SequenceEqual(Tokens(result.SourceText))
                    : result is { TargetText: null, Error.Length: > 0 },
                $"'{result.SourceText}' became '{result.TargetText}': {result.Error}"
            );
        }

        TranslationResult other = translator
            .TranslateAsync(new(Languages.English, Languages.Russian, "A day"))
            .GetAwaiter()
            .GetResult();
        context.Require(!other.IsSuccessful, "a pair of languages that the model does not have was translated");

        static IEnumerable<string> Tokens(string text) =>
            SpaceRangerText.ProtectedText.Matches(text).Select(match => match.Value).Order(StringComparer.Ordinal);
    }
}

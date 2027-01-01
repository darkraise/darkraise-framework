using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Running;
using Darkraise.Inference.Tokenization;

namespace Darkraise.AotTests.Modules;

internal static partial class InferenceChecks
{
    private static void RegisterRunning(List<Check> checks)
    {
        checks.Add(
            new("Inference/Architectures", "a Marian model gives the translation and the score of CTranslate2", FindScore)
        );
        checks.Add(new("Inference/Running", "a translation has its markers, and is the same alone and in a batch", Translate));
    }

    private static void FindScore(CheckContext context)
    {
        using StoredModel stored = StoredModel.Open(WriteMarianModel(context), InferenceLimits.Default, CancellationToken.None);
        MarianTokenizer tokenizer = MarianTokenizer.Open(stored.ReadFile, InferenceLimits.Default);
        using SequenceModel model = SequenceModel.Load(
            stored,
            [
                .. Enumerable
                    .Range(0, stored.Spec.TokenRows)
                    .Where(token => token != tokenizer.UnknownToken && token != tokenizer.PadToken),
            ],
            beams: 4,
            new ModelLoadOptions { Threads = 2 },
            CancellationToken.None
        );
        BeamSearch search = new(model, tokenizer.EndToken, []);

        using BatchQueue queue = new(search.Run, model.Sizes);
        Hypothesis best = queue.Add([new(EncodeWithMarkers(tokenizer), 5)])[0].GetAwaiter().GetResult().Hypotheses[0];

        // From expected.json of the corpus, which CTranslate2 wrote.
        context.Require(
            best.Tokens.SequenceEqual([319, 333, 321, 321, 321])
                && Math.Abs(best.Score - -0.25633335f) < 3e-5f
                && !best.IsComplete,
            $"the translation is {string.Join(' ', best.Tokens)} with the score {best.Score}"
        );
    }

    private static void Translate(CheckContext context)
    {
        string folder = WriteMarianModel(context);
        Translate(context, folder, DevicePreference.Cpu);
        // On a machine without a graphics card the processor does it a second time.
        Translate(context, folder, DevicePreference.PreferGpu);
    }

    private static void Translate(CheckContext context, string folder, DevicePreference device)
    {
        SequenceRunner runner = SequenceRunner.Load(
            folder,
            beams: 4,
            usesWholeVocabulary: true,
            new ModelLoadOptions { Threads = 2, Device = device },
            CancellationToken.None
        );
        using (runner)
        {
            int[] source = EncodeWithMarkers(runner.Tokenizer);
            int[] markers = [.. source.Where(runner.Tokenizer.Markers.Values.Contains)];
            SearchRequest request = new(source, runner.Sizes.LimitFor(source.Length))
            {
                Tags = markers[..1],
                Values = markers[1..],
            };
            Hypothesis alone = runner.Search([request])[0].GetAwaiter().GetResult().Hypotheses[0];
            context.Require(
                alone.IsComplete && alone.Tokens.Where(markers.Contains).Order().SequenceEqual(markers.Order()),
                $"the translation {string.Join(' ', alone.Tokens)} has not each marker once"
            );

            SearchRequest other = new(source[4..], 40);
            Hypothesis together = runner
                .Search([.. Enumerable.Repeat(other, 40), request])[^1]
                .GetAwaiter()
                .GetResult()
                .Hypotheses[0];
            context.Require(together.Tokens.SequenceEqual(alone.Tokens), "a batch changed the translation");
        }

        try
        {
            runner.Search([new SearchRequest([0], 1)]);
            throw new CheckFailedException("a disposed model took a text");
        }
        catch (ObjectDisposedException) { }
    }

    private static string WriteMarianModel(CheckContext context)
    {
        string directory = context.CreateTempDirectory();
        foreach (
            string name in new[]
            {
                "model.bin",
                "source.spm",
                "target.spm",
                "vocab.json",
                "added_tokens.json",
                "tokenizer_config.json",
            }
        )
            context.WriteFile(directory, name, ReadMarianFile(name) ?? throw new CheckFailedException($"{name} is not built in"));
        return directory;
    }

    private static int[] EncodeWithMarkers(MarianTokenizer tokenizer) =>
        tokenizer.Encode([
            new MarianPart("Дети"),
            new MarianPart("⦃T0⦄", tokenizer.Markers["⦃T0⦄"]),
            new MarianPart("⦃V1⦄", tokenizer.Markers["⦃V1⦄"]),
            new MarianPart("⦃V0⦄", tokenizer.Markers["⦃V0⦄"]),
            new MarianPart("строят дом из песка."),
        ]);
}

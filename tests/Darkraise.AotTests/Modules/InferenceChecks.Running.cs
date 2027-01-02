using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Constraints;
using Darkraise.Inference.Cpu;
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
        checks.Add(new("Inference/Architectures", "a GGUF language model gives the tokens of transformers", ReadOn));
        checks.Add(new("Inference/Architectures", "layers with a window give the tokens of transformers", ReadOnWithWindows));
        checks.Add(new("Inference/Architectures", "recurrent layers give the tokens of transformers", ReadOnWithState));
        checks.Add(new("Inference/Running", "a translation has its markers, and is the same alone and in a batch", Translate));
        checks.Add(new("Inference/Running", "a language model gives the same answers alone, together and again", Answer));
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

    // The tokens, the likeliest next ones and the largest logit of the last row are from the corpus.
    private static void ReadOn(CheckContext context) =>
        ReadOn(
            context,
            "llama3.gguf",
            [67, 89, 73, 93, 23, 82, 8, 66, 68, 15, 91, 87, 28, 48, 12, 67, 32],
            [49, 71, 12, 69, 87, 53, 3, 18, 5, 50, 66, 41, 74, 49, 16, 71, 62],
            6.701205f
        );

    // The window has six tokens.
    private static void ReadOnWithWindows(CheckContext context) =>
        ReadOn(
            context,
            "gemma3-wrapped.gguf",
            [
                75,
                39,
                53,
                12,
                42,
                49,
                59,
                28,
                69,
                57,
                65,
                41,
                82,
                29,
                10,
                34,
                41,
                8,
                15,
                87,
                51,
                21,
                33,
                1,
                72,
                78,
                73,
                81,
                64,
                92,
                41,
                68,
                43,
                32,
                79,
                36,
                76,
                21,
                40,
                32,
            ],
            [
                10,
                67,
                53,
                76,
                4,
                85,
                83,
                64,
                64,
                71,
                7,
                41,
                0,
                52,
                39,
                34,
                64,
                39,
                15,
                80,
                51,
                91,
                11,
                39,
                72,
                29,
                57,
                85,
                64,
                91,
                13,
                68,
                52,
                26,
                79,
                52,
                85,
                25,
                25,
                80,
            ],
            9.0398588f
        );

    // Three of four layers keep a state.
    private static void ReadOnWithState(CheckContext context) =>
        ReadOn(
            context,
            "qwen3_5-wrapped-merged.gguf",
            [5, 55, 64, 50, 75, 83, 40, 70, 85, 45, 67, 78, 65, 52, 75, 41, 75, 0, 60, 65, 52, 75, 2, 67],
            [17, 93, 91, 63, 58, 20, 42, 6, 36, 20, 42, 65, 59, 27, 20, 63, 20, 15, 42, 59, 3, 20, 8, 88],
            7.0436606f
        );

    private static void ReadOn(CheckContext context, string name, int[] tokens, int[] expected, float expectedLargest)
    {
        string path = WriteLanguageModel(context, ReadLanguageModel(name));
        using StoredModel stored = StoredModel.Open(path, InferenceLimits.Default, CancellationToken.None);

        int rows = tokens.Length;
        WeightSet weights = stored.Weights(WeightForm.AsStored, outputTokens: null);
        LanguageGraph graph = stored.Graphs.Language(weights.Requests, rows, rows, rows, TensorType.F32, cells: 2);
        using CpuBackend backend = new(threads: 2);
        IComputePlan plan = backend.Compile(
            graph.Graph,
            weights.Sources.ToDictionary(
                weight => weight.Request.Name,
                weight => backend.LoadWeight(weight.Request, weight.Source)
            ),
            stored
                .Graphs.LanguageStates(rows, TensorType.F32)
                .Concat(stored.Graphs.TextStates(2))
                .ToDictionary(state => state.Name, backend.CreateState)
        );
        // The second part goes on from what the first one left.
        int half = rows / 2;
        float[] logits = [.. Read(0, half, cell: 0), .. Read(half, rows - half, cell: 1)];
        int columns = stored.Spec.TokenRows;
        int[] next =
        [
            .. Enumerable.Range(0, rows).Select(row => Probabilities.IndexOfLargest(logits.AsSpan(row * columns, columns))),
        ];
        float largest = logits.TakeLast(columns).Max();
        context.Require(
            next.SequenceEqual(expected) && Math.Abs(largest - expectedLargest) < 1e-3f,
            $"the next tokens are {string.Join(' ', next)}, the last with the logit {largest}"
        );

        float[] Read(int start, int count, int cell)
        {
            tokens.AsSpan(start, count).CopyTo(plan.Integers(graph.Ids));
            for (int row = 0; row < count; row++)
            {
                plan.Integers(graph.Positions)[row] = start + row;
                plan.Integers(graph.Targets)[row] = start + row;
                plan.Integers(graph.Ranges)[2 * row] = 0;
                plan.Integers(graph.Ranges)[2 * row + 1] = start + row + 1;
                plan.Integers(graph.Choice)[row] = row;
            }

            graph.FillWindows(plan, count);
            List<AxisCount> counts = [new(graph.Rows, count), new(graph.Chosen, count)];
            if (graph.Runs is { } runs)
            {
                new[] { 0, count, cell - 1, cell }.CopyTo(plan.Integers(runs.Places));
                counts.Add(new AxisCount(runs.Texts, 1));
            }

            plan.Run(CollectionsMarshal.AsSpan(counts), CancellationToken.None);
            return plan.Read(graph.Logits).ToArray();
        }
    }

    private static void Answer(CheckContext context)
    {
        string path = WriteLanguageModel(context);
        GenerationPrompt[] prompts =
        [
            .. Enumerable
                .Range(0, 5)
                .Select(i => new GenerationPrompt([.. Enumerable.Range(0, 20 + i).Select(k => 3 + k * 7 % 90)])),
        ];
        GenerationOptions[] options =
        [
            new() { MaxTokens = 20 },
            new() { MaxTokens = 20, StopTexts = ["ab", "!"] },
            new()
            {
                MaxTokens = 20,
                Temperature = 1,
                Seed = 1,
            },
            new()
            {
                MaxTokens = 20,
                Temperature = 2,
                TopK = 40,
                TopP = 0.9f,
                MinP = 0.01f,
                RepetitionPenalty = 1.1f,
                Seed = 2,
            },
            new() { Constraint = OutputConstraint.FromJsonSchema(new() { ["enum"] = new JsonArray("yes", 17) }) },
        ];
        GenerationResult[] alone = [.. prompts.Select((prompt, i) => Load(1).Answer(prompt, options[i], disposes: true))];
        using GenerationRunner runner = Load(3);
        for (int round = 0; round < 2; round++)
        {
            GenerationResult[] together = Task.WhenAll(
                    prompts.Select((prompt, i) => Task.Run(() => runner.Answer(prompt, options[i], disposes: false)))
                )
                .GetAwaiter()
                .GetResult();
            for (int i = 0; i < prompts.Length; i++)
                context.Require(
                    alone[i].IsSuccess && together[i] with { CachedTokens = 0 } == alone[i],
                    $"the answer {i} of the round {round} is {together[i]}, and alone it was {alone[i]}"
                );
            context.Require(
                round == 0 || together.Any(result => result.CachedTokens >= 16),
                "no beginning of a prompt was used again"
            );
        }

        context.Require(
            alone[4].Text is "\"yes\"" or "17" && alone[4].End == GenerationEnd.Complete,
            $"the answer under a constraint is {alone[4]}"
        );

        GenerationRunner Load(int sequences) =>
            GenerationRunner.Load(
                path,
                _ => CreateLetters(),
                new LanguageModelOptions
                {
                    MaxSequences = sequences,
                    ContextLength = 64,
                    GenerationThreads = 1,
                    Threads = 2,
                },
                progress: null,
                CancellationToken.None
            );
    }

    private static GenerationResult Answer(
        this GenerationRunner runner,
        GenerationPrompt prompt,
        GenerationOptions options,
        bool disposes
    )
    {
        try
        {
            return runner.StreamAsync(prompt, options, CancellationToken.None).ToBlockingEnumerable().Last().Result!;
        }
        finally
        {
            if (disposes)
                runner.Dispose();
        }
    }

    // A letter for each token of the tiny model, which has no tokenizer.
    private static TextTokenizer CreateLetters() =>
        new(
            new TokenizerParts
            {
                Special = [new SpecialToken("</s>", 0, IsControl: true), new SpecialToken("<s>", 1, IsControl: true)],
                Model = new NoTokenModel(),
                Texts =
                [
                    "</s>"u8.ToArray(),
                    "<s>"u8.ToArray(),
                    .. Enumerable.Range(0, 94).Select(i => new[] { (byte)('!' + i) }),
                ],
            }
        );

    private static string WriteLanguageModel(CheckContext context) => WriteLanguageModel(context, ReadLanguageModel());

    private static string WriteLanguageModel(CheckContext context, byte[] file)
    {
        const string name = "tiny.gguf";
        string directory = context.CreateTempDirectory();
        context.WriteFile(directory, name, file);
        return Path.Combine(directory, name);
    }

    private static byte[] ReadLanguageModel(string name = "llama3.gguf")
    {
        using Stream stream = typeof(InferenceChecks).Assembly.GetManifestResourceStream("decoders." + name)
            ?? throw new CheckFailedException($"{name} is not built in");
        byte[] file = new byte[stream.Length];
        stream.ReadExactly(file);
        return file;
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

    private sealed class NoTokenModel : TokenModel
    {
        internal override void Encode(ReadOnlySpan<byte> word, List<TokenPiece> pieces, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}

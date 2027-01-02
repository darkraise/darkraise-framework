using Darkraise.Imaging;
using Darkraise.Inference.NGrams;
using Darkraise.IO;

namespace Darkraise.AotTests.Modules;

internal static partial class InferenceChecks
{
    private static void RegisterNGrams(List<Check> checks)
    {
        checks.Add(new("Inference/NGrams", "an ARPA file and its KenLM form score as in KenLM", ScoreArpa));
        checks.Add(new("Inference/NGrams", "a model is estimated, saved and mapped again", BuildNgrams));
    }

    private static void ScoreArpa(CheckContext context)
    {
        // "cat hat" stands only at the end of "red cat hat".
        const string text = """
            \data\
            ngram 1=6
            ngram 2=3
            ngram 3=1

            \1-grams:
            -2	<unk>
            -99	<s>	-0.5
            -1	</s>
            -0.5	red	-0.25
            -0.75	cat	-0.125
            -1.5	hat

            \2-grams:
            -0.25	<s> red	-0.5
            -0.375	red cat	-0.0625
            -0.125	hat </s>

            \3-grams:
            -0.03125	red cat hat

            \end\
            """;
        string directory = context.CreateTempDirectory();
        string arpa = context.WriteFile(directory, "model.arpa", System.Text.Encoding.UTF8.GetBytes(text));
        string binary = Path.Combine(directory, "model.bin");
        using (NgramModel model = NgramModel.Load(arpa))
            model.Save(binary);
        using (NgramModel model = NgramModel.Load(binary))
        {
            // The start with red; red cat after the backoff of both; all three; hat with the end.
            NgramScore score = model.Score("red cat hat");
            context.Require(score == new NgramScore(-0.25 - 0.875 - 0.03125 - 0.125, 3, 0), $"red cat hat gives {score}");
            // What the file does not list is worth what the backoffs give.
            score = model.Score("cat hat dog");
            context.Require(score == new NgramScore(-1.25 - 1.625 - 2 - 1, 3, 1), $"cat hat dog gives {score}");
        }

        byte[] file;
        using (MappedFile saved = MappedFile.Open(binary))
            file = saved.Slice(0, (int)saved.Length).ToArray();
        file[96] = 2;
        string? message = null;
        try
        {
            NgramModel.Load(context.WriteFile(directory, "trie.bin", file)).Dispose();
        }
        catch (UnsupportedFormatException e)
        {
            message = e.Message;
        }

        context.Require(message?.Contains("a trie", StringComparison.Ordinal) == true, $"a trie gives: {message ?? "a model"}");
    }

    private static void BuildNgrams(CheckContext context)
    {
        NgramModelBuilder builder = new(
            new NgramOptions
            {
                Order = 4,
                Unit = NgramUnit.Character,
                AllowFallbackDiscounts = true,
            }
        );
        foreach (string sentence in new[] { "the red cat", "the red hat", "a cat had the hat", "she had a red hat" })
            builder.Add(sentence);
        OperationResult<NgramModel> result = builder.Build();
        context.Require(result.Success, $"the model failed: {result.Message}");
        string path = Path.Combine(context.CreateTempDirectory(), "model.bin");
        using NgramModel built = result.Data!;
        built.Save(path);
        using NgramModel loaded = NgramModel.Load(path);
        context.Require(
            loaded is { Order: 4, Unit: NgramUnit.Character },
            $"the saved model has the order {loaded.Order} and counts by {loaded.Unit}"
        );
        NgramScore good = loaded.Score("the hat"),
            bad = loaded.Score("teh hat");
        context.Require(good == built.Score("the hat"), "the saved model scores otherwise");
        context.Require(good.Log10Probability > bad.Log10Probability + 1, $"'the hat' gives {good}, 'teh hat' {bad}");

        double sum = Math.Pow(10, loaded.Score("the ").Log10Probability - Sum(loaded.ScoreUnits("the ")));
        foreach (char next in "acdehrst ?")
            sum += Math.Pow(10, loaded.ScoreUnits("the " + next)[^1].Log10Probability);
        context.Require(Math.Abs(sum - 1) < 1e-5, $"the probabilities after 'the ' sum to {sum}");

        static double Sum(IReadOnlyList<NgramUnitScore> units) => units.Sum(unit => (double)unit.Log10Probability);
    }
}

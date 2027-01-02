using Darkraise.Inference;
using Darkraise.Inference.NGrams;
using Darkraise.Proofreading;
using Darkraise.Tests.Inference.Encoders;

namespace Darkraise.Tests.Proofreading;

/// <summary>The checks that run a model of their own.</summary>
public sealed class ModelCheckTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_sentence_of_a_passage_is_corrected_alone()
    {
        using GrammarTagger tagger = GrammarTagger.Load(EncoderCorpus.Folder("gector"));
        const string passage =
            " Сегодня в городе идёт дождь. Дети строит дом из песка. В этой реке водится рыба, но купатся здесь нельзя. ";
        List<int> reported = [];

        IReadOnlyList<CheckedPassage> results = await new GrammarCheck(tagger).CheckAsync(
            [passage, "* * *", "Дети строит дом из песка."],
            new Reports(reported),
            Token
        );

        Assert.Equal(["строит→строят", "купатся→купаться"], results[0].Issues.Select(Describe));
        Assert.All(results[0].Issues, issue => Assert.Equal(issue.Original, passage.Substring(issue.Start, issue.Length)));
        Assert.All(results[0].Issues, issue => Assert.InRange(issue.Confidence, 0.6f, 1));
        Assert.Empty(results[1].Issues);
        Assert.Equal((5, "grammar"), (Assert.Single(results[2].Issues).Start, results[2].Issues[0].Source));
        Assert.Equal([2, 3], reported);
        Assert.Empty(
            (await new GrammarCheck(tagger, new GrammarOptions { MinimumProbability = 1 }).CheckAsync([passage], null, Token))[
                0
            ].Issues
        );

        static string Describe(TextIssue issue) => $"{issue.Original}→{issue.Replacement}";
    }

    [Fact]
    public async Task Damaged_words_are_the_least_likely_ones()
    {
        string[] passages =
        [
            .. PlantedBook.Passages.Select(one => one.Right),
            "Мы долго шли по узкой дщрцге через п0ле, и Хвжзлк молчал.",
        ];
        using NgramModel model = Build(PlantedBook.Passages.Select(one => one.Right), NgramUnit.Character);
        List<int> reported = [];

        IReadOnlyList<CheckedPassage> results = await new UnlikelyTextCheck(model, 0.01).CheckAsync(
            passages,
            new Reports(reported),
            Token
        );

        Assert.All(results.SkipLast(1), result => Assert.Empty(result.Issues));
        TextIssue[] issues = [.. results[^1].Issues];
        Assert.Equal(["дщрцге", "п0ле", "Хвжзлк"], issues.Select(issue => issue.Original));
        Assert.All(issues, issue => Assert.Equal(passages[^1].IndexOf(issue.Original, StringComparison.Ordinal), issue.Start));
        Assert.All(issues, issue => Assert.Null(issue.Replacement));
        Assert.All(issues, issue => Assert.InRange(issue.Confidence, 0.01f, 1));
        Assert.Equal(Enumerable.Range(1, passages.Length), reported);
    }

    [Fact]
    public async Task A_text_of_few_words_has_no_least_likely_ones()
    {
        using NgramModel model = Build(["the red cat", "the red hat"], NgramUnit.Character),
            words = Build(["the red cat", "the red hat"], NgramUnit.Word);

        Assert.Empty((await new UnlikelyTextCheck(model).CheckAsync(["the xq cat"], null, Token))[0].Issues);
        Assert.Empty((await new UnlikelyTextCheck(model).CheckAsync(["", "..."], null, Token))[1].Issues);
        Assert.Throws<ArgumentException>(() => new UnlikelyTextCheck(words));
        foreach (double share in new[] { 0, 1, -1, double.NaN })
            Assert.Throws<ArgumentException>(() => new UnlikelyTextCheck(model, share));
    }

    private static NgramModel Build(IEnumerable<string> sentences, NgramUnit unit)
    {
        NgramModelBuilder builder = new(
            new NgramOptions
            {
                Order = unit == NgramUnit.Character ? 6 : 2,
                Unit = unit,
                AllowFallbackDiscounts = true,
            }
        );
        foreach (string sentence in sentences)
            builder.Add(sentence);
        OperationResult<NgramModel> result = builder.Build(Token);
        Assert.True(result.Success, result.Message);
        return result.Data!;
    }

    private sealed class Reports(List<int> values) : IProgress<int>
    {
        public void Report(int value) => values.Add(value);
    }
}

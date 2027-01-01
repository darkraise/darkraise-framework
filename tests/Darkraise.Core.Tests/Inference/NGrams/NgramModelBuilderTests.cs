using Darkraise.Inference.NGrams;

namespace Darkraise.Tests.Inference.NGrams;

/// <summary>Where a test names lmplz, the numbers are those of KenLM's estimator, commit 38cf695980, for the same text.</summary>
public sealed class NgramModelBuilderTests
{
    private static readonly string[] Toy =
    [
        "alpha beta gamma",
        "alpha beta delta",
        "gamma alpha",
        "delta delta beta alpha gamma",
        "alpha  beta gamma delta",
        "beta",
    ];

    [Theory]
    [InlineData(new int[0], new[] { -8.588865, -7.6338305, -9.306033, -4.46276, -1.8983846 })]
    [InlineData(new[] { 0, 2 }, new[] { -8.378825, -7.45356, -9.244544, -4.476506, -1.8721058 })]
    public void A_model_is_that_of_lmplz(int[] minimumCounts, double[] expected)
    {
        using NgramModel model = Build(new NgramOptions { MinimumCounts = minimumCounts }, SyntheticText());

        string[] sentences =
        [
            "word0 word3 rare7 word1",
            "word1 word0 word0 word2 word5",
            "rare299 nothing word4",
            "word12 word2",
            "word0",
        ];
        Assert.All(sentences.Zip(expected), pair => Assert.Equal(pair.Second, model.Score(pair.First).Log10Probability, 1e-5));
        Assert.Equal(2, model.Score(sentences[2]).UnknownUnits);
    }

    [Fact]
    public void Fixed_discounts_give_the_model_of_lmplz()
    {
        using NgramModel model = Build(
            new NgramOptions { AllowFallbackDiscounts = true },
            "alpha beta gamma",
            "alpha beta delta",
            "gamma alpha"
        );
        // Written by lmplz --discount_fallback; it gives the start of a sentence the logarithm 0.
        using NgramModel expected = ArpaFile.Read(
            ArpaFile.Write(
                [
                    "-0.908485|<unk>|0",
                    "0|<s>|-0.30103",
                    "-0.908485|</s>|0",
                    "-0.74711704|alpha|-0.30103",
                    "-0.704365|beta|-0.30103",
                    "-0.74711704|gamma|-0.30103",
                    "-0.704365|delta|-0.30103",
                ],
                [
                    "-0.5062236|alpha </s>|0",
                    "-0.5062236|gamma </s>|0",
                    "-0.25047362|delta </s>|0",
                    "-0.37382442|<s> alpha|-0.30103",
                    "-0.46915233|gamma alpha|-0.30103",
                    "-0.45746657|alpha beta|-0.30103",
                    "-0.5914669|<s> gamma|-0.30103",
                    "-0.46915233|beta gamma|-0.30103",
                    "-0.45746657|beta delta|-0.30103",
                ],
                [
                    "-0.18318608|gamma alpha </s>",
                    "-0.18318608|beta gamma </s>",
                    "-0.10742447|beta delta </s>",
                    "-0.17408529|<s> gamma alpha",
                    "-0.17109358|<s> alpha beta",
                    "-0.3770061|alpha beta gamma",
                    "-0.3722423|alpha beta delta",
                ]
            )
        );

        foreach (string sentence in Histories(["alpha", "beta", "gamma", "delta", "other"], 3))
        {
            Assert.Equal(expected.Score(sentence).Log10Probability, model.Score(sentence).Log10Probability, 1e-5);
            Assert.Equal(
                expected.ScoreUnits(sentence).Select(u => u.MatchedOrder),
                model.ScoreUnits(sentence).Select(u => u.MatchedOrder)
            );
        }
    }

    [Theory]
    [InlineData(2, new int[0])]
    [InlineData(3, new int[0])]
    [InlineData(4, new int[0])]
    [InlineData(3, new[] { 0, 0, 2 })]
    [InlineData(4, new[] { 0, 2 })]
    [InlineData(3, new[] { 5 })]
    public void The_probabilities_after_every_context_sum_to_1(int order, int[] minimumCounts)
    {
        using NgramModel model = Build(
            new NgramOptions
            {
                Order = order,
                MinimumCounts = minimumCounts,
                AllowFallbackDiscounts = true,
            },
            Toy
        );
        string[] words = ["alpha", "beta", "gamma", "delta"];
        // A word that was dropped is as unknown as one that was never seen, and those share one probability.
        string[] known = [.. words.Where(word => model.Score(word).UnknownUnits == 0)];
        Assert.Equal(minimumCounts is [5] ? 2 : 4, known.Length);

        foreach (string context in Histories([.. words, "other"], order))
        {
            double end = model.Score(context).Log10Probability - model.ScoreUnits(context).Sum(u => (double)u.Log10Probability);
            double sum = Math.Pow(10, end);
            foreach (string word in (string[])[.. known, "other"])
                sum += Math.Pow(10, model.ScoreUnits($"{context} {word}")[^1].Log10Probability);
            Assert.Equal(1, sum, 1e-5);
        }
    }

    [Fact]
    public void Characters_are_counted_with_the_spaces_between_words()
    {
        NgramOptions options = new()
        {
            Order = 4,
            Unit = NgramUnit.Character,
            AllowFallbackDiscounts = true,
        };
        using NgramModel model = Build(options, Toy);
        Assert.Equal((4, NgramUnit.Character), (model.Order, model.Unit));

        Assert.Equal(4, model.ScoreUnits("alpha")[^1].MatchedOrder);
        Assert.True(model.Score("alpha beta").Log10Probability > model.Score("alpah beta").Log10Probability + 1);
        foreach (string context in Histories(["a", "l", " ", "\U0001F600"], 4))
        {
            double end = model.Score(context).Log10Probability - model.ScoreUnits(context).Sum(u => (double)u.Log10Probability);
            double sum = Math.Pow(10, end);
            foreach (char character in " abeghlmpt?".Append('d'))
                sum += Math.Pow(10, model.ScoreUnits(context + character)[^1].Log10Probability);
            Assert.Equal(1, sum, 1e-5);
        }
    }

    [Theory]
    [InlineData(NgramUnit.Word)]
    [InlineData(NgramUnit.Character)]
    public void A_saved_model_is_read_as_the_same(NgramUnit unit)
    {
        string path = Path.GetTempFileName();
        try
        {
            using NgramModel model = Build(new NgramOptions { Unit = unit, AllowFallbackDiscounts = true }, Toy);
            model.Save(path);
            using (NgramModel loaded = NgramModel.Load(path))
            {
                Assert.Equal((model.Order, model.Unit), (loaded.Order, loaded.Unit));
                foreach (string sentence in Histories(["alpha", "beta", "gamma", "other"], 3))
                {
                    Assert.Equal(model.Score(sentence), loaded.Score(sentence));
                    Assert.Equal(model.ScoreUnits(sentence), loaded.ScoreUnits(sentence));
                }
            }

            byte[] file = File.ReadAllBytes(path);
            model.Save(path);
            Assert.Equal(file, File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Sentences_can_be_added_after_a_model_was_built()
    {
        NgramOptions options = new() { AllowFallbackDiscounts = true };
        NgramModelBuilder builder = new NgramModelBuilder(options).Add(Toy[0]).Add(" ").Add(Toy[1]).Add("<s> </s> <unk>");
        using NgramModel before = Result(builder);
        using NgramModel after = Result(builder.Add(Toy[2]).Add("<s> delta delta beta </s> alpha gamma").Add(Toy[4]).Add(Toy[5]));
        using NgramModel whole = Build(options, Toy);

        Assert.NotEqual(before.Score("beta delta"), after.Score("beta delta"));
        foreach (string sentence in Histories(["alpha", "beta", "gamma", "delta"], 3))
            Assert.Equal(whole.Score(sentence), after.Score(sentence));
    }

    [Fact]
    public void A_text_that_gives_no_model_is_refused_with_the_reason()
    {
        Assert.Contains("no sentence", Fail(new NgramModelBuilder(new NgramOptions()).Add("").Add("\t \0")));

        NgramModelBuilder small = new(new NgramOptions());
        foreach (string sentence in Toy)
            small.Add(sentence);
        Assert.Contains("too small", Fail(small));

        // 4 words, 17 pairs and 15 triples; the start and the end of a sentence are in every model.
        foreach ((int most, bool fits) in new[] { (36, true), (35, false), (3, false), (1, false) })
        {
            NgramModelBuilder builder = new(new NgramOptions { MaxNgrams = most, AllowFallbackDiscounts = true });
            foreach (string sentence in Toy)
                builder.Add(sentence);
            if (fits)
                Result(builder).Dispose();
            else
                Assert.Contains($"more than {most} different", Fail(builder.Add("one more")));
        }
    }

    [Fact]
    public void Wrong_options_are_refused()
    {
        foreach (
            NgramOptions options in new NgramOptions[]
            {
                new() { Order = 1 },
                new() { Order = 17 },
                new() { Unit = (NgramUnit)2 },
                new() { MinimumCounts = [-1] },
                new() { MinimumCounts = [2, 1] },
                new() { MinimumCounts = [1, 1, 1, 1] },
                new() { MaxNgrams = 0 },
                new() { MaxNgrams = 1L << 30 },
            }
        )
            Assert.Throws<ArgumentException>(() => new NgramModelBuilder(options));
    }

    [Fact]
    public void Building_ends_when_it_is_cancelled()
    {
        using CancellationTokenSource source = new();
        source.Cancel();
        NgramModelBuilder builder = new NgramModelBuilder(new NgramOptions { AllowFallbackDiscounts = true }).Add(Toy[0]);
        Assert.Throws<OperationCanceledException>(() => builder.Build(source.Token));
    }

    // All sequences of up to so many of the words, the empty one too.
    private static List<string> Histories(string[] words, int most)
    {
        string[] last = [""];
        List<string> all = [""];
        for (int length = 1; length <= most; length++)
        {
            last = [.. last.SelectMany(start => words.Select(word => words[0].Length == 1 ? start + word : $"{start} {word}"))];
            all.AddRange(last);
        }

        return all;
    }

    // 400 sentences of frequent and rare words, always the same.
    private static string[] SyntheticText()
    {
        uint state = 1;
        return
        [
            .. Enumerable
                .Range(0, 400)
                .Select(_ => string.Join(' ', Enumerable.Repeat(0, 3 + (int)(Next() % 8)).Select(_ => Word()))),
        ];

        string Word()
        {
            if (Next() % 8 == 0)
                return $"rare{Next() % 300}";
            uint number = Next();
            return $"word{(((number * number) >> 16) * 60) >> 16}";
        }

        uint Next() => (state = (state * 1664525) + 1013904223) >> 16;
    }

    private static NgramModel Build(NgramOptions options, params string[] sentences)
    {
        NgramModelBuilder builder = new(options);
        foreach (string sentence in sentences)
            builder.Add(sentence);
        return Result(builder);
    }

    private static NgramModel Result(NgramModelBuilder builder)
    {
        OperationResult<NgramModel> result = builder.Build(TestContext.Current.CancellationToken);
        Assert.True(result.Success, result.Message);
        return result.Data!;
    }

    private static string Fail(NgramModelBuilder builder)
    {
        OperationResult<NgramModel> result = builder.Build(TestContext.Current.CancellationToken);
        Assert.False(result.Success);
        Assert.Null(result.Data);
        return result.Message!;
    }
}

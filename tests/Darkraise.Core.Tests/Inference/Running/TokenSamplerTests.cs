using Darkraise.Inference.Architectures;
using Darkraise.Inference.Running;

namespace Darkraise.Tests.Inference.Running;

public sealed class TokenSamplerTests
{
    private static readonly float[] Logits =
    [
        0.5f,
        2,
        1.25f,
        -1,
        float.NegativeInfinity,
        2,
        0,
        1,
        -3,
        0.75f,
        1.25f,
        -0.5f,
        1.75f,
        0.1f,
        -2,
        0.3f,
        1.25f,
        -8,
        0.9f,
    ];

    [Theory]
    [InlineData(1, 1, 0, 0)]
    [InlineData(0.5f, 1, 0, 0)]
    [InlineData(2, 1, 5, 0)]
    // The fourth to the sixth are equally likely, and all of them stay.
    [InlineData(1, 1, 4, 0)]
    [InlineData(1, 0.7f, 0, 0)]
    [InlineData(1, 1, 0, 0.3f)]
    [InlineData(1.3f, 0.8f, 9, 0.45f)]
    [InlineData(0.7f, 0.95f, 12, 0.05f)]
    public void Tokens_come_as_often_as_they_should(float temperature, float topP, int topK, float minP)
    {
        const int draws = 40_000;
        TokenSampler sampler = new(
            new SamplingSettings
            {
                Temperature = temperature,
                TopP = topP,
                TopK = topK,
                MinP = minP,
            },
            seed: 20
        );
        double[] expected = Distribution(temperature, topP, topK, minP);
        int[] counts = new int[Logits.Length];

        for (int i = 0; i < draws; i++)
            counts[sampler.Draw(Logits)]++;

        Assert.All(Enumerable.Range(0, counts.Length).Where(i => expected[i] == 0), i => Assert.Equal(0, counts[i]));
        double chiSquare = 0,
            wanted = 0;
        int freedom = -1,
            came = 0;
        // Tokens that hardly ever come are counted together, because the measure is for frequent ones.
        foreach (int token in Enumerable.Range(0, counts.Length).OrderBy(i => expected[i]))
        {
            wanted += expected[token] * draws;
            came += counts[token];
            if (wanted < 10)
                continue;
            chiSquare += (came - wanted) * (came - wanted) / wanted;
            freedom++;
            (wanted, came) = (0, 0);
        }

        Assert.True(freedom > 0);
        Assert.True(chiSquare < CriticalValue(freedom), $"{chiSquare} with {freedom} degrees of freedom");
    }

    [Fact]
    public void The_measure_notices_a_wrong_distribution()
    {
        double[] right = Distribution(1, 1, 0, 0),
            wrong = Distribution(1.1f, 1, 0, 0);
        double distance = 0;
        for (int token = 0; token < right.Length; token++)
        {
            if (right[token] > 0)
                distance += 40_000 * (wrong[token] - right[token]) * (wrong[token] - right[token]) / right[token];
        }

        Assert.True(distance > 2 * CriticalValue(17), $"{distance}");
    }

    [Fact]
    public void Without_a_temperature_the_first_of_the_likeliest_comes()
    {
        TokenSampler sampler = new(new SamplingSettings { TopK = 3, TopP = 0.1f }, seed: null);

        Assert.All(Enumerable.Range(0, 100), _ => Assert.Equal(1, sampler.Draw(Logits)));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    public void The_share_and_the_part_keep_at_least_the_likeliest(float topP, float minP)
    {
        TokenSampler sampler = new(
            new SamplingSettings
            {
                Temperature = 1,
                TopP = topP,
                MinP = minP,
            },
            seed: 1
        );

        int[] drawn = [.. Enumerable.Range(0, 200).Select(_ => sampler.Draw(Logits)).Distinct().Order()];

        Assert.Equal(topP == 0 ? [1] : [1, 5], drawn);
    }

    [Fact]
    public void Large_vocabularies_and_extreme_temperatures_are_drawn_from()
    {
        Random random = new(3);
        float[] logits = [.. Enumerable.Range(0, 100_003).Select(_ => 20 * random.NextSingle())];
        int largest = Probabilities.IndexOfLargest(logits);

        Assert.Equal(largest, Draw(1e-30f, 0.9f));
        Assert.Equal(largest, Draw(float.Epsilon, 1));
        Assert.InRange(Draw(float.MaxValue, 1), 0, logits.Length - 1);
        Assert.InRange(Draw(1, 0.5f), 0, logits.Length - 1);

        int Draw(float temperature, float topP) =>
            new TokenSampler(new SamplingSettings { Temperature = temperature, TopP = topP }, 9).Draw(logits);
    }

    [Fact]
    public void Logits_that_are_no_numbers_give_no_token()
    {
        foreach (float temperature in new float[] { 0, 1 })
        {
            TokenSampler sampler = new(new SamplingSettings { Temperature = temperature }, 1);
            Assert.Equal(-1, sampler.Draw([float.NaN, float.NaN]));
            Assert.Equal(-1, sampler.Draw([float.NegativeInfinity, float.NegativeInfinity]));
            Assert.Equal(-1, sampler.Draw([0, float.PositiveInfinity]));
            Assert.Equal(-1, sampler.Draw([]));
        }
    }

    [Fact]
    public void The_penalty_is_for_each_of_the_last_tokens_once()
    {
        float[] logits = [1, 2, -2, 4, 5];
        int[] text = [4, .. Enumerable.Repeat(1, 200), .. Enumerable.Repeat(2, 56)];

        new TokenSampler(new SamplingSettings { RepetitionPenalty = 2 }, null).Penalize(logits, text);

        // The first token lies 257 tokens back.
        Assert.Equal([1, 1, -4, 4, 5], logits);
    }

    [Theory]
    [InlineData(1.5f, new[] { 1, 0.5f, -3.5f, 4, 5 })]
    [InlineData(-1, new float[] { 1, 3, -1, 4, 5 })]
    [InlineData(0, new[] { 1, 2, -2f, 4, 5 })]
    public void The_penalty_for_presence_is_taken_from_each_token_once(float penalty, float[] expected)
    {
        float[] logits = [1, 2, -2, 4, 5];

        new TokenSampler(new SamplingSettings { PresencePenalty = penalty }, null).PenalizePresence(logits, [1, 2]);

        Assert.Equal(expected, logits);
    }

    [Theory]
    [InlineData(float.MaxValue)]
    [InlineData(-float.MaxValue)]
    public void The_largest_penalty_makes_no_number_infinite(float penalty)
    {
        float[] logits = [float.MinValue, float.MaxValue, float.NegativeInfinity, 4];

        new TokenSampler(new SamplingSettings { PresencePenalty = penalty }, null).PenalizePresence(logits, [0, 1, 2]);

        Assert.True(float.IsFinite(logits[0]) && float.IsFinite(logits[1]));
        Assert.Equal((float.NegativeInfinity, 4), (logits[2], logits[3]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_penalty_near_nothing_still_leaves_a_token_to_draw(float temperature)
    {
        float[] logits = [1, 2, float.NegativeInfinity, 4];
        TokenSampler sampler = new(new SamplingSettings { Temperature = temperature, RepetitionPenalty = 1e-44f }, seed: 1);

        sampler.Penalize(logits, [1, 2]);

        Assert.Equal(float.NegativeInfinity, logits[2]);
        Assert.Equal(1, sampler.Draw(logits));
    }

    /// <summary>The definitions of transformers, one after the other on the whole row.</summary>
    private static double[] Distribution(float temperature, float topP, int topK, float minP)
    {
        double[] scores = [.. Logits.Select(logit => logit / (double)temperature)];
        if (topK > 0)
        {
            double smallest = scores.OrderDescending().ElementAt(topK - 1);
            scores = [.. scores.Select(score => score < smallest ? double.NegativeInfinity : score)];
        }

        if (topP < 1)
        {
            double[] shares = Softmax(scores);
            double sum = 0;
            foreach (int token in Enumerable.Range(0, scores.Length).OrderBy(token => scores[token]))
            {
                sum += shares[token];
                if (sum <= 1 - topP)
                    scores[token] = double.NegativeInfinity;
            }
        }

        if (minP > 0)
        {
            double[] shares = Softmax(scores);
            double least = minP * shares.Max();
            scores = [.. scores.Select((score, token) => shares[token] < least ? double.NegativeInfinity : score)];
        }

        return Softmax(scores);
    }

    private static double[] Softmax(double[] scores)
    {
        double sum = scores.Sum(Math.Exp);
        return [.. scores.Select(score => Math.Exp(score) / sum)];
    }

    // By Wilson and Hilferty, for a chance of one in a thousand.
    private static double CriticalValue(int freedom)
    {
        double part = 2.0 / (9 * freedom);
        return freedom * Math.Pow(1 - part + 3.0902 * Math.Sqrt(part), 3);
    }
}

using Darkraise.Inference.Running;

namespace Darkraise.Tests.Inference.Running;

public sealed class BestCandidatesTests
{
    [Theory]
    [InlineData(1, 0f)]
    [InlineData(1000, -3.5f)]
    [InlineData(33_000, -900f)]
    public void Candidates_are_those_of_a_sorted_list(int columns, float score)
    {
        Random random = new(columns);
        float[][] beams = [.. Enumerable.Range(0, 3).Select(_ => Logits(random, columns))];
        List<Candidate> all = [];
        BestCandidates best = new(8);
        for (int b = 0; b < beams.Length; b++)
        {
            float beamScore = score - b;
            double most = beams[b].Max(),
                sum = most + Math.Log(beams[b].Sum(logit => Math.Exp(logit - most)));
            all.AddRange(
                beams[b]
                    .Select((logit, i) => new Candidate((float)(beamScore + (logit - sum)), b, i))
                    .Where(candidate => float.IsFinite(candidate.Score))
            );
            best.Add(beams[b], beamScore, b);
        }

        Candidate[] expected = [.. all.OrderByDescending(candidate => candidate.Score).Take(8)];

        Assert.Equal(expected.Select(c => (c.Beam, c.Column)), best.Best.ToArray().Select(c => (c.Beam, c.Column)));
        foreach ((Candidate wanted, Candidate actual) in expected.Zip(best.Best.ToArray()))
            Assert.Equal(wanted.Score, actual.Score, Math.Max(1, Math.Abs(wanted.Score)) * 1e-6f);
    }

    [Fact]
    public void Of_equal_candidates_the_first_stay()
    {
        BestCandidates best = new(3);
        best.Add([1, 1, 1, 1], 0, 0);
        best.Add([1, 1, 1, 1], 0, 1);

        Assert.Equal([(0, 0), (0, 1), (0, 2)], best.Best.ToArray().Select(c => (c.Beam, c.Column)));
        best.Clear();
        best.Add([float.NegativeInfinity, 2, float.NegativeInfinity], -1, 0);
        Assert.Equal([new Candidate(-1, 0, 1)], best.Best.ToArray());
    }

    private static float[] Logits(Random random, int columns)
    {
        float[] logits = [.. Enumerable.Range(0, columns).Select(_ => random.NextSingle() * 30 - 15)];
        for (int i = 1; i < columns; i += 7)
            logits[i] = float.NegativeInfinity;
        return logits;
    }
}

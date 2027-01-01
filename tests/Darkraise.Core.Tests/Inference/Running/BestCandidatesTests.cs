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
            best.Add(new LogitRow(beams[b]), beamScore, b);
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
        best.Add(new LogitRow([1, 1, 1, 1]), 0, 0);
        best.Add(new LogitRow([1, 1, 1, 1]), 0, 1);

        Assert.Equal([(0, 0), (0, 1), (0, 2)], best.Best.ToArray().Select(c => (c.Beam, c.Column)));
        best.Clear();
        best.Add(new LogitRow([float.NegativeInfinity, 2, float.NegativeInfinity]), -1, 0);
        Assert.Equal([new Candidate(-1, 0, 1)], best.Best.ToArray());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Selected_logits_give_the_candidates_of_all(bool wouldEnd, bool bansEnd)
    {
        const int columns = 4000,
            end = 0;
        Random random = new(3);
        Selection selection = Selection.For(columns, kept: 9, beams: 4)!;
        MarkerConstraint markers = new([1, 2, 3, 4, 5, 6, 7, 8], end);
        OpenMarkers open = new([7, 6], [2, 1], 0);
        for (int i = 0; i < 20; i++)
        {
            float[] all = [.. Enumerable.Range(0, columns).Select(_ => random.NextSingle() * 12 - 6)];
            all[end] = wouldEnd ? 10 : 0;
            int[] largest =
            [
                .. Enumerable.Range(selection.Kept, columns - selection.Kept).OrderByDescending(column => all[column]),
            ];
            int[] selected = largest[..selection.Count];
            float[] numbers =
            [
                .. all[..selection.Kept],
                .. selected.Select(column => all[column]),
                (float)Math.Log(largest[selection.Count..].Sum(column => Math.Exp(all[column]))),
                .. selected.Select(column => (float)column),
            ];
            Assert.Equal(selection.Columns, numbers.Length);

            Candidate[] expected = Choose(new LogitRow(all), selected),
                actual = Choose(new LogitRow(numbers, selection), selected);

            Assert.Equal(wouldEnd && !bansEnd ? 3 : 8, expected.Length);
            Assert.Equal(expected.Select(c => c.Column), actual.Select(c => c.Column));
            foreach ((Candidate wanted, Candidate candidate) in expected.Zip(actual))
                Assert.Equal(wanted.Score, candidate.Score, 1e-5f);
        }

        Assert.Null(Selection.For(9, kept: 9, beams: 4));

        Candidate[] Choose(LogitRow row, int[] selected)
        {
            if (bansEnd)
                row.Ban(end);
            row.Ban(selected[1]);
            row.Ban(selected[^1]);
            markers.Apply(ref row, open);
            BestCandidates best = new(8);
            best.Add(row, -2, 0);
            return best.Best.ToArray();
        }
    }

    private static float[] Logits(Random random, int columns)
    {
        float[] logits = [.. Enumerable.Range(0, columns).Select(_ => random.NextSingle() * 30 - 15)];
        for (int i = 1; i < columns; i += 7)
            logits[i] = float.NegativeInfinity;
        return logits;
    }
}

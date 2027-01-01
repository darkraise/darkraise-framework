using Darkraise.Imaging;
using Darkraise.Models.Building;

namespace Darkraise.Tests.Models.Building;

public sealed class RoundLogTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rounds-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Add_CountsKeepsTheFileAndJudgesAgainstTheBest()
    {
        Assert.StartsWith("the first", Add(Round(90, 88)).Verdict, StringComparison.Ordinal);
        string better = Add(Round(92, 88)).Verdict;
        string worse = Add(Round(91, 88)).Verdict;
        string torn = Add(Round(96, 96) with { BadEdges = 3 }).Verdict;

        Assert.StartsWith("better than round 1", better, StringComparison.Ordinal);
        Assert.Contains("front 90 to 92", better, StringComparison.Ordinal);
        Assert.DoesNotContain("left", better, StringComparison.Ordinal);
        Assert.StartsWith("worse than round 2", worse, StringComparison.Ordinal);
        Assert.StartsWith("worse than round 2", torn, StringComparison.Ordinal);
        Assert.Contains("bad edges 0 to 3", torn, StringComparison.Ordinal);
        Assert.Equal([1, 2, 3, 4], RoundLog.Read(_folder).Rounds.Select(round => round.Number));
        Assert.Equal("file of 92"u8.ToArray(), File.ReadAllBytes(Path.Combine(_folder, "rounds", "0002.json")));
    }

    [Fact]
    public void Add_CountsTheTriesOfAPartByThemselves()
    {
        Add(Round(90, 88));
        Add(Alone(50, 5));

        AddedRound second = Add(Alone(50, 6));

        Assert.Equal(2, second.Tries);
        Assert.StartsWith("worse than round 2", second.Verdict, StringComparison.Ordinal);
        Assert.Equal(2, Add(Round(91, 88)).Tries);
    }

    [Fact]
    public void Add_OtherPictures_AreNotComparedWith()
    {
        Add(Round(90, 88));

        Assert.StartsWith("the first", Add(Round(80, 80) with { ViewsHash = "other" }).Verdict, StringComparison.Ordinal);
    }

    [Fact]
    public void Add_ABetterColourAndAllElseEqual_IsBetterAndSaysInWhat()
    {
        Add(Painted(90, 12));

        string nearer = Add(Painted(90, 9)).Verdict;
        string holds = Add(Painted(90, 7)).Verdict;
        string traded = Add(Painted(89, 8.5)).Verdict;

        Assert.Equal("better than round 1, the best so far; better: colours 12 to 9", nearer);
        Assert.Equal("better than round 2, the best so far; better: colours 9 to 7, holds colours now", holds);
        Assert.StartsWith("worse than round 3", traded, StringComparison.Ordinal);
        Assert.Contains("misses colours now", traded, StringComparison.Ordinal);
    }

    [Fact]
    public void Add_ANumberThatReadsTheSame_IsNotTold()
    {
        Add(Painted(90, 7.001));

        Assert.Equal("worse than round 1, the best so far", Add(Painted(90, 7.004)).Verdict);
    }

    [Fact]
    public void Add_WhatOneRoundWasNotAskedFor_DoesNotDecide()
    {
        Add(Round(90, 88));
        Round strict = Round(90, 88);
        strict = strict with
        {
            Gates = new Dictionary<string, FigureGate>(strict.Gates) { ["partNumbers"] = FigureGate.AtMost(300, 400) },
        };

        Assert.StartsWith("as good as round 1", Add(strict).Verdict, StringComparison.Ordinal);
    }

    [Fact]
    public void Add_TheOutlinesOfAPartAlone_AreNeitherToldNorCounted()
    {
        // They only say how much of the figure the part covers: a lock made rightly slimmer covers less.
        Add(Alone(50, 6));

        Assert.Equal("better than round 1, the best so far; better: colours 6 to 5", Add(Alone(40, 5)).Verdict);
    }

    [Fact]
    public void Add_APaintedRound_IsHeldAgainstPaintedOnesAlone()
    {
        Add(Round(97, 97));

        string painted = Add(Painted(96, 20)).Verdict;
        string grey = Add(Round(98, 98)).Verdict;
        string again = Add(Painted(96, 7)).Verdict;

        Assert.Equal("the first round with colours measured; misses colours", painted);
        Assert.Equal(
            "better than round 1, the best so far; better: mean 97 to 98, front 97 to 98, left 97 to 98; measured no more: colours",
            grey
        );
        Assert.Equal("better than round 2, the best so far; better: colours 20 to 7, holds colours now", again);
    }

    [Fact]
    public void Add_AWalkThatTears_DoesNotTakeThePlaceOfARoundThatHoldsAll()
    {
        Add(Painted(96, 7));
        Round torn = Painted(96, 7);
        torn = torn with { Gates = new Dictionary<string, FigureGate>(torn.Gates) { ["tornEdges"] = FigureGate.AtMost(0, 9) } };

        Assert.Equal("the first round with tornEdges measured; misses tornEdges", Add(torn).Verdict);
        Assert.StartsWith("better than round 1", Add(Painted(96, 6)).Verdict, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_ALogOfAnOlderVersion_IsStillALog()
    {
        File.WriteAllText(
            Path.Combine(_folder, "rounds.jsonl"),
            """{"number":4,"at":"2026-01-01T00:00:00Z","mean":89,"views":{"front":90},"badEdges":0,"triangles":3,"missed":["outlineMean"],"viewsHash":"abc"}"""
                + "\n"
        );

        AddedRound next = Add(Round(92, 92));

        Assert.Equal(5, next.Round.Number);
        Assert.Contains("mean 89 to 92", next.Verdict, StringComparison.Ordinal);
    }

    [Fact]
    public void Add_ToALogOfAnOlderVersion_KeepsItsLinesAndCountsWhatTheyMissed()
    {
        const string Old =
            """{"number":4,"at":"2026-01-01T00:00:00Z","mean":96,"views":{"front":96},"badEdges":0,"triangles":56236,"missed":["triangles"],"viewsHash":"abc"}""";
        string log = Path.Combine(_folder, "rounds.jsonl");
        File.WriteAllText(log, Old);

        string verdict = Add(Round(95.5, 95.5)).Verdict;

        Assert.StartsWith("better than round 4", verdict, StringComparison.Ordinal);
        Assert.Contains("holds triangles now", verdict, StringComparison.Ordinal);
        Assert.StartsWith(Old + "\n{", File.ReadAllText(log), StringComparison.Ordinal);
        Assert.Equal(["triangles"], RoundLog.Read(_folder).Rounds[0].Missed);
    }

    [Fact]
    public void Read_ABrokenLog_NamesTheLine()
    {
        Add(Round(90, 88));
        File.AppendAllText(Path.Combine(_folder, "rounds.jsonl"), "{ broken\n");

        var error = Assert.Throws<MalformedFileException>(() => RoundLog.Read(_folder));

        Assert.Contains("line 2", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"number":1,"at":"2026-01-01T00:00:00Z","badEdges":0,"triangles":3}""")]
    [InlineData("""{"number":1,"views":null}""")]
    [InlineData("""{"number":1,"views":{},"gates":{"colours":null}}""")]
    public void Read_ALineWithoutItsLists_NamesTheLine(string line)
    {
        File.WriteAllText(Path.Combine(_folder, "rounds.jsonl"), line + "\n");

        var error = Assert.Throws<MalformedFileException>(() => RoundLog.Read(_folder));

        Assert.Contains("line 1", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Add_FromLogsReadAtTheSameTime_KeepsEveryRound()
    {
        RoundLog[] logs = [.. Enumerable.Range(0, 8).Select(_ => RoundLog.Read(_folder))];

        Parallel.ForEach(logs, (log, _, i) => log.Add(Round(90 + i, 88), System.Text.Encoding.UTF8.GetBytes($"file {90 + i}")));

        IReadOnlyList<Round> rounds = RoundLog.Read(_folder).Rounds;
        Assert.Equal(Enumerable.Range(1, 8), rounds.Select(round => round.Number));
        foreach (Round round in rounds)
            Assert.Equal(
                $"file {round.Views["front"]}",
                File.ReadAllText(Path.Combine(_folder, "rounds", $"{round.Number:0000}.json"))
            );
    }

    [Fact]
    public void Add_WhatBelongsToItCannotBePutInPlace_CountsNothing()
    {
        Add(Round(90, 88));
        string log = File.ReadAllText(Path.Combine(_folder, "rounds.jsonl"));

        Assert.Throws<IOException>(() =>
            RoundLog.Read(_folder).Add(Round(91, 88), "file"u8, () => throw new IOException("in use"))
        );

        Assert.Equal(log, File.ReadAllText(Path.Combine(_folder, "rounds.jsonl")));
        Assert.Equal(["0001.json"], Directory.GetFiles(Path.Combine(_folder, "rounds"), "*.json*").Select(Path.GetFileName));
        Assert.Equal(2, Add(Round(92, 88)).Round.Number);
    }

    [Fact]
    public void Add_WhatWasSet_StandsInItsLine_AndNothingWhereNothingWas()
    {
        Add(
            Round(90, 88) with
            {
                Set = new Dictionary<string, string> { ["wide"] = "0.3", ["tint"] = "#AA5533" },
            }
        );
        Add(Round(91, 88));

        string[] lines = File.ReadAllLines(Path.Combine(_folder, "rounds.jsonl"));
        IReadOnlyList<Round> rounds = RoundLog.Read(_folder).Rounds;

        Assert.Contains("\"set\":{\"wide\":\"0.3\",\"tint\":\"#AA5533\"}", lines[0], StringComparison.Ordinal);
        Assert.DoesNotContain("\"set\"", lines[1], StringComparison.Ordinal);
        Assert.Equal("0.3", rounds[0].Set!["wide"]);
        Assert.Null(rounds[1].Set);
    }

    [Fact]
    public void Add_SeveralRounds_NumbersThemInARowAndJudgesEachAgainstThoseBefore()
    {
        const string Old =
            """{"number":4,"at":"2026-01-01T00:00:00Z","mean":89,"views":{"front":90},"badEdges":0,"triangles":3,"missed":["outlineMean"],"viewsHash":"abc"}""";
        File.WriteAllText(Path.Combine(_folder, "rounds.jsonl"), Old);
        int placed = 0;

        IReadOnlyList<AddedRound> added = RoundLog
            .Read(_folder)
            .Add([Round(92, 92), Round(94, 94), Round(93, 93)], "variants"u8, () => placed++);

        Assert.Equal([5, 6, 7], added.Select(one => one.Round.Number));
        Assert.Equal([2, 3, 4], added.Select(one => one.Tries));
        Assert.StartsWith("better than round 4", added[0].Verdict, StringComparison.Ordinal);
        Assert.StartsWith("better than round 5", added[1].Verdict, StringComparison.Ordinal);
        Assert.StartsWith("worse than round 6", added[2].Verdict, StringComparison.Ordinal);
        Assert.Equal(1, placed);
        Assert.Equal([4, 5, 6, 7], RoundLog.Read(_folder).Rounds.Select(round => round.Number));
        Assert.StartsWith(Old + "\n{", File.ReadAllText(Path.Combine(_folder, "rounds.jsonl")), StringComparison.Ordinal);
        foreach (string name in new[] { "0005.json", "0006.json", "0007.json" })
            Assert.Equal("variants", File.ReadAllText(Path.Combine(_folder, "rounds", name)));
        Assert.Throws<ArgumentException>(() => RoundLog.Read(_folder).Add([], "none"u8));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Add_SeveralRoundsOfWhichOneCannotBeKept_CountsNone(bool isTheirFiles)
    {
        Add(Round(90, 88));
        string log = File.ReadAllText(Path.Combine(_folder, "rounds.jsonl"));
        string kept = Path.Combine(_folder, "rounds");
        // One of a log that was taken away, which has to come back, and a folder where the third is to stand.
        File.WriteAllText(Path.Combine(kept, "0002.json"), "older");
        if (!isTheirFiles)
            Directory.CreateDirectory(Path.Combine(kept, "0004.json"));
        Action putInPlace = isTheirFiles ? () => throw new IOException("in use") : () => { };

        Assert.ThrowsAny<IOException>(() =>
            RoundLog.Read(_folder).Add([Round(91, 88), Round(92, 88), Round(93, 88)], "file"u8, putInPlace)
        );

        Assert.Equal(log, File.ReadAllText(Path.Combine(_folder, "rounds.jsonl")));
        Assert.Equal(
            ["0001.json", "0002.json"],
            Directory.GetFiles(kept, "*.json*").Select(Path.GetFileName).Order(StringComparer.Ordinal)
        );
        Assert.Equal("older", File.ReadAllText(Path.Combine(kept, "0002.json")));
        Assert.Equal(["rounds.jsonl"], Directory.GetFiles(_folder).Select(Path.GetFileName));
    }

    [Fact]
    public void Add_SeveralRoundsFromLogsReadAtTheSameTime_KeepsThoseOfEachInARow()
    {
        RoundLog[] logs = [.. Enumerable.Range(0, 6).Select(_ => RoundLog.Read(_folder))];

        Parallel.ForEach(logs, (log, _, i) => log.Add([Round(10 + i, 1), Round(10 + i, 2), Round(10 + i, 3)], "file"u8));

        IReadOnlyList<Round> rounds = RoundLog.Read(_folder).Rounds;
        Assert.Equal(Enumerable.Range(1, 18), rounds.Select(round => round.Number));
        foreach (Round[] three in rounds.Chunk(3))
        {
            Assert.Single(three.Select(round => round.Views["front"]).Distinct());
            Assert.Equal([1.0, 2, 3], three.Select(round => round.Views["left"]));
        }
    }

    private AddedRound Add(Round round) =>
        RoundLog.Read(_folder).Add(round, System.Text.Encoding.UTF8.GetBytes($"file of {round.Views["front"]}"));

    /// <summary>A part alone, whose numbers have no bar.</summary>
    private static Round Alone(double outlines, double colours) =>
        Round(outlines, outlines) with
        {
            Only = "hand.L",
            Gates = new Dictionary<string, FigureGate> { ["colours"] = FigureGate.Told(colours) },
        };

    private static Round Painted(double outlines, double colours)
    {
        Round round = Round(outlines, outlines);
        return round with
        {
            Gates = new Dictionary<string, FigureGate>(round.Gates) { ["colours"] = FigureGate.AtMost(8, colours) },
        };
    }

    private static Round Round(double front, double left) =>
        new()
        {
            Mean = (front + left) / 2,
            Views = new Dictionary<string, double> { ["front"] = front, ["left"] = left },
            ViewsHash = "abc",
            Gates = new Dictionary<string, FigureGate>
            {
                ["triangles"] = FigureGate.AtMost(40_000, 100),
                ["outlineMean"] = FigureGate.MoreThan(95, (front + left) / 2),
            },
        };
}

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
        string torn = Add(Round(96, 96) with { BadEdges = 3, Missed = ["badEdges"] }).Verdict;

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
        Add(Round(50, 50) with { Only = "hand.L" });

        AddedRound second = Add(Round(40, 50) with { Only = "hand.L" });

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
    public void Read_ABrokenLog_NamesTheLine()
    {
        Add(Round(90, 88));
        File.AppendAllText(Path.Combine(_folder, "rounds.jsonl"), "{ broken\n");

        var error = Assert.Throws<MalformedFileException>(() => RoundLog.Read(_folder));

        Assert.Contains("line 2", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"number":1,"at":"2026-01-01T00:00:00Z","badEdges":0,"triangles":3}""")]
    [InlineData("""{"number":1,"views":null,"missed":null}""")]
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

    private AddedRound Add(Round round) =>
        RoundLog.Read(_folder).Add(round, System.Text.Encoding.UTF8.GetBytes($"file of {round.Views["front"]}"));

    private static Round Round(double front, double left) =>
        new()
        {
            Mean = (front + left) / 2,
            Views = new Dictionary<string, double> { ["front"] = front, ["left"] = left },
            ViewsHash = "abc",
            Triangles = 100,
            Missed = ["outlineMean"],
        };
}

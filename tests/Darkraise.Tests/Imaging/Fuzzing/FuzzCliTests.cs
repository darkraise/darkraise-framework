using System.Text.Json;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

public sealed class FuzzCliTests
{
    private static readonly string[] VerdictFields =
    [
        "file",
        "kind",
        "message",
        "exceptionType",
        "stackTrace",
        "maxRequestBytes",
        "identifyBytes",
        "bufferBytes",
        "heapBytes",
        "elapsedMs",
    ];

    private static (int Exit, string Stdout) Cli(string[] args, Action<string>? runCampaign = null)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exit = FuzzCli.Main(args, stdout, stderr, runCampaign);
        return (exit, stdout.ToString());
    }

    [Fact]
    public void List_prints_every_target()
    {
        var (exit, stdout) = Cli(["list"]);

        Assert.Equal(0, exit);
        using JsonDocument document = JsonDocument.Parse(stdout);
        JsonElement[] listed = [.. document.RootElement.EnumerateArray()];
        Assert.Equal(FuzzTargets.All.Count, listed.Length);
        Assert.Equal(FuzzTargets.All.Count, listed.Length);
        for (int i = 0; i < listed.Length; i++)
        {
            FuzzTarget target = FuzzTargets.All[i];
            JsonElement item = listed[i];
            Assert.Equal(target.Id, item.GetProperty("id").GetString());
            Assert.Equal(target.InstrumentPrefixes, Strings(item.GetProperty("instrumentPrefixes")));
            Assert.Equal(target.SourcePaths, Strings(item.GetProperty("sourcePaths")));
            JsonElement budgets = item.GetProperty("budgets");
            Assert.Equal(target.Budgets.MaxRequest, budgets.GetProperty("maxRequest").GetInt64());
            Assert.Equal(target.Budgets.IdentifyBudget, budgets.GetProperty("identifyBudget").GetInt64());
            Assert.Equal(target.Budgets.BufferBudget, budgets.GetProperty("bufferBudget").GetInt64());
            Assert.Equal(target.Budgets.HeapCeiling, budgets.GetProperty("heapCeiling").GetInt64());
            Assert.Equal(target.Dictionary, item.GetProperty("dictionary").GetString());
            Assert.Equal(target.SelfTest, item.GetProperty("selfTest").GetBoolean());
        }
    }

    [Theory]
    [InlineData("pass")]
    [InlineData("crash")]
    [InlineData("no file")]
    [InlineData("unknown target")]
    public void Replay_prints_one_verdict_and_exits_by_kind(string row)
    {
        string path = Path.Combine(Path.GetTempPath(), $"fuzz-cli-{Guid.NewGuid():N}.bin");
        try
        {
            byte[] content = row == "crash" ? [1] : [3, .. PngFixture.Encode(4, 4, 8, 6, false, PngFixture.Samples(4, 4, 8, 6))];
            File.WriteAllBytes(path, content);
            string[] args = row switch
            {
                "pass" => ["replay", "png-decode", path],
                "crash" => ["replay", "self-test-crash", path],
                "no file" => ["replay", "png-decode"],
                "unknown target" => ["replay", "nope", path],
                _ => throw new ArgumentOutOfRangeException(nameof(row)),
            };

            var (exit, stdout) = Cli(args);

            if (row is "no file" or "unknown target")
            {
                Assert.Equal(2, exit);
                return;
            }
            Assert.Equal(row == "pass" ? 0 : 1, exit);
            string[] lines = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            string line = Assert.Single(lines);
            using JsonDocument verdict = JsonDocument.Parse(line);
            foreach (string field in VerdictFields)
                Assert.True(verdict.RootElement.TryGetProperty(field, out _), field);
            Assert.Equal(row, verdict.RootElement.GetProperty("kind").GetString());
            Assert.Equal(path, verdict.RootElement.GetProperty("file").GetString());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Run_forms_select_the_campaign()
    {
        var calls = new List<string>();

        Assert.Equal(0, Cli(["run=png-decode"], calls.Add).Exit);
        Assert.Equal(0, Cli(["run", "png-decode"], calls.Add).Exit);
        Assert.Equal(2, Cli(["run=nope"], calls.Add).Exit);

        Assert.Equal(2, calls.Count);
        Assert.All(calls, id => Assert.Equal("png-decode", id));
    }

    private static List<string> Strings(JsonElement array) => [.. array.EnumerateArray().Select(e => e.GetString() ?? "")];
}

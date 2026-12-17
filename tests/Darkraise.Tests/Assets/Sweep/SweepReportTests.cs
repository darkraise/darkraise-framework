using Darkraise.Assets.Sweep;

namespace Darkraise.Tests.Assets.Sweep;

public sealed class SweepReportTests
{
    private static SweepResult Result(string format, string path, SweepOutcome outcome, string reason = "") =>
        new(new SweepItem(format, path), outcome, reason);

    private static readonly SweepResult[] Mixed =
    [
        Result("png", @"C:\art\a.png", SweepOutcome.Ok),
        Result("glb", @"C:\art\g.glb", SweepOutcome.Crashed, "ArithmeticException: overflow"),
        Result("png", @"C:\art\b.png", SweepOutcome.Failed, "FileNotFoundException: Could not find file 'C:\\art\\b.png'."),
        Result("png", @"C:\art\c.png", SweepOutcome.Failed, "MalformedFileException: bad chunk at 12 of 3401"),
        Result("png", @"C:\art\d.png", SweepOutcome.Failed, "MalformedFileException: bad chunk at 7 of 96"),
        Result("jpg", @"C:\art\h.jpg", SweepOutcome.Ok),
        Result("png", @"C:\art\e.png", SweepOutcome.Failed, "FileNotFoundException: Could not find file 'C:\\art\\e.png'."),
        Result("png", @"C:\art\f.png", SweepOutcome.Hung, "no answer in 5 s"),
        Result("png", @"C:\art\i.png", SweepOutcome.Ok),
        Result("png", @"C:\art\j.png", SweepOutcome.Failed, "MalformedFileException: bad chunk at 1 of 2"),
    ];

    [Fact]
    public void The_report_counts_each_format_and_groups_what_did_not_load_by_reason_whatever_its_numbers_and_path()
    {
        using StringWriter text = new();
        SweepReport.Write(text, Mixed);

        Assert.Equal(
            [
                "png: 2 ok, 5 failed, 0 crashed, 1 hung",
                "  failed 3: MalformedFileException: bad chunk at # of #",
                @"    first: C:\art\c.png",
                "  failed 2: FileNotFoundException: Could not find file '<path>'.",
                @"    first: C:\art\b.png",
                "  hung 1: no answer in # s",
                @"    first: C:\art\f.png",
                "jpg: 1 ok, 0 failed, 0 crashed, 0 hung",
                "glb: 0 ok, 0 failed, 1 crashed, 0 hung",
                "  crashed 1: ArithmeticException: overflow",
                @"    first: C:\art\g.glb",
                "total: 3 ok, 5 failed, 1 crashed, 1 hung",
            ],
            text.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries)
        );
    }

    [Fact]
    public void The_failure_list_names_every_file_that_did_not_load_with_its_own_reason()
    {
        using StringWriter text = new();
        SweepReport.WriteFailures(text, Mixed[..4]);

        Assert.Equal(
            [
                "crashed\tglb\tC:\\art\\g.glb\tArithmeticException: overflow",
                "failed\tpng\tC:\\art\\b.png\tFileNotFoundException: Could not find file 'C:\\art\\b.png'.",
                "failed\tpng\tC:\\art\\c.png\tMalformedFileException: bad chunk at 12 of 3401",
            ],
            text.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries)
        );
    }

    [Theory]
    [InlineData(new string[0], 0)]
    [InlineData(new[] { nameof(SweepOutcome.Ok), nameof(SweepOutcome.Failed) }, 0)]
    [InlineData(new[] { nameof(SweepOutcome.Ok), nameof(SweepOutcome.Crashed) }, 1)]
    [InlineData(new[] { nameof(SweepOutcome.Hung), nameof(SweepOutcome.Ok) }, 1)]
    public void A_sweep_exits_1_only_when_a_file_crashed_or_hung(string[] outcomes, int exitCode) =>
        Assert.Equal(
            exitCode,
            SweepReport.ExitCode([.. outcomes.Select(name => Result("png", "a", Enum.Parse<SweepOutcome>(name), "r"))])
        );
}

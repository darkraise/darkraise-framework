using System.Globalization;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Faults;

// A3 in full: every workload in every mode it applies to, crashed before every logged operation under every loss
// pattern, and failed and cancelled at every operation. It runs apart from the core suite, for its length; three
// classes, so that xUnit runs them side by side.
[Trait("Category", FaultMatrix.Category)]
public sealed class FaultCrashMatrixTests(ITestOutputHelper output)
{
    [Theory]
    [MemberData(nameof(FaultWorkload.Cases), MemberType = typeof(FaultWorkload))]
    public async Task A_crash_at_any_operation_leaves_the_state_before_or_after_the_step_in_flight(string workload, string mode)
    {
        FaultRecording recording = await FaultRecording.OfAsync(workload, mode);

        foreach (LossPattern pattern in Enum.GetValues<LossPattern>())
        {
            bool drawn = pattern is LossPattern.Seeded or LossPattern.DirectoryLoss;
            CrashCount count = await recording.CrashEverywhereAsync(pattern, drawn ? FaultMatrix.Seeds : 1);

            string exempt = string.Join(' ', count.Exempt.Select(at => at.ToString(CultureInfo.InvariantCulture)));
            output.WriteLine($"{pattern}: {count.Points} crash points held, {count.Exempt.Count} exempt: {exempt}");
            // The exemption is for a journal created by the transaction in flight: DELETE mode's every one, and the first
            // of a new database.
            bool creates = pattern == LossPattern.DirectoryLoss && (mode == "DELETE" || workload == "create");
            Assert.Equal(creates, count.Exempt.Count > 0);
        }
    }
}

[Trait("Category", FaultMatrix.Category)]
public sealed class FaultErrorMatrixTests
{
    [Theory]
    [MemberData(nameof(FaultWorkload.Cases), MemberType = typeof(FaultWorkload))]
    public async Task An_io_error_at_any_operation_ends_the_step_rolled_back_or_with_its_outcome_unknown(
        string workload,
        string mode
    )
    {
        FaultRecording recording = await FaultRecording.OfAsync(workload, mode);

        foreach (int operation in recording.Operations)
            await recording.FailAsync(operation, cancel: false);
    }
}

[Trait("Category", FaultMatrix.Category)]
public sealed class FaultCancellationMatrixTests
{
    [Theory]
    [MemberData(nameof(FaultWorkload.Cases), MemberType = typeof(FaultWorkload))]
    public async Task A_cancellation_at_any_operation_ends_the_step_rolled_back_or_lets_it_finish(string workload, string mode)
    {
        FaultRecording recording = await FaultRecording.OfAsync(workload, mode);

        foreach (int operation in recording.Operations)
            await recording.FailAsync(operation, cancel: true);
    }
}

internal static class FaultMatrix
{
    public const string Category = "SqliteFaults";

    // Draws per crash point of the patterns that choose at random what a crash keeps.
    public const int Seeds = 24;
}

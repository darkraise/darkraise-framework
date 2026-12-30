using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Faults;

// A3 on one workload per mode, everywhere the core suite runs: a crash before every logged operation, and an I/O error
// and a cancellation at every operation. FaultMatrixTests runs every workload under every pattern.
public sealed class FaultSmokeTests
{
    public static TheoryData<string, string> Cases =>
        new()
        {
            { "spill-rolled-back", "TRUNCATE" },
            { "savepoint", "PERSIST" },
            { "reuse", "DELETE" },
            { "checkpoint", "WAL" },
        };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_crash_at_any_operation_leaves_the_state_before_or_after_the_step_in_flight(string workload, string mode)
    {
        FaultRecording recording = await FaultRecording.OfAsync(workload, mode);

        CrashCount count = await recording.CrashEverywhereAsync(LossPattern.Seeded, seeds: 2);

        Assert.Empty(count.Exempt);
        Assert.True(count.Points > 20, $"{count.Points} crash points");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task An_io_error_at_any_operation_ends_the_step_rolled_back_or_with_its_outcome_unknown(
        string workload,
        string mode
    )
    {
        FaultRecording recording = await FaultRecording.OfAsync(workload, mode);

        foreach (int operation in recording.Operations)
            await recording.FailAsync(operation, cancel: false);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_cancellation_at_any_operation_ends_the_step_rolled_back_or_lets_it_finish(string workload, string mode)
    {
        FaultRecording recording = await FaultRecording.OfAsync(workload, mode);

        foreach (int operation in recording.Operations)
            await recording.FailAsync(operation, cancel: true);
    }
}

using System.Diagnostics;
using Darkraise.Assets.Sweep;

namespace Darkraise.Tests.Assets.Sweep;

public sealed class WorkerProcessTests
{
    // The test project references the tool, so the build copies its executable next to the tests.
    internal static string Executable { get; } =
        Path.Combine(
            AppContext.BaseDirectory,
            OperatingSystem.IsWindows() ? "darkraise-assets-sweep.exe" : "darkraise-assets-sweep"
        );

    internal static IWorkerChannel StartWorker() => new WorkerProcess(Executable, ["worker"]);

    private static readonly TimeSpan Long = TimeSpan.FromSeconds(60);

    [Fact]
    public void The_tool_s_worker_answers_each_request_it_is_sent()
    {
        using TempTree tree = new();
        string good = tree.WritePng("ünïcode name.png");
        string garbage = tree.Write("garbage.png", [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]);
        using var worker = new WorkerProcess(Executable, ["worker"]);

        worker.Send($"png\t{good}");
        Assert.Equal(ReceiveStatus.Line, worker.Receive(Long, out string first));
        worker.Send($"png\t{garbage}");
        Assert.Equal(ReceiveStatus.Line, worker.Receive(Long, out string second));

        Assert.Equal("ok", first);
        Assert.StartsWith("failed\tUnsupportedFormatException: ", second);
    }

    [Fact]
    public void A_process_that_exits_without_answering_reports_its_exit_code()
    {
        using var worker = new WorkerProcess(Executable, ["no-such-verb"]);

        worker.Send("png\tany.png");

        Assert.Equal(ReceiveStatus.Exited, worker.Receive(Long, out string text));
        Assert.Equal($"exit code 2 (0x2), process {worker.ProcessId}", text);
    }

    [Fact]
    public void A_process_that_does_not_answer_in_time_times_out_and_disposing_it_ends_the_process()
    {
        var worker = new WorkerProcess(Executable, ["worker"]);
        Process? running = null;
        try
        {
            // Nothing was sent, so the worker waits for a request and never answers.
            Assert.Equal(ReceiveStatus.TimedOut, worker.Receive(TimeSpan.FromMilliseconds(300), out _));
            running = Process.GetProcessById(worker.ProcessId);
            // Opened while it runs: Windows still lists an ended process while anything holds a handle to it, and may
            // give its id to another one afterwards.
            _ = running.SafeHandle;
            Assert.False(running.HasExited);
        }
        finally
        {
            worker.Dispose();
        }

        using (running)
            Assert.True(running.HasExited);
    }
}

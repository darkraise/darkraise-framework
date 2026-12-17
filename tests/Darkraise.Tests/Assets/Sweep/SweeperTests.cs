using System.Collections.Concurrent;
using Darkraise.Assets.Sweep;

namespace Darkraise.Tests.Assets.Sweep;

public sealed class SweeperTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private static readonly (ReceiveStatus, string) Fine = (ReceiveStatus.Line, "ok");

    [Fact]
    public void Each_file_gets_the_outcome_its_worker_reported_and_one_worker_serves_them_all()
    {
        SweepItem[] items = [new("png", "a.png"), new("glb", "b c.glb"), new("png", "d.png")];
        var workers = new FakeWorkers(request =>
            request switch
            {
                "png\ta.png" => Fine,
                "glb\tb c.glb" => (ReceiveStatus.Line, "failed\tMalformedFileException: bad\tchunk"),
                "png\td.png" => (ReceiveStatus.Line, "crashed\tArithmeticException: overflow"),
                _ => throw new InvalidOperationException(request),
            }
        );

        IReadOnlyList<SweepResult> results = new Sweeper(workers.Start, Timeout, workers: 1).Run(items);

        Assert.Equal(
            [
                new SweepResult(items[0], SweepOutcome.Ok, ""),
                new SweepResult(items[1], SweepOutcome.Failed, "MalformedFileException: bad\tchunk"),
                new SweepResult(items[2], SweepOutcome.Crashed, "ArithmeticException: overflow"),
            ],
            results
        );
        Assert.Equal(["start 0", "end 0"], workers.Log);
        Assert.Equal(["png\ta.png", "glb\tb c.glb", "png\td.png"], workers.Started[0].Requests);
    }

    [Theory]
    [InlineData(nameof(ReceiveStatus.TimedOut), "", nameof(SweepOutcome.Hung), "no answer in 5 s")]
    [InlineData(nameof(ReceiveStatus.Exited), "exit code 3", nameof(SweepOutcome.Crashed), "worker exited: exit code 3")]
    [InlineData(nameof(ReceiveStatus.Line), "hello", nameof(SweepOutcome.Crashed), "unexpected reply 'hello'")]
    [InlineData(nameof(ReceiveStatus.Line), "failed", nameof(SweepOutcome.Crashed), "unexpected reply 'failed'")]
    [InlineData(nameof(ReceiveStatus.Line), "ok\tand more", nameof(SweepOutcome.Crashed), "unexpected reply 'ok\tand more'")]
    public void A_worker_that_hangs_exits_or_answers_out_of_protocol_marks_its_file_and_is_replaced_before_the_next(
        string statusName,
        string text,
        string outcomeName,
        string reason
    )
    {
        ReceiveStatus status = Enum.Parse<ReceiveStatus>(statusName);
        SweepOutcome outcome = Enum.Parse<SweepOutcome>(outcomeName);
        SweepItem[] items = [new("png", "a"), new("png", "b"), new("png", "c")];
        var workers = new FakeWorkers(request => request == "png\tb" ? (status, text) : Fine);

        IReadOnlyList<SweepResult> results = new Sweeper(workers.Start, Timeout, workers: 1).Run(items);

        Assert.Equal(
            [
                new SweepResult(items[0], SweepOutcome.Ok, ""),
                new SweepResult(items[1], outcome, reason),
                new SweepResult(items[2], SweepOutcome.Ok, ""),
            ],
            results
        );
        Assert.Equal(["start 0", "end 0", "start 1", "end 1"], workers.Log);
        Assert.Equal(["png\ta", "png\tb"], workers.Started[0].Requests);
        Assert.Equal(["png\tc"], workers.Started[1].Requests);
        Assert.All(workers.Started.SelectMany(channel => channel.Timeouts), waited => Assert.Equal(Timeout, waited));
    }

    [Fact]
    public void Several_workers_run_at_once_and_the_results_keep_the_files_order()
    {
        const int Workers = 4;
        SweepItem[] items = [.. Enumerable.Range(0, 40).Select(index => new SweepItem("png", $"{index}.png"))];
        var seen = new ConcurrentBag<string>();
        // Every reply waits until four workers are waiting together: with fewer at once the first wait gives up.
        using var together = new Barrier(Workers);
        bool gaveUp = false;
        var workers = new FakeWorkers(request =>
        {
            seen.Add(request);
            if (Volatile.Read(ref gaveUp) || !together.SignalAndWait(TimeSpan.FromSeconds(20)))
            {
                Volatile.Write(ref gaveUp, true);
                return (ReceiveStatus.Line, "crashed\tthe workers did not run at once");
            }

            return request.EndsWith("7.png", StringComparison.Ordinal) ? (ReceiveStatus.Line, "failed\tseven") : Fine;
        });

        IReadOnlyList<SweepResult> results = new Sweeper(workers.Start, Timeout, Workers).Run(items);

        Assert.Equal(
            items.Select(item =>
                item.Path.EndsWith("7.png", StringComparison.Ordinal)
                    ? new SweepResult(item, SweepOutcome.Failed, "seven")
                    : new SweepResult(item, SweepOutcome.Ok, "")
            ),
            results
        );
        Assert.Equal(items.Select(item => $"png\t{item.Path}").Order(), seen.Order());
        Assert.Equal(Workers, workers.Started.Count);
        Assert.All(workers.Started, channel => Assert.True(channel.Disposed));
    }

    [Fact]
    public void A_sweep_of_no_files_starts_no_worker()
    {
        var workers = new FakeWorkers(_ => Fine);
        Assert.Empty(new Sweeper(workers.Start, Timeout, workers: 3).Run([]));
        Assert.Empty(workers.Log);
    }

    [Fact]
    public void Progress_is_told_the_running_count_after_each_file()
    {
        var workers = new FakeWorkers(_ => Fine);
        var counts = new List<int>();
        new Sweeper(workers.Start, Timeout, workers: 1).Run([new("png", "a"), new("png", "b"), new("png", "c")], counts.Add);
        Assert.Equal([1, 2, 3], counts);
    }

    [Fact]
    public void A_worker_that_cannot_start_ends_the_sweep_with_its_error()
    {
        var sweeper = new Sweeper(() => throw new FileNotFoundException("no worker"), Timeout, workers: 2);
        var thrown = Assert.ThrowsAny<Exception>(() => sweeper.Run([new("png", "a"), new("png", "b")]));
        Assert.Contains("no worker", thrown.ToString(), StringComparison.Ordinal);
    }
}

using Darkraise.Testing.Running;

namespace Darkraise.Tests.Testing.Running;

public sealed class ConsoleLineTests
{
    [Fact]
    public async Task Default_output_is_failures_skips_and_the_result_line()
    {
        StringWriter output = new();

        await TestRunner
            .RunAsync(ThreeCases(), new TestRunOptions { Workers = 1 }, output, new StringWriter(), new QuarterClock(), default)
            .WaitAsync(RunProbe.Limit);

        Assert.Equal("FAIL B 0.25 s\n  l1\n  l2\nskip c: why\nresult: 1 passed, 1 failed, 1 skipped\n", output.ToString());
    }

    [Fact]
    public async Task Verbose_adds_a_pass_line()
    {
        StringWriter output = new();

        await TestRunner
            .RunAsync(
                ThreeCases(),
                new TestRunOptions { Workers = 1, Verbose = true },
                output,
                new StringWriter(),
                new QuarterClock(),
                default
            )
            .WaitAsync(RunProbe.Limit);

        Assert.StartsWith("pass a 0.25 s\n", output.ToString());
    }

    [Fact]
    public async Task The_banner_comes_first()
    {
        StringWriter output = new();
        StringWriter error = new();
        string? outputInBody = null;
        string? errorInBody = null;
        TestCase[] one =
        [
            new()
            {
                Id = "a",
                Body = _ =>
                {
                    outputInBody = output.ToString();
                    errorInBody = error.ToString();
                    return ValueTask.CompletedTask;
                },
            },
        ];

        await TestRunner.RunAsync(one, Banner("hello"), output, error, TimeProvider.System, default).WaitAsync(RunProbe.Limit);
        StringWriter empty = new();
        await TestRunner
            .RunAsync([], Banner("hello"), empty, new StringWriter(), TimeProvider.System, default)
            .WaitAsync(RunProbe.Limit);
        StringWriter plain = new();
        await TestRunner
            .RunAsync(
                [new() { Id = "a", Body = _ => ValueTask.CompletedTask }],
                new TestRunOptions(),
                plain,
                new StringWriter(),
                TimeProvider.System,
                default
            )
            .WaitAsync(RunProbe.Limit);

        Assert.Equal("hello\n", outputInBody);
        Assert.Equal("start a\n", errorInBody);
        Assert.Equal("hello\nresult: 1 passed, 0 failed\n", output.ToString());
        Assert.Equal("hello\nresult: 0 passed, 0 failed\n", empty.ToString());
        Assert.Equal("result: 1 passed, 0 failed\n", plain.ToString());
    }

    [Fact]
    public async Task The_start_line_is_flushed_before_the_body()
    {
        FlushRecordingWriter error = new();
        string? flushedInBody = null;
        TestCase[] cases =
        [
            new()
            {
                Id = "a",
                Body = _ =>
                {
                    flushedInBody = error.LastFlushed;
                    return ValueTask.CompletedTask;
                },
            },
            new()
            {
                Id = "s",
                Skip = "off",
                Body = _ => ValueTask.CompletedTask,
            },
        ];

        await TestRunner
            .RunAsync(cases, new TestRunOptions { Workers = 1 }, new StringWriter(), error, TimeProvider.System, default)
            .WaitAsync(RunProbe.Limit);

        Assert.NotNull(flushedInBody);
        Assert.EndsWith("start a\n", flushedInBody);
        Assert.Equal("start a\n", error.ToString());
    }

    [Fact]
    public async Task The_clock_is_read_as_the_contract_states()
    {
        CountingClock clock = new();
        TestCase[] cases =
        [
            .. new[] { "a", "b", "c" }.Select(id => new TestCase { Id = id, Body = _ => ValueTask.CompletedTask }),
        ];

        TestRunSummary summary = await TestRunner
            .RunAsync(
                cases,
                new TestRunOptions { DefaultTimeout = TimeSpan.Zero },
                new StringWriter(),
                new StringWriter(),
                clock,
                default
            )
            .WaitAsync(RunProbe.Limit);

        Assert.Equal(3, summary.Passed);
        Assert.Equal((2, 6), (clock.UtcNowReadings, clock.TimestampReadings));
    }

    [Fact]
    public async Task Blocks_of_one_event_are_never_interleaved()
    {
        TestCase[] cases =
        [
            .. Enumerable
                .Range(0, 200)
                .Select(i => new TestCase
                {
                    Id = $"c{i:000}",
                    Body = async _ =>
                    {
                        await Task.Yield();
                        throw new TestFailedException($"c{i:000} one\nc{i:000} two\nc{i:000} three");
                    },
                }),
        ];
        StringWriter output = new();

        TestRunSummary summary = await TestRunner
            .RunAsync(cases, new TestRunOptions { Workers = 8 }, output, new StringWriter(), TimeProvider.System, default)
            .WaitAsync(RunProbe.Limit);

        Assert.Equal(200, summary.Failed);
        string[] lines = output.ToString().Split('\n');
        int[] heads = [.. Enumerable.Range(0, lines.Length).Where(i => lines[i].StartsWith("FAIL ", StringComparison.Ordinal))];
        Assert.Equal(200, heads.Length);
        foreach (int head in heads)
        {
            string id = lines[head].Split(' ')[1];
            Assert.Equal([$"  {id} one", $"  {id} two", $"  {id} three"], lines[(head + 1)..(head + 4)]);
        }
    }

    private static TestRunOptions Banner(string banner) => new() { Banner = banner };

    private static TestCase[] ThreeCases() =>
        [
            new() { Id = "a", Body = _ => ValueTask.CompletedTask },
            new()
            {
                Id = "b",
                DisplayName = "B",
                Body = _ => throw new TestFailedException("l1\r\nl2"),
            },
            new()
            {
                Id = "c",
                Skip = "why",
                Body = _ => ValueTask.CompletedTask,
            },
        ];

    private sealed class QuarterClock : TimeProvider
    {
        private long timestamp;

        public override long TimestampFrequency => 4;

        public override long GetTimestamp() => Interlocked.Increment(ref timestamp);
    }

    private sealed class CountingClock : TimeProvider
    {
        private int utcNowReadings;
        private int timestampReadings;

        public int UtcNowReadings => Volatile.Read(ref utcNowReadings);

        public int TimestampReadings => Volatile.Read(ref timestampReadings);

        public override DateTimeOffset GetUtcNow()
        {
            Interlocked.Increment(ref utcNowReadings);
            return base.GetUtcNow();
        }

        public override long GetTimestamp()
        {
            Interlocked.Increment(ref timestampReadings);
            return base.GetTimestamp();
        }
    }

    private sealed class FlushRecordingWriter : StringWriter
    {
        private readonly object gate = new();
        private string? lastFlushed;

        public string? LastFlushed
        {
            get
            {
                lock (gate)
                    return lastFlushed;
            }
        }

        public override void Flush()
        {
            base.Flush();
            lock (gate)
                lastFlushed = ToString();
        }
    }
}

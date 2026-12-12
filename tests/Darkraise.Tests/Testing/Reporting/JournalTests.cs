using System.Text;
using Darkraise.Testing.Reporting;
using Darkraise.Testing.Running;
using Darkraise.Tests.Testing.Running;
using TestResult = Darkraise.Testing.Running.TestResult;

namespace Darkraise.Tests.Testing.Reporting;

public sealed class JournalTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "darkraise-journal-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }

    [Fact]
    public async Task The_file_is_the_format()
    {
        string path = Path.Combine(root, "new", "journal.txt");
        TestCase[] cases =
        [
            new()
            {
                Id = "a",
                DisplayName = "A",
                Body = _ => ValueTask.CompletedTask,
            },
            new() { Id = "b", Body = _ => throw new TestFailedException("x\ty\nz") },
            new()
            {
                Id = "c",
                Skip = "off",
                Body = _ => ValueTask.CompletedTask,
            },
        ];

        await RunAsync(cases, new TestRunOptions { Workers = 1, JournalPath = path }, clock: new QuarterClock());

        Assert.Equal(
            Encoding.UTF8.GetBytes(
                "darkraise-journal\t1\t3\ncase\ta\tA\ncase\tb\tb\ncase\tc\tc\nstart\ta\nend\ta\tPassed\t2500000\t\t\n"
                    + "start\tb\nend\tb\tFailed\t2500000\tx\\ty\\nz\t\nend\tc\tSkipped\t0\toff\t\n"
            ),
            File.ReadAllBytes(path)
        );
    }

    [Fact]
    public async Task Text_is_utf8_with_four_escapes()
    {
        string path = Path.Combine(root, "journal.txt");
        TestCase[] cases =
        [
            new()
            {
                Id = "a\tb",
                DisplayName = "A\\B\r",
                Body = context =>
                {
                    context.TestOutputHelper.WriteLine("line 1\nligne \u00E9 2");
                    throw new TestFailedException("\u00E9\U0001F600\\\r\uD83D\tz\uDE00");
                },
            },
        ];

        await RunAsync(cases, new TestRunOptions { Workers = 1, JournalPath = path }, clock: new QuarterClock());

        // A surrogate with no partner is written as U+FFFD, whether an escape or the end of the field follows it.
        Assert.Equal(
            Encoding.UTF8.GetBytes(
                "darkraise-journal\t1\t1\ncase\ta\\tb\tA\\\\B\\r\nstart\ta\\tb\n"
                    + "end\ta\\tb\tFailed\t2500000\t\u00E9\U0001F600\\\\\\r\uFFFD\\tz\uFFFD\tline 1\\nligne \u00E9 2\\n\n"
            ),
            File.ReadAllBytes(path)
        );
    }

    [Fact]
    public async Task A_line_is_complete_as_soon_as_a_test_ends()
    {
        string path = Path.Combine(root, "journal.txt");
        string? seen = null;
        TestCase[] cases =
        [
            new() { Id = "first", Body = _ => ValueTask.CompletedTask },
            new()
            {
                Id = "second",
                Body = _ =>
                {
                    seen = ReadShared(path);
                    return ValueTask.CompletedTask;
                },
            },
        ];

        await RunAsync(cases, new TestRunOptions { Workers = 1, JournalPath = path });

        string firstEnd = File.ReadAllLines(path).Single(line => line.StartsWith("end\tfirst\t", StringComparison.Ordinal));
        Assert.NotNull(seen);
        Assert.EndsWith("start\tsecond\n", seen);
        Assert.Contains(firstEnd + "\n", seen, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_line_of_a_parallel_run_parses()
    {
        string path = Path.Combine(root, "journal.txt");
        TestCase[] cases =
        [
            .. Enumerable
                .Range(0, 200)
                .Select(i => new TestCase
                {
                    Id = $"case {i}",
                    Body = context =>
                    {
                        if (i % 5 == 0)
                            context.TestOutputHelper.WriteLine($"output\t{i} \\ end");
                        if (i % 3 == 0)
                            throw new TestFailedException($"failed\t{i}\nback \\ slash\r");
                        return ValueTask.CompletedTask;
                    },
                }),
        ];

        TestRunSummary summary = await RunAsync(cases, new TestRunOptions { Workers = 8, JournalPath = path });

        string[] lines = File.ReadAllText(path).Split('\n');
        Assert.Equal("", lines[^1]);
        Dictionary<string, int> startedAt = new(StringComparer.Ordinal);
        Dictionary<string, int> endedAt = new(StringComparer.Ordinal);
        for (int i = 0; i < lines.Length - 1; i++)
        {
            string[] fields = lines[i].Split('\t');
            int expected = fields[0] switch
            {
                "darkraise-journal" or "case" => 3,
                "start" => 2,
                "end" => 6,
                _ => -1,
            };
            Assert.Equal(expected, fields.Length);
            if (fields[0] == "start")
                startedAt.Add(fields[1], i);
            else if (fields[0] == "end")
                endedAt.Add(fields[1], i);
        }
        Assert.Equal(200, endedAt.Count);
        Assert.All(endedAt, end => Assert.True(startedAt[end.Key] < end.Value, end.Key));

        JournalContents read = JournalReader.Read(path);
        Assert.Equal(200, read.Results.Count);
        for (int i = 0; i < 200; i++)
        {
            TestResult expected = summary.Results[i];
            TestResult actual = read.Results[i];
            Assert.Equal(expected.Case.Id, actual.Case.Id);
            Assert.Equal(expected.Outcome, actual.Outcome);
            Assert.Equal(expected.Duration, actual.Duration);
            Assert.Equal(expected.Message, actual.Message);
            Assert.Equal(expected.Output, actual.Output);
        }
        Assert.Contains(read.Results, result => result.Output.Contains('\t', StringComparison.Ordinal));
        Assert.Contains(read.Results, result => result.Message?.Contains('\n', StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task A_torn_last_line_is_ignored()
    {
        string path = Path.Combine(root, "journal.txt");
        TestRunSummary summary = await RunAsync(Passing(3), new TestRunOptions { Workers = 1, JournalPath = path });
        byte[] bytes = File.ReadAllBytes(path);
        int lastLine = Array.LastIndexOf(bytes, (byte)'\n', bytes.Length - 2) + 1;
        Assert.Equal("end\tcase 3\t", Encoding.UTF8.GetString(bytes, lastLine, 11));
        File.WriteAllBytes(path, bytes[..(lastLine + 7)]);

        JournalContents read = JournalReader.Read(path);

        Assert.Equal(summary.Results.Take(2).Select(Shape), read.Results.Take(2).Select(Shape));
        Assert.Equal(TestOutcome.Failed, read.Results[2].Outcome);
        Assert.Equal("the process ended while this test was running", read.Results[2].Message);
    }

    [Fact]
    public async Task A_case_never_started_is_not_run()
    {
        string path = Path.Combine(root, "journal.txt");
        TestRunSummary summary = await RunAsync(Passing(5), new TestRunOptions { Workers = 1, JournalPath = path });
        string text = File.ReadAllText(path);
        int secondEnd = text.IndexOf("end\tcase 2\t", StringComparison.Ordinal);
        File.WriteAllText(path, text[..(text.IndexOf('\n', secondEnd) + 1)]);

        JournalContents read = JournalReader.Read(path);

        Assert.Equal(5, read.Cases.Count);
        Assert.Equal(summary.Results.Take(2).Select(Shape), read.Results.Take(2).Select(Shape));
        Assert.All(
            read.Results.Skip(2),
            result =>
            {
                Assert.Equal(TestOutcome.NotRun, result.Outcome);
                Assert.Equal("the process ended before this test started", result.Message);
            }
        );
    }

    [Fact]
    public async Task An_early_end_writes_the_not_run_lines()
    {
        string path = Path.Combine(root, "journal.txt");
        using CancellationTokenSource cancellation = new();
        TestCase[] cases =
        [
            new()
            {
                Id = "first",
                Body = _ =>
                {
                    cancellation.Cancel();
                    return ValueTask.CompletedTask;
                },
            },
            .. Passing(3),
        ];

        TestRunSummary summary = await RunAsync(
            cases,
            new TestRunOptions { Workers = 1, JournalPath = path },
            cancellationToken: cancellation.Token
        );

        string[] lines = File.ReadAllLines(path);
        Assert.True(summary.EndedEarly);
        foreach (string id in new[] { "case 1", "case 2", "case 3" })
        {
            Assert.Contains($"end\t{id}\tNotRun\t0\tthe run was cancelled\t", lines);
            Assert.DoesNotContain($"start\t{id}", lines);
        }
    }

    [Fact]
    public async Task A_journal_that_cannot_be_created_runs_no_test()
    {
        Directory.CreateDirectory(root);
        string file = Path.Combine(root, "a-file");
        File.WriteAllText(file, "x");
        string path = Path.Combine(file, "journal.txt");
        int ran = 0;
        TestCase[] cases =
        [
            .. Enumerable
                .Range(1, 2)
                .Select(i => new TestCase
                {
                    Id = $"case {i}",
                    Body = _ =>
                    {
                        Interlocked.Increment(ref ran);
                        return ValueTask.CompletedTask;
                    },
                }),
        ];
        StringWriter output = new();
        StringWriter error = new();

        TestRunSummary summary = await RunAsync(
            cases,
            new TestRunOptions
            {
                Workers = 1,
                JournalPath = path,
                ProgramName = "p",
                Banner = "hello",
            },
            output,
            error
        );

        Assert.Equal(0, ran);
        string[] errorLines = error.ToString().Split('\n');
        Assert.Equal(2, errorLines.Length);
        Assert.Equal("", errorLines[1]);
        Assert.StartsWith("p: cannot write ", errorLines[0]);
        Assert.Contains(path, errorLines[0], StringComparison.Ordinal);
        Assert.Equal("", output.ToString());
        Assert.True(summary.WriteFailed);
        Assert.Equal(2, summary.Results.Count);
        Assert.Equal(2, summary.NotRun);
        Assert.All(summary.Results, result => Assert.Equal(TestOutcome.NotRun, result.Outcome));
    }

    [Fact]
    public void A_file_without_the_header_is_refused()
    {
        Directory.CreateDirectory(root);
        string path = Path.Combine(root, "journal.txt");
        File.WriteAllText(path, "hello\n");

        Assert.Throws<InvalidDataException>(() => JournalReader.Read(path));
    }

    [Theory]
    [InlineData("start\ta\nstart\ta\n")]
    [InlineData("end\ta\tSkipped\t0\twhy\t\nstart\ta\n")]
    [InlineData("start\ta\nend\ta\tFailed\t1\tbad\t\nend\ta\tPassed\t2\t\t\n")]
    [InlineData("end\ta\tPassed\t1\t\t\n")]
    public void Invalid_event_order_is_refused(string events)
    {
        Directory.CreateDirectory(root);
        string file = Path.Combine(root, "events");
        File.WriteAllText(file, "darkraise-journal\t1\t1\ncase\ta\ta\n" + events);
        Assert.Throws<InvalidDataException>(() => JournalReader.Read(file));
    }

    private static Task<TestRunSummary> RunAsync(
        IReadOnlyList<TestCase> cases,
        TestRunOptions options,
        StringWriter? output = null,
        StringWriter? error = null,
        TimeProvider? clock = null,
        CancellationToken cancellationToken = default
    ) =>
        TestRunner
            .RunAsync(
                cases,
                options,
                output ?? new StringWriter(),
                error ?? new StringWriter(),
                clock ?? TimeProvider.System,
                cancellationToken
            )
            .WaitAsync(RunProbe.Limit, CancellationToken.None);

    private static TestCase[] Passing(int count) =>
        [.. Enumerable.Range(1, count).Select(i => new TestCase { Id = $"case {i}", Body = _ => ValueTask.CompletedTask })];

    private static (string Id, TestOutcome Outcome, TimeSpan Duration, string? Message, string Output) Shape(TestResult result) =>
        (result.Case.Id, result.Outcome, result.Duration, result.Message, result.Output);

    private static string ReadShared(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }

    private sealed class QuarterClock : TimeProvider
    {
        private long timestamp;

        public override long TimestampFrequency => 4;

        public override long GetTimestamp() => Interlocked.Increment(ref timestamp);
    }
}

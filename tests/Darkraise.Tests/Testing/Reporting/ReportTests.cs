using System.Diagnostics;
using System.Xml.Linq;
using Darkraise.Testing.Running;
using Darkraise.Tests.Testing.Running;
using FrameworkSkipException = Darkraise.Testing.SkipException;

namespace Darkraise.Tests.Testing.Reporting;

public sealed class ReportTests : IDisposable
{
    private static readonly XNamespace Trx = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    private readonly string root = Path.Combine(Path.GetTempPath(), "darkraise-report-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }

    [Fact]
    public async Task Ci_summary_reads_the_trx_with_the_same_totals()
    {
        string directory = Path.Combine(root, "trx");
        await RunFiveAsync(resultsPath: Path.Combine(directory, "run.trx"));

        ProcessStartInfo start = new(Python()) { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(Path.Combine(RepositoryRoot(), "tools", "ci-summary.py"));
        start.ArgumentList.Add("--suite");
        start.ArgumentList.Add("framework=" + directory);
        (int code, string output) = Execute(start, 60);

        Assert.Equal(0, code);
        Assert.Contains("| framework | 5 | 2 | 1 | 2 |", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_trx_holds_names_outcomes_messages_and_output()
    {
        string path = Path.Combine(root, "run.trx");
        await RunFiveAsync(resultsPath: path);

        XElement[] results = [.. XDocument.Load(path).Descendants(Trx + "UnitTestResult")];

        Assert.Equal(
            ["Case A", "Case B", "Case C", "Case D", "Case E"],
            results.Select(result => (string?)result.Attribute("testName"))
        );
        Assert.Equal(
            ["Passed", "Passed", "Failed", "NotExecuted", "NotExecuted"],
            results.Select(result => (string?)result.Attribute("outcome"))
        );
        Assert.Equal("first line\nsecond line", Message(results[2]));
        Assert.Equal("why", Message(results[3]));
        Assert.Equal("the run was cancelled", Message(results[4]));
        Assert.Equal("output one\noutput two\n", results[0].Element(Trx + "Output")?.Element(Trx + "StdOut")?.Value);
        Assert.Null(results[1].Element(Trx + "Output"));
    }

    [Fact]
    public async Task The_junit_file_matches_the_results()
    {
        string path = Path.Combine(root, "run.xml");
        await RunFiveAsync(junitPath: path);

        XElement suite = Assert.Single(XDocument.Load(path).Elements("testsuite"));

        Assert.Equal("5", (string?)suite.Attribute("tests"));
        Assert.Equal("1", (string?)suite.Attribute("failures"));
        Assert.Equal("2", (string?)suite.Attribute("skipped"));
        Assert.Equal(5, suite.Elements("testcase").Count());
        XElement failure = Assert.Single(suite.Descendants("failure"));
        Assert.Equal("first line", (string?)failure.Attribute("message"));
        Assert.Equal("first line\nsecond line", failure.Value);
        Assert.Equal(
            ["why", "the run was cancelled"],
            suite.Descendants("skipped").Select(skipped => (string?)skipped.Attribute("message"))
        );
    }

    [Fact]
    public async Task Reports_are_written_once_at_the_end()
    {
        string trx = Path.Combine(root, "reports", "run.trx");
        string junit = Path.Combine(root, "reports", "run.xml");
        bool? existedDuringRun = null;
        TestCase[] cases =
        [
            new() { Id = "first", Body = _ => ValueTask.CompletedTask },
            new()
            {
                Id = "second",
                Body = _ =>
                {
                    existedDuringRun = File.Exists(trx) || File.Exists(junit);
                    return ValueTask.CompletedTask;
                },
            },
        ];

        await RunAsync(
            cases,
            new TestRunOptions
            {
                Workers = 1,
                ResultsPath = trx,
                JUnitPath = junit,
            }
        );

        Assert.False(existedDuringRun);
        Assert.True(File.Exists(trx));
        Assert.True(File.Exists(junit));
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "reports"), "*.tmp"));
    }

    [Fact]
    public async Task An_unwritable_report_sets_the_flag_and_spares_the_other()
    {
        string file = NewFile();
        string junit = Path.Combine(root, "run.xml");
        StringWriter error = new();

        TestRunSummary summary = await RunFiveAsync(
            resultsPath: Path.Combine(file, "run.trx"),
            junitPath: junit,
            programName: "p",
            error: error
        );

        Assert.True(summary.WriteFailed);
        Assert.Contains(error.ToString().Split('\n'), line => line.StartsWith("p: cannot write ", StringComparison.Ordinal));
        Assert.True(File.Exists(junit));
    }

    [Fact]
    public async Task A_journal_that_cannot_be_created_writes_no_report()
    {
        string file = NewFile();
        string trx = Path.Combine(root, "run.trx");
        string junit = Path.Combine(root, "run.xml");
        StringWriter error = new();

        await RunAsync(
            Passing(2),
            new TestRunOptions
            {
                Workers = 1,
                JournalPath = Path.Combine(file, "journal.txt"),
                ResultsPath = trx,
                JUnitPath = junit,
            },
            error
        );

        Assert.False(File.Exists(trx));
        Assert.False(File.Exists(junit));
        string[] lines = error.ToString().Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.Equal("", lines[1]);
    }

    [Fact]
    public async Task A_run_that_ended_early_still_writes_its_reports()
    {
        string trx = Path.Combine(root, "run.trx");
        string junit = Path.Combine(root, "run.xml");
        using ManualResetEventSlim release = new();
        TestCase[] cases =
        [
            new()
            {
                Id = "blocked",
                Timeout = TimeSpan.FromMilliseconds(100),
                Body = _ =>
                {
                    release.Wait(RunProbe.Limit);
                    return ValueTask.CompletedTask;
                },
            },
            .. Passing(2),
        ];

        try
        {
            TestRunSummary summary = await RunAsync(
                cases,
                new TestRunOptions
                {
                    Workers = 1,
                    GracePeriod = TimeSpan.FromMilliseconds(100),
                    ResultsPath = trx,
                    JUnitPath = junit,
                }
            );

            Assert.True(summary.EndedEarly);
            Assert.True(File.Exists(junit));
            Assert.Equal(
                ["Failed", "NotExecuted", "NotExecuted"],
                XDocument.Load(trx).Descendants(Trx + "UnitTestResult").Select(result => (string?)result.Attribute("outcome"))
            );
        }
        finally
        {
            release.Set();
        }
    }

    // Two passing cases (the first writes two lines), one failing with a two-line message, one that skips after it
    // cancels the run, and one the cancelled run never starts.
    private static async Task<TestRunSummary> RunFiveAsync(
        string? resultsPath = null,
        string? junitPath = null,
        string programName = "darkraise-testing",
        StringWriter? error = null
    )
    {
        using CancellationTokenSource cancellation = new();
        TestCase[] cases =
        [
            new()
            {
                Id = "a",
                DisplayName = "Case A",
                Body = context =>
                {
                    context.TestOutputHelper.WriteLine("output one");
                    context.TestOutputHelper.WriteLine("output two");
                    return ValueTask.CompletedTask;
                },
            },
            new()
            {
                Id = "b",
                DisplayName = "Case B",
                Body = _ => ValueTask.CompletedTask,
            },
            new()
            {
                Id = "c",
                DisplayName = "Case C",
                Body = _ => throw new TestFailedException("first line\nsecond line"),
            },
            new()
            {
                Id = "d",
                DisplayName = "Case D",
                Body = _ =>
                {
                    cancellation.Cancel();
                    throw new FrameworkSkipException("why");
                },
            },
            new()
            {
                Id = "e",
                DisplayName = "Case E",
                Body = _ => ValueTask.CompletedTask,
            },
        ];
        TestRunSummary summary = await RunAsync(
            cases,
            new TestRunOptions
            {
                Workers = 1,
                ResultsPath = resultsPath,
                JUnitPath = junitPath,
                ProgramName = programName,
            },
            error,
            cancellation.Token
        );
        Assert.Equal((2, 1, 1, 1), (summary.Passed, summary.Failed, summary.Skipped, summary.NotRun));
        return summary;
    }

    private string NewFile()
    {
        Directory.CreateDirectory(root);
        string file = Path.Combine(root, "a-file");
        File.WriteAllText(file, "x");
        return file;
    }

    private static Task<TestRunSummary> RunAsync(
        IReadOnlyList<TestCase> cases,
        TestRunOptions options,
        StringWriter? error = null,
        CancellationToken cancellationToken = default
    ) =>
        TestRunner
            .RunAsync(cases, options, new StringWriter(), error ?? new StringWriter(), TimeProvider.System, cancellationToken)
            .WaitAsync(RunProbe.Limit, CancellationToken.None);

    private static TestCase[] Passing(int count) =>
        [.. Enumerable.Range(1, count).Select(i => new TestCase { Id = $"case {i}", Body = _ => ValueTask.CompletedTask })];

    private static string? Message(XElement result) =>
        result.Element(Trx + "Output")?.Element(Trx + "ErrorInfo")?.Element(Trx + "Message")?.Value;

    private static string RepositoryRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !File.Exists(Path.Combine(directory, "Darkraise Framework.slnx")))
            directory = Path.GetDirectoryName(directory);
        return directory ?? throw new InvalidOperationException("The repository root was not found.");
    }

    private static string Python()
    {
        foreach (string name in new[] { "python3", "python" })
        {
            try
            {
                ProcessStartInfo probe = new(name, "--version") { RedirectStandardOutput = true, RedirectStandardError = true };
                if (Execute(probe, 20).Code == 0)
                    return name;
            }
            catch (System.ComponentModel.Win32Exception) { }
        }
        Assert.Skip("no Python interpreter on this host");
        return "";
    }

    private static (int Code, string Output) Execute(ProcessStartInfo start, int seconds)
    {
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(seconds * 1000))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"{start.FileName} did not exit within {seconds} s");
        }
        process.WaitForExit();
        return (process.ExitCode, output.Result + error.Result);
    }
}

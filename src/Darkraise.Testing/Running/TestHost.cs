using System.Globalization;
using System.Runtime.InteropServices;
using Darkraise.Testing.Reporting;

namespace Darkraise.Testing.Running;

/// <summary>Runs a test program's cases as its command line asks and turns the outcome into an exit code.</summary>
public static class TestHost
{
    /// <summary>
    /// Runs the cases on the console, with the system clock; an interrupt or a termination signal ends the run early
    /// instead of ending the process.
    /// </summary>
    /// <param name="args">The program's command line.</param>
    /// <param name="cases">The program's cases, in registry order.</param>
    /// <returns>The exit code: 2 usage error, 4 ended early, 1 a test failed, 5 a file could not be written, 3 too few tests selected, else 0.</returns>
    public static async Task<int> RunAsync(string[] args, IReadOnlyList<TestCase> cases)
    {
        using CancellationTokenSource cancellation = new();
        Action<PosixSignalContext> stop = context =>
        {
            context.Cancel = true;
            cancellation.Cancel();
        };
        using PosixSignalRegistration interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, stop);
        using PosixSignalRegistration terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, stop);
        return await RunAsync(args, cases, Console.Out, Console.Error, TimeProvider.System, cancellation.Token)
            .ConfigureAwait(false);
    }

    /// <summary>Runs the cases as the arguments ask.</summary>
    /// <param name="args">The command line.</param>
    /// <param name="cases">The cases, in registry order.</param>
    /// <param name="output">The writer that receives the result lines, listings and the usage text.</param>
    /// <param name="error">The writer that receives the start lines and the error messages.</param>
    /// <param name="timeProvider">The clock that times the tests and their limits.</param>
    /// <param name="cancellationToken">The token that ends the run early.</param>
    /// <returns>The exit code: 2 usage error, 4 ended early, 1 a test failed, 5 a file could not be written, 3 too few tests selected, else 0.</returns>
    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        IReadOnlyList<TestCase> cases,
        TextWriter output,
        TextWriter error,
        TimeProvider timeProvider,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(cases);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (!CommandLine.TryParse(args, out CommandLineOptions? options, out string? problem))
        {
            Write(error, $"{CommandLine.ProgramName}: {problem}\n{CommandLine.Usage}");
            return 2;
        }
        if (options.Help)
        {
            Write(output, CommandLine.Usage);
            return 0;
        }
        if (options.ReportFrom is { } journalPath)
            return ReportFrom(journalPath, options, error, timeProvider);

        HashSet<string> ids = new(cases.Count, StringComparer.Ordinal);
        foreach (TestCase testCase in cases)
        {
            if (!ids.Add(testCase.Id))
            {
                Write(error, $"{CommandLine.ProgramName}: duplicate test id: {testCase.Id}\n");
                return 1;
            }
        }

        IReadOnlyList<TestCase> selected =
            options.Selection.Count == 0
                ? cases
                :
                [
                    .. cases.Where(testCase =>
                        IsSelected(testCase, options)
                        && (options.Shard is not { } shard || TestShard.Of(testCase, shard.Count) == shard.Index)
                    ),
                ];
        if (selected.Count == 0)
        {
            string given = options.Selection.Count == 0 ? "" : " (" + string.Join(' ', options.Selection) + ")";
            Write(error, $"{CommandLine.ProgramName}: no test was selected{given}\n");
            return 3;
        }
        if (options.List)
        {
            int length = 0;
            foreach (var testCase in selected)
                length = checked(length + testCase.Id.Length + 1);
            Write(
                output,
                string.Create(
                    length,
                    selected,
                    static (text, list) =>
                    {
                        foreach (var testCase in list)
                        {
                            testCase.Id.AsSpan().CopyTo(text);
                            text[testCase.Id.Length] = '\n';
                            text = text[(testCase.Id.Length + 1)..];
                        }
                    }
                )
            );
            return 0;
        }

        TestRunOptions defaults = new();
        TestRunOptions runOptions = new()
        {
            Workers = options.Workers ?? defaults.Workers,
            DefaultTimeout = options.TimeoutSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : defaults.DefaultTimeout,
            Verbose = options.Verbose,
            IncludeExplicit = options.IncludeExplicit,
            FailFast = options.FailFast,
            JournalPath = options.JournalPath,
            ResultsPath = options.ResultsPath,
            JUnitPath = options.JUnitPath,
        };
        TestRunSummary summary = await TestRunner
            .RunCore(selected, runOptions, output, error, timeProvider, validateIds: false, cancellationToken)
            .ConfigureAwait(false);

        bool tooFew = options.MinimumExpectedTests is { } minimum && selected.Count < minimum;
        if (tooFew)
            Write(
                output,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"ran {selected.Count} tests, expected at least {options.MinimumExpectedTests}\n"
                )
            );

        if (summary.EndedEarly)
            return 4;
        if (summary.Failed > 0)
            return 1;
        if (summary.WriteFailed)
            return 5;
        return tooFew ? 3 : 0;
    }

    private static int ReportFrom(string journalPath, CommandLineOptions options, TextWriter error, TimeProvider timeProvider)
    {
        JournalContents journal;
        try
        {
            journal = JournalReader.Read(journalPath);
        }
        catch (Exception exception) when (exception is InvalidDataException || RunWriter.IsWriteFailure(exception))
        {
            Write(error, $"{CommandLine.ProgramName}: cannot read {journalPath}: {exception.Message}\n");
            return 5;
        }

        // The journal records no times, so both reports span the moment they are written.
        DateTimeOffset now = timeProvider.GetUtcNow();
        bool writeFailed = false;
        if (options.ResultsPath is { } resultsPath)
            writeFailed |= !TryWrite(error, resultsPath, () => TrxWriter.Write(resultsPath, now, now, journal.Results));
        if (options.JUnitPath is { } junitPath)
            writeFailed |= !TryWrite(
                error,
                junitPath,
                () => JUnitWriter.Write(junitPath, CommandLine.ProgramName, now, now, journal.Results)
            );

        if (!journal.Complete || journal.Results.Any(result => result.Outcome is TestOutcome.Failed or TestOutcome.NotRun))
            return 1;
        return writeFailed ? 5 : 0;
    }

    private static bool TryWrite(TextWriter error, string path, Action write)
    {
        try
        {
            write();
            return true;
        }
        catch (Exception exception) when (RunWriter.IsWriteFailure(exception))
        {
            Write(error, $"{CommandLine.ProgramName}: cannot write {path}: {exception.Message}\n");
            return false;
        }
    }

    private static bool IsSelected(TestCase testCase, CommandLineOptions options) =>
        (options.Ids.Count == 0 || options.Ids.Contains(testCase.Id))
        && (
            options.Exclusions.Count == 0
            || !options.Exclusions.Exists(value => testCase.Id.Contains(value, StringComparison.Ordinal))
        )
        && (
            options.Filters.Count == 0 || options.Filters.Exists(filter => testCase.Id.Contains(filter, StringComparison.Ordinal))
        )
        && (options.Traits.Count == 0 || options.Traits.Exists(trait => Carries(testCase, trait)))
        && !options.NotTraits.Exists(trait => Carries(testCase, trait));

    private static bool Carries(TestCase testCase, KeyValuePair<string, string> trait) =>
        testCase.Traits.Any(carried => carried.Key == trait.Key && carried.Value == trait.Value);

    private static void Write(TextWriter writer, string text)
    {
        writer.Write(text);
        writer.Flush();
    }
}

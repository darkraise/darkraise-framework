using Darkraise.Testing.Running;

namespace Darkraise.AotTests;

internal static class CheckHost
{
    public static int Run(
        IReadOnlyList<string> arguments,
        IReadOnlyList<Check> checks,
        Platform platform,
        TextWriter output,
        TextWriter error,
        Func<DateTimeOffset> clock
    ) => Run(arguments, checks, platform, output, error, clock, default);

    internal static int Run(
        IReadOnlyList<string> arguments,
        IReadOnlyList<Check> checks,
        Platform platform,
        TextWriter output,
        TextWriter error,
        Func<DateTimeOffset> clock,
        CancellationToken cancellationToken
    )
    {
        CheckArguments? parsed = CheckArguments.Parse(arguments);
        if (parsed is null)
        {
            error.Write(CheckArguments.Usage + "\n");
            return 2;
        }

        List<Check> selected =
            parsed.Modules.Count == 0
                ? [.. checks]
                : [.. checks.Where(c => parsed.Modules.Any(m => c.Module.StartsWith(m, StringComparison.Ordinal)))];

        if (parsed.Expect is { } expected)
        {
            ExpectedWidths found = new(platform.Vector128, platform.Vector256);
            if (found != expected)
            {
                output.Write(platform.Describe(selected.Count) + "\n");
                error.Write($"darkraise-aot: expected widths {expected}, found {found}\n");
                return 1;
            }
        }

        TestCase[] cases = [.. selected.Select(ToCase)];
        TestRunOptions options = new()
        {
            Workers = 1,
            Verbose = true,
            DefaultTimeout = TimeSpan.Zero,
            ProgramName = "darkraise-aot",
            Banner = platform.Describe(selected.Count),
            ResultsPath = parsed.ResultsPath,
            JournalPath = parsed.ResultsPath is { } path ? path + ".journal" : null,
        };

        TestRunSummary summary;
        try
        {
            summary = TestRunner
                .RunAsync(cases, options, output, error, new ClockTimeProvider(clock), cancellationToken)
                .GetAwaiter()
                .GetResult();
        }
        catch (ArgumentException e)
        {
            error.Write($"darkraise-aot: {e.Message}\n");
            return 1;
        }

        bool tooFew = selected.Count < parsed.MinimumExpectedChecks;
        if (tooFew)
            output.Write($"ran {selected.Count} checks, expected at least {parsed.MinimumExpectedChecks}\n");

        return summary.Failed > 0 || summary.EndedEarly || summary.NotRun > 0 || tooFew || summary.WriteFailed ? 1 : 0;
    }

    private static TestCase ToCase(Check check)
    {
        string label = check.Module + " " + check.Name;
        return new TestCase
        {
            Id = label,
            DisplayName = label,
            Body = _ =>
            {
                if (RunOne(check) is { } message)
                    throw new TestFailedException(message);
                return ValueTask.CompletedTask;
            },
        };
    }

    private static string? RunOne(Check check)
    {
        using CheckContext context = new();
        try
        {
            check.Run(context);
            return null;
        }
        catch (CheckFailedException e)
        {
            return e.Message;
        }
        catch (Exception e)
        {
            return e.GetType().Name + ": " + e.Message;
        }
    }

    // Timestamps are the clock's ticks, so a duration is the difference of two clock readings.
    private sealed class ClockTimeProvider(Func<DateTimeOffset> clock) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => clock();

        public override long GetTimestamp() => clock().UtcTicks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }
}

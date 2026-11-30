using System.Globalization;
using Darkraise.Testing.Trx;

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

        DateTimeOffset start = clock();
        List<TrxResult> results = [];
        if (parsed.ResultsPath is { } path && !TryWrite(path, start, start, results, error))
            return 1;

        output.Write(platform.Describe(selected.Count) + "\n");

        if (parsed.Expect is { } expected)
        {
            ExpectedWidths found = new(platform.Vector128, platform.Vector256);
            if (found != expected)
            {
                error.Write($"darkraise-aot: expected widths {expected}, found {found}\n");
                return 1;
            }
        }

        int passed = 0;
        int failed = 0;
        bool writeFailed = false;
        foreach (Check check in selected)
        {
            string label = check.Module + " " + check.Name;
            error.Write("start " + label + "\n");
            error.Flush();

            DateTimeOffset before = clock();
            string? message = RunOne(check);
            DateTimeOffset after = clock();
            TimeSpan duration = after - before;
            string seconds = duration.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture);

            if (message is null)
            {
                passed++;
                output.Write($"pass {label} {seconds} s\n");
            }
            else
            {
                failed++;
                output.Write($"FAIL {label} {seconds} s\n");
                foreach (string line in message.Split('\n'))
                    output.Write("  " + line.TrimEnd('\r') + "\n");
            }

            results.Add(new TrxResult(label, message is null ? TrxOutcome.Passed : TrxOutcome.Failed, duration, message));
            if (parsed.ResultsPath is { } resultsPath && !writeFailed)
                writeFailed = !TryWrite(resultsPath, start, after, results, error);
        }

        output.Write($"result: {passed} passed, {failed} failed\n");
        bool tooFew = selected.Count < parsed.MinimumExpectedChecks;
        if (tooFew)
            output.Write($"ran {selected.Count} checks, expected at least {parsed.MinimumExpectedChecks}\n");

        return failed > 0 || tooFew || writeFailed ? 1 : 0;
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

    private static bool TryWrite(
        string path,
        DateTimeOffset start,
        DateTimeOffset finish,
        IReadOnlyList<TrxResult> results,
        TextWriter error
    )
    {
        try
        {
            TrxReport.Write(path, start, finish, results);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            error.Write($"darkraise-aot: cannot write {path}: {e.Message}\n");
            return false;
        }
    }
}

using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Testing.Running;

internal sealed class CommandLineOptions
{
    public List<string> Filters { get; } = [];

    public List<KeyValuePair<string, string>> Traits { get; } = [];

    public List<KeyValuePair<string, string>> NotTraits { get; } = [];

    // The selection options in the order given, each with its value, for the message of a run that selects nothing.
    public List<string> Selection { get; } = [];

    public List<string> Ids { get; } = [];

    public List<string> Exclusions { get; } = [];

    public bool IncludeExplicit { get; set; }

    public bool FailFast { get; set; }

    public bool List { get; set; }

    public int? Workers { get; set; }

    public int? TimeoutSeconds { get; set; }

    public string? ResultsPath { get; set; }

    public string? JUnitPath { get; set; }

    public string? JournalPath { get; set; }

    public string? ReportFrom { get; set; }

    public int? MinimumExpectedTests { get; set; }

    public (int Index, int Count)? Shard { get; set; }

    public bool Verbose { get; set; }

    public bool Help { get; set; }
}

internal static class CommandLine
{
    public const string ProgramName = "darkraise-testing";

    // A System.Threading timer takes a due time of at most 4,294,967,294 ms; a longer limit would throw in the runner.
    private const int MaximumTimeoutSeconds = 4_294_967;

    public const string Usage =
        "usage: darkraise-testing [options]\n"
        + "  --filter TEXT                 run the tests whose id contains TEXT (repeatable; any one matches)\n"
        + "  --trait NAME=VALUE            run only the tests that carry one of these traits (repeatable)\n"
        + "  --not-trait NAME=VALUE        leave out the tests that carry this trait (repeatable)\n"
        + "  --id ID                       select exact ids (repeatable)\n"
        + "  --exclude TEXT                exclude ids containing TEXT (repeatable)\n"
        + "  --explicit                    include explicit tests\n"
        + "  --fail-fast                   stop scheduling after the first failure\n"
        + "  --list                        print the selected test ids and run nothing\n"
        + "  --workers N                   run at most N tests at the same time (1 or more)\n"
        + "  --timeout SECONDS             the limit of a test that declares none (0 means no limit)\n"
        + "  --results FILE                write a TRX report\n"
        + "  --junit FILE                  write a JUnit report\n"
        + "  --journal FILE                write the run's journal as it goes\n"
        + "  --report-from JOURNAL         write the reports from a journal and run nothing\n"
        + "  --shard I/N                   run only shard I of N (classes and collections stay together)\n"
        + "  --minimum-expected-tests N    fail with code 3 when fewer than N tests are selected\n"
        + "  --verbose                     print a line for each passed test too\n"
        + "  --help                        print this text\n";

    public static bool TryParse(
        IReadOnlyList<string> args,
        [NotNullWhen(true)] out CommandLineOptions? options,
        [NotNullWhen(false)] out string? problem
    )
    {
        CommandLineOptions parsed = new();
        List<string> given = [];
        options = null;
        for (int i = 0; i < args.Count; i++)
        {
            string option = args[i];
            given.Add(option);
            switch (option)
            {
                case "--fail-fast":
                    parsed.FailFast = true;
                    continue;
                case "--explicit":
                    parsed.IncludeExplicit = true;
                    continue;
                case "--list":
                    parsed.List = true;
                    continue;
                case "--verbose":
                    parsed.Verbose = true;
                    continue;
                case "--help":
                    parsed.Help = true;
                    continue;
                case "--filter"
                or "--id"
                or "--exclude"
                or "--trait"
                or "--not-trait"
                or "--workers"
                or "--timeout"
                or "--results"
                or "--junit"
                or "--journal"
                or "--report-from"
                or "--shard"
                or "--minimum-expected-tests":
                    break;
                default:
                    problem = "unknown option " + option;
                    return false;
            }

            if (++i == args.Count)
            {
                problem = option + " needs a value";
                return false;
            }
            string value = args[i];
            switch (option)
            {
                case "--filter" or "--id" or "--exclude":
                    (
                        option == "--filter" ? parsed.Filters
                        : option == "--id" ? parsed.Ids
                        : parsed.Exclusions
                    ).Add(value);
                    parsed.Selection.AddRange([option, value]);
                    break;
                case "--trait" or "--not-trait":
                    int equals = value.IndexOf('=', StringComparison.Ordinal);
                    if (equals <= 0)
                    {
                        problem = $"{option} needs NAME=VALUE, not {value}";
                        return false;
                    }
                    KeyValuePair<string, string> trait = new(value[..equals], value[(equals + 1)..]);
                    (option == "--trait" ? parsed.Traits : parsed.NotTraits).Add(trait);
                    parsed.Selection.AddRange([option, value]);
                    break;
                case "--workers":
                    if (!TryInteger(value, 1, out int workers))
                    {
                        problem = $"--workers needs an integer of 1 or more, not {value}";
                        return false;
                    }
                    parsed.Workers = workers;
                    break;
                case "--timeout":
                    if (!TryInteger(value, 0, out int seconds) || seconds > MaximumTimeoutSeconds)
                    {
                        problem = $"--timeout needs an integer from 0 to {MaximumTimeoutSeconds}, not {value}";
                        return false;
                    }
                    parsed.TimeoutSeconds = seconds;
                    break;
                case "--minimum-expected-tests":
                    if (!TryInteger(value, 0, out int minimum))
                    {
                        problem = $"--minimum-expected-tests needs an integer of 0 or more, not {value}";
                        return false;
                    }
                    parsed.MinimumExpectedTests = minimum;
                    break;
                case "--shard":
                    if (!TestShard.TryParse(value, out int index, out int count))
                    {
                        problem = $"--shard needs I/N with 1 <= I <= N <= 64, not {value}";
                        return false;
                    }
                    parsed.Shard = (index, count);
                    parsed.Selection.AddRange([option, value]);
                    break;
                case "--results":
                    parsed.ResultsPath = value;
                    break;
                case "--junit":
                    parsed.JUnitPath = value;
                    break;
                case "--journal":
                    parsed.JournalPath = value;
                    break;
                default:
                    parsed.ReportFrom = value;
                    break;
            }
        }

        if (parsed.ReportFrom is not null)
        {
            string? other = given.FirstOrDefault(option =>
                option.StartsWith("--", StringComparison.Ordinal) && option is not ("--report-from" or "--results" or "--junit")
            );
            if (other is not null)
            {
                problem = "--report-from cannot be combined with " + other;
                return false;
            }
        }

        if (ReportPaths.Overlap(parsed.ReportFrom ?? parsed.JournalPath, parsed.ResultsPath, parsed.JUnitPath))
        {
            problem = ReportPaths.Conflict;
            return false;
        }
        options = parsed;
        problem = null;
        return true;
    }

    private static bool TryInteger(string text, int minimum, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= minimum;
}

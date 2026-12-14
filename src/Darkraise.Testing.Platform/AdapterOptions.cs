using System.Globalization;
using Darkraise.Testing.Running;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Extensions;
using Microsoft.Testing.Platform.Extensions.CommandLine;

namespace Darkraise.Testing.Platform;

internal sealed class AdapterOptions : ICommandLineOptionsProvider
{
    public const string ExactId = "id";
    public const string Exclude = "exclude";
    public const string IncludeExplicit = "explicit";
    public const string FailFast = "fail-fast";
    public const string Filter = "filter";
    public const string Trait = "trait";
    public const string NotTrait = "not-trait";
    public const string Workers = "workers";
    public const string TestTimeout = "test-timeout";
    public const string Shard = "shard";
    public const string Journal = "journal";
    public const string JUnit = "junit";

    public const int MaximumTimeoutSeconds = 4_294_967;

    public string Uid => "Darkraise.Testing.Options";

    public string Version => "1.0.0";

    public string DisplayName => "Darkraise.Testing";

    public string Description => "Selects and runs Darkraise.Testing cases.";

    public Task<bool> IsEnabledAsync() => Task.FromResult(true);

    public IReadOnlyCollection<CommandLineOption> GetCommandLineOptions() =>
        [
            new(ExactId, "Run only tests with these exact IDs.", ArgumentArity.OneOrMore, false),
            new(Exclude, "Exclude tests with IDs containing TEXT.", ArgumentArity.OneOrMore, false),
            new(IncludeExplicit, "Include explicit tests.", ArgumentArity.Zero, false),
            new(FailFast, "Stop scheduling after the first failure.", ArgumentArity.Zero, false),
            new(Filter, "Run only the tests whose id contains TEXT (repeatable: any matches).", ArgumentArity.OneOrMore, false),
            new(Trait, "Run only the tests carrying NAME=VALUE (repeatable: any matches).", ArgumentArity.OneOrMore, false),
            new(NotTrait, "Leave out the tests carrying NAME=VALUE (repeatable).", ArgumentArity.OneOrMore, false),
            new(Workers, "Run at most N tests at the same time (1 or more).", ArgumentArity.ExactlyOne, false),
            new(
                TestTimeout,
                "The limit in SECONDS of a test that declares none (0 means no limit).",
                ArgumentArity.ExactlyOne,
                false
            ),
            new(
                Shard,
                "Run only shard I of N (1 <= I <= N <= 64); a class or collection stays in one shard.",
                ArgumentArity.ExactlyOne,
                false
            ),
            new(Journal, "Write the run's journal to FILE.", ArgumentArity.ExactlyOne, false),
            new(JUnit, "Write a JUnit report to FILE.", ArgumentArity.ExactlyOne, false),
        ];

    public Task<ValidationResult> ValidateOptionArgumentsAsync(CommandLineOption commandOption, string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(commandOption);
        ArgumentNullException.ThrowIfNull(arguments);
        foreach (string argument in arguments)
        {
            if (Problem(commandOption.Name, argument) is { } problem)
                return ValidationResult.InvalidTask(problem);
        }
        return ValidationResult.ValidTask;
    }

    public Task<ValidationResult> ValidateCommandLineOptionsAsync(ICommandLineOptions commandLineOptions)
    {
        ArgumentNullException.ThrowIfNull(commandLineOptions);
        string? Value(string option) =>
            commandLineOptions.TryGetOptionArgumentList(option, out string[]? args) && args.Length > 0 ? args[^1] : null;

        // The controller writes TRX after the child has closed its journal. Reject
        // conflicts here, before either process can replace the other's output.
        string? trx = null;
        if (commandLineOptions.IsOptionSet("report-trx") && Value("report-trx-filename") is { } file)
            trx = Path.Combine(AppContext.BaseDirectory, Value("results-directory") ?? "TestResults", file);
        return ReportPaths.Overlap(Value(Journal), trx, Value(JUnit))
            ? ValidationResult.InvalidTask(ReportPaths.Conflict)
            : ValidationResult.ValidTask;
    }

    public static bool TryTrait(string text, out KeyValuePair<string, string> trait)
    {
        int equals = text.IndexOf('=', StringComparison.Ordinal);
        trait = equals > 0 ? new(text[..equals], text[(equals + 1)..]) : default;
        return equals > 0;
    }

    public static bool TryInteger(string text, int minimum, int maximum, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= minimum && value <= maximum;

    private static string? Problem(string option, string value) =>
        option switch
        {
            Trait or NotTrait when !TryTrait(value, out _) => $"--{option} needs NAME=VALUE, not {value}",
            Workers when !TryInteger(value, 1, int.MaxValue, out _) => $"--workers needs an integer of 1 or more, not {value}",
            TestTimeout when !TryInteger(value, 0, MaximumTimeoutSeconds, out _) =>
                $"--test-timeout needs an integer from 0 to {MaximumTimeoutSeconds}, not {value}",
            Shard when !TestShard.TryParse(value, out _, out _) => $"--shard needs I/N with 1 <= I <= N <= 64, not {value}",
            _ => null,
        };
}

using System.Globalization;

namespace Darkraise.Data.AotTests;

internal sealed record SuiteArguments(string? ResultsPath, int MinimumExpectedTests)
{
    public const string Usage = "usage: darkraise-data-tests [--results FILE] [--minimum-expected-tests N]";

    /// <summary>Returns <see langword="null"/> for a usage error.</summary>
    public static SuiteArguments? Parse(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        string? results = null;
        int? minimum = null;
        for (int index = 0; index < arguments.Count; index += 2)
        {
            if (index + 1 >= arguments.Count)
                return null;
            string value = arguments[index + 1];
            switch (arguments[index])
            {
                case "--results" when results is null:
                    results = value;
                    break;
                case "--minimum-expected-tests"
                    when minimum is null && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed):
                    minimum = parsed;
                    break;
                default:
                    return null;
            }
        }
        return new SuiteArguments(results, minimum ?? 0);
    }
}

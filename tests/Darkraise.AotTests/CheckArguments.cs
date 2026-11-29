using System.Globalization;

namespace Darkraise.AotTests;

internal readonly record struct ExpectedWidths(bool V128, bool V256)
{
    public override string ToString() =>
        (V128, V256) switch
        {
            (false, false) => "none",
            (true, false) => "v128",
            (false, true) => "v256",
            _ => "v128,v256",
        };
}

internal sealed record CheckArguments(
    IReadOnlyList<string> Modules,
    ExpectedWidths? Expect,
    string? ResultsPath,
    int MinimumExpectedChecks
)
{
    public const string Usage =
        "usage: darkraise-aot [--module PREFIX]... [--expect WIDTHS] [--results FILE] [--minimum-expected-checks N]";

    public static CheckArguments? Parse(IReadOnlyList<string> arguments)
    {
        List<string> modules = [];
        ExpectedWidths? expect = null;
        string? results = null;
        int? minimum = null;

        for (int i = 0; i < arguments.Count; i++)
        {
            string option = arguments[i];
            if (option is not ("--module" or "--expect" or "--results" or "--minimum-expected-checks"))
                return null;
            if (i + 1 == arguments.Count)
                return null;
            string value = arguments[++i];

            switch (option)
            {
                case "--module":
                    modules.Add(value);
                    break;
                case "--expect":
                    if (expect is not null || ParseWidths(value) is not { } widths)
                        return null;
                    expect = widths;
                    break;
                case "--results":
                    if (results is not null)
                        return null;
                    results = value;
                    break;
                default:
                    if (minimum is not null || !int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n))
                        return null;
                    minimum = n;
                    break;
            }
        }

        return new CheckArguments(modules, expect, results, minimum ?? 0);
    }

    private static ExpectedWidths? ParseWidths(string value)
    {
        if (value == "none")
            return new ExpectedWidths(false, false);

        bool v128 = false;
        bool v256 = false;
        foreach (string part in value.Split(','))
        {
            switch (part)
            {
                case "v128" when !v128:
                    v128 = true;
                    break;
                case "v256" when !v256:
                    v256 = true;
                    break;
                default:
                    return null;
            }
        }

        return new ExpectedWidths(v128, v256);
    }
}

using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Imaging.Benchmarks;

/// <summary>What <c>imaging-bench bench</c> takes after <c>bench</c>: row ids, and <c>--force-gate</c>.</summary>
public static class HarnessArguments
{
    public const string ForceGate = "--force-gate";

    /// <summary>
    /// Reads the runner's arguments. False, naming the argument in <paramref name="unknown"/>, when one starts with
    /// <c>--</c> but is not a flag the runner takes: a mistyped flag must stop the run, because dropping it would
    /// run the rows ungated without a word.
    /// </summary>
    public static bool TryParse(
        IReadOnlyList<string> arguments,
        [NotNullWhen(true)] out HarnessOptions? options,
        [NotNullWhen(false)] out string? unknown
    )
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var rows = new List<string>();
        bool forceGate = false;
        foreach (string argument in arguments)
        {
            if (argument == ForceGate)
            {
                forceGate = true;
            }
            else if (argument.StartsWith("--", StringComparison.Ordinal))
            {
                options = null;
                unknown = argument;
                return false;
            }
            else
            {
                rows.Add(argument);
            }
        }
        options = new HarnessOptions(rows, forceGate);
        unknown = null;
        return true;
    }
}

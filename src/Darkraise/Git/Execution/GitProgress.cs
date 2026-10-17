using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Darkraise.Git.Execution;

public sealed record GitProgress(string Phase, int? Percent, string Line);

internal static partial class GitProgressParser
{
    [GeneratedRegex(@"^(?:remote:\s*)?(?<phase>[A-Za-z][A-Za-z ]*?):\s+(?<percent>[0-9]{1,3})%")]
    private static partial Regex PercentPattern();

    internal static bool TryParse(string line, [NotNullWhen(true)] out GitProgress? progress)
    {
        var match = PercentPattern().Match(line);
        if (!match.Success)
        {
            progress = null;
            return false;
        }

        var percent = int.Parse(match.Groups["percent"].Value, CultureInfo.InvariantCulture);
        progress = new GitProgress(match.Groups["phase"].Value, percent, line);
        return true;
    }
}

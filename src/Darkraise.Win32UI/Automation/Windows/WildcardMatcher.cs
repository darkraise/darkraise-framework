using System.Text.RegularExpressions;

namespace Darkraise.Win32UI.Automation.Windows;

/// <summary>
/// Simple wildcard expression matcher for window name/class matching.
/// Supports * (any chars) and ? (single char). Case-insensitive by default.
/// Prefix with "**r " for regex mode.
/// </summary>
public static class WildcardMatcher
{
    /// <summary>
    /// Checks if a string matches a pattern with optional wildcards.
    /// </summary>
    public static bool IsMatch(string? input, string? pattern, FindWindowOptions flags = FindWindowOptions.None)
    {
        if (pattern is null)
            return true;
        if (input is null)
            return false;

        if ((flags & FindWindowOptions.Exact) != 0)
        {
            var comparison =
                (flags & FindWindowOptions.CaseSensitive) != 0 ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            return string.Equals(input, pattern, comparison);
        }

        if ((flags & FindWindowOptions.Regex) != 0 || pattern.StartsWith("**r ", StringComparison.Ordinal))
        {
            var regexPattern = pattern.StartsWith("**r ", StringComparison.Ordinal) ? pattern[4..] : pattern;
            var options = (flags & FindWindowOptions.CaseSensitive) != 0 ? RegexOptions.None : RegexOptions.IgnoreCase;
            try
            {
                return Regex.IsMatch(input, regexPattern, options, TimeSpan.FromSeconds(1));
            }
            catch (RegexMatchTimeoutException)
            {
                return false;
            }
        }

        return WildcardMatch(input, pattern, (flags & FindWindowOptions.CaseSensitive) != 0);
    }

    static bool WildcardMatch(string input, string pattern, bool caseSensitive)
    {
        if (!caseSensitive)
        {
            input = input.ToLowerInvariant();
            pattern = pattern.ToLowerInvariant();
        }

        int iInput = 0,
            iPattern = 0;
        int starInput = -1,
            starPattern = -1;

        while (iInput < input.Length)
        {
            if (iPattern < pattern.Length && (pattern[iPattern] == '?' || pattern[iPattern] == input[iInput]))
            {
                iInput++;
                iPattern++;
            }
            else if (iPattern < pattern.Length && pattern[iPattern] == '*')
            {
                starPattern = iPattern++;
                starInput = iInput;
            }
            else if (starPattern >= 0)
            {
                iPattern = starPattern + 1;
                iInput = ++starInput;
            }
            else
            {
                return false;
            }
        }

        while (iPattern < pattern.Length && pattern[iPattern] == '*')
            iPattern++;

        return iPattern == pattern.Length;
    }
}

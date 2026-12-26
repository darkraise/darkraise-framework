using System.Buffers;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Win32UI.Remote;

[Experimental("DRREMOTE001")]
internal static class SerialPortNames
{
    private const int MaxLength = 64;

    private static readonly SearchValues<char> Allowed = SearchValues.Create(
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_-#"
    );

    // A name goes behind \\.\ as it is. Without a backslash it stays the name of a device of this computer, where
    // \\host\pipe\x would have Windows log on to that host.
    public static bool IsValid([NotNullWhen(true)] string? name) =>
        name is { Length: > 0 and <= MaxLength } && !name.AsSpan().ContainsAnyExcept(Allowed);

    /// <summary>
    /// The valid names among <paramref name="values"/>, each up to its first NUL and once, ordered by the text before
    /// the digits at their end, then by the number that these make.
    /// </summary>
    public static IReadOnlyList<string> Order(IEnumerable<object?> values)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<string> names = [];
        foreach (object? value in values)
        {
            if (value is not string text)
            {
                continue;
            }

            // Drivers of Bluetooth ports are reported to leave characters behind the end of the name.
            int end = text.IndexOf('\0');
            string name = end < 0 ? text : text[..end];
            if (IsValid(name) && seen.Add(name))
            {
                names.Add(name);
            }
        }

        names.Sort(Compare);
        return names;
    }

    private static int Compare(string left, string right)
    {
        ReadOnlySpan<char> leftText = left.AsSpan().TrimEnd("0123456789");
        ReadOnlySpan<char> rightText = right.AsSpan().TrimEnd("0123456789");
        int order = leftText.CompareTo(rightText, StringComparison.OrdinalIgnoreCase);
        if (order != 0)
        {
            return order;
        }

        // The digits may be more than a number type holds. Without zeros in front, the longer ones are the larger number.
        ReadOnlySpan<char> leftNumber = left.AsSpan(leftText.Length).TrimStart('0');
        ReadOnlySpan<char> rightNumber = right.AsSpan(rightText.Length).TrimStart('0');
        order = leftNumber.Length.CompareTo(rightNumber.Length);
        if (order == 0)
        {
            order = leftNumber.SequenceCompareTo(rightNumber);
        }

        return order == 0 ? string.CompareOrdinal(left, right) : order;
    }
}

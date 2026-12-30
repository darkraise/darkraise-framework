namespace Darkraise.Documents.Comics;

/// <summary>Orders names as people do: <c>page 2</c> stands before <c>page 10</c>, in every folder of a path.</summary>
internal sealed class NaturalOrder : IComparer<string>
{
    internal static readonly NaturalOrder Instance = new();

    public int Compare(string? x, string? y)
    {
        string[] left = (x ?? "").Split('/'),
            right = (y ?? "").Split('/');
        for (int i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            int order = CompareNames(left[i], right[i]);
            if (order != 0)
                return order;
        }

        return left.Length != right.Length ? left.Length - right.Length : string.CompareOrdinal(x, y);
    }

    private static int CompareNames(ReadOnlySpan<char> left, ReadOnlySpan<char> right)
    {
        while (!left.IsEmpty && !right.IsEmpty)
        {
            ReadOnlySpan<char> first = Digits(left),
                second = Digits(right);
            if (!first.IsEmpty && !second.IsEmpty)
            {
                left = left[first.Length..];
                right = right[second.Length..];
                first = first.TrimStart('0');
                second = second.TrimStart('0');
                int order = first.Length != second.Length ? first.Length - second.Length : first.SequenceCompareTo(second);
                if (order != 0)
                    return order;
                continue;
            }

            int difference = char.ToUpperInvariant(left[0]) - char.ToUpperInvariant(right[0]);
            if (difference != 0)
                return difference;
            left = left[1..];
            right = right[1..];
        }

        return left.Length - right.Length;
    }

    private static ReadOnlySpan<char> Digits(ReadOnlySpan<char> text)
    {
        int count = 0;
        while (count < text.Length && char.IsAsciiDigit(text[count]))
            count++;
        return text[..count];
    }
}

using System.Globalization;

namespace Darkraise.Inference.Constraints;

internal sealed partial class JsonRules
{
    private const int MostDigits = 18;

    /// <summary>The largest whole number that an answer can have, so that each fits into 64 bits.</summary>
    internal const long LargestWhole = 999_999_999_999_999_999;

    private static readonly GrammarElement Digit = Pattern("[0-9]")[0];

    internal int Number => Shared("number", rule =>
        {
            int fraction = AddRule();
            Add(fraction);
            Add(fraction, [.. Pattern("."), Of(Repeat(Digit, 1, MostDigits))]);
            // Two digits keep every number finite.
            int exponent = OneOf("", "[Ee][0-9]", "[Ee][0-9][0-9]", "[Ee][-+][0-9]", "[Ee][-+][0-9][0-9]");
            int digits = WholeNumber(0, LargestWhole);
            Add(rule, Of(digits), Of(fraction), Of(exponent));
            Add(rule, [.. Pattern("-"), Of(digits), Of(fraction), Of(exponent)]);
        });

    /// <summary>A whole number within limits, which are at most <see cref="LargestWhole"/> in size.</summary>
    internal int WholeNumber(long min, long max) => Shared(string.Create(CultureInfo.InvariantCulture, $"{min} to {max}"), rule =>
        {
            if (min < 0)
                Add(rule, [.. Pattern("-"), Of(WholeNumber(Math.Max(-max, 1), -min))]);
            if (max < 0)
                return;
            if (min <= 0)
                Add(rule, Pattern("0"));
            AddPositive(rule, Math.Max(min, 1), max);
        });

    private void AddPositive(int rule, long min, long max)
    {
        int firstFull = 0;
        int lastFull = 0;
        long first = 1;
        for (int digits = 1; digits <= MostDigits; digits++, first *= 10)
        {
            long last = first * 10 - 1;
            if (min <= first && last <= max)
                (firstFull, lastFull) = (firstFull == 0 ? digits : firstFull, digits);
            else if (min <= last && first <= max)
                Add(rule, Of(Between(Write(Math.Max(min, first)), Write(Math.Min(max, last)))));
        }

        if (firstFull > 0)
            Add(rule, [.. Pattern("[1-9]"), Of(Repeat(Digit, firstFull - 1, lastFull - 1))]);

        static string Write(long number) => number.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The rows of digits between two that are equally long.</summary>
    private int Between(string min, string max)
    {
        int rule = AddRule();
        string zeros = new('0', Math.Max(min.Length - 1, 0));
        string nines = new('9', zeros.Length);
        if (min.Trim('0').Length == 0 && max.Trim('9').Length == 0)
        {
            Add(rule, [.. Enumerable.Repeat(Digit, min.Length)]);
        }
        else if (min[0] == max[0])
        {
            Add(rule, [.. Pattern(min[..1]), Of(Between(min[1..], max[1..]))]);
        }
        else
        {
            Add(rule, [.. Pattern(min[..1]), Of(Between(min[1..], nines))]);
            if (max[0] - min[0] > 1)
                Add(rule, [.. Pattern($"[{(char)(min[0] + 1)}-{(char)(max[0] - 1)}]"), Of(Between(zeros, nines))]);
            Add(rule, [.. Pattern(max[..1]), Of(Between(zeros, max[1..]))]);
        }

        return rule;
    }
}

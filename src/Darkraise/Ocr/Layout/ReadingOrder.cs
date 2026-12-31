using System.Text;
using Darkraise.Text.Unicode;

namespace Darkraise.Ocr.Layout;

/// <summary>
/// Puts what stands on a line from left to right into the order in which it is read, where Hebrew or Arabic is among it. It
/// is the way back of the bidirectional algorithm, which a line alone does not always tell for certain.
/// </summary>
internal static class ReadingOrder
{
    private enum Kind : byte
    {
        Neutral,
        Left,
        Right,
        Digit,
        Separator,
        DigitSign,
    }

    /// <summary>Finds the order of the characters of a line; null when they are read from left to right.</summary>
    /// <param name="characters">The characters from left to right, and spaces between words.</param>
    /// <param name="isMirrored">Tells of each character whether it is one that looks the other way round, such as a bracket.</param>
    internal static int[]? Find(ReadOnlySpan<string> characters, out bool[] isMirrored)
    {
        isMirrored = [];
        var kinds = new Kind[characters.Length];
        int left = 0,
            right = 0;
        for (int i = 0; i < kinds.Length; i++)
        {
            kinds[i] = KindOf(characters[i]);
            left += kinds[i] == Kind.Left ? 1 : 0;
            right += kinds[i] == Kind.Right ? 1 : 0;
        }

        if (right == 0)
            return null;
        // Which characters are read from left to right.
        bool[] isLeft = FindLeft(kinds, right > left);
        int[] order = [.. Enumerable.Range(0, characters.Length)];
        if (right > left)
        {
            order.AsSpan().Reverse();
            ReverseRuns(order, isLeft, true);
        }
        else
        {
            ReverseRuns(order, isLeft, false);
            for (int i = 0; i < kinds.Length; i++)
            {
                // Numbers within were turned round as well.
                int start = i;
                while (i < kinds.Length && !isLeft[order[i]] && IsNumber(kinds, order, i))
                    i++;
                order.AsSpan(start, i - start).Reverse();
            }
        }

        isMirrored = [.. isLeft.Select(one => !one)];
        return order;
    }

    /// <summary>Whether a character is written from right to left.</summary>
    internal static bool IsFromRight(string text) => KindOf(text) == Kind.Right;

    /// <summary>What a character looks like the other way round.</summary>
    internal static string Mirror(string text) =>
        text.Length == 1 && UnicodeProperties.TryGetMirror(text[0], out int mirror) ? ((char)mirror).ToString() : text;

    private static void ReverseRuns(int[] order, bool[] isLeft, bool ofLeft)
    {
        for (int i = 0; i < order.Length; i++)
        {
            int start = i;
            while (i < order.Length && isLeft[order[i]] == ofLeft)
                i++;
            order.AsSpan(start, i - start).Reverse();
        }
    }

    // A digit, or a sign between two.
    private static bool IsNumber(Kind[] kinds, int[] order, int at) =>
        kinds[order[at]] == Kind.Digit
        || kinds[order[at]] == Kind.Separator
            && at > 0
            && at + 1 < order.Length
            && kinds[order[at - 1]] == Kind.Digit
            && kinds[order[at + 1]] == Kind.Digit;

    private static bool[] FindLeft(Kind[] kinds, bool isRightLine)
    {
        var isLeft = new bool[kinds.Length];
        if (!isRightLine)
        {
            isLeft.AsSpan().Fill(true);
            for (int i = 0; i < kinds.Length; i++)
            {
                if (kinds[i] != Kind.Right)
                    continue;
                int end = i;
                for (int next = i + 1; next < kinds.Length && kinds[next] != Kind.Left; next++)
                {
                    if (kinds[next] == Kind.Right)
                        end = next;
                }

                isLeft.AsSpan(i, end + 1 - i).Clear();
                i = end;
            }

            return isLeft;
        }

        for (int i = 0; i < kinds.Length; i++)
        {
            if (kinds[i] is not (Kind.Left or Kind.Digit or Kind.DigitSign))
                continue;
            // On through what is between letters, and through one sign between digits.
            int end = i;
            bool hasLetter = kinds[i] == Kind.Left,
                hasDigit = kinds[i] == Kind.Digit;
            for (int next = i + 1; next < kinds.Length && kinds[next] != Kind.Right; next++)
            {
                bool isLetter = kinds[next] == Kind.Left;
                bool isNear = next == end + 1 || next == end + 2 && kinds[next - 1] == Kind.Separator && kinds[end] == Kind.Digit;
                if (
                    !isLetter
                    && !(kinds[next] == Kind.Digit && (hasLetter || isNear))
                    && !(kinds[next] == Kind.DigitSign && isNear)
                )
                    continue;
                (end, hasLetter, hasDigit) = (next, hasLetter || isLetter, hasDigit || kinds[next] == Kind.Digit);
            }

            if (!hasLetter && !hasDigit)
                continue;
            isLeft.AsSpan(i, end + 1 - i).Fill(true);
            i = end;
        }

        return isLeft;
    }

    private static Kind KindOf(string text)
    {
        Kind kind = Kind.Neutral;
        foreach (Rune rune in text.EnumerateRunes())
        {
            switch (UnicodeProperties.GetBidiClass(rune.Value))
            {
                case BidiClass.L:
                    return Kind.Left;
                case BidiClass.R or BidiClass.AL:
                    return Kind.Right;
                case BidiClass.EN or BidiClass.AN:
                    kind = Kind.Digit;
                    break;
                case BidiClass.CS or BidiClass.ES when kind == Kind.Neutral:
                    kind = Kind.Separator;
                    break;
                case BidiClass.ET when kind == Kind.Neutral:
                    kind = Kind.DigitSign;
                    break;
            }
        }

        return kind;
    }
}

using System.Text;
using Darkraise.Text.Unicode;

namespace Darkraise.Scripting.Runtime;

/// <summary>
/// The string operations a process in invariant globalization mode does not give as V8 does: full case mapping, the
/// canonical normalization forms and en-US collation. The tables come from Node (tools/webview/text_tables.mjs) and
/// from core's Unicode data.
/// </summary>
internal static class TextFunctions
{
    // Case mapping.

    public static string ToUpper(string text)
    {
        if (IsAscii(text))
            return text.ToUpperInvariant();
        Heap.Allocate(Heap.StringBytes(text.Length));
        var result = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            int codePoint = CodePointAt(text, i);
            int index = SpecialCasing.UpperCodePoints.BinarySearch(codePoint);
            if (index >= 0)
                result.Append(SpecialCasing.UpperTexts[index]);
            // .NET's invariant mapping leaves out the two that reach ASCII.
            else if (codePoint is 0x131 or 0x17F)
                result.Append(codePoint == 0x131 ? 'I' : 'S');
            else if (Rune.IsValid(codePoint))
                result.Append(Rune.ToUpperInvariant(new Rune(codePoint)).ToString());
            else
                result.Append((char)codePoint);
            if (codePoint > 0xFFFF)
                i++;
        }
        return result.ToString();
    }

    public static string ToLower(string text)
    {
        if (IsAscii(text))
            return text.ToLowerInvariant();
        Heap.Allocate(Heap.StringBytes(text.Length));
        var result = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            int codePoint = CodePointAt(text, i);
            if (codePoint == 0x130)
                result.Append("i\u0307");
            else if (codePoint == 0x212A)
                result.Append('k');
            else if (codePoint == 0x3A3)
                result.Append(IsFinalSigma(text, i) ? 'ς' : 'σ');
            else if (Rune.IsValid(codePoint))
                result.Append(Rune.ToLowerInvariant(new Rune(codePoint)).ToString());
            else
                result.Append((char)codePoint);
            if (codePoint > 0xFFFF)
                i++;
        }
        return result.ToString();
    }

    // Final_Sigma: a cased letter before it and none after it, case-ignorable characters skipped.
    private static bool IsFinalSigma(string text, int index)
    {
        int before = index - 1;
        while (before >= 0 && IsCaseIgnorable(text[before]))
            before--;
        if (before < 0 || !IsCased(text[before]))
            return false;
        int after = index + 1;
        while (after < text.Length && IsCaseIgnorable(text[after]))
            after++;
        return after >= text.Length || !IsCased(text[after]);
    }

    private static bool IsCased(char c) =>
        char.IsUpper(c) || char.IsLower(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.TitlecaseLetter;

    private static bool IsCaseIgnorable(char c) =>
        c is '\'' or '.' or ':' or '\u00B7' or '\u2018' or '\u2019' or '\u2024' or '\u2027' or '\u00AD'
        || char.GetUnicodeCategory(c)
            is System.Globalization.UnicodeCategory.NonSpacingMark
                or System.Globalization.UnicodeCategory.EnclosingMark
                or System.Globalization.UnicodeCategory.Format
                or System.Globalization.UnicodeCategory.ModifierLetter
                or System.Globalization.UnicodeCategory.ModifierSymbol;

    private static bool IsAscii(string text) => !text.AsSpan().ContainsAnyExceptInRange('\0', '\u007F');

    private static int CodePointAt(string text, int i) =>
        char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])
            ? char.ConvertToUtf32(text[i], text[i + 1])
            : text[i];

    // Normalization: NFD, and NFC composed from it. The compatibility forms have no data here and are the canonical
    // ones.

    public static string Normalize(string text, bool compose)
    {
        // Nothing below these decomposes, and nothing composes with them.
        char limit = compose ? '\u0300' : '\u00C0';
        if (!text.AsSpan().ContainsAnyExceptInRange('\0', (char)(limit - 1)))
            return text;
        Heap.Allocate(Heap.HeaderBytes + 2L * sizeof(int) * text.Length);
        var codePoints = new List<int>(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            int codePoint = CodePointAt(text, i);
            if (codePoint > 0xFFFF)
                i++;
            Decompose(codePoint, codePoints);
        }
        // Canonical ordering: each run of marks sorted by combining class, stably.
        for (int start = 0; start < codePoints.Count; )
        {
            if (UnicodeProperties.GetCombiningClass(codePoints[start]) == 0)
            {
                start++;
                continue;
            }
            int end = start + 1;
            while (end < codePoints.Count && UnicodeProperties.GetCombiningClass(codePoints[end]) != 0)
                end++;
            if (end - start > 1)
            {
                int[] run = [.. codePoints.GetRange(start, end - start).OrderBy(UnicodeProperties.GetCombiningClass)];
                for (int i = 0; i < run.Length; i++)
                    codePoints[start + i] = run[i];
            }
            start = end;
        }
        if (compose)
            Compose(codePoints);
        var result = new StringBuilder(codePoints.Count);
        foreach (int codePoint in codePoints)
        {
            if (Rune.IsValid(codePoint))
                result.Append(new Rune(codePoint).ToString());
            else
                result.Append((char)codePoint);
        }
        return result.ToString();
    }

    private static void Decompose(int codePoint, List<int> output)
    {
        if (!UnicodeProperties.TryDecompose(codePoint, out int first, out int second))
        {
            output.Add(codePoint);
            return;
        }
        Decompose(first, output);
        if (second != 0)
            Decompose(second, output);
    }

    private static void Compose(List<int> codePoints)
    {
        int starter = -1;
        int lastClass = -1;
        int write = 0;
        for (int read = 0; read < codePoints.Count; read++)
        {
            int codePoint = codePoints[read];
            int cc = UnicodeProperties.GetCombiningClass(codePoint);
            bool blocked = lastClass != -1 && (lastClass == 0 || lastClass >= cc);
            if (starter >= 0 && !blocked && UnicodeProperties.TryCompose(codePoints[starter], codePoint, out int composed))
            {
                codePoints[starter] = composed;
                continue;
            }
            if (cc == 0)
            {
                starter = write;
                lastClass = -1;
            }
            else
                lastClass = cc;
            codePoints[write++] = codePoint;
        }
        codePoints.RemoveRange(write, codePoints.Count - write);
    }

    // Collation: en-US as ICU orders it, at three levels. Characters outside the table sort by code point, punctuation
    // and symbols before the digits and everything else after the table's letters.

    public enum Sensitivity
    {
        Base,
        Accent,
        Case,
        Variant,
    }

    public readonly record struct CollationOptions(
        Sensitivity Sensitivity,
        bool Numeric,
        bool IgnorePunctuation,
        bool UpperFirst
    );

    private struct Element
    {
        public long Primary;
        public int Secondary;
        public int Tertiary;
        public string? Digits;
    }

    private const int MarkWeight = 100;
    private const int ExpansionWeight = 50;

    // An element and the decomposed text it came from, per character compared.
    private const int ElementBytes = 32 + 2 * sizeof(char);

    public static int Compare(string a, string b, CollationOptions options)
    {
        if (string.Equals(a, b, StringComparison.Ordinal))
            return 0;
        Heap.Allocate(ElementBytes * ((long)a.Length + b.Length));
        List<Element> left = Elements(a, options);
        List<Element> right = Elements(b, options);
        int order = ComparePrimary(left, right);
        if (order == 0 && options.Sensitivity is Sensitivity.Accent or Sensitivity.Variant)
            order = CompareLevel(left, right, static e => e.Secondary, primaryOnly: false);
        if (order == 0 && options.Sensitivity is Sensitivity.Case or Sensitivity.Variant)
            order = CompareLevel(left, right, static e => e.Tertiary, primaryOnly: true);
        return Math.Sign(order);
    }

    private static int ComparePrimary(List<Element> left, List<Element> right)
    {
        int i = 0;
        int j = 0;
        while (true)
        {
            while (i < left.Count && left[i].Primary == 0)
                i++;
            while (j < right.Count && right[j].Primary == 0)
                j++;
            if (i == left.Count || j == right.Count)
                return (i == left.Count ? 0 : 1) - (j == right.Count ? 0 : 1);
            Element x = left[i++];
            Element y = right[j++];
            if (x.Digits is { } xd && y.Digits is { } yd)
            {
                int order = xd.Length != yd.Length ? xd.Length - yd.Length : string.CompareOrdinal(xd, yd);
                if (order != 0)
                    return order;
            }
            else if (x.Primary != y.Primary)
                return x.Primary < y.Primary ? -1 : 1;
        }
    }

    private static int CompareLevel(List<Element> left, List<Element> right, Func<Element, int> weight, bool primaryOnly)
    {
        IEnumerable<int> Weights(List<Element> elements) =>
            elements.Where(e => primaryOnly ? e.Primary != 0 : e.Primary != 0 || e.Secondary != 0).Select(weight);
        using IEnumerator<int> x = Weights(left).GetEnumerator();
        using IEnumerator<int> y = Weights(right).GetEnumerator();
        while (true)
        {
            bool hasX = x.MoveNext();
            bool hasY = y.MoveNext();
            if (!hasX || !hasY)
                return (hasX ? 1 : 0) - (hasY ? 1 : 0);
            if (x.Current != y.Current)
                return x.Current - y.Current;
        }
    }

    private static List<Element> Elements(string text, CollationOptions options)
    {
        string decomposed = Normalize(text, compose: false);
        var elements = new List<Element>(decomposed.Length);
        for (int i = 0; i < decomposed.Length; i++)
        {
            int codePoint = CodePointAt(decomposed, i);
            if (codePoint > 0xFFFF)
            {
                i++;
                AddElement(codePoint, elements, options, expansionCase: -1);
                continue;
            }
            if (options.Numeric && char.IsAsciiDigit(decomposed[i]))
            {
                int start = i;
                while (i + 1 < decomposed.Length && char.IsAsciiDigit(decomposed[i + 1]))
                    i++;
                string digits = decomposed[start..(i + 1)].TrimStart('0');
                elements.Add(
                    new Element { Primary = (long)CollationTable.FirstDigit << 22, Digits = digits.Length == 0 ? "0" : digits }
                );
                continue;
            }
            AddElement(codePoint, elements, options, expansionCase: -1);
        }
        return elements;
    }

    private static void AddElement(int codePoint, List<Element> elements, CollationOptions options, int expansionCase)
    {
        GeneralCategory category = UnicodeProperties.GetGeneralCategory(codePoint);
        if (options.IgnorePunctuation && category is >= GeneralCategory.Pc and <= GeneralCategory.Ps or >= GeneralCategory.Zl)
            return;
        int index = CollationTable.CodePoints.BinarySearch(codePoint);
        if (index >= 0)
        {
            int primary = CollationTable.Primaries[index];
            int secondary = CollationTable.Secondaries[index];
            if (primary == 0)
            {
                if (secondary != 0)
                    elements.Add(new Element { Secondary = MarkWeight + secondary });
                return;
            }
            // An expansion differs from the letters it sorts as at the accent level.
            if (expansionCase >= 0)
                secondary += ExpansionWeight;
            int tertiary = expansionCase >= 0 ? expansionCase : CollationTable.Tertiaries[index];
            if (options.UpperFirst && expansionCase < 0)
                tertiary = category is GeneralCategory.Lu or GeneralCategory.Lt ? 0 : tertiary + 1;
            elements.Add(
                new Element
                {
                    Primary = (long)primary << 22,
                    Secondary = secondary,
                    Tertiary = tertiary,
                }
            );
            return;
        }
        int expansion = CollationTable.ExpansionCodePoints.BinarySearch(codePoint);
        if (expansion >= 0)
        {
            int letterCase = category is GeneralCategory.Lu or GeneralCategory.Lt ? 1 : 0;
            foreach (char c in CollationTable.ExpansionTexts[expansion])
                AddElement(c, elements, options, letterCase);
            return;
        }
        switch (category)
        {
            case GeneralCategory.Mn or GeneralCategory.Mc or GeneralCategory.Me:
                elements.Add(new Element { Secondary = MarkWeight + 255 });
                return;
            case GeneralCategory.Cc or GeneralCategory.Cf or GeneralCategory.Cn:
                return;
            case GeneralCategory.Sc:
                elements.Add(new Element { Primary = ((long)(CollationTable.FirstDigit - 1) << 22) + (1 << 21) + codePoint });
                return;
            case >= GeneralCategory.Pc and <= GeneralCategory.Zs:
                elements.Add(new Element { Primary = ((long)(CollationTable.FirstCurrency - 1) << 22) + (1 << 21) + codePoint });
                return;
            default:
                elements.Add(
                    new Element
                    {
                        Primary = ((long)(CollationTable.LastPrimary + 1) << 22) + codePoint,
                        Tertiary = category is GeneralCategory.Lu or GeneralCategory.Lt ? 1 : 0,
                    }
                );
                return;
        }
    }

    // Ordinal search that keeps the caps: a short text is found by .NET in windows, each followed by steps for the
    // comparisons it may have made; a long one by Knuth-Morris-Pratt, whose work is linear in the text.
    public sealed class Search
    {
        private const int ShortLength = 32;
        private const int Window = 1 << 16;

        private readonly string _text;
        private int[]? _forward;
        private int[]? _backward;

        public Search(string text) => _text = text;

        public int IndexOf(string within, int start)
        {
            int m = _text.Length;
            if (m == 0)
                return start <= within.Length ? start : -1;
            if (m <= ShortLength)
            {
                for (int from = start; from <= within.Length - m; from += Window)
                {
                    int end = Math.Min(within.Length, from + Window + m - 1);
                    int found = within.AsSpan(from, end - from).IndexOf(_text, StringComparison.Ordinal);
                    // The comparisons made: up to the match, or over the whole window.
                    Heap.Step((int)((long)(found >= 0 ? found + m : end - from) * m >> 8));
                    if (found >= 0)
                        return from + found;
                }
                return -1;
            }
            int[] table = _forward ??= Failures(m, i => _text[i]);
            int matched = 0;
            for (int i = start; i < within.Length; i++)
            {
                if ((i & 4095) == 0)
                    Heap.Step(16);
                while (matched > 0 && within[i] != _text[matched])
                    matched = table[matched - 1];
                if (within[i] == _text[matched] && ++matched == m)
                    return i - m + 1;
            }
            return -1;
        }

        // The last match that starts at or before `last`.
        public int LastIndexOf(string within, int last)
        {
            int m = _text.Length;
            last = Math.Min(last, within.Length - m);
            if (last < 0)
                return -1;
            if (m <= ShortLength)
            {
                for (int to = last; to >= 0; to -= Window)
                {
                    int from = Math.Max(0, to - Window + 1);
                    int found = within.AsSpan(from, to - from + m).LastIndexOf(_text, StringComparison.Ordinal);
                    Heap.Step((int)((long)(to - from + m) * m >> 8));
                    if (found >= 0)
                        return from + found;
                }
                return -1;
            }
            int[] table = _backward ??= Failures(m, i => _text[m - 1 - i]);
            int matched = 0;
            for (int i = last + m - 1; i >= 0; i--)
            {
                if ((i & 4095) == 0)
                    Heap.Step(16);
                while (matched > 0 && within[i] != _text[m - 1 - matched])
                    matched = table[matched - 1];
                if (within[i] == _text[m - 1 - matched] && ++matched == m)
                    return i;
            }
            return -1;
        }

        private static int[] Failures(int m, Func<int, char> at)
        {
            Heap.Allocate(Heap.HeaderBytes + (long)sizeof(int) * m);
            var table = new int[m];
            int k = 0;
            for (int i = 1; i < m; i++)
            {
                if ((i & 4095) == 0)
                    Heap.Step(16);
                while (k > 0 && at(i) != at(k))
                    k = table[k - 1];
                if (at(i) == at(k))
                    k++;
                table[i] = k;
            }
            return table;
        }
    }
}

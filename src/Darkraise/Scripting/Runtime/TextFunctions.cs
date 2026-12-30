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
    // What a string operation writes: held to the longest string and counted as it grows.
    private readonly struct Output(int length)
    {
        private readonly StringBuilder _text = Counted(length);

        private static StringBuilder Counted(int length)
        {
            Heap.Allocate(Heap.StringBytes(length));
            return new StringBuilder(length);
        }

        public void Append(char c)
        {
            if (_text.Length >= Realm.MaxStringLength)
                throw JsException.Range("Invalid string length");
            int capacity = _text.Capacity;
            _text.Append(c);
            if (_text.Capacity != capacity)
                Heap.Allocate(sizeof(char) * (long)(_text.Capacity - capacity));
        }

        public void Append(int codePoint)
        {
            if (codePoint <= 0xFFFF)
            {
                Append((char)codePoint);
                return;
            }
            var rune = new Rune(codePoint);
            Span<char> pair = stackalloc char[2];
            rune.EncodeToUtf16(pair);
            Append(pair[0]);
            Append(pair[1]);
        }

        public override string ToString() => _text.ToString();
    }

    // Case mapping.

    public static string ToUpper(string text)
    {
        if (IsAscii(text))
            return text.ToUpperInvariant();
        var result = new Output(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            Heap.Pace(i);
            int codePoint = CodePointAt(text, i);
            if (codePoint > 0xFFFF)
                i++;
            int index = codePoint < 0xDF ? -1 : SpecialCasing.UpperCodePoints.BinarySearch(codePoint);
            if (index >= 0)
            {
                foreach (char c in SpecialCasing.UpperTexts[index])
                    result.Append(c);
            }
            // .NET's invariant mapping leaves out the two that reach ASCII.
            else if (codePoint is 0x131 or 0x17F)
                result.Append(codePoint == 0x131 ? 'I' : 'S');
            else
                result.Append(Rune.IsValid(codePoint) ? Rune.ToUpperInvariant(new Rune(codePoint)).Value : codePoint);
        }
        return result.ToString();
    }

    public static string ToLower(string text)
    {
        if (IsAscii(text))
            return text.ToLowerInvariant();
        var result = new Output(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            Heap.Pace(i);
            int codePoint = CodePointAt(text, i);
            if (codePoint == 0x130)
            {
                result.Append('i');
                result.Append('\u0307');
            }
            else if (codePoint == 0x212A)
                result.Append('k');
            else if (codePoint == 0x3A3)
                result.Append(IsFinalSigma(text, i) ? 'ς' : 'σ');
            else
                result.Append(Rune.IsValid(codePoint) ? Rune.ToLowerInvariant(new Rune(codePoint)).Value : codePoint);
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
            Heap.Pace(before--);
        if (before > 0 && char.IsSurrogatePair(text[before - 1], text[before]))
            before--;
        if (before < 0 || !IsCased(CodePointAt(text, before)))
            return false;
        int after = index + 1;
        while (after < text.Length && IsCaseIgnorable(text[after]))
            Heap.Pace(after++);
        return after >= text.Length || !IsCased(CodePointAt(text, after));
    }

    private static bool IsCased(int codePoint) =>
        codePoint is 'ª' or 'º'
        || System.Globalization.CharUnicodeInfo.GetUnicodeCategory(codePoint)
            is System.Globalization.UnicodeCategory.UppercaseLetter
                or System.Globalization.UnicodeCategory.LowercaseLetter
                or System.Globalization.UnicodeCategory.TitlecaseLetter;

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

    // Below the first nothing decomposes, below the second nothing is a mark or composes with what is before it.
    private const int FirstDecomposed = 0xC0;
    private const int FirstMark = 0x300;

    public static string Normalize(string text, bool compose)
    {
        char limit = (char)(compose ? FirstMark : FirstDecomposed);
        if (!text.AsSpan().ContainsAnyExceptInRange('\0', (char)(limit - 1)))
            return text;
        Heap.Allocate(Heap.HeaderBytes + (long)sizeof(int) * text.Length);
        var codePoints = new List<int>(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            Heap.Pace(i);
            int codePoint = CodePointAt(text, i);
            if (codePoint > 0xFFFF)
                i++;
            Decompose(codePoint, codePoints);
        }
        for (int start = 0; start < codePoints.Count; )
        {
            Heap.Pace(start);
            start = CombiningClass(codePoints[start]) == 0 ? start + 1 : OrderMarks(codePoints, start);
        }
        if (compose)
            Compose(codePoints);
        var result = new Output(codePoints.Count);
        for (int i = 0; i < codePoints.Count; i++)
        {
            Heap.Pace(i);
            result.Append(codePoints[i]);
        }
        return result.ToString();
    }

    private static int CombiningClass(int codePoint) =>
        codePoint < FirstMark ? 0 : UnicodeProperties.GetCombiningClass(codePoint);

    private static void Decompose(int codePoint, List<int> output)
    {
        if (codePoint < FirstDecomposed || !UnicodeProperties.TryDecompose(codePoint, out int first, out int second))
        {
            if (output.Count == output.Capacity)
                Heap.Allocate(2L * sizeof(int) * output.Capacity);
            output.Add(codePoint);
            return;
        }
        Decompose(first, output);
        if (second != 0)
            Decompose(second, output);
    }

    // Canonical ordering of the run of marks at a place: by combining class, stably. Returns the run's end.
    private static int OrderMarks(List<int> codePoints, int start)
    {
        // The classes are below 256, so counting sorts a run of any length in one pass.
        const int Classes = 256;
        const int LongRun = 32;
        int end = start + 1;
        bool ordered = true;
        for (; end < codePoints.Count && CombiningClass(codePoints[end]) is > 0 and int cc; end++)
        {
            Heap.Pace(end);
            ordered &= CombiningClass(codePoints[end - 1]) <= cc;
        }
        if (ordered)
            return end;
        if (end - start <= LongRun)
        {
            for (int i = start + 1; i < end; i++)
            {
                int mark = codePoints[i];
                int j = i - 1;
                for (; j >= start && CombiningClass(codePoints[j]) > CombiningClass(mark); j--)
                    codePoints[j + 1] = codePoints[j];
                codePoints[j + 1] = mark;
            }
            return end;
        }
        Heap.Allocate(2 * Heap.HeaderBytes + sizeof(int) * (long)(Classes + end - start));
        int[] run = [.. codePoints.GetRange(start, end - start)];
        var places = new int[Classes];
        for (int i = 0; i < run.Length; i++)
        {
            Heap.Pace(i);
            places[CombiningClass(run[i])]++;
        }
        int place = start;
        for (int i = 0; i < places.Length; i++)
            (places[i], place) = (place, place + places[i]);
        for (int i = 0; i < run.Length; i++)
        {
            Heap.Pace(i);
            codePoints[places[CombiningClass(run[i])]++] = run[i];
        }
        return end;
    }

    private static void Compose(List<int> codePoints)
    {
        int starter = -1;
        int lastClass = -1;
        int write = 0;
        for (int read = 0; read < codePoints.Count; read++)
        {
            Heap.Pace(read);
            int codePoint = codePoints[read];
            int cc = CombiningClass(codePoint);
            bool blocked = codePoint < FirstMark || (lastClass != -1 && (lastClass == 0 || lastClass >= cc));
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

        // A run of digits compared as a number: where its first digit but zero is, and how many follow from there.
        public int DigitsStart;
        public int DigitsLength;
        public bool IsNumber;
    }

    private const int ElementBytes = 40;
    private const int MarkWeight = 100;
    private const int ExpansionWeight = 50;

    private enum Level
    {
        Primary,
        Secondary,
        Tertiary,
    }

    // The elements of the characters no mark or expansion makes longer, made once with the default options.
    private static readonly Element[] s_simple = SimpleElements();

    private static Element[] SimpleElements()
    {
        var simple = new Element[FirstDecomposed];
        var elements = new List<Element>();
        for (int c = 0; c < simple.Length; c++)
        {
            elements.Clear();
            AddElement(c, elements, default, expansionCase: -1);
            simple[c] = elements switch
            {
                [Element one] => one,
                [] => default,
                // Longer: read as the characters past them are.
                _ => new Element { Primary = -1 },
            };
        }
        return simple;
    }

    public static int Compare(string a, string b, CollationOptions options)
    {
        if (string.Equals(a, b, StringComparison.Ordinal))
            return 0;
        int start = SharedStart(a, b, options.Numeric);
        int order = CompareLevel(a, b, start, options, Level.Primary);
        if (order == 0 && options.Sensitivity is Sensitivity.Accent or Sensitivity.Variant)
            order = CompareLevel(a, b, start, options, Level.Secondary);
        if (order == 0 && options.Sensitivity is Sensitivity.Case or Sensitivity.Variant)
            order = CompareLevel(a, b, start, options, Level.Tertiary);
        return Math.Sign(order);
    }

    // How much of the start both texts have in common, up to a place where no mark and no digit reaches across.
    private static int SharedStart(string a, string b, bool numeric)
    {
        static bool Joins(string text, int at) => at < text.Length && text[at] >= FirstMark;

        int shared = a.AsSpan().CommonPrefixLength(b);
        while (shared > 0 && (Joins(a, shared) || Joins(b, shared) || (numeric && char.IsAsciiDigit(a[shared - 1]))))
            Heap.Pace(shared--);
        return shared;
    }

    // The first difference of the texts' weights at one level: the primary ones and the tertiary ones of the letters,
    // the secondary ones of the letters and the marks.
    private static int CompareLevel(string a, string b, int start, CollationOptions options, Level level)
    {
        var left = new ElementReader(a, start, options);
        var right = new ElementReader(b, start, options);
        while (true)
        {
            bool hasLeft = left.MoveNext(level == Level.Secondary);
            bool hasRight = right.MoveNext(level == Level.Secondary);
            if (!hasLeft || !hasRight)
                return (hasLeft ? 1 : 0) - (hasRight ? 1 : 0);
            Element x = left.Current;
            Element y = right.Current;
            int order = level switch
            {
                Level.Secondary => x.Secondary - y.Secondary,
                Level.Tertiary => x.Tertiary - y.Tertiary,
                _ when x.IsNumber && y.IsNumber => CompareNumbers(a, x, b, y),
                _ => x.Primary.CompareTo(y.Primary),
            };
            if (order != 0)
                return order;
        }
    }

    private static int CompareNumbers(string a, Element x, string b, Element y)
    {
        Heap.StepText(x.DigitsLength);
        return x.DigitsLength != y.DigitsLength
            ? x.DigitsLength - y.DigitsLength
            : a.AsSpan(x.DigitsStart, x.DigitsLength).SequenceCompareTo(b.AsSpan(y.DigitsStart, y.DigitsLength));
    }

    // The collation elements of a text, read as they are asked for: at most one character and its marks ahead.
    private struct ElementReader(string text, int start, CollationOptions options)
    {
        private readonly bool _simple = !options.IgnorePunctuation && !options.UpperFirst;
        private int _position = start;

        // The elements of the last character and its marks, and how many of them were given.
        private List<Element>? _read;
        private List<int>? _codePoints;
        private int _given;

        public Element Current { get; private set; }

        // The next letter, or the next letter or mark.
        public bool MoveNext(bool marks)
        {
            while (true)
            {
                while (_read is not null && _given < _read.Count)
                {
                    Current = _read[_given++];
                    if (Current.Primary != 0 || (marks && Current.Secondary != 0))
                        return true;
                }
                if (_position >= text.Length)
                    return false;
                Heap.Pace(_position);
                char c = text[_position];
                if (options.Numeric && char.IsAsciiDigit(c))
                {
                    Current = Number();
                    return true;
                }
                if (_simple && c < FirstDecomposed && s_simple[c].Primary >= 0)
                {
                    _position++;
                    Current = s_simple[c];
                    if (Current.Primary != 0 || (marks && Current.Secondary != 0))
                        return true;
                    continue;
                }
                ReadCharacter();
            }
        }

        private Element Number()
        {
            int start = _position;
            for (; _position < text.Length && char.IsAsciiDigit(text[_position]); _position++)
                Heap.Pace(_position);
            // Zeros in front do not count, but a zero alone does.
            while (start < _position - 1 && text[start] == '0')
                start++;
            return new Element
            {
                Primary = (long)CollationTable.FirstDigit << 22,
                DigitsStart = start,
                DigitsLength = _position - start,
                IsNumber = true,
            };
        }

        // A character and the marks on it, decomposed and in canonical order.
        private void ReadCharacter()
        {
            _read ??= [];
            _codePoints ??= [];
            _read.Clear();
            _codePoints.Clear();
            _given = 0;
            do
            {
                int before = _codePoints.Count;
                int codePoint = CodePointAt(text, _position);
                Decompose(codePoint, _codePoints);
                if (before > 0 && CombiningClass(_codePoints[before]) == 0)
                {
                    _codePoints.RemoveRange(before, _codePoints.Count - before);
                    break;
                }
                _position += codePoint > 0xFFFF ? 2 : 1;
                Heap.Pace(_position);
            } while (_position < text.Length && text[_position] >= FirstMark);
            for (int i = 0; i < _codePoints.Count; )
                i = CombiningClass(_codePoints[i]) == 0 ? i + 1 : OrderMarks(_codePoints, i);
            // A mark on a character that is ignored is ignored with it.
            if (options.IgnorePunctuation && IsPunctuation(UnicodeProperties.GetGeneralCategory(_codePoints[0])))
                return;
            foreach (int codePoint in _codePoints)
            {
                if (_read.Count == _read.Capacity)
                    Heap.Allocate(2L * ElementBytes * _read.Capacity);
                AddElement(codePoint, _read, options, expansionCase: -1);
            }
        }
    }

    private static bool IsPunctuation(GeneralCategory category) =>
        category is (>= GeneralCategory.Pc and <= GeneralCategory.Ps) or >= GeneralCategory.Zl;

    private static void AddElement(int codePoint, List<Element> elements, CollationOptions options, int expansionCase)
    {
        GeneralCategory category = UnicodeProperties.GetGeneralCategory(codePoint);
        if (options.IgnorePunctuation && IsPunctuation(category))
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

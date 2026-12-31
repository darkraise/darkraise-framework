namespace Darkraise.Scripting.Runtime;

// The classes of the `v` flag: nested classes, `--`, `&&` and \q{…}, computed into ranges and strings as they are read.
internal sealed partial class RegExpTranslator
{
    // What an operand of a class matches. Under `i` every character stands with all it matches, so the standard's
    // operations on folded sets are the same operations here.
    private sealed class SetOperand
    {
        public List<(int Low, int High)> Ranges = [];

        // The strings of other lengths than one, by their folded text.
        public Dictionary<string, int[]> Strings = new(StringComparer.Ordinal);

        // The one character the operand is, which can start or end a range; -1 for anything else.
        public int Character = -1;
        public bool Listed;

        // By its form, whether or not any string is left: a class with strings cannot be negated.
        public bool MayHaveStrings;
    }

    private Node ParseSet()
    {
        bool fold = Folds();
        SetOperand operand = ParseSetContents();
        var set = new CharacterClass(negated: false) { Fold = fold, Listed = operand.Listed };
        set.Ranges.AddRange(operand.Ranges);
        if (operand.Strings.Count == 0)
            return set;
        // The longest first, and the characters where their length puts them.
        var branches = new List<Node>();
        foreach (int[] text in operand.Strings.Values.OrderByDescending(text => text.Length))
        {
            if (text.Length == 0 && set.Ranges.Count > 0)
                branches.Add(set);
            branches.Add(new Sequence([.. text.Select(codePoint => new Character(codePoint) { Fold = fold })]));
        }
        if (set.Ranges.Count > 0 && !branches.Contains(set))
            branches.Add(set);
        return new Group(0, branches.Count == 1 ? branches[0] : new Alternation(branches), "?:");
    }

    // From the opening bracket past the closing one.
    private SetOperand ParseSetContents()
    {
        if (++_depth > MaxDepth)
            throw TooLarge();
        CheckStack();
        _position++;
        bool negated = Peek() == '^' && !AtEnd;
        if (negated)
            _position++;
        var result = new SetOperand();
        if (Peek() != ']' || AtEnd)
        {
            SetOperand first = ParseSetOperand();
            if (IsNext("&&") || IsNext("--"))
                result = ParseSetOperation(first);
            else
                ParseSetUnion(first, result);
        }
        if (AtEnd)
            throw new InvalidPatternException("Unterminated character class");
        if (Peek() != ']')
            throw new InvalidPatternException("Invalid set operation in character class");
        _position++;
        _depth--;
        if (negated)
        {
            if (result.MayHaveStrings)
                throw new InvalidPatternException("Negated character class may contain strings");
            result.Ranges = [.. Rest(result.Ranges)];
        }
        return result;
    }

    private bool IsNext(string text) => string.CompareOrdinal(_pattern, _position, text, 0, text.Length) == 0;

    private void ParseSetUnion(SetOperand operand, SetOperand result)
    {
        // Merged each time it has doubled, so what stands in the pattern twice is held once.
        int merged = 256;
        while (true)
        {
            if (Peek() == '-' && !AtEnd && !IsNext("--"))
            {
                _position++;
                if (AtEnd)
                    throw new InvalidPatternException("Unterminated character class");
                SetOperand last = ParseSetOperand();
                if (operand.Character < 0 || last.Character < 0)
                    throw new InvalidPatternException("Invalid character class");
                if (last.Character < operand.Character)
                    throw new InvalidPatternException("Range out of order in character class");
                operand = Folded([(operand.Character, last.Character)]);
            }
            Heap.Step(1 + operand.Ranges.Count);
            result.Ranges.AddRange(operand.Ranges);
            result.Listed |= operand.Listed;
            result.MayHaveStrings |= operand.MayHaveStrings;
            // An operand is read once and not looked at again: the first with strings gives its own, however deep it was nested.
            if (result.Strings.Count == 0)
                result.Strings = operand.Strings;
            else
            {
                Heap.Step(operand.Strings.Count);
                foreach ((string key, int[] text) in operand.Strings)
                    result.Strings.TryAdd(key, text);
            }
            if (result.Ranges.Count > merged)
            {
                result.Ranges = Merged(result.Ranges);
                merged = Math.Max(merged, 2 * result.Ranges.Count);
            }
            if (AtEnd || Peek() == ']')
                break;
            if (IsNext("&&") || IsNext("--"))
                throw new InvalidPatternException("Invalid set operation in character class");
            operand = ParseSetOperand();
        }
        result.Ranges = Merged(result.Ranges);
    }

    private SetOperand ParseSetOperation(SetOperand left)
    {
        string sign = _pattern.Substring(_position, 2);
        var result = new SetOperand
        {
            Ranges = left.Ranges,
            Strings = left.Strings,
            Listed = left.Listed,
            MayHaveStrings = left.MayHaveStrings,
        };
        while (IsNext(sign))
        {
            _position += 2;
            if (Peek() == '&' && sign == "&&")
                throw new InvalidPatternException("Invalid character in character class");
            SetOperand right = ParseSetOperand();
            Heap.Step(result.Ranges.Count + right.Ranges.Count);
            bool common = sign == "&&";
            result.Ranges = Common(result.Ranges, common ? right.Ranges : Rest(right.Ranges));
            // In place, and by the shorter side: what stays after && is no more than the right side has.
            Dictionary<string, int[]> looked =
                common || result.Strings.Count < right.Strings.Count ? result.Strings : right.Strings;
            Heap.Step(looked.Count);
            foreach (string text in looked.Keys)
                if (right.Strings.ContainsKey(text) != common)
                    result.Strings.Remove(text);
            result.Listed |= right.Listed;
            result.MayHaveStrings &= !common || right.MayHaveStrings;
        }
        return result;
    }

    private static List<(int Low, int High)> Common(List<(int Low, int High)> a, IReadOnlyList<(int Low, int High)> b)
    {
        var common = new List<(int, int)>();
        for (int i = 0, j = 0; i < a.Count && j < b.Count; )
        {
            int low = Math.Max(a[i].Low, b[j].Low);
            int high = Math.Min(a[i].High, b[j].High);
            if (low <= high)
                common.Add((low, high));
            if (a[i].High < b[j].High)
                i++;
            else
                j++;
        }
        return common;
    }

    private SetOperand Folded(List<(int Low, int High)> ranges) =>
        new() { Ranges = _ignoreCase ? Merged(RegExpCase.WithMatching(ranges, _unicode)) : ranges };

    private SetOperand Single(int codePoint)
    {
        SetOperand operand = Folded([(codePoint, codePoint)]);
        operand.Character = codePoint;
        return operand;
    }

    private SetOperand ParseSetOperand()
    {
        if (AtEnd)
            throw new InvalidPatternException("Unterminated character class");
        // What the operand takes, before its ranges.
        Heap.Allocate(4 * Heap.ObjectBytes);
        if (Peek() == '[')
            return ParseSetContents();
        if (Peek() != '\\')
            return Single(ReadSetCharacter());
        if (Peek(1) == 'q' && Peek(2) == '{')
        {
            _position += 3;
            return ParseStrings();
        }
        int start = _position++;
        if (!AtEnd && TryClassEscape(out CharacterClass? escape))
        {
            Heap.Allocate(escape!.Ranges.Count * 2L * sizeof(int));
            bool negated = escape.Excluded.Count > 0;
            SetOperand operand = Folded(negated ? escape.Excluded[0].Ranges : escape.Ranges);
            if (negated)
                operand.Ranges = [.. Rest(operand.Ranges)];
            operand.Listed = escape.Listed;
            return operand;
        }
        _position = start;
        return Single(ReadSetCharacter());
    }

    // \q{a|bc|}: alternatives of any length; those of one character are characters.
    private SetOperand ParseStrings()
    {
        var result = new SetOperand();
        var text = new List<int>();
        while (true)
        {
            if (AtEnd)
                throw new InvalidPatternException("Invalid escape");
            if (Peek() is not ('|' or '}'))
            {
                text.Add(ReadSetCharacter());
                continue;
            }
            if (text.Count == 1)
                result.Ranges.AddRange(Folded([(text[0], text[0])]).Ranges);
            else
            {
                result.MayHaveStrings = true;
                Heap.Allocate(Heap.ObjectBytes + 8L * text.Count);
                string key = string.Concat(text.Select(codePoint => FoldedText(codePoint)));
                result.Strings.TryAdd(key, [.. text]);
            }
            text.Clear();
            if (_pattern[_position++] == '}')
                break;
        }
        result.Ranges = Merged(result.Ranges);
        return result;
    }

    // Not char.ConvertFromUtf32: a string can have half of a pair.
    private string FoldedText(int codePoint)
    {
        if (_ignoreCase && RegExpCase.Matching(codePoint, _unicode) is { } letters)
            codePoint = letters[0];
        return codePoint > 0xFFFF ? char.ConvertFromUtf32(codePoint) : ((char)codePoint).ToString();
    }

    private int ReadSetCharacter()
    {
        char c = Peek();
        if (c == '\\')
        {
            _position++;
            if (AtEnd)
                throw new InvalidPatternException("\\ at end of pattern");
            c = Peek();
            if (c == 'b')
            {
                _position++;
                return '\b';
            }
            if (c is '&' or '-' or '!' or '#' or '%' or ',' or ':' or ';' or '<' or '=' or '>' or '@' or '`' or '~')
            {
                _position++;
                return c;
            }
            return ReadCharacterEscape(inClass: true);
        }
        if (c is '(' or ')' or '[' or ']' or '{' or '}' or '/' or '-' or '|')
            throw new InvalidPatternException("Invalid character in character class");
        if (c == Peek(1) && "&!#$%*+,.:;<=>?@^`~".Contains(c))
            throw new InvalidPatternException("Invalid set operation in character class");
        return NextCodePoint();
    }
}

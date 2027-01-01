using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Darkraise.Scripting.Parsing;

namespace Darkraise.Scripting.Runtime;

/// <summary>
/// Reads a JavaScript pattern, and translates it into a .NET one with the same matches: every capture group numbered as
/// in JavaScript, `.`, `^`, `$`, `\b`, `\d`, `\w` and `\s` written out with JavaScript's sets, the letters that match
/// under the `i` flag, a backreference to a group that did not take part matching empty, and code points in place of
/// code units under the `u` flag. A pattern that is not valid JavaScript throws the message of a <c>SyntaxError</c>.
/// </summary>
/// <remarks>
/// Annex B's leniencies apply without the `u` flag (a lone <c>]</c> or <c>{</c>, identity and octal escapes). A pattern
/// whose meaning .NET cannot give is not <see cref="IsTranslatable"/>, and <see cref="RegExpMachine"/> matches it: a class
/// with a property that is no general category of .NET's among them. The classes of the `v` flag are computed as they are
/// read. Refused: the properties of strings.
/// </remarks>
internal sealed partial class RegExpTranslator
{
    // Nesting beyond this is refused, so the walks over the tree stay within the native stack.
    private const int MaxDepth = 256;

    // A literal's pattern is only parsed when its script compiles; what it becomes is made and built by .NET when it is
    // first used, and held to a size .NET builds in a few megabytes.
    public const int MaxPatternLength = 65_536;
    private const int MaxTranslatedLength = 1 << 20;

    // About what the pattern's tree takes for each of its characters.
    private const int BytesPerCharacter = 64;

    private const string LineTerminators = @"\n\r\u2028\u2029";
    private const string WordChars = "A-Za-z0-9_";
    private const string High = @"[\ud800-\udbff]";
    private const string Low = @"[\udc00-\udfff]";
    private const string Pair = High + Low;

    // Under `u`, half of a pair is no character: not even where a match comes back to it.
    private const string AfterHigh = $"(?<!{High})";
    private const string BeforeLow = $"(?!{Low})";
    private const string LoneSurrogate = $"{High}{BeforeLow}|{AfterHigh}{Low}";
    private const string AnyCodePoint = $@"(?:\P{{Cs}}|{Pair}|{LoneSurrogate})";
    private const string AnyInLine = $@"(?:[^{LineTerminators}\p{{Cs}}]|{Pair}|{LoneSurrogate})";

    private static readonly (int Low, int High)[] s_digits = [('0', '9')];
    private static readonly (int Low, int High)[] s_word = [('0', '9'), ('A', 'Z'), ('_', '_'), ('a', 'z')];

    // Under `iu` the long s and the Kelvin sign, which fold to s and k, are word characters.
    private static readonly (int Low, int High)[] s_foldedWord = [.. s_word, (0x17F, 0x17F), (0x212A, 0x212A)];
    private static readonly (int Low, int High)[] s_whiteSpace =
    [
        ('\t', '\r'),
        (' ', ' '),
        (0xA0, 0xA0),
        (0x1680, 0x1680),
        (0x2000, 0x200A),
        (0x2028, 0x2029),
        (0x202F, 0x202F),
        (0x205F, 0x205F),
        (0x3000, 0x3000),
        (0xFEFF, 0xFEFF),
    ];

    // The .NET alternatives of each general category's astral code points, made once.
    private static readonly Dictionary<string, string> s_astral = new(StringComparer.Ordinal);

    private readonly string _pattern;
    private readonly bool _unicode;
    private readonly bool _sets;

    // The flags where the parser stands: `(?ims-ims:…)` changes them for its group.
    private bool _ignoreCase;
    private bool _dotAll;
    private bool _multiline;
    private bool _anyFold;
    private readonly List<string?> _names = [];

    // The groups of each name, read ahead: more than one when they are in different alternatives.
    private readonly Dictionary<string, List<int>> _groupsByName = new(StringComparer.Ordinal);

    // The names a group read next cannot have, in the order they were read.
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);
    private readonly List<string> _takenInOrder = [];
    private int _position;
    private int _depth;
    private int _groups;
    private long _weighedLength;

    private RegExpTranslator(string pattern, string flags)
    {
        _pattern = pattern;
        _sets = flags.Contains('v');
        _unicode = _sets || flags.Contains('u');
        _ignoreCase = _anyFold = flags.Contains('i');
        _dotAll = flags.Contains('s');
        _multiline = flags.Contains('m');
        CountGroups();
    }

    /// <summary>
    /// The .NET pattern, how many iterations a match can make for each character of its text (see
    /// <see cref="EmptyIterations"/>), how many backtracking entries it can push for each character and once (see
    /// <see cref="Weigh"/>), and what .NET allocates to join its characters (see <see cref="Join"/>).
    /// </summary>
    public sealed record Result(string Pattern, long EmptyIterations, long PushesPerCharacter, long PushesOnce, long JoinBytes);

    public Node Tree { get; private set; } = null!;

    public int GroupCount => _groups;

    // The name of each group, null for an unnamed one.
    public IReadOnlyList<string?> Names => _names;

    public bool Unicode => _unicode;

    // Whether .NET can give the pattern JavaScript's matches and captures.
    public bool IsTranslatable { get; private set; }

    // Thrown with the reason a pattern is refused; the caller makes the SyntaxError's message.
    public sealed class InvalidPatternException(string reason) : Exception(reason);

    // Reads a pattern, refusing one that is not valid JavaScript.
    public static RegExpTranslator Parse(string pattern, string flags)
    {
        if (pattern.Length > MaxPatternLength)
            throw TooLarge();
        Heap.Step(pattern.Length);
        Heap.Allocate(pattern.Length * (long)BytesPerCharacter);
        var translator = new RegExpTranslator(pattern, flags);
        translator.Tree = translator.ParseDisjunction();
        if (translator._position < pattern.Length)
            throw new InvalidPatternException(pattern[translator._position] == ')' ? "Unmatched ')'" : "Unexpected character");
        // .NET folds no pair of surrogates.
        translator.IsTranslatable =
            !(translator._unicode && translator._anyFold)
            && translator._groupsByName.Values.All(groups => groups.Count == 1)
            && SameInDotNet(translator.Tree, default);
        return translator;
    }

    public Result Translate()
    {
        var output = new StringBuilder();
        // Under `u`, a match never starts between the two halves of a pair.
        if (_unicode)
            output.Append($"(?<!{High}(?={Low}))");
        Emit(Tree, output);
        if (output.Length > MaxTranslatedLength)
            throw TooLarge();
        var weight = new Weight();
        Weigh(Tree, 1, inLoop: false, weight);
        var joins = new Joins();
        Join(Tree, joins);
        joins.End();
        return new Result(output.ToString(), EmptyIterations(Tree, 1), weight.PerCharacter, weight.Once, joins.Bytes);
    }

    private static InvalidPatternException TooLarge() => new("Regular expression too large");

    // V8 gives a pattern whose nesting does not fit the native stack the same message.
    public static void CheckStack()
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw TooLarge();
    }

    // The tree.

    public abstract class Node
    {
        // Whether letters match their other cases.
        public bool Fold { get; init; }
    }

    public sealed class Sequence(List<Node> items) : Node
    {
        public List<Node> Items { get; } = items;
    }

    public sealed class Alternation(List<Node> branches) : Node
    {
        public List<Node> Branches { get; } = branches;
    }

    public enum AssertionKind
    {
        TextStart,
        TextEnd,
        LineStart,
        LineEnd,
        Boundary,
        NotBoundary,
    }

    // `^`, `$`, `\b` and `\B`, which match no text.
    public sealed class Assertion(AssertionKind kind) : Node
    {
        public AssertionKind Kind { get; } = kind;
    }

    // `.`, with the line terminators under the `s` flag.
    public sealed class AnyCharacter(bool all) : Node
    {
        public bool All { get; } = all;
    }

    public sealed class Character(int codePoint) : Node
    {
        public int CodePoint { get; } = codePoint;
    }

    public sealed class Group(int index, Node body, string prefix) : Node
    {
        // The capture's number, or 0.
        public int Index { get; } = index;
        public Node Body { get; } = body;

        // "?:", "?=", "?!", "?<=", "?<!", or "" for a capture.
        public string Prefix { get; } = prefix;
    }

    public sealed class Quantified(Node atom, int min, int max, bool greedy, int firstGroup, int lastGroup) : Node
    {
        public Node Atom { get; } = atom;
        public int Min { get; } = min;

        // -1 for no bound.
        public int Max { get; } = max;
        public bool Greedy { get; } = greedy;

        // The capture groups in the atom: from the first up to the last, none when the last is below the first.
        public int FirstGroup { get; } = firstGroup;
        public int LastGroup { get; } = lastGroup;
    }

    public sealed class Backreference(int index) : Node
    {
        public int Index { get; } = index;
    }

    public sealed class CharacterClass(bool negated) : Node
    {
        public bool Negated { get; } = negated;

        // The code points, sorted and apart once the class is read.
        public List<(int Low, int High)> Ranges { get; private set; } = [];

        // The general categories of property escapes that .NET has too, each once.
        public List<string> Categories { get; } = [];

        // The code points of the other property escapes, each set once.
        public List<(int Low, int High)[]> Properties { get; } = [];

        // Whether the ranges come from a property, some hundreds of them that .NET would try one after another.
        public bool Listed { get; set; }

        public void Add((int Low, int High)[] property)
        {
            Listed = true;
            if (!Properties.Contains(property))
                Properties.Add(property);
        }

        // The negated escapes (\D, \W, \S, \P): each every code point but its own.
        public List<CharacterClass> Excluded { get; } = [];

        public void MergeRanges()
        {
            foreach ((int Low, int High)[] property in Properties)
            {
                Heap.Step(property.Length);
                Heap.Allocate(property.Length * 2L * sizeof(int));
                Ranges.AddRange(property);
            }
            Ranges = Merged(Ranges);
        }
    }

    private static List<(int Low, int High)> Merged(List<(int Low, int High)> ranges)
    {
        if (ranges.Count < 2)
            return ranges;
        ranges.Sort();
        var merged = new List<(int Low, int High)>();
        foreach ((int low, int high) in ranges)
        {
            if (merged.Count > 0 && low <= merged[^1].High + 1)
                merged[^1] = (merged[^1].Low, Math.Max(merged[^1].High, high));
            else
                merged.Add((low, high));
        }
        return merged;
    }

    // The parser, over code points under `u` and code units otherwise.

    private bool AtEnd => _position >= _pattern.Length;

    private char Peek(int offset = 0) => _position + offset < _pattern.Length ? _pattern[_position + offset] : '\0';

    private int NextCodePoint()
    {
        char c = _pattern[_position++];
        if (_unicode && char.IsHighSurrogate(c) && !AtEnd && char.IsLowSurrogate(_pattern[_position]))
            return char.ConvertToUtf32(c, _pattern[_position++]);
        return c;
    }

    private Node ParseDisjunction()
    {
        if (++_depth > MaxDepth)
            throw TooLarge();
        CheckStack();
        var branches = new List<Node>();
        int taken = _takenInOrder.Count;
        while (true)
        {
            int before = _takenInOrder.Count;
            branches.Add(ParseAlternative());
            if (AtEnd || Peek() != '|')
                break;
            _position++;
            // Another alternative can have the same names, what comes after them all cannot.
            for (int i = before; i < _takenInOrder.Count; i++)
                _taken.Remove(_takenInOrder[i]);
        }
        if (branches.Count > 1)
        {
            for (int i = taken; i < _takenInOrder.Count; i++)
                _taken.Add(_takenInOrder[i]);
        }
        _depth--;
        return branches.Count == 1 ? branches[0] : new Alternation(branches);
    }

    private Node ParseAlternative()
    {
        var items = new List<Node>();
        while (!AtEnd && Peek() is not ('|' or ')'))
            items.Add(ParseTerm());
        return items.Count == 1 ? items[0] : new Sequence(items);
    }

    private Node ParseTerm()
    {
        char c = Peek();
        Node atom;
        bool quantifiable = true;
        int groupsBefore = _groups;
        switch (c)
        {
            case '^':
                _position++;
                atom = new Assertion(_multiline ? AssertionKind.LineStart : AssertionKind.TextStart);
                quantifiable = false;
                break;
            case '$':
                _position++;
                atom = new Assertion(_multiline ? AssertionKind.LineEnd : AssertionKind.TextEnd);
                quantifiable = false;
                break;
            case '\\' when Peek(1) is 'b' or 'B':
                atom = new Assertion(Peek(1) == 'b' ? AssertionKind.Boundary : AssertionKind.NotBoundary) { Fold = Folds() };
                _position += 2;
                quantifiable = false;
                break;
            case '(':
                atom = ParseGroup(out quantifiable);
                break;
            case '.':
                _position++;
                atom = new AnyCharacter(_dotAll);
                break;
            case '[':
                atom = _sets ? ParseSet() : ParseClass();
                break;
            case '*' or '+' or '?':
                throw new InvalidPatternException("Nothing to repeat");
            case '{':
                if (_unicode || TryReadBraces(peekOnly: true, out _, out _))
                    throw new InvalidPatternException(_unicode ? "Lone quantifier brackets" : "Nothing to repeat");
                _position++;
                atom = Literal('{');
                break;
            case '}' or ']':
                if (_unicode)
                    throw new InvalidPatternException("Lone quantifier brackets");
                _position++;
                atom = Literal(c);
                break;
            case '\\':
                atom = ParseAtomEscape();
                break;
            default:
                atom = Literal(NextCodePoint());
                break;
        }
        return ParseQuantifier(atom, quantifiable, groupsBefore + 1);
    }

    private bool Folds()
    {
        _anyFold |= _ignoreCase;
        return _ignoreCase;
    }

    private Character Literal(int codePoint) => new(codePoint) { Fold = Folds() };

    private Node ParseQuantifier(Node atom, bool quantifiable, int firstGroup)
    {
        int min;
        int max;
        switch (Peek())
        {
            case '*' when !AtEnd:
                (min, max) = (0, -1);
                _position++;
                break;
            case '+' when !AtEnd:
                (min, max) = (1, -1);
                _position++;
                break;
            case '?' when !AtEnd:
                (min, max) = (0, 1);
                _position++;
                break;
            case '{' when !AtEnd:
                if (!TryReadBraces(peekOnly: false, out min, out max))
                    return atom;
                break;
            default:
                return atom;
        }
        if (!quantifiable)
            throw new InvalidPatternException("Nothing to repeat");
        bool greedy = true;
        if (Peek() == '?' && !AtEnd)
        {
            greedy = false;
            _position++;
        }
        return new Quantified(atom, min, max, greedy, firstGroup, _groups);
    }

    // {n}, {n,} or {n,m}; counts past the longest string are held to one past it.
    private bool TryReadBraces(bool peekOnly, out int min, out int max)
    {
        int start = _position;
        min = max = 0;
        _position++;
        if (!TryReadNumber(out min))
        {
            _position = start;
            return false;
        }
        max = min;
        if (Peek() == ',')
        {
            _position++;
            max = TryReadNumber(out int upper) ? upper : -1;
        }
        if (Peek() != '}' || AtEnd)
        {
            _position = start;
            return false;
        }
        _position++;
        if (peekOnly)
            _position = start;
        else if (max >= 0 && max < min)
            throw new InvalidPatternException("numbers out of order in {} quantifier");
        return true;
    }

    private bool TryReadNumber(out int value)
    {
        long number = 0;
        int start = _position;
        while (!AtEnd && Peek() is >= '0' and <= '9')
            number = Math.Min(number * 10 + (_pattern[_position++] - '0'), Realm.MaxStringLength + 1L);
        value = (int)number;
        return _position > start;
    }

    private Group ParseGroup(out bool quantifiable)
    {
        _position++;
        quantifiable = true;
        string prefix = "";
        int index = 0;
        if (Peek() == '?')
        {
            char kind = Peek(1);
            if (kind is ':' or '=' or '!')
            {
                prefix = "?" + kind;
                _position += 2;
                // Annex B lets a lookahead take a quantifier.
                quantifiable = kind == ':' || (kind != ':' && !_unicode);
            }
            else if (kind == '<' && Peek(2) is '=' or '!')
            {
                prefix = "?<" + Peek(2);
                _position += 3;
                quantifiable = false;
            }
            else if (kind == '<')
            {
                _position += 2;
                string name = ReadGroupName();
                if (!_taken.Add(name))
                    throw new InvalidPatternException("Duplicate capture group name");
                _takenInOrder.Add(name);
                index = ++_groups;
                _names.Add(name);
            }
            else
            {
                (bool ignoreCase, bool dotAll, bool multiline) = (_ignoreCase, _dotAll, _multiline);
                ReadModifiers();
                Group group = ParseGroupBody(0, "?:");
                (_ignoreCase, _dotAll, _multiline) = (ignoreCase, dotAll, multiline);
                return group;
            }
        }
        else
        {
            index = ++_groups;
            _names.Add(null);
        }
        return ParseGroupBody(index, prefix);
    }

    private Group ParseGroupBody(int index, string prefix)
    {
        Node body = ParseDisjunction();
        if (Peek() != ')' || AtEnd)
            throw new InvalidPatternException("Unterminated group");
        _position++;
        return new Group(index, body, prefix);
    }

    // After "(?": letters of "ims" to set, then after a hyphen those to clear, and a colon.
    private void ReadModifiers()
    {
        _position++;
        string seen = "";
        bool set = true;
        while (true)
        {
            char c = AtEnd ? '\0' : _pattern[_position++];
            if (c == ':' && (set || seen.Length > 0))
                return;
            if (c == '-' && set)
            {
                set = false;
                continue;
            }
            if (c is not ('i' or 'm' or 's'))
                throw new InvalidPatternException("Invalid group");
            if (seen.Contains(c))
                throw new InvalidPatternException("Repeated flag in flag group");
            seen += c;
            if (c == 'i')
                _ignoreCase = set;
            else if (c == 'm')
                _multiline = set;
            else
                _dotAll = set;
        }
    }

    private string ReadGroupName()
    {
        var name = new StringBuilder();
        while (!AtEnd && Peek() != '>')
        {
            int codePoint;
            if (Peek() == '\\' && Peek(1) == 'u')
            {
                _position += 2;
                if (!TryUnicodeEscape(codePoints: true, out codePoint))
                    throw new InvalidPatternException("Invalid Unicode escape");
            }
            else
                codePoint =
                    char.IsHighSurrogate(Peek()) && char.IsLowSurrogate(Peek(1))
                        ? char.ConvertToUtf32(_pattern[_position++], _pattern[_position++])
                        : _pattern[_position++];
            bool valid = name.Length == 0 ? Lexer.IsIdentifierStart(codePoint) : Lexer.IsIdentifierPart(codePoint);
            if (!valid)
                throw new InvalidPatternException("Invalid capture group name");
            name.Append(char.ConvertFromUtf32(codePoint));
        }
        if (AtEnd || name.Length == 0)
            throw new InvalidPatternException("Invalid capture group name");
        _position++;
        return name.ToString();
    }

    // The capture groups and their names, read ahead: a backreference may come before its group.
    private void CountGroups()
    {
        bool inClass = false;
        for (int i = 0; i < _pattern.Length; i++)
        {
            char c = _pattern[i];
            if (c == '\\')
                i++;
            else if (inClass)
                inClass = c != ']';
            else if (c == '[')
                inClass = true;
            else if (c == '(' && (i + 1 >= _pattern.Length || _pattern[i + 1] != '?'))
                _totalGroups++;
            else if (c == '(' && i + 3 < _pattern.Length && _pattern[i + 2] == '<' && _pattern[i + 3] is not ('=' or '!'))
            {
                _totalGroups++;
                _position = i + 3;
                string name = ReadGroupName();
                i = _position - 1;
                if (!_groupsByName.TryGetValue(name, out List<int>? groups))
                    _groupsByName[name] = groups = [];
                groups.Add(_totalGroups);
            }
        }
        _position = 0;
    }

    private int _totalGroups;

    private Node ParseAtomEscape()
    {
        _position++;
        if (AtEnd)
            throw new InvalidPatternException("\\ at end of pattern");
        char c = Peek();
        if (c is >= '1' and <= '9')
        {
            int start = _position;
            TryReadNumber(out int number);
            if (_unicode || number <= _totalGroups)
            {
                if (number > _totalGroups)
                    throw new InvalidPatternException("Invalid escape");
                return new Backreference(number) { Fold = Folds() };
            }
            // Annex B: an octal escape, or the digit itself.
            _position = start;
            if (c >= '8')
            {
                _position++;
                return Literal(c);
            }
            return Literal(ReadOctal());
        }
        if (c == 'k' && (_unicode || _groupsByName.Count > 0))
        {
            _position++;
            if (Peek() != '<')
                throw new InvalidPatternException("Invalid named reference");
            _position++;
            string name = ReadGroupName();
            if (!_groupsByName.TryGetValue(name, out List<int>? groups))
                throw new InvalidPatternException("Invalid named capture referenced");
            // One at most of the groups took part, and a reference to any other matches the empty text.
            bool fold = Folds();
            if (groups.Count == 1)
                return new Backreference(groups[0]) { Fold = fold };
            Heap.Allocate(groups.Count * (long)Heap.ObjectBytes);
            return new Sequence(groups.ConvertAll<Node>(group => new Backreference(group) { Fold = fold }));
        }
        if (TryClassEscape(out CharacterClass? set))
            return set!;
        return Literal(ReadCharacterEscape(inClass: false));
    }

    private int ReadOctal()
    {
        int value = _pattern[_position++] - '0';
        if (Peek() is >= '0' and <= '7' && !AtEnd)
        {
            value = value * 8 + (_pattern[_position++] - '0');
            if (value < 32 && Peek() is >= '0' and <= '7' && !AtEnd)
                value = value * 8 + (_pattern[_position++] - '0');
        }
        return value;
    }

    // \d, \D, \w, \W, \s, \S and, under `u`, \p{…} and \P{…}, as a class.
    private bool TryClassEscape(out CharacterClass? set)
    {
        set = null;
        char c = Peek();
        (int, int)[]? ranges = c switch
        {
            'd' or 'D' => s_digits,
            'w' or 'W' => _unicode && _ignoreCase ? s_foldedWord : s_word,
            's' or 'S' => s_whiteSpace,
            _ => null,
        };
        if (ranges is not null)
        {
            _position++;
            set = new CharacterClass(negated: false) { Fold = Folds() };
            set.Ranges.AddRange(ranges);
            if (char.IsUpper(c))
                set = Except(set);
            return true;
        }
        if (_unicode && c is 'p' or 'P')
        {
            _position++;
            if (Peek() != '{')
                throw new InvalidPatternException("Invalid property name");
            int end = _pattern.IndexOf('}', _position);
            if (end < 0)
                throw new InvalidPatternException("Invalid property name");
            string name = _pattern[(_position + 1)..end];
            _position = end + 1;
            set = new CharacterClass(negated: false) { Fold = Folds() };
            if (!_sets && RegExpProperties.DotNetCategory(name) is { } category)
            {
                set.Categories.Add(category);
                if (c == 'P')
                    set = Except(set);
                return true;
            }
            (int, int)[] property = RegExpProperties.Find(name) ?? throw new InvalidPatternException("Invalid property name");
            if (c == 'P')
                property = Rest(_sets && _ignoreCase ? Merged(RegExpCase.WithMatching([.. property], _unicode)) : property);
            set.Add(property);
            set.MergeRanges();
            return true;
        }
        return false;
    }

    private static (int, int)[] Rest(IReadOnlyList<(int Low, int High)> ranges)
    {
        Heap.Step(ranges.Count);
        Heap.Allocate(ranges.Count * 2L * sizeof(int));
        return RegExpProperties.Except(ranges);
    }

    private static bool SameMembers(CharacterClass a, CharacterClass b) =>
        a.Ranges.SequenceEqual(b.Ranges) && a.Categories.SequenceEqual(b.Categories);

    private static CharacterClass Except(CharacterClass excluded)
    {
        var set = new CharacterClass(negated: false) { Fold = excluded.Fold };
        set.Excluded.Add(excluded);
        return set;
    }

    // The astral code points of a general category as .NET alternatives, read from .NET's tables once.
    private static string AstralAlternatives(string category)
    {
        lock (s_astral)
        {
            if (s_astral.TryGetValue(category, out string? cached))
                return cached;
            uint members = 0;
            foreach (UnicodeCategory one in Enum.GetValues<UnicodeCategory>())
                if (IsIn(one, category))
                    members |= 1u << (int)one;
            var ranges = new List<string>();
            int start = -1;
            for (int codePoint = 0x10000; codePoint <= 0x110000; codePoint++)
            {
                bool member = codePoint <= 0x10FFFF && (members >> (int)CharUnicodeInfo.GetUnicodeCategory(codePoint) & 1) != 0;
                if (member && start < 0)
                    start = codePoint;
                else if (!member && start >= 0)
                {
                    ranges.AddRange(SurrogateRanges(start, codePoint - 1));
                    start = -1;
                }
            }
            return s_astral[category] = string.Join('|', ranges);
        }
    }

    // Whether a category of .NET's is the one a property escape names, or part of it.
    public static bool IsIn(UnicodeCategory category, string name) =>
        Abbreviation(category).StartsWith(name, StringComparison.Ordinal);

    private static string Abbreviation(UnicodeCategory category) =>
        category switch
        {
            UnicodeCategory.UppercaseLetter => "Lu",
            UnicodeCategory.LowercaseLetter => "Ll",
            UnicodeCategory.TitlecaseLetter => "Lt",
            UnicodeCategory.ModifierLetter => "Lm",
            UnicodeCategory.OtherLetter => "Lo",
            UnicodeCategory.NonSpacingMark => "Mn",
            UnicodeCategory.SpacingCombiningMark => "Mc",
            UnicodeCategory.EnclosingMark => "Me",
            UnicodeCategory.DecimalDigitNumber => "Nd",
            UnicodeCategory.LetterNumber => "Nl",
            UnicodeCategory.OtherNumber => "No",
            UnicodeCategory.SpaceSeparator => "Zs",
            UnicodeCategory.LineSeparator => "Zl",
            UnicodeCategory.ParagraphSeparator => "Zp",
            UnicodeCategory.Control => "Cc",
            UnicodeCategory.Format => "Cf",
            UnicodeCategory.Surrogate => "Cs",
            UnicodeCategory.PrivateUse => "Co",
            UnicodeCategory.ConnectorPunctuation => "Pc",
            UnicodeCategory.DashPunctuation => "Pd",
            UnicodeCategory.OpenPunctuation => "Ps",
            UnicodeCategory.ClosePunctuation => "Pe",
            UnicodeCategory.InitialQuotePunctuation => "Pi",
            UnicodeCategory.FinalQuotePunctuation => "Pf",
            UnicodeCategory.OtherPunctuation => "Po",
            UnicodeCategory.MathSymbol => "Sm",
            UnicodeCategory.CurrencySymbol => "Sc",
            UnicodeCategory.ModifierSymbol => "Sk",
            UnicodeCategory.OtherSymbol => "So",
            _ => "Cn",
        };

    // A character escape after the backslash: control, hexadecimal, Unicode, NUL, octal (Annex B) or identity.
    private int ReadCharacterEscape(bool inClass)
    {
        char c = _pattern[_position];
        switch (c)
        {
            case 't':
                _position++;
                return '\t';
            case 'n':
                _position++;
                return '\n';
            case 'v':
                _position++;
                return '\v';
            case 'f':
                _position++;
                return '\f';
            case 'r':
                _position++;
                return '\r';
            case 'c':
                if (char.IsAsciiLetter(Peek(1)) || (inClass && !_unicode && (char.IsAsciiDigit(Peek(1)) || Peek(1) == '_')))
                {
                    _position += 2;
                    return _pattern[_position - 1] % 32;
                }
                if (_unicode)
                    throw new InvalidPatternException("Invalid unicode escape");
                // Annex B: the backslash itself; the c is read next.
                return '\\';
            case '0' when !char.IsAsciiDigit(Peek(1)):
                _position++;
                return 0;
            case >= '0' and <= '7' when !_unicode:
                return ReadOctal();
            case 'x':
            {
                _position++;
                if (TryHex(2, out int value))
                    return value;
                if (_unicode)
                    throw new InvalidPatternException("Invalid escape");
                return 'x';
            }
            case 'u':
            {
                _position++;
                if (TryUnicodeEscape(_unicode, out int escaped))
                    return escaped;
                if (_unicode)
                    throw new InvalidPatternException("Invalid Unicode escape");
                return 'u';
            }
        }
        if (_unicode)
        {
            if (
                c is '^' or '$' or '\\' or '.' or '*' or '+' or '?' or '(' or ')' or '[' or ']' or '{' or '}' or '|' or '/'
                || (inClass && c == '-')
            )
            {
                _position++;
                return c;
            }
            throw new InvalidPatternException("Invalid escape");
        }
        return NextCodePoint();
    }

    // After "\u": four digits, or with `codePoints` also two such escapes of a surrogate pair, or {X…}.
    private bool TryUnicodeEscape(bool codePoints, out int value)
    {
        if (codePoints && Peek() == '{')
        {
            int end = _pattern.IndexOf('}', _position);
            value = 0;
            if (
                end <= _position + 1
                || !int.TryParse(
                    _pattern.AsSpan(_position + 1, end - _position - 1),
                    NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture,
                    out value
                )
                || value is < 0 or > 0x10FFFF
            )
                return false;
            _position = end + 1;
            return true;
        }
        if (!TryHex(4, out value))
            return false;
        if (
            codePoints
            && char.IsHighSurrogate((char)value)
            && Peek() == '\\'
            && Peek(1) == 'u'
            && _position + 6 <= _pattern.Length
            && int.TryParse(_pattern.AsSpan(_position + 2, 4), NumberStyles.AllowHexSpecifier, null, out int trail)
            && char.IsLowSurrogate((char)trail)
        )
        {
            _position += 6;
            value = char.ConvertToUtf32((char)value, (char)trail);
        }
        return true;
    }

    private bool TryHex(int digits, out int value)
    {
        value = 0;
        if (_position + digits > _pattern.Length)
            return false;
        if (!int.TryParse(_pattern.AsSpan(_position, digits), NumberStyles.AllowHexSpecifier, null, out value))
            return false;
        _position += digits;
        return true;
    }

    private CharacterClass ParseClass()
    {
        _position++;
        bool negated = Peek() == '^' && !AtEnd;
        if (negated)
            _position++;
        var set = new CharacterClass(negated) { Fold = Folds() };
        while (true)
        {
            if (AtEnd)
                throw new InvalidPatternException("Unterminated character class");
            if (Peek() == ']')
            {
                _position++;
                set.MergeRanges();
                return set;
            }
            int low = ReadClassAtom(set, out bool lowIsSet);
            if (Peek() == '-' && Peek(1) != ']' && _position + 1 < _pattern.Length)
            {
                _position++;
                int high = ReadClassAtom(set, out bool highIsSet);
                if (lowIsSet || highIsSet)
                {
                    // Annex B: a class escape beside a hyphen leaves the hyphen as itself.
                    if (_unicode)
                        throw new InvalidPatternException("Invalid character class");
                    if (!lowIsSet)
                        set.Ranges.Add((low, low));
                    set.Ranges.Add(('-', '-'));
                    if (!highIsSet)
                        set.Ranges.Add((high, high));
                    continue;
                }
                if (high < low)
                    throw new InvalidPatternException("Range out of order in character class");
                set.Ranges.Add((low, high));
                continue;
            }
            if (!lowIsSet)
                set.Ranges.Add((low, low));
        }
    }

    // One code point of a class, or a class escape merged into the set (then isSet).
    private int ReadClassAtom(CharacterClass set, out bool isSet)
    {
        isSet = false;
        if (Peek() != '\\')
            return NextCodePoint();
        _position++;
        if (AtEnd)
            throw new InvalidPatternException("\\ at end of pattern");
        char c = Peek();
        if (c == 'b')
        {
            _position++;
            return '\b';
        }
        if (c == 'B' && _unicode)
            throw new InvalidPatternException("Invalid class escape");
        if (TryClassEscape(out CharacterClass? escape))
        {
            isSet = true;
            if (escape!.Properties.Count > 0)
            {
                foreach ((int, int)[] property in escape.Properties)
                    set.Add(property);
                return 0;
            }
            // A category already in the class adds nothing, so a class repeating one stays the size of one.
            if (escape.Categories is [string category] && set.Categories.Contains(category))
                return 0;
            set.Ranges.AddRange(escape.Ranges);
            // Nor does a negated escape.
            if (escape.Excluded is [CharacterClass excluded] && !set.Excluded.Exists(e => SameMembers(e, excluded)))
                set.Excluded.Add(excluded);
            set.Categories.AddRange(escape.Categories);
            return 0;
        }
        if (c is >= '1' and <= '9' && _unicode)
            throw new InvalidPatternException("Invalid class escape");
        if (c is '8' or '9')
        {
            _position++;
            return c;
        }
        if (c == 'k' && !_unicode)
        {
            _position++;
            return 'k';
        }
        return ReadCharacterEscape(inClass: true);
    }

    // Where a node stands. Repeated: inside a repeated atom; Optional: since entering one, past something an iteration
    // may skip. Lookaround: 1 inside a lookahead or lookbehind that is itself repeated, 2 when also inside a repeated
    // atom of its own. FirstGroup: the first group of the outermost repeated atom around it.
    private readonly record struct Place(bool Repeated, bool Optional, int Lookaround, int FirstGroup, int LastGroup);

    // Whether .NET gives this node JavaScript's matches and captures. JavaScript clears a group's capture at each
    // iteration of a repeated atom around it, where .NET keeps the last one, so a group that can sit out an iteration,
    // or that is referred to inside the atom, reads differently. JavaScript refuses an iteration past the minimum that
    // matched no text, where .NET takes it and ends the loop. And .NET keeps every capture a match makes: one repeated in
    // a lookaround that is itself repeated could record a number of positions growing with the square of the text.
    private static bool SameInDotNet(Node node, Place place)
    {
        CheckStack();
        switch (node)
        {
            case Sequence sequence:
                foreach (Node item in sequence.Items)
                    if (!SameInDotNet(item, place))
                        return false;
                return true;
            case Alternation alternation:
                Place inside = place with { Optional = place.Optional || place.Repeated };
                foreach (Node branch in alternation.Branches)
                    if (!SameInDotNet(branch, inside))
                        return false;
                return true;
            case Group group:
                if (group.Index > 0 && ((place.Repeated && place.Optional) || place.Lookaround == 2))
                    return false;
                return SameInDotNet(
                    group.Body,
                    place with
                    {
                        Optional = place.Optional || (place.Repeated && group.Prefix is "?!" or "?<!"),
                        Lookaround =
                            place.Repeated && group.Prefix is "?=" or "?<=" ? Math.Max(place.Lookaround, 1) : place.Lookaround,
                    }
                );
            case Quantified quantified:
            {
                if (quantified.Max != quantified.Min && MatchesEmpty(quantified.Atom))
                    return false;
                bool repeats = quantified.Max is < 0 or > 1;
                bool outermost = repeats && !place.Repeated;
                return SameInDotNet(
                    quantified.Atom,
                    new Place(
                        place.Repeated || repeats,
                        place.Optional || (place.Repeated && quantified.Min == 0),
                        place.Lookaround == 1 && repeats ? 2 : place.Lookaround,
                        outermost ? quantified.FirstGroup : place.FirstGroup,
                        outermost ? quantified.LastGroup : place.LastGroup
                    )
                );
            }
            case Backreference reference:
                return !reference.Fold
                    && !(place.Repeated && reference.Index >= place.FirstGroup && reference.Index <= place.LastGroup);
            case CharacterClass set:
                // A pair of surrogates is in no category .NET can exclude it by.
                return !set.Listed && set.Excluded.TrueForAll(excluded => excluded.Categories.Count == 0);
            default:
                return true;
        }
    }

    // .NET ends a loop at an iteration that matched no text only once its minimum count is reached, so a counted atom
    // that can match nothing iterates that many times without reading a character, at each entry. A match makes at
    // most this many iterations for each character of its text and one more: 1, and for each such atom the product of
    // its count and those of such atoms around it. Held to 2^40, far past any reservation.
    private static long EmptyIterations(Node node, long outer)
    {
        const long Cap = 1L << 40;
        CheckStack();
        switch (node)
        {
            case Sequence sequence:
            {
                long total = outer;
                foreach (Node item in sequence.Items)
                    total = Math.Min(Cap, total + EmptyIterations(item, outer) - outer);
                return total;
            }
            case Alternation alternation:
            {
                long total = outer;
                foreach (Node branch in alternation.Branches)
                    total = Math.Min(Cap, total + EmptyIterations(branch, outer) - outer);
                return total;
            }
            case Group group:
                return EmptyIterations(group.Body, outer);
            case Quantified quantified when quantified.Min > 1 && MatchesEmpty(quantified.Atom):
            {
                long inner = outer > Cap / quantified.Min ? Cap : outer * quantified.Min;
                return Math.Min(Cap, outer + EmptyIterations(quantified.Atom, inner));
            }
            case Quantified quantified:
                return EmptyIterations(quantified.Atom, outer);
            default:
                return outer;
        }
    }

    // .NET pushes a backtracking entry where a match may come back: at each alternation, capture and lookaround, at
    // each iteration of a repeated atom, and once for a repeated single character or class. A node inside a repeated
    // atom runs at most once for each iteration (EmptyIterations' bound); any other once a match. A leaf is weighed by
    // the .NET text it emits (`.` under `u`, `\b` and a backreference emit groups and alternations), so no construct
    // goes unweighed.
    private sealed class Weight
    {
        public long PerCharacter;
        public long Once;

        public void Push(long count, bool inLoop)
        {
            const long Cap = 1L << 40;
            if (inLoop)
                PerCharacter = Math.Min(Cap, PerCharacter + count);
            else
                Once = Math.Min(Cap, Once + count);
        }
    }

    private void Weigh(Node node, long outer, bool inLoop, Weight weight)
    {
        const long Cap = 1L << 40;
        CheckStack();
        switch (node)
        {
            case Sequence sequence:
                foreach (Node item in sequence.Items)
                    Weigh(item, outer, inLoop, weight);
                break;
            case Alternation alternation:
                weight.Push(outer, inLoop);
                foreach (Node branch in alternation.Branches)
                    Weigh(branch, outer, inLoop, weight);
                break;
            case Group group:
                if (group.Prefix != "?:")
                    weight.Push(outer, inLoop);
                Weigh(group.Body, outer, inLoop, weight);
                break;
            // Translated to `(?!)`, as EmitQuantified does: its atom is never emitted.
            case Quantified quantified when quantified.Min > Realm.MaxStringLength:
                weight.Push(outer, inLoop);
                break;
            case Quantified quantified when IsLeaf(quantified.Atom) && Pushes(quantified.Atom) == 0:
                weight.Push(outer, inLoop);
                break;
            case Quantified quantified:
            {
                long inner =
                    quantified.Min > 1 && MatchesEmpty(quantified.Atom)
                        ? outer > Cap / quantified.Min
                            ? Cap
                            : outer * quantified.Min
                        : outer;
                bool repeats = inLoop || quantified.Max is < 0 or > 1;
                weight.Push(inner, repeats);
                Weigh(quantified.Atom, inner, repeats, weight);
                break;
            }
            default:
                long pushes = Pushes(node);
                weight.Push(
                    pushes == 0 ? 0
                        : outer > Cap / pushes ? Cap
                        : outer * pushes,
                    inLoop
                );
                break;
        }
    }

    // At least about what .NET allocates as it builds the pattern, beyond the tree itself. It joins neighbouring
    // characters one part at a time and copies the whole text so far for each, where a part is a run of ASCII letters and
    // digits or any other character alone. Of alternatives it makes the set of what each place can hold, for the first
    // places of a match, and copies the set so far for each alternative.
    private sealed class Joins
    {
        // Measured: 6 bytes for each range already in the set.
        private const int BytesPerRange = 6;
        private const int MaxPlaces = 50;

        private long _parts;
        private long _length;
        private bool _word;
        private long _places;
        private HashSet<(int Low, int High)> _ranges = [];

        public long Bytes { get; private set; }

        public void Add(long length, bool word)
        {
            if (!word || !_word)
                _parts++;
            _length += length;
            _word = word;
        }

        // What matches nothing between two characters keeps them apart, and is dropped before they are joined.
        public void Split() => _word = false;

        public void End()
        {
            if (_parts > 1)
                Bytes += _parts * _length;
            (_parts, _length, _word) = (0, 0, false);
        }

        public void AddPlace(int low, int high)
        {
            _places++;
            _ranges.Add((low, high));
        }

        public void AddPlace(CharacterClass set)
        {
            _places++;
            _ranges.UnionWith(set.Ranges);
            foreach (CharacterClass excluded in set.Excluded)
                _ranges.UnionWith(excluded.Ranges);
        }

        public void AddAlternatives(List<Node> branches, Action<Node> join)
        {
            (long outerPlaces, HashSet<(int Low, int High)> outer) = (_places, _ranges);
            _ranges = [];
            long places = 0;
            foreach (Node branch in branches)
            {
                _places = 0;
                join(branch);
                End();
                places += Math.Clamp(_places, 1, MaxPlaces);
            }
            Bytes += BytesPerRange * places * _ranges.Count;
            if (outer.Count > _ranges.Count)
                (outer, _ranges) = (_ranges, outer);
            _ranges.UnionWith(outer);
            _places = outerPlaces + 1;
        }
    }

    private void JoinAlternatives(Alternation alternation, Joins joins) =>
        joins.AddAlternatives(alternation.Branches, branch => Join(branch, joins));

    private void Join(Node node, Joins joins)
    {
        // .NET writes out a character repeated up to this often.
        const int MaxWrittenOut = 64;
        CheckStack();
        if (Vanishes(node))
        {
            joins.Split();
            return;
        }
        if (node is Character character)
            joins.AddPlace(character.CodePoint, character.CodePoint);
        else if (node is CharacterClass set)
            joins.AddPlace(set);
        switch (node)
        {
            case Sequence sequence:
                foreach (Node item in sequence.Items)
                    Join(item, joins);
                return;
            case Group { Prefix: "?:" } group:
                Join(group.Body, joins);
                return;
            case Character or CharacterClass when Single(node) is { } codePoint:
                joins.Add(
                    codePoint > 0xFFFF ? 2 : 1,
                    node is Character && codePoint < 0x80 && char.IsAsciiLetterOrDigit((char)codePoint)
                );
                return;
            case Quantified { Min: > 0 and <= MaxWrittenOut } quantified
                when quantified.Min == quantified.Max && Single(quantified.Atom) is { } repeated and <= 0xFFFF:
                joins.AddPlace(repeated, repeated);
                joins.Add(quantified.Min, word: false);
                return;
        }

        joins.End();
        switch (node)
        {
            case Alternation alternation:
                JoinAlternatives(alternation, joins);
                break;
            case Group group:
                Join(group.Body, joins);
                break;
            case Quantified quantified:
                Join(quantified.Atom, joins);
                break;
        }
        joins.End();
    }

    // Whether .NET drops the node: it matches nothing but the empty text, or nothing at all.
    private static bool Vanishes(Node node)
    {
        CheckStack();
        return node switch
        {
            Sequence sequence => sequence.Items.TrueForAll(Vanishes),
            Alternation alternation => alternation.Branches.TrueForAll(Vanishes),
            Group { Index: 0 } group => Vanishes(group.Body),
            Quantified quantified => quantified.Max == 0 || quantified.Min > Realm.MaxStringLength || Vanishes(quantified.Atom),
            CharacterClass set => !set.Negated && set.Ranges.Count == 0 && set.Categories.Count == 0 && set.Excluded.Count == 0,
            _ => false,
        };
    }

    // The one code point a node matches, or null.
    private int? Single(Node node)
    {
        int? codePoint = node switch
        {
            Character character => character.CodePoint,
            CharacterClass { Negated: false, Categories.Count: 0, Excluded.Count: 0, Ranges: [var (low, high)] }
                when low == high => low,
            _ => null,
        };
        return codePoint is { } value && node.Fold && RegExpCase.Matching(value, _unicode) is not null ? null : codePoint;
    }

    private static bool IsLeaf(Node node) => node is not (Sequence or Alternation or Group or Quantified);

    private readonly StringBuilder _leafText = new();

    // The places a leaf's .NET text can push an entry: each group, alternative and quantifier outside a class.
    private long Pushes(Node leaf)
    {
        StringBuilder text = _leafText.Clear();
        Emit(leaf, text);
        // The leaves weighed are those translated, so their texts add up to the translation; checked all the same.
        _weighedLength += text.Length;
        if (_weighedLength > MaxTranslatedLength)
            throw TooLarge();
        long pushes = 0;
        bool inClass = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\\')
                i++;
            else if (inClass)
                inClass = c != ']';
            else if (c == '[')
                inClass = true;
            else if (c is '(' or '|' or '*' or '+' or '?' or '{')
                pushes++;
        }
        return pushes;
    }

    public static bool MatchesEmpty(Node node)
    {
        CheckStack();
        return node switch
        {
            Sequence sequence => sequence.Items.All(MatchesEmpty),
            Alternation alternation => alternation.Branches.Any(MatchesEmpty),
            Group group => group.Prefix is "?=" or "?!" or "?<=" or "?<!" || MatchesEmpty(group.Body),
            Quantified quantified => quantified.Min == 0 || MatchesEmpty(quantified.Atom),
            Assertion or Backreference => true,
            _ => false,
        };
    }

    // The .NET pattern.

    // The size is checked as the text grows, so no node makes much more than the cap.
    private void Emit(Node node, StringBuilder output)
    {
        if (output.Length > MaxTranslatedLength)
            throw TooLarge();
        CheckStack();
        switch (node)
        {
            case Sequence sequence:
                foreach (Node item in sequence.Items)
                    Emit(item, output);
                break;
            case Alternation alternation:
                output.Append("(?:");
                for (int i = 0; i < alternation.Branches.Count; i++)
                {
                    if (i > 0)
                        output.Append('|');
                    Emit(alternation.Branches[i], output);
                }
                output.Append(')');
                break;
            case Assertion assertion:
                output.Append(AssertionText(assertion.Kind));
                break;
            case AnyCharacter any:
                output.Append(
                    any.All ? (_unicode ? AnyCodePoint : @"[\s\S]")
                    : _unicode ? AnyInLine
                    : $"[^{LineTerminators}]"
                );
                break;
            case Character character when character.Fold && RegExpCase.Matching(character.CodePoint, _unicode) is { } letters:
                output.Append('[');
                foreach (int letter in letters)
                    AppendClassCharacter(output, letter);
                output.Append(']');
                break;
            case Character character:
                if (_unicode && character.CodePoint is >= 0xDC00 and <= 0xDFFF)
                    output.Append(AfterHigh);
                AppendCodePoint(output, character.CodePoint, grouped: true);
                if (_unicode && character.CodePoint is >= 0xD800 and <= 0xDBFF)
                    output.Append(BeforeLow);
                break;
            case Group group:
                output.Append('(');
                output.Append(group.Index > 0 ? $"?<{group.Index}>" : group.Prefix);
                Emit(group.Body, output);
                output.Append(')');
                break;
            case Backreference reference:
                output.Append(CultureInfo.InvariantCulture, $@"(?({reference.Index})\{reference.Index}|)");
                break;
            case CharacterClass set:
                EmitClass(set, output);
                break;
            case Quantified quantified:
                EmitQuantified(quantified, output);
                break;
        }
    }

    private static string AssertionText(AssertionKind kind)
    {
        const string W = $"[{WordChars}]";
        return kind switch
        {
            AssertionKind.TextStart => @"(?<![\s\S])",
            AssertionKind.TextEnd => @"(?![\s\S])",
            AssertionKind.LineStart => $"(?<![^{LineTerminators}])",
            AssertionKind.LineEnd => $"(?![^{LineTerminators}])",
            AssertionKind.Boundary => $"(?:(?<={W})(?!{W})|(?<!{W})(?={W}))",
            _ => $"(?:(?<={W})(?={W})|(?<!{W})(?!{W}))",
        };
    }

    private void EmitQuantified(Quantified quantified, StringBuilder output)
    {
        // A count past the longest string can never be met.
        if (quantified.Min > Realm.MaxStringLength)
        {
            output.Append("(?!)");
            return;
        }
        output.Append("(?:");
        Emit(quantified.Atom, output);
        output.Append(')');
        int max = quantified.Max > Realm.MaxStringLength ? -1 : quantified.Max;
        output.Append(
            (quantified.Min, max) switch
            {
                (0, -1) => "*",
                (1, -1) => "+",
                (0, 1) => "?",
                (_, -1) => $"{{{quantified.Min},}}",
                _ when quantified.Min == max => $"{{{max}}}",
                _ => $"{{{quantified.Min},{max}}}",
            }
        );
        if (!quantified.Greedy)
            output.Append('?');
    }

    private void EmitClass(CharacterClass set, StringBuilder output)
    {
        var alternatives = new List<string>();
        long length = output.Length;
        void Add(string alternative)
        {
            length += alternative.Length + 1;
            if (length > MaxTranslatedLength)
                throw TooLarge();
            alternatives.Add(alternative);
        }

        var bmp = new StringBuilder();
        var high = new StringBuilder();
        var low = new StringBuilder();
        foreach (string category in set.Categories)
        {
            bmp.Append(CultureInfo.InvariantCulture, @$"\p{{{category}}}");
            // Controls and separators have none.
            if (AstralAlternatives(category) is { Length: > 0 } astral)
                Add(astral);
        }
        List<(int Low, int High)> ranges = set.Fold ? Merged(RegExpCase.WithMatching(set.Ranges, _unicode)) : set.Ranges;
        foreach ((int first, int last) in ranges)
        {
            if (_unicode)
            {
                AppendPart(bmp, first, last, 0, 0xD7FF);
                AppendPart(high, first, last, 0xD800, 0xDBFF);
                AppendPart(low, first, last, 0xDC00, 0xDFFF);
                AppendPart(bmp, first, last, 0xE000, 0xFFFF);
            }
            else
                AppendPart(bmp, first, last, 0, 0xFFFF);
            if (last > 0xFFFF)
            {
                foreach (string alternative in SurrogateRanges(Math.Max(first, 0x10000), last))
                    Add(alternative);
            }
        }
        if (bmp.Length > 0)
            Add($"[{bmp}]");
        if (high.Length > 0)
            Add($"[{high}]{BeforeLow}");
        if (low.Length > 0)
            Add($"{AfterHigh}[{low}]");
        foreach (CharacterClass excluded in set.Excluded)
        {
            var text = new StringBuilder("[^");
            foreach ((int first, int last) in excluded.Ranges)
                AppendClassRange(text, first, last);
            Add(_unicode ? $@"{text}\p{{Cs}}]|{Pair}|{LoneSurrogate}" : $"{text}]");
        }

        string anyCharacter = _unicode ? AnyCodePoint : @"[\s\S]";
        if (alternatives.Count == 0)
        {
            output.Append(set.Negated ? anyCharacter : "(?!)");
            return;
        }
        string members =
            alternatives.Count == 1 && !alternatives[0].Contains('|') ? alternatives[0] : $"(?:{string.Join('|', alternatives)})";
        if (!set.Negated)
            output.Append(members);
        else if (!_unicode && alternatives.Count == 1 && set.Excluded.Count == 0)
            output.Append("[^").Append(bmp).Append(']');
        else
            output.Append("(?!").Append(members).Append(')').Append(anyCharacter);
    }

    private static IEnumerable<string> SurrogateRanges(int low, int high)
    {
        (char lowLead, char lowTrail) = Split(low);
        (char highLead, char highTrail) = Split(high);
        if (lowLead == highLead)
        {
            yield return $"{Unit(lowLead)}[{Unit(lowTrail)}-{Unit(highTrail)}]";
            yield break;
        }
        yield return $"{Unit(lowLead)}[{Unit(lowTrail)}-\\udfff]";
        if (highLead - lowLead > 1)
            yield return $"[{Unit((char)(lowLead + 1))}-{Unit((char)(highLead - 1))}][\\udc00-\\udfff]";
        yield return $"{Unit(highLead)}[\\udc00-{Unit(highTrail)}]";
    }

    private static (char Lead, char Trail) Split(int codePoint)
    {
        string pair = char.ConvertFromUtf32(codePoint);
        return (pair[0], pair[1]);
    }

    private static string Unit(char c) => $"\\u{(int)c:x4}";

    private static void AppendCodePoint(StringBuilder output, int codePoint, bool grouped)
    {
        if (codePoint > 0xFFFF)
        {
            (char lead, char trail) = Split(codePoint);
            output.Append(grouped ? "(?:" : "").Append(Unit(lead)).Append(Unit(trail)).Append(grouped ? ")" : "");
        }
        else if (char.IsAsciiLetterOrDigit((char)codePoint))
            output.Append((char)codePoint);
        else
            output.Append(Unit((char)codePoint));
    }

    // What a range has between two code points.
    private static void AppendPart(StringBuilder output, int first, int last, int from, int to)
    {
        if (first <= to && last >= from)
            AppendClassRange(output, Math.Max(first, from), Math.Min(last, to));
    }

    private static void AppendClassRange(StringBuilder output, int low, int high)
    {
        AppendClassCharacter(output, low);
        if (high == low)
            return;
        output.Append('-');
        AppendClassCharacter(output, high);
    }

    private static void AppendClassCharacter(StringBuilder output, int codePoint)
    {
        if (char.IsAsciiLetterOrDigit((char)codePoint))
            output.Append((char)codePoint);
        else
            output.Append(Unit((char)codePoint));
    }
}

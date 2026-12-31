using System.Globalization;
using static Darkraise.Scripting.Runtime.RegExpTranslator;

namespace Darkraise.Scripting.Runtime;

/// <summary>
/// Matches a pattern by the standard's own rules, for the patterns .NET's regular expressions give other matches or
/// captures: an iteration past the minimum that matched no text is refused, each iteration starts with its groups
/// cleared, and `iu` folds case. A backtracking machine over instructions, slower than .NET's; it keeps the places it can
/// go back to on a list of its own, counted by the heap, and its instructions are steps against the task's time.
/// </summary>
internal sealed class RegExpMachine
{
    private enum Op : byte
    {
        Character,
        Set,
        Assert,
        Backreference,
        Save,
        Zero,
        LoopTest,
        LoopEnter,
        LoopNext,
        Run,
        RunBack,
        Fork,
        Jump,
        Look,
        LookEnd,
        NotLook,
        NotLookEnd,
        Fail,
        Match,
    }

    // What A, B, C and D are is said where each is made. Back: matches the text before the position, as in a lookbehind.
    private readonly record struct Instruction(
        Op Op,
        int A = 0,
        int B = 0,
        int C = 0,
        int D = 0,
        bool Back = false,
        CharacterSet? Set = null
    );

    // A place to go back to (Tag is its instruction, Value the position), or a register's value from before it was
    // written (Tag is ~register).
    private readonly record struct Entry(int Tag, int Value);

    private const int EntryBytes = 8;
    private const int FirstEntries = 32;
    private const int KeptEntries = 4096;
    private const int InstructionBytes = 40;
    private const int StepsPerCount = 1024;

    private readonly Dictionary<int, CharacterSet> _letters = [];
    private CharacterSet? _any;
    private CharacterSet? _anyInLine;
    private readonly List<Instruction> _instructions = [];
    private readonly Instruction[] _code;
    private readonly bool _unicode;
    private readonly int _groups;

    // Two for each group, its start and its end, -1 when unset; then what the loops and lookarounds keep.
    private readonly int[] _registers;
    private int _registerCount;
    private Entry[] _entries = new Entry[FirstEntries];
    private int _count;

    public RegExpMachine(RegExpTranslator pattern)
    {
        _unicode = pattern.Unicode;
        _groups = pattern.GroupCount;
        _registerCount = 2 * (_groups + 1);
        Compile(pattern.Tree, back: false);
        Add(new Instruction(Op.Match));
        Count(
            (long)InstructionBytes * _instructions.Count
                + sizeof(int) * (long)_registerCount
                + EntryBytes * KeptEntries
                + 4 * Heap.HeaderBytes
        );
        _code = [.. _instructions];
        _instructions.Clear();
        _instructions.TrimExcess();
        _registers = new int[_registerCount];
    }

    /// <summary>What the machine holds between matches.</summary>
    public long Bytes { get; private set; }

    private void Count(long bytes)
    {
        Bytes += bytes;
        Heap.Allocate(bytes);
    }

    // The instructions.

    private int Add(Instruction instruction)
    {
        _instructions.Add(instruction);
        return _instructions.Count - 1;
    }

    private void SetTarget(int instruction, Func<Instruction, int, Instruction> with) =>
        _instructions[instruction] = with(_instructions[instruction], _instructions.Count);

    private void Compile(Node node, bool back)
    {
        CheckStack();
        switch (node)
        {
            case Sequence sequence:
                for (int i = 0; i < sequence.Items.Count; i++)
                    Compile(sequence.Items[back ? sequence.Items.Count - 1 - i : i], back);
                break;
            case Alternation alternation:
                CompileAlternation(alternation, back);
                break;
            case Group { Prefix: "?=" or "?!" or "?<=" or "?<!" } group:
                CompileLookaround(group);
                break;
            case Group { Index: > 0 } group:
                Add(new Instruction(Op.Save, 2 * group.Index + (back ? 1 : 0)));
                Compile(group.Body, back);
                Add(new Instruction(Op.Save, 2 * group.Index + (back ? 0 : 1)));
                break;
            case Group group:
                Compile(group.Body, back);
                break;
            case Quantified quantified:
                CompileQuantified(quantified, back);
                break;
            case Assertion assertion:
                // B = whether letters match their other cases, as for a backreference.
                Add(new Instruction(Op.Assert, (int)assertion.Kind, assertion.Fold ? 1 : 0));
                break;
            case Backreference reference:
                Add(new Instruction(Op.Backreference, reference.Index, reference.Fold ? 1 : 0, Back: back));
                break;
            default:
                Add(One(node, back));
                break;
        }
    }

    // A = the character, or Set.
    private Instruction One(Node node, bool back)
    {
        if (node is Character character)
        {
            int codePoint = character.CodePoint;
            if (!character.Fold || RegExpCase.Matching(codePoint, _unicode) is null)
                return new Instruction(Op.Character, codePoint, Back: back);
            if (!_letters.TryGetValue(codePoint, out CharacterSet? letter))
                _letters[codePoint] = letter = Counted(node);
            return new Instruction(Op.Set, Back: back, Set: letter);
        }
        // Every `.` of a pattern is the same, by its `s` flag.
        CharacterSet set = node switch
        {
            AnyCharacter { All: true } => _any ??= Counted(node),
            AnyCharacter => _anyInLine ??= Counted(node),
            _ => Counted(node),
        };
        return new Instruction(Op.Set, Back: back, Set: set);
    }

    private CharacterSet Counted(Node node)
    {
        var set = new CharacterSet(node, node.Fold, _unicode);
        Count(set.Bytes);
        return set;
    }

    // Fork: A = the next branch, gone back to. Jump: A = the end.
    private void CompileAlternation(Alternation alternation, bool back)
    {
        var ends = new List<int>();
        for (int i = 0; i < alternation.Branches.Count; i++)
        {
            bool last = i == alternation.Branches.Count - 1;
            int fork = last ? -1 : Add(new Instruction(Op.Fork));
            Compile(alternation.Branches[i], back);
            if (last)
                break;
            ends.Add(Add(new Instruction(Op.Jump)));
            SetTarget(fork, static (instruction, target) => instruction with { A = target });
        }
        foreach (int end in ends)
            SetTarget(end, static (instruction, target) => instruction with { A = target });
    }

    // A = the register of the entries' count at the start, B = that of the position there, C = where a negative one goes
    // on when its body fails.
    private void CompileLookaround(Group group)
    {
        bool negative = group.Prefix is "?!" or "?<!";
        int mark = _registerCount++;
        int position = _registerCount++;
        int look = Add(new Instruction(negative ? Op.NotLook : Op.Look, mark, position));
        Compile(group.Body, back: group.Prefix is "?<=" or "?<!");
        Add(new Instruction(negative ? Op.NotLookEnd : Op.LookEnd, mark, position));
        SetTarget(look, static (instruction, target) => instruction with { C = target });
    }

    private void CompileQuantified(Quantified quantified, bool back)
    {
        bool matchesEmpty = MatchesEmpty(quantified.Atom);
        // A count past the longest string is never met by an atom that takes a character.
        if (quantified.Min > Realm.MaxStringLength && !matchesEmpty)
        {
            Add(new Instruction(Op.Fail));
            return;
        }
        int max = quantified.Max > Realm.MaxStringLength ? -1 : quantified.Max;
        if (max == 0)
            return;
        if (!back && quantified.Greedy && quantified.Atom is Character or CharacterClass or AnyCharacter)
        {
            // Run: A = the register of the position nothing is given back before, B = the minimum, C = the maximum,
            // D = the character. RunBack gives one character back.
            int least = _registerCount++;
            Instruction one = One(quantified.Atom, back);
            Add(new Instruction(Op.Run, least, quantified.Min, max, one.A, Set: one.Set));
            Add(new Instruction(Op.RunBack, least));
            return;
        }
        // LoopTest: A = the register of the iterations made, B = the minimum, C = the maximum, D = the end, Back = lazy.
        // LoopEnter: A = the register of the iteration's start or -1, B and C = the registers of its groups.
        // LoopNext: A and B = those of LoopTest and LoopEnter, C = the minimum, D = LoopTest's place, Back = no maximum,
        // so iterations past the minimum need no count.
        int made = _registerCount++;
        int start = matchesEmpty ? _registerCount++ : -1;
        Add(new Instruction(Op.Zero, made));
        int test = Add(new Instruction(Op.LoopTest, made, quantified.Min, max, Back: !quantified.Greedy));
        Add(new Instruction(Op.LoopEnter, start, 2 * quantified.FirstGroup, 2 * quantified.LastGroup + 1));
        Compile(quantified.Atom, back);
        Add(new Instruction(Op.LoopNext, made, start, quantified.Min, test, Back: max < 0));
        SetTarget(test, static (instruction, target) => instruction with { D = target });
    }

    // The match.

    /// <summary>
    /// The first match at or after a place: the start and end of the whole and of each group, -1 for a group that did
    /// not take part, or null.
    /// </summary>
    public int[]? Match(string text, int start, bool sticky)
    {
        Array.Fill(_registers, -1);
        _count = 0;
        int steps = StepsPerCount - (_registers.Length >> 5);
        int[]? bounds = null;
        for (int at = start; at <= text.Length && bounds is null; at++)
        {
            // Under `u`, a match never starts between the two halves of a pair.
            int end = _unicode && SplitsPair(text, at) ? -1 : Run(text, at, ref steps);
            if (end >= 0)
                bounds = Bounds(at, end);
            if (sticky)
                break;
        }
        Heap.Step(StepsPerCount - steps);
        if (_entries.Length > KeptEntries)
            _entries = new Entry[FirstEntries];
        return bounds;
    }

    private int[] Bounds(int start, int end)
    {
        int[] bounds = _registers.AsSpan(0, 2 * (_groups + 1)).ToArray();
        (bounds[0], bounds[1]) = (start, end);
        return bounds;
    }

    private static bool SplitsPair(string text, int at) =>
        at > 0 && at < text.Length && char.IsLowSurrogate(text[at]) && char.IsHighSurrogate(text[at - 1]);

    // The end of a match that starts at a place, or -1.
    private int Run(string text, int position, ref int steps)
    {
        int next = 0;
        while (true)
        {
            if (--steps <= 0)
            {
                Heap.Step(StepsPerCount - steps);
                steps = StepsPerCount;
            }
            ref readonly Instruction instruction = ref _code[next++];
            bool matched = true;
            switch (instruction.Op)
            {
                case Op.Character:
                    matched = Read(text, ref position, instruction.Back) == instruction.A;
                    break;
                case Op.Set:
                    matched = Read(text, ref position, instruction.Back) is >= 0 and int read && instruction.Set!.Contains(read);
                    break;
                case Op.Assert:
                    matched = Holds((AssertionKind)instruction.A, text, position, instruction.B != 0);
                    break;
                case Op.Backreference:
                    matched = MatchGroup(text, ref position, instruction, ref steps);
                    break;
                case Op.Save:
                    Set(instruction.A, position);
                    break;
                case Op.Zero:
                    Set(instruction.A, 0);
                    break;
                case Op.LoopTest:
                {
                    int made = _registers[instruction.A];
                    if (made < instruction.B)
                        break;
                    if (made == instruction.C)
                        next = instruction.D;
                    else if (!instruction.Back)
                        Push(instruction.D, position);
                    else
                    {
                        Push(next, position);
                        next = instruction.D;
                    }
                    break;
                }
                case Op.LoopEnter:
                    if (instruction.A >= 0)
                        Set(instruction.A, position);
                    steps -= Math.Max(0, instruction.C - instruction.B);
                    for (int i = instruction.B; i <= instruction.C; i++)
                        Set(i, -1);
                    break;
                case Op.LoopNext:
                {
                    int made = _registers[instruction.A];
                    matched = made < instruction.C || instruction.B < 0 || _registers[instruction.B] != position;
                    if (made < instruction.C || !instruction.Back)
                        Set(instruction.A, made + 1);
                    next = instruction.D;
                    break;
                }
                case Op.Run:
                    matched = TakeRun(text, ref position, instruction, next, ref steps);
                    next++;
                    break;
                case Op.RunBack:
                    position -= _unicode && position - 2 >= _registers[instruction.A] && SplitsPair(text, position - 1) ? 2 : 1;
                    if (position > _registers[instruction.A])
                        Push(next - 1, position);
                    break;
                case Op.Fork:
                    Push(instruction.A, position);
                    break;
                case Op.Jump:
                    next = instruction.A;
                    break;
                case Op.Look or Op.NotLook:
                    Set(instruction.B, position);
                    Push(~instruction.A, _registers[instruction.A]);
                    _registers[instruction.A] = _count;
                    if (instruction.Op == Op.NotLook)
                        Push(instruction.C, position);
                    break;
                case Op.LookEnd:
                    position = _registers[instruction.B];
                    steps -= _count - _registers[instruction.A];
                    ForgetPlaces(_registers[instruction.A]);
                    break;
                case Op.NotLookEnd:
                    for (int mark = _registers[instruction.A]; _count > mark; steps--)
                        Undo();
                    matched = false;
                    break;
                case Op.Fail:
                    matched = false;
                    break;
                case Op.Match:
                    return position;
            }
            if (matched)
                continue;
            do
            {
                if (_count == 0)
                    return -1;
            } while (!Undo(ref next, ref position));
        }
    }

    // Takes the last entry back; true when it was a place to go on from.
    private bool Undo(ref int next, ref int position)
    {
        Entry entry = _entries[--_count];
        if (entry.Tag < 0)
        {
            _registers[~entry.Tag] = entry.Value;
            return false;
        }
        (next, position) = (entry.Tag, entry.Value);
        return true;
    }

    private void Undo()
    {
        int next = 0;
        int position = 0;
        Undo(ref next, ref position);
    }

    // A lookaround that matched is not gone back into, but what it wrote is still undone.
    private void ForgetPlaces(int mark)
    {
        int kept = mark;
        for (int i = mark; i < _count; i++)
        {
            if (_entries[i].Tag < 0)
                _entries[kept++] = _entries[i];
        }
        _count = kept;
    }

    private void Set(int register, int value)
    {
        int old = _registers[register];
        if (old == value)
            return;
        Push(~register, old);
        _registers[register] = value;
    }

    private void Push(int tag, int value)
    {
        if (_count == _entries.Length)
        {
            Heap.Allocate(2L * EntryBytes * _count);
            Array.Resize(ref _entries, 2 * _count);
        }
        _entries[_count++] = new Entry(tag, value);
    }

    // As many as there are, up to the maximum; then one less at a time down to the minimum.
    private bool TakeRun(string text, ref int position, in Instruction run, int back, ref int steps)
    {
        int least = position;
        int taken = 0;
        while (taken != run.C)
        {
            int at = position;
            int read = Read(text, ref at, back: false);
            if (run.Set is { } set ? read < 0 || !set.Contains(read) : read != run.D)
                break;
            position = at;
            if (++taken == run.B)
                least = position;
            if ((taken & 4095) == 0)
                Heap.Step(512);
        }
        steps -= (taken & 4095) >> 3;
        if (taken < run.B)
            return false;
        Set(run.A, least);
        if (position > least)
            Push(back, position);
        return true;
    }

    // The character after the position, or before it, moving past it; -1 at the end.
    private int Read(string text, ref int position, bool back)
    {
        if (!back)
        {
            if (position >= text.Length)
                return -1;
            char c = text[position++];
            return _unicode && SplitsPair(text, position) ? char.ConvertToUtf32(c, text[position++]) : c;
        }
        if (position == 0)
            return -1;
        char before = text[--position];
        return _unicode && SplitsPair(text, position) ? char.ConvertToUtf32(text[--position], before) : before;
    }

    private bool Holds(AssertionKind kind, string text, int position, bool fold) =>
        kind switch
        {
            AssertionKind.TextStart => position == 0,
            AssertionKind.TextEnd => position == text.Length,
            AssertionKind.LineStart => position == 0 || IsLineTerminator(text[position - 1]),
            AssertionKind.LineEnd => position == text.Length || IsLineTerminator(text[position]),
            AssertionKind.Boundary => IsWord(text, position - 1, fold) != IsWord(text, position, fold),
            _ => IsWord(text, position - 1, fold) == IsWord(text, position, fold),
        };

    public static bool IsLineTerminator(int c) => c is '\n' or '\r' or '\u2028' or '\u2029';

    private bool IsWord(string text, int index, bool fold) =>
        (uint)index < (uint)text.Length
        && (
            char.IsAsciiLetterOrDigit(text[index])
            || text[index] == '_'
            || (_unicode && fold && text[index] is '\u017F' or '\u212A')
        );

    // The text a group matched; nothing for one that did not take part.
    private bool MatchGroup(string text, ref int position, in Instruction reference, ref int steps)
    {
        int start = _registers[2 * reference.A];
        int end = _registers[2 * reference.A + 1];
        if (start < 0 || end < 0)
            return true;
        int length = end - start;
        int from = reference.Back ? position - length : position;
        if (from < 0 || from + length > text.Length)
            return false;
        if (reference.B == 0)
        {
            steps -= length >> 4;
            if (!text.AsSpan(start, length).SequenceEqual(text.AsSpan(from, length)))
                return false;
        }
        else
        {
            for (int read = start, at = from; read < end; )
            {
                if (((read - start) & 1023) == 1023)
                    Heap.Step(1024);
                if (!RegExpCase.Matches(Read(text, ref read, back: false), Read(text, ref at, back: false), _unicode))
                    return false;
            }
        }
        position = reference.Back ? from : from + length;
        return !(_unicode && (SplitsPair(text, from) || SplitsPair(text, from + length)));
    }

    /// <summary>The code points one character of the pattern matches: a class, `.`, or a letter under `i`.</summary>
    private sealed class CharacterSet
    {
        private readonly (int Low, int High)[] _ranges = [];
        private readonly uint _categories;
        private readonly CharacterSet[] _excluded = [];
        private readonly bool _negated;
        private readonly bool _ignoreCase;
        private readonly bool _unicode;

        // Whether each character below 128 is a member, asked first.
        private readonly bool[] _ascii = new bool[128];

        public CharacterSet(Node node, bool ignoreCase, bool unicode)
        {
            (_ignoreCase, _unicode) = (ignoreCase, unicode);
            switch (node)
            {
                case Character character:
                    _ranges = [(character.CodePoint, character.CodePoint)];
                    break;
                case AnyCharacter any:
                    _negated = true;
                    if (!any.All)
                        _ranges = [('\n', '\n'), ('\r', '\r'), ('\u2028', '\u2029')];
                    break;
                case CharacterClass set:
                    _negated = set.Negated;
                    _ranges = [.. set.Ranges];
                    _excluded = [.. set.Excluded.Select(excluded => new CharacterSet(excluded, ignoreCase: false, unicode))];
                    foreach (string name in set.Categories)
                    {
                        for (UnicodeCategory category = 0; category <= UnicodeCategory.OtherNotAssigned; category++)
                        {
                            if (IsIn(category, name))
                                _categories |= 1u << (int)category;
                        }
                    }
                    break;
            }
            Bytes = 2 * Heap.ObjectBytes + _ascii.Length + 8L * _ranges.Length + _excluded.Sum(excluded => excluded.Bytes);
            for (int c = 0; c < _ascii.Length; c++)
                _ascii[c] = Has(c);
        }

        public long Bytes { get; }

        public bool Contains(int codePoint) => codePoint < _ascii.Length ? _ascii[codePoint] : Has(codePoint);

        private bool Has(int codePoint)
        {
            // Loops and no delegates: this runs for each character matched and 128 times for each set of a pattern.
            bool has = Lists(codePoint);
            if (!has && _ignoreCase && RegExpCase.Matching(codePoint, _unicode) is { } letters)
            {
                foreach (int letter in letters)
                    has |= Lists(letter);
            }
            return has != _negated;
        }

        private bool Lists(int codePoint)
        {
            int low = 0;
            int high = _ranges.Length - 1;
            while (low <= high)
            {
                int middle = (low + high) >> 1;
                if (codePoint < _ranges[middle].Low)
                    high = middle - 1;
                else if (codePoint > _ranges[middle].High)
                    low = middle + 1;
                else
                    return true;
            }
            if (_categories != 0 && (_categories >> (int)CharUnicodeInfo.GetUnicodeCategory(codePoint) & 1) != 0)
                return true;
            foreach (CharacterSet excluded in _excluded)
            {
                if (!excluded.Contains(codePoint))
                    return true;
            }
            return false;
        }
    }
}

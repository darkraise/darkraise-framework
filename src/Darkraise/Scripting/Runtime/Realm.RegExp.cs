using System.Text;
using System.Text.RegularExpressions;

namespace Darkraise.Scripting.Runtime;

// RegExp, its prototype and the string iterator of matchAll.
internal sealed partial class Realm
{
    private const int ProgramCacheSize = 64;

    private readonly Dictionary<(string Source, string Flags), RegExpProgram> _programs = [];
    private JsObject? _regExpPrototype;
    private JsObject? _regExpStringIteratorPrototype;
    private NativeFunction? _regExpConstructor;
    private NativeFunction? _regExpExec;

    public JsSymbol SymbolMatch { get; } = new("Symbol.match");

    public JsSymbol SymbolMatchAll { get; } = new("Symbol.matchAll");

    public JsSymbol SymbolReplace { get; } = new("Symbol.replace");

    public JsSymbol SymbolSearch { get; } = new("Symbol.search");

    public JsSymbol SymbolSplit { get; } = new("Symbol.split");

    private void TraceRegExps(HeapTracer tracer)
    {
        tracer.Visit(_regExpPrototype);
        tracer.Visit(_regExpStringIteratorPrototype);
        tracer.Visit(_regExpConstructor);
        tracer.Visit(_regExpExec);
        foreach (RegExpProgram program in _programs.Values)
            tracer.Visit(program);
    }

    private void AddRegExp()
    {
        _regExpPrototype = new JsObject(ObjectPrototype);
        _regExpStringIteratorPrototype = new JsObject(IteratorPrototype);
        AddIteratorPrototype(_regExpStringIteratorPrototype, "RegExp String Iterator");
        _regExpConstructor = Constructor(
            "RegExp",
            2,
            _regExpPrototype,
            static (realm, _, arguments) => realm.ConstructRegExp(arguments, null),
            static (realm, arguments, newTarget) => realm.ConstructRegExp(arguments, newTarget)
        );
        Accessor(_regExpConstructor, SymbolSpecies, "[Symbol.species]", static (_, self, _) => self);

        JsObject prototype = _regExpPrototype;
        _regExpExec = Method(
            prototype,
            "exec",
            1,
            static (realm, self, arguments) =>
                realm.BuiltinExec(ThisRegExp(self, "exec"), Operations.ToString(realm, Argument(arguments, 0)))
        );
        Accessor(prototype, "dotAll", "dotAll", static (realm, self, _) => FlagOf(realm, self, 's', "dotAll"));
        Accessor(prototype, "flags", "flags", static (_, self, _) => FlagsOf(self));
        Accessor(prototype, "global", "global", static (realm, self, _) => FlagOf(realm, self, 'g', "global"));
        Accessor(prototype, "hasIndices", "hasIndices", static (realm, self, _) => FlagOf(realm, self, 'd', "hasIndices"));
        Accessor(prototype, "ignoreCase", "ignoreCase", static (realm, self, _) => FlagOf(realm, self, 'i', "ignoreCase"));
        Accessor(prototype, "multiline", "multiline", static (realm, self, _) => FlagOf(realm, self, 'm', "multiline"));
        Accessor(
            prototype,
            "source",
            "source",
            static (realm, self, _) =>
                self.ObjectOrNull is JsRegExp regExp ? EscapeSource(regExp.Source)
                : self.ObjectOrNull == realm._regExpPrototype ? "(?:)"
                : throw JsException.Type("RegExp.prototype.source getter called on non-RegExp object")
        );
        Accessor(prototype, "sticky", "sticky", static (realm, self, _) => FlagOf(realm, self, 'y', "sticky"));
        Method(
            prototype,
            "test",
            1,
            static (realm, self, arguments) =>
                !realm.RegExpExec(ThisObject(self, "test"), Operations.ToString(realm, Argument(arguments, 0))).IsNull
        );
        Method(
            prototype,
            "toString",
            0,
            static (realm, self, _) =>
            {
                JsObject obj = ThisObject(self, "toString");
                string source = Operations.ToString(realm, obj.Get("source", self));
                string flags = Operations.ToString(realm, obj.Get("flags", self));
                return Allocated($"/{source}/{flags}");
            }
        );
        Accessor(prototype, "unicode", "unicode", static (realm, self, _) => FlagOf(realm, self, 'u', "unicode"));
        Accessor(prototype, "unicodeSets", "unicodeSets", static (realm, self, _) => FlagOf(realm, self, 'v', "unicodeSets"));
        Method(
            prototype,
            SymbolMatch,
            "[Symbol.match]",
            1,
            static (realm, self, arguments) =>
                realm.SymbolMatchOf(ThisObject(self, "@@match"), Operations.ToString(realm, Argument(arguments, 0)))
        );
        Method(
            prototype,
            SymbolMatchAll,
            "[Symbol.matchAll]",
            1,
            static (realm, self, arguments) =>
                realm.SymbolMatchAllOf(ThisObject(self, "@@matchAll"), Operations.ToString(realm, Argument(arguments, 0)))
        );
        Method(
            prototype,
            SymbolReplace,
            "[Symbol.replace]",
            2,
            static (realm, self, arguments) =>
                realm.SymbolReplaceOf(
                    ThisObject(self, "@@replace"),
                    Operations.ToString(realm, Argument(arguments, 0)),
                    Argument(arguments, 1)
                )
        );
        Method(
            prototype,
            SymbolSearch,
            "[Symbol.search]",
            1,
            static (realm, self, arguments) =>
                realm.SymbolSearchOf(ThisObject(self, "@@search"), Operations.ToString(realm, Argument(arguments, 0)))
        );
        Method(
            prototype,
            SymbolSplit,
            "[Symbol.split]",
            2,
            static (realm, self, arguments) =>
                realm.SymbolSplitOf(
                    ThisObject(self, "@@split"),
                    Operations.ToString(realm, Argument(arguments, 0)),
                    Argument(arguments, 1)
                )
        );
    }

    private static JsRegExp ThisRegExp(JsValue self, string method) =>
        self.ObjectOrNull as JsRegExp
        ?? throw JsException.Type(
            $"Method RegExp.prototype.{method} called on incompatible receiver {Operations.DescribeTyped(self)}"
        );

    private static JsObject ThisObject(JsValue self, string method) =>
        self.ObjectOrNull
        ?? throw JsException.Type(
            $"Method RegExp.prototype.{method} called on incompatible receiver {Operations.DescribeTyped(self)}"
        );

    private static JsValue FlagOf(Realm realm, JsValue self, char flag, string name)
    {
        if (self.ObjectOrNull is JsRegExp regExp)
            return regExp.Flags.Contains(flag);
        if (self.ObjectOrNull == realm._regExpPrototype)
            return JsValue.Undefined;
        throw JsException.Type($"RegExp.prototype.{name} getter called on non-RegExp object");
    }

    // The flags getter reads each flag through its own getter, in this order.
    private static JsValue FlagsOf(JsValue self)
    {
        if (self.ObjectOrNull is not { } obj)
            throw JsException.Type($"RegExp.prototype.flags getter called on non-object {Operations.DescribeTyped(self)}");
        var flags = new StringBuilder();
        foreach ((string name, char flag) in s_flagGetters)
        {
            if (Operations.ToBoolean(obj.Get(name, self)))
                flags.Append(flag);
        }
        return flags.ToString();
    }

    private static readonly (string Name, char Flag)[] s_flagGetters =
    [
        ("hasIndices", 'd'),
        ("global", 'g'),
        ("ignoreCase", 'i'),
        ("multiline", 'm'),
        ("dotAll", 's'),
        ("unicode", 'u'),
        ("unicodeSets", 'v'),
        ("sticky", 'y'),
    ];

    // EscapeRegExpPattern: the source as a literal could hold it.
    private static JsValue EscapeSource(string source)
    {
        if (source.Length == 0)
            return "(?:)";
        StringBuilder? escaped = null;
        bool inClass = false;
        for (int i = 0; i < source.Length; i++)
        {
            char c = source[i];
            string? replacement = c switch
            {
                '/' when !inClass && (i == 0 || source[i - 1] != '\\') => "\\/",
                '\n' => "\\n",
                '\r' => "\\r",
                '\u2028' => "\\u2028",
                '\u2029' => "\\u2029",
                _ => null,
            };
            if (c == '\\' && i + 1 < source.Length)
            {
                escaped?.Append(c).Append(source[i + 1]);
                i++;
                continue;
            }
            if (c == '[')
                inClass = true;
            else if (c == ']')
                inClass = false;
            if (replacement is null)
            {
                escaped?.Append(c);
                continue;
            }
            escaped ??= new StringBuilder(source, 0, i, source.Length + 8);
            escaped.Append(replacement);
        }
        return escaped is null ? source : Allocated(escaped.ToString());
    }

    // The RegExp constructor, called (newTarget null) or constructed.
    private JsValue ConstructRegExp(ReadOnlySpan<JsValue> arguments, JsObject? newTarget)
    {
        JsValue pattern = Argument(arguments, 0);
        JsValue flags = Argument(arguments, 1);
        bool patternIsRegExp = IsRegExp(pattern);
        if (newTarget is null)
        {
            newTarget = _regExpConstructor!;
            if (patternIsRegExp && flags.IsUndefined && pattern.AsObject.Get("constructor").ObjectOrNull == newTarget)
                return pattern;
        }
        JsValue source;
        if (pattern.ObjectOrNull is JsRegExp regExp)
        {
            source = regExp.Source;
            if (flags.IsUndefined)
                flags = regExp.Flags;
        }
        else if (patternIsRegExp)
        {
            source = pattern.AsObject.Get("source");
            if (flags.IsUndefined)
                flags = pattern.AsObject.Get("flags");
        }
        else
            source = pattern;
        JsObject prototype = PrototypeFor(newTarget, _regExpPrototype!);
        return CreateRegExp(
                prototype,
                source.IsUndefined ? "" : Operations.ToString(this, source),
                flags.IsUndefined ? "" : Operations.ToString(this, flags)
            )
            .AsValue();
    }

    public JsRegExp CreateRegExp(string source, string flags) => CreateRegExp(_regExpPrototype!, source, flags);

    private JsRegExp CreateRegExp(JsObject prototype, string source, string flags)
    {
        RegExpProgram program = ProgramFor(source, flags);
        var regExp = new JsRegExp(prototype, program);
        // RegExpInitialize sets lastIndex, which a subclass's prototype could have made read-only only on itself.
        regExp.Add("lastIndex", 0, PropertyFlags.Writable);
        return regExp;
    }

    private RegExpProgram ProgramFor(string source, string flags)
    {
        // Looking the source up hashes all of it.
        Heap.StepText(source.Length);
        if (_programs.TryGetValue((source, flags), out RegExpProgram? program))
            return program;
        program = RegExpProgram.Create(source, flags);
        if (_programs.Count >= ProgramCacheSize)
            _programs.Clear();
        _programs[(source, flags)] = program;
        return program;
    }

    // Checked when a script is compiled: a literal's pattern is an early error. Nothing is built here, outside any task:
    // a pattern too large to translate, or one .NET refuses, is a SyntaxError where it is first evaluated.
    public static string? CheckPattern(string source, string flags)
    {
        try
        {
            RegExpProgram.CheckSyntax(source, flags);
            return null;
        }
        catch (JsException e)
        {
            return e.Message;
        }
    }

    public bool IsRegExp(JsValue value)
    {
        if (value.ObjectOrNull is not { } obj)
            return false;
        JsValue matcher = obj.Get(SymbolMatch, value);
        return matcher.IsUndefined ? obj is JsRegExp : Operations.ToBoolean(matcher);
    }

    // RegExpExec: a script's exec when there is one, else the built-in.
    private JsValue RegExpExec(JsObject regExp, string text)
    {
        JsValue exec = regExp.Get("exec", regExp.AsValue());
        if (exec.ObjectOrNull is JsFunction function && function != _regExpExec)
        {
            JsValue result = function.Call(regExp.AsValue(), [text]);
            if (!result.IsObject && !result.IsNull)
                throw JsException.Type($"{Operations.DescribeTyped(result)} is not an object or null");
            return result;
        }
        if (regExp is not JsRegExp builtin)
            throw JsException.Type(
                $"Method RegExp.prototype.exec called on incompatible receiver {Operations.DescribeTyped(regExp.AsValue())}"
            );
        return BuiltinExec(builtin, text);
    }

    // RegExpBuiltinExec.
    private JsValue BuiltinExec(JsRegExp regExp, string text)
    {
        JsValue self = regExp.AsValue();
        double lastIndex = ToLength(Operations.ToNumber(this, regExp.Get("lastIndex", self)));
        bool advancing = regExp.Program.Global || regExp.Program.Sticky;
        if (!advancing)
            lastIndex = 0;
        if (lastIndex > text.Length)
        {
            if (advancing)
                Operations.SetValue(this, self, "lastIndex", 0, strict: true);
            return JsValue.Null;
        }
        // Inside a surrogate pair, a unicode pattern starts at the pair.
        if (
            regExp.Program.Unicode
            && lastIndex > 0
            && lastIndex < text.Length
            && char.IsSurrogatePair(text[(int)lastIndex - 1], text[(int)lastIndex])
        )
            lastIndex--;
        if (Run(regExp.Program, text, (int)lastIndex, sticky: regExp.Program.Sticky) is not { } match)
        {
            if (advancing)
                Operations.SetValue(this, self, "lastIndex", 0, strict: true);
            return JsValue.Null;
        }
        if (advancing)
            Operations.SetValue(this, self, "lastIndex", match[1], strict: true);
        return MatchArray(regExp.Program, match, text);
    }

    // `bounds`: the start and end of the match and of each group, as RegExpProgram gives them.
    private JsValue MatchArray(RegExpProgram program, int[] bounds, string text)
    {
        int count = program.GroupCount + 1;
        Heap.Allocate((long)count * (Heap.ValueBytes + Heap.HeaderBytes));
        var elements = new JsValue[count];
        for (int i = 0; i < count; i++)
            elements[i] = GroupText(bounds, i, text);
        var array = new JsArray(ArrayPrototype, elements);
        array.CreateDataProperty("index", bounds[0]);
        array.CreateDataProperty("input", text);
        array.CreateDataProperty("groups", NamedGroups(program, elements));
        if (program.HasIndices)
        {
            Heap.Allocate((long)count * Heap.ValueBytes);
            var places = new JsValue[count];
            for (int i = 0; i < count; i++)
            {
                places[i] =
                    bounds[2 * i] < 0
                        ? JsValue.Undefined
                        : new JsArray(ArrayPrototype, [bounds[2 * i], bounds[2 * i + 1]]).AsValue();
            }
            var indices = new JsArray(ArrayPrototype, places);
            indices.CreateDataProperty("groups", NamedGroups(program, places));
            array.CreateDataProperty("indices", indices.AsValue());
        }
        return array.AsValue();
    }

    private static JsValue NamedGroups(RegExpProgram program, JsValue[] elements)
    {
        if (!program.HasNames)
            return JsValue.Undefined;
        var named = new JsObject(null);
        for (int i = 1; i < elements.Length; i++)
        {
            // Of the groups of one name, at most one took part.
            if (program.Names[i - 1] is { } name && !(elements[i].IsUndefined && named.HasOwnProperty(name)))
                named.CreateDataProperty(name, elements[i]);
        }
        return named.AsValue();
    }

    // Each group's value is a new string, and a group inside a lookaround can be longer than the match.
    private static JsValue GroupText(int[] bounds, int group, string text)
    {
        int start = bounds[2 * group];
        return start < 0 ? JsValue.Undefined : Allocated(text[start..bounds[2 * group + 1]]);
    }

    // One match, held to the task's time left.
    private int[]? Run(RegExpProgram program, string text, int start, bool sticky)
    {
        TimeSpan left = Interpreter.Deadline == TimeSpan.MaxValue ? Timeout.InfiniteTimeSpan : Interpreter.Deadline - Clock();
        if (left != Timeout.InfiniteTimeSpan && left <= TimeSpan.Zero)
            throw Interpreter.TimedOut();
        try
        {
            return program.Match(text, start, sticky, left);
        }
        catch (RegexMatchTimeoutException)
        {
            throw Interpreter.TimedOut();
        }
    }

    private static double ToLength(double value) => Math.Clamp(Operations.ToIntegerOrInfinity(value), 0, 9007199254740991);

    private static int AdvanceIndex(string text, int index, bool unicode) =>
        unicode && index + 1 < text.Length && char.IsHighSurrogate(text[index]) && char.IsLowSurrogate(text[index + 1])
            ? index + 2
            : index + 1;

    private void AdvanceLastIndex(JsObject regExp, string text, bool unicode)
    {
        double index = ToLength(Operations.ToNumber(this, regExp.Get("lastIndex", regExp.AsValue())));
        double next = index >= text.Length ? index + 1 : AdvanceIndex(text, (int)index, unicode);
        Operations.SetValue(this, regExp.AsValue(), "lastIndex", next, strict: true);
    }

    private string FlagsText(JsObject regExp) => Operations.ToString(this, regExp.Get("flags", regExp.AsValue()));

    private JsValue SymbolMatchOf(JsObject regExp, string text)
    {
        string flags = FlagsText(regExp);
        if (!flags.Contains('g'))
            return RegExpExec(regExp, text);
        bool unicode = flags.Contains('u') || flags.Contains('v');
        Operations.SetValue(this, regExp.AsValue(), "lastIndex", 0, strict: true);
        var matches = new JsArray(ArrayPrototype);
        while (true)
        {
            Heap.Step();
            JsValue result = RegExpExec(regExp, text);
            if (result.IsNull)
                return matches.Length == 0 ? JsValue.Null : matches.AsValue();
            JsValue matched = Operations.ToStringValue(this, result.AsObject.Get("0", result));
            matches.Append(matched);
            if (matched.StringLength == 0)
                AdvanceLastIndex(regExp, text, unicode);
        }
    }

    private JsValue SymbolMatchAllOf(JsObject regExp, string text)
    {
        var constructor = (JsFunction)SpeciesConstructor(regExp, _regExpConstructor!);
        string flags = FlagsText(regExp);
        JsValue matcher = constructor.Construct([regExp.AsValue(), flags], constructor);
        double lastIndex = ToLength(Operations.ToNumber(this, regExp.Get("lastIndex", regExp.AsValue())));
        Operations.SetValue(this, matcher, "lastIndex", lastIndex, strict: true);
        return new RegExpStringIterator(
            _regExpStringIteratorPrototype!,
            matcher.AsObject,
            text,
            flags.Contains('g'),
            flags.Contains('u') || flags.Contains('v')
        ).AsValue();
    }

    // The next match of matchAll's iterator.
    public bool NextMatch(RegExpStringIterator iterator, out JsValue value)
    {
        value = RegExpExec(iterator.Matcher, iterator.Text);
        if (value.IsNull)
        {
            value = JsValue.Undefined;
            return false;
        }
        if (!iterator.Global)
        {
            iterator.Done = true;
            return true;
        }
        if (Operations.ToString(this, value.AsObject.Get("0", value)).Length == 0)
            AdvanceLastIndex(iterator.Matcher, iterator.Text, iterator.Unicode);
        return true;
    }

    private JsValue SymbolSearchOf(JsObject regExp, string text)
    {
        JsValue self = regExp.AsValue();
        JsValue previous = regExp.Get("lastIndex", self);
        if (!Operations.SameValue(previous, 0))
            Operations.SetValue(this, self, "lastIndex", 0, strict: true);
        JsValue result = RegExpExec(regExp, text);
        if (!Operations.SameValue(regExp.Get("lastIndex", self), previous))
            Operations.SetValue(this, self, "lastIndex", previous, strict: true);
        return result.IsNull ? -1 : result.AsObject.Get("index", result);
    }

    private JsValue SymbolReplaceOf(JsObject regExp, string text, JsValue replaceValue)
    {
        var replacer = replaceValue.ObjectOrNull as JsFunction;
        string? template = replacer is null ? Operations.ToString(this, replaceValue) : null;
        string flags = FlagsText(regExp);
        bool global = flags.Contains('g');
        bool unicode = flags.Contains('u') || flags.Contains('v');
        if (global)
            Operations.SetValue(this, regExp.AsValue(), "lastIndex", 0, strict: true);
        var results = new List<JsObject>();
        while (true)
        {
            Heap.Step();
            JsValue result = RegExpExec(regExp, text);
            if (result.IsNull)
                break;
            Heap.Allocate(IntPtr.Size);
            results.Add(result.AsObject);
            if (!global)
                break;
            if (Operations.ToString(this, result.AsObject.Get("0", result)).Length == 0)
                AdvanceLastIndex(regExp, text, unicode);
        }
        var output = new StringBuilder();
        int next = 0;
        foreach (JsObject result in results)
        {
            JsValue self = result.AsValue();
            long captureCount = Math.Max(Operations.LengthOf(this, result) - 1, 0);
            string matched = Operations.ToString(this, result.Get("0", self));
            int position = (int)
                Math.Clamp(Operations.ToIntegerOrInfinity(Operations.ToNumber(this, result.Get("index", self))), 0, text.Length);
            Heap.Allocate(captureCount * Heap.ValueBytes);
            var captures = new JsValue[captureCount];
            for (int i = 0; i < captureCount; i++)
            {
                Heap.Step();
                JsValue capture = result.Get(NumberFormatter.ToString((uint)(i + 1)), self);
                captures[i] = capture.IsUndefined ? capture : Operations.ToStringValue(this, capture);
            }
            JsValue groups = result.Get("groups", self);
            string replacement;
            if (replacer is not null)
            {
                var call = new List<JsValue>(captures.Length + 4) { matched };
                call.AddRange(captures);
                call.Add(position);
                call.Add(text);
                if (!groups.IsUndefined)
                    call.Add(groups);
                replacement = Operations.ToString(this, replacer.Call(JsValue.Undefined, call.ToArray()));
            }
            else
            {
                var piece = new StringBuilder();
                SubstituteCaptures(
                    piece,
                    text,
                    matched,
                    position,
                    captures,
                    groups.IsUndefined ? null : Operations.ToObject(this, groups),
                    template!
                );
                replacement = piece.ToString();
            }
            if (position >= next)
            {
                Append(output, text.AsSpan(next, position - next));
                Append(output, replacement);
                next = Math.Min(position + matched.Length, text.Length);
            }
        }
        if (next == 0 && results.Count == 0)
            return text;
        Append(output, text.AsSpan(next));
        Heap.Allocate(Heap.HeaderBytes);
        return output.ToString();
    }

    // GetSubstitution: $$, $&, $`, $', $n and $nn of the captures, and $<name> of the named groups.
    private void SubstituteCaptures(
        StringBuilder result,
        string text,
        string matched,
        int position,
        JsValue[] captures,
        JsObject? groups,
        string template
    )
    {
        Heap.StepText(template.Length);
        int literal = 0;
        for (int i = 0; i + 1 < template.Length; i++)
        {
            if (template[i] != '$')
                continue;
            char next = template[i + 1];
            ReadOnlySpan<char> piece;
            int length = 2;
            switch (next)
            {
                case '$':
                    piece = "$";
                    break;
                case '&':
                    piece = matched;
                    break;
                case '`':
                    piece = text.AsSpan(0, position);
                    break;
                case '\'':
                    piece = text.AsSpan(Math.Min(position + matched.Length, text.Length));
                    break;
                case >= '0' and <= '9':
                {
                    int index = next - '0';
                    if (
                        i + 2 < template.Length
                        && char.IsAsciiDigit(template[i + 2])
                        && index * 10 + (template[i + 2] - '0') is int two
                        && two >= 1
                        && two <= captures.Length
                    )
                    {
                        index = two;
                        length = 3;
                    }
                    if (index < 1 || index > captures.Length)
                        continue;
                    JsValue capture = captures[index - 1];
                    piece = capture.IsUndefined ? "" : capture.AsStringUnchecked;
                    break;
                }
                case '<' when groups is not null:
                {
                    int end = template.IndexOf('>', i + 2);
                    if (end < 0)
                        continue;
                    JsValue capture = groups.Get(template[(i + 2)..end]);
                    piece = capture.IsUndefined ? "" : Operations.ToString(this, capture);
                    length = end - i + 1;
                    break;
                }
                default:
                    continue;
            }
            Heap.Step();
            Append(result, template.AsSpan(literal, i - literal));
            Append(result, piece);
            i += length - 1;
            literal = i + 1;
        }
        Append(result, template.AsSpan(literal));
    }

    private JsValue SymbolSplitOf(JsObject regExp, string text, JsValue limitArgument)
    {
        var constructor = (JsFunction)SpeciesConstructor(regExp, _regExpConstructor!);
        string flags = FlagsText(regExp);
        bool unicode = flags.Contains('u') || flags.Contains('v');
        string splitterFlags = flags.Contains('y') ? flags : flags + "y";
        JsValue splitterValue = constructor.Construct([regExp.AsValue(), splitterFlags], constructor);
        JsObject splitter = splitterValue.AsObject;
        var parts = new JsArray(ArrayPrototype);
        uint limit = limitArgument.IsUndefined ? uint.MaxValue : Operations.ToUint32(Operations.ToNumber(this, limitArgument));
        if (limit == 0)
            return parts.AsValue();
        // The built-in exec on a plain RegExp: one search per piece instead of a sticky attempt at each position.
        bool builtin =
            splitter is JsRegExp plain
            && splitter.Get("exec", splitterValue).ObjectOrNull == _regExpExec
            && constructor == _regExpConstructor;
        if (text.Length == 0)
        {
            if (RegExpExec(splitter, text).IsNull)
                parts.Append(text);
            return parts.AsValue();
        }
        int p = 0;
        int q = 0;
        while (q < text.Length)
        {
            Heap.Step();
            int at;
            int end;
            JsObject? match = null;
            int[]? found = null;
            if (builtin)
            {
                found = Run(((JsRegExp)splitter).Program, text, q, sticky: false);
                if (found is null || found[0] >= text.Length)
                    break;
                (at, end) = (found[0], found[1]);
            }
            else
            {
                Operations.SetValue(this, splitterValue, "lastIndex", q, strict: true);
                JsValue result = RegExpExec(splitter, text);
                if (result.IsNull)
                {
                    q = AdvanceIndex(text, q, unicode);
                    continue;
                }
                match = result.AsObject;
                at = q;
                end = (int)Math.Min(ToLength(Operations.ToNumber(this, splitter.Get("lastIndex", splitterValue))), text.Length);
            }
            if (end == p)
            {
                q = AdvanceIndex(text, at, unicode);
                continue;
            }
            parts.Append(Allocated(text[p..at]));
            if (parts.Length == limit)
                return parts.AsValue();
            p = end;
            if (found is not null)
            {
                for (int i = 1; 2 * i < found.Length; i++)
                {
                    parts.Append(GroupText(found, i, text));
                    if (parts.Length == limit)
                        return parts.AsValue();
                }
            }
            else
            {
                long captureCount = Math.Max(Operations.LengthOf(this, match!) - 1, 0);
                for (long i = 1; i <= captureCount; i++)
                {
                    Heap.Step();
                    parts.Append(match!.Get(NumberFormatter.ToString((uint)i), match.AsValue()));
                    if (parts.Length == limit)
                        return parts.AsValue();
                }
            }
            q = p;
        }
        parts.Append(Allocated(text[p..]));
        return parts.AsValue();
    }

    // String.prototype's methods that hand a pattern argument to its own method.

    // GetMethod: undefined for a nullish property, else a function.
    private JsFunction? MethodOf(JsValue target, JsSymbol symbol)
    {
        JsValue method = Operations.GetValue(this, target, symbol);
        if (method.IsNullish)
            return null;
        return method.ObjectOrNull as JsFunction
            ?? throw JsException.Type($"{Operations.DescribeTyped(method)} is not a function");
    }

    private JsValue CreateFromPattern(JsValue pattern, string flags) =>
        CreateRegExp(pattern.IsUndefined ? "" : Operations.ToString(this, pattern), flags).AsValue();

    private void AddStringPatternMethods()
    {
        Method(
            StringPrototype,
            "match",
            1,
            static (realm, self, arguments) => realm.PatternCall(self, "match", Argument(arguments, 0), realm.SymbolMatch, "")
        );
        Method(
            StringPrototype,
            "matchAll",
            1,
            static (realm, self, arguments) =>
            {
                JsValue pattern = Argument(arguments, 0);
                ThisCoercible(self, "matchAll");
                if (!pattern.IsNullish && realm.IsRegExp(pattern))
                {
                    JsValue flags = pattern.AsObject.Get("flags", pattern);
                    if (flags.IsNullish || !Operations.ToString(realm, flags).Contains('g'))
                        throw JsException.Type("String.prototype.matchAll called with a non-global RegExp argument");
                }
                return realm.PatternCall(self, "matchAll", pattern, realm.SymbolMatchAll, "g");
            }
        );
        Method(
            StringPrototype,
            "search",
            1,
            static (realm, self, arguments) => realm.PatternCall(self, "search", Argument(arguments, 0), realm.SymbolSearch, "")
        );
    }

    // match, matchAll and search: the argument's own method, or that of a RegExp made from it.
    private JsValue PatternCall(JsValue self, string name, JsValue pattern, JsSymbol symbol, string flags)
    {
        ThisCoercible(self, name);
        if (!pattern.IsNullish && MethodOf(pattern, symbol) is { } own)
            return own.Call(pattern, [self]);
        string text = Operations.ToString(this, self);
        JsValue regExp = CreateFromPattern(pattern, flags);
        JsFunction method = MethodOf(regExp, symbol) ?? throw JsException.Type($"{symbol.Description} is not a function");
        return method.Call(regExp, [text]);
    }

    // replace, replaceAll and split: the argument's own method, else null and the text's search.
    private JsValue? DelegatedCall(JsValue self, JsValue pattern, JsSymbol symbol, JsValue second)
    {
        if (pattern.IsNullish || MethodOf(pattern, symbol) is not { } own)
            return null;
        return own.Call(pattern, [self, second]);
    }
}

/// <summary>A RegExp object: its program, read from its source and flags when it was made.</summary>
internal sealed class JsRegExp : JsObject
{
    private const int ExtraBytes = 16;

    public JsRegExp(JsObject prototype, RegExpProgram program)
        : base(prototype)
    {
        Heap.Allocate(ExtraBytes);
        Program = program;
    }

    public RegExpProgram Program { get; }

    public string Source => Program.Source;

    public string Flags => Program.Flags;

    public override string Class => "RegExp";

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(ExtraBytes);
        tracer.Visit(Program);
    }
}

/// <summary>
/// A pattern ready to match: translated, with the .NET regular expressions made from it, one per match timeout (the
/// task's time left, rounded down to a power of two milliseconds, so a match never runs past the deadline and few are
/// made); or, when .NET cannot give its meaning, a <see cref="RegExpMachine"/>.
/// </summary>
internal sealed class RegExpProgram : HeapItem
{
    private const int Buckets = 32;
    private const int FixedBytes = Heap.ObjectBytes + 2 * (Heap.HeaderBytes + 8 * (Buckets + 1));

    // What one match can hold, reserved before it starts: the backtracking entries, which the regular expression
    // keeps for its next match, as many for each character of the text and once as the translation weighs them; and
    // for each capture group the positions it records, at most once an iteration (.NET measured 43 to 79 bytes a
    // character for each group on a first match, from one group to 500). A match iterates at most once for each
    // character of its text and once more, times the translation's EmptyIterations; a capture repeated inside a
    // repeated lookaround, which could do more, is refused. After a match, its captures are charged as garbage
    // (measured 11 bytes each), at least as many as its length for each group. Captures a match recorded and
    // backtracked out of are not charged: .NET's arrays keep their size, but they are garbage and bounded by the time.
    private const int BytesPerPush = 16;
    private const int GroupBytesPerCharacter = 48;
    private const int BytesPerCapture = 12;

    private readonly Matcher?[] _search = new Matcher?[Buckets + 1];
    private readonly Matcher?[] _sticky = new Matcher?[Buckets + 1];
    private readonly string _pattern;
    private readonly long _emptyIterations;
    private readonly long _pushesPerCharacter;
    private readonly long _pushesOnce;
    private readonly long _joinBytes;

    // Null while .NET matches the pattern.
    private RegExpMachine? _machine;

    private RegExpProgram(string source, string flags, RegExpTranslator pattern, RegExpTranslator.Result? translation)
        : base(FixedBytes + Heap.StringBytes(translation?.Pattern.Length ?? 0) + (long)pattern.Names.Count * Heap.ValueBytes)
    {
        Source = source;
        Flags = flags;
        GroupCount = pattern.GroupCount;
        Names = pattern.Names;
        HasNames = pattern.Names.Any(name => name is not null);
        Unicode = pattern.Unicode;
        HasIndices = flags.Contains('d');
        _pattern = translation?.Pattern ?? "";
        _emptyIterations = translation?.EmptyIterations ?? 0;
        _pushesPerCharacter = translation?.PushesPerCharacter ?? 0;
        _pushesOnce = translation?.PushesOnce ?? 0;
        _joinBytes = translation?.JoinBytes ?? 0;
        if (translation is null)
            _machine = new RegExpMachine(pattern);
    }

    /// <summary>One built regular expression and the memory it keeps.</summary>
    private sealed class Matcher(Regex regex, long bytes, long bytesPerCharacter, long bytesOnce)
    {
        public Regex Regex { get; } = regex;

        // The built tree and code, and the largest backtracking estimate charged so far.
        public long Bytes { get; private set; } = bytes;

        private long _backtrackBytes;

        // Charges what matching a text this long can hold, before .NET allocates it; a later match of a text no longer
        // adds nothing, so a global search is charged once.
        public void Reserve(int textLength)
        {
            long bytes = Math.Min(Saturated(bytesPerCharacter, textLength + 1L) + bytesOnce, 1L << 50);
            if (bytes <= _backtrackBytes)
                return;
            Heap.Allocate(bytes - _backtrackBytes);
            Bytes += bytes - _backtrackBytes;
            _backtrackBytes = bytes;
        }
    }

    public string Source { get; }

    public string Flags { get; }

    public int GroupCount { get; }

    /// <summary>
    /// The first match at or after a place: the start and end of the whole and of each group, -1 for a group that did
    /// not take part, or null. Throws .NET's exception when it takes longer than the time left.
    /// </summary>
    public int[]? Match(string text, int start, bool sticky, TimeSpan left)
    {
        Heap.Allocate(Heap.HeaderBytes + 2L * sizeof(int) * (GroupCount + 1));
        if (_machine is null)
        {
            Matcher matcher = MatcherFor(left, sticky);
            matcher.Reserve(text.Length);
            try
            {
                Match match = matcher.Regex.Match(text, start);
                Heap.Allocate(CaptureBytes(match));
                if (!match.Success)
                    return null;
                if (Bounds(match, text.Length) is { } bounds)
                    return bounds;
            }
            catch (Exception e) when (e is IndexOutOfRangeException or ArgumentOutOfRangeException)
            {
                // .NET's own fault, on patterns that nest lazy repeats of what can match nothing.
            }
            _machine = new RegExpMachine(RegExpTranslator.Parse(Source, Flags));
        }
        return _machine.Match(text, start, sticky);
    }

    // Null when .NET gives a range that is not in the text.
    private int[]? Bounds(Match match, int length)
    {
        int[] bounds = new int[2 * (GroupCount + 1)];
        for (int i = 0; i <= GroupCount; i++)
        {
            Group group = match.Groups[i];
            if (group.Success && (group.Index < 0 || group.Length < 0 || group.Index + group.Length > length))
                return null;
            (bounds[2 * i], bounds[2 * i + 1]) = group.Success ? (group.Index, group.Index + group.Length) : (-1, -1);
        }
        return bounds;
    }

    // What a match's captures left, within what was reserved before it.
    private long CaptureBytes(Match match)
    {
        if (!match.Success)
            return 0;
        long captures = 0;
        for (int i = 1; i <= GroupCount; i++)
            captures += match.Groups[i].Captures.Count;
        return BytesPerCapture * Math.Max(captures, (long)GroupCount * match.Length);
    }

    public IReadOnlyList<string?> Names { get; }

    public bool HasNames { get; }

    public bool Global => Flags.Contains('g');

    public bool Sticky => Flags.Contains('y');

    // Under `u` or `v`, over code points.
    public bool Unicode { get; }

    public bool HasIndices { get; }

    public static void CheckSyntax(string source, string flags)
    {
        CheckFlags(flags);
        try
        {
            RegExpTranslator.Parse(source, flags);
        }
        catch (RegExpTranslator.InvalidPatternException e)
        {
            throw Invalid(source, flags, e.Message);
        }
    }

    public static RegExpProgram Create(string source, string flags)
    {
        CheckFlags(flags);
        RegExpProgram program;
        try
        {
            RegExpTranslator pattern = RegExpTranslator.Parse(source, flags);
            program = new RegExpProgram(source, flags, pattern, pattern.IsTranslatable ? pattern.Translate() : null);
        }
        catch (RegExpTranslator.InvalidPatternException e)
        {
            throw Invalid(source, flags, e.Message);
        }
        // Made once here, so a translation .NET refuses is a SyntaxError and not a later failure.
        if (program._machine is null)
            program.Build(Timeout.InfiniteTimeSpan, sticky: false);
        return program;
    }

    /// <summary>Whether a pattern can have the flags: each once, and not both `u` and `v`.</summary>
    public static bool AreFlags(string flags)
    {
        for (int i = 0; i < flags.Length; i++)
        {
            if (!"dgimsuvy".Contains(flags[i]) || flags.IndexOf(flags[i], i + 1) >= 0)
                return false;
        }
        return !(flags.Contains('u') && flags.Contains('v'));
    }

    private static void CheckFlags(string flags)
    {
        if (!AreFlags(flags))
            throw JsException.Syntax($"Invalid flags supplied to RegExp constructor '{flags}'");
    }

    private static JsException Invalid(string source, string flags, string reason) =>
        JsException.Syntax($"Invalid regular expression: /{source}/{flags}: {reason}");

    private Matcher MatcherFor(TimeSpan left, bool sticky)
    {
        Matcher?[] cache = sticky ? _sticky : _search;
        int bucket = Buckets;
        TimeSpan timeout = Timeout.InfiniteTimeSpan;
        if (left != Timeout.InfiniteTimeSpan)
        {
            long milliseconds = Math.Max(1, (long)left.TotalMilliseconds);
            bucket = (int)Math.Min(63 - long.LeadingZeroCount(milliseconds), Buckets - 1);
            timeout = TimeSpan.FromMilliseconds(1L << bucket);
        }
        return cache[bucket] ??= new Matcher(
            Build(timeout, sticky),
            BuildBytes(sticky),
            Math.Min(
                Saturated(BytesPerPush, _pushesPerCharacter) + PerIteration(GroupBytesPerCharacter * (long)GroupCount),
                1L << 50
            ),
            Saturated(BytesPerPush, _pushesOnce)
        );
    }

    private long PerIteration(long bytes) => Saturated(bytes, _emptyIterations);

    // A product held far past any task's allocation and below what the task's count can add without overflowing.
    private static long Saturated(long a, long b)
    {
        const long Cap = 1L << 50;
        return b == 0 ? 0
            : a > Cap / b ? Cap
            : Math.Min(Cap, a * b);
    }

    // The pattern's parsed tree and code, about a few dozen bytes for each character.
    private long BuildBytes(bool sticky) => 1024 + 64L * (_pattern.Length + (sticky ? 5 : 0));

    private Regex Build(TimeSpan timeout, bool sticky)
    {
        string pattern = sticky ? @"\G(?:" + _pattern + ")" : _pattern;
        Heap.Allocate(BuildBytes(sticky) + _joinBytes);
        try
        {
            return new Regex(pattern, RegexOptions.CultureInvariant, timeout);
        }
        catch (ArgumentException e)
        {
            throw Invalid(Source, Flags, e.Message);
        }
    }

    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(FixedBytes + (long)Names.Count * Heap.ValueBytes + (_machine?.Bytes ?? 0));
        tracer.VisitReference(Source);
        tracer.VisitReference(Flags);
        tracer.VisitReference(_pattern);
        foreach (string? name in Names)
            tracer.VisitReference(name);
        foreach (Matcher? matcher in _search)
            tracer.Add(matcher?.Bytes ?? 0);
        foreach (Matcher? matcher in _sticky)
            tracer.Add(matcher?.Bytes ?? 0);
    }
}

/// <summary>The iterator matchAll returns: each match of its own copy of the RegExp.</summary>
internal sealed class RegExpStringIterator(JsObject prototype, JsObject matcher, string text, bool global, bool unicode)
    : JsIterator(prototype)
{
    public JsObject Matcher { get; } = matcher;

    public string Text { get; } = text;

    public bool Global { get; } = global;

    public bool Unicode { get; } = unicode;

    public bool Done { get; set; }

    public override bool MoveNext(Realm realm, out JsValue value)
    {
        if (Done)
        {
            value = JsValue.Undefined;
            return false;
        }
        bool found = realm.NextMatch(this, out value);
        if (!found)
            Done = true;
        return found;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Matcher);
        tracer.VisitReference(Text);
    }
}

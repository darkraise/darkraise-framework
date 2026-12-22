using System.Text;

namespace Darkraise.Scripting.Runtime;

// String and its prototype; match, matchAll and search are with RegExp.
internal sealed partial class Realm
{
    private delegate JsValue StringCall(Realm realm, string text, ReadOnlySpan<JsValue> arguments);

    private void AddString()
    {
        NativeFunction constructor = Constructor(
            "String",
            1,
            StringPrototype,
            static (realm, _, arguments) =>
                arguments.Length == 0 ? ""
                : arguments[0].Tag == JsTag.Symbol ? arguments[0].ToString()
                : arguments[0].IsString ? arguments[0]
                : Allocated(Operations.ToString(realm, arguments[0])),
            static (realm, arguments, newTarget) =>
                new JsPrimitiveObject(
                    PrototypeFor(newTarget, realm.StringPrototype),
                    arguments.Length == 0 ? "" : Operations.ToStringValue(realm, arguments[0])
                ).AsValue()
        );
        Method(constructor, "fromCharCode", 1, FromCharCode);
        Method(constructor, "fromCodePoint", 1, FromCodePoint);
        Method(constructor, "raw", 1, Raw);

        StringMethod(
            "at",
            1,
            static (realm, text, arguments) =>
            {
                double index = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, Argument(arguments, 0)));
                if (index < 0)
                    index += text.Length;
                return index >= 0 && index < text.Length ? text[(int)index].ToString() : JsValue.Undefined;
            }
        );
        StringMethod(
            "charAt",
            1,
            static (realm, text, arguments) =>
            {
                double index = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, Argument(arguments, 0)));
                return index >= 0 && index < text.Length ? text[(int)index].ToString() : "";
            }
        );
        StringMethod(
            "charCodeAt",
            1,
            static (realm, text, arguments) =>
            {
                double index = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, Argument(arguments, 0)));
                return index >= 0 && index < text.Length ? text[(int)index] : double.NaN;
            }
        );
        StringMethod(
            "codePointAt",
            1,
            static (realm, text, arguments) =>
            {
                double index = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, Argument(arguments, 0)));
                if (index < 0 || index >= text.Length)
                    return JsValue.Undefined;
                int i = (int)index;
                return char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])
                    ? char.ConvertToUtf32(text[i], text[i + 1])
                    : text[i];
            }
        );
        Method(
            StringPrototype,
            "concat",
            1,
            static (realm, self, arguments) =>
            {
                JsValue result = Operations.ToStringValue(realm, ThisCoercible(self, "concat"));
                foreach (JsValue argument in arguments)
                    result = Operations.Concat(result, Operations.ToStringValue(realm, argument));
                return result;
            }
        );
        StringMethod(
            "endsWith",
            1,
            static (realm, text, arguments) =>
            {
                string search = SearchText(realm, arguments, "endsWith");
                JsValue end = Argument(arguments, 1);
                int position = end.IsUndefined ? text.Length : Clamp(Operations.ToNumber(realm, end), text.Length);
                int start = position - search.Length;
                return start >= 0 && text.AsSpan(start, search.Length).SequenceEqual(search);
            }
        );
        StringMethod(
            "includes",
            1,
            static (realm, text, arguments) =>
            {
                string search = SearchText(realm, arguments, "includes");
                int start = Clamp(Operations.ToNumber(realm, Argument(arguments, 1)), text.Length);
                return new TextFunctions.Search(search).IndexOf(text, start) >= 0;
            }
        );
        StringMethod(
            "indexOf",
            1,
            static (realm, text, arguments) =>
            {
                string search = Operations.ToString(realm, Argument(arguments, 0));
                int start = Clamp(Operations.ToNumber(realm, Argument(arguments, 1)), text.Length);
                return new TextFunctions.Search(search).IndexOf(text, start);
            }
        );
        StringMethod("isWellFormed", 0, static (_, text, _) => FirstLoneSurrogate(text) < 0);
        StringMethod(
            "lastIndexOf",
            1,
            static (realm, text, arguments) =>
            {
                string search = Operations.ToString(realm, Argument(arguments, 0));
                double position = Operations.ToNumber(realm, Argument(arguments, 1));
                int start = double.IsNaN(position) ? text.Length : Clamp(position, text.Length);
                return new TextFunctions.Search(search).LastIndexOf(text, start);
            }
        );
        StringMethod(
            "localeCompare",
            1,
            static (realm, text, arguments) =>
            {
                string that = Operations.ToString(realm, Argument(arguments, 0));
                Heap.StepText(that.Length);
                return TextFunctions.Compare(
                    text,
                    that,
                    CollationOptionsFrom(realm, Argument(arguments, 1), Argument(arguments, 2))
                );
            }
        );
        StringMethod(
            "normalize",
            0,
            static (realm, text, arguments) =>
            {
                JsValue form = Argument(arguments, 0);
                string name = form.IsUndefined ? "NFC" : Operations.ToString(realm, form);
                bool compose = name switch
                {
                    "NFC" or "NFKC" => true,
                    "NFD" or "NFKD" => false,
                    _ => throw JsException.Range("The normalization form should be one of NFC, NFD, NFKC, NFKD."),
                };
                return Allocated(TextFunctions.Normalize(text, compose));
            }
        );
        StringMethod("padEnd", 1, static (realm, text, arguments) => Pad(realm, text, arguments, atStart: false));
        StringMethod("padStart", 1, static (realm, text, arguments) => Pad(realm, text, arguments, atStart: true));
        StringMethod(
            "repeat",
            1,
            static (realm, text, arguments) =>
            {
                double count = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, Argument(arguments, 0)));
                if (count < 0 || double.IsInfinity(count))
                    throw JsException.Range($"Invalid count value: {NumberFormatter.ToString(count)}");
                if (count * text.Length > MaxStringLength)
                    throw JsException.Range("Invalid string length");
                if (count == 0 || text.Length == 0)
                    return "";
                Heap.Allocate(Heap.StringBytes((long)count * text.Length));
                Heap.Step((int)(count * text.Length / 256));
                return new StringBuilder(text.Length * (int)count).Insert(0, text, (int)count).ToString();
            }
        );
        Method(
            StringPrototype,
            "replace",
            2,
            static (realm, self, arguments) =>
                realm.DelegatedCall(
                    ThisCoercible(self, "replace"),
                    Argument(arguments, 0),
                    realm.SymbolReplace,
                    Argument(arguments, 1)
                )
                ?? realm.OnText(
                    self,
                    "replace",
                    arguments,
                    static (realm, text, arguments) => Replace(realm, text, arguments, all: false)
                )
        );
        Method(
            StringPrototype,
            "replaceAll",
            2,
            static (realm, self, arguments) =>
            {
                JsValue pattern = Argument(arguments, 0);
                ThisCoercible(self, "replaceAll");
                if (!pattern.IsNullish && realm.IsRegExp(pattern))
                {
                    JsValue flags = pattern.AsObject.Get("flags", pattern);
                    if (flags.IsNullish || !Operations.ToString(realm, flags).Contains('g'))
                        throw JsException.Type("replaceAll must be called with a global RegExp");
                }
                return realm.DelegatedCall(self, pattern, realm.SymbolReplace, Argument(arguments, 1))
                    ?? realm.OnText(
                        self,
                        "replaceAll",
                        arguments,
                        static (realm, text, arguments) => Replace(realm, text, arguments, all: true)
                    );
            }
        );
        StringMethod(
            "slice",
            2,
            static (realm, text, arguments) =>
            {
                int start = Relative(realm, Argument(arguments, 0), text.Length, 0);
                int end = Relative(realm, Argument(arguments, 1), text.Length, text.Length);
                return start < end ? Allocated(text[start..end]) : "";
            }
        );
        Method(
            StringPrototype,
            "split",
            2,
            static (realm, self, arguments) =>
                realm.DelegatedCall(
                    ThisCoercible(self, "split"),
                    Argument(arguments, 0),
                    realm.SymbolSplit,
                    Argument(arguments, 1)
                ) ?? realm.OnText(self, "split", arguments, Split)
        );
        AddStringPatternMethods();
        StringMethod(
            "startsWith",
            1,
            static (realm, text, arguments) =>
            {
                string search = SearchText(realm, arguments, "startsWith");
                int start = Clamp(Operations.ToNumber(realm, Argument(arguments, 1)), text.Length);
                return text.AsSpan(start).StartsWith(search, StringComparison.Ordinal);
            }
        );
        StringMethod(
            "substr",
            2,
            static (realm, text, arguments) =>
            {
                int start = Relative(realm, Argument(arguments, 0), text.Length, 0);
                JsValue count = Argument(arguments, 1);
                double length = count.IsUndefined
                    ? text.Length
                    : Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, count));
                int end = (int)Math.Min(start + Math.Clamp(length, 0, text.Length), text.Length);
                return start < end ? Allocated(text[start..end]) : "";
            }
        );
        StringMethod(
            "substring",
            2,
            static (realm, text, arguments) =>
            {
                int start = Clamp(Operations.ToNumber(realm, Argument(arguments, 0)), text.Length);
                JsValue endArgument = Argument(arguments, 1);
                int end = endArgument.IsUndefined ? text.Length : Clamp(Operations.ToNumber(realm, endArgument), text.Length);
                return Allocated(text[Math.Min(start, end)..Math.Max(start, end)]);
            }
        );
        StringMethod("toLocaleLowerCase", 0, static (_, text, _) => Allocated(TextFunctions.ToLower(text)));
        StringMethod("toLocaleUpperCase", 0, static (_, text, _) => Allocated(TextFunctions.ToUpper(text)));
        StringMethod("toLowerCase", 0, static (_, text, _) => Allocated(TextFunctions.ToLower(text)));
        Method(StringPrototype, "toString", 0, static (_, self, _) => ThisString(self, "toString"));
        StringMethod("toUpperCase", 0, static (_, text, _) => Allocated(TextFunctions.ToUpper(text)));
        StringMethod(
            "toWellFormed",
            0,
            static (_, text, _) =>
            {
                if (FirstLoneSurrogate(text) < 0)
                    return text;
                var result = new StringBuilder(text);
                for (int i = FirstLoneSurrogate(text); i < text.Length; i++)
                {
                    Heap.Pace(i);
                    if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                        i++;
                    else if (char.IsSurrogate(text[i]))
                        result[i] = '\uFFFD';
                }
                return Allocated(result.ToString());
            }
        );
        StringMethod("trim", 0, static (_, text, _) => Trimmed(text, start: true, end: true));
        NativeFunction trimEnd = StringMethod("trimEnd", 0, static (_, text, _) => Trimmed(text, start: false, end: true));
        NativeFunction trimStart = StringMethod("trimStart", 0, static (_, text, _) => Trimmed(text, start: true, end: false));
        StringPrototype.Add("trimLeft", trimStart.AsValue(), PropertyFlags.Hidden);
        StringPrototype.Add("trimRight", trimEnd.AsValue(), PropertyFlags.Hidden);
        Method(StringPrototype, "valueOf", 0, static (_, self, _) => ThisString(self, "valueOf"));
    }

    // A string method's body on its `this` as text, after its pattern argument was offered its own method.
    private JsValue OnText(JsValue self, string name, ReadOnlySpan<JsValue> arguments, StringCall call)
    {
        string text = Operations.ToString(this, ThisCoercible(self, name));
        Heap.StepText(text.Length);
        return call(this, text, arguments);
    }

    private NativeFunction StringMethod(string name, int length, StringCall call) =>
        Method(
            StringPrototype,
            name,
            length,
            (realm, self, arguments) =>
            {
                string text = Operations.ToString(realm, ThisCoercible(self, name));
                Heap.StepText(text.Length);
                return call(realm, text, arguments);
            }
        );

    private static JsValue ThisCoercible(JsValue self, string method) =>
        self.IsNullish ? throw JsException.Type($"String.prototype.{method} called on null or undefined") : self;

    private static JsValue ThisString(JsValue self, string method) =>
        self.IsString ? self
        : self.ObjectOrNull is JsPrimitiveObject { Primitive.IsString: true } wrapper ? wrapper.Primitive
        : throw JsException.Type($"String.prototype.{method} requires that 'this' be a String");

    private static JsValue Allocated(string text)
    {
        Heap.Allocate(Heap.StringBytes(text.Length));
        return text;
    }

    // A position argument held to [0, length].
    private static int Clamp(double position, int length) => (int)Math.Clamp(Operations.ToIntegerOrInfinity(position), 0, length);

    // A position counted from the end when negative.
    private static int Relative(Realm realm, JsValue value, int length, int missing)
    {
        if (value.IsUndefined)
            return missing;
        double index = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, value));
        return (int)(index < 0 ? Math.Max(length + index, 0) : Math.Min(index, length));
    }

    // includes, startsWith and endsWith refuse a RegExp.
    private static string SearchText(Realm realm, ReadOnlySpan<JsValue> arguments, string method) =>
        realm.IsRegExp(Argument(arguments, 0))
            ? throw JsException.Type($"First argument to String.prototype.{method} must not be a regular expression")
            : Operations.ToString(realm, Argument(arguments, 0));

    private static int FirstLoneSurrogate(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            Heap.Pace(i);
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                i++;
            else if (char.IsSurrogate(text[i]))
                return i;
        }
        return -1;
    }

    private static JsValue Trimmed(string text, bool start, bool end)
    {
        int first = 0;
        int last = text.Length;
        while (start && first < last && NumberFormatter.IsWhiteSpace(text[first]))
            Heap.Pace(first++);
        while (end && last > first && NumberFormatter.IsWhiteSpace(text[last - 1]))
            Heap.Pace(last--);
        return first == 0 && last == text.Length ? text : Allocated(text[first..last]);
    }

    private static JsValue Pad(Realm realm, string text, ReadOnlySpan<JsValue> arguments, bool atStart)
    {
        double length = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, Argument(arguments, 0)));
        if (length <= text.Length)
            return text;
        JsValue fillArgument = Argument(arguments, 1);
        string fill = fillArgument.IsUndefined ? " " : Operations.ToString(realm, fillArgument);
        if (fill.Length == 0)
            return text;
        if (length > MaxStringLength)
            throw JsException.Range("Invalid string length");
        int count = (int)length - text.Length;
        Heap.Allocate(Heap.StringBytes((long)length));
        Heap.Step(count / 256);
        var padding = new StringBuilder(count);
        while (padding.Length < count)
            padding.Append(fill, 0, Math.Min(fill.Length, count - padding.Length));
        return atStart ? padding.Append(text).ToString() : text + padding;
    }

    // The matches are made in order as the text is read: the text cannot change, so this is what collecting them
    // first would give.
    private static JsValue Replace(Realm realm, string text, ReadOnlySpan<JsValue> arguments, bool all)
    {
        string search = Operations.ToString(realm, Argument(arguments, 0));
        JsValue replacement = Argument(arguments, 1);
        JsFunction? replacer = replacement.ObjectOrNull as JsFunction;
        string? template = replacer is null ? Operations.ToString(realm, replacement) : null;
        var finder = new TextFunctions.Search(search);
        int at = finder.IndexOf(text, 0);
        if (at < 0)
            return text;
        var result = new StringBuilder();
        int end = 0;
        int step = Math.Max(1, search.Length);
        while (at >= 0)
        {
            Heap.Step();
            Append(result, text.AsSpan(end, at - end));
            if (replacer is not null)
                Append(result, Operations.ToString(realm, replacer.Call(JsValue.Undefined, [search, at, text])));
            else
                Substitute(result, text, search, at, template!);
            end = at + search.Length;
            if (!all || at + step > text.Length)
                break;
            at = finder.IndexOf(text, at + step);
        }
        Append(result, text.AsSpan(end));
        Heap.Allocate(Heap.HeaderBytes);
        return result.ToString();
    }

    private static void Append(StringBuilder result, ReadOnlySpan<char> part)
    {
        if (result.Length + (long)part.Length > MaxStringLength)
            throw JsException.Range("Invalid string length");
        Heap.StepText(part.Length);
        Heap.Allocate(2L * part.Length);
        result.Append(part);
    }

    // GetSubstitution without captures: $$, $&, $` and $'; anything else stays as written. Each piece goes through
    // the checked Append, so a template that repeats $` cannot outgrow the string cap unseen.
    private static void Substitute(StringBuilder result, string text, string matched, int position, string template)
    {
        // The scan is charged too: a template of empty substitutions appends nothing at each match.
        Heap.StepText(template.Length);
        int literal = 0;
        for (int i = 0; i + 1 < template.Length; i++)
        {
            if (template[i] != '$' || template[i + 1] is not ('$' or '&' or '`' or '\''))
                continue;
            Heap.Step();
            Append(result, template.AsSpan(literal, i - literal));
            int after = Math.Min(position + matched.Length, text.Length);
            Append(
                result,
                template[i + 1] switch
                {
                    '$' => "$",
                    '&' => matched,
                    '`' => text.AsSpan(0, position),
                    _ => text.AsSpan(after),
                }
            );
            i++;
            literal = i + 1;
        }
        Append(result, template.AsSpan(literal));
    }

    private static JsValue Split(Realm realm, string text, ReadOnlySpan<JsValue> arguments)
    {
        JsValue limitArgument = Argument(arguments, 1);
        uint limit = limitArgument.IsUndefined ? uint.MaxValue : Operations.ToUint32(Operations.ToNumber(realm, limitArgument));
        JsValue separatorArgument = Argument(arguments, 0);
        string? separator = separatorArgument.IsUndefined ? null : Operations.ToString(realm, separatorArgument);
        var parts = new JsArray(realm.ArrayPrototype);
        if (limit == 0)
            return parts.AsValue();
        if (separator is null)
        {
            parts.TryDefineDense(0, text);
            return parts.AsValue();
        }
        uint count = 0;
        if (separator.Length == 0)
        {
            for (int i = 0; i < text.Length && count < limit; i++)
            {
                Heap.Step();
                Heap.Allocate(Heap.StringBytes(1));
                parts.TryDefineDense(count++, text[i].ToString());
            }
            return parts.AsValue();
        }
        int start = 0;
        var finder = new TextFunctions.Search(separator);
        for (int at = finder.IndexOf(text, 0); at >= 0 && count < limit; at = finder.IndexOf(text, start))
        {
            Heap.Step();
            parts.TryDefineDense(count++, Allocated(text[start..at]));
            start = at + separator.Length;
        }
        if (count < limit)
            parts.TryDefineDense(count, Allocated(text[start..]));
        return parts.AsValue();
    }

    private static JsValue FromCharCode(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        Heap.Allocate(Heap.StringBytes(arguments.Length));
        var text = new StringBuilder(arguments.Length);
        foreach (JsValue argument in arguments)
            text.Append((char)Operations.ToUint32(Operations.ToNumber(realm, argument)));
        return text.ToString();
    }

    private static JsValue FromCodePoint(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        Heap.Allocate(Heap.StringBytes(2L * arguments.Length));
        var text = new StringBuilder(arguments.Length);
        foreach (JsValue argument in arguments)
        {
            double codePoint = Operations.ToNumber(realm, argument);
            if (codePoint != Operations.ToIntegerOrInfinity(codePoint) || codePoint is < 0 or > 0x10FFFF)
                throw JsException.Range($"Invalid code point {Operations.ToString(realm, argument)}");
            if (codePoint > 0xFFFF)
                text.Append(char.ConvertFromUtf32((int)codePoint));
            else
                text.Append((char)codePoint);
        }
        return text.ToString();
    }

    private static JsValue Raw(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        JsObject cooked = Operations.ToObject(realm, Argument(arguments, 0));
        JsObject raw = Operations.ToObject(realm, cooked.Get("raw"));
        long length = Operations.LengthOf(realm, raw);
        JsValue result = "";
        for (long i = 0; i < length; i++)
        {
            result = Operations.Concat(result, Operations.ToStringValue(realm, ElementAt(raw, i)));
            if (i + 1 < length && i + 1 < arguments.Length)
                result = Operations.Concat(result, Operations.ToStringValue(realm, arguments[(int)i + 1]));
        }
        return result;
    }

    // The locale is en-US whatever is asked for, but its kn and kf keywords choose as the options they stand for do.
    private static TextFunctions.CollationOptions CollationOptionsFrom(Realm realm, JsValue locales, JsValue options)
    {
        string locale = Locales(realm, locales) is [string first, ..] ? first : "";
        bool numeric = LocaleKeyword(locale, "kn") is "" or "true";
        bool upperFirst = LocaleKeyword(locale, "kf") == "upper";
        var sensitivity = TextFunctions.Sensitivity.Variant;
        bool ignorePunctuation = false;
        if (!options.IsUndefined)
        {
            JsObject settings = Operations.ToObject(realm, options);
            string? Choice(string name, params ReadOnlySpan<string> allowed)
            {
                JsValue value = settings.Get(name);
                if (value.IsUndefined)
                    return null;
                string text = Operations.ToString(realm, value);
                return allowed.Contains(text)
                    ? text
                    : throw JsException.Range(
                        $"Value {text} out of range for String.prototype.localeCompare options property {name}"
                    );
            }

            Choice("usage", "sort", "search");
            JsValue numbers = settings.Get("numeric");
            if (!numbers.IsUndefined)
                numeric = Operations.ToBoolean(numbers);
            if (Choice("caseFirst", "upper", "lower", "false") is { } caseFirst)
                upperFirst = caseFirst == "upper";
            sensitivity = Choice("sensitivity", "base", "accent", "case", "variant") switch
            {
                "base" => TextFunctions.Sensitivity.Base,
                "accent" => TextFunctions.Sensitivity.Accent,
                "case" => TextFunctions.Sensitivity.Case,
                _ => TextFunctions.Sensitivity.Variant,
            };
            ignorePunctuation = Operations.ToBoolean(settings.Get("ignorePunctuation"));
        }
        return new TextFunctions.CollationOptions(sensitivity, numeric, ignorePunctuation, upperFirst);
    }
}

using System.Text;

namespace Darkraise.Scripting.Runtime;

// Intl's formats of words: PluralRules, RelativeTimeFormat, ListFormat and Collator.
internal sealed partial class Realm
{
    private void AddPluralRules(JsObject intl)
    {
        const string Name = "PluralRules";
        JsObject prototype = AddFormat(
            intl,
            Name,
            callable: false,
            static (realm, prototype, locales, options) =>
            {
                string? type = options.IsUndefined
                    ? null
                    : IntlChoice(realm, Operations.ToObject(realm, options), $"Intl.{Name}", "type", "cardinal", "ordinal");
                return new JsPluralRules(
                    prototype,
                    type == "ordinal",
                    NumberFormatOptions.Read(realm, options),
                    PluralForms.LanguageOf(locales)
                );
            }
        );
        Method(
            prototype,
            "select",
            1,
            static (realm, self, arguments) =>
            {
                JsPluralRules rules = ThisFormat<JsPluralRules>(self, Name, "select");
                return rules.Select(Operations.ToNumber(realm, Argument(arguments, 0)));
            }
        );
        Method(
            prototype,
            "selectRange",
            2,
            static (realm, self, arguments) =>
            {
                JsPluralRules rules = ThisFormat<JsPluralRules>(self, Name, "selectRange");
                JsValue first = Argument(arguments, 0);
                JsValue last = Argument(arguments, 1);
                if (first.IsUndefined || last.IsUndefined)
                    throw JsException.Type("Invalid argument");
                double start = Operations.ToNumber(realm, first);
                double end = Operations.ToNumber(realm, last);
                if (double.IsNaN(start) || double.IsNaN(end))
                    throw JsException.Range("Invalid argument");
                // English says "0–1 items" as it says "1–2 items", and most languages go by the end of a range.
                return rules.Language == "en" ? "other" : rules.Select(end);
            }
        );
        Method(
            prototype,
            "resolvedOptions",
            0,
            static (realm, self, _) =>
            {
                JsPluralRules rules = ThisFormat<JsPluralRules>(self, Name, "resolvedOptions");
                var result = new JsObject(realm.ObjectPrototype);
                // V8 names the language alone here.
                result.CreateDataProperty("locale", rules.Language);
                result.CreateDataProperty("type", rules.IsOrdinal ? "ordinal" : "cardinal");
                rules.Options.AddDigits(result);
                JsValue[] categories =
                [
                    .. PluralForms.Categories(rules.Language, rules.IsOrdinal).Select(static category => (JsValue)category),
                ];
                result.CreateDataProperty("pluralCategories", new JsArray(realm.ArrayPrototype, categories).AsValue());
                rules.Options.AddRounding(result);
                return result.AsValue();
            }
        );
    }

    private void AddRelativeTimeFormat(JsObject intl)
    {
        const string Name = "RelativeTimeFormat";
        JsObject prototype = AddFormat(
            intl,
            Name,
            callable: false,
            static (realm, prototype, _, value) =>
            {
                string style = "long";
                bool isAuto = false;
                if (!value.IsUndefined)
                {
                    JsObject options = Operations.ToObject(realm, value);
                    style = IntlChoice(realm, options, $"Intl.{Name}", "style", "long", "short", "narrow") ?? style;
                    isAuto = IntlChoice(realm, options, $"Intl.{Name}", "numeric", "always", "auto") == "auto";
                }
                return new JsRelativeTimeFormat(prototype, style, isAuto);
            }
        );
        Method(
            prototype,
            "format",
            2,
            static (realm, self, arguments) =>
            {
                JsRelativeTimeFormat format = ThisFormat<JsRelativeTimeFormat>(self, Name, "format");
                (double value, int unit) = RelativeTime(realm, arguments, "format");
                var text = new StringBuilder();
                foreach (TextPart part in format.Parts(value, unit))
                    text.Append(part.Value);
                return Allocated(text.ToString());
            }
        );
        Method(
            prototype,
            "formatToParts",
            2,
            static (realm, self, arguments) =>
            {
                JsRelativeTimeFormat format = ThisFormat<JsRelativeTimeFormat>(self, Name, "formatToParts");
                (double value, int unit) = RelativeTime(realm, arguments, "formatToParts");
                return PartsArray(realm, format.Parts(value, unit), JsRelativeTimeFormat.Units[unit]).AsValue();
            }
        );
        Method(
            prototype,
            "resolvedOptions",
            0,
            static (realm, self, _) =>
            {
                JsRelativeTimeFormat format = ThisFormat<JsRelativeTimeFormat>(self, Name, "resolvedOptions");
                var result = new JsObject(realm.ObjectPrototype);
                result.CreateDataProperty("locale", "en-US");
                result.CreateDataProperty("style", format.Style);
                result.CreateDataProperty("numeric", format.IsAuto ? "auto" : "always");
                result.CreateDataProperty("numberingSystem", "latn");
                return result.AsValue();
            }
        );
    }

    private static (double Value, int Unit) RelativeTime(Realm realm, ReadOnlySpan<JsValue> arguments, string method)
    {
        double value = Operations.ToNumber(realm, Argument(arguments, 0));
        string name = Operations.ToString(realm, Argument(arguments, 1));
        if (!double.IsFinite(value))
            throw JsException.Range($"Value need to be finite number for Intl.RelativeTimeFormat.prototype.{method}()");
        int unit = JsRelativeTimeFormat.UnitOf(name);
        return unit >= 0
            ? (value, unit)
            : throw JsException.Range(
                $"Invalid unit argument for Intl.RelativeTimeFormat.prototype.{method}() '{Operations.Shortened(name)}'"
            );
    }

    private void AddListFormat(JsObject intl)
    {
        const string Name = "ListFormat";
        JsObject prototype = AddFormat(
            intl,
            Name,
            callable: false,
            static (realm, prototype, _, value) =>
            {
                string? type = null;
                string? style = null;
                if (!value.IsUndefined)
                {
                    JsObject options = value.ObjectOrNull ?? throw JsException.Type("invalid_argument");
                    type = IntlChoice(realm, options, $"Intl.{Name}", "type", "conjunction", "disjunction", "unit");
                    style = IntlChoice(realm, options, $"Intl.{Name}", "style", "long", "short", "narrow");
                }
                return new JsListFormat(prototype, type ?? "conjunction", style ?? "long");
            }
        );
        Method(
            prototype,
            "format",
            1,
            static (realm, self, arguments) =>
            {
                JsListFormat format = ThisFormat<JsListFormat>(self, Name, "format");
                var text = new StringBuilder();
                foreach (TextPart part in format.Parts(Texts(realm, Argument(arguments, 0))))
                    AppendText(text, part.Value);
                return text.ToString();
            }
        );
        Method(
            prototype,
            "formatToParts",
            1,
            static (realm, self, arguments) =>
            {
                JsListFormat format = ThisFormat<JsListFormat>(self, Name, "formatToParts");
                return PartsArray(realm, format.Parts(Texts(realm, Argument(arguments, 0)))).AsValue();
            }
        );
        Method(
            prototype,
            "resolvedOptions",
            0,
            static (realm, self, _) =>
            {
                JsListFormat format = ThisFormat<JsListFormat>(self, Name, "resolvedOptions");
                var result = new JsObject(realm.ObjectPrototype);
                result.CreateDataProperty("locale", "en-US");
                result.CreateDataProperty("type", format.Type);
                result.CreateDataProperty("style", format.Style);
                return result.AsValue();
            }
        );
    }

    private static List<string> Texts(Realm realm, JsValue iterable)
    {
        var texts = new List<string>();
        if (iterable.IsUndefined)
            return texts;
        IteratorRecord
            .From(realm, iterable, default, IterableUse.Argument)
            .ForEach(item =>
            {
                if (!item.IsString)
                    throw JsException.Type($"Iterable yielded {Operations.Describe(item)} which is not a string");
                Heap.Allocate(2 * Heap.ValueBytes);
                texts.Add(item.AsStringUnchecked);
            });
        return texts;
    }

    private void AddCollator(JsObject intl)
    {
        const string Name = "Collator";
        JsObject prototype = AddFormat(
            intl,
            Name,
            callable: true,
            static (realm, prototype, locales, options) =>
                new JsCollator(
                    prototype,
                    CollatorOptions.Read(realm, locales is [string first, ..] ? first : "", options, $"Intl.{Name}")
                )
        );
        Accessor(
            prototype,
            "compare",
            "compare",
            static (realm, self, _) =>
            {
                JsCollator collator = ThisFormat<JsCollator>(self, Name, "compare");
                CollatorOptions options = collator.Options;
                return (
                    collator.Bound ??= new NativeFunction(
                        realm,
                        "",
                        2,
                        (r, _, arguments) =>
                        {
                            string a = Operations.ToString(r, Argument(arguments, 0));
                            string b = Operations.ToString(r, Argument(arguments, 1));
                            return TextFunctions.Compare(a, b, options.Collation);
                        }
                    )
                ).AsValue();
            }
        );
        Method(
            prototype,
            "resolvedOptions",
            0,
            static (realm, self, _) =>
            {
                CollatorOptions options = ThisFormat<JsCollator>(self, Name, "resolvedOptions").Options;
                var result = new JsObject(realm.ObjectPrototype);
                result.CreateDataProperty("locale", "en-US");
                result.CreateDataProperty("usage", options.Usage);
                result.CreateDataProperty(
                    "sensitivity",
                    options.Collation.Sensitivity switch
                    {
                        TextFunctions.Sensitivity.Base => "base",
                        TextFunctions.Sensitivity.Accent => "accent",
                        TextFunctions.Sensitivity.Case => "case",
                        _ => "variant",
                    }
                );
                result.CreateDataProperty("ignorePunctuation", options.Collation.IgnorePunctuation);
                result.CreateDataProperty("collation", "default");
                result.CreateDataProperty("numeric", options.Collation.Numeric);
                result.CreateDataProperty("caseFirst", options.CaseFirst);
                return result.AsValue();
            }
        );
    }
}

/// <summary>An Intl.PluralRules: which form of a word a language takes with a number, as the number is written.</summary>
internal sealed class JsPluralRules : JsObject
{
    private const int OptionBytes = 160;

    public JsPluralRules(JsObject prototype, bool isOrdinal, NumberFormatOptions options, string language)
        : base(prototype)
    {
        Language = language;
        Heap.Allocate(OptionBytes);
        IsOrdinal = isOrdinal;
        Options = options;
    }

    public string Language { get; }

    public bool IsOrdinal { get; }

    public NumberFormatOptions Options { get; }

    public string Select(double value)
    {
        if (!double.IsFinite(value))
            return "other";
        string text = Options.Format(Math.Abs(value));
        Heap.StepText(text.Length);
        return PluralForms.Select(Language, IsOrdinal, text.Replace(",", "", StringComparison.Ordinal));
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(OptionBytes);
    }
}

/// <summary>An Intl.RelativeTimeFormat: "in 2 days", or "tomorrow" where English has a word and numeric is auto.</summary>
internal sealed class JsRelativeTimeFormat(JsObject prototype, string style, bool isAuto) : JsObject(prototype)
{
    private const int Second = 0;
    private const int Minute = 1;
    private const int Hour = 2;
    private const int Day = 3;
    private const int Quarter = 6;

    public static readonly string[] Units = ["second", "minute", "hour", "day", "week", "month", "quarter", "year"];

    private static readonly string[] s_short = ["sec.", "min.", "hr.", "day", "wk.", "mo.", "qtr.", "yr."];
    private static readonly string[] s_narrow = ["s", "m", "h", "d", "w", "mo", "q", "y"];
    private static readonly NumberFormatOptions s_number = new();

    public string Style { get; } = style;

    public bool IsAuto { get; } = isAuto;

    // The unit's index, singular or plural, -1 for any other text.
    public static int UnitOf(string name) =>
        Array.FindIndex(
            Units,
            unit =>
                name.StartsWith(unit, StringComparison.Ordinal)
                && (name.Length == unit.Length || (name.Length == unit.Length + 1 && name[^1] == 's'))
        );

    public IEnumerable<TextPart> Parts(double value, int unit)
    {
        if (IsAuto && Word(value, unit) is { } word)
        {
            yield return new TextPart("literal", word);
            yield break;
        }
        bool past = double.IsNegative(value);
        string number = s_number.Format(Math.Abs(value));
        if (!past)
            yield return new TextPart("literal", "in ");
        for (int i = 0; i < number.Length; )
        {
            int start = i;
            while (i < number.Length && char.IsAsciiDigit(number[i]))
                i++;
            string digits = number[start..i];
            yield return new TextPart(start > 0 && number[start - 1] == '.' ? "fraction" : "integer", digits);
            if (i < number.Length)
                yield return new TextPart(number[i] == '.' ? "decimal" : "group", number[i++].ToString());
        }
        bool one = number == "1";
        string name = Style switch
        {
            "narrow" => s_narrow[unit],
            "short" when unit is Day => one ? " day" : " days",
            "short" when unit is Quarter => one ? " qtr." : " qtrs.",
            "short" => " " + s_short[unit],
            _ => " " + Units[unit] + (one ? "" : "s"),
        };
        yield return new TextPart("literal", past ? name + " ago" : name);
    }

    private string? Word(double value, int unit)
    {
        // ICU takes a word for the number of two decimals the value rounds to.
        value = Math.Round(value * 100, MidpointRounding.AwayFromZero) / 100;
        string? which = value switch
        {
            0 => "this",
            1 => "next",
            -1 => "last",
            _ => null,
        };
        if (which is null || (value != 0 && unit is Second or Minute or Hour))
            return null;
        return unit switch
        {
            Second => "now",
            Day => value == 0 ? "today"
            : value > 0 ? "tomorrow"
            : "yesterday",
            Minute or Hour => $"{which} {Units[unit]}",
            _ => $"{which} {(Style == "long" ? Units[unit] : s_short[unit])}",
        };
    }
}

/// <summary>An Intl.ListFormat: "a, b, and c".</summary>
internal sealed class JsListFormat(JsObject prototype, string type, string style) : JsObject(prototype)
{
    public string Type { get; } = type;

    public string Style { get; } = style;

    public IEnumerable<TextPart> Parts(List<string> items)
    {
        string separator = Type == "unit" && Style == "narrow" ? " " : ", ";
        string word = Type switch
        {
            "disjunction" => "or ",
            "conjunction" when Style == "long" => "and ",
            "conjunction" when Style == "short" => "& ",
            _ => "",
        };
        for (int i = 0; i < items.Count; i++)
        {
            if (i > 0)
            {
                bool last = i == items.Count - 1;
                string between =
                    !last || word.Length == 0 ? separator
                    : items.Count == 2 ? " " + word
                    : separator + word;
                yield return new TextPart("literal", between);
            }
            yield return new TextPart("element", items[i]);
        }
    }
}

/// <summary>
/// How localeCompare or an Intl.Collator orders texts. The locale is en-US whatever is asked for, but its kn and kf
/// keywords choose as the options they stand for do.
/// </summary>
internal sealed record CollatorOptions(TextFunctions.CollationOptions Collation, string Usage, string CaseFirst)
{
    public static CollatorOptions Read(Realm realm, string locale, JsValue value, string owner)
    {
        bool numeric = Realm.LocaleKeyword(locale, "kn") is "" or "true";
        string caseFirst = Realm.LocaleKeyword(locale, "kf") is ("upper" or "lower") and { } keyword ? keyword : "false";
        string usage = "sort";
        var sensitivity = TextFunctions.Sensitivity.Variant;
        bool ignorePunctuation = false;
        if (!value.IsUndefined)
        {
            JsObject options = Operations.ToObject(realm, value);
            usage = Realm.IntlChoice(realm, options, owner, "usage", "sort", "search") ?? usage;
            JsValue numbers = options.Get("numeric");
            if (!numbers.IsUndefined)
                numeric = Operations.ToBoolean(numbers);
            caseFirst = Realm.IntlChoice(realm, options, owner, "caseFirst", "upper", "lower", "false") ?? caseFirst;
            sensitivity = Realm.IntlChoice(realm, options, owner, "sensitivity", "base", "accent", "case", "variant") switch
            {
                "base" => TextFunctions.Sensitivity.Base,
                "accent" => TextFunctions.Sensitivity.Accent,
                "case" => TextFunctions.Sensitivity.Case,
                _ => TextFunctions.Sensitivity.Variant,
            };
            ignorePunctuation = Operations.ToBoolean(options.Get("ignorePunctuation"));
        }
        return new CollatorOptions(
            new TextFunctions.CollationOptions(sensitivity, numeric, ignorePunctuation, caseFirst == "upper"),
            usage,
            caseFirst
        );
    }
}

/// <summary>An Intl.Collator: its resolved options.</summary>
internal sealed class JsCollator : JsObject
{
    private const int OptionBytes = 64;

    public JsCollator(JsObject prototype, CollatorOptions options)
        : base(prototype)
    {
        Heap.Allocate(OptionBytes);
        Options = options;
    }

    public CollatorOptions Options { get; }

    // The function the compare getter gives, made once.
    public NativeFunction? Bound { get; set; }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(OptionBytes);
        tracer.Visit(Bound);
    }
}

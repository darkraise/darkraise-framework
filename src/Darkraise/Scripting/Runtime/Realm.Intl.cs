using System.Globalization;
using System.Numerics;
using System.Text;

namespace Darkraise.Scripting.Runtime;

// Intl. Dates, numbers and plural forms are those of the languages IntlLocale knows; the other formats, and what is not known
// of a language, are en-US, which resolvedOptions names.
internal sealed partial class Realm
{
    private JsObject? _numberFormatPrototype;
    private NativeFunction? _numberFormatConstructor;

    // Those of the other formats, whose constructors hold them too.
    private readonly List<JsObject> _intlPrototypes = [];

    private void TraceIntl(HeapTracer tracer)
    {
        tracer.Visit(_numberFormatPrototype);
        tracer.Visit(_numberFormatConstructor);
        foreach (JsObject prototype in _intlPrototypes)
            tracer.Visit(prototype);
    }

    private void AddIntl()
    {
        var intl = new JsObject(ObjectPrototype);
        GlobalObject.Add("Intl", intl.AsValue(), PropertyFlags.Hidden);
        intl.Add(SymbolToStringTag, "Intl", PropertyFlags.Configurable);
        _numberFormatPrototype = new JsObject(ObjectPrototype);
        _numberFormatConstructor = new NativeFunction(
            this,
            "NumberFormat",
            0,
            static (realm, _, arguments) => realm.NewNumberFormat(arguments, realm._numberFormatConstructor!),
            static (realm, arguments, newTarget) => realm.NewNumberFormat(arguments, newTarget)
        );
        _numberFormatConstructor.Add("prototype", _numberFormatPrototype.AsValue(), PropertyFlags.None);
        _numberFormatPrototype.Add("constructor", _numberFormatConstructor.AsValue(), PropertyFlags.Hidden);
        intl.Add("NumberFormat", _numberFormatConstructor.AsValue(), PropertyFlags.Hidden);
        AddSupportedLocales(_numberFormatConstructor);
        Accessor(
            _numberFormatPrototype,
            "format",
            "format",
            static (realm, self, _) =>
            {
                JsNumberFormat format = ThisNumberFormat(self, "format");
                // Not the format, which a page can hang things on that a measurement does not see from here.
                NumberFormatOptions options = format.Options;
                return (
                    format.Bound ??= new NativeFunction(
                        realm,
                        "",
                        1,
                        (r, _, arguments) => JsNumberFormat.Format(r, options, Argument(arguments, 0))
                    )
                ).AsValue();
            }
        );
        Method(
            _numberFormatPrototype,
            "resolvedOptions",
            0,
            static (realm, self, _) => ThisNumberFormat(self, "resolvedOptions").ResolvedOptions(realm).AsValue()
        );
        Method(
            _numberFormatPrototype,
            "formatToParts",
            1,
            static (realm, self, arguments) =>
            {
                NumberFormatOptions options = ThisNumberFormat(self, "formatToParts").Options;
                string text = JsNumberFormat.Format(realm, options, Argument(arguments, 0)).AsString();
                return PartsArray(realm, options.PartsOf(text)).AsValue();
            }
        );
        _numberFormatPrototype.Add(SymbolToStringTag, "Intl.NumberFormat", PropertyFlags.Configurable);
        AddLocale(intl);
        AddDateTimeFormat(intl);
        AddPluralRules(intl);
        AddRelativeTimeFormat(intl);
        AddListFormat(intl);
        AddCollator(intl);
    }

    private delegate JsObject MakeFormat(Realm realm, JsObject prototype, List<string> locales, JsValue options);

    // A format's constructor and prototype. A constructor that may be called without `new` makes its object all the same.
    private JsObject AddFormat(JsObject intl, string name, bool callable, MakeFormat make)
    {
        var prototype = new JsObject(ObjectPrototype);
        _intlPrototypes.Add(prototype);
        NativeFunction constructor = null!;
        constructor = new NativeFunction(
            this,
            name,
            0,
            (realm, _, arguments) =>
                callable ? New(realm, arguments, constructor) : throw JsException.Type($"Constructor Intl.{name} requires 'new'"),
            New
        );
        constructor.Add("prototype", prototype.AsValue(), PropertyFlags.None);
        prototype.Add("constructor", constructor.AsValue(), PropertyFlags.Hidden);
        prototype.Add(SymbolToStringTag, $"Intl.{name}", PropertyFlags.Configurable);
        intl.Add(name, constructor.AsValue(), PropertyFlags.Hidden);
        AddSupportedLocales(constructor);
        return prototype;

        JsValue New(Realm realm, ReadOnlySpan<JsValue> arguments, JsObject newTarget)
        {
            JsObject target = PrototypeFor(newTarget, prototype);
            List<string> locales = Locales(realm, Argument(arguments, 0));
            JsValue options = Argument(arguments, 1);
            if (options.IsNull && name != "ListFormat")
                throw JsException.Type($"Intl.{name} called on null or undefined");
            return make(realm, target, locales, options).AsValue();
        }
    }

    private void AddSupportedLocales(JsObject constructor) =>
        Method(
            constructor,
            "supportedLocalesOf",
            1,
            static (realm, _, arguments) =>
            {
                var supported = new JsArray(realm.ArrayPrototype);
                foreach (string locale in Locales(realm, Argument(arguments, 0)))
                {
                    if (IntlLocale.Find(locale) is not null)
                        supported.Append(locale);
                }
                return supported.AsValue();
            }
        );

    private static T ThisFormat<T>(JsValue self, string name, string method)
        where T : JsObject =>
        self.ObjectOrNull as T
        ?? throw JsException.Type(
            $"Method Intl.{name}.prototype.{method} called on incompatible receiver {Operations.DescribeTyped(self)}"
        );

    // An option that is one of a few texts, null when it is not given.
    internal static string? IntlChoice(
        Realm realm,
        JsObject options,
        string owner,
        string name,
        params ReadOnlySpan<string> allowed
    )
    {
        JsValue value = options.Get(name);
        if (value.IsUndefined)
            return null;
        string text = Operations.ToString(realm, value);
        return allowed.Contains(text)
            ? text
            : throw JsException.Range($"Value {Operations.Shortened(text)} out of range for {owner} options property {name}");
    }

    private static JsArray PartsArray(Realm realm, IEnumerable<TextPart> parts, string? unit = null)
    {
        var array = new JsArray(realm.ArrayPrototype);
        foreach ((string type, string value) in parts)
        {
            var part = new JsObject(realm.ObjectPrototype);
            part.CreateDataProperty("type", type);
            part.CreateDataProperty("value", Allocated(value));
            if (unit is not null && type != "literal")
                part.CreateDataProperty("unit", unit);
            array.Append(part.AsValue());
        }
        return array;
    }

    private static JsNumberFormat ThisNumberFormat(JsValue self, string method) =>
        self.ObjectOrNull as JsNumberFormat
        ?? throw JsException.Type(
            $"Method Intl.NumberFormat.prototype.{method} called on incompatible receiver {Operations.DescribeTyped(self)}"
        );

    private JsValue NewNumberFormat(ReadOnlySpan<JsValue> arguments, JsObject newTarget)
    {
        List<string> locales = Locales(this, Argument(arguments, 0));
        var format = new JsNumberFormat(
            PrototypeFor(newTarget, _numberFormatPrototype!),
            NumberFormatOptions.Read(this, Argument(arguments, 1), locales)
        );
        return format.AsValue();
    }

    public string FormatLocale(double x, JsValue locales, JsValue options)
    {
        List<string> asked = Locales(this, locales);
        return NumberFormatOptions.Read(this, options, asked).Format(x);
    }

    // The requested locales in their canonical form, each once.
    private static List<string> Locales(Realm realm, JsValue value)
    {
        var locales = new List<string>();
        if (value.IsUndefined)
            return locales;
        if (value.IsString)
            locales.Add(CheckLocale(value.AsStringUnchecked));
        else if (value.ObjectOrNull is JsLocale one)
            locales.Add(one.Tag);
        else
        {
            JsObject list = Operations.ToObject(realm, value);
            long length = Operations.LengthOf(realm, list);
            for (long i = 0; i < length; i++)
            {
                Heap.Step();
                JsValue item = list.Get(NumberFormatter.ToString((uint)i));
                if (!item.IsString && !item.IsObject)
                    throw JsException.Type("Language ID should be string or object.");
                Heap.Allocate(Heap.ValueBytes);
                string tag = item.ObjectOrNull is JsLocale known ? known.Tag : CheckLocale(Operations.ToString(realm, item));
                Heap.Step(1 + locales.Count / 16);
                if (!locales.Contains(tag))
                    locales.Add(tag);
            }
        }
        return locales;
    }

    private static string FirstLocale(Realm realm, JsValue value) => Locales(realm, value) is [string first, ..] ? first : "";

    private static string CheckLocale(string tag)
    {
        Heap.StepText(tag.Length);
        return IsLocale(tag)
            ? LanguageTag.Parse(tag).ToString()
            : throw JsException.Range("Incorrect locale information provided");
    }

    private static bool IsAlphanumeric(ReadOnlySpan<char> part)
    {
        foreach (char c in part)
        {
            if (!char.IsAsciiLetterOrDigit(c))
                return false;
        }
        return true;
    }

    // A Unicode locale identifier: a language, a script, a region and variants, then extensions, each a letter or a digit
    // with subtags of its own, and private use to the end.
    private static bool IsLocale(string tag)
    {
        int index = 0;
        char extension = '\0';
        bool open = false;
        int last = 0;
        foreach (Range range in tag.AsSpan().Split('-'))
        {
            ReadOnlySpan<char> part = tag.AsSpan(range);
            if (part.Length is 0 or > 8 || !IsAlphanumeric(part))
                return false;
            if (index++ == 0)
            {
                if (part.Length is 1 or 4 || part.ContainsAnyInRange('0', '9'))
                    return false;
                continue;
            }
            if (part.Length == 1 && extension != 'x')
            {
                if (open)
                    return false;
                extension = char.ToLowerInvariant(part[0]);
                open = true;
                continue;
            }
            open = false;
            if (extension != '\0')
                continue;
            int kind =
                part.Length == 4 && !part.ContainsAnyInRange('0', '9') ? 1
                : part.Length == 2 && !part.ContainsAnyInRange('0', '9') ? 2
                : part.Length == 3 && !part.ContainsAnyExceptInRange('0', '9') ? 2
                : part.Length >= 5 || (part.Length == 4 && char.IsAsciiDigit(part[0])) ? 3
                : 0;
            // One script, one region, then the variants.
            if (kind <= last && kind != 3)
                return false;
            last = kind;
        }
        return !open;
    }

    // The value of a keyword of a locale's `u` extension: "" when it has none, null when it is not there.
    internal static string? LocaleKeyword(string locale, string key)
    {
        Heap.StepText(locale.Length);
        int start = locale.IndexOf("-u-", StringComparison.OrdinalIgnoreCase);
        int privateUse = locale.IndexOf("-x-", StringComparison.OrdinalIgnoreCase);
        if (start < 0 || (privateUse >= 0 && privateUse < start))
            return null;
        ReadOnlySpan<char> tag = locale.AsSpan(start + 3);
        bool isFound = false;
        foreach (Range range in tag.Split('-'))
        {
            ReadOnlySpan<char> part = tag[range];
            if (isFound)
                return part.Length > 2 ? part.ToString().ToLowerInvariant() : "";
            if (part.Length <= 1)
                return null;
            isFound = part.Equals(key, StringComparison.OrdinalIgnoreCase);
        }
        return isFound ? "" : null;
    }
}

/// <summary>An Intl.NumberFormat: its resolved options.</summary>
internal sealed class JsNumberFormat(JsObject prototype, NumberFormatOptions options) : JsObject(prototype)
{
    public NumberFormatOptions Options { get; } = options;

    // The function the format getter gives, made once.
    public NativeFunction? Bound { get; set; }

    public static JsValue Format(Realm realm, NumberFormatOptions options, JsValue value)
    {
        string text = options.Format(Operations.NumericToNumber(Operations.ToNumeric(realm, value)));
        Heap.Allocate(Heap.StringBytes(text.Length));
        return text;
    }

    public JsObject ResolvedOptions(Realm realm)
    {
        var result = new JsObject(realm.ObjectPrototype);
        result.CreateDataProperty("locale", Options.Locale.Tag);
        result.CreateDataProperty("numberingSystem", "latn");
        result.CreateDataProperty("style", Options.Style);
        if (Options.Currency is { } currency)
        {
            result.CreateDataProperty("currency", currency);
            result.CreateDataProperty("currencyDisplay", Options.CurrencyDisplay);
            result.CreateDataProperty("currencySign", Options.CurrencySign);
        }
        Options.AddDigits(result);
        result.CreateDataProperty("useGrouping", Options.Grouping == "false" ? JsValue.False : Options.Grouping);
        result.CreateDataProperty("notation", Options.Notation);
        if (Options.Notation == "compact")
            result.CreateDataProperty("compactDisplay", Options.CompactDisplay);
        result.CreateDataProperty("signDisplay", Options.SignDisplay);
        Options.AddRounding(result);
        return result;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Bound);
    }
}

/// <summary>
/// The options of a number format, read as ECMA-402 reads them, and the en-US text they give: the value's shortest
/// decimal digits, rounded half away from zero unless a mode is asked for, grouped in threes.
/// </summary>
internal sealed class NumberFormatOptions
{
    private static readonly Dictionary<string, (string Symbol, string Narrow, string Name, int Digits)> s_currencies = new(
        StringComparer.Ordinal
    )
    {
        ["USD"] = ("$", "$", "US dollars", 2),
        ["EUR"] = ("€", "€", "euros", 2),
        ["GBP"] = ("£", "£", "British pounds", 2),
        ["JPY"] = ("¥", "¥", "Japanese yen", 0),
        ["CNY"] = ("CN¥", "¥", "Chinese yuan", 2),
        ["INR"] = ("₹", "₹", "Indian rupees", 2),
        ["CAD"] = ("CA$", "$", "Canadian dollars", 2),
        ["AUD"] = ("A$", "$", "Australian dollars", 2),
        ["KRW"] = ("₩", "₩", "South Korean won", 0),
        ["VND"] = ("₫", "₫", "Vietnamese dong", 0),
        ["CHF"] = ("CHF", "CHF", "Swiss francs", 2),
        ["BRL"] = ("R$", "R$", "Brazilian reals", 2),
        ["MXN"] = ("MX$", "$", "Mexican pesos", 2),
        ["TWD"] = ("NT$", "$", "New Taiwan dollars", 2),
        ["HKD"] = ("HK$", "$", "Hong Kong dollars", 2),
        ["NZD"] = ("NZ$", "$", "New Zealand dollars", 2),
        ["ILS"] = ("₪", "₪", "Israeli new shekels", 2),
        ["PHP"] = ("₱", "₱", "Philippine pesos", 2),
        ["PLN"] = ("PLN", "zł", "Polish zlotys", 2),
        ["RUB"] = ("RUB", "₽", "Russian rubles", 2),
        ["TRY"] = ("TRY", "₺", "Turkish Lira", 2),
        ["SEK"] = ("SEK", "kr", "Swedish kronor", 2),
        ["DKK"] = ("DKK", "kr", "Danish kroner", 2),
        ["NOK"] = ("NOK", "kr", "Norwegian kroner", 2),
        ["CZK"] = ("CZK", "Kč", "Czech korunas", 2),
        ["HUF"] = ("HUF", "Ft", "Hungarian forints", 2),
        ["UAH"] = ("UAH", "₴", "Ukrainian hryvnias", 2),
        ["RON"] = ("RON", "lei", "Romanian lei", 2),
        ["IDR"] = ("IDR", "Rp", "Indonesian rupiahs", 2),
        ["SGD"] = ("SGD", "$", "Singapore dollars", 2),
        ["ZAR"] = ("ZAR", "R", "South African rand", 2),
    };

    public IntlLocale Locale { get; private set; } = IntlLocale.English;
    public string Style { get; private set; } = "decimal";
    public string? Currency { get; private set; }
    public string CurrencyDisplay { get; private set; } = "symbol";
    public string CurrencySign { get; private set; } = "standard";
    public int MinimumIntegerDigits { get; private set; } = 1;
    public int MinimumFractionDigits { get; private set; }
    public int MaximumFractionDigits { get; private set; } = 3;

    // Which digits round the value: those of the fraction, the significant ones, or both, by the rounding priority.
    public bool Fraction { get; private set; } = true;
    public bool Significant { get; private set; }
    public int MinimumSignificantDigits { get; private set; } = 1;
    public int MaximumSignificantDigits { get; private set; } = 21;
    public string Grouping { get; private set; } = "auto";
    public string Notation { get; private set; } = "standard";
    public string CompactDisplay { get; private set; } = "short";
    public string SignDisplay { get; private set; } = "auto";
    public string RoundingMode { get; private set; } = "halfExpand";
    public string RoundingPriority { get; private set; } = "auto";
    public string TrailingZeroDisplay { get; private set; } = "auto";

    public static NumberFormatOptions Read(Realm realm, JsValue value, IReadOnlyList<string> locales)
    {
        NumberFormatOptions options = Read(realm, value);
        IntlLocale locale = IntlLocale.Resolve(locales);
        // The words of compact numbers and the names of currencies are known in English alone.
        options.Locale =
            locale.Shapes is not null
            && (options.Notation != "standard" || options.Currency is not null && options.CurrencyDisplay == "name")
                ? IntlLocale.English
                : locale;
        return options;
    }

    public static NumberFormatOptions Read(Realm realm, JsValue value)
    {
        var options = new NumberFormatOptions();
        if (value.IsUndefined)
            return options;
        JsObject obj = Operations.ToObject(realm, value);
        options.Style = Choice(realm, obj, "style", "decimal", "decimal", "percent", "currency", "unit");
        if (options.Style == "unit")
            throw JsException.Range("The unit style is not supported");
        JsValue currency = obj.Get("currency");
        if (!currency.IsUndefined)
        {
            string code = Operations.ToString(realm, currency);
            if (code.Length != 3 || !code.All(char.IsAsciiLetter))
                throw JsException.Range($"Invalid currency code : {Operations.Shortened(code)}");
            options.Currency = code.ToUpperInvariant();
        }
        options.CurrencyDisplay = Choice(realm, obj, "currencyDisplay", "symbol", "code", "symbol", "narrowSymbol", "name");
        options.CurrencySign = Choice(realm, obj, "currencySign", "standard", "standard", "accounting");
        if (options.Style == "currency" && options.Currency is null)
            throw JsException.Type("Currency code is required with currency style.");
        if (options.Style != "currency")
            options.Currency = null;
        options.Notation = Choice(realm, obj, "notation", "standard", "standard", "scientific", "engineering", "compact");

        int currencyDigits =
            options.Currency is { } code3 && s_currencies.TryGetValue(code3, out var known) ? known.Digits
            : options.Currency is "CLP" or "ISK" or "PYG" or "UGX" or "XAF" or "XOF" or "XPF" ? 0
            : options.Currency is "BHD" or "IQD" or "JOD" or "KWD" or "LYD" or "OMR" or "TND" ? 3
            : 2;
        int defaultMin = options.Style == "currency" && options.Notation == "standard" ? currencyDigits : 0;
        int defaultMax =
            options.Style == "currency" && options.Notation == "standard" ? currencyDigits
            : options.Style == "percent" ? 0
            : 3;
        options.MinimumIntegerDigits = Digits(realm, obj, "minimumIntegerDigits", 1, 21, 1);
        JsValue minFraction = obj.Get("minimumFractionDigits");
        JsValue maxFraction = obj.Get("maximumFractionDigits");
        JsValue minSignificant = obj.Get("minimumSignificantDigits");
        JsValue maxSignificant = obj.Get("maximumSignificantDigits");
        options.RoundingMode = Choice(
            realm,
            obj,
            "roundingMode",
            "halfExpand",
            "ceil",
            "floor",
            "expand",
            "trunc",
            "halfCeil",
            "halfFloor",
            "halfExpand",
            "halfTrunc",
            "halfEven"
        );
        options.RoundingPriority = Choice(realm, obj, "roundingPriority", "auto", "auto", "morePrecision", "lessPrecision");
        options.TrailingZeroDisplay = Choice(realm, obj, "trailingZeroDisplay", "auto", "auto", "stripIfInteger");
        bool hasSignificant = !minSignificant.IsUndefined || !maxSignificant.IsUndefined;
        bool hasFraction = !minFraction.IsUndefined || !maxFraction.IsUndefined;
        bool both = options.RoundingPriority != "auto";
        options.Significant = both || hasSignificant;
        options.Fraction = both || !hasSignificant;
        if (options.Significant)
        {
            options.MinimumSignificantDigits = Digits(realm, minSignificant, "minimumSignificantDigits", 1, 21, 1);
            options.MaximumSignificantDigits = Digits(
                realm,
                maxSignificant,
                "maximumSignificantDigits",
                options.MinimumSignificantDigits,
                21,
                21
            );
        }
        if (!both && !hasSignificant && !hasFraction && options.Notation == "compact")
        {
            // Compact notation's own rounding: two significant digits below 100, whole numbers above.
            options.Significant = true;
            options.MaximumSignificantDigits = 2;
            options.MaximumFractionDigits = 0;
            options.RoundingPriority = "morePrecision";
        }
        else if (options.Fraction)
        {
            int? min = minFraction.IsUndefined ? null : Digits(realm, minFraction, "minimumFractionDigits", 0, 100, 0);
            int? max = maxFraction.IsUndefined ? null : Digits(realm, maxFraction, "maximumFractionDigits", 0, 100, 0);
            int resolvedMin = min ?? Math.Min(defaultMin, max ?? defaultMin);
            int resolvedMax = max ?? Math.Max(defaultMax, resolvedMin);
            if (resolvedMin > resolvedMax)
                throw JsException.Range("maximumFractionDigits value is out of range.");
            (options.MinimumFractionDigits, options.MaximumFractionDigits) = (resolvedMin, resolvedMax);
        }
        options.CompactDisplay = Choice(realm, obj, "compactDisplay", "short", "short", "long");
        JsValue grouping = obj.Get("useGrouping");
        string defaultGrouping = options.Notation == "compact" ? "min2" : "auto";
        options.Grouping =
            grouping.IsUndefined ? defaultGrouping
            : grouping.IsBoolean ? (grouping.AsBoolean() ? "always" : "false")
            : Operations.ToString(realm, grouping) switch
            {
                "always" => "always",
                "auto" => "auto",
                "min2" => "min2",
                "true" or "false" => defaultGrouping,
                var other => throw JsException.Range(
                    $"Value {Operations.Shortened(other)} out of range for Intl.NumberFormat options property useGrouping"
                ),
            };
        options.SignDisplay = Choice(realm, obj, "signDisplay", "auto", "auto", "never", "always", "exceptZero", "negative");
        return options;
    }

    private static string Choice(Realm realm, JsObject obj, string name, string fallback, params string[] allowed)
    {
        JsValue value = obj.Get(name);
        if (value.IsUndefined)
            return fallback;
        string text = Operations.ToString(realm, value);
        return Array.IndexOf(allowed, text) >= 0
            ? text
            : throw JsException.Range(
                $"Value {Operations.Shortened(text)} out of range for Intl.NumberFormat options property {name}"
            );
    }

    private static int Digits(Realm realm, JsObject obj, string name, int min, int max, int fallback) =>
        Digits(realm, obj.Get(name), name, min, max, fallback);

    private static int Digits(Realm realm, JsValue value, string name, int min, int max, int fallback)
    {
        if (value.IsUndefined)
            return fallback;
        double number = Operations.NumericToNumber(Operations.ToNumeric(realm, value));
        if (double.IsNaN(number) || number < min || number > max)
            throw JsException.Range($"{name} value is out of range.");
        return (int)Math.Floor(number);
    }

    public void AddDigits(JsObject result)
    {
        result.CreateDataProperty("minimumIntegerDigits", MinimumIntegerDigits);
        if (Fraction)
        {
            result.CreateDataProperty("minimumFractionDigits", MinimumFractionDigits);
            result.CreateDataProperty("maximumFractionDigits", MaximumFractionDigits);
        }
        if (Significant)
        {
            result.CreateDataProperty("minimumSignificantDigits", MinimumSignificantDigits);
            result.CreateDataProperty("maximumSignificantDigits", MaximumSignificantDigits);
        }
    }

    public void AddRounding(JsObject result)
    {
        result.CreateDataProperty("roundingIncrement", 1);
        result.CreateDataProperty("roundingMode", RoundingMode);
        result.CreateDataProperty("roundingPriority", RoundingPriority);
        result.CreateDataProperty("trailingZeroDisplay", TrailingZeroDisplay);
    }

    // The text of a number.

    public string Format(double x)
    {
        bool negative = double.IsNegative(x);
        string body;
        bool zero;
        if (double.IsNaN(x))
        {
            body = Locale.Shapes?.NotANumber ?? "NaN";
            zero = false;
            negative = false;
        }
        else if (double.IsInfinity(x))
        {
            body = "∞";
            zero = false;
        }
        else
            (body, zero) = Digits(Math.Abs(x), negative);
        bool showMinus = SignDisplay switch
        {
            "never" => false,
            "exceptZero" or "negative" => negative && !zero,
            _ => negative,
        };
        bool showPlus =
            !negative
            && SignDisplay switch
            {
                "always" => true,
                "exceptZero" => !zero && !double.IsNaN(x),
                _ => false,
            };
        if (Locale.Shapes is { } shapes)
            return LocalText(shapes, body, showMinus, showPlus);
        if (Style == "percent")
            body += "%";
        if (Style == "currency")
            return CurrencyText(body, showMinus, showPlus);
        return (
                showMinus ? "-"
                : showPlus ? "+"
                : ""
            ) + body;
    }

    private string LocalText(LocaleShapes shapes, string body, bool minus, bool plus)
    {
        if (Style == "decimal")
            return (
                    minus ? shapes.Minus
                    : plus ? shapes.Minus[..^1] + "+"
                    : ""
                ) + body;
        string pattern;
        string symbol = "";
        if (Style == "percent")
            pattern = minus || plus ? shapes.NegativePercent : shapes.Percent;
        else
        {
            symbol = CurrencyDisplay == "code" ? Currency! : shapes.SymbolOf(Currency!, CurrencyDisplay == "narrowSymbol");
            // What stands between a symbol and the digits depends on the symbol's side to them; NaN and infinity have none.
            bool isBefore = shapes.Money[0].IndexOf(LocaleShapes.First) < shapes.Money[0].IndexOf(LocaleShapes.Second);
            bool isWord = char.IsLetter(isBefore ? symbol[^1] : symbol[0]) && char.IsDigit(isBefore ? body[0] : body[^1]);
            int kind =
                !minus && !plus ? 0
                : minus && CurrencySign == "accounting" ? 2
                : 1;
            pattern = shapes.Money[(isWord ? 3 : 0) + kind];
        }
        var text = new StringBuilder();
        for (int i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] == LocaleShapes.First)
                text.Append(symbol);
            else if (pattern[i] == LocaleShapes.Second)
                text.Append(body);
            else if (plus && pattern.AsSpan(i).StartsWith(shapes.Minus))
            {
                text.Append(shapes.Minus.AsSpan(0, shapes.Minus.Length - 1)).Append('+');
                i += shapes.Minus.Length - 1;
            }
            else
                text.Append(pattern[i]);
        }
        return text.ToString();
    }

    private string PointOf(LocaleShapes? shapes) =>
        shapes is null ? "."
        : Style == "currency" ? shapes.MoneyPoint
        : shapes.Point;

    private string SeparatorOf(LocaleShapes? shapes) =>
        shapes is null ? ","
        : Style == "currency" ? shapes.MoneySeparator
        : shapes.Separator;

    /// <summary>The parts of a text this format gave, by the types formatToParts has for them.</summary>
    public IEnumerable<TextPart> PartsOf(string text)
    {
        LocaleShapes? shapes = Locale.Shapes;
        string point = PointOf(shapes);
        string separator = SeparatorOf(shapes);
        (string Text, string Type)[] known =
        [
            (shapes?.NotANumber ?? "NaN", "nan"),
            ("∞", "infinity"),
            (shapes?.Minus ?? "-", "minusSign"),
            ("+", "plusSign"),
            ("%", "percentSign"),
        ];
        bool hasPoint = false;
        bool isExponent = false;
        int start = 0;
        int at = 0;
        while (at < text.Length)
        {
            if (char.IsAsciiDigit(text[at]))
            {
                int first = at;
                while (at < text.Length && char.IsAsciiDigit(text[at]))
                    at++;
                if (first > start)
                    foreach (TextPart part in Words(text[start..first], isLast: false))
                        yield return part;
                yield return new TextPart(
                    isExponent ? "exponentInteger"
                        : hasPoint ? "fraction"
                        : "integer",
                    text[first..at]
                );
                bool goesOn = at + 1 < text.Length;
                if (goesOn && !hasPoint && Stands(separator) && char.IsAsciiDigit(text[at + separator.Length]))
                {
                    yield return new TextPart("group", separator);
                    at += separator.Length;
                }
                else if (goesOn && !hasPoint && Stands(point) && char.IsAsciiDigit(text[at + point.Length]))
                {
                    hasPoint = true;
                    yield return new TextPart("decimal", point);
                    at += point.Length;
                }
                else if (goesOn && Notation is "scientific" or "engineering" && Stands("E"))
                {
                    isExponent = true;
                    yield return new TextPart("exponentSeparator", "E");
                    at++;
                    if (Stands("-"))
                    {
                        yield return new TextPart("exponentMinusSign", "-");
                        at++;
                    }
                }
                start = at;
                continue;
            }
            int found = Array.FindIndex(known, one => Stands(one.Text));
            if (found < 0)
            {
                at++;
                continue;
            }
            if (at > start)
                foreach (TextPart part in Words(text[start..at], isLast: false))
                    yield return part;
            yield return new TextPart(known[found].Type, known[found].Text);
            start = at += known[found].Text.Length;
        }
        foreach (TextPart part in Words(text[start..], isLast: true))
            yield return part;

        bool Stands(string piece) => piece.Length > 0 && string.CompareOrdinal(text, at, piece, 0, piece.Length) == 0;

        TextPart Other(string piece) =>
            Style == "currency" && piece.AsSpan().ContainsAnyExcept(" \u00a0\u202f()")
                ? new TextPart("currency", piece)
                : new TextPart("literal", piece);

        // What stands beside the digits: a space, a currency and, behind them, a word of compact numbers.
        IEnumerable<TextPart> Words(string rest, bool isLast)
        {
            int from = 0;
            while (from < rest.Length)
            {
                bool isSpace = " \u00a0\u202f()".Contains(rest[from]);
                int to = from;
                while (to < rest.Length && " \u00a0\u202f()".Contains(rest[to]) == isSpace)
                    to++;
                string piece = rest[from..to];
                yield return isSpace ? new TextPart("literal", piece)
                : isLast && Notation == "compact" ? new TextPart("compact", piece)
                : Other(piece);
                from = to;
            }
        }
    }

    private string CurrencyText(string body, bool minus, bool plus)
    {
        string code = Currency!;
        bool isKnown = s_currencies.TryGetValue(code, out var known);
        if (CurrencyDisplay == "name")
            return $"{(minus ? "-" : plus ? "+" : "")}{body} {(isKnown ? known.Name : code)}";
        string symbol = !isKnown
            ? code
            : CurrencyDisplay switch
            {
                "code" => code,
                "narrowSymbol" => known.Narrow,
                _ => known.Symbol,
            };
        // A symbol of letters is set apart from the digits by a no-break space.
        string money = char.IsAsciiLetter(symbol[^1]) && char.IsAsciiDigit(body[0]) ? $"{symbol}\u00a0{body}" : symbol + body;
        if (minus && CurrencySign == "accounting")
            return $"({money})";
        return (
                minus ? "-"
                : plus ? "+"
                : ""
            ) + money;
    }

    // The digits of a finite, non-negative value, and whether they round to zero.
    private (string Text, bool Zero) Digits(double x, bool negative)
    {
        (BigInteger mantissa, int exponent) = Decimal(x);
        if (Style == "percent")
            exponent += 2;
        int powerOfTen = 0;
        if (Notation is "scientific" or "engineering")
        {
            if (mantissa.IsZero)
                return (Rounded(mantissa, exponent, negative).Text + "E0", true);
            int magnitude = exponent + mantissa.ToString(CultureInfo.InvariantCulture).Length - 1;
            int step = Notation == "engineering" ? 3 : 1;
            powerOfTen = (int)Math.Floor(magnitude / (double)step) * step;
            // Rounding can carry into another digit: 9.9995 is 1E1, not 10E0.
            if (IntegerDigits(mantissa, exponent - powerOfTen, negative) > step)
                powerOfTen += step;
            (string text, bool zero) = Rounded(mantissa, exponent - powerOfTen, negative);
            return (string.Create(CultureInfo.InvariantCulture, $"{text}E{powerOfTen}"), zero);
        }
        string suffix = "";
        if (Notation == "compact" && !mantissa.IsZero)
        {
            int magnitude = exponent + mantissa.ToString(CultureInfo.InvariantCulture).Length - 1;
            int scale = Math.Clamp(magnitude / 3, 0, 4);
            // Rounding can carry into the next scale: 999.9995 is 1K, 999,950 is 1M.
            while (scale < 4 && IntegerDigits(mantissa, exponent - scale * 3, negative) > 3)
                scale++;
            exponent -= scale * 3;
            if (scale > 0)
            {
                suffix =
                    CompactDisplay == "long"
                        ? scale switch
                        {
                            1 => " thousand",
                            2 => " million",
                            3 => " billion",
                            _ => " trillion",
                        }
                        : scale switch
                        {
                            1 => "K",
                            2 => "M",
                            3 => "B",
                            _ => "T",
                        };
            }
        }
        (string digits, bool isZero) = Rounded(mantissa, exponent, negative);
        return (digits + suffix, isZero);
    }

    // The shortest decimal digits of x as mantissa × 10^exponent.
    private static (BigInteger Mantissa, int Exponent) Decimal(double x)
    {
        if (x == 0)
            return (BigInteger.Zero, 0);
        (string digits, int n) = NumberFormatter.ShortestDigits(x);
        return (BigInteger.Parse(digits, CultureInfo.InvariantCulture), n - digits.Length);
    }

    // How many digits a rounded value has before its point, without the zeros minimumIntegerDigits puts there.
    private int IntegerDigits(BigInteger mantissa, int exponent, bool negative)
    {
        ReadOnlySpan<char> text = Rounded(mantissa, exponent, negative, padded: false).Text;
        int point = text.IndexOf('.');
        ReadOnlySpan<char> integer = point < 0 ? text : text[..point];
        return integer.Length - integer.Count(',');
    }

    private (string Text, bool Zero) Rounded(BigInteger mantissa, int exponent, bool negative, bool padded = true)
    {
        int length = mantissa.IsZero ? 1 : mantissa.ToString(CultureInfo.InvariantCulture).Length;
        int significantFraction = MaximumSignificantDigits - (exponent + length);
        // With both, the digits that keep more of the value or less of it, as asked.
        bool significant =
            Significant && (!Fraction || significantFraction >= MaximumFractionDigits == (RoundingPriority == "morePrecision"));
        (BigInteger scaled, int fraction) = Round(
            mantissa,
            exponent,
            significant ? significantFraction : MaximumFractionDigits,
            negative
        );
        bool zero = scaled.IsZero;
        if (zero)
            fraction = 0;
        string text = scaled.ToString(CultureInfo.InvariantCulture);
        int minFraction =
            !significant ? MinimumFractionDigits
            : zero ? MinimumSignificantDigits - 1
            // A carry (999 to 1000) leaves one more integer digit and one less fraction digit to show.
            : MinimumSignificantDigits - (text.Length - fraction);
        // Trailing zeros past the minimum go.
        while (fraction > Math.Max(minFraction, 0) && text.Length > 1 && text[^1] == '0')
        {
            text = text[..^1];
            fraction--;
        }
        while (fraction < minFraction)
        {
            text += "0";
            fraction++;
        }
        if (fraction < 0)
        {
            text += new string('0', -fraction);
            fraction = 0;
        }
        if (text.Length <= fraction)
            text = new string('0', fraction - text.Length + 1) + text;
        string integer = text[..^fraction];
        if (fraction == 0)
            integer = text;
        string fractionText = fraction > 0 ? text[^fraction..] : "";
        if (TrailingZeroDisplay == "stripIfInteger" && !fractionText.AsSpan().ContainsAnyExcept('0'))
            fractionText = "";
        if (padded && integer.Length < MinimumIntegerDigits)
            integer = new string('0', MinimumIntegerDigits - integer.Length) + integer;
        var result = new StringBuilder();
        LocaleShapes? shapes = padded ? Locale.Shapes : null;
        bool group = Grouping switch
        {
            "false" => false,
            "min2" => integer.Length >= 5,
            "auto" when Notation == "compact" => integer.Length >= 5,
            "auto" when shapes is not null => integer.Length >= shapes.FirstGrouped,
            _ => true,
        };
        int higher = shapes?.HigherGroup ?? 3;
        for (int i = 0; i < integer.Length; i++)
        {
            int left = integer.Length - i;
            if (group && i > 0 && left >= 3 && (left - 3) % higher == 0)
                result.Append(SeparatorOf(shapes));
            result.Append(integer[i]);
        }
        if (fractionText.Length > 0)
            result.Append(PointOf(shapes)).Append(fractionText);
        return (result.ToString(), zero);
    }

    // mantissa × 10^exponent × 10^digits, rounded by the mode, with the number of fraction digits it holds.
    private (BigInteger Scaled, int Fraction) Round(BigInteger mantissa, int exponent, int digits, bool negative)
    {
        int shift = exponent + digits;
        if (shift >= 0)
            return (mantissa * BigInteger.Pow(10, shift), digits);
        BigInteger divisor = BigInteger.Pow(10, -shift);
        BigInteger quotient = BigInteger.DivRem(mantissa, divisor, out BigInteger remainder);
        int half = (remainder * 2).CompareTo(divisor);
        bool away = RoundingMode switch
        {
            "ceil" => !negative,
            "floor" => negative,
            "expand" => true,
            "trunc" => false,
            "halfCeil" => half > 0 || (half == 0 && !negative),
            "halfFloor" => half > 0 || (half == 0 && negative),
            "halfTrunc" => half > 0,
            "halfEven" => half > 0 || (half == 0 && !quotient.IsEven),
            _ => half >= 0,
        };
        if (away && !remainder.IsZero)
            quotient += 1;
        return (quotient, digits);
    }
}

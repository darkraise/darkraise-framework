using System.Globalization;
using System.Numerics;
using System.Text;

namespace Darkraise.Scripting.Runtime;

// Intl with NumberFormat, always in en-US: a page's other locales are read and formatted as en-US.
internal sealed partial class Realm
{
    private JsObject? _numberFormatPrototype;
    private NativeFunction? _numberFormatConstructor;

    private void TraceIntl(HeapTracer tracer)
    {
        tracer.Visit(_numberFormatPrototype);
        tracer.Visit(_numberFormatConstructor);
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
        Method(
            _numberFormatConstructor,
            "supportedLocalesOf",
            1,
            static (realm, _, arguments) =>
            {
                var supported = new JsArray(realm.ArrayPrototype);
                foreach (string locale in Locales(realm, Argument(arguments, 0)))
                {
                    if (locale is "en" or "en-US")
                        supported.Append(locale);
                }
                return supported.AsValue();
            }
        );
        Accessor(
            _numberFormatPrototype,
            "format",
            "format",
            static (realm, self, _) =>
            {
                JsNumberFormat format = ThisNumberFormat(self, "format");
                return (
                    format.Bound ??= new NativeFunction(
                        realm,
                        "",
                        1,
                        (r, _, arguments) => format.Format(r, Argument(arguments, 0))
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
                // One literal part: pages that read the parts only join them.
                JsNumberFormat format = ThisNumberFormat(self, "formatToParts");
                var part = new JsObject(realm.ObjectPrototype);
                part.CreateDataProperty("type", "literal");
                part.CreateDataProperty("value", format.Format(realm, Argument(arguments, 0)));
                return new JsArray(realm.ArrayPrototype, [part.AsValue()]).AsValue();
            }
        );
        _numberFormatPrototype.Add(SymbolToStringTag, "Intl.NumberFormat", PropertyFlags.Configurable);
    }

    private static JsNumberFormat ThisNumberFormat(JsValue self, string method) =>
        self.ObjectOrNull as JsNumberFormat
        ?? throw JsException.Type(
            $"Method Intl.NumberFormat.prototype.{method} called on incompatible receiver {Operations.DescribeTyped(self)}"
        );

    private JsValue NewNumberFormat(ReadOnlySpan<JsValue> arguments, JsObject newTarget)
    {
        Locales(this, Argument(arguments, 0));
        var format = new JsNumberFormat(
            PrototypeFor(newTarget, _numberFormatPrototype!),
            NumberFormatOptions.Read(this, Argument(arguments, 1))
        );
        return format.AsValue();
    }

    public string FormatLocale(double x, JsValue locales, JsValue options)
    {
        Locales(this, locales);
        return NumberFormatOptions.Read(this, options).Format(x);
    }

    // The requested locales, checked for their form; formatting is en-US whatever they are.
    private static List<string> Locales(Realm realm, JsValue value)
    {
        var locales = new List<string>();
        if (value.IsUndefined)
            return locales;
        if (value.IsString)
            locales.Add(CheckLocale(value.AsStringUnchecked));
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
                locales.Add(CheckLocale(Operations.ToString(realm, item)));
            }
        }
        return locales;
    }

    private static string CheckLocale(string tag)
    {
        Heap.StepText(tag.Length);
        return IsLocale(tag) ? tag : throw JsException.Range("Incorrect locale information provided");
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
    private static string? LocaleKeyword(string locale, string key)
    {
        string tag = locale.ToLowerInvariant();
        int start = tag.IndexOf("-u-", StringComparison.Ordinal);
        int privateUse = tag.IndexOf("-x-", StringComparison.Ordinal);
        if (start < 0 || (privateUse >= 0 && privateUse < start))
            return null;
        string[] parts = tag[(start + 3)..].Split('-');
        for (int i = 0; i < parts.Length && parts[i].Length > 1; i++)
        {
            if (parts[i] == key)
                return i + 1 < parts.Length && parts[i + 1].Length > 2 ? parts[i + 1] : "";
        }
        return null;
    }
}

/// <summary>An Intl.NumberFormat: its resolved options.</summary>
internal sealed class JsNumberFormat(JsObject prototype, NumberFormatOptions options) : JsObject(prototype)
{
    public NumberFormatOptions Options { get; } = options;

    // The function the format getter gives, made once.
    public NativeFunction? Bound { get; set; }

    public JsValue Format(Realm realm, JsValue value)
    {
        string text = Options.Format(Operations.ToNumber(realm, value));
        Heap.Allocate(Heap.StringBytes(text.Length));
        return text;
    }

    public JsObject ResolvedOptions(Realm realm)
    {
        var result = new JsObject(realm.ObjectPrototype);
        result.CreateDataProperty("locale", "en-US");
        result.CreateDataProperty("numberingSystem", "latn");
        result.CreateDataProperty("style", Options.Style);
        if (Options.Currency is { } currency)
        {
            result.CreateDataProperty("currency", currency);
            result.CreateDataProperty("currencyDisplay", Options.CurrencyDisplay);
            result.CreateDataProperty("currencySign", Options.CurrencySign);
        }
        result.CreateDataProperty("minimumIntegerDigits", Options.MinimumIntegerDigits);
        if (Options.Significant)
        {
            result.CreateDataProperty("minimumSignificantDigits", Options.MinimumSignificantDigits);
            result.CreateDataProperty("maximumSignificantDigits", Options.MaximumSignificantDigits);
        }
        else
        {
            result.CreateDataProperty("minimumFractionDigits", Options.MinimumFractionDigits);
            result.CreateDataProperty("maximumFractionDigits", Options.MaximumFractionDigits);
        }
        result.CreateDataProperty("useGrouping", Options.Grouping == "false" ? JsValue.False : Options.Grouping);
        result.CreateDataProperty("notation", Options.Notation);
        if (Options.Notation == "compact")
            result.CreateDataProperty("compactDisplay", Options.CompactDisplay);
        result.CreateDataProperty("signDisplay", Options.SignDisplay);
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
/// decimal digits, rounded half away from zero, grouped in threes.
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
    };

    public string Style { get; private set; } = "decimal";
    public string? Currency { get; private set; }
    public string CurrencyDisplay { get; private set; } = "symbol";
    public string CurrencySign { get; private set; } = "standard";
    public int MinimumIntegerDigits { get; private set; } = 1;
    public int MinimumFractionDigits { get; private set; }
    public int MaximumFractionDigits { get; private set; } = 3;
    public bool Significant { get; private set; }
    public int MinimumSignificantDigits { get; private set; } = 1;
    public int MaximumSignificantDigits { get; private set; } = 21;
    public string Grouping { get; private set; } = "auto";
    public string Notation { get; private set; } = "standard";
    public string CompactDisplay { get; private set; } = "short";
    public string SignDisplay { get; private set; } = "auto";

    // Compact notation's default rounding: two significant digits below 100, whole numbers above.
    private bool _compactRounding;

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
                throw JsException.Range($"Invalid currency code : {code}");
            options.Currency = code.ToUpperInvariant();
        }
        options.CurrencyDisplay = Choice(realm, obj, "currencyDisplay", "symbol", "code", "symbol", "narrowSymbol", "name");
        options.CurrencySign = Choice(realm, obj, "currencySign", "standard", "standard", "accounting");
        if (options.Style == "currency" && options.Currency is null)
            throw JsException.Type("Currency code is required with currency style.");
        if (options.Style != "currency")
            options.Currency = null;
        options.Notation = Choice(realm, obj, "notation", "standard", "standard", "scientific", "engineering", "compact");

        int currencyDigits = options.Currency is { } code3 && s_currencies.TryGetValue(code3, out var known) ? known.Digits : 2;
        int defaultMin = options.Style == "currency" && options.Notation != "compact" ? currencyDigits : 0;
        int defaultMax =
            options.Style == "currency" && options.Notation != "compact" ? Math.Max(currencyDigits, defaultMin)
            : options.Style == "percent" ? 0
            : options.Notation == "compact" ? 0
            : 3;
        options.MinimumIntegerDigits = Digits(realm, obj, "minimumIntegerDigits", 1, 21, 1);
        JsValue minFraction = obj.Get("minimumFractionDigits");
        JsValue maxFraction = obj.Get("maximumFractionDigits");
        JsValue minSignificant = obj.Get("minimumSignificantDigits");
        JsValue maxSignificant = obj.Get("maximumSignificantDigits");
        bool hasSignificant = !minSignificant.IsUndefined || !maxSignificant.IsUndefined;
        bool hasFraction = !minFraction.IsUndefined || !maxFraction.IsUndefined;
        if (hasSignificant)
        {
            options.Significant = true;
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
        else if (hasFraction)
        {
            int? min = minFraction.IsUndefined ? null : Digits(realm, minFraction, "minimumFractionDigits", 0, 100, 0);
            int? max = maxFraction.IsUndefined ? null : Digits(realm, maxFraction, "maximumFractionDigits", 0, 100, 0);
            int resolvedMin = min ?? Math.Min(defaultMin, max ?? defaultMin);
            int resolvedMax = max ?? Math.Max(defaultMax, resolvedMin);
            if (resolvedMin > resolvedMax)
                throw JsException.Range("maximumFractionDigits value is out of range.");
            (options.MinimumFractionDigits, options.MaximumFractionDigits) = (resolvedMin, resolvedMax);
        }
        else
        {
            (options.MinimumFractionDigits, options.MaximumFractionDigits) = (defaultMin, defaultMax);
            options._compactRounding = options.Notation == "compact";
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
                    $"Value {other} out of range for Intl.NumberFormat options property useGrouping"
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
            : throw JsException.Range($"Value {text} out of range for Intl.NumberFormat options property {name}");
    }

    private static int Digits(Realm realm, JsObject obj, string name, int min, int max, int fallback) =>
        Digits(realm, obj.Get(name), name, min, max, fallback);

    private static int Digits(Realm realm, JsValue value, string name, int min, int max, int fallback)
    {
        if (value.IsUndefined)
            return fallback;
        double number = Operations.ToNumber(realm, value);
        if (double.IsNaN(number) || number < min || number > max)
            throw JsException.Range($"{name} value is out of range.");
        return (int)Math.Floor(number);
    }

    // The text of a number.

    public string Format(double x)
    {
        bool negative = double.IsNegative(x);
        string body;
        bool zero;
        if (double.IsNaN(x))
        {
            body = "NaN";
            zero = false;
            negative = false;
        }
        else if (double.IsInfinity(x))
        {
            body = "∞";
            zero = false;
        }
        else
            (body, zero) = Digits(Math.Abs(x));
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
    private (string Text, bool Zero) Digits(double x)
    {
        (BigInteger mantissa, int exponent) = Decimal(x);
        if (Style == "percent")
            exponent += 2;
        int powerOfTen = 0;
        if (Notation is "scientific" or "engineering")
        {
            if (mantissa.IsZero)
                return (Rounded(mantissa, exponent, compact: false).Text + "E0", true);
            int magnitude = exponent + mantissa.ToString(CultureInfo.InvariantCulture).Length - 1;
            int step = Notation == "engineering" ? 3 : 1;
            powerOfTen = (int)Math.Floor(magnitude / (double)step) * step;
            (string text, bool zero) = Rounded(mantissa, exponent - powerOfTen, compact: false);
            // Rounding can carry into another digit: 9.9995 is 1E1, not 10E0.
            if (text.Replace(",", "").Split('.')[0].Length > step)
            {
                powerOfTen += step;
                (text, zero) = Rounded(mantissa, exponent - powerOfTen, compact: false);
            }
            return ($"{text}E{powerOfTen}", zero);
        }
        string suffix = "";
        if (Notation == "compact" && !mantissa.IsZero)
        {
            int magnitude = exponent + mantissa.ToString(CultureInfo.InvariantCulture).Length - 1;
            int scale = Math.Clamp(magnitude / 3, 0, 4);
            // Rounding can carry into the next scale: 999.9995 is 1K, 999,950 is 1M.
            while (
                scale < 4 && Rounded(mantissa, exponent - scale * 3, compact: true).Text.Split('.')[0].Replace(",", "").Length > 3
            )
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
        (string digits, bool isZero) = Rounded(mantissa, exponent, compact: Notation == "compact");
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

    private (string Text, bool Zero) Rounded(BigInteger mantissa, int exponent, bool compact)
    {
        int length = mantissa.IsZero ? 1 : mantissa.ToString(CultureInfo.InvariantCulture).Length;
        int integerDigits = exponent + length;
        int maxFraction;
        int minFraction;
        if (compact && _compactRounding)
        {
            maxFraction = integerDigits >= 2 ? 0 : 2 - integerDigits;
            minFraction = 0;
            (BigInteger probe, _) = Round(mantissa, exponent, maxFraction);
            if (probe.ToString(CultureInfo.InvariantCulture).Length > 2 && maxFraction > 0)
                maxFraction--;
        }
        else if (Significant)
        {
            maxFraction = MaximumSignificantDigits - integerDigits;
            minFraction = MinimumSignificantDigits - integerDigits;
        }
        else
        {
            maxFraction = MaximumFractionDigits;
            minFraction = MinimumFractionDigits;
        }
        (BigInteger scaled, int fraction) = Round(mantissa, exponent, maxFraction);
        bool zero = scaled.IsZero;
        if (zero)
            fraction = 0;
        string text = scaled.ToString(CultureInfo.InvariantCulture);
        if (Significant && !zero)
        {
            // A carry (999 to 1000) leaves one more integer digit and one less fraction digit to show.
            int newIntegerDigits = text.Length - fraction;
            minFraction = MinimumSignificantDigits - newIntegerDigits;
        }
        else if (Significant)
            minFraction = MinimumSignificantDigits - 1;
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
        if (integer.Length < MinimumIntegerDigits)
            integer = new string('0', MinimumIntegerDigits - integer.Length) + integer;
        var result = new StringBuilder();
        bool group = Grouping switch
        {
            "false" => false,
            "min2" => integer.Length >= 5,
            _ => true,
        };
        for (int i = 0; i < integer.Length; i++)
        {
            if (group && i > 0 && (integer.Length - i) % 3 == 0)
                result.Append(',');
            result.Append(integer[i]);
        }
        if (fractionText.Length > 0)
            result.Append('.').Append(fractionText);
        return (result.ToString(), zero);
    }

    // mantissa × 10^exponent × 10^digits, rounded half away from zero, with the number of fraction digits it holds.
    private static (BigInteger Scaled, int Fraction) Round(BigInteger mantissa, int exponent, int digits)
    {
        int shift = exponent + digits;
        if (shift >= 0)
            return (mantissa * BigInteger.Pow(10, shift), digits);
        BigInteger divisor = BigInteger.Pow(10, -shift);
        BigInteger quotient = BigInteger.DivRem(mantissa, divisor, out BigInteger remainder);
        if (remainder * 2 >= divisor)
            quotient += 1;
        return (quotient, digits);
    }
}

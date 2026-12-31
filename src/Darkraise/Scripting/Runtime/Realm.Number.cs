using System.Text;

namespace Darkraise.Scripting.Runtime;

// Number, Boolean and the global functions over numbers and URIs.
internal sealed partial class Realm
{
    private void AddNumber()
    {
        NativeFunction number = Constructor(
            "Number",
            1,
            NumberPrototype,
            static (realm, _, arguments) =>
                arguments.Length == 0 ? 0 : Operations.NumericToNumber(Operations.ToNumeric(realm, arguments[0])),
            static (realm, arguments, newTarget) =>
                new JsPrimitiveObject(
                    PrototypeFor(newTarget, realm.NumberPrototype),
                    arguments.Length == 0 ? 0 : Operations.NumericToNumber(Operations.ToNumeric(realm, arguments[0]))
                ).AsValue()
        );
        number.Add("EPSILON", Math.Pow(2, -52), PropertyFlags.None);
        number.Add("MAX_SAFE_INTEGER", 9007199254740991, PropertyFlags.None);
        number.Add("MAX_VALUE", double.MaxValue, PropertyFlags.None);
        number.Add("MIN_SAFE_INTEGER", -9007199254740991, PropertyFlags.None);
        number.Add("MIN_VALUE", double.Epsilon, PropertyFlags.None);
        number.Add("NaN", double.NaN, PropertyFlags.None);
        number.Add("NEGATIVE_INFINITY", double.NegativeInfinity, PropertyFlags.None);
        number.Add("POSITIVE_INFINITY", double.PositiveInfinity, PropertyFlags.None);
        Method(
            number,
            "isFinite",
            1,
            static (_, _, arguments) => Argument(arguments, 0) is { IsNumber: true } v && double.IsFinite(v.Number)
        );
        Method(number, "isInteger", 1, static (_, _, arguments) => IsIntegral(Argument(arguments, 0)));
        Method(
            number,
            "isNaN",
            1,
            static (_, _, arguments) => Argument(arguments, 0) is { IsNumber: true } v && double.IsNaN(v.Number)
        );
        Method(
            number,
            "isSafeInteger",
            1,
            static (_, _, arguments) => IsIntegral(Argument(arguments, 0)) && Math.Abs(arguments[0].Number) <= 9007199254740991
        );

        NumberMethod("toExponential", 1, ToExponential);
        NumberMethod("toFixed", 1, ToFixed);
        NumberMethod(
            "toLocaleString",
            0,
            static (realm, x, arguments) => realm.FormatLocale(x, Argument(arguments, 0), Argument(arguments, 1))
        );
        NumberMethod("toPrecision", 1, ToPrecision);
        NumberMethod("toString", 1, NumberToString);
        NumberMethod("valueOf", 0, static (_, x, _) => x);

        NativeFunction parseFloat = Method(
            GlobalObject,
            "parseFloat",
            1,
            static (realm, _, arguments) => NumberConversions.ParseFloat(TextArgument(realm, arguments, 0))
        );
        NativeFunction parseInt = Method(
            GlobalObject,
            "parseInt",
            2,
            static (realm, _, arguments) =>
            {
                string text = TextArgument(realm, arguments, 0);
                int radix = Operations.ToInt32(Operations.ToNumber(realm, Argument(arguments, 1)));
                return NumberConversions.ParseInt(text, radix);
            }
        );
        number.Add("parseFloat", parseFloat.AsValue(), PropertyFlags.Hidden);
        number.Add("parseInt", parseInt.AsValue(), PropertyFlags.Hidden);
        Method(
            GlobalObject,
            "isFinite",
            1,
            static (realm, _, arguments) => double.IsFinite(Operations.ToNumber(realm, Argument(arguments, 0)))
        );
        Method(
            GlobalObject,
            "isNaN",
            1,
            static (realm, _, arguments) => double.IsNaN(Operations.ToNumber(realm, Argument(arguments, 0)))
        );

        Method(
            GlobalObject,
            "decodeURI",
            1,
            static (realm, _, arguments) => DecodeUri(TextArgument(realm, arguments, 0), ";/?:@&=+$,#")
        );
        Method(
            GlobalObject,
            "decodeURIComponent",
            1,
            static (realm, _, arguments) => DecodeUri(TextArgument(realm, arguments, 0), "")
        );
        Method(
            GlobalObject,
            "encodeURI",
            1,
            static (realm, _, arguments) => EncodeUri(TextArgument(realm, arguments, 0), "-_.!~*'();/?:@&=+$,#")
        );
        Method(
            GlobalObject,
            "encodeURIComponent",
            1,
            static (realm, _, arguments) => EncodeUri(TextArgument(realm, arguments, 0), "-_.!~*'()")
        );
        Method(GlobalObject, "escape", 1, static (realm, _, arguments) => Escape(TextArgument(realm, arguments, 0)));
        Method(GlobalObject, "unescape", 1, static (realm, _, arguments) => Unescape(TextArgument(realm, arguments, 0)));

        Constructor(
            "Boolean",
            1,
            BooleanPrototype,
            static (_, _, arguments) => Operations.ToBoolean(Argument(arguments, 0)),
            static (realm, arguments, newTarget) =>
                new JsPrimitiveObject(
                    PrototypeFor(newTarget, realm.BooleanPrototype),
                    Operations.ToBoolean(Argument(arguments, 0))
                ).AsValue()
        );
        Method(BooleanPrototype, "toString", 0, static (_, self, _) => ThisBoolean(self, "toString") ? "true" : "false");
        Method(BooleanPrototype, "valueOf", 0, static (_, self, _) => ThisBoolean(self, "valueOf"));
    }

    private static bool IsIntegral(JsValue value) =>
        value.IsNumber && double.IsFinite(value.Number) && Math.Truncate(value.Number) == value.Number;

    private static string TextArgument(Realm realm, ReadOnlySpan<JsValue> arguments, int index)
    {
        string text = Operations.ToString(realm, Argument(arguments, index));
        Heap.StepText(text.Length);
        return text;
    }

    private delegate JsValue NumberCall(Realm realm, double x, ReadOnlySpan<JsValue> arguments);

    private void NumberMethod(string name, int length, NumberCall call) =>
        Method(
            NumberPrototype,
            name,
            length,
            (realm, self, arguments) =>
            {
                JsValue result = call(realm, ThisNumber(self, name), arguments);
                if (result.IsString)
                    Heap.Allocate(Heap.StringBytes(result.StringLength));
                return result;
            }
        );

    private static double ThisNumber(JsValue self, string method) =>
        self.IsNumber ? self.Number
        : self.ObjectOrNull is JsPrimitiveObject { Primitive.IsNumber: true } wrapper ? wrapper.Primitive.Number
        : throw JsException.Type($"Number.prototype.{method} requires that 'this' be a Number");

    private static bool ThisBoolean(JsValue self, string method) =>
        self.IsBoolean ? self.Number != 0
        : self.ObjectOrNull is JsPrimitiveObject { Primitive.IsBoolean: true } wrapper ? wrapper.Primitive.Number != 0
        : throw JsException.Type($"Boolean.prototype.{method} requires that 'this' be a Boolean");

    private static JsValue ToFixed(Realm realm, double x, ReadOnlySpan<JsValue> arguments)
    {
        double digits = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, Argument(arguments, 0)));
        if (digits is < 0 or > 100)
            throw JsException.Range("toFixed() digits argument must be between 0 and 100");
        return double.IsFinite(x) ? NumberConversions.ToFixed(x, (int)digits) : NumberFormatter.ToString(x);
    }

    private static JsValue ToExponential(Realm realm, double x, ReadOnlySpan<JsValue> arguments)
    {
        JsValue argument = Argument(arguments, 0);
        double digits = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, argument));
        if (!double.IsFinite(x))
            return NumberFormatter.ToString(x);
        if (digits is < 0 or > 100)
            throw JsException.Range("toExponential() argument must be between 0 and 100");
        return NumberConversions.ToExponential(x, argument.IsUndefined ? null : (int)digits);
    }

    private static JsValue ToPrecision(Realm realm, double x, ReadOnlySpan<JsValue> arguments)
    {
        JsValue argument = Argument(arguments, 0);
        if (argument.IsUndefined)
            return NumberFormatter.ToString(x);
        double precision = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, argument));
        if (!double.IsFinite(x))
            return NumberFormatter.ToString(x);
        if (precision is < 1 or > 100)
            throw JsException.Range("toPrecision() argument must be between 1 and 100");
        return NumberConversions.ToPrecision(x, (int)precision);
    }

    private static JsValue NumberToString(Realm realm, double x, ReadOnlySpan<JsValue> arguments)
    {
        JsValue argument = Argument(arguments, 0);
        double radix = argument.IsUndefined ? 10 : Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, argument));
        if (radix is < 2 or > 36)
            throw JsException.Range("toString() radix argument must be between 2 and 36");
        return radix == 10 ? NumberFormatter.ToString(x) : NumberConversions.ToRadixString(x, (int)radix);
    }

    // Encode: each code point's UTF-8 bytes as %XX, but the characters kept; a lone surrogate is refused.
    private static JsValue EncodeUri(string text, string kept)
    {
        var result = new StringBuilder(text.Length);
        Span<byte> bytes = stackalloc byte[4];
        for (int i = 0; i < text.Length; i++)
        {
            Heap.Pace(i);
            char c = text[i];
            if (char.IsAsciiLetterOrDigit(c) || kept.Contains(c))
            {
                Heap.Allocate(sizeof(char));
                result.Append(c);
                continue;
            }
            int codePoint;
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                codePoint = char.ConvertToUtf32(c, text[++i]);
            else if (char.IsSurrogate(c))
                throw JsException.Uri("URI malformed");
            else
                codePoint = c;
            int count = new Rune(codePoint).EncodeToUtf8(bytes);
            if (result.Length + 3L * count > MaxStringLength)
                throw JsException.Range("Invalid string length");
            Heap.Allocate(6L * count);
            foreach (byte b in bytes[..count])
                result.Append('%').Append(b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
        }
        Heap.Allocate(Heap.HeaderBytes);
        return result.ToString();
    }

    // Decode: %XX sequences of whole UTF-8 characters; one that decodes to a reserved character stays escaped.
    private static JsValue DecodeUri(string text, string reserved)
    {
        var result = new StringBuilder(text.Length);
        Span<byte> bytes = stackalloc byte[4];
        for (int i = 0; i < text.Length; i++)
        {
            Heap.Pace(i);
            if (text[i] != '%')
            {
                result.Append(text[i]);
                continue;
            }
            int start = i;
            int first = HexByte(text, i);
            i += 2;
            if (first < 0x80)
            {
                char c = (char)first;
                if (reserved.Contains(c))
                    result.Append(text, start, 3);
                else
                    result.Append(c);
                continue;
            }
            int count =
                (first & 0xE0) == 0xC0 ? 2
                : (first & 0xF0) == 0xE0 ? 3
                : (first & 0xF8) == 0xF0 ? 4
                : throw JsException.Uri("URI malformed");
            bytes[0] = (byte)first;
            for (int k = 1; k < count; k++)
            {
                int next = HexByte(text, ++i);
                if ((next & 0xC0) != 0x80)
                    throw JsException.Uri("URI malformed");
                bytes[k] = (byte)next;
                i += 2;
            }
            if (
                Rune.DecodeFromUtf8(bytes[..count], out Rune rune, out int used) != System.Buffers.OperationStatus.Done
                || used != count
            )
                throw JsException.Uri("URI malformed");
            result.Append(rune.ToString());
        }
        Heap.Allocate(Heap.StringBytes(result.Length));
        return result.ToString();
    }

    // Annex B's escape: each code unit as %XX or %uXXXX, but the characters kept.
    private static JsValue Escape(string text)
    {
        var result = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            Heap.Pace(i);
            char c = text[i];
            if (char.IsAsciiLetterOrDigit(c) || "@*_+-./".Contains(c))
                Append(result, [c]);
            else
                Append(result, c < 0x100 ? $"%{(int)c:X2}" : $"%u{(int)c:X4}");
        }
        Heap.Allocate(Heap.HeaderBytes);
        return result.ToString();
    }

    // What is no such sequence stays as it is.
    private static JsValue Unescape(string text)
    {
        if (!text.Contains('%'))
            return text;
        Heap.Allocate(2 * Heap.StringBytes(text.Length));
        var result = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            Heap.Pace(i);
            ReadOnlySpan<char> rest = text.AsSpan(i);
            if (rest is ['%', 'u', ..] && TryHex(rest[2..], 4, out char unit))
            {
                result.Append(unit);
                i += 5;
            }
            else if (rest[0] == '%' && TryHex(rest[1..], 2, out unit))
            {
                result.Append(unit);
                i += 2;
            }
            else
                result.Append(rest[0]);
        }
        return result.ToString();
    }

    private static bool TryHex(ReadOnlySpan<char> text, int digits, out char unit)
    {
        unit = '\0';
        return text.Length >= digits
            && ushort.TryParse(
                text[..digits],
                System.Globalization.NumberStyles.AllowHexSpecifier,
                System.Globalization.CultureInfo.InvariantCulture,
                out ushort value
            )
            && (unit = (char)value) == value;
    }

    private static int HexByte(string text, int percent)
    {
        if (
            percent + 2 >= text.Length
            || text[percent] != '%'
            || !char.IsAsciiHexDigit(text[percent + 1])
            || !char.IsAsciiHexDigit(text[percent + 2])
        )
            throw JsException.Uri("URI malformed");
        return Convert.ToInt32(text.Substring(percent + 1, 2), 16);
    }
}

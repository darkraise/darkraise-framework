namespace Darkraise.Win32UI.Draml;

using Darkraise.Win32UI.Controls;

/// <summary>
/// A typed attribute applier for a draml element: parses the attribute text and sets the
/// property. Built-in setters may also declare binding support — a boxed-value applier for
/// <c>{Bind ...}</c> pushes and a change subscription for two-way write-back.
/// </summary>
public sealed class DramlSetter
{
    internal Action<Control, string> ApplyText { get; }

    internal Action<Control, object?>? ApplyValue { get; }

    internal Action<Control, Action<object?>>? SubscribeChanged { get; }

    private DramlSetter(
        Action<Control, string> applyText,
        Action<Control, object?>? applyValue = null,
        Action<Control, Action<object?>>? subscribeChanged = null
    )
    {
        ApplyText = applyText;
        ApplyValue = applyValue;
        SubscribeChanged = subscribeChanged;
    }

    /// <summary>An integer attribute, read culture-invariant.</summary>
    public static DramlSetter WholeNumber(Action<Control, int> set) =>
        new(
            (c, v) =>
                set(
                    c,
                    int.TryParse(
                        v,
                        System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out var i
                    )
                        ? i
                        : throw new FormatException($"expected an integer, got '{v}'")
                )
        );

    /// <summary>A number attribute, read culture-invariant.</summary>
    public static DramlSetter Number(Action<Control, double> set) =>
        new(
            (c, v) =>
                set(
                    c,
                    double.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, out var d)
                        ? d
                        : throw new FormatException($"expected a number, got '{v}'")
                )
        );

    public static DramlSetter Bool(Action<Control, bool> set) =>
        new((c, v) => set(c, bool.TryParse(v, out var b) ? b : throw new FormatException($"expected true/false, got '{v}'")));

    /// <summary>A text attribute, passed through as written.</summary>
    public static DramlSetter Text(Action<Control, string> set) => new((c, v) => set(c, v));

    public static DramlSetter Enum<TEnum>(Action<Control, TEnum> set)
        where TEnum : struct, Enum =>
        new(
            (c, v) =>
                set(
                    c,
                    System.Enum.TryParse<TEnum>(v, ignoreCase: false, out var e)
                        ? e
                        : throw new FormatException(
                            $"expected one of [{string.Join(", ", System.Enum.GetNames<TEnum>())}], got '{v}'"
                        )
                )
        );

    public static DramlSetter Color(Action<Control, Graphics.Color> set) =>
        new(
            (c, v) => set(c, ParseColor(v)),
            (c, v) => set(c, v is Graphics.Color color ? color : throw new FormatException("expected a Color value"))
        );

    /// <summary>Parses <c>#RGB</c>, <c>#RRGGBB</c>, or <c>#AARRGGBB</c>.</summary>
    internal static Graphics.Color ParseColor(string value)
    {
        static byte Hex(string s, int index, int length)
        {
            var span = s.AsSpan(index, length);
            if (!byte.TryParse(span, System.Globalization.NumberStyles.HexNumber, null, out var b))
                throw new FormatException($"expected a #RGB/#RRGGBB/#AARRGGBB color, got '{s}'");
            return length == 1 ? (byte)(b * 17) : b;
        }

        return value.Length switch
        {
            4 when value[0] == '#' => new Graphics.Color(Hex(value, 1, 1), Hex(value, 2, 1), Hex(value, 3, 1)),
            7 when value[0] == '#' => new Graphics.Color(Hex(value, 1, 2), Hex(value, 3, 2), Hex(value, 5, 2)),
            9 when value[0] == '#' => new Graphics.Color(Hex(value, 3, 2), Hex(value, 5, 2), Hex(value, 7, 2), Hex(value, 1, 2)),
            _ => throw new FormatException($"expected a #RGB/#RRGGBB/#AARRGGBB color, got '{value}'"),
        };
    }

    /// <summary>A string property that supports <c>{Bind ...}</c> (one-way, or two-way with a subscription).</summary>
    internal static DramlSetter BindableString(Action<Control, string> set, Action<Control, Action<object?>>? subscribe = null) =>
        new((c, v) => set(c, v), (c, v) => set(c, v as string ?? v?.ToString() ?? ""), subscribe);

    /// <summary>A bool property that supports <c>{Bind ...}</c>.</summary>
    internal static DramlSetter BindableBool(Action<Control, bool> set, Action<Control, Action<object?>>? subscribe = null)
    {
        var text = Bool(set);
        return new DramlSetter(text.ApplyText, (c, v) => set(c, v is true), subscribe);
    }

    /// <summary>A nullable-DateTime property that supports <c>{Bind ...}</c>. Literal text is invariant-parsed (ISO recommended).</summary>
    internal static DramlSetter BindableDate(
        Action<Control, DateTime?> set,
        Action<Control, Action<object?>>? subscribe = null
    ) =>
        new(
            (c, v) =>
                set(
                    c,
                    DateTime.TryParse(
                        v,
                        System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None,
                        out var date
                    )
                        ? date
                        : throw new FormatException($"expected a date (e.g. 2026-07-03), got '{v}'")
                ),
            (c, v) =>
                set(
                    c,
                    v is DateTime date ? date
                        : v is null ? null
                        : throw new FormatException("expected a DateTime value")
                ),
            subscribe
        );

    /// <summary>A collection-valued attribute (ItemsSource); only meaningful bound, never as literal text.</summary>
    internal static DramlSetter BindableItems(Action<Control, System.Collections.IEnumerable?> set) =>
        new(
            (c, v) => throw new FormatException("requires an {Bind ...} expression"),
            (c, v) => set(c, v as System.Collections.IEnumerable)
        );

    /// <summary>An int property that supports <c>{Bind ...}</c>.</summary>
    internal static DramlSetter BindableInt(Action<Control, int> set, Action<Control, Action<object?>>? subscribe = null)
    {
        var text = WholeNumber(set);
        return new DramlSetter(
            text.ApplyText,
            (c, v) => set(c, v is int i ? i : Convert.ToInt32(v ?? 0, System.Globalization.CultureInfo.InvariantCulture)),
            subscribe
        );
    }

    /// <summary>A double property that supports <c>{Bind ...}</c>.</summary>
    internal static DramlSetter BindableDouble(Action<Control, double> set, Action<Control, Action<object?>>? subscribe = null)
    {
        var text = Number(set);
        return new DramlSetter(
            text.ApplyText,
            (c, v) => set(c, v is double d ? d : Convert.ToDouble(v ?? 0.0, System.Globalization.CultureInfo.InvariantCulture)),
            subscribe
        );
    }

    /// <summary>A Color property that supports <c>{Bind ...}</c>. Literal text is a #RGB/#RRGGBB/#AARRGGBB hex.</summary>
    internal static DramlSetter BindableColor(
        Action<Control, Graphics.Color> set,
        Action<Control, Action<object?>>? subscribe = null
    ) =>
        new(
            (c, v) => set(c, ParseColor(v)),
            (c, v) => set(c, v is Graphics.Color color ? color : throw new FormatException("expected a Color value")),
            subscribe
        );
}

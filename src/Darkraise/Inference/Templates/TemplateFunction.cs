using System.Collections.Frozen;
using System.Globalization;

namespace Darkraise.Inference.Templates;

/// <summary>A parameter; without a default it has to be given.</summary>
internal sealed record TemplateParameter(string Name, bool IsRequired, object? Default);

/// <param name="Name">How a template calls it.</param>
/// <param name="Parameters">What follows the target.</param>
/// <param name="Run">Gets the target, which is null for a function, and a value for each parameter.</param>
internal sealed record TemplateFunction(
    string Name,
    IReadOnlyList<TemplateParameter> Parameters,
    Func<TemplateContext, object?, object?[], object?> Run
);

internal sealed record TemplateContext(TemplateBudget Budget, TimeProvider TimeProvider)
{
    internal MarkedTextBuilder NewText() => new(Budget);

    internal MarkedText Join(MarkedText a, MarkedText b) => NewText().Append(a).Append(b).Build();
}

/// <summary>
/// The filters, tests, methods and functions that a template can name. They are those of Jinja and Python that published chat
/// templates use, with the results they have there.
/// </summary>
internal static class TemplateFunctions
{
    /// <summary>Applied with <c>|</c>. <c>map</c> is not here, because it names another one.</summary>
    internal static readonly FrozenDictionary<string, TemplateFunction> Filters = Index(
        new TemplateFunction("default", [Optional("value", MarkedText.Empty), Optional("boolean", false)], (_, value, given) =>
            value is UndefinedValue || (TemplateValues.IsTrue(given[1]) && !TemplateValues.IsTrue(value)) ? given[0] : value
        ),
        new TemplateFunction("dictsort", [], (context, value, _) =>
            Pairs(context, SortByKey(context, GetMap(value, "dictsort").Entries, key => key.ToLowerInvariant()))
        ),
        new TemplateFunction("int", [Optional("default", 0L)], (context, value, given) => ToNumber(context, value) ?? given[0]),
        new TemplateFunction("items", [], (context, value, _) =>
            value is UndefinedValue ? new ListValue([]) : Pairs(context, GetMap(value, "items").Entries)
        ),
        new TemplateFunction("join", [Optional("d", MarkedText.Empty)], Join),
        new TemplateFunction("length", [], (context, value, _) =>
            value switch
            {
                UndefinedValue => 0L,
                MarkedText text => (long)TemplateValues.CountCharacters(text.Text, context.Budget),
                ListValue list => (long)list.Items.Count,
                MapValue map => (long)map.Entries.Count,
                _ => throw new TemplateFailure($"it asks for the length of {TemplateValues.Describe(value)}"),
            }
        ),
        new TemplateFunction("list", [], (context, value, _) => new ListValue(TemplateValues.GetElements(value, context.Budget))),
        new TemplateFunction("safe", [], (_, value, _) => TemplateValues.ToText(value)),
        new TemplateFunction("string", [], (_, value, _) => TemplateValues.ToText(value)),
        new TemplateFunction(
            "tojson",
            [Optional("ensure_ascii", false), Optional("indent"), Optional("separators"), Optional("sort_keys", false)],
            (context, value, given) => TemplateJson.Write(context, value, given[0], given[1], given[2], given[3])
        ),
        new TemplateFunction("trim", [Optional("chars")], (context, value, given) =>
            Strip(context, TemplateValues.ToText(value), given[0], atStart: true, atEnd: true)
        ),
        new TemplateFunction("upper", [], (context, value, _) =>
        {
            MarkedText text = TemplateValues.ToText(value);
            context.Budget.SpendText(text.Text.Length);
            return text.ToUpper();
        })
    );

    /// <summary>Called on a value with a dot.</summary>
    internal static readonly FrozenDictionary<string, TemplateFunction> Methods = Index(
        new TemplateFunction("endswith", [Required("suffix")], (context, value, given) =>
        {
            string suffix = GetText(given[0], "endswith").Text;
            context.Budget.SpendText(suffix.Length);
            return GetText(value, "endswith").Text.EndsWith(suffix, StringComparison.Ordinal);
        }),
        new TemplateFunction("get", [Required("key"), Optional("default")], (_, value, given) =>
            GetMap(value, "get").TryGet(GetText(given[0], "get").Text, out object? found) ? found : given[1]
        ),
        new TemplateFunction("lstrip", [Optional("chars")], (context, value, given) =>
            Strip(context, GetText(value, "lstrip"), given[0], atStart: true, atEnd: false)
        ),
        new TemplateFunction("replace", [Required("old"), Required("new")], Replace),
        new TemplateFunction("rstrip", [Optional("chars")], (context, value, given) =>
            Strip(context, GetText(value, "rstrip"), given[0], atStart: false, atEnd: true)
        ),
        new TemplateFunction("split", [Optional("sep")], (context, value, given) =>
            given[0] is null
                ? SplitAtSpace(context, GetText(value, "split"))
                : Split(context, GetText(value, "split"), GetText(given[0], "split"))
        ),
        new TemplateFunction("startswith", [Required("prefix")], (context, value, given) =>
        {
            string prefix = GetText(given[0], "startswith").Text;
            context.Budget.SpendText(prefix.Length);
            return GetText(value, "startswith").Text.StartsWith(prefix, StringComparison.Ordinal);
        }),
        new TemplateFunction("strip", [Optional("chars")], (context, value, given) =>
            Strip(context, GetText(value, "strip"), given[0], atStart: true, atEnd: true)
        )
    );

    /// <summary>Called by its name alone.</summary>
    internal static readonly FrozenDictionary<string, TemplateFunction> Globals = Index(
        new TemplateFunction("raise_exception", [Required("message")], (_, _, given) =>
            throw new TemplateFailure(TemplateValues.ToText(given[0]).Text, isRefusal: true)
        ),
        new TemplateFunction("range", [Required("start"), Optional("stop"), Optional("step", 1L)], CountUp),
        new TemplateFunction("strftime_now", [Required("format")], (context, _, given) =>
        {
            MarkedText format = GetText(given[0], "strftime_now");
            string now = TemplateClock.Format(context.TimeProvider.GetLocalNow(), format.Text, context.Budget);
            return context.NewText().Append(MarkedText.From(now, format.HasMessageText)).Build();
        })
    );

    /// <summary>Asked with <c>is</c>.</summary>
    internal static readonly FrozenDictionary<string, Func<object?, bool>> Tests = new Dictionary<string, Func<object?, bool>>
    {
        ["boolean"] = value => value is bool,
        ["defined"] = value => value is not UndefinedValue,
        ["false"] = value => value is false,
        ["iterable"] = IsSequence,
        ["mapping"] = value => value is MapValue,
        ["none"] = value => value is null,
        ["sequence"] = IsSequence,
        ["string"] = value => value is MarkedText,
        ["true"] = value => value is true,
        ["undefined"] = value => value is UndefinedValue,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    internal static IEnumerable<KeyValuePair<MarkedText, object?>> SortByKey(
        TemplateContext context,
        IReadOnlyList<KeyValuePair<MarkedText, object?>> entries,
        Func<string, string> toOrder
    )
    {
        context.Budget.Spend(entries.Count);
        return entries.OrderBy(
            entry => toOrder(entry.Key.Text),
            Comparer<string>.Create((a, b) => TemplateValues.CompareText(a, b, context.Budget))
        );
    }

    private static FrozenDictionary<string, TemplateFunction> Index(params TemplateFunction[] functions) =>
        functions.ToFrozenDictionary(function => function.Name, StringComparer.Ordinal);

    private static TemplateParameter Required(string name) => new(name, IsRequired: true, Default: null);

    private static TemplateParameter Optional(string name, object? value = null) => new(name, IsRequired: false, value);

    // To Python even a mapping and an undefined value are sequences.
    private static bool IsSequence(object? value) => value is MarkedText or ListValue or MapValue or UndefinedValue;

    private static MarkedText GetText(object? value, string function) =>
        value as MarkedText ?? throw new TemplateFailure($"it gives '{function}' {TemplateValues.Describe(value)} for a text");

    private static MapValue GetMap(object? value, string function) =>
        value as MapValue ?? throw new TemplateFailure($"it gives '{function}' {TemplateValues.Describe(value)} for a mapping");

    private static ListValue Pairs(TemplateContext context, IEnumerable<KeyValuePair<MarkedText, object?>> entries)
    {
        List<object?> pairs = [];
        foreach ((MarkedText key, object? value) in entries)
        {
            context.Budget.Spend();
            pairs.Add(new ListValue([key, value]));
        }

        return new ListValue(pairs);
    }

    private static long? ToNumber(TemplateContext context, object? value)
    {
        if (TemplateValues.TryGetNumber(value, out long number))
            return number;
        if (value is UndefinedValue)
            throw new TemplateFailure($"it makes a number of {TemplateValues.Describe(value)}");
        if (value is not MarkedText text)
            return null;
        context.Budget.SpendText(text.Text.Length);
        if (long.TryParse(text.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out number))
            return number;
        // As Python does, which cuts off the fraction.
        return
            double.TryParse(text.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double real)
            && Math.Abs(real) < long.MaxValue
            ? (long)real
            : null;
    }

    private static MarkedText Join(TemplateContext context, object? value, object?[] given)
    {
        MarkedText separator = TemplateValues.ToText(given[0]);
        MarkedTextBuilder joined = context.NewText();
        bool isFirst = true;
        foreach (object? item in TemplateValues.GetElements(value, context.Budget))
        {
            context.Budget.Spend();
            if (!isFirst)
                joined.Append(separator);
            joined.Append(TemplateValues.ToText(item));
            isFirst = false;
        }

        return joined.Build();
    }

    private static MarkedText Strip(TemplateContext context, MarkedText text, object? given, bool atStart, bool atEnd)
    {
        string? set = given is null ? null : GetText(given, "strip").Text;
        int start = 0;
        int end = text.Text.Length;
        while (atStart && start < end && IsStripped(text.Text[start]))
            start++;
        while (atEnd && end > start && IsStripped(text.Text[end - 1]))
            end--;
        return start == 0 && end == text.Text.Length ? text : context.NewText().Append(text, start, end - start).Build();

        bool IsStripped(char c)
        {
            context.Budget.SpendText(1 + (set?.Length ?? 0));
            return set is null ? TemplateLexer.IsSpace(c) : set.Contains(c, StringComparison.Ordinal);
        }
    }

    private static ListValue Split(TemplateContext context, MarkedText text, MarkedText separator)
    {
        if (separator.Text.Length == 0)
            throw new TemplateFailure("it splits a text at an empty one");
        context.Budget.SpendSearch(text.Text, separator.Text);
        List<object?> parts = [];
        int start = 0;
        for (int next; (next = text.Text.IndexOf(separator.Text, start, StringComparison.Ordinal)) >= 0; )
        {
            AddPart(next);
            start = next + separator.Text.Length;
        }

        AddPart(text.Text.Length);
        return new ListValue(parts);

        void AddPart(int end)
        {
            context.Budget.Spend();
            parts.Add(context.NewText().Append(text, start, end - start).Build());
        }
    }

    private static ListValue SplitAtSpace(TemplateContext context, MarkedText text)
    {
        context.Budget.SpendText(text.Text.Length);
        List<object?> parts = [];
        for (int i = 0; i < text.Text.Length; i++)
        {
            int start = i;
            while (i < text.Text.Length && !TemplateLexer.IsSpace(text.Text[i]))
                i++;
            if (i == start)
                continue;
            context.Budget.Spend();
            parts.Add(context.NewText().Append(text, start, i - start).Build());
        }

        return new ListValue(parts);
    }

    private static MarkedText Replace(TemplateContext context, object? value, object?[] given)
    {
        MarkedText text = GetText(value, "replace");
        string old = GetText(given[0], "replace").Text;
        MarkedText replacement = GetText(given[1], "replace");
        if (old.Length == 0)
            throw new TemplateFailure("it replaces an empty text");
        context.Budget.SpendSearch(text.Text, old);
        MarkedTextBuilder replaced = context.NewText();
        int start = 0;
        for (int next; (next = text.Text.IndexOf(old, start, StringComparison.Ordinal)) >= 0; start = next + old.Length)
        {
            context.Budget.Spend();
            replaced.Append(text, start, next - start).Append(replacement);
        }

        return replaced.Append(text, start, text.Text.Length - start).Build();
    }

    private static ListValue CountUp(TemplateContext context, object? target, object?[] given)
    {
        // The only number of range is where it stops.
        (object? first, object? last) = given[1] is null ? (0L, given[0]) : (given[0], given[1]);
        if (
            !TemplateValues.TryGetNumber(first, out long start)
            || !TemplateValues.TryGetNumber(last, out long stop)
            || !TemplateValues.TryGetNumber(given[2], out long step)
            || step == 0
        )
            throw new TemplateFailure("it gives 'range' something else than numbers, or a step of zero");
        Int128 distance = step > 0 ? (Int128)stop - start : (Int128)start - stop;
        Int128 size = Int128.Abs(step);
        long count = distance <= 0 ? 0 : (long)Int128.Min((distance + size - 1) / size, long.MaxValue);
        context.Budget.Spend(count);
        object?[] numbers = new object?[count];
        for (int i = 0; i < numbers.Length; i++)
            numbers[i] = start + i * step;
        return new ListValue(numbers);
    }
}

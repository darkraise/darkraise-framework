using System.Globalization;
using System.Text.Json;

namespace Darkraise.Inference.Templates;

// A value of a template is null (none), a bool, a long, a MarkedText, or one of these. A tuple is a list.

/// <summary>A number of the caller's JSON, which keeps its spelling.</summary>
internal sealed record NumberValue(string Text);

/// <summary>What a name, an attribute or an item stands for that is not there. It is false and prints nothing.</summary>
internal sealed record UndefinedValue(string Name);

internal sealed record ListValue(IReadOnlyList<object?> Items);

/// <summary>A mapping, in the order in which its keys were added. Only texts are keys.</summary>
internal sealed class MapValue
{
    private readonly List<KeyValuePair<MarkedText, object?>> _entries = [];
    private readonly Dictionary<string, int> _places = new(StringComparer.Ordinal);

    internal IReadOnlyList<KeyValuePair<MarkedText, object?>> Entries => _entries;

    internal void Set(MarkedText key, object? value)
    {
        if (_places.TryAdd(key.Text, _entries.Count))
            _entries.Add(new(key, value));
        else
            _entries[_places[key.Text]] = new(_entries[_places[key.Text]].Key, value);
    }

    internal bool TryGet(string key, out object? value)
    {
        bool found = _places.TryGetValue(key, out int place);
        value = found ? _entries[place].Value : null;
        return found;
    }
}

/// <summary>The only value that a template can change, so that a loop can tell what follows it something.</summary>
internal sealed record NamespaceValue(MapValue Attributes);

internal sealed record MacroValue(MacroStatement Macro, TemplateScope Scope);

/// <summary>One of the functions that every template has, where it is named and not called.</summary>
internal sealed class FunctionValue
{
    internal static readonly FunctionValue Instance = new();
}

/// <summary>The variable <c>loop</c>.</summary>
internal sealed record LoopValue(IReadOnlyList<object?> Items, int Index)
{
    internal static readonly string[] Attributes = ["index0", "first", "last", "previtem", "nextitem"];

    /// <param name="attribute">The name of the attribute.</param>
    /// <param name="shown">What an error calls it when it is not there.</param>
    internal object? Get(string attribute, string shown) =>
        attribute switch
        {
            "index0" => (long)Index,
            "first" => Index == 0,
            "last" => Index == Items.Count - 1,
            "previtem" when Index > 0 => Items[Index - 1],
            "nextitem" when Index < Items.Count - 1 => Items[Index + 1],
            // Those that only Jinja has. The parser refuses them where it sees that the value is a loop.
            "index" or "length" or "revindex" or "revindex0" or "depth" or "depth0" or "cycle" or "changed" =>
                throw new TemplateFailure($"it reads 'loop.{attribute}', which is not supported"),
            _ => new UndefinedValue(shown),
        };
}

/// <summary>The variables of a part of a template. What it sets is not seen outside of it.</summary>
internal sealed class TemplateScope(TemplateScope? parent)
{
    private readonly Dictionary<string, object?> _variables = new(StringComparer.Ordinal);

    internal void Set(string name, object? value) => _variables[name] = value;

    internal bool TryGet(string name, out object? value)
    {
        for (TemplateScope? scope = this; scope is not null; scope = scope.Parent)
        {
            if (scope._variables.TryGetValue(name, out value))
                return true;
        }

        value = null;
        return false;
    }

    private TemplateScope? Parent { get; } = parent;
}

/// <summary>What Python does with values, as far as templates need it.</summary>
internal static class TemplateValues
{
    internal static bool IsTrue(object? value) =>
        value switch
        {
            null or UndefinedValue => false,
            bool flag => flag,
            long number => number != 0,
            NumberValue => !TryGetReal(value, out double real) || real != 0,
            MarkedText text => text.Text.Length > 0,
            ListValue list => list.Items.Count > 0,
            MapValue map => map.Entries.Count > 0,
            _ => true,
        };

    /// <summary>What a value is, for the errors. They never show the value, which can be the text of a user.</summary>
    internal static string Describe(object? value) =>
        value switch
        {
            null => "none",
            UndefinedValue undefined => $"{TemplateLexer.Quote(undefined.Name)}, which is undefined",
            bool => "true or false",
            long or NumberValue => "a number",
            MarkedText => "a text",
            ListValue => "a list",
            MapValue => "a mapping",
            NamespaceValue => "a namespace",
            LoopValue => "a loop",
            _ => "a function",
        };

    internal static MarkedText ToText(object? value) =>
        value switch
        {
            MarkedText text => text,
            UndefinedValue => MarkedText.Empty,
            null => MarkedText.FromTemplate("None"),
            bool flag => MarkedText.FromTemplate(flag ? "True" : "False"),
            long number => MarkedText.FromTemplate(number.ToString(CultureInfo.InvariantCulture)),
            NumberValue number => MarkedText.FromMessage(number.Text),
            _ => throw new TemplateFailure($"it writes {Describe(value)} as a text"),
        };

    /// <summary>A whole number, as which Python also takes true and false.</summary>
    internal static bool TryGetNumber(object? value, out long number)
    {
        if (value is NumberValue given)
            return long.TryParse(given.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number);
        number = value switch
        {
            long whole => whole,
            true => 1,
            _ => 0,
        };
        return value is long or bool;
    }

    private static bool TryGetReal(object? value, out double number)
    {
        if (value is NumberValue given)
            return double.TryParse(given.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out number);
        bool isNumber = TryGetNumber(value, out long whole);
        number = whole;
        return isNumber;
    }

    /// <summary>The value of JSON. Its texts, names and numbers are the caller's.</summary>
    internal static object? FromJson(JsonElement json)
    {
        switch (json.ValueKind)
        {
            case JsonValueKind.Object:
                MapValue map = new();
                foreach (JsonProperty member in json.EnumerateObject())
                    map.Set(MarkedText.FromMessage(member.Name), FromJson(member.Value));
                return map;
            case JsonValueKind.Array:
                return new ListValue([.. json.EnumerateArray().Select(FromJson)]);
            case JsonValueKind.String:
                return MarkedText.FromMessage(json.GetString()!);
            case JsonValueKind.Number:
                return new NumberValue(json.GetRawText());
            case JsonValueKind.True or JsonValueKind.False:
                return json.ValueKind == JsonValueKind.True;
            default:
                return null;
        }
    }

    internal static bool AreEqual(object? a, object? b, TemplateBudget budget)
    {
        budget.Spend();
        if (TryGetNumber(a, out long x) && TryGetNumber(b, out long y))
            return x == y;
        if (TryGetReal(a, out double r) && TryGetReal(b, out double q))
            return r == q;
        switch (a, b)
        {
            case (null, null):
            case (UndefinedValue, UndefinedValue):
                return true;
            case (MarkedText s, MarkedText t):
                budget.SpendText(Math.Min(s.Text.Length, t.Text.Length));
                return s.Text == t.Text;
            case (ListValue s, ListValue t):
                return s.Items.Count == t.Items.Count
                    && AreAll(Enumerable.Range(0, s.Items.Count), i => AreEqual(s.Items[i], t.Items[i], budget), budget);
            case (MapValue s, MapValue t):
                return s.Entries.Count == t.Entries.Count
                    && AreAll(
                        s.Entries,
                        entry =>
                        {
                            budget.SpendText(entry.Key.Text.Length);
                            return t.TryGet(entry.Key.Text, out object? other) && AreEqual(entry.Value, other, budget);
                        },
                        budget
                    );
            default:
                return a is not null && ReferenceEquals(a, b);
        }
    }

    private static bool AreAll<T>(IEnumerable<T> parts, Func<T, bool> isEqual, TemplateBudget budget)
    {
        budget.Enter();
        bool equal = parts.All(isEqual);
        budget.Leave();
        return equal;
    }

    internal static int Compare(object? a, object? b, TemplateBudget budget)
    {
        if (TryGetNumber(a, out long x) && TryGetNumber(b, out long y))
            return x.CompareTo(y);
        if (TryGetReal(a, out double r) && TryGetReal(b, out double q))
            return r.CompareTo(q);
        if (a is MarkedText s && b is MarkedText t)
            return CompareText(s.Text, t.Text, budget);
        throw new TemplateFailure($"it compares the order of {Describe(a)} and {Describe(b)}");
    }

    /// <summary>The order of code points. That of UTF-16 has the surrogates before the characters from U+E000 on.</summary>
    internal static int CompareText(string a, string b, TemplateBudget budget)
    {
        budget.SpendText(Math.Min(a.Length, b.Length));
        int same = a.AsSpan().CommonPrefixLength(b);
        if (same == a.Length || same == b.Length)
            return a.Length.CompareTo(b.Length);
        return Rank(a[same]).CompareTo(Rank(b[same]));

        static int Rank(char c) => char.IsSurrogate(c) ? c + char.MaxValue : c;
    }

    internal static bool Contains(object? container, object? value, TemplateBudget budget)
    {
        switch (container)
        {
            case UndefinedValue:
                return false;
            case MarkedText text when value is MarkedText part:
                budget.SpendSearch(text.Text, part.Text);
                return text.Text.Contains(part.Text, StringComparison.Ordinal);
            case MapValue map:
                if (value is not MarkedText key)
                    return false;
                budget.SpendText(key.Text.Length);
                return map.TryGet(key.Text, out _);
            case ListValue list:
                foreach (object? item in list.Items)
                {
                    if (AreEqual(item, value, budget))
                        return true;
                }

                return false;
            default:
                throw new TemplateFailure($"it looks for {Describe(value)} in {Describe(container)}");
        }
    }

    /// <summary>What a loop goes through: the elements of a list, the keys of a mapping, the characters of a text.</summary>
    internal static IReadOnlyList<object?> GetElements(object? value, TemplateBudget budget)
    {
        switch (value)
        {
            case ListValue list:
                return list.Items;
            case UndefinedValue:
                return [];
            case MapValue map:
                budget.Spend(map.Entries.Count);
                return [.. map.Entries.Select(entry => entry.Key)];
            case MarkedText text:
                budget.Spend(text.Text.Length);
                List<object?> characters = [];
                for (int i = 0; i < text.Text.Length; )
                {
                    int length = GetCharacterLength(text.Text, i);
                    characters.Add(new MarkedTextBuilder(budget).Append(text, i, length).Build());
                    i += length;
                }

                return characters;
            default:
                throw new TemplateFailure($"it goes through the elements of {Describe(value)}");
        }
    }

    /// <summary>As Python counts: a character outside of the basic plane is one.</summary>
    internal static int CountCharacters(string text, TemplateBudget budget)
    {
        budget.SpendText(text.Length);
        int count = text.Length;
        for (int i = 0; (i = IndexOfPair(text, i)) >= 0; i += 2)
            count--;
        return count;
    }

    /// <summary>Where a character begins, of which there are more than <paramref name="number"/> or as many.</summary>
    internal static int FindCharacter(string text, int number)
    {
        int offset = 0;
        for (int i = 0; (i = IndexOfPair(text, i)) >= 0 && i + 1 - offset <= number; i += 2)
            offset++;
        return number + offset;
    }

    private static int IndexOfPair(string text, int start)
    {
        for (int i = start; i < text.Length; i++)
        {
            int next = text.AsSpan(i).IndexOfAnyInRange('\uD800', '\uDBFF');
            if (next < 0)
                break;
            i += next;
            if (GetCharacterLength(text, i) == 2)
                return i;
        }

        return -1;
    }

    internal static int GetCharacterLength(string text, int i) =>
        i + 1 < text.Length && char.IsSurrogatePair(text[i], text[i + 1]) ? 2 : 1;
}

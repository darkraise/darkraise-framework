using System.Globalization;

namespace Darkraise.Inference.Constraints;

/// <summary>A member that an object may have.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Value">The rule of its value.</param>
/// <param name="IsRequired">Whether the object cannot be without it.</param>
internal readonly record struct JsonMember(string Name, int Value, bool IsRequired);

/// <summary>
/// Writes the rules of JSON into a grammar. White space and digits have a limit, because small models write them without end.
/// </summary>
internal sealed partial class JsonRules
{
    private const int LongestIndent = 20;

    private readonly GrammarBuilder _builder = new();
    private readonly Dictionary<string, int> _shared = new(StringComparer.Ordinal);

    /// <summary>The place in the schema whose rules are written, for a message.</summary>
    internal string Place { get; set; } = "#";

    /// <summary>The tool that the schema belongs to, for a message; null when there is none.</summary>
    internal string? Tool { get; set; }

    /// <summary>Any value.</summary>
    internal int Anything => Shared("anything", rule =>
        {
            Add(rule, Of(Container));
            Add(rule, Of(Text()));
            Add(rule, Of(Number));
            Add(rule, Of(OneOf("true", "false", "null")));
        });

    /// <summary>Any object or list.</summary>
    internal int Container => Shared("container", rule =>
        {
            Add(rule, Of(Object([], Anything)));
            Add(rule, Of(List(Anything, 0, null)));
        });

    /// <summary>Any object.</summary>
    internal int AnyObject => Shared("object", rule => Add(rule, Of(Object([], Anything))));

    /// <summary>White space of any form between two signs.</summary>
    internal int LooseSpace => Shared("loose space", rule => Add(rule, Of(Repeat(Pattern("[ \t\r\n]")[0], 0, LongestIndent))));

    /// <summary>White space between two signs: nothing, a space, or one or two new lines with an indent.</summary>
    internal int Space => Shared("space", rule =>
        {
            int indent = Repeat(Pattern("[ \t]")[0], 0, LongestIndent);
            Add(rule);
            Add(rule, Pattern(" "));
            Add(rule, [.. Pattern("\n"), Of(indent)]);
            Add(rule, [.. Pattern("\n\n"), Of(indent)]);
        });

    internal static GrammarElement Of(int rule) => GrammarElement.Of(rule);

    /// <summary>Signs of ASCII as they stand, and sets of them in brackets, such as <c>[0-9a-f]</c>.</summary>
    internal static GrammarElement[] Pattern(string signs)
    {
        List<GrammarElement> elements = [];
        for (int i = 0; i < signs.Length; i++)
        {
            ByteSet set = default;
            if (signs[i] != '[')
            {
                elements.Add(GrammarElement.OneOf(set.With((byte)signs[i])));
                continue;
            }

            for (i++; signs[i] != ']'; i++)
            {
                char first = signs[i];
                if (signs[i + 1] == '-')
                    i += 2;
                for (char sign = first; sign <= signs[i]; sign++)
                    set = set.With((byte)sign);
            }

            elements.Add(GrammarElement.OneOf(set));
        }

        return [.. elements];
    }

    internal Grammar Build(int root) => _builder.Build(root);

    internal int AddRule() => _builder.AddRule();

    /// <summary>Adds an alternative to a rule.</summary>
    /// <exception cref="ArgumentException">The grammar becomes too large.</exception>
    internal void Add(int rule, params ReadOnlySpan<GrammarElement> elements)
    {
        if (!_builder.TryAdd(rule, elements))
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The JSON Schema is too large: with {Place}{(Tool is null ? "" : $" of the tool '{Tool}'")} its grammar has more than {Grammar.MaxElements} elements."
                )
            );
    }

    /// <summary>An object with members in a fixed order.</summary>
    /// <param name="members">The members.</param>
    /// <param name="others">The rule for the values of any other members, which come last, or null when there are none.</param>
    internal int Object(IReadOnlyList<JsonMember> members, int? others)
    {
        // What can still come: behind the opening brace, and behind another member.
        int first = AddRule();
        int next = AddRule();
        Add(first);
        Add(next);
        if (others is { } value)
        {
            int pair = Pair([Of(NameOtherThan(members))], value);
            Add(first, Of(pair), Of(next));
            Add(next, [.. Literal(","), Of(Space), Of(pair), Of(next)]);
        }

        for (int i = members.Count - 1; i >= 0; i--)
        {
            int pair = Pair(Quote(members[i].Name), members[i].Value);
            (int firstBehind, int nextBehind) = (first, next);
            (first, next) = (AddRule(), AddRule());
            Add(first, Of(pair), Of(nextBehind));
            Add(next, [.. Literal(","), Of(Space), Of(pair), Of(nextBehind)]);
            if (members[i].IsRequired)
                continue;
            Add(first, Of(firstBehind));
            Add(next, Of(nextBehind));
        }

        return Enclosed([.. Literal("{"), Of(Space), Of(first), .. Literal("}")]);
    }

    /// <summary>A list.</summary>
    /// <param name="item">The rule of its items.</param>
    /// <param name="min">The fewest items.</param>
    /// <param name="max">The most items, or null for any number.</param>
    internal int List(int item, int min, int? max)
    {
        int items = AddRule();
        if (min == 0)
            Add(items);
        if (max != 0)
        {
            int another = AddRule();
            Add(another, [.. Literal(","), Of(Space), Of(item), Of(Space)]);
            Add(items, Of(item), Of(Space), Of(Repeat(Of(another), Math.Max(min - 1, 0), max - 1)));
        }

        return Enclosed([.. Literal("["), Of(Space), Of(items), .. Literal("]")]);
    }

    /// <summary>A list of these items and no others.</summary>
    internal int List(IReadOnlyList<int> items)
    {
        List<GrammarElement> elements = [.. Literal("["), Of(Space)];
        for (int i = 0; i < items.Count; i++)
        {
            if (i > 0)
                elements.AddRange([.. Literal(","), Of(Space)]);
            elements.AddRange([Of(items[i]), Of(Space)]);
        }

        return Enclosed([.. elements, .. Literal("]")]);
    }

    private int Pair(GrammarElement[] name, int value)
    {
        int rule = AddRule();
        Add(rule, [.. name, .. Literal(":"), Of(Space), Of(value), Of(Space)]);
        return rule;
    }

    /// <summary>A rule that counts as a level; its last element has to be a byte.</summary>
    internal int Enclosed(GrammarElement[] elements)
    {
        int rule = _builder.AddRule(isContainer: true);
        Add(rule, elements);
        return rule;
    }

    /// <summary>A rule of these forms.</summary>
    private int OneOf(params ReadOnlySpan<string> patterns)
    {
        int rule = AddRule();
        foreach (string pattern in patterns)
            Add(rule, Pattern(pattern));
        return rule;
    }

    /// <summary>The same element several times, any number of times when there is no maximum.</summary>
    private int Repeat(GrammarElement element, int min, int? max)
    {
        int rule = AddRule();
        Add(rule);
        if (max is null)
            Add(rule, element, Of(rule));
        for (int i = (max ?? min) - 1; i >= 0; i--)
        {
            int rest = rule;
            rule = AddRule();
            if (i >= min)
                Add(rule);
            Add(rule, element, Of(rest));
        }

        return rule;
    }

    /// <summary>A rule that is written once, when it is first needed. It can lead to itself.</summary>
    internal int Shared(string name, Action<int> write)
    {
        if (_shared.TryGetValue(name, out int known))
            return known;
        int rule = AddRule();
        _shared.Add(name, rule);
        write(rule);
        return rule;
    }
}

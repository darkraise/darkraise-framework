using Darkraise.Text.Html.Core;

namespace Darkraise.Css.Selectors;

/// <summary>
/// The types, ids and classes of the elements around one, as a filter: a name it does not hold is on none of them, so that a
/// rule that asks for it further up needs no walk to be ruled out.
/// </summary>
internal readonly record struct AncestorNames(ulong A, ulong B, ulong C, ulong D)
{
    // The names a rule is ruled out by, at most.
    private const int MaxAsked = 4;

    internal AncestorNames With(HtmlElement element)
    {
        AncestorNames names = With(HashOf(element.LocalName, 1));
        // A foreign element matches a type selector of its written name too.
        if (element.Foreign is not null)
            names = names.WithAll();
        if (element.IdText is { } id)
            names = names.With(HashOf(id, 2));
        ReadOnlySpan<char> rest = element.ClassText;
        while (ClassSelector.TryNextWord(ref rest, out ReadOnlySpan<char> word))
            names = names.With(HashOf(word, 3));
        return names;
    }

    internal bool MayHold(byte[] asked)
    {
        foreach (byte bit in asked)
        {
            ulong part = (bit >> 6) switch
            {
                0 => A,
                1 => B,
                2 => C,
                _ => D,
            };
            if ((part >> (bit & 63) & 1) == 0)
                return false;
        }
        return true;
    }

    // What a selector asks of the elements around the one it matches.
    internal static byte[] AskedBy(ComplexSelector selector)
    {
        List<byte>? asked = null;
        for (int i = selector.Combinators.Length - 1; i >= 0; i--)
        {
            // What stands before a sibling is not around the element.
            if (selector.Combinators[i] is not (Combinator.Descendant or Combinator.Child))
                break;
            foreach (SimpleSelector simple in selector.Compounds[i])
            {
                byte? hash = simple switch
                {
                    TypeSelector { LocalName: { } type } => HashOf(type, 1),
                    IdSelector id => HashOf(id.Id, 2),
                    ClassSelector cls => HashOf(cls.Name, 3),
                    _ => null,
                };
                if (hash is not { } bit)
                    continue;
                (asked ??= []).Add(bit);
                if (asked.Count == MaxAsked)
                    return [.. asked];
            }
        }
        return asked is null ? [] : [.. asked];
    }

    private AncestorNames With(byte bit)
    {
        ulong one = 1UL << (bit & 63);
        return (bit >> 6) switch
        {
            0 => this with { A = A | one },
            1 => this with { B = B | one },
            2 => this with { C = C | one },
            _ => this with { D = D | one },
        };
    }

    private AncestorNames WithAll() => new(ulong.MaxValue, ulong.MaxValue, ulong.MaxValue, ulong.MaxValue);

    private static byte HashOf(ReadOnlySpan<char> name, uint kind)
    {
        uint hash = 2166136261 ^ kind;
        foreach (char c in name)
            // Quirks mode compares without case.
            hash = (hash ^ (char.IsSurrogate(c) ? 0u : char.ToUpperInvariant(c))) * 16777619;
        return (byte)(hash ^ (hash >> 8) ^ (hash >> 16) ^ (hash >> 24));
    }
}

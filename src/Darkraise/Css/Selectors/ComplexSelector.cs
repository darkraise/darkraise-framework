using System.Text;

namespace Darkraise.Css.Selectors;

internal enum Combinator
{
    Descendant,
    Child,
    NextSibling,
    SubsequentSibling,
}

internal enum CssPseudoElement
{
    None,
    Before,
    After,
    Marker,
    Placeholder,
    Selection,
    Backdrop,
    FileSelectorButton,

    // ::first-line, ::first-letter and the other ::-webkit- names, which Chrome keeps in a style sheet and D3 leaves out:
    // the rule stays valid and this selector never matches.
    Unsupported,
}

/// <summary>
/// The pseudo-element at the end of a selector, <see cref="CssPseudoElement.None"/> where <c>::slotted()</c> or
/// <c>::part()</c> stands alone.
/// </summary>
internal sealed class PseudoTail(CssPseudoElement element, string? name)
{
    internal CssPseudoElement Element { get; } = element;

    internal string? Name { get; } = name;

    // The compound of ::slotted(): what a slot of the sheet's own shadow tree shows.
    internal ComplexSelector[]? Slotted { get; init; }

    // The names of ::part(), and the states asked of the part.
    internal string[]? Parts { get; init; }

    internal SimpleSelector[] States { get; init; } = [];
}

/// <summary>
/// Compound selectors joined by combinators, left to right; <c>Combinators[i]</c> joins <c>Compounds[i]</c> and
/// <c>Compounds[i + 1]</c>. A pseudo-element belongs to the last compound.
/// </summary>
internal sealed class ComplexSelector
{
    internal ComplexSelector(SimpleSelector[][] compounds, Combinator[] combinators, PseudoTail? tail)
    {
        Compounds = compounds;
        Combinators = combinators;
        Tail = tail;
        CssSpecificity specificity = PseudoElement == CssPseudoElement.None ? default : CssSpecificity.Type;
        if (IsAcrossTrees)
        {
            specificity += CssSpecificity.Type + CssSpecificity.Max(tail!.Slotted ?? []);
            foreach (SimpleSelector state in tail.States)
                specificity += state.Specificity;
        }
        int size = 0;
        foreach (SimpleSelector[] compound in compounds)
        foreach (SimpleSelector simple in compound)
        {
            specificity += simple.Specificity;
            size += simple.Size;
        }
        size += tail?.Slotted?.Sum(slotted => slotted.Size) ?? 0;
        Specificity = specificity;
        Size = Math.Max(size, 1);
    }

    internal SimpleSelector[][] Compounds { get; }

    internal Combinator[] Combinators { get; }

    internal PseudoTail? Tail { get; }

    internal CssPseudoElement PseudoElement => Tail?.Element ?? CssPseudoElement.None;

    internal string? PseudoElementName => Tail?.Name;

    // ::slotted() and ::part() name elements of another tree than the sheet's, so a document's own sheet gives them nothing.
    internal bool IsAcrossTrees => Tail is { Slotted: not null } or { Parts: not null };

    // The elements it matches are those of its last compound.
    internal bool SelectsElements => PseudoElement == CssPseudoElement.None && !IsAcrossTrees;

    internal CssSpecificity Specificity { get; }

    // Simple selectors counted through every argument list and nesting selector; the parser refuses a selector over
    // SelectorParser.MaxSize, which bounds both the matcher's work per element and its recursion.
    internal int Size { get; }

    internal bool IsRelative => Compounds[0] is [AnchorSelector];

    internal void Write(StringBuilder builder)
    {
        for (int i = 0; i < Compounds.Length; i++)
        {
            if (i > 0)
            {
                bool afterAnchor = i == 1 && IsRelative;
                builder.Append(
                    Combinators[i - 1] switch
                    {
                        Combinator.Descendant => afterAnchor ? "" : " ",
                        Combinator.Child => afterAnchor ? "> " : " > ",
                        Combinator.NextSibling => afterAnchor ? "+ " : " + ",
                        _ => afterAnchor ? "~ " : " ~ ",
                    }
                );
            }
            WriteCompound(builder, Compounds[i], last: i == Compounds.Length - 1);
        }
        if (Tail?.Slotted is { } slotted)
        {
            CssSerializer.WriteList(builder.Append("::slotted("), slotted);
            builder.Append(')');
        }
        if (Tail?.Parts is { } parts)
        {
            builder.Append("::part(").AppendJoin(' ', parts).Append(')');
            foreach (SimpleSelector state in Tail.States)
                state.Write(builder);
        }
        if (PseudoElement != CssPseudoElement.None)
            builder.Append("::").Append(PseudoElementName);
    }

    private void WriteCompound(StringBuilder builder, SimpleSelector[] compound, bool last)
    {
        int start = builder.Length;
        foreach (SimpleSelector simple in compound)
        {
            if (simple is TypeSelector { IsBareUniversal: true } && compound.Length > 1)
                continue;
            simple.Write(builder);
        }
        if (builder.Length == start && compound is not [AnchorSelector] && !(last && !SelectsElements))
            builder.Append('*');
    }

    public override string ToString()
    {
        var builder = new StringBuilder();
        Write(builder);
        return builder.ToString();
    }
}

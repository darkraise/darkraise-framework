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
/// Compound selectors joined by combinators, left to right; <c>Combinators[i]</c> joins <c>Compounds[i]</c> and
/// <c>Compounds[i + 1]</c>. A pseudo-element belongs to the last compound.
/// </summary>
internal sealed class ComplexSelector
{
    internal ComplexSelector(
        SimpleSelector[][] compounds,
        Combinator[] combinators,
        CssPseudoElement pseudoElement,
        string? pseudoElementName
    )
    {
        Compounds = compounds;
        Combinators = combinators;
        PseudoElement = pseudoElement;
        PseudoElementName = pseudoElementName;
        CssSpecificity specificity = pseudoElement == CssPseudoElement.None ? default : CssSpecificity.Type;
        int size = 0;
        foreach (SimpleSelector[] compound in compounds)
        foreach (SimpleSelector simple in compound)
        {
            specificity += simple.Specificity;
            size += simple.Size;
        }
        Specificity = specificity;
        Size = Math.Max(size, 1);
    }

    internal SimpleSelector[][] Compounds { get; }

    internal Combinator[] Combinators { get; }

    internal CssPseudoElement PseudoElement { get; }

    internal string? PseudoElementName { get; }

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
        if (builder.Length == start && compound is not [AnchorSelector] && !(last && PseudoElement != CssPseudoElement.None))
            builder.Append('*');
    }

    public override string ToString()
    {
        var builder = new StringBuilder();
        Write(builder);
        return builder.ToString();
    }
}

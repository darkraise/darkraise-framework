namespace Darkraise.Documents.Office.Word;

/// <summary>
/// A text in one look. The look is what the text itself and its own style say; what the style of the whole paragraph adds is not
/// in it.
/// </summary>
/// <param name="text">The text. A tab is <c>\t</c>.</param>
public sealed class WordText(string text) : WordInline
{
    /// <summary>The text.</summary>
    public string Text { get; set; } = text;

    /// <summary>The name of its own style, for example "Strong".</summary>
    public string? Style { get; set; }

    /// <summary>Whether it is bold by itself or its own style; what the paragraph's style says is not repeated here.</summary>
    public bool IsBold { get; set; }

    /// <summary>Whether it is italic.</summary>
    public bool IsItalic { get; set; }

    /// <summary>Whether it is underlined.</summary>
    public bool IsUnderlined { get; set; }

    /// <summary>Whether it is struck through.</summary>
    public bool IsStruck { get; set; }

    /// <summary>Whether it is above or below the line.</summary>
    public WordPosition Position { get; set; }

    /// <summary>Whether its small letters are shown as capitals.</summary>
    public bool IsCapitals { get; set; }

    /// <summary>Whether its small letters are shown as small capitals.</summary>
    public bool IsSmallCapitals { get; set; }

    /// <summary>Whether it is not shown.</summary>
    public bool IsHidden { get; set; }

    /// <summary>The name of the font.</summary>
    public string? Font { get; set; }

    /// <summary>The size in points.</summary>
    public double? Size { get; set; }

    /// <summary>The colour as six hexadecimal digits, red first.</summary>
    public string? Color { get; set; }

    /// <summary>The colour behind it as six hexadecimal digits, red first.</summary>
    public string? Highlight { get; set; }

    internal WordText With(string text)
    {
        var copy = (WordText)MemberwiseClone();
        copy.Text = text;
        return copy;
    }

    internal bool LooksLike(WordText other) =>
        (Style, Link, Position, Font, Size, Color, Highlight)
            == (other.Style, other.Link, other.Position, other.Font, other.Size, other.Color, other.Highlight)
        && (IsBold, IsItalic, IsUnderlined, IsStruck, IsCapitals, IsSmallCapitals, IsHidden)
            == (
                other.IsBold,
                other.IsItalic,
                other.IsUnderlined,
                other.IsStruck,
                other.IsCapitals,
                other.IsSmallCapitals,
                other.IsHidden
            );
}

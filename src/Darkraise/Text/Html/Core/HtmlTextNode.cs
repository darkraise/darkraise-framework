using Darkraise.Text.Html.Serialization;

namespace Darkraise.Text.Html.Core;

/// <summary>
/// Represents a text node in an HTML document. The node holds the characters themselves, with no character
/// references: <c>&amp;</c> is one character, and output escapes it where the text is not raw.
/// </summary>
public sealed class HtmlTextNode : HtmlNode
{
    /// <inheritdoc/>
    public override HtmlNodeType NodeType => HtmlNodeType.Text;

    /// <inheritdoc/>
    public override string NodeName => "#text";

    /// <summary>Gets or sets the characters of this node. They are held as given and escaped on output.</summary>
    public string Text
    {
        get => _text;
        set
        {
            var old = _text;
            _text = value;
            Observer?.CharacterDataChanged(this, old);
        }
    }

    private string _text = string.Empty;

    /// <inheritdoc/>
    /// <remarks>Maps to <see cref="Text"/>.</remarks>
    public override string? NodeValue
    {
        get => Text;
        set => Text = value ?? string.Empty;
    }

    /// <summary>Gets the characters of this node: the same string as <see cref="Text"/>, never decoded again.</summary>
    public override string InnerText => Text;

    /// <inheritdoc/>
    public override string InnerHtml => HtmlWriter.OuterMarkup(this);

    /// <inheritdoc/>
    public override string OuterHtml => HtmlWriter.OuterMarkup(this);

    /// <summary>
    /// Initializes a new <see cref="HtmlTextNode"/> with the given characters.
    /// </summary>
    /// <param name="text">The characters of the node, not escaped: output escapes them.</param>
    public HtmlTextNode(string text = "")
    {
        Text = text;
    }

    /// <inheritdoc/>
    public override HtmlNode Clone(bool deep = true) => new HtmlTextNode(Text);

    /// <summary>Returns the characters of this node, not escaped: the same string as <see cref="Text"/>.</summary>
    public override string ToString() => Text;
}

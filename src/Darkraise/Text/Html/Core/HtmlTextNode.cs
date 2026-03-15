namespace Darkraise.Text.Html.Core;

/// <summary>
/// Represents a text node in an HTML document — the raw character data between elements.
/// </summary>
public sealed class HtmlTextNode : HtmlNode
{
    /// <inheritdoc/>
    public override HtmlNodeType NodeType => HtmlNodeType.Text;

    /// <inheritdoc/>
    public override string NodeName => "#text";

    /// <summary>Gets or sets the raw text content of this node (HTML entities are not decoded).</summary>
    public string Text { get; set; }

    /// <inheritdoc/>
    /// <remarks>Maps to <see cref="Text"/>.</remarks>
    public override string? NodeValue
    {
        get => Text;
        set => Text = value ?? string.Empty;
    }

    /// <summary>
    /// Gets the decoded, plain-text representation of this node.
    /// HTML entities in <see cref="Text"/> are decoded.
    /// </summary>
    public override string InnerText => HtmlConstants.DecodeEntities(Text);

    /// <inheritdoc/>
    public override string InnerHtml => Text;

    /// <inheritdoc/>
    public override string OuterHtml => Text;

    /// <summary>
    /// Initializes a new <see cref="HtmlTextNode"/> with the given raw text.
    /// </summary>
    /// <param name="text">The raw text content (HTML entities must already be encoded if needed).</param>
    public HtmlTextNode(string text = "")
    {
        Text = text;
    }

    /// <inheritdoc/>
    public override HtmlNode Clone(bool deep = true) => new HtmlTextNode(Text);

    /// <summary>Returns the raw text content of this node.</summary>
    public override string ToString() => Text;
}

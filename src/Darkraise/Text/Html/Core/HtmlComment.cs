using Darkraise.Text.Html.Serialization;

namespace Darkraise.Text.Html.Core;

/// <summary>
/// Represents an HTML comment node — content of the form <c>&lt;!-- data --&gt;</c>.
/// </summary>
public sealed class HtmlComment : HtmlNode
{
    /// <inheritdoc/>
    public override HtmlNodeType NodeType => HtmlNodeType.Comment;

    /// <inheritdoc/>
    public override string NodeName => "#comment";

    /// <summary>Gets or sets the comment text, not including the surrounding <c>&lt;!--</c> and <c>--&gt;</c>.</summary>
    public string Data
    {
        get => _data;
        set
        {
            _data = value;
            Observer?.CharacterDataChanged(this);
        }
    }

    private string _data = string.Empty;

    /// <inheritdoc/>
    /// <remarks>Maps to <see cref="Data"/>.</remarks>
    public override string? NodeValue
    {
        get => Data;
        set => Data = value ?? string.Empty;
    }

    /// <summary>Comments contribute no visible text; always returns an empty string.</summary>
    public override string InnerText => string.Empty;

    /// <inheritdoc/>
    public override string InnerHtml => string.Empty;

    /// <inheritdoc/>
    public override string OuterHtml => HtmlWriter.OuterMarkup(this);

    /// <summary>
    /// Initializes a new <see cref="HtmlComment"/> with the given comment data.
    /// </summary>
    /// <param name="data">The comment body, not including the <c>&lt;!--</c>/<c>--&gt;</c> delimiters.</param>
    public HtmlComment(string data = "")
    {
        Data = data;
    }

    /// <inheritdoc/>
    public override HtmlNode Clone(bool deep = true) => new HtmlComment(Data);

    /// <summary>Returns the full comment markup.</summary>
    /// <remarks>
    /// Never throws: under a <c>script</c>, <c>style</c> or <c>xmp</c> element, a comment holding that element's end
    /// tag is written with <c>&amp;</c>, <c>&lt;</c> and <c>&gt;</c> escaped.
    /// </remarks>
    public override string ToString() => HtmlWriter.OuterMarkup(this, escapeRefusedRawText: true);
}

namespace Darkraise.Text.Html.Core;

/// <summary>
/// Identifies the type of an <see cref="HtmlNode"/>.
/// </summary>
public enum HtmlNodeType
{
    /// <summary>
    /// The node is an <see cref="HtmlDocument"/> representing the root of the document tree.
    /// </summary>
    Document = 1,

    /// <summary>
    /// The node is an <see cref="HtmlElement"/> representing an HTML element (tag).
    /// </summary>
    Element = 2,

    /// <summary>
    /// The node is an <see cref="HtmlTextNode"/> containing the text content between tags.
    /// </summary>
    Text = 3,

    /// <summary>
    /// The node is an <see cref="HtmlComment"/> containing an HTML comment.
    /// </summary>
    Comment = 4,

    /// <summary>
    /// The node is an <see cref="HtmlDocumentType"/> representing a DOCTYPE declaration.
    /// </summary>
    DocumentType = 5,

    /// <summary>
    /// The node is an <see cref="HtmlAttribute"/> of an element. An attribute is never a child of any node; it is
    /// reached through its element or the XPath attribute axis.
    /// </summary>
    Attribute = 6,

    /// <summary>A document fragment: a parentless container whose children move into a node it is inserted into.</summary>
    DocumentFragment = 11,
}

using Darkraise.Text.Html.Core;

namespace Darkraise.Css;

/// <summary>Says which style elements and attributes of a document count.</summary>
internal interface IStyleRules
{
    /// <summary>Gets whether any may be refused.</summary>
    bool IsActive { get; }

    /// <summary>Whether the text of a style element, or of an element's style attribute, counts.</summary>
    bool Allows(HtmlElement element, string text, bool isAttribute);
}

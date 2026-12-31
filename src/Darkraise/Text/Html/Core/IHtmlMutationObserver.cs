namespace Darkraise.Text.Html.Core;

/// <summary>
/// Told of every change to the nodes of the document it is set on (<see cref="HtmlDocument.MutationObserver"/>), after
/// the change is made (<see cref="Changing"/> before it): a node's document is its <see cref="HtmlNode.OwnerDocument"/>, so detached nodes the document
/// created and the content of its <c>template</c> elements report too.
/// </summary>
internal interface IHtmlMutationObserver
{
    /// <summary>The children or an attribute of <paramref name="node"/> are about to change.</summary>
    void Changing(HtmlNode node) { }

    /// <summary>An element became the host of a shadow tree.</summary>
    void ShadowAttached(HtmlElement host) { }

    void ChildInserted(HtmlNode parent, HtmlNode child);

    /// <summary>A child was removed; <paramref name="previous"/> is the sibling it stood after, null for the first.</summary>
    void ChildRemoved(HtmlNode parent, HtmlNode child, HtmlNode? previous);

    /// <summary>An attribute was set, changed or removed; <paramref name="oldValue"/> is null when it was added.</summary>
    void AttributeChanged(HtmlElement element, string name, string? oldValue);

    /// <summary>
    /// The characters of a text node, the data of a comment or a field of a doctype changed; <paramref name="oldValue"/> is
    /// what it was.
    /// </summary>
    void CharacterDataChanged(HtmlNode node, string? oldValue);
}

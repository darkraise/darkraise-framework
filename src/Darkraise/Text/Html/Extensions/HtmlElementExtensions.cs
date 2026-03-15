using System.Text;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Text.Html.Extensions;

/// <summary>
/// jQuery-inspired extension methods that operate on a single <see cref="HtmlElement"/>
/// for class manipulation, attribute access, content mutation, and structural operations.
/// </summary>
public static class HtmlElementExtensions
{
    private const string ClassAttribute = "class";
    private const string DataAttributePrefix = "data-";

    // -------------------------------------------------------------------------
    // CSS class helpers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="element"/> has <paramref name="className"/>
    /// as one of its CSS class tokens.  The comparison is ordinal and case-sensitive.
    /// </summary>
    /// <param name="element">The element to inspect.</param>
    /// <param name="className">A single CSS class token (must not contain whitespace).</param>
    /// <exception cref="ArgumentNullException">
    /// When <paramref name="element"/> or <paramref name="className"/> is <see langword="null"/>.
    /// </exception>
    public static bool HasClass(this HtmlElement element, string className)
    {
        if (element is null)
        {
            throw new ArgumentNullException(nameof(element));
        }

        if (className is null)
        {
            throw new ArgumentNullException(nameof(className));
        }

        return Array.IndexOf(element.ClassList, className) >= 0;
    }

    /// <summary>
    /// Adds <paramref name="className"/> to the element's <c>class</c> attribute if it is not
    /// already present.  Has no effect when the class is already set.
    /// </summary>
    /// <param name="element">The element to modify.</param>
    /// <param name="className">A single CSS class token to add.</param>
    /// <exception cref="ArgumentNullException">
    /// When <paramref name="element"/> or <paramref name="className"/> is <see langword="null"/>.
    /// </exception>
    public static void AddClass(this HtmlElement element, string className)
    {
        if (element is null)
        {
            throw new ArgumentNullException(nameof(element));
        }

        if (className is null)
        {
            throw new ArgumentNullException(nameof(className));
        }

        if (HasClass(element, className))
        {
            return;
        }

        var current = element.ClassName;
        element.ClassName = string.IsNullOrEmpty(current) ? className : $"{current} {className}";
    }

    /// <summary>
    /// Removes <paramref name="className"/> from the element's <c>class</c> attribute.
    /// Has no effect when the class is not present.
    /// </summary>
    /// <param name="element">The element to modify.</param>
    /// <param name="className">A single CSS class token to remove.</param>
    /// <exception cref="ArgumentNullException">
    /// When <paramref name="element"/> or <paramref name="className"/> is <see langword="null"/>.
    /// </exception>
    public static void RemoveClass(this HtmlElement element, string className)
    {
        if (element is null)
        {
            throw new ArgumentNullException(nameof(element));
        }

        if (className is null)
        {
            throw new ArgumentNullException(nameof(className));
        }

        var classList = element.ClassList;
        if (classList.Length == 0)
        {
            return;
        }

        var remaining = classList.Where(c => !string.Equals(c, className, StringComparison.Ordinal));
        element.ClassName = string.Join(' ', remaining);
    }

    /// <summary>
    /// Adds <paramref name="className"/> when it is absent; removes it when it is present.
    /// </summary>
    /// <param name="element">The element to modify.</param>
    /// <param name="className">A single CSS class token to toggle.</param>
    /// <exception cref="ArgumentNullException">
    /// When <paramref name="element"/> or <paramref name="className"/> is <see langword="null"/>.
    /// </exception>
    public static void ToggleClass(this HtmlElement element, string className)
    {
        if (element is null)
        {
            throw new ArgumentNullException(nameof(element));
        }

        if (className is null)
        {
            throw new ArgumentNullException(nameof(className));
        }

        if (HasClass(element, className))
        {
            RemoveClass(element, className);
        }
        else
        {
            AddClass(element, className);
        }
    }

    // -------------------------------------------------------------------------
    // data-* attribute helpers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Gets the value of the <c>data-<paramref name="key"/></c> attribute,
    /// or <see langword="null"/> when the attribute is not present.
    /// </summary>
    /// <param name="element">The element to read from.</param>
    /// <param name="key">The data key, without the <c>data-</c> prefix.</param>
    /// <returns>The attribute value, or <see langword="null"/> if the attribute does not exist.</returns>
    /// <exception cref="ArgumentNullException">
    /// When <paramref name="element"/> or <paramref name="key"/> is <see langword="null"/>.
    /// </exception>
    public static string? Data(this HtmlElement element, string key)
    {
        if (element is null)
        {
            throw new ArgumentNullException(nameof(element));
        }

        if (key is null)
        {
            throw new ArgumentNullException(nameof(key));
        }

        return element.GetAttributeValue($"{DataAttributePrefix}{key}");
    }

    /// <summary>
    /// Sets the <c>data-<paramref name="key"/></c> attribute to <paramref name="value"/>.
    /// </summary>
    /// <param name="element">The element to modify.</param>
    /// <param name="key">The data key, without the <c>data-</c> prefix.</param>
    /// <param name="value">The value to assign.</param>
    /// <exception cref="ArgumentNullException">
    /// When <paramref name="element"/>, <paramref name="key"/>, or <paramref name="value"/>
    /// is <see langword="null"/>.
    /// </exception>
    public static void Data(this HtmlElement element, string key, string value)
    {
        if (element is null)
        {
            throw new ArgumentNullException(nameof(element));
        }

        if (key is null)
        {
            throw new ArgumentNullException(nameof(key));
        }

        if (value is null)
        {
            throw new ArgumentNullException(nameof(value));
        }

        element.SetAttribute($"{DataAttributePrefix}{key}", value);
    }

    // -------------------------------------------------------------------------
    // Inner HTML / text helpers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns the inner HTML markup of <paramref name="element"/> — equivalent to reading
    /// <see cref="HtmlNode.InnerHtml"/>.
    /// </summary>
    /// <param name="element">The element to read.</param>
    /// <exception cref="ArgumentNullException">When <paramref name="element"/> is <see langword="null"/>.</exception>
    public static string Html(this HtmlElement element)
    {
        if (element is null)
        {
            throw new ArgumentNullException(nameof(element));
        }

        return element.InnerHtml;
    }

    /// <summary>
    /// Replaces all children of <paramref name="element"/> with the nodes produced by parsing
    /// <paramref name="html"/> as an HTML fragment.
    /// </summary>
    /// <param name="element">The element whose content is replaced.</param>
    /// <param name="html">The HTML markup to parse and insert.</param>
    /// <exception cref="ArgumentNullException">
    /// When <paramref name="element"/> or <paramref name="html"/> is <see langword="null"/>.
    /// </exception>
    public static void Html(this HtmlElement element, string html)
    {
        if (element is null)
        {
            throw new ArgumentNullException(nameof(element));
        }

        if (html is null)
        {
            throw new ArgumentNullException(nameof(html));
        }

        // Remove all existing children.
        Empty(element);

        if (html.Length == 0)
        {
            return;
        }

        // Parse the fragment using this element as the context so that implicit auto-close
        // rules are applied correctly (e.g. a <td> fragment inside a <tr> context).
        var fragment = HtmlParser.ParseFragment(html, element);

        // Adopt every top-level child from the fragment into this element.
        // We snapshot the children first because AppendChild mutates the fragment tree.
        var children = fragment.ChildNodes.ToList();
        foreach (var child in children)
        {
            element.AppendChild(child);
        }
    }

    /// <summary>
    /// Returns the plain-text content of <paramref name="element"/> with all HTML markup stripped —
    /// equivalent to reading <see cref="HtmlNode.InnerText"/>.
    /// </summary>
    /// <param name="element">The element to read.</param>
    /// <exception cref="ArgumentNullException">When <paramref name="element"/> is <see langword="null"/>.</exception>
    public static string Text(this HtmlElement element)
    {
        if (element is null)
        {
            throw new ArgumentNullException(nameof(element));
        }

        return element.InnerText;
    }

    /// <summary>
    /// Replaces all children of <paramref name="element"/> with a single <see cref="HtmlTextNode"/>
    /// carrying <paramref name="text"/> as its raw content.
    /// </summary>
    /// <param name="element">The element whose content is replaced.</param>
    /// <param name="text">The text to set.  The value is used as-is (no HTML encoding is applied).</param>
    /// <exception cref="ArgumentNullException">
    /// When <paramref name="element"/> or <paramref name="text"/> is <see langword="null"/>.
    /// </exception>
    public static void Text(this HtmlElement element, string text)
    {
        if (element is null)
        {
            throw new ArgumentNullException(nameof(element));
        }

        if (text is null)
        {
            throw new ArgumentNullException(nameof(text));
        }

        Empty(element);

        if (text.Length == 0)
        {
            return;
        }

        var textNode = element.OwnerDocument is not null
            ? element.OwnerDocument.CreateTextNode(text)
            : new HtmlTextNode(text);

        element.AppendChild(textNode);
    }

    // -------------------------------------------------------------------------
    // Attribute helpers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns the value of the named attribute, or <see langword="null"/> when the attribute
    /// is not present.  Attribute lookup is case-insensitive.
    /// </summary>
    /// <param name="element">The element to read from.</param>
    /// <param name="name">The attribute name.</param>
    /// <exception cref="ArgumentNullException">
    /// When <paramref name="element"/> or <paramref name="name"/> is <see langword="null"/>.
    /// </exception>
    public static string? Attr(this HtmlElement element, string name)
    {
        if (element is null)
        {
            throw new ArgumentNullException(nameof(element));
        }

        if (name is null)
        {
            throw new ArgumentNullException(nameof(name));
        }

        return element.GetAttributeValue(name);
    }

    /// <summary>
    /// Sets the named attribute to <paramref name="value"/>.
    /// </summary>
    /// <param name="element">The element to modify.</param>
    /// <param name="name">The attribute name.</param>
    /// <param name="value">The attribute value.</param>
    /// <exception cref="ArgumentNullException">
    /// When <paramref name="element"/>, <paramref name="name"/>, or <paramref name="value"/>
    /// is <see langword="null"/>.
    /// </exception>
    public static void Attr(this HtmlElement element, string name, string value)
    {
        if (element is null)
        {
            throw new ArgumentNullException(nameof(element));
        }

        if (name is null)
        {
            throw new ArgumentNullException(nameof(name));
        }

        if (value is null)
        {
            throw new ArgumentNullException(nameof(value));
        }

        element.SetAttribute(name, value);
    }

    // -------------------------------------------------------------------------
    // Structural mutation
    // -------------------------------------------------------------------------

    /// <summary>
    /// Wraps <paramref name="element"/> inside <paramref name="wrapper"/>.
    /// The wrapper is inserted at the position of <paramref name="element"/> in the tree and
    /// <paramref name="element"/> becomes the sole child of the wrapper.
    /// </summary>
    /// <param name="element">The element to wrap.</param>
    /// <param name="wrapper">The new parent element.</param>
    /// <exception cref="ArgumentNullException">
    /// When <paramref name="element"/> or <paramref name="wrapper"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// When <paramref name="element"/> has no parent and therefore has no position in the tree
    /// at which to insert the wrapper.
    /// </exception>
    public static void Wrap(this HtmlElement element, HtmlElement wrapper)
    {
        if (element is null)
        {
            throw new ArgumentNullException(nameof(element));
        }

        if (wrapper is null)
        {
            throw new ArgumentNullException(nameof(wrapper));
        }

        var parent = element.ParentNode
            ?? throw new InvalidOperationException("Cannot wrap a detached element (it has no parent).");

        // Place the wrapper where the element currently sits.
        parent.InsertBefore(wrapper, element);

        // Move the element into the wrapper.
        parent.RemoveChild(element);
        wrapper.AppendChild(element);
    }

    /// <summary>
    /// Replaces <paramref name="element"/> in the tree with all of its children.
    /// The element itself is removed; its children are inserted at its former position
    /// in document order.
    /// </summary>
    /// <param name="element">The element to unwrap.</param>
    /// <exception cref="ArgumentNullException">When <paramref name="element"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">When <paramref name="element"/> has no parent.</exception>
    public static void Unwrap(this HtmlElement element)
    {
        if (element is null)
        {
            throw new ArgumentNullException(nameof(element));
        }

        var parent = element.ParentNode
            ?? throw new InvalidOperationException("Cannot unwrap a detached element (it has no parent).");

        // Snapshot children before mutation because the list is live.
        var children = element.ChildNodes.ToList();

        foreach (var child in children)
        {
            parent.InsertBefore(child, element);
        }

        parent.RemoveChild(element);
    }

    /// <summary>
    /// Removes all child nodes from <paramref name="element"/>.
    /// </summary>
    /// <param name="element">The element to clear.</param>
    /// <exception cref="ArgumentNullException">When <paramref name="element"/> is <see langword="null"/>.</exception>
    public static void Empty(this HtmlElement element)
    {
        if (element is null)
        {
            throw new ArgumentNullException(nameof(element));
        }

        // Walk the live list via stable next-sibling links.
        var child = element.FirstChild;
        while (child is not null)
        {
            var next = child.NextSibling;
            element.RemoveChild(child);
            child = next;
        }
    }

    /// <summary>
    /// Replaces <paramref name="element"/> in the tree with <paramref name="replacement"/>.
    /// </summary>
    /// <param name="element">The element to replace.</param>
    /// <param name="replacement">The node to insert in place of <paramref name="element"/>.</param>
    /// <exception cref="ArgumentNullException">
    /// When <paramref name="element"/> or <paramref name="replacement"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">When <paramref name="element"/> has no parent.</exception>
    public static void ReplaceWith(this HtmlElement element, HtmlNode replacement)
    {
        if (element is null)
        {
            throw new ArgumentNullException(nameof(element));
        }

        if (replacement is null)
        {
            throw new ArgumentNullException(nameof(replacement));
        }

        var parent = element.ParentNode
            ?? throw new InvalidOperationException("Cannot replace a detached element (it has no parent).");

        parent.ReplaceChild(replacement, element);
    }
}

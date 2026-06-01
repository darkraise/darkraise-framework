using System.Text;

namespace Darkraise.Text.Html.Core;

/// <summary>
/// Represents an HTML element node — a tag such as <c>&lt;div&gt;</c>, <c>&lt;p&gt;</c>, or <c>&lt;img&gt;</c>.
/// </summary>
public class HtmlElement : HtmlNode
{
    private readonly Dictionary<string, HtmlAttribute> _attributes = new(StringComparer.OrdinalIgnoreCase);

    // -------------------------------------------------------------------------
    // Identity
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    public override HtmlNodeType NodeType => HtmlNodeType.Element;

    /// <summary>
    /// Gets the upper-case tag name of this element (e.g. <c>DIV</c>, <c>IMG</c>).
    /// </summary>
    public string TagName { get; }

    /// <summary>
    /// Gets the lower-case local name of this element (e.g. <c>div</c>, <c>img</c>).
    /// </summary>
    public string LocalName { get; }

    /// <inheritdoc/>
    /// <remarks>Returns <see cref="TagName"/>.</remarks>
    public override string NodeName => TagName;

    /// <inheritdoc/>
    /// <remarks>Element nodes do not carry a node value; always <see langword="null"/>.</remarks>
    public override string? NodeValue
    {
        get => null;
        set { }
    }

    /// <summary>
    /// Gets whether this element is a void element (one that must not have a closing tag),
    /// such as <c>&lt;br&gt;</c>, <c>&lt;img&gt;</c>, or <c>&lt;input&gt;</c>.
    /// </summary>
    public bool IsVoidElement => HtmlConstants.VoidElements.Contains(LocalName);

    // -------------------------------------------------------------------------
    // Attributes
    // -------------------------------------------------------------------------

    /// <summary>
    /// Gets a live, ordered enumeration of all attributes on this element.
    /// </summary>
    public IEnumerable<HtmlAttribute> Attributes => _attributes.Values;

    /// <summary>Gets the number of attributes on this element.</summary>
    public int AttributeCount => _attributes.Count;

    /// <summary>
    /// Gets or sets the <c>id</c> attribute value, or an empty string when no <c>id</c> is present.
    /// </summary>
    public string Id
    {
        get => GetAttribute("id");
        set => SetAttribute("id", value);
    }

    /// <summary>
    /// Gets or sets the <c>class</c> attribute value as a single string.
    /// </summary>
    public string ClassName
    {
        get => GetAttribute("class");
        set => SetAttribute("class", value);
    }

    /// <summary>
    /// Gets the individual CSS class names from the <c>class</c> attribute.
    /// Returns an empty array when no class attribute is present.
    /// </summary>
    public string[] ClassList =>
        string.IsNullOrWhiteSpace(ClassName) ? [] : ClassName.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    // -------------------------------------------------------------------------
    // Attribute accessors
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns the value of the named attribute, or an empty string if the attribute is not present.
    /// Attribute lookup is case-insensitive.
    /// </summary>
    /// <param name="name">The attribute name.</param>
    public string GetAttribute(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return string.Empty;
        }

        return _attributes.TryGetValue(name, out var attr) ? attr.Value : string.Empty;
    }

    /// <summary>
    /// Sets or adds an attribute with the given name and value.
    /// </summary>
    /// <param name="name">The attribute name.</param>
    /// <param name="value">The attribute value.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="name"/> is null or empty.</exception>
    public void SetAttribute(string name, string value)
    {
        if (string.IsNullOrEmpty(name))
        {
            throw new ArgumentException("Attribute name must not be null or empty.", nameof(name));
        }

        if (_attributes.TryGetValue(name, out var existing))
        {
            existing.Value = value;
        }
        else
        {
            var attr = new HtmlAttribute(name, value) { OwnerElement = this };
            _attributes[name] = attr;
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> if the named attribute exists on this element.
    /// Lookup is case-insensitive.
    /// </summary>
    /// <param name="name">The attribute name.</param>
    public bool HasAttribute(string name) => !string.IsNullOrEmpty(name) && _attributes.ContainsKey(name);

    /// <summary>
    /// Removes the named attribute from this element.
    /// If the attribute does not exist, this call has no effect.
    /// </summary>
    /// <param name="name">The attribute name to remove.</param>
    public void RemoveAttribute(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return;
        }

        if (_attributes.TryGetValue(name, out var attr))
        {
            attr.OwnerElement = null;
            _attributes.Remove(name);
        }
    }

    /// <summary>
    /// Returns the value of the named attribute, or <see langword="null"/> if the attribute is not present.
    /// This overload returns <see langword="null"/> (rather than <see cref="string.Empty"/>) to distinguish
    /// between a missing attribute and an attribute with an empty value.
    /// Attribute lookup is case-insensitive.
    /// </summary>
    /// <param name="name">The attribute name.</param>
    public string? GetAttributeValue(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        return _attributes.TryGetValue(name, out var attr) ? attr.Value : null;
    }

    /// <summary>
    /// Returns the <see cref="HtmlAttribute"/> object for the named attribute,
    /// or <see langword="null"/> if it does not exist.
    /// </summary>
    /// <param name="name">The attribute name.</param>
    public HtmlAttribute? GetAttributeNode(string name) =>
        string.IsNullOrEmpty(name) ? null : _attributes.GetValueOrDefault(name);

    // -------------------------------------------------------------------------
    // Element-specific tree relationships
    // -------------------------------------------------------------------------

    /// <summary>
    /// Gets the nearest ancestor that is an <see cref="HtmlElement"/>,
    /// or <see langword="null"/> if no such ancestor exists.
    /// </summary>
    public HtmlElement? ParentElement => _parentNode as HtmlElement;

    /// <summary>
    /// Gets the first direct child that is an <see cref="HtmlElement"/>,
    /// or <see langword="null"/> if there are no element children.
    /// </summary>
    public HtmlElement? FirstElementChild
    {
        get
        {
            var node = _firstChild;
            while (node is not null)
            {
                if (node is HtmlElement element)
                {
                    return element;
                }

                node = node._nextSibling;
            }

            return null;
        }
    }

    /// <summary>
    /// Gets the last direct child that is an <see cref="HtmlElement"/>,
    /// or <see langword="null"/> if there are no element children.
    /// </summary>
    public HtmlElement? LastElementChild
    {
        get
        {
            var node = _lastChild;
            while (node is not null)
            {
                if (node is HtmlElement element)
                {
                    return element;
                }

                node = node._previousSibling;
            }

            return null;
        }
    }

    /// <summary>
    /// Gets the immediately following sibling that is an <see cref="HtmlElement"/>,
    /// or <see langword="null"/>.
    /// </summary>
    public HtmlElement? NextElementSibling
    {
        get
        {
            var node = _nextSibling;
            while (node is not null)
            {
                if (node is HtmlElement element)
                {
                    return element;
                }

                node = node._nextSibling;
            }

            return null;
        }
    }

    /// <summary>
    /// Gets the immediately preceding sibling that is an <see cref="HtmlElement"/>,
    /// or <see langword="null"/>.
    /// </summary>
    public HtmlElement? PreviousElementSibling
    {
        get
        {
            var node = _previousSibling;
            while (node is not null)
            {
                if (node is HtmlElement element)
                {
                    return element;
                }

                node = node._previousSibling;
            }

            return null;
        }
    }

    /// <summary>
    /// Gets a live, ordered enumeration of all direct child <see cref="HtmlElement"/> nodes.
    /// </summary>
    public IEnumerable<HtmlElement> Children
    {
        get
        {
            var node = _firstChild;
            while (node is not null)
            {
                if (node is HtmlElement element)
                {
                    yield return element;
                }

                node = node._nextSibling;
            }
        }
    }

    /// <summary>Gets the number of direct child elements.</summary>
    public int ChildElementCount
    {
        get
        {
            var count = 0;
            var node = _firstChild;
            while (node is not null)
            {
                if (node is HtmlElement)
                {
                    count++;
                }

                node = node._nextSibling;
            }

            return count;
        }
    }

    // -------------------------------------------------------------------------
    // Content
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    public override string InnerText
    {
        get
        {
            var sb = new StringBuilder();
            foreach (var descendant in Descendants())
            {
                if (descendant is HtmlTextNode text)
                {
                    sb.Append(text.InnerText);
                }
            }

            return sb.ToString();
        }
    }

    /// <inheritdoc/>
    public override string InnerHtml
    {
        get
        {
            var sb = new StringBuilder();
            var node = _firstChild;
            while (node is not null)
            {
                sb.Append(node.OuterHtml);
                node = node._nextSibling;
            }

            return sb.ToString();
        }
    }

    /// <inheritdoc/>
    public override string OuterHtml
    {
        get
        {
            var sb = new StringBuilder();
            sb.Append('<');
            sb.Append(LocalName);

            foreach (var attr in _attributes.Values)
            {
                sb.Append(' ');
                sb.Append(attr.Name);
                if (attr.Value.Length > 0)
                {
                    sb.Append("=\"");
                    sb.Append(EncodeAttributeValue(attr.Value));
                    sb.Append('"');
                }
            }

            if (IsVoidElement)
            {
                sb.Append('>');
                return sb.ToString();
            }

            sb.Append('>');
            sb.Append(InnerHtml);
            sb.Append("</");
            sb.Append(LocalName);
            sb.Append('>');
            return sb.ToString();
        }
    }

    // -------------------------------------------------------------------------
    // Construction
    // -------------------------------------------------------------------------

    /// <summary>
    /// Initializes a new <see cref="HtmlElement"/> with the given tag name.
    /// </summary>
    /// <param name="tagName">
    /// The element tag name.  May be upper-case or lower-case; internally it is normalised to
    /// lower-case for <see cref="LocalName"/> and upper-case for <see cref="TagName"/>.
    /// </param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="tagName"/> is null or empty.</exception>
    public HtmlElement(string tagName)
    {
        if (string.IsNullOrEmpty(tagName))
        {
            throw new ArgumentException("Tag name must not be null or empty.", nameof(tagName));
        }

        LocalName = tagName.ToLowerInvariant();
        TagName = tagName.ToUpperInvariant();
    }

    // -------------------------------------------------------------------------
    // Cloning
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    public override HtmlNode Clone(bool deep = true)
    {
        var clone = CloneShallow();

        if (deep)
        {
            // Iterative deep clone to avoid stack overflow on deeply nested trees.
            // Each stack frame tracks: (sourceParent, cloneParent, nextSourceChild).
            var stack = new Stack<(HtmlNode source, HtmlNode cloneParent, HtmlNode? nextChild)>();
            stack.Push((this, clone, _firstChild));

            while (stack.Count > 0)
            {
                var (source, cloneParent, nextChild) = stack.Pop();

                if (nextChild is null)
                    continue;

                // Clone the current child (shallow)
                HtmlNode childClone = nextChild switch
                {
                    HtmlElement el => el.CloneShallow(),
                    _ => nextChild.Clone(deep: false),
                };

                cloneParent.AppendChild(childClone);

                // Push sibling continuation first (processed after subtree)
                if (nextChild._nextSibling is not null)
                    stack.Push((source, cloneParent, nextChild._nextSibling));

                // Push children of this node (processed next)
                if (nextChild._firstChild is not null)
                    stack.Push((nextChild, childClone, nextChild._firstChild));
            }
        }

        return clone;
    }

    private HtmlElement CloneShallow()
    {
        var clone = new HtmlElement(LocalName);
        foreach (var attr in _attributes.Values)
        {
            clone.SetAttribute(attr.Name, attr.Value);
        }
        return clone;
    }

    // -------------------------------------------------------------------------
    // Convenience
    // -------------------------------------------------------------------------

    /// <summary>Returns the outer HTML markup of this element.</summary>
    public override string ToString() => OuterHtml;

    // -------------------------------------------------------------------------
    // Encoding helpers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Encodes characters that are special inside a double-quoted attribute value:
    /// <c>&amp;</c>, <c>&quot;</c>, <c>&lt;</c>, and <c>&gt;</c>.
    /// This mirrors the logic in <c>HtmlWriter.WriteEncodedAttributeValue</c> and
    /// avoids any dependency on <c>System.Web.HttpUtility</c>.
    /// </summary>
    private static string EncodeAttributeValue(string value)
    {
        // Fast path: nothing to encode.
        var needsEncoding = false;
        foreach (var ch in value)
        {
            if (ch is '&' or '"' or '<' or '>')
            {
                needsEncoding = true;
                break;
            }
        }

        if (!needsEncoding)
        {
            return value;
        }

        var sb = new StringBuilder(value.Length + 8);
        foreach (var ch in value)
        {
            sb.Append(
                ch switch
                {
                    '&' => "&amp;",
                    '"' => "&quot;",
                    '<' => "&lt;",
                    '>' => "&gt;",
                    _ => null,
                } ?? ch.ToString()
            );
        }

        return sb.ToString();
    }
}

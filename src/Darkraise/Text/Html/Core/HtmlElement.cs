using System.Text;
using Darkraise.Text.Html.Serialization;

namespace Darkraise.Text.Html.Core;

/// <summary>
/// Represents an HTML element node — a tag such as <c>&lt;div&gt;</c>, <c>&lt;p&gt;</c>, or <c>&lt;img&gt;</c>.
/// </summary>
public class HtmlElement : HtmlNode
{
    // In the order they were added, whichever were removed since.
    private readonly OrderedDictionary<string, HtmlAttribute> _attributes = new(StringComparer.OrdinalIgnoreCase);

    // The two attributes that selectors ask every element for.
    private HtmlAttribute? _id;
    private HtmlAttribute? _class;

    private HtmlDocumentFragment? _templateContent;

    /// <summary>
    /// The content of a <c>template</c> element, where the parser puts what the markup holds inside it; null for any
    /// other element. It is not among the element's children.
    /// </summary>
    internal HtmlDocumentFragment? CreatedTemplateContent => _templateContent;

    internal HtmlDocumentFragment? TemplateContent =>
        _templateContent ??=
            LocalName == "template" && !IsSvg && !IsMathMl
                ? new HtmlDocumentFragment(_ownerDocument?.ContentsDocument ?? _ownerDocument) { IsTemplateContent = true }
                : null;

    /// <summary>For a <c>template</c> whose markup fills the shadow tree of the element it is in.</summary>
    internal void FillShadowTree(HtmlShadowRoot root) => _templateContent = root;

    /// <summary>The root of the shadow tree the element is the host of. It is not among the element's children either.</summary>
    internal HtmlShadowRoot? ShadowRoot { get; private set; }

    internal void AttachShadow(HtmlShadowRoot root)
    {
        ShadowRoot = root;
        if (OwnerDocument is { } document)
            document.HasShadowTrees = true;
        Observer?.ShadowAttached(this);
    }

    // A slot asks for its nodes by a name, and a child of a host for its slot.
    internal void NameChanging(string name)
    {
        if (OwnerDocument is not { HasShadowTrees: true })
            return;
        if (name.Equals("slot", StringComparison.OrdinalIgnoreCase))
            ParentElement?.ShadowRoot?.ForgetAssigned();
        else if (HtmlShadowRoot.IsSlot(this) && name.Equals("name", StringComparison.OrdinalIgnoreCase))
            ForgetSlotsOfTree();
    }

    /// <summary>Whether the parser made it in an <c>svg</c> element's content (or for one), not as an HTML element.</summary>
    internal bool IsSvg { get; set; }

    /// <summary>Whether the parser made it in a <c>math</c> element's content (or for one), not as an HTML element.</summary>
    internal bool IsMathMl { get; set; }

    /// <summary>
    /// The namespace of the language the element is of: HTML's, or that of SVG or MathML for what the parser found in an
    /// <c>svg</c> or a <c>math</c> element. The names in all of them are given in lower case.
    /// </summary>
    public string NamespaceUri =>
        Foreign is not null ? Foreign.Namespace ?? ""
        : IsSvg ? "http://www.w3.org/2000/svg"
        : IsMathMl ? "http://www.w3.org/1998/Math/MathML"
        : "http://www.w3.org/1999/xhtml";

    /// <summary>The namespace and name of an element that is neither HTML's nor SVG's, or null.</summary>
    internal ForeignName? Foreign { get; private init; }

    /// <summary>
    /// Whether it is a <c>noscript</c> that was read or made where no scripts run, so that its content is markup like any other's. A
    /// clone is one too.
    /// </summary>
    internal bool IsReadWithoutScripts { get; set; }

    /// <summary>
    /// Whether its tag gave an attribute more than once, or more of them than are read: markup that was left open before it may have put its own there (Content
    /// Security Policy 3 §6.7.3.1). A clone has no tag.
    /// </summary>
    internal bool HasDuplicateAttribute { get; set; }

    /// <summary>How far a custom element is: whether a script's class made or took it over.</summary>
    internal CustomElementState CustomState { get; set; }

    /// <summary>The states its class says a custom element is in (the <c>:state()</c> of selectors); null for one that never had any.</summary>
    internal HashSet<string>? CustomStates { get; set; }

    /// <summary>Whether it is a custom element that takes part in forms as their own controls do.</summary>
    internal bool IsFormAssociated { get; set; }

    /// <summary>Whether the element is one of its language's own or a script defined it (the <c>:defined</c> of selectors).</summary>
    internal bool IsDefined => CustomState == CustomElementState.Custom || !MayBeCustom;

    /// <summary>Whether a script may define it: its name says so, or its <c>is</c> attribute.</summary>
    internal bool MayBeCustom =>
        !IsSvg && !IsMathMl && Foreign is null && (LocalName.Contains('-') || AttributeCount > 0 && HasAttribute("is"));

    /// <summary>The web runtime's own marks on this element; the DOM never reads them and a clone has none.</summary>
    internal byte RuntimeFlags;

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

    internal HtmlAttribute AttributeAt(int index) => _attributes.GetAt(index).Value;

    // The names and values, in any order. The parser asks this of up to MaxDepth elements for one tag: no allocation.
    internal bool HasSameAttributes(HtmlElement other)
    {
        if (_attributes.Count != other._attributes.Count)
        {
            return false;
        }

        for (var i = 0; i < _attributes.Count; i++)
        {
            var (name, attribute) = _attributes.GetAt(i);
            if (!other._attributes.TryGetValue(name, out var match) || match.Value != attribute.Value)
            {
                return false;
            }
        }

        return true;
    }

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
            Observer?.Changing(this);
            var attr = new HtmlAttribute(name, value) { OwnerElement = this };
            _attributes[name] = attr;
            Keep(name, attr);
            NameChanging(name);
            Observer?.AttributeChanged(this, attr.Name, null);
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
            Observer?.Changing(this);
            attr.OwnerElement = null;
            _attributes.Remove(name);
            Keep(name, null);
            NameChanging(name);
            Observer?.AttributeChanged(this, attr.Name, attr.Value);
        }
    }

    /// <summary>The value of the <c>id</c> attribute, or null without one.</summary>
    internal string? IdText => _id?.Value;

    /// <summary>The value of the <c>class</c> attribute, or null without one.</summary>
    internal string? ClassText => _class?.Value;

    private void Keep(string name, HtmlAttribute? attribute)
    {
        if (name.Equals("id", StringComparison.OrdinalIgnoreCase))
        {
            _id = attribute;
        }
        else if (name.Equals("class", StringComparison.OrdinalIgnoreCase))
        {
            _class = attribute;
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
    public override string InnerHtml => HtmlWriter.InnerMarkup(this);

    /// <inheritdoc/>
    public override string OuterHtml => HtmlWriter.OuterMarkup(this);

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

    /// <summary>
    /// An element of another namespace than HTML's and SVG's. Its <see cref="LocalName"/> is no name an HTML element can
    /// have, so that nothing takes it for one.
    /// </summary>
    internal static HtmlElement InNamespace(ForeignName name) => new("|" + name.QualifiedName) { Foreign = name };

    // -------------------------------------------------------------------------
    // Cloning
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    public override HtmlNode Clone(bool deep = true)
    {
        var clone = CloneShallow();

        if (deep || ShadowRoot is { IsClonable: true })
        {
            // Iterative deep clone to avoid stack overflow on deeply nested trees, template contents and shadow trees included.
            // Each stack frame tracks: (sourceParent, cloneParent, nextSourceChild).
            var stack = new Stack<(HtmlNode source, HtmlNode cloneParent, HtmlNode? nextChild)>();
            if (deep)
            {
                stack.Push((this, clone, _firstChild));
                PushTemplateContent(this, clone);
            }
            PushShadowTree(this, clone);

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
                if (nextChild is HtmlElement sourceElement)
                {
                    PushTemplateContent(sourceElement, (HtmlElement)childClone);
                    PushShadowTree(sourceElement, (HtmlElement)childClone);
                }

                cloneParent.AppendChild(childClone);

                // Push sibling continuation first (processed after subtree)
                if (nextChild._nextSibling is not null)
                    stack.Push((source, cloneParent, nextChild._nextSibling));

                // Push children of this node (processed next)
                if (nextChild._firstChild is not null)
                    stack.Push((nextChild, childClone, nextChild._firstChild));
            }

            void PushTemplateContent(HtmlElement source, HtmlElement copy)
            {
                if (source._templateContent?.FirstChild is { } first)
                    stack.Push((source._templateContent, copy.TemplateContent!, first));
            }

            void PushShadowTree(HtmlElement source, HtmlElement copy)
            {
                if (source.ShadowRoot is not { IsClonable: true } root)
                    return;
                HtmlShadowRoot made = root.EmptyCopyFor(copy);
                copy.AttachShadow(made);
                stack.Push((root, made, root.FirstChild));
            }
        }

        return clone;
    }

    private HtmlElement CloneShallow()
    {
        var clone = Foreign is null ? new HtmlElement(LocalName) { IsSvg = IsSvg, IsMathMl = IsMathMl } : InNamespace(Foreign);
        clone.IsReadWithoutScripts = IsReadWithoutScripts;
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
    /// <remarks>
    /// Never throws for raw text: where <see cref="OuterHtml"/> would throw <see cref="HtmlDomException"/> because the
    /// content of a raw-text element (<c>script</c>, <c>iframe</c>) holds its own end tag, that content is written with
    /// <c>&amp;</c>, <c>&lt;</c> and <c>&gt;</c> escaped.
    /// </remarks>
    public override string ToString() => HtmlWriter.OuterMarkup(this, escapeRefusedRawText: true);
}

/// <summary>The name of an element outside HTML and SVG: its namespace, null for none, and its name with its prefix.</summary>
internal sealed record ForeignName(string? Namespace, string QualifiedName)
{
    /// <summary>Whether a colon in the name is a letter like any other, as <c>createElement</c> has it.</summary>
    public bool HasNoPrefix { get; init; }

    public string? Prefix => HasNoPrefix || QualifiedName.IndexOf(':') is not (> 0 and var colon) ? null : QualifiedName[..colon];

    public string LocalName => HasNoPrefix ? QualifiedName : QualifiedName[(QualifiedName.IndexOf(':') + 1)..];
}

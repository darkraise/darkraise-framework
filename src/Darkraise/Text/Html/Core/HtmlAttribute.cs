using Darkraise.Text.Html.Serialization;

namespace Darkraise.Text.Html.Core;

/// <summary>
/// Represents a single attribute on an <see cref="HtmlElement"/> as a node of type
/// <see cref="HtmlNodeType.Attribute"/>. An attribute is never a child of any node: it has no parent, siblings or
/// children, and inserting it into a node, or a node into it, throws <see cref="HtmlDomException"/>. It belongs to
/// the document of its <see cref="OwnerElement"/>.
/// </summary>
public sealed class HtmlAttribute : HtmlNode
{
    /// <summary>Gets the local, case-preserved name of the attribute.</summary>
    public string Name { get; }

    /// <summary>Gets or sets the attribute value.  An empty string represents a valueless attribute.</summary>
    public string Value
    {
        get => _value;
        set
        {
            OwnerElement?.Observer?.Changing(OwnerElement);
            var old = _value;
            _value = value;
            OwnerElement?.NameChanging(Name);
            if (OwnerElement is { } element)
            {
                element.Observer?.AttributeChanged(element, Name, old);
            }
        }
    }

    private string _value = string.Empty;

    /// <summary>
    /// Gets the <see cref="HtmlElement"/> that owns this attribute, or <see langword="null"/> if the
    /// attribute has been detached.
    /// </summary>
    public HtmlElement? OwnerElement { get; internal set; }

    /// <summary>
    /// Initializes a new <see cref="HtmlAttribute"/> with the given name and value.
    /// </summary>
    /// <param name="name">The attribute name (must not be <see langword="null"/> or empty).</param>
    /// <param name="value">The attribute value; pass an empty string for valueless attributes.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="name"/> is null or empty.</exception>
    public HtmlAttribute(string name, string value = "")
    {
        if (string.IsNullOrEmpty(name))
        {
            throw new ArgumentException("Attribute name must not be null or empty.", nameof(name));
        }

        Name = name;
        Value = value;
    }

    /// <inheritdoc/>
    public override HtmlNodeType NodeType => HtmlNodeType.Attribute;

    /// <summary>Gets the attribute's <see cref="Name"/>.</summary>
    public override string NodeName => Name;

    /// <summary>Gets or sets the attribute's <see cref="Value"/>; setting <see langword="null"/> sets the empty string.</summary>
    public override string? NodeValue
    {
        get => Value;
        set => Value = value ?? string.Empty;
    }

    /// <summary>Gets the document of the <see cref="OwnerElement"/>, or <see langword="null"/> for a detached attribute.</summary>
    public override HtmlDocument? OwnerDocument => OwnerElement?.OwnerDocument;

    /// <summary>Gets the attribute's <see cref="Value"/>.</summary>
    public override string InnerText => Value;

    /// <summary>Gets the attribute's <see cref="Value"/> escaped for an attribute value quoted with <c>"</c>.</summary>
    public override string InnerHtml => HtmlWriter.EscapeAttributeValue(Value);

    /// <summary>
    /// Gets the attribute as markup, <c>name="value"</c>, with the value escaped and quoted with <c>"</c> even when
    /// it is empty.
    /// </summary>
    public override string OuterHtml => $"{Name}=\"{HtmlWriter.EscapeAttributeValue(Value)}\"";

    /// <summary>Returns a detached attribute with the same <see cref="Name"/> and <see cref="Value"/>.</summary>
    /// <param name="deep">Ignored: an attribute has no children.</param>
    public override HtmlNode Clone(bool deep = true) => new HtmlAttribute(Name, Value);

    /// <summary>Returns <see cref="OuterHtml"/>.</summary>
    public override string ToString() => OuterHtml;
}

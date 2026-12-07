using Darkraise.Text.Html.Serialization;

namespace Darkraise.Text.Html.Core;

/// <summary>
/// Represents a single attribute on an <see cref="HtmlElement"/>.
/// </summary>
public sealed class HtmlAttribute
{
    /// <summary>Gets the local, case-preserved name of the attribute.</summary>
    public string Name { get; }

    /// <summary>Gets or sets the attribute value.  An empty string represents a valueless attribute.</summary>
    public string Value { get; set; }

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

    /// <summary>
    /// Returns the attribute as markup, <c>name="value"</c>, with the value escaped and quoted with <c>"</c> even
    /// when it is empty.
    /// </summary>
    public override string ToString() => $"{Name}=\"{HtmlWriter.EscapeAttributeValue(Value)}\"";
}

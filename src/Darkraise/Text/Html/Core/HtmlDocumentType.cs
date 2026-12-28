namespace Darkraise.Text.Html.Core;

/// <summary>
/// Represents a DOCTYPE declaration node — for example <c>&lt;!DOCTYPE html&gt;</c>.
/// </summary>
public sealed class HtmlDocumentType : HtmlNode
{
    /// <inheritdoc/>
    public override HtmlNodeType NodeType => HtmlNodeType.DocumentType;

    /// <inheritdoc/>
    /// <remarks>Returns the doctype name (e.g. <c>html</c>).</remarks>
    public override string NodeName => Name;

    /// <inheritdoc/>
    /// <remarks>Always returns <see langword="null"/>; DOCTYPE nodes carry no node value.</remarks>
    public override string? NodeValue
    {
        get => null;
        set { }
    }

    /// <summary>Gets or sets the document type name (e.g. <c>html</c>).</summary>
    public string Name
    {
        get => _name;
        set
        {
            var old = _name;
            _name = value;
            Observer?.CharacterDataChanged(this, old);
        }
    }

    private string _name = string.Empty;

    /// <summary>
    /// Gets or sets the public identifier of the DOCTYPE, or an empty string if none was specified.
    /// For example: <c>-//W3C//DTD HTML 4.01//EN</c>.
    /// </summary>
    public string PublicId
    {
        get => _publicId;
        set
        {
            var old = _publicId;
            _publicId = value;
            Observer?.CharacterDataChanged(this, old);
        }
    }

    private string _publicId = string.Empty;

    /// <summary>
    /// Gets or sets the system identifier of the DOCTYPE, or an empty string if none was specified.
    /// For example: <c>http://www.w3.org/TR/html4/strict.dtd</c>.
    /// </summary>
    public string SystemId
    {
        get => _systemId;
        set
        {
            var old = _systemId;
            _systemId = value;
            Observer?.CharacterDataChanged(this, old);
        }
    }

    private string _systemId = string.Empty;

    /// <summary>DOCTYPE nodes contain no text content.</summary>
    public override string InnerText => string.Empty;

    /// <inheritdoc/>
    public override string InnerHtml => string.Empty;

    /// <summary>
    /// Gets the full DOCTYPE markup string.
    /// </summary>
    public override string OuterHtml
    {
        get
        {
            if (!string.IsNullOrEmpty(PublicId) && !string.IsNullOrEmpty(SystemId))
            {
                return $"<!DOCTYPE {Name} PUBLIC \"{PublicId}\" \"{SystemId}\">";
            }

            if (!string.IsNullOrEmpty(PublicId))
            {
                return $"<!DOCTYPE {Name} PUBLIC \"{PublicId}\">";
            }

            if (!string.IsNullOrEmpty(SystemId))
            {
                return $"<!DOCTYPE {Name} SYSTEM \"{SystemId}\">";
            }

            return $"<!DOCTYPE {Name}>";
        }
    }

    /// <summary>
    /// Initializes a new <see cref="HtmlDocumentType"/>.
    /// </summary>
    /// <param name="name">The document type name (e.g. <c>html</c>).</param>
    /// <param name="publicId">The public identifier, or an empty string.</param>
    /// <param name="systemId">The system identifier, or an empty string.</param>
    public HtmlDocumentType(string name = "html", string publicId = "", string systemId = "")
    {
        Name = name;
        PublicId = publicId;
        SystemId = systemId;
    }

    /// <inheritdoc/>
    public override HtmlNode Clone(bool deep = true) => new HtmlDocumentType(Name, PublicId, SystemId);

    /// <summary>Returns the DOCTYPE markup.</summary>
    public override string ToString() => OuterHtml;
}

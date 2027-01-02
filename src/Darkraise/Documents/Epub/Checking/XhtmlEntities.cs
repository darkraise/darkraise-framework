using System.Xml;

namespace Darkraise.Documents.Epub.Checking;

/// <summary>
/// Parses XHTML content documents offline: the XHTML 1.0 and 1.1 doctypes resolve to embedded copies of the W3C
/// character entity sets, so <c>&amp;nbsp;</c> and its kin parse, and every other external reference is refused.
/// </summary>
internal static class XhtmlEntities
{
    private const string EntitiesDtd = "xhtml-entities.dtd";
    private const string Xhtml1Dtd = "http://www.w3.org/TR/xhtml1/DTD/";

    /// <summary>Public identifiers, mapped to the system identifier the resolver serves for them.</summary>
    private static readonly Dictionary<string, string> PublicIds = new(StringComparer.Ordinal)
    {
        ["-//W3C//DTD XHTML 1.0 Strict//EN"] = Xhtml1Dtd + "xhtml1-strict.dtd",
        ["-//W3C//DTD XHTML 1.0 Transitional//EN"] = Xhtml1Dtd + "xhtml1-transitional.dtd",
        ["-//W3C//DTD XHTML 1.0 Frameset//EN"] = Xhtml1Dtd + "xhtml1-frameset.dtd",
        ["-//W3C//DTD XHTML 1.1//EN"] = "http://www.w3.org/TR/xhtml11/DTD/xhtml11.dtd",
        ["-//W3C//ENTITIES Latin 1 for XHTML//EN"] = Xhtml1Dtd + "xhtml-lat1.ent",
        ["-//W3C//ENTITIES Symbols for XHTML//EN"] = Xhtml1Dtd + "xhtml-symbol.ent",
        ["-//W3C//ENTITIES Special for XHTML//EN"] = Xhtml1Dtd + "xhtml-special.ent",
    };

    /// <summary>System identifiers, mapped to the embedded resource served for them.</summary>
    private static readonly Dictionary<string, string> SystemIds = new(StringComparer.Ordinal)
    {
        [Xhtml1Dtd + "xhtml1-strict.dtd"] = EntitiesDtd,
        [Xhtml1Dtd + "xhtml1-transitional.dtd"] = EntitiesDtd,
        [Xhtml1Dtd + "xhtml1-frameset.dtd"] = EntitiesDtd,
        ["http://www.w3.org/TR/xhtml11/DTD/xhtml11.dtd"] = EntitiesDtd,
        [Xhtml1Dtd + "xhtml-lat1.ent"] = "xhtml-lat1.ent",
        [Xhtml1Dtd + "xhtml-symbol.ent"] = "xhtml-symbol.ent",
        [Xhtml1Dtd + "xhtml-special.ent"] = "xhtml-special.ent",
    };

    /// <summary>
    /// A resolver that serves the XHTML doctypes and entity sets from embedded copies and throws
    /// <see cref="XmlException"/> for any other URI, so parsing never touches the network or the file system.
    /// </summary>
    public static XmlResolver CreateXmlResolver() => new EmbeddedXhtmlResolver();

    /// <summary>
    /// Reader settings that parse the doctype with <see cref="CreateXmlResolver"/> and cap entity expansion and
    /// document size at the check's bounds.
    /// </summary>
    public static XmlReaderSettings CreateReaderSettings(EpubCheckOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Parse,
            XmlResolver = CreateXmlResolver(),
            MaxCharactersFromEntities = options.MaxEntityExpansionChars,
            MaxCharactersInDocument = options.MaxEntryUncompressedBytes,
        };
    }

    private sealed class EmbeddedXhtmlResolver : XmlResolver
    {
        public override Uri ResolveUri(Uri? baseUri, string? relativeUri)
        {
            // The reader tries a doctype's public identifier before its system identifier.
            if (relativeUri is not null && PublicIds.TryGetValue(relativeUri, out var systemId))
            {
                return new Uri(systemId);
            }

            return base.ResolveUri(baseUri, relativeUri);
        }

        public override object GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
        {
            ArgumentNullException.ThrowIfNull(absoluteUri);
            if (
                (ofObjectToReturn is null || ofObjectToReturn == typeof(Stream) || ofObjectToReturn == typeof(object))
                && SystemIds.TryGetValue(absoluteUri.AbsoluteUri, out var resource)
            )
            {
                return typeof(XhtmlEntities).Assembly.GetManifestResourceStream(
                        "Darkraise.Documents.Epub.Checking.Entities." + resource
                    ) ?? throw new XmlException($"The embedded {resource} is missing.");
            }

            throw new XmlException($"External reference {absoluteUri} refused; only the XHTML entity sets resolve.");
        }

        public override bool SupportsType(Uri absoluteUri, Type? type) =>
            type is null || type == typeof(Stream) || type == typeof(object);
    }
}

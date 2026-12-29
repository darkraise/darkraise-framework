using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Checking.Rules;

/// <summary>The package document as the rules after <see cref="PackageRule"/> see it, parsed once.</summary>
internal sealed record EpubCheckPackage(
    string OpfPath,
    EpubPackageVersion Version,
    XDocument Document,
    IReadOnlyDictionary<string, XElement> Manifest,
    IReadOnlyList<string> Spine,
    string? UniqueIdentifier
);

internal static class PackageNames
{
    public const string ContainerPath = "META-INF/container.xml";
    public const string EncryptionPath = "META-INF/encryption.xml";

    public static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";
    public static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    public static readonly XNamespace Container = "urn:oasis:names:tc:opendocument:xmlns:container";
    public static readonly XNamespace XmlEnc = "http://www.w3.org/2001/04/xmlenc#";

    public static EpubCheckLocation At(string entryPath) => new(entryPath, null, null);

    public static EpubCheckLocation At(string entryPath, XObject node) =>
        node is IXmlLineInfo info && info.HasLineInfo() ? new(entryPath, info.LineNumber, info.LinePosition) : At(entryPath);

    public static EpubCheckLocation At(string entryPath, XmlException exception) =>
        new(
            entryPath,
            exception.LineNumber > 0 ? exception.LineNumber : null,
            exception.LinePosition > 0 ? exception.LinePosition : null
        );

    /// <summary>Parses an entry with the offline entity settings; null when it is absent or a bound rule flagged it.</summary>
    public static XDocument? Load(EpubCheckContext context, string entryPath)
    {
        using var stream = context.OpenEntry(entryPath);
        if (stream is null)
        {
            return null;
        }

        var settings = XhtmlEntities.CreateReaderSettings(context.Options);
        try
        {
            using var reader = new DepthLimitedXmlReader(XmlReader.Create(stream, settings));
            return XDocument.Load(reader, LoadOptions.SetLineInfo);
        }
        catch (XmlException)
        {
            // A doctype naming a DTD other than XHTML's is refused offline, which says nothing about the document.
            stream.Position = 0;
            settings.XmlResolver = null;
            using var reader = new DepthLimitedXmlReader(XmlReader.Create(stream, settings));
            return XDocument.Load(reader, LoadOptions.SetLineInfo);
        }
    }
}

/// <summary>
/// Reads <c>META-INF/encryption.xml</c>: IDPF and Adobe font obfuscation keeps the book readable, anything else is DRM.
/// Runs before the rules whose repairs obfuscation constrains.
/// </summary>
internal sealed class EncryptionRule : IEpubCheckRule
{
    private static readonly HashSet<string> ObfuscationAlgorithms = new(StringComparer.Ordinal)
    {
        "http://www.idpf.org/2008/embedding",
        "http://ns.adobe.com/pdf/enc#RC",
    };

    public string Name => "Encryption";

    public void Run(EpubCheckContext context, CancellationToken ct)
    {
        XDocument? document;
        try
        {
            document = PackageNames.Load(context, PackageNames.EncryptionPath);
        }
        catch (XmlException)
        {
            // An unreadable encryption.xml declares nothing a reader could honour either.
            return;
        }

        if (document is null)
        {
            return;
        }

        var obfuscated = new HashSet<string>(StringComparer.Ordinal);
        var encrypted = false;
        foreach (var data in document.Descendants(PackageNames.XmlEnc + "EncryptedData"))
        {
            var algorithm = (string?)data.Element(PackageNames.XmlEnc + "EncryptionMethod")?.Attribute("Algorithm");
            var uri = (string?)data.Descendants(PackageNames.XmlEnc + "CipherReference").FirstOrDefault()?.Attribute("URI");
            if (algorithm is not null && ObfuscationAlgorithms.Contains(algorithm))
            {
                if (!string.IsNullOrEmpty(uri))
                {
                    obfuscated.Add(Uri.UnescapeDataString(uri));
                }
            }
            else
            {
                encrypted = true;
            }
        }

        context.ObfuscatedEntries = obfuscated;
        if (encrypted)
        {
            context.IsEncrypted = true;
            context.Report(
                EpubCheckCodes.Encrypted,
                EpubCheckSeverity.Error,
                PackageNames.At(PackageNames.EncryptionPath),
                "The book is encrypted (DRM); only font obfuscation can be read without a key."
            );
        }
    }
}

/// <summary>The container and the package document it names: present, well-formed and of a known version.</summary>
internal sealed class PackageRule : IEpubCheckRule
{
    public string Name => "Package";

    public void Run(EpubCheckContext context, CancellationToken ct)
    {
        var container = PackageNames.ContainerPath;
        if (!context.Entries.Any(entry => entry.Name == container))
        {
            Report(context, EpubCheckCodes.ContainerMissing, "The container file META-INF/container.xml is missing.");
            return;
        }

        string? opfPath;
        try
        {
            var document = PackageNames.Load(context, container);
            if (document is null)
            {
                return;
            }

            opfPath = (string?)
                document
                    .Descendants(PackageNames.Container + "rootfile")
                    .FirstOrDefault(rootfile =>
                        (string?)rootfile.Attribute("media-type") is null or "application/oebps-package+xml"
                    )
                    ?.Attribute("full-path");
        }
        catch (XmlException)
        {
            opfPath = null;
        }

        if (string.IsNullOrWhiteSpace(opfPath) || !context.Entries.Any(entry => entry.Name == opfPath))
        {
            Report(
                context,
                EpubCheckCodes.RootfileMissing,
                string.IsNullOrWhiteSpace(opfPath)
                    ? "The container names no package document."
                    : $"The container names the package document {opfPath}, which is missing."
            );
            return;
        }

        XDocument? opf;
        try
        {
            opf = PackageNames.Load(context, opfPath);
        }
        catch (XmlException exception)
        {
            context.Report(
                EpubCheckCodes.PackageXmlUnreadable,
                EpubCheckSeverity.Error,
                PackageNames.At(opfPath, exception),
                $"The package document is not well-formed XML: {exception.Message}"
            );
            return;
        }

        if (opf?.Root is not { } root)
        {
            return;
        }

        var declared = (string?)root.Attribute("version");
        var version = declared switch
        {
            ['2', '.', ..] => EpubPackageVersion.Epub2,
            ['3', '.', ..] => EpubPackageVersion.Epub3,
            _ => EpubPackageVersion.Unknown,
        };
        if (version == EpubPackageVersion.Unknown)
        {
            context.Report(
                EpubCheckCodes.PackageVersionUnknown,
                EpubCheckSeverity.Error,
                PackageNames.At(opfPath),
                declared is null
                    ? "The package document declares no EPUB version."
                    : $"The package document declares EPUB version {declared}, which is neither 2.x nor 3.x."
            );
        }

        var manifest = new Dictionary<string, XElement>(StringComparer.Ordinal);
        foreach (var item in root.Elements(PackageNames.Opf + "manifest").Elements(PackageNames.Opf + "item"))
        {
            if ((string?)item.Attribute("id") is { } id)
            {
                manifest.TryAdd(id, item);
            }
        }

        var spine = root.Elements(PackageNames.Opf + "spine")
            .Elements(PackageNames.Opf + "itemref")
            .Select(itemref => (string?)itemref.Attribute("idref") ?? string.Empty)
            .ToList();
        context.Package = new EpubCheckPackage(
            opfPath,
            version,
            opf,
            manifest,
            spine,
            (string?)root.Attribute("unique-identifier")
        );
    }

    private static void Report(EpubCheckContext context, string code, string message) =>
        context.Report(
            code,
            EpubCheckSeverity.Error,
            PackageNames.At(PackageNames.ContainerPath),
            message,
            new Dictionary<string, string>
            {
                // Rebuilding the container is safe only when exactly one package document could be meant.
                ["opfCount"] = context
                    .Entries.Count(entry => entry.Name.EndsWith(".opf", StringComparison.OrdinalIgnoreCase))
                    .ToString(CultureInfo.InvariantCulture),
            }
        );
}

/// <summary>The package metadata a reader needs: identifier, title, language, modified date and refinements.</summary>
internal sealed class MetadataRule : IEpubCheckRule
{
    public string Name => "Metadata";

    public void Run(EpubCheckContext context, CancellationToken ct)
    {
        if (context.Package is not { } package || package.Document.Root is not { } root)
        {
            return;
        }

        var location = PackageNames.At(package.OpfPath);
        var metadata = root.Element(PackageNames.Opf + "metadata");
        var elements = metadata?.Descendants().ToList() ?? [];
        var uniqueIdentifier = package.UniqueIdentifier;
        if (
            string.IsNullOrEmpty(uniqueIdentifier)
            || !elements.Any(element =>
                element.Name == PackageNames.Dc + "identifier" && (string?)element.Attribute("id") == uniqueIdentifier
            )
        )
        {
            context.Report(
                EpubCheckCodes.UniqueIdentifierMissing,
                EpubCheckSeverity.Warning,
                location,
                "The package's unique-identifier names no dc:identifier.",
                new Dictionary<string, string>
                {
                    // The obfuscation key derives from the identifier, so a new one would scramble the fonts.
                    ["fontsObfuscated"] = context.ObfuscatedEntries.Count > 0 ? "true" : "false",
                }
            );
        }

        if (!elements.Any(element => element.Name == PackageNames.Dc + "title" && !string.IsNullOrWhiteSpace(element.Value)))
        {
            context.Report(EpubCheckCodes.TitleMissing, EpubCheckSeverity.Error, location, "The book has no title.");
        }

        if (!elements.Any(element => element.Name == PackageNames.Dc + "language" && !string.IsNullOrWhiteSpace(element.Value)))
        {
            context.Report(EpubCheckCodes.LanguageMissing, EpubCheckSeverity.Warning, location, "The book declares no language.");
        }

        if (
            package.Version == EpubPackageVersion.Epub3
            && !elements.Any(element =>
                element.Name == PackageNames.Opf + "meta"
                && (string?)element.Attribute("property") == "dcterms:modified"
                && !string.IsNullOrWhiteSpace(element.Value)
            )
        )
        {
            context.Report(
                EpubCheckCodes.ModifiedMissing,
                EpubCheckSeverity.Warning,
                location,
                "The EPUB 3 package has no dcterms:modified date."
            );
        }

        var ids = root.DescendantsAndSelf()
            .Select(element => (string?)element.Attribute("id"))
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        foreach (var element in elements)
        {
            if ((string?)element.Attribute("refines") is ['#', .. var id] && !ids.Contains(id))
            {
                context.Report(
                    EpubCheckCodes.DanglingRefines,
                    EpubCheckSeverity.Warning,
                    location,
                    $"A metadata refinement points at #{id}, which does not exist.",
                    new Dictionary<string, string> { ["id"] = id }
                );
            }
        }
    }
}

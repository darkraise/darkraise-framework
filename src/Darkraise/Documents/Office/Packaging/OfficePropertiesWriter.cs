using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Darkraise.Documents.Office.Packaging;

/// <summary>Writes what a file says about itself, for a new file or into one that is there.</summary>
internal static class OfficePropertiesWriter
{
    private const string CorePath = "docProps/core.xml";
    private const string ApplicationPath = "docProps/app.xml";
    private const string CustomPath = "docProps/custom.xml";
    private const string CoreType = "application/vnd.openxmlformats-package.core-properties+xml";
    private const string ApplicationType = "application/vnd.openxmlformats-officedocument.extended-properties+xml";
    private const string CustomType = "application/vnd.openxmlformats-officedocument.custom-properties+xml";
    private const string CoreRelation = OfficeNamespaces.PackageMetadata + "core-properties";
    private const string ApplicationRelation = OfficeNamespaces.Relations + "/extended-properties";
    private const string CustomRelation = OfficeNamespaces.Relations + "/custom-properties";

    private const string Strict = "http://purl.oclc.org/ooxml/officeDocument/";

    // The number that every custom property has.
    private const string FormatId = "{D5CDD505-2E9C-101B-9397-08002B2CF9AE}";

    private static readonly XNamespace s_core = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
    private static readonly XNamespace s_dublin = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace s_terms = "http://purl.org/dc/terms/";
    private static readonly XNamespace s_schema = "http://www.w3.org/2001/XMLSchema-instance";
    private static readonly XNamespace s_application =
        "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties";
    private static readonly XNamespace s_custom = "http://schemas.openxmlformats.org/officeDocument/2006/custom-properties";
    private static readonly XNamespace s_values = "http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes";
    private static readonly XNamespace s_types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace s_relations = OfficeNamespaces.PackageRelations;

    internal static void Write(PackageWriter package, OfficeProperties properties)
    {
        Add(CorePath, CoreType, CoreRelation, Core(null, properties));
        if ((properties.Application ?? properties.Company ?? properties.Manager) is not null)
            Add(ApplicationPath, ApplicationType, ApplicationRelation, Application(null, properties));
        if (properties.Custom.Count > 0)
            Add(CustomPath, CustomType, CustomRelation, Custom(null, properties));

        void Add(string path, string mediaType, string relation, XElement content)
        {
            package.Relate("", relation, path);
            using Stream stream = package.Open(path, mediaType);
            Save(content, stream);
        }
    }

    /// <summary>The parts of a file that change when it gets other properties, by their paths.</summary>
    internal static Dictionary<string, byte[]> Replace(OfficePackage package, OfficeProperties properties)
    {
        var changed = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        XElement relations = Load("_rels/.rels"),
            types = Load("[Content_Types].xml");
        // A file in the strict spelling has only strict names.
        bool isStrict = relations
            .Elements()
            .Any(one => ((string?)one.Attribute("Type"))?.StartsWith(Strict, StringComparison.Ordinal) ?? false);
        Put("core-properties", CorePath, CoreType, CoreRelation, old => Core(old, properties));
        Put(
            "extended-properties",
            ApplicationPath,
            ApplicationType,
            isStrict ? $"{OfficeNamespaces.StrictRelations}/extendedProperties" : ApplicationRelation,
            old =>
                Application(
                    old
                        ?? new XElement(
                            (isStrict ? XNamespace.Get(Strict + "extendedProperties") : s_application) + "Properties"
                        ),
                    properties
                )
        );
        if (properties.Custom.Count > 0 || PathOf("custom-properties", CustomPath) is not null)
            Put(
                "custom-properties",
                CustomPath,
                CustomType,
                isStrict ? $"{OfficeNamespaces.StrictRelations}/customProperties" : CustomRelation,
                old => Custom(old ?? NewCustom(isStrict), properties)
            );
        Keep("_rels/.rels", relations);
        Keep("[Content_Types].xml", types);
        return changed;

        string? PathOf(string type, string usual) => package.Relate("", type) ?? (package.Has(usual) ? usual : null);

        void Put(string type, string newPath, string mediaType, string relation, Func<XElement?, XElement> make)
        {
            string? path = PathOf(type, newPath);
            Keep(path ?? newPath, make(path is null ? null : Load(path)));
            if (package.Relate("", type) is not null)
                return;
            relations.Add(
                new XElement(
                    s_relations + "Relationship",
                    new XAttribute("Id", NewId(relations)),
                    new XAttribute("Type", relation),
                    new XAttribute("Target", newPath)
                )
            );
            types.Elements(s_types + "Override").Where(one => (string?)one.Attribute("PartName") == "/" + newPath).Remove();
            types.Add(
                new XElement(
                    s_types + "Override",
                    new XAttribute("PartName", "/" + newPath),
                    new XAttribute("ContentType", mediaType)
                )
            );
        }

        XElement Load(string path)
        {
            using var xml = XmlReader.Create(
                new MemoryStream(package.ReadBytes(path) ?? throw new Imaging.MalformedFileException($"The file has no {path}.")),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 64 << 20 }
            );
            return XElement.Load(xml);
        }

        void Keep(string path, XElement content)
        {
            using var stream = new MemoryStream();
            Save(content, stream);
            changed[path] = stream.ToArray();
        }
    }

    private static string NewId(XElement root)
    {
        HashSet<string?> used = [.. root.Elements().Select(one => (string?)one.Attribute("Id"))];
        int number = used.Count + 1;
        while (used.Contains($"rId{number}"))
            number++;
        return $"rId{number}";
    }

    private static void Save(XElement content, Stream stream)
    {
        using var xml = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new System.Text.UTF8Encoding(false) });
        content.Save(xml);
    }

    private static XElement Core(XElement? old, OfficeProperties properties)
    {
        XElement root =
            old
            ?? new XElement(
                s_core + "coreProperties",
                new XAttribute(XNamespace.Xmlns + "cp", s_core),
                new XAttribute(XNamespace.Xmlns + "dc", s_dublin),
                new XAttribute(XNamespace.Xmlns + "dcterms", s_terms),
                new XAttribute(XNamespace.Xmlns + "xsi", s_schema)
            );
        Set(s_dublin + "title", properties.Title);
        Set(s_dublin + "subject", properties.Subject);
        Set(s_dublin + "creator", properties.Creator);
        Set(s_core + "keywords", properties.Keywords);
        Set(s_dublin + "description", properties.Description);
        Set(s_core + "category", properties.Category);
        Set(s_core + "contentStatus", properties.Status);
        Set(s_dublin + "language", properties.Language);
        Set(s_core + "lastModifiedBy", properties.LastModifiedBy);
        Set(s_core + "revision", properties.Revision);
        Set(s_core + "version", properties.Version);
        SetTime(s_terms + "created", properties.Created, true);
        SetTime(s_terms + "modified", properties.Modified, true);
        SetTime(s_core + "lastPrinted", properties.LastPrinted, false);
        return root;

        void Set(XName name, string? value) => SetValue(root, name, value);

        void SetTime(XName name, DateTimeOffset? value, bool hasType)
        {
            SetValue(root, name, value is { } time ? Time(time) : null);
            if (hasType && root.Element(name) is { } element)
            {
                if (root.GetPrefixOfNamespace(s_terms) is null)
                    root.SetAttributeValue(XNamespace.Xmlns + "dcterms", s_terms.NamespaceName);
                element.SetAttributeValue(s_schema + "type", $"{root.GetPrefixOfNamespace(s_terms)}:W3CDTF");
            }
        }
    }

    private static XElement Application(XElement? old, OfficeProperties properties)
    {
        XElement root = old ?? new XElement(s_application + "Properties");
        SetValue(root, root.Name.Namespace + "Application", properties.Application);
        SetValue(root, root.Name.Namespace + "Manager", properties.Manager);
        SetValue(root, root.Name.Namespace + "Company", properties.Company);
        return root;
    }

    private static void SetValue(XElement root, XName name, string? value)
    {
        // Some writers use another vocabulary, which readers do not mind.
        root.Elements().Where(one => one.Name.LocalName == name.LocalName && (value is null || one.Name != name)).Remove();
        if (value is null)
            return;
        root.SetElementValue(name, PartWriter.Clean(value));
    }

    private static XElement NewCustom(bool isStrict)
    {
        XNamespace space = isStrict ? XNamespace.Get(Strict + "customProperties") : s_custom,
            values = isStrict ? XNamespace.Get(Strict + "docPropsVTypes") : s_values;
        return new XElement(space + "Properties", new XAttribute(XNamespace.Xmlns + "vt", values));
    }

    private static XElement Custom(XElement? old, OfficeProperties properties)
    {
        XElement root = old ?? NewCustom(false);
        // Those of kinds that are not read stay.
        root.Elements()
            .Where(one =>
                properties.Custom.ContainsKey((string?)one.Attribute("name") ?? "")
                || (one.Elements().FirstOrDefault() is { } value && OfficePropertiesReader.IsRead(value.Name.LocalName))
            )
            .Remove();
        XNamespace space = root.Name.Namespace;
        XNamespace values = root.GetNamespaceOfPrefix("vt") ?? s_values;
        // The numbers begin with 2.
        int number = root.Elements()
            .Select(one => PartReader.ParseNumber((string?)one.Attribute("pid")) is < int.MaxValue / 2 and var pid ? pid : 1)
            .DefaultIfEmpty(1)
            .Max();
        foreach ((string name, object value) in properties.Custom)
            root.Add(
                new XElement(
                    space + "property",
                    new XAttribute("fmtid", FormatId),
                    new XAttribute("pid", ++number),
                    new XAttribute("name", PartWriter.Clean(name)),
                    Value(name, value, values)
                )
            );
        return root;
    }

    private static XElement Value(string name, object value, XNamespace space) =>
        value switch
        {
            string text => new XElement(space + "lpwstr", PartWriter.Clean(text)),
            bool flag => new XElement(space + "bool", flag),
            int whole => new XElement(space + "i4", whole),
            long whole => new XElement(space + (whole is >= int.MinValue and <= int.MaxValue ? "i4" : "i8"), whole),
            double real => new XElement(space + "r8", real),
            DateTimeOffset time => new XElement(space + "filetime", Time(time)),
            _ => throw new ArgumentException(
                $"The property {name} is a {value.GetType().Name}: it must be a text, a whole number, a number, a truth value or a time."
            ),
        };

    private static string Time(DateTimeOffset time) =>
        time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}

using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Darkraise.Tests.Documents.Epub.Checking;

/// <summary>
/// Builds a small, valid EPUB in memory that a test then breaks in one place. Entries keep their insertion order, and
/// <c>mimetype</c> is stored first, as the OCF requires.
/// </summary>
internal sealed class EpubFixtureBuilder
{
    private const string OpfPath = "OEBPS/content.opf";

    private static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";

    private readonly List<(string Name, byte[] Content, bool Stored)> _entries = [];
    private XDocument _opf;

    private EpubFixtureBuilder(XDocument opf, params (string Name, string Content)[] content)
    {
        _opf = opf;
        _entries.Add(("mimetype", Encoding.ASCII.GetBytes("application/epub+zip"), true));
        _entries.Add(("META-INF/container.xml", Utf8(Container(OpfPath)), false));
        _entries.Add((OpfPath, [], false));
        foreach (var (name, text) in content)
        {
            _entries.Add((name, Utf8(text), false));
        }
    }

    public static EpubFixtureBuilder ValidEpub3() =>
        new(
            Package(
                "3.0",
                [new XElement(Opf + "meta", new XAttribute("property", "dcterms:modified"), "2026-01-01T00:00:00Z")],
                [Item("nav", "nav.xhtml", "application/xhtml+xml", "nav"), Item("ch1", "ch1.xhtml", "application/xhtml+xml")],
                toc: null
            ),
            ("OEBPS/nav.xhtml", Nav),
            ("OEBPS/ch1.xhtml", Chapter)
        );

    public static EpubFixtureBuilder ValidEpub2() =>
        new(
            Package(
                "2.0",
                [],
                [Item("ncx", "toc.ncx", "application/x-dtbncx+xml"), Item("ch1", "ch1.xhtml", "application/xhtml+xml")],
                toc: "ncx"
            ),
            ("OEBPS/toc.ncx", Ncx),
            ("OEBPS/ch1.xhtml", Chapter)
        );

    /// <summary>Adds an entry, or replaces an existing one in place.</summary>
    public EpubFixtureBuilder WithEntry(string name, byte[] content, bool stored = false)
    {
        var index = _entries.FindIndex(entry => entry.Name == name);
        if (index >= 0)
        {
            _entries[index] = (name, content, stored);
        }
        else
        {
            _entries.Add((name, content, stored));
        }

        return this;
    }

    public EpubFixtureBuilder WithoutEntry(string name)
    {
        _entries.RemoveAll(entry => entry.Name == name);
        return this;
    }

    /// <summary>Moves the named entries to the front, in the given order; the rest keep theirs.</summary>
    public EpubFixtureBuilder WithEntryOrder(params string[] names)
    {
        var front = names.Select(name => _entries.Single(entry => entry.Name == name)).ToList();
        _entries.RemoveAll(entry => names.Contains(entry.Name));
        _entries.InsertRange(0, front);
        return this;
    }

    public EpubFixtureBuilder WithOpf(Func<XDocument, XDocument> change)
    {
        _opf = change(new XDocument(_opf));
        return this;
    }

    public EpubFixtureBuilder WithContainer(string containerXml) => WithEntry("META-INF/container.xml", Utf8(containerXml));

    public MemoryStream Build()
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content, stored) in _entries)
            {
                // A test that writes the OPF entry itself supplies raw bytes, such as malformed XML.
                var bytes = name == OpfPath && content.Length == 0 ? Utf8(_opf.Declaration + "\n" + _opf.Root) : content;
                var level = stored ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
                using var entry = archive.CreateEntry(name, level).Open();
                entry.Write(bytes);
            }
        }

        stream.Position = 0;
        return stream;
    }

    private static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);

    private static string Container(string opfPath) =>
        $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
              <rootfiles>
                <rootfile full-path="{opfPath}" media-type="application/oebps-package+xml"/>
              </rootfiles>
            </container>
            """;

    private static XDocument Package(string version, XElement[] extraMetadata, XElement[] items, string? toc) =>
        new(
            new XDeclaration("1.0", "UTF-8", null),
            new XElement(
                Opf + "package",
                new XAttribute("version", version),
                new XAttribute("unique-identifier", "uid"),
                new XElement(
                    Opf + "metadata",
                    new XAttribute(XNamespace.Xmlns + "dc", Dc),
                    new XElement(Dc + "identifier", new XAttribute("id", "uid"), "urn:uuid:9f1d2c3a-0000-4000-8000-000000000031"),
                    new XElement(Dc + "title", "Fixture"),
                    new XElement(Dc + "language", "en"),
                    extraMetadata
                ),
                new XElement(Opf + "manifest", items),
                new XElement(
                    Opf + "spine",
                    toc is null ? null : new XAttribute("toc", toc),
                    new XElement(Opf + "itemref", new XAttribute("idref", "ch1"))
                )
            )
        );

    private static XElement Item(string id, string href, string mediaType, string? properties = null) =>
        new(
            Opf + "item",
            new XAttribute("id", id),
            new XAttribute("href", href),
            new XAttribute("media-type", mediaType),
            properties is null ? null : new XAttribute("properties", properties)
        );

    private const string Chapter = """
        <?xml version="1.0" encoding="UTF-8"?>
        <html xmlns="http://www.w3.org/1999/xhtml">
          <head><title>Chapter 1</title></head>
          <body><h1 id="c1">Chapter 1</h1><p id="p1">The first paragraph.</p></body>
        </html>
        """;

    private const string Nav = """
        <?xml version="1.0" encoding="UTF-8"?>
        <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops">
          <head><title>Contents</title></head>
          <body><nav epub:type="toc"><ol><li><a href="ch1.xhtml#c1">Chapter 1</a></li></ol></nav></body>
        </html>
        """;

    private const string Ncx = """
        <?xml version="1.0" encoding="UTF-8"?>
        <ncx xmlns="http://www.daisy.org/z3986/2005/ncx/" version="2005-1">
          <head><meta name="dtb:uid" content="urn:uuid:9f1d2c3a-0000-4000-8000-000000000031"/></head>
          <docTitle><text>Fixture</text></docTitle>
          <navMap>
            <navPoint id="np1" playOrder="1"><navLabel><text>Chapter 1</text></navLabel><content src="ch1.xhtml#c1"/></navPoint>
          </navMap>
        </ncx>
        """;
}

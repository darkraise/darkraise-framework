using System.Text;
using System.Xml.Linq;
using Darkraise.Documents.Epub.Checking;

namespace Darkraise.Tests.Documents.Epub.Checking;

public sealed class NavigationRulesTests
{
    private const string OpfPath = "OEBPS/content.opf";
    private const string NavPath = "OEBPS/nav.xhtml";
    private const string NcxPath = "OEBPS/toc.ncx";

    private static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";

    private static readonly HashSet<string> NavigationCodes =
    [
        EpubCheckCodes.NavMissing,
        EpubCheckCodes.NcxMissing,
        EpubCheckCodes.NavBrokenLink,
    ];

    public static TheoryData<string, string, string, string?> NavigationFaults =>
        new()
        {
            { "no nav", EpubCheckCodes.NavMissing, OpfPath, null },
            { "no NCX", EpubCheckCodes.NcxMissing, OpfPath, null },
            { "broken nav link", EpubCheckCodes.NavBrokenLink, NavPath, "ch9.xhtml" },
            { "broken NCX link", EpubCheckCodes.NavBrokenLink, NcxPath, "ch9.xhtml" },
        };

    [Theory]
    [MemberData(nameof(NavigationFaults))]
    public async Task EachNavigationFault_ProducesItsCode(string fault, string code, string location, string? href)
    {
        var builder = fault switch
        {
            "no nav" => EpubFixtureBuilder
                .ValidEpub3()
                .WithOpf(opf => Change(opf, root => Item(root, "nav").SetAttributeValue("properties", null))),
            "no NCX" => EpubFixtureBuilder
                .ValidEpub2()
                .WithoutEntry(NcxPath)
                .WithOpf(opf =>
                    Change(
                        opf,
                        root =>
                        {
                            Item(root, "ncx").Remove();
                            root.Element(Opf + "spine")!.SetAttributeValue("toc", null);
                        }
                    )
                ),
            "broken nav link" => EpubFixtureBuilder.ValidEpub3().WithEntry(NavPath, Nav("ch9.xhtml")),
            _ => EpubFixtureBuilder.ValidEpub2().WithEntry(NcxPath, Ncx("ch9.xhtml", doctype: false)),
        };

        var finding = Assert.Single(await Check(builder), finding => NavigationCodes.Contains(finding.Code));

        Assert.Equal(code, finding.Code);
        Assert.Equal(EpubCheckSeverity.Warning, finding.Severity);
        Assert.Equal(location, finding.Location.EntryPath);
        Assert.Equal(
            href is null ? [] : [KeyValuePair.Create("href", href)],
            finding.Data.OrderBy(pair => pair.Key, StringComparer.Ordinal)
        );
    }

    [Fact]
    public async Task FragmentOnlyMissing_NotBroken()
    {
        var builder = EpubFixtureBuilder.ValidEpub3().WithEntry(NavPath, Nav("ch1.xhtml#nope"));

        Assert.DoesNotContain(await Check(builder), finding => NavigationCodes.Contains(finding.Code));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ValidFixtures_HaveNoNavigationFindings(int version)
    {
        var builder = version == 2 ? EpubFixtureBuilder.ValidEpub2() : EpubFixtureBuilder.ValidEpub3();

        Assert.DoesNotContain(await Check(builder), finding => NavigationCodes.Contains(finding.Code));
    }

    [Fact]
    public async Task NcxWithItsDoctype_ParsedOffline()
    {
        // The NISO doctype names a DTD the offline resolver refuses; the NCX must still be read.
        var builder = EpubFixtureBuilder.ValidEpub2().WithEntry(NcxPath, Ncx("ch9.xhtml", doctype: true));

        var finding = Assert.Single(await Check(builder), finding => NavigationCodes.Contains(finding.Code));
        Assert.Equal(EpubCheckCodes.NavBrokenLink, finding.Code);
    }

    [Fact]
    public async Task LinksResolveRelativeToTheirDocument()
    {
        var builder = EpubFixtureBuilder
            .ValidEpub3()
            .WithEntry("OEBPS/Text/nav.xhtml", Nav("../ch1.xhtml"))
            .WithOpf(opf =>
                Change(
                    opf,
                    root =>
                    {
                        Item(root, "nav").SetAttributeValue("href", "Text/nav.xhtml");
                    }
                )
            )
            .WithoutEntry(NavPath);

        Assert.DoesNotContain(await Check(builder), finding => NavigationCodes.Contains(finding.Code));
    }

    [Fact]
    public async Task MalformedNcx_ReportedAsNoTableOfContents()
    {
        var builder = EpubFixtureBuilder
            .ValidEpub2()
            .WithEntry(NcxPath, Encoding.UTF8.GetBytes("<ncx><navMap><navPoint></ncx>"));

        var finding = Assert.Single(await Check(builder), finding => finding.Severity != EpubCheckSeverity.Info);

        Assert.Equal(EpubCheckCodes.NcxMissing, finding.Code);
        Assert.Equal(NcxPath, finding.Location.EntryPath);
        Assert.Equal("true", finding.Data["malformed"]);
    }

    [Fact]
    public async Task MalformedNavOutsideTheSpine_Reported()
    {
        var builder = EpubFixtureBuilder.ValidEpub3().WithEntry(NavPath, Encoding.UTF8.GetBytes("<html><nav><ol></html>"));

        var finding = Assert.Single(await Check(builder), finding => finding.Severity != EpubCheckSeverity.Info);

        Assert.Equal(EpubCheckCodes.XhtmlNotWellFormed, finding.Code);
        Assert.Equal(NavPath, finding.Location.EntryPath);
    }

    [Fact]
    public async Task NestedNavs_AreWalkedOnce()
    {
        // A walk per level would report the one link a thousand times.
        const int depth = 1_000;
        var nav =
            "<html xmlns=\"http://www.w3.org/1999/xhtml\"><body>"
            + string.Concat(Enumerable.Repeat("<nav>", depth))
            + "<a href=\"ch9.xhtml\">x</a>"
            + string.Concat(Enumerable.Repeat("</nav>", depth))
            + "<a href=\"ch8.xhtml\">outside</a></body></html>";
        var builder = EpubFixtureBuilder.ValidEpub3().WithEntry(NavPath, Encoding.UTF8.GetBytes(nav), stored: true);

        var finding = Assert.Single(await Check(builder), finding => finding.Code == EpubCheckCodes.NavBrokenLink);

        Assert.Equal("ch9.xhtml", finding.Data["href"]);
        Assert.False(finding.Data.ContainsKey("total"));
    }

    private static async Task<IReadOnlyList<EpubCheckFinding>> Check(EpubFixtureBuilder builder)
    {
        using var stream = builder.Build();
        var result = await new EpubPackageChecker().CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None);
        return result.Findings;
    }

    private static XDocument Change(XDocument opf, Action<XElement> change)
    {
        change(opf.Root!);
        return opf;
    }

    private static XElement Item(XElement root, string id) =>
        root.Element(Opf + "manifest")!.Elements(Opf + "item").Single(item => (string?)item.Attribute("id") == id);

    private static byte[] Nav(string href) =>
        Encoding.UTF8.GetBytes(
            $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops">
              <head><title>Contents</title></head>
              <body><nav epub:type="toc"><ol><li><a href="{href}">Chapter</a></li></ol></nav></body>
            </html>
            """
        );

    private static byte[] Ncx(string src, bool doctype) =>
        Encoding.UTF8.GetBytes(
            $"""
            <?xml version="1.0" encoding="UTF-8"?>
            {(
                doctype
                    ? "<!DOCTYPE ncx PUBLIC \"-//NISO//DTD ncx 2005-1//EN\" \"http://www.daisy.org/z3986/2005/ncx-2005-1.dtd\">"
                    : ""
            )}
            <ncx xmlns="http://www.daisy.org/z3986/2005/ncx/" version="2005-1">
              <head><meta name="dtb:uid" content="urn:uuid:9f1d2c3a-0000-4000-8000-000000000031"/></head>
              <docTitle><text>Fixture</text></docTitle>
              <navMap>
                <navPoint id="np1" playOrder="1"><navLabel><text>Chapter</text></navLabel><content src="{src}"/></navPoint>
              </navMap>
            </ncx>
            """
        );
}

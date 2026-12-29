using System.Text;
using System.Xml.Linq;
using Darkraise.Documents.Epub.Checking;

namespace Darkraise.Tests.Documents.Epub.Checking;

public sealed class ManifestRulesTests
{
    private const string OpfPath = "OEBPS/content.opf";

    private static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";

    private static readonly byte[] Png = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0];

    private static readonly HashSet<string> ManifestCodes =
    [
        EpubCheckCodes.ManifestHrefMissing,
        EpubCheckCodes.ManifestHrefCaseMismatch,
        EpubCheckCodes.ManifestMediaTypeWrong,
        EpubCheckCodes.UnmanifestedEntry,
        EpubCheckCodes.SpineIdrefUnknown,
        EpubCheckCodes.SpineEmpty,
        EpubCheckCodes.CoverUndeclared,
        EpubCheckCodes.CoverUndeclaredAmbiguous,
    ];

    // Data is "key=value|key=value", so a candidates value can carry its own ';'.
    public static TheoryData<string, string, EpubCheckSeverity, string, string> ManifestFaults =>
        new()
        {
            {
                "missing, not in spine",
                EpubCheckCodes.ManifestHrefMissing,
                EpubCheckSeverity.Error,
                OpfPath,
                "href=gone.xhtml|id=gone|inSpine=false"
            },
            {
                "missing, in spine",
                EpubCheckCodes.ManifestHrefMissing,
                EpubCheckSeverity.Error,
                OpfPath,
                "href=gone.xhtml|id=gone|inSpine=true"
            },
            {
                "href case",
                EpubCheckCodes.ManifestHrefCaseMismatch,
                EpubCheckSeverity.Warning,
                OpfPath,
                "href=Text/CH1.xhtml|id=c2"
            },
            {
                "PNG declared JPEG",
                EpubCheckCodes.ManifestMediaTypeWrong,
                EpubCheckSeverity.Warning,
                OpfPath,
                "href=images/pic.png|id=pic|mediaType=image/png"
            },
            { "unlisted CSS", EpubCheckCodes.UnmanifestedEntry, EpubCheckSeverity.Info, "OEBPS/extra.css", "href=extra.css" },
            { "ghost idref", EpubCheckCodes.SpineIdrefUnknown, EpubCheckSeverity.Error, OpfPath, "id=ghost" },
            { "empty spine", EpubCheckCodes.SpineEmpty, EpubCheckSeverity.Error, OpfPath, "" },
            { "one cover", EpubCheckCodes.CoverUndeclared, EpubCheckSeverity.Info, OpfPath, "href=images/cover.jpg|id=cover" },
            {
                "two covers",
                EpubCheckCodes.CoverUndeclaredAmbiguous,
                EpubCheckSeverity.Info,
                OpfPath,
                "candidates=images/cover1.jpg;images/cover2.jpg"
            },
        };

    [Theory]
    [MemberData(nameof(ManifestFaults))]
    public async Task EachManifestFault_ProducesItsCode(
        string fault,
        string code,
        EpubCheckSeverity severity,
        string location,
        string data
    )
    {
        var builder = EpubFixtureBuilder.ValidEpub3();
        _ = fault switch
        {
            "missing, not in spine" => builder.WithOpf(opf => AddItem(opf, "gone", "gone.xhtml", "application/xhtml+xml")),
            "missing, in spine" => builder.WithOpf(opf =>
                AddItemref(AddItem(opf, "gone", "gone.xhtml", "application/xhtml+xml"), "gone")
            ),
            "href case" => builder
                .WithEntry("OEBPS/Text/ch1.xhtml", Encoding.UTF8.GetBytes("<html xmlns=\"http://www.w3.org/1999/xhtml\"/>"))
                .WithOpf(opf => AddItem(opf, "c2", "Text/CH1.xhtml", "application/xhtml+xml")),
            "PNG declared JPEG" => builder
                .WithEntry("OEBPS/images/pic.png", Png)
                .WithOpf(opf => AddItem(opf, "pic", "images/pic.png", "image/jpeg")),
            "unlisted CSS" => builder.WithEntry("OEBPS/extra.css", Encoding.UTF8.GetBytes("p { margin: 0; }")),
            "ghost idref" => builder.WithOpf(opf => AddItemref(opf, "ghost")),
            "empty spine" => builder.WithOpf(opf =>
            {
                opf.Root!.Element(Opf + "spine")!.Elements().Remove();
                return opf;
            }),
            "one cover" => builder
                .WithEntry("OEBPS/images/cover.jpg", Jpeg)
                .WithOpf(opf => AddItem(opf, "cover", "images/cover.jpg", "image/jpeg")),
            _ => builder
                .WithEntry("OEBPS/images/cover1.jpg", Jpeg)
                .WithEntry("OEBPS/images/cover2.jpg", Jpeg)
                .WithOpf(opf =>
                    AddItem(
                        AddItem(opf, "cover1", "images/cover1.jpg", "image/jpeg"),
                        "cover2",
                        "images/cover2.jpg",
                        "image/jpeg"
                    )
                ),
        };

        var finding = Assert.Single(await Check(builder), finding => ManifestCodes.Contains(finding.Code));

        Assert.Equal(code, finding.Code);
        Assert.Equal(severity, finding.Severity);
        Assert.Equal(location, finding.Location.EntryPath);
        Assert.Equal(ParseData(data), finding.Data.OrderBy(pair => pair.Key, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ValidFixtures_HaveNoManifestFindings(int version)
    {
        var builder = version == 2 ? EpubFixtureBuilder.ValidEpub2() : EpubFixtureBuilder.ValidEpub3();

        Assert.DoesNotContain(await Check(builder), finding => ManifestCodes.Contains(finding.Code));
    }

    [Fact]
    public async Task DeclaredCovers_NotReported()
    {
        var epub3 = EpubFixtureBuilder
            .ValidEpub3()
            .WithEntry("OEBPS/images/cover.jpg", Jpeg)
            .WithOpf(opf => AddItem(opf, "cover", "images/cover.jpg", "image/jpeg", "cover-image"));
        var epub2 = EpubFixtureBuilder
            .ValidEpub2()
            .WithEntry("OEBPS/images/cover.jpg", Jpeg)
            .WithOpf(opf =>
            {
                AddItem(opf, "cover", "images/cover.jpg", "image/jpeg");
                opf.Root!.Element(Opf + "metadata")!
                    .Add(new XElement(Opf + "meta", new XAttribute("name", "cover"), new XAttribute("content", "cover")));
                return opf;
            });

        Assert.DoesNotContain(await Check(epub3), finding => ManifestCodes.Contains(finding.Code));
        Assert.DoesNotContain(await Check(epub2), finding => ManifestCodes.Contains(finding.Code));
    }

    [Fact]
    public async Task EncodedHref_ResolvesRelativeToTheOpf()
    {
        var builder = EpubFixtureBuilder
            .ValidEpub3()
            .WithEntry("OEBPS/Text/My Chapter.xhtml", Encoding.UTF8.GetBytes("<html xmlns=\"http://www.w3.org/1999/xhtml\"/>"))
            .WithEntry("Shared/style.css", Encoding.UTF8.GetBytes("p {}"))
            .WithOpf(opf =>
                AddItem(
                    AddItem(opf, "mine", "Text/./My%20Chapter.xhtml", "application/xhtml+xml"),
                    "css",
                    "../Shared/style.css",
                    "text/css"
                )
            );

        Assert.DoesNotContain(await Check(builder), finding => ManifestCodes.Contains(finding.Code));
    }

    [Fact]
    public async Task MediaType_OnlyKnownContradictionsReported()
    {
        // OpenType and TrueType share the sfnt container and are declared loosely; an unknown declared type is no claim.
        var builder = EpubFixtureBuilder
            .ValidEpub3()
            .WithEntry("OEBPS/font.ttf", [0, 1, 0, 0, 0, 12, 0, 128])
            .WithEntry("OEBPS/data.bin", Png)
            .WithEntry("OEBPS/style.css", Encoding.UTF8.GetBytes("@charset \"utf-8\"; p {}"))
            .WithOpf(opf =>
                AddItem(
                    AddItem(
                        AddItem(opf, "font", "font.ttf", "application/vnd.ms-opentype"),
                        "data",
                        "data.bin",
                        "application/octet-stream"
                    ),
                    "css",
                    "style.css",
                    "text/css"
                )
            );

        Assert.DoesNotContain(await Check(builder), finding => ManifestCodes.Contains(finding.Code));
    }

    [Theory]
    [InlineData("stray text <html xmlns=\"http://www.w3.org/1999/xhtml\"/>")]
    [InlineData("\uFEFF\uFEFF<html xmlns=\"http://www.w3.org/1999/xhtml\"/>")]
    public async Task TextBeforeTheRoot_IsNoEvidenceOfAStyleSheet(string content)
    {
        var builder = EpubFixtureBuilder
            .ValidEpub3()
            .WithEntry("OEBPS/ch2.xhtml", Encoding.UTF8.GetBytes(content))
            .WithOpf(opf => AddItem(opf, "ch2", "ch2.xhtml", "application/xhtml+xml"));

        Assert.DoesNotContain(await Check(builder), finding => ManifestCodes.Contains(finding.Code));
    }

    [Fact]
    public async Task ObfuscatedFont_NotSniffed()
    {
        var builder = EpubFixtureBuilder
            .ValidEpub3()
            .WithEntry("OEBPS/font.otf", Png)
            .WithEntry(
                "META-INF/encryption.xml",
                Encoding.UTF8.GetBytes(
                    """
                    <encryption xmlns="urn:oasis:names:tc:opendocument:xmlns:container"
                        xmlns:enc="http://www.w3.org/2001/04/xmlenc#">
                      <enc:EncryptedData>
                        <enc:EncryptionMethod Algorithm="http://www.idpf.org/2008/embedding"/>
                        <enc:CipherData><enc:CipherReference URI="OEBPS/font.otf"/></enc:CipherData>
                      </enc:EncryptedData>
                    </encryption>
                    """
                )
            )
            .WithOpf(opf => AddItem(opf, "font", "font.otf", "font/otf"));

        Assert.DoesNotContain(await Check(builder), finding => ManifestCodes.Contains(finding.Code));
    }

    private static async Task<IReadOnlyList<EpubCheckFinding>> Check(EpubFixtureBuilder builder)
    {
        using var stream = builder.Build();
        var result = await new EpubPackageChecker().CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None);
        return result.Findings;
    }

    private static IEnumerable<KeyValuePair<string, string>> ParseData(string data) =>
        data.Split('|', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .Select(pair => KeyValuePair.Create(pair[0], pair[1]))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal);

    private static XDocument AddItem(XDocument opf, string id, string href, string mediaType, string? properties = null)
    {
        opf.Root!.Element(Opf + "manifest")!
            .Add(
                new XElement(
                    Opf + "item",
                    new XAttribute("id", id),
                    new XAttribute("href", href),
                    new XAttribute("media-type", mediaType),
                    properties is null ? null : new XAttribute("properties", properties)
                )
            );
        return opf;
    }

    private static XDocument AddItemref(XDocument opf, string idref)
    {
        opf.Root!.Element(Opf + "spine")!.Add(new XElement(Opf + "itemref", new XAttribute("idref", idref)));
        return opf;
    }
}

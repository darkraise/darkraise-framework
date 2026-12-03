using System.Globalization;
using System.Text;
using Darkraise.Documents.Epub.Checking;

namespace Darkraise.Tests.Documents.Epub.Checking;

public sealed class ContentRulesTests
{
    private const string ChapterPath = "OEBPS/ch1.xhtml";
    private const string Html = "<html xmlns=\"http://www.w3.org/1999/xhtml\"><head><title>c</title></head>";

    private static readonly HashSet<string> ContentCodes =
    [
        EpubCheckCodes.XhtmlNotWellFormed,
        EpubCheckCodes.EncodingNotUtf8,
        EpubCheckCodes.DuplicateIds,
        EpubCheckCodes.BrokenInternalLink,
        EpubCheckCodes.EntryTooLarge,
    ];

    // Data is "key=value|key=value".
    public static TheoryData<string, string, EpubCheckSeverity, string> ContentFaults =>
        new()
        {
            { "unclosed b", EpubCheckCodes.XhtmlNotWellFormed, EpubCheckSeverity.Error, "" },
            {
                "declared windows-1258",
                EpubCheckCodes.EncodingNotUtf8,
                EpubCheckSeverity.Warning,
                "declared=windows-1258|strictDecodes=true"
            },
            {
                "undeclared, not UTF-8",
                EpubCheckCodes.EncodingNotUtf8,
                EpubCheckSeverity.Warning,
                "declared=|strictDecodes=false"
            },
            { "id twice", EpubCheckCodes.DuplicateIds, EpubCheckSeverity.Warning, "id=a" },
            { "missing image", EpubCheckCodes.BrokenInternalLink, EpubCheckSeverity.Info, "href=missing.png" },
            { "entity past the cap", EpubCheckCodes.EntryTooLarge, EpubCheckSeverity.Warning, "limit=entities" },
            { "entities past the entry bound", EpubCheckCodes.EntryTooLarge, EpubCheckSeverity.Warning, "limit=entities" },
            { "unclosed b with an entity", EpubCheckCodes.XhtmlNotWellFormed, EpubCheckSeverity.Error, "" },
        };

    [Theory]
    [MemberData(nameof(ContentFaults))]
    public async Task EachContentFault_ProducesItsCode(string fault, string code, EpubCheckSeverity severity, string data)
    {
        var chapter = fault switch
        {
            "unclosed b" => Utf8($"{Html}<body><p>a<b>c</p></body></html>"),
            "declared windows-1258" =>
            [
                .. Encoding.ASCII.GetBytes($"<?xml version=\"1.0\" encoding=\"windows-1258\"?>{Html}<body><p>Ti"),
                0xEA,
                .. Encoding.ASCII.GetBytes("ng</p></body></html>"),
            ],
            "undeclared, not UTF-8" =>
            [
                .. Encoding.ASCII.GetBytes($"{Html}<body><p>Ti"),
                0xEA,
                .. Encoding.ASCII.GetBytes("ng</p></body></html>"),
            ],
            "id twice" => Utf8($"{Html}<body><p id=\"a\">1</p><p id=\"a\">2</p></body></html>"),
            "missing image" => Utf8($"{Html}<body><p><img src=\"missing.png\" alt=\"\"/></p></body></html>"),
            "entity past the cap" => Utf8(
                $"<!DOCTYPE html [<!ENTITY big \"{new string('x', 100_001)}\">]>{Html}<body><p>&big;</p></body></html>"
            ),
            "entities past the entry bound" => Utf8(Laughs()),
            _ => Utf8($"<!DOCTYPE html [<!ENTITY ten \"0123456789\">]>{Html}<body><p>&ten;<b>c</p></body></html>"),
        };
        // Stored, because a run of one character compresses past the bound on the compression ratio.
        using var stream = EpubFixtureBuilder.ValidEpub3().WithEntry(ChapterPath, chapter, stored: true).Build();

        var result = await new EpubPackageChecker().CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None);

        var finding = Assert.Single(result.Findings, finding => ContentCodes.Contains(finding.Code));
        Assert.Equal(code, finding.Code);
        Assert.Equal(severity, finding.Severity);
        Assert.Equal(ChapterPath, finding.Location.EntryPath);
        Assert.Equal(ParseData(data), finding.Data.OrderBy(pair => pair.Key, StringComparer.Ordinal));
        if (code == EpubCheckCodes.XhtmlNotWellFormed)
        {
            Assert.True(finding.Location.Line > 0);
            Assert.True(finding.Location.Column > 0);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ValidFixtures_NoErrorOrWarning(int version)
    {
        using var stream = (version == 2 ? EpubFixtureBuilder.ValidEpub2() : EpubFixtureBuilder.ValidEpub3()).Build();

        var result = await new EpubPackageChecker().CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None);

        Assert.DoesNotContain(
            result.Findings,
            finding => finding.Severity is EpubCheckSeverity.Error or EpubCheckSeverity.Warning
        );
    }

    [Fact]
    public async Task Epub3InfoOnly_HasNoLegacyOpinion()
    {
        using var stream = EpubFixtureBuilder.ValidEpub2().Build();

        var result = await new EpubPackageChecker().CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None);

        Assert.DoesNotContain(result.Findings, finding => finding.Code.Contains("Legacy", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task UnknownExternalDoctype_NotReported()
    {
        // The offline resolver refuses this DTD; the document is still well-formed and must not be reported.
        var chapter = Utf8(
            "<!DOCTYPE html PUBLIC \"-//W3C//DTD XHTML Basic 1.1//EN\" \"http://www.w3.org/TR/xhtml-basic/xhtml-basic11.dtd\">"
                + $"{Html}<body><p>a</p></body></html>"
        );
        using var stream = EpubFixtureBuilder.ValidEpub3().WithEntry(ChapterPath, chapter).Build();

        var result = await new EpubPackageChecker().CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None);

        Assert.DoesNotContain(result.Findings, finding => ContentCodes.Contains(finding.Code));
    }

    [Fact]
    public async Task Xhtml11Entities_AndInternalTargets_NotReported()
    {
        var chapter = Utf8(
            "<!DOCTYPE html PUBLIC \"-//W3C//DTD XHTML 1.1//EN\" \"http://www.w3.org/TR/xhtml11/DTD/xhtml11.dtd\">"
                + $"{Html}<body><p id=\"x\">a&nbsp;b <a href=\"#x\">self</a> <a href=\"nav.xhtml#toc\">nav</a>"
                + " <a href=\"https://example.com/\">web</a> <a href=\"mailto:a@b.c\">mail</a></p></body></html>"
        );
        using var stream = EpubFixtureBuilder.ValidEpub3().WithEntry(ChapterPath, chapter).Build();

        var result = await new EpubPackageChecker().CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None);

        Assert.DoesNotContain(result.Findings, finding => ContentCodes.Contains(finding.Code));
    }

    private static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);

    // Ten levels of tenfold expansion: 10^10 characters, far past the per-entry bound.
    private static string Laughs()
    {
        var entities = new StringBuilder("<!ENTITY l0 \"lollollol\">");
        for (var level = 1; level <= 10; level++)
        {
            entities.Append(
                CultureInfo.InvariantCulture,
                $"<!ENTITY l{level} \"{string.Concat(Enumerable.Repeat($"&l{level - 1};", 10))}\">"
            );
        }

        return $"<!DOCTYPE html [{entities}]>{Html}<body><p>&l10;</p></body></html>";
    }

    private static IEnumerable<KeyValuePair<string, string>> ParseData(string data) =>
        data.Split('|', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .Select(pair => KeyValuePair.Create(pair[0], pair[1]))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal);
}

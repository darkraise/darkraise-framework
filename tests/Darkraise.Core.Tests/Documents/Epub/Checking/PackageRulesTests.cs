using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Darkraise.Documents.Epub.Checking;

namespace Darkraise.Tests.Documents.Epub.Checking;

public sealed class PackageRulesTests
{
    private const string ContainerPath = "META-INF/container.xml";
    private const string OpfPath = "OEBPS/content.opf";
    private const string EncryptionPath = "META-INF/encryption.xml";

    private static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";

    private static readonly HashSet<string> PackageCodes =
    [
        EpubCheckCodes.Encrypted,
        EpubCheckCodes.ContainerMissing,
        EpubCheckCodes.RootfileMissing,
        EpubCheckCodes.PackageXmlUnreadable,
        EpubCheckCodes.PackageVersionUnknown,
        EpubCheckCodes.UniqueIdentifierMissing,
        EpubCheckCodes.TitleMissing,
        EpubCheckCodes.LanguageMissing,
        EpubCheckCodes.ModifiedMissing,
        EpubCheckCodes.DanglingRefines,
    ];

    public static TheoryData<string, string, EpubCheckSeverity, string, string?, string?> PackageFaults =>
        new()
        {
            { "no container", EpubCheckCodes.ContainerMissing, EpubCheckSeverity.Error, ContainerPath, "opfCount", "1" },
            { "missing OPF", EpubCheckCodes.RootfileMissing, EpubCheckSeverity.Error, ContainerPath, "opfCount", "1" },
            { "unclosed package", EpubCheckCodes.PackageXmlUnreadable, EpubCheckSeverity.Error, OpfPath, null, null },
            { "version 4.0", EpubCheckCodes.PackageVersionUnknown, EpubCheckSeverity.Error, OpfPath, null, null },
            {
                "unknown unique identifier",
                EpubCheckCodes.UniqueIdentifierMissing,
                EpubCheckSeverity.Warning,
                OpfPath,
                "fontsObfuscated",
                "false"
            },
            { "empty title", EpubCheckCodes.TitleMissing, EpubCheckSeverity.Error, OpfPath, null, null },
            { "no language", EpubCheckCodes.LanguageMissing, EpubCheckSeverity.Warning, OpfPath, null, null },
            { "no modified", EpubCheckCodes.ModifiedMissing, EpubCheckSeverity.Warning, OpfPath, null, null },
            { "dangling refines", EpubCheckCodes.DanglingRefines, EpubCheckSeverity.Warning, OpfPath, "id", "nope" },
            { "AES encryption", EpubCheckCodes.Encrypted, EpubCheckSeverity.Error, EncryptionPath, null, null },
        };

    [Theory]
    [MemberData(nameof(PackageFaults))]
    public async Task EachPackageFault_ProducesItsCode(
        string fault,
        string code,
        EpubCheckSeverity severity,
        string location,
        string? dataKey,
        string? dataValue
    )
    {
        var builder = EpubFixtureBuilder.ValidEpub3();
        _ = fault switch
        {
            "no container" => builder.WithoutEntry(ContainerPath),
            "missing OPF" => builder.WithContainer(Container("OEBPS/missing.opf")),
            "unclosed package" => builder.WithEntry(
                OpfPath,
                Encoding.UTF8.GetBytes("<package xmlns=\"http://www.idpf.org/2007/opf\"")
            ),
            "version 4.0" => builder.WithOpf(opf => Change(opf, root => root.SetAttributeValue("version", "4.0"))),
            "unknown unique identifier" => builder.WithOpf(opf =>
                Change(opf, root => root.SetAttributeValue("unique-identifier", "other"))
            ),
            "empty title" => builder.WithOpf(opf => Change(opf, root => root.Descendants(Dc + "title").Single().Value = " ")),
            "no language" => builder.WithOpf(opf => Change(opf, root => root.Descendants(Dc + "language").Remove())),
            "no modified" => builder.WithOpf(opf => Change(opf, root => root.Descendants(Opf + "meta").Remove())),
            "dangling refines" => builder.WithOpf(opf =>
                Change(
                    opf,
                    root =>
                        root.Element(Opf + "metadata")!
                            .Add(
                                new XElement(
                                    Opf + "meta",
                                    new XAttribute("refines", "#nope"),
                                    new XAttribute("property", "title-type"),
                                    "main"
                                )
                            )
                )
            ),
            _ => builder.WithEntry(EncryptionPath, Encryption("http://www.w3.org/2001/04/xmlenc#aes128-cbc", "OEBPS/ch1.xhtml")),
        };
        using var stream = builder.Build();

        var result = await new EpubPackageChecker().CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None);

        var finding = Assert.Single(result.Findings, finding => PackageCodes.Contains(finding.Code));
        Assert.Equal(code, finding.Code);
        Assert.Equal(severity, finding.Severity);
        Assert.Equal(location, finding.Location.EntryPath);
        if (dataKey is not null)
        {
            Assert.Equal(dataValue, finding.Data[dataKey]);
        }

        Assert.Equal(code == EpubCheckCodes.Encrypted, result.IsEncrypted);
    }

    [Fact]
    public async Task ObfuscatedFonts_NotEncrypted()
    {
        using var stream = EpubFixtureBuilder
            .ValidEpub3()
            .WithEntry("OEBPS/font.otf", [1, 2, 3])
            .WithEntry(EncryptionPath, Encryption("http://www.idpf.org/2008/embedding", "OEBPS/font.otf"))
            .WithOpf(opf => Change(opf, root => root.SetAttributeValue("unique-identifier", "other")))
            .Build();

        var result = await new EpubPackageChecker().CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None);

        Assert.DoesNotContain(result.Findings, finding => finding.Code == EpubCheckCodes.Encrypted);
        Assert.False(result.IsEncrypted);
        var missing = Assert.Single(result.Findings, finding => finding.Code == EpubCheckCodes.UniqueIdentifierMissing);
        Assert.Equal("true", missing.Data["fontsObfuscated"]);
    }

    [Fact]
    public async Task OebDoctype_IsNotMalformed()
    {
        using var valid = EpubFixtureBuilder.ValidEpub2().Build();
        using var archive = new ZipArchive(valid);
        using var reader = new StreamReader(archive.GetEntry(OpfPath)!.Open());
        var opf = reader
            .ReadToEnd()
            .Replace(
                "<package ",
                "<!DOCTYPE package PUBLIC \"+//ISBN 0-9673008-1-9//DTD OEB 1.2 Package//EN\" \"http://openebook.org/dtds/oeb-1.2/oebpkg12.dtd\"><package ",
                StringComparison.Ordinal
            );
        using var stream = EpubFixtureBuilder.ValidEpub2().WithEntry(OpfPath, Encoding.UTF8.GetBytes(opf)).Build();

        var result = await new EpubPackageChecker().CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None);

        Assert.DoesNotContain(result.Findings, finding => finding.Severity != EpubCheckSeverity.Info);
        Assert.Equal("Fixture", result.Metadata!.Metadata.Title);
    }

    [Fact]
    public async Task WrappedEpub_CheckedInside()
    {
        using var inner = EpubFixtureBuilder
            .ValidEpub3()
            .WithOpf(opf => Change(opf, root => root.Descendants(Dc + "language").Remove()))
            .Build();
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var entry = archive.CreateEntry("book.epub").Open();
            inner.CopyTo(entry);
        }

        stream.Position = 0;

        var result = await new EpubPackageChecker().CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None);

        Assert.True(result.IsWrapped);
        var wrapped = Assert.Single(result.Findings, finding => finding.Code == EpubCheckCodes.WrappedPackage);
        Assert.Equal(EpubCheckSeverity.Info, wrapped.Severity);
        Assert.Contains(result.Findings, finding => finding.Code == EpubCheckCodes.LanguageMissing);
        Assert.Contains(result.Entries, entry => entry.Name == OpfPath);
    }

    [Theory]
    [InlineData(2, EpubPackageVersion.Epub2)]
    [InlineData(3, EpubPackageVersion.Epub3)]
    public async Task PackageVersion_AndMetadata(int version, EpubPackageVersion expected)
    {
        using var stream = (version == 2 ? EpubFixtureBuilder.ValidEpub2() : EpubFixtureBuilder.ValidEpub3()).Build();

        var result = await new EpubPackageChecker().CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None);

        Assert.Equal(expected, result.PackageVersion);
        Assert.Equal("Fixture", result.Metadata!.Metadata.Title);
        Assert.DoesNotContain(result.Findings, finding => PackageCodes.Contains(finding.Code));
    }

    private static XDocument Change(XDocument opf, Action<XElement> change)
    {
        change(opf.Root!);
        return opf;
    }

    private static string Container(string opfPath) =>
        $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
              <rootfiles><rootfile full-path="{opfPath}" media-type="application/oebps-package+xml"/></rootfiles>
            </container>
            """;

    private static byte[] Encryption(string algorithm, string uri) =>
        Encoding.UTF8.GetBytes(
            $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <encryption xmlns="urn:oasis:names:tc:opendocument:xmlns:container"
                xmlns:enc="http://www.w3.org/2001/04/xmlenc#">
              <enc:EncryptedData>
                <enc:EncryptionMethod Algorithm="{algorithm}"/>
                <enc:CipherData><enc:CipherReference URI="{uri}"/></enc:CipherData>
              </enc:EncryptedData>
            </encryption>
            """
        );
}

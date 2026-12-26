using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.Pdf;
using Xunit;

namespace Darkraise.Tests.Pdf;

/// <summary>
/// Reads PDFium's test files. Their pages are PDFium's and their objects qpdf's, but for the differences cases.json gives a
/// reason for (tests/assets/verification/conformance/README.md, "PDF corpus").
/// </summary>
[Trait("Category", "Conformance")]
public sealed class PdfConformanceTests
{
    private const string Asset = "conformance.pdf";
    private static readonly string Folder = VerificationAssets.Path("conformance/pdf");

    public static TheoryData<string> Files
    {
        get
        {
            using JsonDocument cases = ReadCases();
            return [.. cases.RootElement.GetProperty("files").EnumerateObject().Select(file => file.Name)];
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void A_file_is_read_as_pdfium_and_qpdf_read_it(string name)
    {
        CorpusGate.SkipOrFail(Asset, file => Path.Combine(Folder, file), "cases/pdfium.zip");
        using JsonDocument cases = ReadCases();
        JsonElement expected = cases.RootElement.GetProperty("files").GetProperty(name);
        byte[] bytes = ReadFile(name);
        var options = new PdfOpenOptions
        {
            Password = expected.TryGetProperty("password", out JsonElement password) ? password.GetString()! : "",
        };
        string pages,
            dump = "";
        try
        {
            using PdfDocument document = PdfDocument.Open(bytes, options, TestContext.Current.CancellationToken);
            pages = PdfDump.WritePages(document);
            dump = PdfDump.Write(document);
        }
        catch (FileFormatException error)
        {
            pages = error.GetType().Name;
        }

        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(dump)))[..16];
        if (Environment.GetEnvironmentVariable("DARKRAISE_PDF_DUMPS") is { Length: > 0 } folder)
        {
            string path = Path.Combine(folder, name + ".txt");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, $"pages {pages}\n{dump}");
        }

        Assert.Equal(expected.GetProperty("pages").GetString(), pages);
        Assert.Equal(expected.GetProperty("objects").GetString(), hash);
    }

    [Fact]
    public void Every_file_of_the_archive_has_a_case()
    {
        CorpusGate.SkipOrFail(Asset, file => Path.Combine(Folder, file), "cases/pdfium.zip");
        using ZipArchive archive = ZipFile.OpenRead(Path.Combine(Folder, "cases", "pdfium.zip"));

        Assert.Equal(
            Files.Select(row => row.Data).Order(StringComparer.Ordinal),
            archive.Entries.Select(entry => entry.FullName)
        );
    }

    private static JsonDocument ReadCases() => JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Folder, "cases.json")));

    private static byte[] ReadFile(string name)
    {
        using ZipArchive archive = ZipFile.OpenRead(Path.Combine(Folder, "cases", "pdfium.zip"));
        using Stream entry = archive.GetEntry(name)!.Open();
        using var bytes = new MemoryStream();
        entry.CopyTo(bytes);
        return bytes.ToArray();
    }
}

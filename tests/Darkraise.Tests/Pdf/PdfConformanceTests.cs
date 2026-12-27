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
/// Reads PDFium's test files. Their pages, texts, bookmarks and attachments are PDFium's, and their objects qpdf's, but for the
/// differences cases.json gives a reason for (tests/assets/verification/conformance/README.md, "PDF corpus").
/// </summary>
[Trait("Category", "Conformance")]
public sealed class PdfConformanceTests
{
    private const string Asset = "conformance.pdf";
    private static readonly string Folder = VerificationAssets.Path("conformance/pdf");

    private static readonly Lazy<Dictionary<string, PdfTextDump>> s_texts = new(() =>
        JsonSerializer.Deserialize<Dictionary<string, PdfTextDump>>(
            File.ReadAllBytes(Path.Combine(Folder, "texts.json")),
            PdfTextDump.Json
        )!
    );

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

    [Theory]
    [MemberData(nameof(Files))]
    public void Copied_pages_say_and_show_the_same(string name)
    {
        const int MostPages = 5;
        CorpusGate.SkipOrFail(Asset, file => Path.Combine(Folder, file), "cases/pdfium.zip");
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using JsonDocument cases = ReadCases();
        cases.RootElement.GetProperty("files").GetProperty(name).TryGetProperty("password", out JsonElement password);
        string word = password.ValueKind == JsonValueKind.String ? password.GetString()! : "";
        PdfDocument source;
        try
        {
            source = PdfDocument.Open(ReadFile(name), new PdfOpenOptions { Password = word }, cancellationToken);
        }
        catch (FileFormatException)
        {
            return;
        }

        using (source)
        {
            PdfPage[] pages = [.. source.Pages.Take(MostPages)];
            if (pages.Length == 0)
                return;
            // The way a file is read decides about the order of its texts, and is not copied with a page.
            bool isBackwards = source.File.Root.GetDictionary("ViewerPreferences")?.GetName("Direction") == "R2L";
            byte[] written = PdfWritten.Write("copy-" + Path.GetFileNameWithoutExtension(name), writer => writer.AddPages(pages));

            using PdfDocument copy = PdfDocument.Open(written, cancellationToken: cancellationToken);
            Assert.False(copy.IsRepaired);
            Assert.Equal(pages.Length, copy.Pages.Count);
            foreach (PdfPage page in pages)
            {
                PdfPage other = copy.Pages[page.Index];
                Assert.Equal((page.MediaBox, page.CropBox, page.Rotation), (other.MediaBox, other.CropBox, other.Rotation));
                Assert.Equal(Describe(page, isBackwards), Describe(other, isBackwards));
            }
        }

        string Describe(PdfPage page, bool isSorted)
        {
            var options = new PdfRenderOptions { Scale = Math.Min(1, 300 / Math.Max(page.Width, page.Height)) };
            try
            {
                string text = page.GetText(cancellationToken).Text;
                if (isSorted)
                    text = string.Concat(text.Order());
                using Darkraise.Imaging.Pixels.PixelBuffer picture = page.Render(options, cancellationToken);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                for (int y = 0; y < picture.Height; y++)
                    hash.AppendData(picture.GetRow(0, y));
                return $"{picture.Width}x{picture.Height} {Convert.ToHexString(hash.GetHashAndReset())} {text}";
            }
            catch (FileFormatException error)
            {
                return error.GetType().Name;
            }
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void A_flat_form_shows_what_its_fields_did(string name)
    {
        CorpusGate.SkipOrFail(Asset, file => Path.Combine(Folder, file), "cases/pdfium.zip");
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using JsonDocument cases = ReadCases();
        cases.RootElement.GetProperty("files").GetProperty(name).TryGetProperty("password", out JsonElement password);
        string word = password.ValueKind == JsonValueKind.String ? password.GetString()! : "";
        byte[] file = ReadFile(name),
            flat;
        PdfDocument source;
        try
        {
            source = PdfDocument.Open(file, new PdfOpenOptions { Password = word }, cancellationToken);
        }
        catch (FileFormatException)
        {
            return;
        }

        using (source)
        {
            if (source.GetForm(cancellationToken) is not { } form)
                return;
            WriteFields(name, form);
            flat = PdfWritten.Append(
                "flat-" + Path.GetFileNameWithoutExtension(name),
                file,
                (writer, _) =>
                {
                    writer.FieldFont = PdfWritten.Load();
                    writer.FlattenForm();
                },
                password: word
            );
            using PdfDocument written = PdfDocument.Open(flat, new PdfOpenOptions { Password = word }, cancellationToken);
            Assert.Null(written.GetForm(cancellationToken));
            Assert.Equal(source.Pages.Count, written.Pages.Count);
            foreach (PdfPage page in source.Pages)
            {
                // A field without a look is drawn by the writer alone.
                if (
                    form
                        .Fields.SelectMany(field => field.Widgets)
                        .All(widget => widget.Dictionary.GetDictionary("AP") is not null)
                )
                    Assert.Equal(Hash(page), Hash(written.Pages[page.Index]));
            }
        }

        string Hash(PdfPage page)
        {
            var options = new PdfRenderOptions { Scale = Math.Min(1, 600 / Math.Max(page.Width, page.Height)) };
            try
            {
                using Darkraise.Imaging.Pixels.PixelBuffer picture = page.Render(options, cancellationToken);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                for (int y = 0; y < picture.Height; y++)
                    hash.AppendData(picture.GetRow(0, y));
                return Convert.ToHexString(hash.GetHashAndReset());
            }
            catch (FileFormatException error)
            {
                return error.GetType().Name;
            }
        }
    }

    private static void WriteFields(string name, Darkraise.Pdf.Forms.PdfForm form)
    {
        if (Environment.GetEnvironmentVariable("DARKRAISE_PDF_WRITTEN") is not { Length: > 0 } folder)
            return;
        var all = form.Fields.Select(field =>
            new object[] { field.Name, field.Kind.ToString(), field.Value, field.Places.Count }
        );
        File.WriteAllText(
            Path.Combine(folder, Path.ChangeExtension(name, ".json").Replace('/', '_')),
            JsonSerializer.Serialize(all)
        );
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void A_file_says_what_pdfium_finds_in_it(string name)
    {
        CorpusGate.SkipOrFail(Asset, file => Path.Combine(Folder, file), "cases/pdfium.zip");
        using JsonDocument cases = ReadCases();
        cases.RootElement.GetProperty("files").GetProperty(name).TryGetProperty("password", out JsonElement password);
        string? word = password.ValueKind == JsonValueKind.String ? password.GetString() : null;
        PdfTextDump actual;
        try
        {
            using PdfDocument document = PdfDocument.Open(
                ReadFile(name),
                new PdfOpenOptions { Password = word ?? "" },
                TestContext.Current.CancellationToken
            );
            actual = PdfTextDump.Read(document, TestContext.Current.CancellationToken);
        }
        catch (FileFormatException)
        {
            actual = new PdfTextDump();
        }

        if (Environment.GetEnvironmentVariable("DARKRAISE_PDF_DUMPS") is { Length: > 0 } folder)
        {
            string path = Path.Combine(folder, name + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(actual, PdfTextDump.Json));
        }

        PdfTextDump expected = s_texts.Value.GetValueOrDefault(name) ?? new PdfTextDump();
        Assert.Equal(expected.Outline, actual.Outline);
        Assert.Equal(expected.Attachments, actual.Attachments);
        Assert.Equal(expected.Pages.Keys, actual.Pages.Keys);
        foreach ((int index, PdfTextDump.PageEntry page) in expected.Pages)
        {
            Assert.Equal(page.Text, actual.Pages[index].Text);
            Assert.Equal(page.Kinds, actual.Pages[index].Kinds);
            Assert.Equal(page.Places.Length, actual.Pages[index].Places.Length);
            for (int i = 0; i < page.Places.Length; i++)
                Assert.Equal(page.Places[i], actual.Pages[index].Places[i], tolerance: 0.75);
        }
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

using System.IO.Compression;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.IO;
using Darkraise.Pdf;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Tests.Pdf;

/// <summary>
/// Draws the first pages of PDFium's test files. They look as PDFium draws them, or, where pages.json has a reason, as the
/// approved picture shows them (tests/assets/verification/conformance/README.md, "PDF corpus").
/// </summary>
/// <remarks><c>DARKRAISE_PDF_PICTURES</c> names a folder that takes every picture, for <c>tools/conformance/pdf_pages.py</c>.</remarks>
[Trait("Category", "Conformance")]
public sealed class PdfPictureTests
{
    private const string Asset = "conformance.pdf";
    private static readonly string Folder = VerificationAssets.Path("conformance/pdf");

    private static readonly Lazy<PageList> s_list = new(() =>
        JsonSerializer.Deserialize<PageList>(File.ReadAllBytes(Path.Combine(Folder, "pages.json")), JsonSerializerOptions.Web)!
    );

    public static TheoryData<string> Pages => [.. s_list.Value.Pages.Keys];

    [Theory]
    [MemberData(nameof(Pages))]
    public void A_page_looks_as_its_picture(string name)
    {
        CorpusGate.SkipOrFail(Asset, file => Path.Combine(Folder, file), "cases/pdfium.zip", "cases/pages.zip");
        using ZipArchive pictures = ZipFile.OpenRead(Path.Combine(Folder, "cases", "pages.zip"));
        int dot = name.LastIndexOf('.');
        string file = name[..dot] + ".pdf";
        byte[] bytes = Read(pictures, "pdf/" + file) ?? ReadDocument(file);
        using JsonDocument cases = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Folder, "cases.json")));
        string password =
            cases.RootElement.GetProperty("files").TryGetProperty(file, out JsonElement entry)
            && entry.TryGetProperty("password", out JsonElement word)
                ? word.GetString()!
                : "";
        using PdfDocument document = PdfDocument.Open(
            bytes,
            new PdfOpenOptions { Password = password },
            TestContext.Current.CancellationToken
        );

        using PixelBuffer drawn = document
            .Pages[int.Parse(name[(dot + 1)..], System.Globalization.CultureInfo.InvariantCulture)]
            .Render(null, TestContext.Current.CancellationToken);

        if (Environment.GetEnvironmentVariable("DARKRAISE_PDF_PICTURES") is { Length: > 0 } folder)
        {
            string path = Path.Combine(folder, name + ".png");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using FileStream stream = File.Create(path);
            CodecRegistry
                .CreateDefault()
                .Encode("png", [new EncodeFrame(drawn)], stream, new PngEncoderOptions(), TestContext.Current.CancellationToken);
        }

        string expected = s_list.Value.Pages[name] is null ? "pdfium" : "approved";
        using PixelBuffer picture = CodecRegistry
            .CreateDefault()
            .DecodeToBuffer(ByteSource.FromMemory(Read(pictures, $"{expected}/{name}.png")!), target: PixelFormat.Rgba8);
        double share = Compare(drawn, picture);
        Assert.True(share <= s_list.Value.Share, $"{share:P2} of the pixels differ from the picture in {expected}/");
    }

    [Fact]
    public void Every_reason_is_used_and_known()
    {
        Assert.Equal(s_list.Value.Reasons.Keys.Order(), s_list.Value.Pages.Values.OfType<string>().Distinct().Order());
    }

    // The share of the pixels that are further apart than the list allows. The other's sides may be a pixel longer or shorter.
    private static double Compare(PixelBuffer drawn, PixelBuffer picture)
    {
        Assert.InRange(drawn.Width, picture.Width - 1, picture.Width + 1);
        Assert.InRange(drawn.Height, picture.Height - 1, picture.Height + 1);
        int width = Math.Min(drawn.Width, picture.Width),
            height = Math.Min(drawn.Height, picture.Height);
        long count = 0;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<byte> ours = drawn.GetRow(0, y),
                theirs = picture.GetRow(0, y);
            for (int x = 0; x < width * 4; x += 4)
            {
                int apart = 0;
                for (int part = 0; part < 3; part++)
                    apart = Math.Max(apart, Math.Abs(ours[x + part] - theirs[x + part]));
                if (apart > s_list.Value.Distance)
                    count++;
            }
        }

        return (double)count / ((long)width * height);
    }

    private static byte[] ReadDocument(string name)
    {
        using ZipArchive archive = ZipFile.OpenRead(Path.Combine(Folder, "cases", "pdfium.zip"));
        return Read(archive, name)!;
    }

    private static byte[]? Read(ZipArchive archive, string name)
    {
        if (archive.GetEntry(name) is not { } entry)
            return null;
        using Stream content = entry.Open();
        using var bytes = new MemoryStream();
        content.CopyTo(bytes);
        return bytes.ToArray();
    }

    private sealed record PageList(
        int Distance,
        double Share,
        Dictionary<string, string> Reasons,
        SortedDictionary<string, string?> Pages
    );
}

using Darkraise.Imaging.Pixels;
using Darkraise.Pdf;
using Darkraise.Pdf.Writing;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Xunit;
using VerificationAssets = Darkraise.Imaging.Testing.VerificationAssets;

namespace Darkraise.Tests.Pdf;

/// <summary>Files made by the writer. With DARKRAISE_PDF_WRITTEN set to a folder, they are kept there for other programs.</summary>
internal static class PdfWritten
{
    internal const string Sans = "truetype/noto-sans-regular.ttf";

    internal static ShapingFont Load(string font = Sans) =>
        ShapingFont.Create(
            FontFile.Read(File.ReadAllBytes(VerificationAssets.Path($"conformance/fonts/cases/{font}"))).Faces[0].DefaultInstance
        );

    internal static byte[] Write(string name, Action<PdfWriter> write, PdfWriterOptions? options = null)
    {
        using var output = new MemoryStream();
        using (var writer = new PdfWriter(output, options))
        {
            write(writer);
            writer.Finish();
        }

        return Keep(name, output.ToArray());
    }

    internal static byte[] Append(
        string name,
        byte[] file,
        Action<PdfWriter, PdfDocument> write,
        PdfWriterOptions? options = null,
        string password = ""
    )
    {
        using PdfDocument document = PdfDocument.Open(file, new PdfOpenOptions { Password = password });
        using var output = new MemoryStream();
        using (var writer = PdfWriter.Append(document, output, options))
        {
            write(writer, document);
            writer.Finish();
        }

        return Keep(name, output.ToArray());
    }

    /// <summary>The text of each page.</summary>
    internal static string[] ReadTexts(byte[] file, string password = "")
    {
        using PdfDocument document = PdfDocument.Open(file, new PdfOpenOptions { Password = password });
        Assert.False(document.IsRepaired);
        return [.. document.Pages.Select(page => page.GetText().Text)];
    }

    internal static PixelBuffer Render(byte[] file, int page = 0, double scale = 1)
    {
        using PdfDocument document = PdfDocument.Open(file);
        Assert.False(document.IsRepaired);
        return document.Pages[page].Render(new PdfRenderOptions { Scale = scale });
    }

    private static byte[] Keep(string name, byte[] file)
    {
        if (Environment.GetEnvironmentVariable("DARKRAISE_PDF_WRITTEN") is { Length: > 0 } folder)
            File.WriteAllBytes(Path.Combine(folder, name + ".pdf"), file);
        return file;
    }
}

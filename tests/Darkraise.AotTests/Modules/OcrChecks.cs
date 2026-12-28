using Darkraise.Imaging.Pixels;
using Darkraise.Ocr;
using Darkraise.Tests.Ocr;

namespace Darkraise.AotTests.Modules;

internal static class OcrChecks
{
    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Ocr", "A page is read with bytes", context => ReadPage(context, true)));
        checks.Add(new("Ocr", "A page is read with floats", context => ReadPage(context, false)));
    }

    private static void ReadPage(CheckContext context, bool isBytes)
    {
        TextRecognizer recognizer = TextRecognizer.Create(new TinyModel { IsBytes = isBytes }.ToArray());
        using PixelBuffer picture = new TinyPage(500, 200)
            .Write(40, 60, "CABBAABBCAABA")
            .Write(40, 110, "AABBCAACBBAB")
            .Turn(1)
            .ToPicture();
        RecognizedPage page = recognizer.Read(picture);
        context.Require(page.Text == "CABBAABBCAABA\nAABBCAACBBAB", $"read \"{page.Text}\"");
        context.Require(page.Rotation == 90, $"turned by {page.Rotation}");
    }
}

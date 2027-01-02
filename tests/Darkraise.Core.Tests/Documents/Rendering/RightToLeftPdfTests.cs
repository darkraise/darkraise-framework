using Darkraise.Documents.Rendering;
using Darkraise.Graphics;
using Darkraise.Imaging.Primitives;
using Darkraise.Layout.Text;
using Darkraise.Pdf;
using Darkraise.Pdf.Writing;
using Darkraise.Text.FontCollections;
using Darkraise.Text.Unicode;
using Darkraise.Web.Fonts;

namespace Darkraise.Tests.Documents.Rendering;

/// <summary>
/// Lines that hold right-to-left text, written to a PDF file as a page's display items are, a run for each level in the order of the
/// text, and read back.
/// </summary>
public sealed class RightToLeftPdfTests
{
    // Letters, digits and brackets of Latin, Hebrew and Arabic.
    private const string Font = "tests/assets/verification/conformance/shaping/cases/text-rendering-tests/FDArrayTest257.otf";

    private const string Hebrew = "\u05D0\u05D1\u05D2 \u05D3\u05D4";
    private const string Arabic = "\u0627\u0628\u062A \u062B\u062C";

    [Theory]
    [InlineData(Hebrew, true)]
    [InlineData(Hebrew, false)]
    [InlineData(Arabic, true)]
    [InlineData("\u05D0 (\u05D1\u05D2) \u05D3", true)]
    [InlineData("\u05D0 [\u05D1] <\u05D2> \u05D3", true)]
    [InlineData("(\u05D0\u05D1)", true)]
    [InlineData("\u0627 (\u0628\u062A) \u062B", true)]
    [InlineData("\u05D0\u05D1 123 \u05D2\u05D3", true)]
    [InlineData("\u05D0\u05D1 (123) \u05D2\u05D3", true)]
    [InlineData("ab \u05D0\u05D1 cd", false)]
    [InlineData("ab (cd) \u05D0\u05D1 ef", false)]
    [InlineData("\u05D0\u05D1 ab \u05D2\u05D3", true)]
    [InlineData("\u05D0\u05D1 (\u05D2\u05D3) ab", true)]
    [InlineData("an English line (of a page)", true)]
    public void A_line_reads_back_as_it_was(string line, bool isRightToLeft) =>
        Assert.Equal(line, Read(Write(line, isRightToLeft)).TrimEnd());

    private static byte[] Write(string line, bool isRightToLeft)
    {
        FontCollection fonts = new FontCollectionBuilder().AddFile(RepositoryFiles.Path(Font)).Build();
        var measurer = new ShapedTextMeasurer(fonts);
        FontHandle font = measurer.ResolveFont(new FontQuery([fonts.Fonts[0].Family], 20, 400, FontSlant.Normal));
        var paragraph = BidiParagraph.Create(line, isRightToLeft ? BidiDirection.RightToLeft : BidiDirection.LeftToRight);
        var runs = new List<(int Start, string Text, TextRunContext? Context, float[] Advances, float X)>();
        float x = 20;
        foreach (BidiRun run in paragraph.GetVisualRuns(0, line.Length))
        {
            string text = line.Substring(run.Start, run.Length);
            var context = TextRunContext.Of(line, run.Start, run.Length, run.IsRightToLeft);
            float[] carets = new float[text.Length + 1];
            measurer.MeasureRun(font, text, context, carets, out _);
            float[] advances = [.. carets.Zip(carets.Skip(1), (from, to) => to - from)];
            runs.Add((run.Start, text, context, advances, x));
            x += advances.Sum();
        }

        using var output = new MemoryStream();
        using (var writer = new PdfWriter(output))
        {
            using (PdfPageWriter page = writer.AddPage(600, 100))
                foreach (
                    (_, string text, TextRunContext? context, float[] advances, float left) in runs.OrderBy(run => run.Start)
                )
                foreach (PlacedRun placed in measurer.Place(font, text, context, advances))
                    page.DrawText(
                        text,
                        placed.Run,
                        new PointD(left + placed.X, 50),
                        placed.Size,
                        new SolidPaint(new ColorRgba(0, 0, 0, 255))
                    );
            writer.Finish();
        }
        return output.ToArray();
    }

    private static string Read(byte[] file)
    {
        using PdfDocument document = PdfDocument.Open(file);
        return document.Pages[0].GetText().Text;
    }
}

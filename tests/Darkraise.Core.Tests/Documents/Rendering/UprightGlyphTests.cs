using System.Numerics;
using Darkraise.Documents.Rendering;
using Darkraise.Graphics;
using Darkraise.Graphics.Text;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;
using Darkraise.Layout.Painting;
using Darkraise.Pdf;
using Darkraise.Pdf.Writing;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;

namespace Darkraise.Tests.Documents.Rendering;

/// <summary>Letters that stand upright on a line which is turned, on a picture and in a PDF file.</summary>
public sealed class UprightGlyphTests
{
    private const string Fonts = "tests/assets/verification/conformance/fonts/cases/";
    private const string Japanese = Fonts + "cff/darkraise-test-jp-regular.otf";
    private const float Size = 20;

    private static ShapedTextMeasurer.PageFont Load(GlyphStyle? style = null)
    {
        byte[] data = File.ReadAllBytes(RepositoryFiles.Path(Japanese));
        return new ShapedTextMeasurer.PageFont(
            FontFile.Read(data).Faces[0].DefaultInstance,
            style ?? GlyphStyle.Regular,
            CancellationToken.None
        );
    }

    private static ShapedTextMeasurer.PlacedRun Set(ShapedTextMeasurer.PageFont font, string text, bool isUpright)
    {
        GlyphRun run = TextShaper.Shape(
            font.Shaping,
            text,
            0,
            text.Length,
            new ShapingOptions
            {
                Direction = isUpright ? ShapingDirection.TopToBottom : ShapingDirection.LeftToRight,
                Script = isUpright ? UnicodeScript.Hiragana : UnicodeScript.Latin,
            }
        );
        // The middle of the letters is 9 over the baseline.
        return new ShapedTextMeasurer.PlacedRun(run, font, 5, Size, isUpright ? -9 : 0);
    }

    private static Matrix3x2D Turn
    {
        get
        {
            Matrix3x2 m = TurnedText.Matrix;
            return new Matrix3x2D(m.M11, m.M21, m.M12, m.M22, m.M31, m.M32);
        }
    }

    private static byte[] Draw(Action<Canvas> draw)
    {
        using PixelBuffer pixels = PixelBuffer.Allocate(100, 100, SvgDocument.PixelFormat);
        draw(new Canvas(pixels));
        return [.. Enumerable.Range(0, 100).SelectMany(y => pixels.GetRow(0, y).ToArray())];
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void They_stand_on_the_page_as_if_nothing_were_turned(bool isSlanted)
    {
        ShapedTextMeasurer.PageFont font = Load(isSlanted ? new GlyphStyle { Slant = 0.2 } : null);
        ShapedTextMeasurer.PlacedRun run = Set(font, "\u3042\u3001\u672C", isUpright: true);
        var black = new SolidPaint(new Vector4(0, 0, 0, 1));

        byte[] turned = Draw(canvas =>
        {
            var surface = new CanvasSurface(canvas, CancellationToken.None);
            surface.Transform(Turn);
            // The line is 41 px from the left, and begins 15 px down the page.
            surface.DrawRun("\u3042\u3001\u672C", run, new PointD(15, -41), black);
        });
        byte[] level = Draw(canvas => font.Painter.Draw(canvas, run.Run, new PointD(50, 20), Size, black));

        Assert.Contains(level, value => value != 0);
        Assert.Equal(level, turned);
    }

    [Fact]
    public void A_file_has_them_where_a_picture_has_them()
    {
        const string Text = "\u3042\u3001\u672C\u3083\u300C";
        ShapedTextMeasurer.PageFont font = Load();
        ShapedTextMeasurer.PlacedRun run = Set(font, Text, isUpright: true);
        var black = new SolidPaint(new Vector4(0, 0, 0, 1));
        using var file = new MemoryStream();
        using (var writer = new PdfWriter(file))
        {
            using (PdfPageWriter sheet = writer.AddPage(100, 100))
                sheet.DrawText(Text, run.Run, new PointD(50, 5.4), Size, black);
            writer.Finish();
        }

        using PdfDocument pdf = PdfDocument.Open(file.ToArray());
        // The canvas puts a baseline on a whole pixel, where this place has it already.
        byte[] level = Draw(canvas => font.Painter.Draw(canvas, run.Run, new PointD(50, 5.4), Size, black));
        byte[] read = Draw(canvas => pdf.Pages[0].Render(canvas));

        Assert.Contains(level, value => value == 255);
        Assert.Equal(level.Where((_, at) => at % 4 == 3), read.Where((_, at) => at % 4 == 3));
    }

    // The pieces of each line, which is so far from the left of the page, follow each other down.
    private static string Read(params ReadOnlySpan<(string Text, double Line, bool IsUpright)> pieces)
    {
        ShapedTextMeasurer.PageFont font = Load();
        using var file = new MemoryStream();
        using (var writer = new PdfWriter(file))
        {
            using (PdfPageWriter sheet = writer.AddPage(200, 300))
            {
                var surface = new PdfSurface(sheet, new PdfPictures(writer, null), CancellationToken.None);
                surface.Transform(Turn);
                double down = 20,
                    before = 0;
                foreach ((string text, double line, bool isUpright) in pieces)
                {
                    ShapedTextMeasurer.PlacedRun run = Set(font, text, isUpright);
                    down = line == before ? down : 20;
                    before = line;
                    surface.DrawRun(text, run, new PointD(down, -line), new SolidPaint(new Vector4(0, 0, 0, 1)));
                    foreach (ShapedGlyph glyph in run.Run.Glyphs.Span)
                        down += (glyph.XAdvance - glyph.YAdvance) * Size / font.UnitsPerEm;
                    // So that no rounding decides whether two pieces touch.
                    down += 0.5;
                }
            }

            writer.Finish();
        }

        using PdfDocument pdf = PdfDocument.Open(file.ToArray());
        return pdf.Pages[0].GetText().Text.Trim().ReplaceLineEndings("/");
    }

    [Fact]
    public void A_column_of_a_pdf_page_is_a_line_of_text() =>
        Assert.Equal("\u3042\u3044\u3046\u3048\u304A", Read(("\u3042\u3044\u3046\u3048\u304A", 150, true)));

    // As another font or size in the column makes one.
    [Fact]
    public void A_letter_on_its_own_stays_in_its_column() =>
        Assert.Equal(
            "\u3042\u3044\u3046\u3048\u304A\u304B\u304D\u304F\u3051\u3053",
            Read(("\u3042\u3044\u3046\u3048\u304A\u304B\u304D\u304F", 150, true), ("\u3051", 150, true), ("\u3053", 150, true))
        );

    [Fact]
    public void Columns_of_three_letters_keep_their_order() =>
        Assert.Equal(
            "\u3042\u3044\u3046\u3048/\u304A\u304B\u304D/\u304F\u3051\u3053",
            Read(("\u3042\u3044\u3046\u3048", 150, true), ("\u304A\u304B\u304D", 110, true), ("\u304F\u3051\u3053", 70, true))
        );

    [Fact]
    public void The_columns_of_a_pdf_page_are_read_from_the_right() =>
        Assert.Equal(
            "\u3042\u3044\u3046\u3001\u3048\u304A/\u304B\u304D\u304F\u3051\u3002",
            Read(("\u3042\u3044\u3046\u3001\u3048\u304A", 150, true), ("\u304B\u304D\u304F\u3051\u3002", 110, true))
        );

    [Fact]
    public void Turned_letters_are_read_where_they_stand_in_a_column() =>
        Assert.Equal(
            "\u3042\u3044\u3046abc\u3048\u304A/\u304B\u304D\u304F\u3051",
            Read(
                ("\u3042\u3044\u3046", 150, true),
                ("abc", 150, false),
                ("\u3048\u304A", 150, true),
                ("\u304B\u304D\u304F\u3051", 110, true)
            )
        );

    [Fact]
    public void Lines_of_turned_letters_are_read_from_the_right() =>
        Assert.Equal("abc def/ghij/klmn", Read(("abc def", 150, false), ("ghij", 110, false), ("klmn", 70, false)));
}

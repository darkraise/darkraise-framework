using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Ocr;
using Darkraise.Pdf;
using Darkraise.Pdf.Ocr;
using Darkraise.Pdf.Text;
using Darkraise.Pdf.Writing;
using Xunit;

namespace Darkraise.Tests.Pdf;

public sealed class PdfScanTests
{
    [Theory]
    [InlineData("plain", "Hello")]
    [InlineData("accents", "Tiếng Việt, ß — €")]
    [InlineData("chinese", "人工智能技术")]
    [InlineData("arabic", "السلام")]
    [InlineData("pairs", "a𝒳b😀")]
    public void Hidden_text_is_found_where_it_was_put(string name, string text)
    {
        byte[] file = PdfWritten.Write(
            $"hidden-{name}",
            writer =>
            {
                using PdfPageWriter page = writer.AddPage(300, 200);
                page.AddHiddenText(text, new RectD(50, 60, 120, 20));
            }
        );

        Assert.Equal([text], PdfWritten.ReadTexts(file));
        using PdfDocument document = PdfDocument.Open(file);
        IReadOnlyList<PdfCharacter> characters = document.Pages[0].GetText().Characters;
        Assert.Equal(50, characters.Min(character => character.Bounds.Left), 0.5);
        Assert.Equal(170, characters.Max(character => character.Bounds.Right), 0.5);
        using PixelBuffer picture = PdfWritten.Render(file);
        Assert.True(IsBlank(picture));
    }

    [Fact]
    public void A_scan_has_the_lines_and_words_of_its_text()
    {
        byte[] file = Scan("scan", 600, 400, Page(0, Line(40, 50, "The", "quick", "brown"), Line(40, 120, "fox", "jumps")));

        Assert.Equal(["The quick brown\nfox jumps"], PdfWritten.ReadTexts(file));
        using PdfDocument document = PdfDocument.Open(file);
        Assert.Equal((144, 96), (document.Pages[0].Width, document.Pages[0].Height));
    }

    [Fact]
    public void Words_without_spaces_stay_together()
    {
        var line = ToLine(
            [
                Word("人工", new RectD(40, 50, 80, 40), false),
                Word("智能", new RectD(140, 50, 62, 40), false),
                Word("A", new RectD(240, 50, 30, 40), true),
            ],
            new RectD(40, 50, 230, 40)
        );

        Assert.Equal(["人工智能 A"], PdfWritten.ReadTexts(Scan("scan-chinese", 600, 400, Page(0, line))));
    }

    [Fact]
    public void Arabic_words_are_in_their_order()
    {
        string[] words = ["السلام", "عليكم", "ورحمة"];
        var line = ToLine(
            [.. words.Select((word, i) => Word(word, new RectD(400 - 130 * i, 50, 110, 40), i > 0))],
            new RectD(140, 50, 370, 40)
        );

        Assert.Equal([string.Join(' ', words)], PdfWritten.ReadTexts(Scan("scan-arabic", 600, 400, Page(0, line))));
    }

    [Theory]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    [InlineData(-90)]
    [InlineData(1)]
    [InlineData(-5)]
    [InlineData(95)]
    public void Text_of_a_turned_page_lies_on_its_picture(double degrees)
    {
        // Two words of a line through the middle, turned about it.
        RectD[] level = [new(200, 290, 80, 20), new(300, 290, 100, 20)];
        (double sine, double cosine) = Math.SinCos(degrees * Math.PI / 180);
        RectD Around(RectD rectangle)
        {
            double x = rectangle.X + rectangle.Width / 2 - 300,
                y = rectangle.Y + rectangle.Height / 2 - 300,
                width = Math.Abs(rectangle.Width * cosine) + Math.Abs(rectangle.Height * sine),
                height = Math.Abs(rectangle.Width * sine) + Math.Abs(rectangle.Height * cosine);
            return new RectD(300 + x * cosine - y * sine - width / 2, 300 + x * sine + y * cosine - height / 2, width, height);
        }

        var line = ToLine(
            [Word("Left", Around(level[0]), false), Word("right", Around(level[1]), true)],
            Around(new RectD(200, 290, 200, 20))
        );

        byte[] file = Scan($"scan-turned-{degrees}", 600, 600, Page(degrees, line), 72);

        using PdfDocument document = PdfDocument.Open(file);
        PdfPageText text = document.Pages[0].GetText();
        Assert.Equal("Left right", text.Text);
        PdfCharacter[] left = [.. text.Characters.Take(4)];
        RectD expected = Around(level[0]);
        Assert.Equal(expected.X, left.Min(character => character.Bounds.Left), 1.0);
        Assert.Equal(expected.X + expected.Width, left.Max(character => character.Bounds.Right), 1.0);
        Assert.Equal(600 - expected.Y, left.Max(character => character.Bounds.Top), 1.0);
        Assert.Equal(600 - expected.Y - expected.Height, left.Min(character => character.Bounds.Bottom), 1.0);
    }

    [Fact]
    public void Arabic_words_on_a_tilted_line_are_in_their_order()
    {
        string[] words = ["السلام", "عليكم", "ورحمة"];
        RecognizedLine line = ToLine(
            [.. words.Select((word, i) => Word(word, new RectD(400 - 130 * i, 50 - 9 * i, 110, 48), i > 0))],
            new RectD(140, 32, 370, 66)
        );

        Assert.Equal([string.Join(' ', words)], PdfWritten.ReadTexts(Scan("scan-arabic-tilted", 600, 400, Page(4, line))));
    }

    [Fact]
    public void Text_is_put_over_a_page_of_another_file()
    {
        byte[] scan = PdfWritten.Write("scan-bare", writer => writer.AddPage(200, 100).Dispose());

        byte[] file = PdfWritten.Append(
            "scan-over",
            scan,
            (writer, document) =>
            {
                using PdfPageWriter page = writer.DrawOn(document.Pages[0]);
                page.AddHiddenText(Page(0, Line(40, 50, "found")), 400, 200, new RectD(0, 0, 200, 100));
            }
        );

        Assert.Equal(["found"], PdfWritten.ReadTexts(file));
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(10, -1)]
    [InlineData(double.NaN, 10)]
    [InlineData(10, double.PositiveInfinity)]
    public void An_empty_place_is_refused(double width, double height) =>
        PdfWritten.Write(
            "hidden-refused",
            writer =>
            {
                using PdfPageWriter page = writer.AddPage(100, 100);
                Assert.Throws<ArgumentException>(() => page.AddHiddenText("a", new RectD(0, 0, width, height)));
                page.AddHiddenText("", new RectD(0, 0, 1, 1));
            }
        );

    private static byte[] Scan(string name, int width, int height, RecognizedPage text, double dotsPerInch = 300) =>
        PdfWritten.Write(
            name,
            writer =>
            {
                using PixelBuffer picture = PixelBuffer.Allocate(width, height, PixelFormat.Gray8);
                writer.AddScan(writer.AddPicture(picture), text, dotsPerInch).Dispose();
            }
        );

    private static RecognizedPage Page(double rotation, params RecognizedLine[] lines) =>
        new() { Blocks = [new RecognizedBlock { Lines = lines, Bounds = lines[0].Bounds }], Rotation = rotation };

    private static RecognizedLine ToLine(IReadOnlyList<RecognizedWord> words, RectD bounds) =>
        new() { Words = words, Bounds = bounds };

    private static RecognizedWord Word(string text, RectD bounds, bool isAfterSpace) =>
        new()
        {
            Text = text,
            Bounds = bounds,
            IsAfterSpace = isAfterSpace,
        };

    // Letters of 20 by 40 pixels, with a letter between words.
    private static RecognizedLine Line(double x, double y, params string[] words)
    {
        var all = new List<RecognizedWord>();
        double at = x;
        foreach (string word in words)
        {
            all.Add(Word(word, new RectD(at, y, 20 * word.Length, 40), at > x));
            at += 20 * (word.Length + 1);
        }

        return ToLine(all, new RectD(x, y, at - 20 - x, 40));
    }

    private static bool IsBlank(PixelBuffer picture)
    {
        for (int y = 0; y < picture.Height; y++)
        {
            if (picture.GetRow(0, y).ContainsAnyExcept((byte)255))
                return false;
        }

        return true;
    }
}

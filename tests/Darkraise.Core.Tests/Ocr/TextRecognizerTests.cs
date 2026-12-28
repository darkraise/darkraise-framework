using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Ocr;
using Darkraise.Ocr.Layout;
using Darkraise.Testing;

namespace Darkraise.Tests.Ocr;

public sealed class TextRecognizerTests
{
    private static readonly TextRecognizerOptions s_line = new() { Layout = TextLayout.Line };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_line_is_read_with_bytes_and_with_floats(bool isBytes)
    {
        TextRecognizer recognizer = TextRecognizer.Create(new TinyModel { IsBytes = isBytes }.ToArray());

        RecognizedPage page = Read(
            recognizer,
            new TinyPage(200, TinyPage.LineHeight).Write(4, TinyPage.LineTop, "ABC CA"),
            s_line
        );

        Assert.Equal("ABC CA", page.Text);
        Assert.All(page.Blocks[0].Lines[0].Words, word => Assert.InRange(word.Confidence, 0.8, 1));
    }

    [Fact]
    public void Light_letters_on_dark_paper_are_read()
    {
        TinyPage page = new TinyPage(700, 300).Fill(0, 100, 700, 90, 30);
        page.Write(30, 20, "CABCCBAC CABC").Write(30, 130, "CCABCBACABCCBACBCABCCCABCBACC", 240).Write(30, 240, "CACC CBC");

        Assert.Equal("CABCCBAC CABC\nCCABCBACABCCBACBCABCCCABCBACC\nCACC CBC", Read(page).Text);
    }

    [Fact]
    public void Columns_are_read_one_after_the_other()
    {
        var page = new TinyPage(900, 700);
        page.Write(30, 20, "CABCABCABCABCABCABCABCABCABC");
        for (int i = 0; i < 12; i++)
        {
            page.Write(30, 90 + 40 * i, i == 11 ? "CAAC" : "CACBCCACBCCACBCCAC");
            page.Write(500, 100 + 40 * i, i == 0 ? "CBBC" : "CBCACCBCACCBCACCBC");
        }

        string text = Read(page).Text;

        Assert.True(text.IndexOf("CAAC", StringComparison.Ordinal) < text.IndexOf("CBBC", StringComparison.Ordinal), text);
        Assert.StartsWith("CABCABCABCABCABCABCABCABCABC\n", text);
    }

    [Fact]
    public void A_table_is_read_row_by_row()
    {
        var page = new TinyPage(700, 400);
        for (int i = 0; i < 6; i++)
            page.Write(30, 20 + 50 * i, "CABC").Write(300, 20 + 50 * i, "CBC").Write(560, 20 + 50 * i, "CCA");

        RecognizedBlock table = Assert.Single(Read(page).Blocks);

        Assert.Equal(string.Join('\n', Enumerable.Repeat("CABC\tCBC\tCCA", 6)), table.Text);
        Assert.Equal([false, true, true], table.Lines.Take(3).Select(line => line.IsCell));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void A_turned_page_is_read_and_its_words_are_where_they_are_in_the_picture(int quarters)
    {
        TinyPage upright = new TinyPage(500, 200).Write(40, 60, "CABBAABBCAABA").Write(40, 110, "AABBCAACBBAB");
        RecognizedPage expected = Read(upright);

        RecognizedPage page = Read(upright.Turn(quarters));

        Assert.Equal(0, expected.Rotation);
        Assert.Equal("CABBAABBCAABA\nAABBCAACBBAB", page.Text);
        Assert.Equal(quarters == 3 ? -90 : 90.0 * quarters, page.Rotation);
        RectD word = page.Blocks[0].Lines[0].Bounds,
            before = expected.Blocks[0].Lines[0].Bounds;
        RectD turned = quarters switch
        {
            1 => new RectD(200 - before.Y - before.Height, before.X, before.Height, before.Width),
            2 => new RectD(500 - before.X - before.Width, 200 - before.Y - before.Height, before.Width, before.Height),
            _ => new RectD(before.Y, 500 - before.X - before.Width, before.Height, before.Width),
        };
        Assert.Equal(turned, word);
    }

    [Fact]
    public void A_page_on_its_side_stays_so_when_it_is_not_to_be_turned()
    {
        using PixelBuffer picture = new TinyPage(500, 200).Write(40, 60, "CABBAABBCAABA").Turn(1).ToPicture();

        Assert.Equal(
            0,
            Read(
                TextRecognizer.Create(new TinyModel().ToArray()),
                picture,
                new TextRecognizerOptions { FindRotation = false }
            ).Rotation
        );
    }

    [Fact]
    public void Lines_that_are_not_level_are_found()
    {
        // Letters step down by a pixel each 20.
        var page = new TinyPage(700, 400);
        for (int line = 0; line < 6; line++)
        {
            for (int i = 0; i < 30; i++)
                page.Write(40 + i * TinyPage.Pitch, 40 + 50 * line + i, "C");
        }

        // The letter is the same when it lies on its side, and the network is too plain for the edges that turning blurs.
        var options = new TextRecognizerOptions { FindRotation = false, MinimumConfidence = 0 };
        RecognizedPage found = Read(TextRecognizer.Create(new TinyModel().ToArray()), page, options);

        Assert.InRange(found.Rotation, 2.5, 3.2);
        RecognizedLine[] lines = [.. found.Blocks.SelectMany(block => block.Lines)];
        Assert.Equal(6, lines.Length);
        // A line goes down by 29 pixels on its way, and is 20 high.
        Assert.All(lines, line => Assert.InRange(line.Bounds.Height, 45, 65));
        Assert.All(lines, line => Assert.InRange(line.Bounds.Width, 580, 610));
    }

    [Fact]
    public void The_place_of_a_word_is_that_of_its_ink()
    {
        RecognizedPage page = Read(new TinyPage(500, 120).Write(40, 50, "CABCBAC CCABC"));

        RectD[] words = [.. page.Blocks[0].Lines[0].Words.Select(word => word.Bounds)];

        Assert.Equal(new RectD(40, 50, 6 * TinyPage.Pitch + TinyPage.LetterWidth, TinyPage.LetterHeight), words[0]);
        Assert.Equal(
            new RectD(40 + 8 * TinyPage.Pitch, 50, 4 * TinyPage.Pitch + TinyPage.LetterWidth, TinyPage.LetterHeight),
            words[1]
        );
    }

    [Fact]
    public void Hebrew_is_read_from_the_right()
    {
        var model = new TinyModel
        {
            Characters = [("NULL", "Common"), ("א", "Hebrew"), ("ב", "Hebrew"), ("ג", "Hebrew"), ("Broken", "Common")],
        };
        TextRecognizer recognizer = TextRecognizer.Create(model.ToArray());

        RecognizedPage page = Read(
            recognizer,
            new TinyPage(200, TinyPage.LineHeight).Write(4, TinyPage.LineTop, "ABC CA"),
            s_line
        );

        Assert.Equal("אג גבא", page.Text);
        Assert.Equal(["אג", "גבא"], page.Blocks[0].Lines[0].Words.Select(word => word.Text));
    }

    [Fact]
    public void The_surest_of_several_models_counts()
    {
        var other = new TinyModel { Network = NoiseNetwork() };
        TextRecognizer recognizer = TextRecognizer.Create(other.ToArray(), new TinyModel().ToArray());

        Assert.Equal(
            "CAB",
            Read(recognizer, new TinyPage(80, TinyPage.LineHeight).Write(4, TinyPage.LineTop, "CAB"), s_line).Text
        );
    }

    [Fact]
    public void A_strip_that_is_longer_than_any_text_has_none()
    {
        TextRecognizer recognizer = TextRecognizer.Create(new TinyModel().ToArray());

        Assert.Empty(Read(recognizer, new TinyPage(20_000, 2).Fill(10, 0, 5, 2, 0), s_line).Blocks);
    }

    [Fact]
    public void Light_text_in_a_small_dark_box_is_found()
    {
        TinyPage page = new TinyPage(500, 260)
            .Write(40, 20, "CABCBAC CCABC")
            .Write(40, 70, "BACCABC ACBCC")
            .Fill(40, 120, 180, 44, 0)
            .Write(60, 132, "CABCCAC", 255)
            .Write(40, 200, "CCABCAB CABCA");

        Assert.Equal(
            ["CABCBAC CCABC", "BACCABC ACBCC", "CABCCAC", "CCABCAB CABCA"],
            Read(page).Blocks.SelectMany(block => block.Lines).Select(line => line.Text)
        );
    }

    [Fact]
    public void A_row_whose_first_cell_has_no_text_is_a_row_still()
    {
        var page = new TinyPage(700, 300);
        for (int row = 0; row < 4; row++)
        {
            int y = 30 + 60 * row;
            // A box, which is no letter, stands where the third row begins.
            if (row == 2)
                page.Fill(40, y - 5, 30, 30, 0).Fill(43, y - 2, 24, 24, 255);
            else
                page.Write(40, y, "CAB");
            page.Write(300, y, "BAC").Write(560, y, "CCA");
        }

        string[] rows = Read(page).Text.Split('\n');

        Assert.Equal(4, rows.Length);
        Assert.All(rows, row => Assert.EndsWith("BAC\tCCA", row));
    }

    [Fact]
    public void A_small_line_under_a_title_is_not_its_accents()
    {
        // 52 high and 24 high, as a subtitle often is.
        RectI[] title = [.. Enumerable.Range(0, 16).Select(i => new RectI(40 + 44 * i, 40, 38, 52))],
            subtitle = [.. Enumerable.Range(0, 11).Select(i => new RectI(40 + 20 * i, 118, 16, 24))],
            third = [.. Enumerable.Range(0, 9).Select(i => new RectI(40 + 14 * i, 150, 10, 16))];

        List<List<PageLine>> blocks = PageLayout.Find(
            [.. title, .. subtitle, .. third],
            24,
            new RectI(0, 0, 800, 300),
            true,
            false,
            TestContext.Current.CancellationToken
        );

        Assert.Equal([16, 11, 9], blocks.SelectMany(block => block).Select(line => line.Letters));
    }

    [Fact]
    public void An_empty_picture_has_no_text()
    {
        Assert.Empty(Read(new TinyPage(300, 200)).Blocks);
        Assert.Empty(Read(new TinyPage(1, 1, 0)).Blocks);
    }

    [Fact]
    public void Unsure_lines_are_left_out_unless_they_are_wanted()
    {
        TextRecognizer recognizer = TextRecognizer.Create(new TinyModel { Network = NoiseNetwork() }.ToArray());
        TinyPage page = new TinyPage(200, TinyPage.LineHeight).Write(4, TinyPage.LineTop, "ABC CA");

        Assert.Empty(Read(recognizer, page, s_line).Blocks);
        Assert.NotEmpty(
            Read(recognizer, page, new TextRecognizerOptions { Layout = TextLayout.Line, MinimumConfidence = 0 }).Blocks
        );
    }

    [Fact]
    public void Too_many_pixels_are_refused()
    {
        using PixelBuffer picture = new TinyPage(101, 100).ToPicture();
        TextRecognizer recognizer = TextRecognizer.Create(new TinyModel().ToArray());

        Assert.Throws<ImageLimitExceededException>(() =>
            recognizer.Read(picture, new TextRecognizerOptions { MaxPixels = 10_000 }, TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public void Reading_can_be_ended()
    {
        using PixelBuffer picture = new TinyPage(300, 100).Write(20, 20, "CABC").ToPicture();
        using var source = new CancellationTokenSource();
        source.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            TextRecognizer.Create(new TinyModel().ToArray()).Read(picture, null, source.Token)
        );
    }

    [Fact]
    public void Colours_and_transparent_pixels_become_grey()
    {
        using PixelBuffer grey = new TinyPage(200, TinyPage.LineHeight).Write(4, TinyPage.LineTop, "ABC").ToPicture();
        using PixelBuffer picture = PixelBuffer.Allocate(200, TinyPage.LineHeight, PixelFormat.Rgba8);
        for (int y = 0; y < TinyPage.LineHeight; y++)
        {
            ReadOnlySpan<byte> row = grey.GetRow(0, y);
            Span<byte> target = picture.GetRow(0, y);
            // Red ink on nothing.
            for (int x = 0; x < 200; x++)
                (target[4 * x], target[4 * x + 3]) = row[x] == 0 ? ((byte)200, (byte)255) : ((byte)0, (byte)0);
        }

        Assert.Equal("ABC", Read(TextRecognizer.Create(new TinyModel().ToArray()), picture, s_line).Text);
    }

    // It gives each label about the same likelihood.
    private static byte[] NoiseNetwork()
    {
        var weights = new double[TinyModel.NullLabel + 1][];
        for (int i = 0; i < weights.Length; i++)
        {
            weights[i] = new double[TinyModel.Height + 1];
            weights[i][3] = 0.01 * i;
        }

        return TinyModel.Layers.Series(
            TinyModel.Layers.Input(TinyModel.Height),
            TinyModel.Layers.Block("Reconfig", 1, 1, TinyModel.Height),
            TinyModel.Layers.FullyConnected("Softmax", weights, true)
        );
    }

    private static RecognizedPage Read(TinyPage page) => Read(TextRecognizer.Create(new TinyModel().ToArray()), page, null);

    private static RecognizedPage Read(TextRecognizer recognizer, TinyPage page, TextRecognizerOptions? options)
    {
        using PixelBuffer picture = page.ToPicture();
        return Read(recognizer, picture, options);
    }

    private static RecognizedPage Read(TextRecognizer recognizer, PixelBuffer picture, TextRecognizerOptions? options) =>
        recognizer.Read(picture, options, TestContext.Current.CancellationToken);
}

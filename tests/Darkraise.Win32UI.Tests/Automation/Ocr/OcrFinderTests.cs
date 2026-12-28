using System.Text.RegularExpressions;
using Darkraise.Win32UI.Automation.Ocr;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Tests.Automation.Ocr;

// What was read comes from a script here: every letter is 10 wide and 20 high, and lines are 30 apart.
public sealed class OcrFinderTests
{
    private static readonly ImageData Picture = new(new uint[100 * 100], 100, 100);

    private sealed class ScriptedEngine(Func<double, OcrWord[]> read, params double[] scales) : IOcrEngine
    {
        public List<double> Scales { get; } = [];

        public OcrWord[] Recognize(ImageData image, double scale, CancellationToken cancellationToken)
        {
            Scales.Add(scale);
            return read(scale);
        }

        public IReadOnlyList<double> AutomaticScales(int width, int height) => scales;
    }

    private static OcrWord[] Line(int x, int y, string text, string separator = "\r\n")
    {
        var words = new List<OcrWord>();
        foreach (var word in text.Split(' '))
        {
            var rect = AutoRect.FromXYWH(x, y, word.Length * 10, 20);
            words.Add(new OcrWord(words.Count == 0 ? separator : " ", word, rect, 1));
            x += (word.Length + 1) * 10;
        }
        return [.. words];
    }

    // The pieces of a line with nothing between them; one that begins with a line break stands below.
    private static OcrWord[] Pieces(params string[] pieces)
    {
        var words = new List<OcrWord>();
        var (x, y) = (0, 0);
        foreach (var piece in pieces)
        {
            var text = piece.TrimStart('\n');
            if (text != piece)
                (x, y) = (0, y + 30);
            words.Add(new OcrWord(text == piece ? "" : "\r\n", text, AutoRect.FromXYWH(x, y, text.Length * 10, 20), 1));
            x += text.Length * 10;
        }
        return [.. words];
    }

    private static OcrWord[] Page(params string[] lines) =>
        [.. lines.SelectMany((line, i) => Line(0, i * 30, line, i == 0 ? "" : "\r\n"))];

    private static ScriptedEngine Reads(params string[] lines) => new(_ => Page(lines), 1);

    private static AutoRect? RectOf(IOcrEngine engine, OcrText text, int skip = 0) =>
        OcrFinder.Find(Picture, text, engine, skip: skip)?.Rect;

    [Fact]
    public void Find_ReturnsThePlaceOfTheWordsThatMatch_NotOfEverythingRead()
    {
        var found = OcrFinder.Find(
            Picture,
            "Visitor Name",
            Reads("Enter your", "new Visitor Name here"),
            screenOrigin: new AutoPoint(1000, 500)
        );

        Assert.NotNull(found);
        Assert.Equal(AutoRect.FromXYWH(40, 30, 120, 20), found.Rect);
        Assert.Equal(AutoRect.FromXYWH(1040, 530, 120, 20), found.ScreenRect);
        Assert.Equal("Visitor Name", found.Text);
        Assert.Equal(["Visitor", "Name"], found.Words.Select(w => w.Text));
    }

    [Theory]
    [InlineData("OK", "0K")]
    [InlineData("OK Cancel", "0K cancel")]
    [InlineData("Log-In Bonus", "Log-ln Bonus")]
    [InlineData("Skip", "SKIP")]
    [InlineData("100", "IOO")]
    [InlineData("Bill", "Bi11")]
    [InlineData("Item", "|tem")]
    [InlineData("Country/Region", "Country/ Region")]
    [InlineData("Lv. 7", "Lv.7")]
    public void Find_TakesLookAlikesCaseAndSpacesAsEqual(string wanted, string read)
    {
        Assert.NotNull(RectOf(Reads("first " + read + " last"), wanted));
        Assert.Null(RectOf(Reads("first " + read + " last"), new OcrText(wanted) { Exact = true }));
    }

    [Theory]
    [InlineData("Mail", "Mall")]
    [InlineData("Fail", "Fall")]
    [InlineData("log-in bonus", "Log-ln Bonus")]
    [InlineData("Lost", "Iost")]
    [InlineData("Dog", "D0t")]
    public void Find_KeepsOtherLettersApart(string wanted, string read) => Assert.Null(RectOf(Reads(read), wanted));

    // The end of one word and the start of the next are not the text, and the button with it stands below.
    [Theory]
    [InlineData("OK", "0K", "Go Kart Racing")]
    [InlineData("OK", "0K", "Auto Kick")]
    [InlineData("OK", "0K", "Hello King")]
    [InlineData("OK", "0K", "Photo", "Keep")]
    [InlineData("OK", "0K", "Go K")]
    [InlineData("OK", "0K", "O Kart")]
    [InlineData("Log-In", "Log-ln", "Catalog- Inn")]
    public void Find_DoesNotPutTheTextTogetherFromPartsOfTwoWords(string wanted, string button, params string[] above)
    {
        var place = AutoRect.FromXYWH(0, above.Length * 30, button.Length * 10, 20);
        Assert.Equal(place, RectOf(Reads([.. above, button]), wanted));
        Assert.Single(OcrFinder.FindAll(Picture, wanted, Reads([.. above, button])));
        Assert.Null(RectOf(Reads(above), wanted));
    }

    [Theory]
    [InlineData("View", "Vi ew", 0, 50)]
    [InlineData("Country/Region", "Your Country/ Region: here", 50, 160)]
    [InlineData("Blue Door", "Blue Doors", 0, 100)]
    [InlineData("to go", "Auto golf", 0, 90)]
    public void Find_TakesASpaceThatWasReadIntoAWord_AndOneThatIsWanted(string wanted, string read, int x, int width) =>
        Assert.Equal(AutoRect.FromXYWH(x, 0, width, 20), RectOf(Reads(read), wanted));

    [Fact]
    public void Find_InALanguageWithoutSpaces_FindsPartsOfALine()
    {
        OcrWord[] words = [.. "abcd".Select((c, i) => new OcrWord("", $"{c}", AutoRect.FromXYWH(i * 10, 0, 10, 20), 1))];
        var engine = new ScriptedEngine(_ => words, 1);
        Assert.Equal(AutoRect.FromXYWH(10, 0, 20, 20), RectOf(engine, "bc"));
        Assert.Equal(AutoRect.FromXYWH(10, 0, 20, 20), RectOf(engine, new OcrText("bc") { Exact = true }));
    }

    // Tesseract cuts Chinese and Japanese anywhere, so a text may begin and end inside a piece.
    [Theory]
    [InlineData("ログ|イン|ボー|ナス|を|受け|取る", "受け取", 9, 4)]
    [InlineData("ログ|イン|ボー|ナス", "グイン", 0, 4)]
    [InlineData("前の|画面|に|戻る", "画面に戻", 2, 5)]
    [InlineData("设置|界面", "置界", 0, 4)]
    [InlineData("ゲー|ムを始|める", "始める", 2, 5)]
    [InlineData("第1|0話", "第10", 0, 4)]
    public void Find_InALanguageWithoutSpaces_RunsOverThePiecesItWasReadIn(string read, string wanted, int first, int letters)
    {
        var engine = new ScriptedEngine(_ => Pieces(read.Split('|')), 1);
        var place = AutoRect.FromXYWH(first * 10, 0, letters * 10, 20);
        Assert.Equal(place, RectOf(engine, wanted));
        Assert.Equal(place, RectOf(engine, new OcrText(wanted) { Exact = true }));
    }

    // Nothing stands between the words of another script either, but there it is a space that was not told.
    [Theory]
    [InlineData("OK", "Go|Kart")]
    [InlineData("oK", "Go|Kart")]
    [InlineData("定画", "設定|\n画面")]
    public void Find_InALanguageWithoutSpaces_KeepsOtherWordsAndLinesApart(string wanted, string read)
    {
        var engine = new ScriptedEngine(_ => Pieces(read.Split('|')), 1);
        Assert.Null(RectOf(engine, wanted));
        Assert.Null(RectOf(engine, new OcrText(wanted) { Exact = true }));
    }

    [Fact]
    public void Find_Exact_ComparesLettersCaseAndSpaces()
    {
        var engine = Reads("Exchange Gear", "gear");
        Assert.Equal(AutoRect.FromXYWH(0, 30, 40, 20), RectOf(engine, new OcrText("gear") { Exact = true }));
        Assert.NotNull(RectOf(engine, new OcrText("Exchange Gear") { Exact = true }));
        Assert.Null(RectOf(engine, new OcrText("ExchangeGear") { Exact = true }));
    }

    [Fact]
    public void Find_WholeWords_NeedsNoLetterBesideTheText()
    {
        static OcrText Whole(string text, bool exact = false) => new(text) { Mode = OcrMatchMode.WholeWords, Exact = exact };

        var engine = Reads("Confirmation Confirm! (0K) Lv.7");
        Assert.Equal(AutoRect.FromXYWH(130, 0, 80, 20), RectOf(engine, Whole("Confirm")));
        Assert.Equal(AutoRect.FromXYWH(130, 0, 80, 20), RectOf(engine, Whole("Confirm", exact: true)));
        Assert.Equal(AutoRect.FromXYWH(0, 0, 120, 20), RectOf(engine, "Confirm"));
        Assert.NotNull(RectOf(engine, Whole("OK")));
        Assert.NotNull(RectOf(engine, Whole("7")));
        Assert.Null(RectOf(Reads("Look OKs"), Whole("OK")));
        Assert.Null(RectOf(Reads("Go kart"), Whole("ok")));
        Assert.NotNull(RectOf(Reads("Goes ok"), Whole("ok")));
    }

    [Fact]
    public void Find_WholeWords_LooksOnAfterAHitInsideAWord() =>
        Assert.Equal(
            AutoRect.FromXYWH(50, 0, 30, 20),
            RectOf(Reads("aaaa aaa"), new OcrText("aaa") { Mode = OcrMatchMode.WholeWords })
        );

    [Fact]
    public void Find_Regex_RunsOverTheTextAsItWasRead()
    {
        static OcrText Pattern(string text) => new(text) { Mode = OcrMatchMode.Regex };

        var engine = Reads("HP 356/400", "Total: 12 left");
        Assert.Equal(AutoRect.FromXYWH(30, 0, 70, 20), RectOf(engine, Pattern(@"\d+/\d+")));
        Assert.Equal(AutoRect.FromXYWH(0, 30, 90, 20), RectOf(engine, Pattern(@"Total: \d+")));
        Assert.Null(RectOf(engine, Pattern(@"total: \d+")));
        Assert.NotNull(RectOf(engine, Pattern(@"400 Total")));
        Assert.Null(RectOf(engine, Pattern("x*")));
        Assert.ThrowsAny<ArgumentException>(() => RectOf(engine, Pattern("(")));
    }

    [Fact]
    public void Find_Regex_IsStoppedByItsTimeLimit() =>
        Assert.Throws<RegexMatchTimeoutException>(() =>
            RectOf(Reads(new string('a', 40) + "!"), new OcrText("^(a+)+$") { Mode = OcrMatchMode.Regex })
        );

    [Fact]
    public void Find_Skip_CountsInReadingOrder_WhateverOrderTheEngineReadsIn()
    {
        // Windows answers with the three labels first, then the three buttons beside them, here from the bottom up.
        OcrWord[] words =
        [
            .. Line(0, 0, "One", ""),
            .. Line(0, 30, "Two"),
            .. Line(0, 60, "Three"),
            .. Line(200, 62, "View"),
            .. Line(200, 28, "View"),
            .. Line(202, 0, "View"),
            .. Line(100, 3, "View"),
        ];
        var engine = new ScriptedEngine(_ => words, 1);

        Assert.Equal(new AutoPoint(100, 3), RectOf(engine, "View")?.Location);
        Assert.Equal(new AutoPoint(202, 0), RectOf(engine, "View", 1)?.Location);
        Assert.Equal(new AutoPoint(200, 28), RectOf(engine, "View", 2)?.Location);
        Assert.Equal(new AutoPoint(200, 62), RectOf(engine, "View", 3)?.Location);
        Assert.Null(RectOf(engine, "View", 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => RectOf(engine, "View", -1));
    }

    [Fact]
    public void FindAll_ReturnsEveryMatchOnItsOwn()
    {
        var found = OcrFinder.FindAll(Picture, new OcrText("View", "Look"), Reads("View Look", "View"));
        Assert.Equal(
            [AutoRect.FromXYWH(0, 0, 40, 20), AutoRect.FromXYWH(50, 0, 40, 20), AutoRect.FromXYWH(0, 30, 40, 20)],
            found.Select(f => f.Rect)
        );
        Assert.Empty(OcrFinder.FindAll(Picture, "Nothing", Reads("View")));
    }

    [Fact]
    public void FindAll_SpellingsOfOnePlace_CountOnce() =>
        Assert.Single(OcrFinder.FindAll(Picture, new OcrText("Log-In", "Log-In Bonus", "Bonus"), Reads("Log-ln Bonus")));

    [Fact]
    public void Find_AcrossALineBreak_ReturnsThePartWhereTheTextStarts()
    {
        var found = OcrFinder.Find(Picture, "to the previous screen", Reads("Touch to go to the", "previous screen"));
        Assert.NotNull(found);
        Assert.Equal(AutoRect.FromXYWH(120, 0, 60, 20), found.Rect);
        Assert.Equal("to the\r\nprevious screen", found.Text);
        Assert.Equal(4, found.Words.Length);
    }

    [Fact]
    public void Find_TriesTheEnginesOtherScales_UntilTheTextIsFound()
    {
        var engine = new ScriptedEngine(scale => scale == 3 ? Page("Skip Skip") : Page("Skip"), 2, 1, 3);
        Assert.NotNull(RectOf(engine, "Skip"));
        Assert.Equal([2], engine.Scales);

        engine.Scales.Clear();
        Assert.NotNull(RectOf(engine, "Skip", skip: 1));
        Assert.Equal([2, 1, 3], engine.Scales);

        engine.Scales.Clear();
        Assert.Null(OcrFinder.Find(Picture, "Skip", engine, scale: 1.5, skip: 1));
        Assert.Equal([1.5], engine.Scales);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Find_AnEmptyText_IsRefusedBeforeTheEngineRuns(string text)
    {
        var engine = Reads("anything");
        Assert.Throws<ArgumentException>(() => RectOf(engine, text));
        Assert.Throws<ArgumentException>(() => RectOf(engine, new OcrText("View", text)));
        Assert.Empty(engine.Scales);
    }

    [Fact]
    public void Find_WhatTheEngineCannotDo_ReachesTheCaller()
    {
        var engine = new ScriptedEngine(_ => throw new Win32UI.Automation.AutomationException("no language"), 1);
        var error = Assert.Throws<Win32UI.Automation.AutomationException>(() => RectOf(engine, "View"));
        Assert.Equal("no language", error.Message);
    }

    [Fact]
    public void Wait_ReadsAPictureAgainOnlyWhenItChanged()
    {
        var other = new ImageData([.. Enumerable.Repeat(1u, 100 * 100)], 100, 100);
        var reads = 0;
        var engine = new ScriptedEngine(_ => ++reads == 2 ? Page("Skip") : Page("Loading"), 1);
        var captures = 0;

        var found = OcrFinder.WaitFor(
            10,
            () => (++captures <= 4 ? new ImageData(new uint[100 * 100], 100, 100) : other, new AutoPoint(7, 9)),
            "Skip",
            engine,
            0,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(AutoRect.FromXYWH(7, 9, 40, 20), found?.ScreenRect);
        Assert.Equal((5, 2), (captures, reads));
    }
}

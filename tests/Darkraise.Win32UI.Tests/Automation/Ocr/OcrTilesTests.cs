using Darkraise.Win32UI.Automation.Ocr;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Tests.Automation.Ocr;

// The words of an imagined page, read by a reader that sees of each region what lies in it. Like Windows it
// leaves out a letter that the region's side cuts, and the rectangle goes around the letters that are left.
public sealed class OcrTilesTests
{
    private const int Letter = 10;

    private static readonly OcrTiles.Word Gear = Word("Gear", 300, 100);

    private static OcrTiles.Word Word(string text, int x, int y, int height = 20, int letter = 0) =>
        new(text, AutoRect.FromXYWH(x, y, text.Length * (letter == 0 ? height / 2 : letter), height));

    private static OcrTiles.Reader Over(List<double> scales, params OcrTiles.Word[] page) =>
        parts =>
        {
            scales.AddRange(parts.Select(p => p.Scale));
            return
            [
                .. parts.Select(p =>
                    page.Where(w => w.Rect.IntersectsWith(p.Region))
                        .Select(w => Seen(w, p.Region))
                        .Where(w => w.Text != "")
                        .ToList()
                ),
            ];
        };

    private static OcrTiles.Word Seen(OcrTiles.Word word, AutoRect region)
    {
        var letter = word.Rect.Width / word.Text.Length;
        var first = Math.Max(0, (region.Left - word.Rect.Left + letter - 1) / letter);
        var last = Math.Min(word.Text.Length, (region.Right - word.Rect.Left) / letter);
        return new OcrTiles.Word(
            word.Text[first..Math.Max(first, last)],
            new AutoRect(
                word.Rect.Left + first * letter,
                Math.Max(word.Rect.Top, region.Top),
                word.Rect.Left + last * letter,
                Math.Min(word.Rect.Bottom, region.Bottom)
            )
        );
    }

    private static string[] Lines(int width, int height, double scale, List<double> scales, params OcrTiles.Word[] page)
    {
        var tiles = OcrTiles.Split(width, height, scale);
        var lines = OcrTiles.Read(width, height, scale, tiles, Over(scales, page));
        return [.. lines.Select(l => string.Join(' ', l.Select(w => w.Text)))];
    }

    // A full HD picture at scale 2, with what each tile shows and what the whole picture does.
    private static string[] LinesOfFullHd(Func<AutoRect, OcrTiles.Word[]> tile, OcrTiles.Word[] whole)
    {
        var tiles = OcrTiles.Split(1920, 1080, 2);
        var lines = OcrTiles.Read(1920, 1080, 2, tiles, parts => [.. parts.Select(p => p.Scale == 2 ? tile(p.Region) : whole)]);
        return [.. lines.Select(l => string.Join(' ', l.Select(w => w.Text)))];
    }

    // The same, when only the first tile shows something, and the whole picture reads it as one word.
    private static string[] LinesOfFullHd(OcrTiles.Word[] tile, OcrTiles.Word whole) =>
        LinesOfFullHd(t => t is { Left: 0, Top: 0 } ? tile : [], [whole]);

    [Theory]
    [InlineData(1920, 1080, 1, 1)]
    [InlineData(2560, 1440, 1, 1)]
    [InlineData(1920, 1080, 2, 4)]
    [InlineData(3840, 2160, 1, 4)]
    [InlineData(1440, 2560, 1, 2)]
    [InlineData(5120, 2880, 1, 9)]
    [InlineData(30000, 40, 1, 15)]
    public void Split_CoversThePictureWithTilesWindowsReadsWell(int width, int height, double scale, int count)
    {
        var tiles = OcrTiles.Split(width, height, scale);
        Assert.Equal(count, tiles.Length);
        Assert.All(tiles, t => Assert.True(t.Width * scale <= 2562 && t.Height * scale <= 1442, t.ToString()));
        Assert.Equal((0, 0), (tiles[0].Left, tiles[0].Top));
        Assert.Equal((width, height), (tiles[^1].Right, tiles[^1].Bottom));
        foreach (var (left, right) in tiles.Zip(tiles.Skip(1)).Where(p => p.First.Top == p.Second.Top))
            Assert.InRange((left.Right - right.Left) * scale, 479, 486);
    }

    [Fact]
    public void Read_JoinsALineThatRunsThroughSeveralTiles()
    {
        var x = 1000;
        var page = new List<OcrTiles.Word>();
        foreach (var text in "Touch the screen to go to the previous screen or wait for the next battle to begin".Split(' '))
        {
            page.Add(Word(text, x, 1070));
            x += (text.Length + 1) * Letter;
        }
        List<double> scales = [];
        Assert.Equal([string.Join(' ', page.Select(w => w.Text))], Lines(3840, 2160, 1, scales, [.. page]));
        Assert.Equal([1, 1, 1, 1, 2.0 / 3], scales);
    }

    [Fact]
    public void Read_EveryPlaceAcrossTheBorders_KeepsTheWordOnceAndWhole()
    {
        for (var x = 1600; x < 2200; x += 7)
        for (var y = 900; y < 1260; y += 37)
            Assert.Equal(["Exchange"], Lines(3840, 2160, 1, [], Word("Exchange", x, y)));
    }

    [Fact]
    public void Read_AWordNoTileHolds_ComesFromTheWholePictureMadeSmaller()
    {
        List<double> scales = [];
        Assert.Equal(
            ["Moonwomen", "Start"],
            Lines(3840, 2160, 1, scales, Word("Moonwomen", 1000, 900, height: 300), Word("Start", 1800, 1900))
        );
        Assert.Equal([1, 1, 1, 1, 2.0 / 3], scales);
    }

    // The overlap is 240 pixels wide here, and stands in the middle of the screen as titles do.
    [Theory]
    [InlineData("Moonwomen", 32)]
    [InlineData("Moonwomen", 54)]
    [InlineData("VICTORY", 45)]
    [InlineData("VICTORY", 70)]
    public void Read_AWordALittleWiderThanTheOverlap_KeepsItsFirstAndLastLetters(string text, int height)
    {
        for (var letter = 240 / text.Length; letter <= 320 / text.Length + 1; letter += 2)
        for (var x = 700; x < 1000; x++)
        {
            var lines = Lines(1920, 1080, 2, [], Word("Gear", 300, 400), Word(text, x, 400, height, letter));
            Assert.True(
                lines is ["Gear", var read] && read == text,
                $"{letter} wide letters at {x}: {string.Join(" | ", lines)}"
            );
        }
    }

    // Of large letters near a side Windows often reads nothing at all.
    [Theory]
    [InlineData("VICTORY", 420, 474, 930, 168)]
    [InlineData("OK", 888, 456, 324, 174)]
    [InlineData("OVER", 900, 336, 394, 126)]
    public void Read_ATitleOfWhichNoTileReadsAnything_ComesFromTheWholePicture(string title, int x, int y, int width, int height)
    {
        var word = new OcrTiles.Word(title, AutoRect.FromXYWH(x, y, width, height));
        Assert.Equal(["Gear", title], LinesOfFullHd(tile => tile.Top == 0 && tile.Left == 0 ? [Gear] : [], [Gear, word]));
    }

    [Fact]
    public void Read_ATitleOfWhichOneTileReadsAPart_ComesFromTheWholePicture() =>
        Assert.Equal(
            ["Gear", "VICTORY"],
            LinesOfFullHd(
                tile => tile.Top == 0 && tile.Left == 0 ? [Gear, new("VICT", AutoRect.FromXYWH(420, 300, 500, 168))] : [],
                [Gear, new("VICTORY", AutoRect.FromXYWH(420, 300, 930, 168))]
            )
        );

    [Fact]
    public void Read_WordsTheTilesReadApart_StayApart() =>
        Assert.Equal(
            ["Exchange Gear"],
            LinesOfFullHd(
                tile =>
                    tile.Top > 0 ? []
                    : tile.Left == 0 ? [Word("Exchange", 780, 300, 40)]
                    : [Word("Gear", 980, 300, 40)],
                [new("ExchangeGear", AutoRect.FromXYWH(780, 300, 280, 40))]
            )
        );

    [Fact]
    public void Read_AWordTheWholePictureDoesNotShow_StaysAsATileReadIt()
    {
        var word = Word("Moonwomen", 835, 400, 32, 28);
        Assert.Equal(["oonwomen"], LinesOfFullHd(tile => word.Rect.IntersectsWith(tile) ? [Seen(word, tile)] : [], []));
    }

    // The second tile that holds it, and the whole picture made smaller, can miss a small word.
    [Fact]
    public void Read_AWordOnlyOneTileShowsAndCloseToItsEdge_Stays() =>
        Assert.Equal(["Skip"], LinesOfFullHd(tile => tile is { Left: 0, Top: 0 } ? [Word("Skip", 1022, 100, 20, 14)] : [], []));

    [Fact]
    public void Read_TwoTilesThatEachShowAPart_KeepTheLongerOnce()
    {
        var word = Word("VICTORY", 720, 300, 40, 70);
        Assert.Equal(["VICTO"], LinesOfFullHd(tile => word.Rect.IntersectsWith(tile) ? [Seen(word, tile)] : [], []));
    }

    // "Lv. 12" stands between the letters of the title, as the label of a badge does.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Read_ASmallLabelInsideATitlesRectangle_HidesNeither(bool tilesReadTheTitle)
    {
        OcrTiles.Word[] title =
        [
            new("LEVEL", AutoRect.FromXYWH(438, 468, 588, 168)),
            new("UP", AutoRect.FromXYWH(1090, 468, 200, 168)),
        ];
        OcrTiles.Word[] label = [Word("Lv.", 520, 530, 28), Word("12", 570, 530, 28)];
        Assert.Equal(
            ["LEVEL UP", "Lv. 12"],
            tilesReadTheTitle
                ? Lines(3840, 2160, 1, [], [.. title, .. label])
                : LinesOfFullHd(tile => tile is { Left: 0, Top: 490 } ? label : [], title)
        );
    }

    // Taken for tilted, a word gets a rectangle that is higher than the word.
    [Fact]
    public void Read_TwoReadingsWithRectanglesOfDifferentHeight_AreOneWord() =>
        Assert.Equal(
            ["Received"],
            LinesOfFullHd(
                tile => tile is { Left: 0, Top: 0 } ? [new("Received", AutoRect.FromXYWH(300, 300, 130, 18))] : [],
                [new("Received", AutoRect.FromXYWH(298, 285, 136, 54))]
            )
        );

    [Fact]
    public void Read_ATitleOfWhichATileReadsALetterHereAndThere_ComesFromTheWholePicture() =>
        Assert.Equal(
            ["GAME OVER"],
            LinesOfFullHd(
                tile =>
                    tile is { Left: 0, Top: 0 }
                        ?
                        [
                            new("A", AutoRect.FromXYWH(170, 300, 60, 68)),
                            new("E", AutoRect.FromXYWH(310, 300, 45, 68)),
                            new("OVER", AutoRect.FromXYWH(400, 300, 250, 68)),
                        ]
                        : [],
                [new("GAME", AutoRect.FromXYWH(100, 300, 259, 68)), new("OVER", AutoRect.FromXYWH(400, 300, 250, 68))]
            )
        );

    // Made smaller, a picture is read worse, and what lies behind a text passes for a part of it.
    [Theory]
    [InlineData("VICTORV", 60, 640)]
    [InlineData("VICTORY-.", 60, 700)]
    [InlineData("wwrnmwwrnmw", 20, 800)]
    [InlineData("TORY", 260, 300)]
    public void Read_AWordTheWholePictureShowsOtherwise_StaysAsATileReadIt(string whole, int x, int width) =>
        Assert.Equal(
            ["VICTORY"],
            LinesOfFullHd(
                tile => tile is { Left: 0, Top: 490 } ? [new("VICTORY", AutoRect.FromXYWH(60, 555, 500, 100))] : [],
                [new(whole, AutoRect.FromXYWH(x, 550, width, 110))]
            )
        );

    // An icon beside a text, or a slash in it, is a mark to a tile and a letter or a digit to the smaller picture.
    [Theory]
    [InlineData("@ 1000", "01000")]
    [InlineData("51/153+", "51/1530")]
    [InlineData("1/177", "11177")]
    [InlineData("/ 37/143", "137/143")]
    [InlineData("4%", "40/0")]
    [InlineData("> Exchange", "YExchange")]
    [InlineData("|", "1")]
    public void Read_AMarkTheWholePictureTakesForALetter_StaysAMark(string line, string whole)
    {
        var x = 300;
        var tile = new List<OcrTiles.Word>();
        foreach (var text in line.Split(' '))
        {
            tile.Add(Word(text, x, 300));
            x += (text.Length + 1) * Letter;
        }
        Assert.Equal([line], LinesOfFullHd([.. tile], new(whole, AutoRect.FromXYWH(300, 300, line.Length * Letter, 20))));
    }

    // What the tiles did not see beside a number is a digit when it has the room of one, and an icon when it has more. The last
    // is near the limit: beside a narrow "1" another digit is wide.
    [Theory]
    [InlineData("1000", 230, 290, "01000", 205, 290, "1000")]
    [InlineData("12/60", 230, 305, "12/600", 230, 330, "12/60")]
    [InlineData("16:15", 230, 305, "16:15A", 230, 330, "16:15")]
    [InlineData("000", 245, 290, "1000", 230, 290, "1000")]
    [InlineData("60", 275, 305, "12/60", 230, 305, "12/60")]
    [InlineData("1", 252, 262, "21", 230, 262, "21")]
    public void Read_ANumberTheWholePictureShowsLonger_TakesWhatHasTheRoomOfADigit(
        string tile,
        int left,
        int right,
        string whole,
        int wholeLeft,
        int wholeRight,
        string expected
    ) =>
        Assert.Equal(
            [expected],
            LinesOfFullHd([new(tile, new(left, 100, right, 120))], new(whole, new(wholeLeft, 100, wholeRight, 120)))
        );

    // Letters are not equally wide, so their room says nothing.
    [Fact]
    public void Read_AWordOfWhichTheTileMissesAWideLetter_ComesFromTheWholePicture() =>
        Assert.Equal(["Main"], LinesOfFullHd([new("ain", new(342, 100, 524, 200))], new("Main", new(231, 100, 524, 200))));

    // A tile's edge can leave the end of one word so close to the next that Windows reads one word.
    [Fact]
    public void Read_AWordWithTheEndOfItsNeighbour_ReplacesNeither() =>
        Assert.Equal(
            ["Power event"],
            LinesOfFullHd(
                tile => tile is { Left: 0, Top: 0 } ? [Word("Power", 300, 300), Word("event", 355, 300)] : [],
                [new("erevent", AutoRect.FromXYWH(335, 300, 70, 20))]
            )
        );

    // The part of a letter that a tile's edge leaves would part the words beside it, and a search for both would fail.
    [Fact]
    public void Read_ASingleLetterAtATilesEdge_IsLeftOut() =>
        Assert.Equal(
            ["Mamma Mia"],
            LinesOfFullHd(
                tile => tile is { Left: 0, Top: 0 } ? [Word("v", 1062, 300, 30)] : [],
                [Word("Mamma", 980, 300, 30), Word("Mia", 1090, 300, 30)]
            )
        );

    [Fact]
    public void Read_WordsFarApartInARow_AreLinesOfTheirOwn() =>
        Assert.Equal(
            ["Type Gear", "View"],
            Lines(3840, 2160, 1, [], Word("Type", 100, 100), Word("Gear", 150, 100), Word("View", 260, 100))
        );

    [Fact]
    public void Read_KeepsAParagraphTogether_BesideAnother() =>
        Assert.Equal(
            ["Touch the", "screen", "News", "Shop"],
            Lines(
                3840,
                2160,
                1,
                [],
                Word("News", 900, 102),
                Word("screen", 100, 130),
                Word("Touch", 100, 100),
                Word("the", 160, 100),
                Word("Shop", 900, 132)
            )
        );
}

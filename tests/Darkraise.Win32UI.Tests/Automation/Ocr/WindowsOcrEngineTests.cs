using System.Diagnostics;
using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Ocr;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Tests.Automation.Ocr;

// Windows' own recognition on pictures drawn in memory.
public sealed class WindowsOcrEngineTests
{
    public static TheoryData<int, bool> SizesAndColors => new MatrixTheoryData<int, bool>([14, 18, 24, 32, 48], [false, true]);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    internal static WindowsOcrEngine English()
    {
        Assert.SkipUnless(
            WindowsOcrEngine.InstalledLanguages.Any(l => l.Tag.StartsWith("en", StringComparison.OrdinalIgnoreCase)),
            "This Windows has no text recognition for English."
        );
        return new WindowsOcrEngine("en-US");
    }

    // The rectangle read goes around the ink, the one drawn around the line's full height.
    private static void AssertPlace(AutoRect drawn, OcrResult? found, int tolerance = 4)
    {
        Assert.NotNull(found);
        var rect = found.Rect;
        Assert.InRange(rect.Left, drawn.Left - tolerance, drawn.Left + tolerance);
        Assert.InRange(rect.Right, drawn.Right - tolerance, drawn.Right + tolerance);
        Assert.InRange(rect.Top, drawn.Top - tolerance, drawn.Bottom);
        Assert.InRange(rect.Bottom, rect.Top + 1, drawn.Bottom + tolerance);
    }

    [Theory]
    [MemberData(nameof(SizesAndColors))]
    public void AText_IsReadAndLocated(int size, bool dark)
    {
        var engine = English();
        using var picture = new DrawnText(900, 260, dark ? 0x202830u : 0xFFFFFFu);
        var color = dark ? 0xFFFFFFu : 0u;
        picture.Write("Enter your new", 30, 20, size, color);
        var place = picture.Write("Visitor Name", 200, 100, size, color);
        picture.Write("Register", 30, 180, size, color);
        var image = picture.ToImage();

        AssertPlace(place, OcrFinder.Find(image, "Visitor Name", engine, cancellationToken: Token));
        Assert.NotNull(OcrFinder.Find(image, "Register", engine, cancellationToken: Token));
        Assert.Null(OcrFinder.Find(image, "Blue Doors", engine, cancellationToken: Token));
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(40)]
    public void AnOkButton_IsFound(int size)
    {
        var engine = English();
        using var picture = new DrawnText(500, 200);
        var place = picture.Write("OK", 60, 60, size);
        picture.Write("Cancel", 260, 60, size);
        AssertPlace(place, OcrFinder.Find(picture.ToImage(), "OK", engine, cancellationToken: Token));
    }

    [Theory]
    [InlineData("Lantern", 18, 213, 35, 0)]
    [InlineData("Lantern", 18, 213, 35, 1)]
    [InlineData("Magician", 16, 213, 35, 1)]
    [InlineData("Trivial", 16, 99, 39, 1)]
    [InlineData("Skip", 14, 45, 22, 0)]
    public void APictureBelowWindowsSmallestSize_IsRead(string text, int size, int width, int height, double scale)
    {
        var engine = English();
        using var picture = new DrawnText(width, height, 0x203040);
        var place = picture.Write(text, 6, (height - size * 4 / 3) / 2, size, 0xFFFFFF, weight: 700);
        AssertPlace(place, OcrFinder.Find(picture.ToImage(), text, engine, scale, cancellationToken: Token));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.33)]
    [InlineData(2)]
    [InlineData(3)]
    public void EveryScale_AnswersInPixelsOfThePicture(double scale)
    {
        var engine = English();
        using var picture = new DrawnText(500, 120);
        var place = picture.Write("Exchange Gear", 90, 40, 24);
        var image = picture.ToImage();
        AssertPlace(place, OcrFinder.Find(image, "Exchange Gear", engine, scale, cancellationToken: Token));
        Assert.All(engine.Recognize(image, scale, Token), word => Assert.Equal(scale, word.Scale));
    }

    [Theory]
    [InlineData(300, 80, new double[] { 2, 1, 3 })]
    [InlineData(1920, 1080, new double[] { 2, 1, 3 })]
    [InlineData(2560, 1440, new[] { 1.5, 1, 2 })]
    [InlineData(3840, 2160, new double[] { 1, 2 })]
    [InlineData(7680, 2160, new double[] { 1 })]
    public void AutomaticScales_StartWithTheBestAndStayAffordable(int width, int height, double[] scales) =>
        Assert.Equal(scales, new WindowsOcrEngine().AutomaticScales(width, height));

    // Read whole, a picture of this size with few words comes back empty or as rubbish.
    [Theory]
    [InlineData(20, 1)]
    [InlineData(24, 1)]
    [InlineData(28, 1)]
    [InlineData(14, 0)]
    [InlineData(24, 0)]
    public void FewWordsOnAVeryLargePicture_AreFound(int size, double scale)
    {
        var engine = English();
        using var picture = new DrawnText(3840, 2160, 0x101820);
        (string Text, int X, int Y)[] labels =
        [
            ("Explore", 200, 150),
            ("Blue Doors", 3300, 300),
            // Across both borders between the tiles.
            ("Exchange Gear", 1920 - size * 3, 1080 - size),
            ("Received", 420, 1900),
            ("Register", 3500, 2050),
        ];
        var places = labels.Select(l => picture.Write(l.Text, l.X, l.Y, size, 0xFFFFFF)).ToArray();
        var image = picture.ToImage();
        Assert.All(
            labels.Zip(places),
            p => AssertPlace(p.Second, OcrFinder.Find(image, p.First.Text, engine, scale, cancellationToken: Token))
        );
        Assert.Single(OcrFinder.FindAll(image, "Exchange Gear", engine, scale, cancellationToken: Token));
    }

    [Fact]
    public void ATitleTooWideForOneTile_IsReadOnce()
    {
        var engine = English();
        using var picture = new DrawnText(3840, 2160, 0x101820);
        var title = picture.Write("Moonwomen", 900, 850, 400, 0xFFFFFF, weight: 700);
        var start = picture.Write("TAP TO START", 1650, 1900, 60, 0xFFFFFF);
        var image = picture.ToImage();

        AssertPlace(title, OcrFinder.Find(image, "Moonwomen", engine, 1, cancellationToken: Token), 40);
        AssertPlace(start, OcrFinder.Find(image, "TAP TO START", engine, 1, cancellationToken: Token), 6);
        Assert.Single(OcrFinder.FindAll(image, "Moonwomen", engine, 1, cancellationToken: Token));
    }

    [Theory]
    [InlineData("Moonwomen", 40, 835, 440)]
    [InlineData("VICTORY", 80, 791, 560)]
    public void ATitleInTheMiddleOfAFullHdScreen_IsReadWhole(string text, int size, int x, int y)
    {
        var engine = English();
        using var picture = new DrawnText(1920, 1080, 0x101820);
        picture.Write(text, x, y, size, 0xFFFFFF, weight: 700);
        Assert.Equal(text, OcrResult.FromWords(engine.Recognize(picture.ToImage(), 2, Token))?.Text);
    }

    // Of letters this large that the side of a tile cuts Windows reads nothing.
    [Theory]
    [InlineData("GAME OVER", 150, 420, 290)]
    [InlineData("VICTORY", 220, 420, 400)]
    [InlineData("VICTORY", 196, 402, 687)]
    public void ALargeTitleOnAFullHdScreen_IsReadWhole(string text, int size, int x, int y)
    {
        var engine = English();
        using var picture = new DrawnText(1920, 1080, 0x101820);
        var place = picture.Write(text, x, y, size, 0xFFFFFF, weight: 700);
        var image = picture.ToImage();
        Assert.Equal(text, OcrResult.FromWords(engine.Recognize(image, 0, Token))?.Text);
        AssertPlace(place, Assert.Single(OcrFinder.FindAll(image, text, engine, 2, cancellationToken: Token)), size / 5);
    }

    [Theory]
    [InlineData("Go Kart Racing")]
    [InlineData("Auto Kick")]
    [InlineData("Hello King")]
    public void AnOkButtonBelowOtherText_IsTheOneFound(string above)
    {
        var engine = English();
        using var picture = new DrawnText(640, 320);
        picture.Write(above, 40, 32, 20);
        var place = picture.Write("OK", 300, 200, 24);
        AssertPlace(place, OcrFinder.Find(picture.ToImage(), "OK", engine, cancellationToken: Token));
    }

    // With a few words Windows guesses the angle of the text, and answers in pixels of the picture it turned by it.
    [Fact]
    public void AWordFarFromTheCentreOfAnEmptyPicture_IsPlacedWhereItIs()
    {
        var engine = English();
        foreach (var size in new[] { 16, 24, 32 })
        {
            using var picture = new DrawnText(2160, 1180, 0x101820);
            picture.Write("Exchange Gear", 240 - size * 3, 100 - size, size, 0xFFFFFF);
            var place = picture.Write("Register", 1820, 1070, size, 0xFFFFFF);
            AssertPlace(place, OcrFinder.Find(picture.ToImage(), "Register", engine, 1, cancellationToken: Token));
        }
    }

    [Theory]
    [InlineData(60)]
    [InlineData(-60)]
    public void TiltedText_IsPlacedWhereItIs(int tenths)
    {
        var engine = English();
        using var picture = new DrawnText(1400, 700);
        for (var y = 200; y < 420; y += 60)
            picture.Write("Exchange the gear today or wait for the next battle", 80, y, 28, tilted: tenths);
        var drawn = picture.Write("Register", 1100, 560, 28, tilted: tenths);
        var (sin, cos) = Math.SinCos(tenths / 10.0 * Math.PI / 180);
        var middleX = drawn.Left + (drawn.Width * cos + drawn.Height * sin) / 2;
        var middleY = drawn.Top + (drawn.Height * cos - drawn.Width * sin) / 2;

        var found = OcrFinder.Find(picture.ToImage(), "Register", engine, 1, cancellationToken: Token);
        Assert.NotNull(found);
        Assert.InRange(found.Rect.Center.X, middleX - 10, middleX + 10);
        Assert.InRange(found.Rect.Center.Y, middleY - 10, middleY + 10);
    }

    [Fact]
    public void APictureWithoutAlpha_IsReadLikeAnother()
    {
        var engine = English();
        var image = DrawnText.Of("Register", 24, 300, 80, 20, 20, dark: true);
        var clear = new ImageData([.. image.Pixels.Select(p => p & 0xFFFFFF)], image.Width, image.Height);
        Assert.NotEmpty(engine.Recognize(clear, 1, Token));
        Assert.Equal(engine.Recognize(image, 1, Token), engine.Recognize(clear, 1, Token));
        Assert.Equal(engine.Recognize(image, 2, Token), engine.Recognize(clear, 2, Token));
    }

    [Fact]
    public void LinesAndWords_AreSeparated()
    {
        var engine = English();
        using var picture = new DrawnText(700, 220);
        picture.Write("Special Bonus", 30, 30, 28);
        picture.Write("Received today", 30, 120, 28);
        var words = engine.Recognize(picture.ToImage(), 0, Token);
        Assert.Equal(["", " ", "\r\n", " "], words.Select(w => w.Separator));
        Assert.Equal("Special Bonus\r\nReceived today", OcrResult.FromWords(words)?.Text);
    }

    [Theory]
    [InlineData("ja", "ab\r\nab")]
    [InlineData("zh-Hans-CN", "ab\r\nab")]
    [InlineData("en-US", "a b\r\na b")]
    public void ALanguageWrittenWithoutSpaces_GetsNone(string language, string text)
    {
        OcrTiles.Word[] line = [new("a", new AutoRect(0, 0, 9, 9)), new("b", new AutoRect(10, 0, 19, 9))];
        Assert.Equal(text, OcrResult.FromWords(OcrWord.Join([line, line], 1, WindowsOcrEngine.SpaceOf(language)))?.Text);
    }

    [Fact]
    public void APictureWithoutText_HoldsNoWords() =>
        Assert.Empty(English().Recognize(new ImageData(new uint[300 * 200], 300, 200), 0, Token));

    [Fact]
    public void APictureWithoutPixels_IsRefusedWithTheReason()
    {
        var error = Assert.Throws<AutomationException>(() => English().Recognize(ImageData.Empty, 0, Token));
        Assert.Contains("empty", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(50)]
    public void AScaleThatMakesNoSense_IsRefused(double scale) =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new WindowsOcrEngine().Recognize(new ImageData(new uint[4], 2, 2), scale, Token)
        );

    [Fact]
    public void TheUsersLanguagesAndARelatedTag_AreTaken()
    {
        English();
        var image = DrawnText.Of("Register", 24, 300, 80, 20, 20);
        foreach (var engine in new[] { new WindowsOcrEngine(), new WindowsOcrEngine("en"), new WindowsOcrEngine("en-GB") })
            Assert.NotNull(OcrFinder.Find(image, "Register", engine, cancellationToken: Token));
    }

    [Theory]
    [InlineData("xh")]
    [InlineData("no such language!")]
    public void ALanguageWindowsCannotRead_IsRefusedWithTheOnesItCan(string language)
    {
        var image = DrawnText.Of("Register", 24, 300, 80, 20, 20);
        var error = Assert.Throws<AutomationException>(() => new WindowsOcrEngine(language).Recognize(image, 0, Token));
        Assert.Contains($"'{language}'", error.Message, StringComparison.Ordinal);
        Assert.All(WindowsOcrEngine.InstalledLanguages, l => Assert.Contains(l.Tag, error.Message, StringComparison.Ordinal));
    }

    [Fact]
    public void InstalledLanguages_HaveTagsAndNames()
    {
        English();
        Assert.All(
            WindowsOcrEngine.InstalledLanguages,
            l =>
            {
                Assert.NotEmpty(l.Tag);
                Assert.NotEmpty(l.Name);
            }
        );
    }

    [Fact]
    public void CancelledRecognitions_EndAtOnceAndLeaveTheNextOneWorking()
    {
        var engine = English();
        var busy = FullPage(3840, 2160);
        var small = DrawnText.Of("Register", 24, 300, 80, 20, 20);
        for (var i = 0; i < 20; i++)
        {
            using var source = new CancellationTokenSource();
            var cancelledAt = 0L;
            var canceller = new Thread(() =>
            {
                Thread.Sleep(10 + i * 7);
                Volatile.Write(ref cancelledAt, Stopwatch.GetTimestamp());
                source.Cancel();
            });
            canceller.Start();
            Assert.ThrowsAny<OperationCanceledException>(() => engine.Recognize(busy, 1, source.Token));
            var late = Stopwatch.GetElapsedTime(Volatile.Read(ref cancelledAt));
            canceller.Join();
            Assert.True(late < TimeSpan.FromMilliseconds(250), $"round {i} went on for {late.TotalMilliseconds} ms");
            Assert.NotNull(OcrFinder.Find(small, "Register", engine, 2, cancellationToken: Token));
        }
        Assert.ThrowsAny<OperationCanceledException>(() => engine.Recognize(small, 1, new CancellationToken(true)));
    }

    [Theory]
    [InlineData(ApartmentState.STA)]
    [InlineData(ApartmentState.MTA)]
    public void EveryKindOfThread_CanRead(ApartmentState apartment)
    {
        var engine = English();
        var image = DrawnText.Of("Register", 24, 300, 80, 20, 20);
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                Assert.NotNull(OcrFinder.Find(image, "Register", engine));
            }
            catch (Exception e)
            {
                failure = e;
            }
        });
        thread.SetApartmentState(apartment);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    [Fact]
    public async Task SeveralThreads_ReadAtTheSameTime()
    {
        var engine = English();
        await Task.WhenAll(
            Enumerable
                .Range(0, 8)
                .Select(i =>
                    Task.Run(
                        () =>
                        {
                            var text = $"Battle {i + 2}2";
                            var image = DrawnText.Of(text, 28, 400, 100, 30, 25);
                            Assert.NotNull(OcrFinder.Find(image, text, engine, cancellationToken: Token));
                        },
                        Token
                    )
                )
        );
    }

    internal static ImageData FullPage(int width, int height)
    {
        using var picture = new DrawnText(width, height);
        for (var y = 10; y < height - 40; y += 30)
        for (var x = 10; x < width - 400; x += 420)
            picture.Write("Exchange the gear today", x, y, 20);
        return picture.ToImage();
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class OcrResourcesCollectionDefinition
{
    public const string Name = "OcrResources";
}

// Counts of the whole process, so nothing else runs beside it.
[Collection(OcrResourcesCollectionDefinition.Name)]
public sealed class WindowsOcrResourceTests
{
    [Fact]
    public void HundredsOfRecognitions_LeaveNoHandlesAndNoMemoryBehind()
    {
        var engine = WindowsOcrEngineTests.English();
        var small = DrawnText.Of("Register", 24, 300, 80, 20, 20);
        var page = WindowsOcrEngineTests.FullPage(1280, 720);
        var missing = new WindowsOcrEngine("xh");

        var cancelled = 0;
        void Round(int count)
        {
            for (var i = 0; i < count; i++)
            {
                Assert.NotEmpty(engine.Recognize(small, 2, TestContext.Current.CancellationToken));
                Assert.Throws<AutomationException>(() => missing.Recognize(small, 2, CancellationToken.None));
                Assert.NotEmpty(WindowsOcrEngine.InstalledLanguages);
                using var source = new CancellationTokenSource(5);
                try
                {
                    engine.Recognize(page, 1, source.Token);
                }
                catch (OperationCanceledException)
                {
                    cancelled++;
                }
            }
            // The cancelled ones hold their bitmap until their work would have ended.
            Thread.Sleep(500);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            // Hands the free part of the managed heap back, which the tests before this one left large.
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        }

        static (int Handles, long Bytes) Count()
        {
            using var process = Process.GetCurrentProcess();
            return (process.HandleCount, process.PrivateMemorySize64);
        }

        // Windows' worker threads come and go, so the least of the first rounds is held against the least of the last ones.
        // Something kept once a pass would add 90 handles or, with the page's pixels, 330 MB in between.
        Round(60);
        var counts = new List<(int Handles, long Bytes)>();
        for (var i = 0; i < 6; i++)
        {
            Round(30);
            counts.Add(Count());
        }
        Assert.InRange(cancelled, 200, 240);
        Assert.InRange(counts[3..].Min(c => c.Handles) - counts[..3].Min(c => c.Handles), int.MinValue, 40);
        Assert.InRange(counts[3..].Min(c => c.Bytes) - counts[..3].Min(c => c.Bytes), long.MinValue, 30L << 20);
    }
}

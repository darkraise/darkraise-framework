namespace Darkraise.Win32UI.Tests;

using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;

public sealed class ShapedTextTests
{
    // Arial's x is 1024 units wide and its glyph box reaches from -1361 to 4096.
    [Fact]
    public void A_field_is_measured_by_the_fonts_x_and_its_glyph_box()
    {
        using var measurer = new DirectWriteRunMeasurer();
        FontLineMetrics metrics = measurer.GetMetrics(measurer.ResolveFont(new FontQuery(["Arial"], 2048)));
        Assert.Equal(1024, metrics.AverageAdvance, 1f);
        Assert.Equal(5457, metrics.MaxAdvance, 1f);
    }

    // Arial's capitals are 1466 of its 2048 units high; at the size of 512 that is 366.5 pixels above the baseline.
    [Fact]
    public void An_outline_is_written_from_the_baseline_with_the_advances_it_is_given()
    {
        using var measurer = new DirectWriteRunMeasurer();
        FontHandle font = measurer.ResolveFont(new FontQuery(["Arial"], 512));
        var sink = new BoxSink();

        Assert.True(measurer.TryWriteOutline(font, "HH", [900, 400], sink));

        Assert.Equal(2, sink.Contours.Count);
        Assert.Equal(-366.5f, sink.Contours[0].Top, 1f);
        Assert.Equal(0, sink.Contours[0].Bottom, 1f);
        Assert.Equal(900, sink.Contours[1].Left - sink.Contours[0].Left, 1f);
    }

    private static readonly TextRunContext s_right = new() { IsRightToLeft = true };

    private static float[] Carets(DirectWriteRunMeasurer measurer, FontHandle font, string text, TextRunContext? context)
    {
        float[] carets = new float[text.Length + 1];
        measurer.MeasureRun(font, text, context, carets, out _);
        return carets;
    }

    private static ShapedText Shaped(string text, float[] carets, TextRunContext? context) =>
        ShapedText.Create(
            text,
            "Arial",
            100,
            400 << 16,
            [.. text.Select((_, i) => new TextCluster(i, 1, carets[i + 1] - carets[i]) { KeepsShape = true })],
            context
        );

    // Seen from the left: the glyphs, each with where it stands.
    private static (ushort Glyph, float X)[] Seen(ShapedText text) =>
        [
            .. text
                .Placements.SelectMany(placement =>
                    Enumerable
                        .Range(placement.GlyphStart, placement.GlyphCount)
                        .Select(i => (text.Runs[placement.RunIndex].Indices[i], placement.DestinationX))
                )
                .OrderBy(glyph => glyph.DestinationX),
        ];

    // Arial's brackets, digits and letters, all of them turned round, which no reading direction would do.
    [Fact]
    public void A_run_from_right_to_left_has_every_character_at_its_level_and_its_brackets_mirrored()
    {
        using var measurer = new DirectWriteRunMeasurer();
        FontHandle font = measurer.ResolveFont(new FontQuery(["Arial"], 100));
        const string Text = "(12a\u05D0";
        float[] carets = Carets(measurer, font, Text, s_right);
        float[] mirrored = Carets(measurer, font, "\u05D0a21)", null);

        using ShapedText right = Shaped(Text, carets, s_right);
        using ShapedText left = Shaped("\u05D0a21)", mirrored, null);

        Assert.Equal(mirrored[5], carets[5], 0.01f);
        Assert.Equal(Seen(left).Select(glyph => glyph.Glyph), Seen(right).Select(glyph => glyph.Glyph));
        Assert.All(Seen(left).Zip(Seen(right)), pair => Assert.Equal(pair.First.X, pair.Second.X, 0.01f));
        Assert.All(right.Runs, run => Assert.Equal(0u, run.BidiLevel & 1));
        // The glyphs are drawn at their own width where the run's carets are.
        Assert.All(right.Placements, placement => Assert.Equal(1, placement.ScaleX));
    }

    [Fact]
    public void A_run_forced_from_left_to_right_keeps_its_letters_in_the_order_of_the_text()
    {
        using var measurer = new DirectWriteRunMeasurer();
        FontHandle font = measurer.ResolveFont(new FontQuery(["Arial"], 100));
        const string Text = "\u05D0\u05D1(";
        var context = new TextRunContext();
        using ShapedText first = Shaped("\u05D0", Carets(measurer, font, "\u05D0", s_right), s_right);
        using ShapedText bracket = Shaped("(", Carets(measurer, font, "(", null), null);

        using ShapedText text = Shaped(Text, Carets(measurer, font, Text, context), context);

        Assert.Equal(first.Runs[0].Indices[0], Seen(text)[0].Glyph);
        Assert.Equal(bracket.Runs[0].Indices[0], Seen(text)[2].Glyph);
    }

    // Arial joins Arabic letters: a word cut in two has the glyphs and the widths it has in one piece.
    [Fact]
    public void An_arabic_word_cut_in_two_has_the_glyphs_and_widths_of_the_whole()
    {
        using var measurer = new DirectWriteRunMeasurer();
        FontHandle font = measurer.ResolveFont(new FontQuery(["Arial"], 100));
        const string Word = "\u0628\u0646\u062A\u0628";
        float[] whole = Carets(measurer, font, Word, s_right);
        using ShapedText uncut = Shaped(Word, whole, s_right);

        for (int cut = 1; cut < Word.Length; cut++)
        {
            (string one, string other) = (Word[..cut], Word[cut..]);
            TextRunContext before = s_right with { After = other };
            TextRunContext after = s_right with { Before = one };
            float[] first = Carets(measurer, font, one, before);
            float[] last = Carets(measurer, font, other, after);
            using ShapedText right = Shaped(one, first, before);
            using ShapedText left = Shaped(other, last, after);

            Assert.Equal(whole[cut], first[^1], 0.01f);
            Assert.Equal(whole[^1] - whole[cut], last[^1], 0.01f);
            Assert.Equal(Seen(uncut).Select(glyph => glyph.Glyph), Seen(left).Concat(Seen(right)).Select(glyph => glyph.Glyph));
        }
        using ShapedText alone = Shaped("\u0628", Carets(measurer, font, "\u0628", s_right), s_right);
        Assert.NotEqual(alone.Runs[0].Indices[0], Seen(uncut)[^1].Glyph);
    }

    // A lam and an alef have one glyph together; cut apart each has its own, and neither is drawn twice.
    [Fact]
    public void A_ligature_over_the_end_of_a_run_is_two_letters_that_join()
    {
        using var measurer = new DirectWriteRunMeasurer();
        FontHandle font = measurer.ResolveFont(new FontQuery(["Arial"], 100));
        TextRunContext before = s_right with { After = "\u0627" };
        TextRunContext after = s_right with { Before = "\u0644" };
        float[] first = Carets(measurer, font, "\u0644", before);
        float[] last = Carets(measurer, font, "\u0627", after);
        using ShapedText both = Shaped("\u0644\u0627", Carets(measurer, font, "\u0644\u0627", s_right), s_right);

        using ShapedText lam = Shaped("\u0644", first, before);
        using ShapedText alef = Shaped("\u0627", last, after);

        Assert.True(first[1] > 0 && last[1] > 0);
        ushort ligature = both.Runs[Assert.Single(both.Placements).RunIndex].Indices[0];
        Assert.DoesNotContain(Seen(lam), glyph => glyph.Glyph == ligature);
        Assert.DoesNotContain(Seen(alef), glyph => glyph.Glyph == ligature);
    }

    // The outline of an opening bracket set from right to left is that of the closing one, and the first letter is at the right.
    [Fact]
    public void The_outline_of_a_run_from_right_to_left_begins_at_its_right()
    {
        using var measurer = new DirectWriteRunMeasurer();
        FontHandle font = measurer.ResolveFont(new FontQuery(["Arial"], 512));
        var right = new BoxSink();
        var left = new BoxSink();

        Assert.True(measurer.TryWriteOutline(font, "(H", s_right, [400, 900], right));
        Assert.True(measurer.TryWriteOutline(font, "H)", null, [900, 400], left));

        Assert.Equal(
            left.Contours.OrderBy(contour => contour.Left).Select(contour => MathF.Round(contour.Left)),
            right.Contours.OrderBy(contour => contour.Left).Select(contour => MathF.Round(contour.Left))
        );
    }

    private sealed class BoxSink : IGlyphOutlineSink
    {
        internal List<(float Left, float Top, float Bottom)> Contours { get; } = [];

        public void MoveTo(float x, float y) => Contours.Add((x, y, y));

        public void LineTo(float x, float y) =>
            Contours[^1] = (Math.Min(Contours[^1].Left, x), Math.Min(Contours[^1].Top, y), Math.Max(Contours[^1].Bottom, y));

        public void QuadraticTo(float controlX, float controlY, float x, float y) => LineTo(x, y);

        public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) => LineTo(x, y);

        public void Close() { }
    }

    [Fact]
    public void OutlineFontRunsAvoidColorTranslationAndEmojiRetainsIt()
    {
        using var outline = DirectWriteShaper.Shape("ABC", "Consolas", 15, 0, [new(0, 3, 27)]);
        Assert.All(outline.Runs, run => Assert.False(run.HasColorGlyphs));
        using var emoji = DirectWriteShaper.Shape("😀", "Segoe UI Emoji", 20, 0, [new(0, 2, 24)]);
        Assert.Contains(emoji.Runs, run => run.HasColorGlyphs);
        using var fallback = DirectWriteShaper.Shape("A😀", "Consolas", 20, 0, [new(0, 1, 12), new(1, 2, 24)]);
        Assert.Contains(fallback.Runs, run => !run.HasColorGlyphs);
        Assert.Contains(fallback.Runs, run => run.HasColorGlyphs);
    }

    [Fact]
    public void AFamilyWithoutABoldFaceKeepsItsRegularShapeForEmboldening()
    {
        using var simulated = DirectWriteShaper.Shape("ABC", "Lucida Console", 20, 700 << 16, [new(0, 3, 36)]);
        Assert.NotNull(simulated.Regular);
        Assert.All(simulated.Regular.Runs, run => Assert.False(run.IsEmboldened));
        using var bold = DirectWriteShaper.Shape("ABC", "Consolas", 20, 700 << 16, [new(0, 3, 36)]);
        Assert.Null(bold.Regular);
    }

    // An alias, and a face named as a family, which DirectWrite's collection does not hold under their own names.
    [Fact]
    public void AWebPageGetsTheFacesItsFontNamesMean()
    {
        using var measurer = new DirectWriteRunMeasurer();
        float Width(string family)
        {
            FontHandle font = measurer.ResolveFont(new FontQuery([family, "Consolas"], 100));
            float[] carets = new float[9];
            measurer.MeasureRun(font, "Hamburge", carets, out _);
            return carets[8];
        }

        Assert.Equal(Width("Courier New"), Width("Courier"));
        Assert.Equal(Width("Arial"), Width("Helvetica"));
        Assert.True(Width("Arial Black") > Width("Arial") * 1.1f);
    }

    [Fact]
    public void BoldTextInALightFaceTakesTheFamilysBoldFace()
    {
        using var measurer = new DirectWriteRunMeasurer();
        int WeightAt(int weight) =>
            measurer.FontOf(measurer.ResolveFont(new FontQuery(["Segoe UI Light", "Segoe UI"], 16, weight))).Weight;

        Assert.Equal((300, 700), (WeightAt(400), WeightAt(700)));
    }

    // A script that animates a font size asks for a font of its own in every frame.
    [Fact]
    public void AMeasurerKeepsALimitedNumberOfTextFormatsAndMakesThemAgain()
    {
        using var measurer = new DirectWriteRunMeasurer();
        FontHandle first = measurer.ResolveFont(new FontQuery(["Segoe UI"], 100));
        float width = WidthOf(measurer, first, "Hamburge");

        for (int i = 0; i < 600; i++)
            measurer.ResolveFont(new FontQuery(["Segoe UI"], 10 + i / 8f));

        Assert.InRange(measurer.FormatCountForTest, 1, DirectWriteRunMeasurer.MostFormats);
        Assert.Equal(width, WidthOf(measurer, first, "Hamburge"));
    }

    // Neither font has them: Windows alone takes the first from its emoji font as well.
    [Fact]
    public void AWebPagesSymbolsAreTextAndItsPicturesAreInColor()
    {
        using var measurer = new DirectWriteRunMeasurer();
        FontHandle font = measurer.ResolveFont(new FontQuery(["Segoe UI"], 20));
        bool IsInColor(string text)
        {
            using var shaped = DirectWriteShaper.Shape(
                text,
                "Segoe UI",
                20,
                measurer.FontOf(font).FontStyle,
                [new(0, text.Length, 20)]
            );
            return shaped.HasColorGlyphs;
        }

        Assert.Equal((false, false, true), (IsInColor("\u26A0"), IsInColor("\u2714"), IsInColor("\U0001F680")));
        FontHandle symbols = measurer.ResolveFont(new FontQuery(["Segoe UI Symbol"], 20));
        Assert.Equal(WidthOf(measurer, symbols, "\u26A0"), WidthOf(measurer, font, "\u26A0"));
        // The live editor measures and draws with these two.
        Assert.Equal(
            WidthOf(measurer, font, "\u26A0"),
            DWriteTextMeasurer.Instance.MeasureText("\u26A0", "Segoe UI", 20, measurer.FontOf(font).FontStyle).Width
        );
    }

    // No mapping of the symbol fonts holds it, so that Windows' own list still finds a font with it.
    [Fact]
    public void AWebPagesOtherCharactersKeepWindowsFallback()
    {
        using var measurer = new DirectWriteRunMeasurer();
        FontHandle font = measurer.ResolveFont(new FontQuery(["Consolas"], 20));

        Assert.True(WidthOf(measurer, font, "\u4E2D") > 15);
    }

    // Segoe UI has the digit, so that DirectWrite would take it from there and leave the keycap around it to another font.
    [Fact]
    public void AKeycapIsMeasuredAndShapedInTheEmojiFont()
    {
        const string keycap = "1\uFE0F\u20E3";
        using var measurer = new DirectWriteRunMeasurer();
        float InFont(string family) => WidthOf(measurer, measurer.ResolveFont(new FontQuery([family], 40)), keycap);
        Assert.Equal(InFont("Segoe UI Emoji"), InFont("Segoe UI"), 0.01f);

        using var shaped = DirectWriteShaper.Shape(keycap, "Segoe UI", 40, 700 << 16, [new(0, 3, 56)]);
        Assert.NotEmpty(shaped.Runs);
        Assert.All(shaped.Runs, run => Assert.True(run.HasColorGlyphs));
        Assert.Null(shaped.Regular);
    }

    private static float WidthOf(DirectWriteRunMeasurer measurer, FontHandle font, string text)
    {
        float[] carets = new float[text.Length + 1];
        measurer.MeasureRun(font, text, carets, out _);
        return carets[^1];
    }

    [Theory]
    [InlineData(0xd800)]
    [InlineData(0xdc00)]
    public void InvalidUtf16IsRejectedBeforeNativeShaping(int surrogate)
    {
        string text = "A" + (char)surrogate;
        Assert.Throws<ArgumentException>(() => DirectWriteShaper.Shape(text, "Consolas", 14, 0, [new(0, text.Length, 16)]));
    }

    [Fact]
    public void BoundariesCannotSplitSurrogatesOrLeaveGaps()
    {
        Assert.Throws<ArgumentException>(() => DirectWriteShaper.Shape("😀", "Consolas", 14, 0, [new(0, 1, 8), new(1, 1, 8)]));
        Assert.Throws<ArgumentException>(() => DirectWriteShaper.Shape("ab", "Consolas", 14, 0, [new(1, 1, 8)]));
        Assert.Throws<ArgumentException>(() => DirectWriteShaper.Shape("ab", "Consolas", 14, 0, [new(0, 1, 8)]));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void InvalidAdvancesAreRejected(float advance)
    {
        Assert.Throws<ArgumentException>(() => DirectWriteShaper.Shape("a", "Consolas", 14, 0, [new(0, 1, advance)]));
    }

    [Theory]
    [InlineData("A", 1)]
    [InlineData("界", 2)]
    [InlineData("é", 1)]
    [InlineData("👩‍💻", 2)]
    public void SuppliedAdvanceSurvivesShapingAndFallback(string text, int columns)
    {
        using var shaped = DirectWriteShaper.Shape(text, "Consolas", 14, 0, [new(0, text.Length, columns * 9)]);
        Assert.Equal(columns * 9, shaped.Advance);
        Assert.True(shaped.Ascent > 0);
        Assert.True(shaped.Descent >= 0);
        Assert.NotEmpty(shaped.Runs);
        Assert.All(shaped.Placements, placement => Assert.True(float.IsFinite(placement.ScaleX)));
    }

    [Fact]
    public void LigaturesKeepTheCombinedAdvanceOfTheirInputClusters()
    {
        using var shaped = DirectWriteShaper.Shape("ffi", "Times New Roman", 20, 0, [new(0, 1, 8), new(1, 1, 12), new(2, 1, 9)]);
        Assert.Equal(29, shaped.Advance);
        Assert.Equal(29, shaped.Placements.Max(p => p.DestinationX + p.Advance));
    }

    [Fact]
    public void LogicalOrderSurvivesBidirectionalLayout()
    {
        using var shaped = DirectWriteShaper.Shape(
            "aאבb",
            "Consolas",
            14,
            0,
            [new(0, 1, 8), new(1, 1, 8), new(2, 1, 8), new(3, 1, 8)]
        );
        foreach (var placement in shaped.Placements)
            Assert.Equal(placement.TextStart * 8, placement.DestinationX);
    }

    [Fact]
    public void DisposalIsIdempotentAndReleasesFontReferences()
    {
        var shaped = DirectWriteShaper.Shape("abc", "Consolas", 14, 0, [new(0, 3, 24)]);
        var runs = shaped.Runs.ToArray();
        shaped.Dispose();
        shaped.Dispose();
        Assert.True(shaped.IsDisposed);
        Assert.All(runs, run => Assert.Equal(IntPtr.Zero, run.FontFace));
    }

    [Fact]
    public void NativeDrawingProducesPixelsAndRestoresTheTransform()
    {
        var surface = D2DOffscreenHarness.Render(
            96,
            context =>
            {
                using var shaped = context.Shape("A界é", "Consolas", 20, 0, [new(0, 1, 12), new(1, 1, 24), new(2, 2, 12)]);
                context.Translate(4, 4);
                context.Draw(shaped, 0, 28, Color.White);
                context.FillRectangle(60, 60, 4, 4, new Color(255, 0, 0));
            }
        );
        Assert.Contains(Enumerable.Range(4, 44), x => Enumerable.Range(4, 30).Any(y => surface.At(x, y).A != 0));
        Assert.Equal((B: (byte)0, G: (byte)0, R: (byte)255, A: (byte)255), surface.At(65, 65));
        Assert.True(surface.IsTransparent(61, 61));
    }

    [Fact]
    public void ColorGlyphsProduceColoredPixelsWhenTheTargetSupportsThem()
    {
        bool supported = false;
        var surface = D2DOffscreenHarness.Render(
            96,
            context =>
            {
                supported = context.SupportsColorGlyphs;
                using var shaped = context.Shape("😀", "Segoe UI Emoji", 40, 0, [new(0, 2, 48)]);
                context.Draw(shaped, 4, 52, Color.White);
            }
        );
        Assert.Contains(surface.Bgra, component => component != 0);
        if (supported)
            Assert.True(
                Enumerable.Range(0, surface.Size * surface.Size).Any(i => surface.Bgra[i * 4] != surface.Bgra[i * 4 + 2]),
                "The color glyph path only produced grayscale pixels."
            );
    }

    // Two emoji of one text are two batches, and the letter between them takes the text's color.
    [Fact]
    public void ColorGlyphsKeepTheirColorsOnATargetThatCannotDrawThemItself()
    {
        var surface = D2DOffscreenHarness.Render(
            160,
            context =>
            {
                context.DropColorGlyphContextForTest();
                Assert.False(context.SupportsColorGlyphs);
                using var shaped = context.Shape("😀A😀", "Segoe UI Emoji", 40, 0, [new(0, 2, 56), new(2, 1, 40), new(3, 2, 56)]);
                context.Draw(shaped, 4, 60, Color.White);
            }
        );
        bool HasColor(int left, int right) =>
            Enumerable
                .Range(0, surface.Size)
                .Any(y => Enumerable.Range(left, right - left).Any(x => surface.At(x, y).R > surface.At(x, y).B + 60));
        Assert.True(HasColor(4, 60), "The first emoji is not in color.");
        Assert.True(HasColor(100, 156), "The second emoji is not in color.");
        Assert.False(HasColor(64, 96), "The letter is not in the text's color.");
    }

    // A translucent text is translucent in every layer.
    [Fact]
    public void ColorLayersTakeTheTextsOpacity()
    {
        var surface = D2DOffscreenHarness.Render(
            96,
            context =>
            {
                context.DropColorGlyphContextForTest();
                using var shaped = context.Shape("😀", "Segoe UI Emoji", 40, 0, [new(0, 2, 56)]);
                context.Draw(shaped, 4, 60, Color.White with { A = 32 });
            }
        );
        int most = Enumerable.Range(0, surface.Size * surface.Size).Max(i => surface.Bgra[i * 4 + 3]);
        Assert.InRange(most, 1, 240);
    }

    // The colors keep their full strength inside the text's opacity, where Direct2D draws them and where their layers are
    // drawn one by one.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APagesTranslucentEmojiHasTheTextsOpacity(bool ownLayers)
    {
        var surface = D2DOffscreenHarness.Render(
            96,
            context =>
            {
                if (ownLayers)
                    context.DropColorGlyphContextForTest();
                using var shaped = context.Shape("😀", "Segoe UI Emoji", 40, 0, [new(0, 2, 56)]);
                context.DrawOutlined(shaped, 4, 60, new Color(0, 0, 0, 64));
            }
        );
        int most = Enumerable.Range(0, surface.Size * surface.Size).Max(i => surface.Bgra[i * 4 + 3]);
        Assert.InRange(most, 60, 66);
    }

    [Fact]
    public void APagesTransparentTextDrawsNothing()
    {
        var surface = D2DOffscreenHarness.Render(
            96,
            context =>
            {
                using var shaped = context.Shape("A😀", "Segoe UI Emoji", 30, 0, [new(0, 1, 30), new(1, 2, 42)]);
                context.DrawOutlined(shaped, 4, 60, Color.Transparent);
                context.DrawShadow(shaped, 4, 60, Color.Transparent, 3);
            }
        );
        Assert.All(surface.Bgra, component => Assert.Equal(0, component));
    }

    // Copies of the letters scattered about would leave steps of 24 to 34 between neighboring pixels.
    [Fact]
    public void AWideShadowIsASmoothHaloInItsColor()
    {
        var surface = D2DOffscreenHarness.Render(
            320,
            context =>
            {
                using var shaped = context.Shape("Glow", "Segoe UI", 56, 700 << 16, [new(0, 4, 140) { KeepsShape = true }]);
                context.DrawShadow(shaped, 90, 180, new Color(0, 255, 255), 20);
            }
        );
        int steepest = 0;
        for (int y = 1; y < surface.Size; y++)
        for (int x = 1; x < surface.Size; x++)
        {
            int alpha = surface.At(x, y).A;
            steepest = Math.Max(steepest, Math.Abs(alpha - surface.At(x - 1, y).A));
            steepest = Math.Max(steepest, Math.Abs(alpha - surface.At(x, y - 1).A));
        }
        Assert.InRange(steepest, 1, 10);
        var middle = surface.At(157, 160);
        Assert.InRange((int)middle.A, 20, 255);
        Assert.InRange((int)middle.G, middle.A - 1, middle.A);
        Assert.InRange((int)middle.B, middle.A - 1, middle.A);
        Assert.Equal(0, middle.R);
    }

    // Its picture is painted apart, in pixels of its own; one pixel aside, the edges would differ by up to 255.
    [Fact]
    public void ASharpShadowLiesWhereItsTextDoes()
    {
        static D2DOffscreenHarness.Surface Draw(Action<Direct2DDrawingContext, ShapedText> draw) =>
            D2DOffscreenHarness.Render(
                128,
                context =>
                {
                    using var shaped = context.Shape("Hj", "Segoe UI", 40, 0, [new(0, 2, 60)]);
                    context.Scale(1.5f, 1.5f);
                    context.Translate(9, 84);
                    draw(context, shaped);
                }
            );
        var text = Draw((context, shaped) => context.DrawOutlined(shaped, 0, 0, Color.Black));
        var shadow = Draw((context, shaped) => context.DrawShadow(shaped, 0, 0, Color.Black, 0));

        Assert.Contains(text.Bgra, component => component == 255);
        Assert.InRange(text.Bgra.Zip(shadow.Bgra, (a, b) => Math.Abs(a - b)).Max(), 0, 40);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(3f)]
    public void AnEmojisShadowIsItsShapeInTheShadowsColor(float deviation)
    {
        var surface = D2DOffscreenHarness.Render(
            96,
            context =>
            {
                using var shaped = context.Shape("😀", "Segoe UI Emoji", 40, 0, [new(0, 2, 56)]);
                context.DrawShadow(shaped, 4, 60, new Color(85, 85, 85), deviation);
            }
        );
        for (int y = 0; y < surface.Size; y++)
        for (int x = 0; x < surface.Size; x++)
        {
            var pixel = surface.At(x, y);
            Assert.InRange(pixel.R - pixel.B, -2, 2);
            Assert.InRange(pixel.R - pixel.G, -2, 2);
        }
        var middle = surface.At(32, 46);
        Assert.InRange((int)middle.A, 250, 255);
        Assert.InRange((int)middle.R, 82, 87);
    }

    [Fact]
    public void AShadowsPictureIsMadeOnceAndGoesWithItsText()
    {
        D2DOffscreenHarness.Render(
            96,
            context =>
            {
                using var shaped = context.Shape("Glow", "Segoe UI", 20, 0, [new(0, 4, 48)]);
                context.DrawShadow(shaped, 10, 40, Color.White, 3);
                context.DrawShadow(shaped, 10, 40, Color.White, 3);
                context.DrawShadow(shaped, 20, 60, Color.White, 3);
                Assert.Equal((1, 1), (context.TextShadowsMadeForTest, context.TextShadowCountForTest));
                context.DrawShadow(shaped, 10, 40, Color.White, 4);
                Assert.Equal((2, 2), (context.TextShadowsMadeForTest, context.TextShadowCountForTest));

                shaped.Dispose();
                context.BeginFrame();
                Assert.Equal(0, context.TextShadowCountForTest);
            }
        );
    }

    [Fact]
    public void FractionalClippingPreservesTheEdgeCoverage()
    {
        var surface = D2DOffscreenHarness.Render(
            16,
            context =>
            {
                context.SetClip(1.5f, 1.5f, 5f, 5f);
                context.FillRectangle(0, 0, 16, 16, Color.White);
                context.ResetClip();
            }
        );
        Assert.True(surface.IsTransparent(0, 3));
        Assert.InRange(surface.At(1, 3).A, (byte)1, (byte)254);
        Assert.Equal(255, surface.At(3, 3).A);
        Assert.InRange(surface.At(6, 3).A, (byte)1, (byte)254);
        Assert.True(surface.IsTransparent(7, 3));
    }
}

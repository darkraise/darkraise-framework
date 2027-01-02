using Darkraise.Imaging;
using Darkraise.Text.FontCollections;
using Darkraise.Text.Fonts;
using Xunit;

namespace Darkraise.Tests.FontCollections;

public sealed class FontCollectionTests
{
    // CSS Fonts 4, section 5.2.
    [Theory]
    [InlineData(400, 400)]
    [InlineData(450, 500)]
    [InlineData(500, 500)]
    [InlineData(350, 300)]
    [InlineData(100, 300)]
    [InlineData(600, 800)]
    [InlineData(1000, 800)]
    public void The_nearest_weight_is_the_one_of_css(int asked, int found)
    {
        FontCollection fonts = Collect([300, 400, 500, 800], weight => NamedFonts.Build("Family", weight));

        Assert.Equal(found, fonts.Match("Family", new FontRequest(asked))!.Font.Info.Style.WeightClass);
    }

    [Theory]
    [InlineData(400, 300)]
    [InlineData(500, 300)]
    [InlineData(700, 600)]
    public void Without_a_regular_weight_the_lighter_come_first(int asked, int found)
    {
        FontCollection fonts = Collect([200, 300, 600], weight => NamedFonts.Build("Family", weight));

        Assert.Equal(found, fonts.Match("Family", new FontRequest(asked))!.Font.Info.Style.WeightClass);
    }

    [Theory]
    [InlineData(5, 3)]
    [InlineData(4, 3)]
    [InlineData(2, 3)]
    [InlineData(6, 7)]
    [InlineData(9, 7)]
    public void The_nearest_width_is_the_one_of_css(int asked, int found)
    {
        FontCollection fonts = Collect([3, 7], width => NamedFonts.Build("Family", width: width));

        Assert.Equal(found, fonts.Match("Family", new FontRequest(400, asked))!.Font.Info.Style.WidthClass);
    }

    [Fact]
    public void A_style_the_family_lacks_is_to_be_made()
    {
        FontCollection fonts = new FontCollectionBuilder()
            .Add(NamedFonts.Build("Plain"))
            .Add(NamedFonts.Build("Full"))
            .Add(NamedFonts.Build("Full", 700))
            .Add(NamedFonts.Build("Full", isItalic: true))
            .Build(Token);

        FontMatch plain = fonts.Match("Plain", new FontRequest(700, IsItalic: true))!,
            bold = fonts.Match("Full", new FontRequest(700))!,
            italic = fonts.Match("Full", new FontRequest(IsItalic: true))!;

        Assert.Equal((true, true), (plain.NeedsBold, plain.NeedsSlant));
        Assert.Equal((false, false), (bold.NeedsBold, bold.NeedsSlant));
        Assert.Equal((false, false), (italic.NeedsBold, italic.NeedsSlant));
        Assert.True(italic.Font.Info.Style.IsItalic);
    }

    [Fact]
    public void A_variable_font_is_set_for_the_style()
    {
        byte[] font = NamedFonts.Build("Family", axes: [("wght", 200, 400, 650), ("wdth", 75, 100, 100), ("slnt", -10, 0, 0)]);
        FontCollection fonts = new FontCollectionBuilder().Add(font).Build(Token);

        FontMatch match = fonts.Match("Family", new FontRequest(900, 2, IsItalic: true))!;

        FontVariation[] expected = [new("wght", 650), new("wdth", 75), new("slnt", -10)];
        Assert.Equal(expected, match.Variations);
        Assert.Equal((false, false), (match.NeedsBold, match.NeedsSlant));
        Assert.Equal(match, fonts.Match("Family", new FontRequest(700, 1, IsItalic: true)));
        FontInstance loaded = match.Load(Token);
        Assert.Same(loaded.Face, fonts.Match("Family", new FontRequest(300))!.Load(Token).Face);
    }

    [Theory]
    [InlineData("family", "Family Display")]
    [InlineData(" Family Display Black ", "Family Display")]
    [InlineData("\u30D5\u30A1\u30DF\u30EA\u30FC", "Family Display")]
    public void A_font_is_found_by_any_of_its_names(string name, string family)
    {
        byte[] font = NamedFonts.Build(
            "Family Display Black",
            900,
            typographicFamily: "Family Display",
            japaneseFamily: "\u30D5\u30A1\u30DF\u30EA\u30FC"
        );
        FontCollection fonts = new FontCollectionBuilder().Add(font).Add(NamedFonts.Build("Other")).Build(Token);

        FontMatch match = fonts.Match(name)!;

        Assert.Equal(["Family Display", "Other"], fonts.Families);
        Assert.Equal(name != "family", fonts.Contains(name));
        Assert.Equal(name == "family", match.IsSubstitute);
        if (!match.IsSubstitute)
            Assert.Equal(family, match.Font.Family);
    }

    [Theory]
    [InlineData("Arial", "Liberation Sans")]
    [InlineData("times new roman", "Tinos")]
    [InlineData("monospace", "DejaVu Sans Mono")]
    [InlineData("Unheard Of", "Liberation Sans")]
    public void A_missing_family_has_a_stand_in(string asked, string found)
    {
        FontCollection fonts = Collect(["Aaa", "DejaVu Sans Mono", "Liberation Sans", "Tinos"], name => NamedFonts.Build(name));

        FontMatch match = fonts.Match(asked)!;

        Assert.Equal((found, true), (match.Font.Family, match.IsSubstitute));
        Assert.False(fonts.Contains(asked));
    }

    [Fact]
    public void An_empty_collection_has_no_font()
    {
        FontCollection fonts = new FontCollectionBuilder().Build(Token);

        Assert.Null(fonts.Match("Arial"));
        Assert.Empty(fonts.MatchText("text", "Arial", cancellationToken: Token));
    }

    [Theory]
    [InlineData("ab", null, new[] { "Text" })]
    [InlineData("a\u4E00", null, new[] { "Text", "Noto Sans SC" })]
    [InlineData("a\u4E00", "ja", new[] { "Text", "IPAGothic" })]
    [InlineData("a\u4E00", "zh-Hant-TW", new[] { "Text", "MingLiU" })]
    // The kana and the ideograph from one font.
    [InlineData("\u3042\u4E00", null, new[] { "Text", "IPAGothic" })]
    // Greek is in a family with no rank and in one of the last resort.
    [InlineData("\u03B1", null, new[] { "Text", "Zeta" })]
    [InlineData("\u0915", null, new[] { "Text", "Unifont" })]
    // Nothing has it, and white space and joiners need nothing.
    [InlineData("\u0E01\n\u200D", null, new[] { "Text" })]
    // The text's font has a heart; the selector asks for the coloured one.
    [InlineData("\u2665", null, new[] { "Text" })]
    [InlineData("\u2665\uFE0F", null, new[] { "Text", "Noto Color Emoji" })]
    [InlineData("\U0001F600", null, new[] { "Text", "Noto Color Emoji" })]
    public void A_text_gets_the_fonts_its_characters_need(string text, string? language, string[] families)
    {
        FontCollection fonts = new FontCollectionBuilder()
            .Add(NamedFonts.Build("Unifont", characters: [(0x20, 0x9FF)]))
            .Add(NamedFonts.Build("Zeta", characters: [(0x370, 0x3FF)]))
            .Add(NamedFonts.Build("IPAGothic", characters: [(0x3040, 0x9FFF)]))
            .Add(NamedFonts.Build("Noto Sans SC", characters: [(0x4E00, 0x9FFF)]))
            .Add(NamedFonts.Build("MingLiU", characters: [(0x4E00, 0x9FFF)]))
            .Add(NamedFonts.Build("Noto Color Emoji", characters: [(0x2600, 0x26FF), (0x1F600, 0x1F64F)]))
            .Add(NamedFonts.Build("Text", characters: [(0x20, 0x7E)]))
            .Add(NamedFonts.Build("Heart", characters: [(0x2665, 0x2665)]))
            .Build(Token);
        string family = text.StartsWith('\u2665') ? "Heart" : "Text";

        IEnumerable<string> found = fonts
            .MatchText(text, family, language: language, cancellationToken: Token)
            .Select(match => match.Font.Family.Replace("Heart", "Text"));

        Assert.Equal(families, found);
    }

    [Theory]
    [InlineData("Even", "Beta")]
    [InlineData("Fixed", "Alpha")]
    public void A_fallback_has_the_pitch_of_the_text_s_font(string family, string found)
    {
        FontCollection fonts = new FontCollectionBuilder()
            .Add(NamedFonts.Build("Alpha", characters: [(0x370, 0x3FF)], isMonospaced: true))
            .Add(NamedFonts.Build("Beta", characters: [(0x370, 0x3FF)]))
            .Add(NamedFonts.Build("Even"))
            .Add(NamedFonts.Build("Fixed", isMonospaced: true))
            .Build(Token);

        IReadOnlyList<FontMatch> matches = fonts.MatchText("\u03B1", family, cancellationToken: Token);

        Assert.Equal([family, found], matches.Select(match => match.Font.Family));
    }

    [Fact]
    public void The_search_for_a_character_no_font_has_can_be_stopped()
    {
        FontCollection fonts = new FontCollectionBuilder().Add(NamedFonts.Build("Text")).Build(Token);
        // The fonts' characters are known from here on, so only the search itself can look at the token.
        Assert.Single(fonts.MatchText("\u0E01", "Text", cancellationToken: Token));

        Assert.ThrowsAny<OperationCanceledException>(() =>
            fonts.MatchText("\u0E01", "Text", cancellationToken: new CancellationToken(canceled: true))
        );
    }

    [Fact]
    public void Every_character_there_is_is_looked_for_in_linear_time()
    {
        var builder = new FontCollectionBuilder().Add(NamedFonts.Build("Zeta", characters: [(0x10FFFD, 0x10FFFD)]));
        for (int i = 0; i < 50; i++)
            builder.Add(NamedFonts.Build($"Family {i}"));
        FontCollection fonts = builder.Build(Token);
        string text = string.Concat(Enumerable.Range(0xE000, 0x102000).Select(char.ConvertFromUtf32));
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        IReadOnlyList<FontMatch> found = fonts.MatchText(text, "Family 1", cancellationToken: patience.Token);

        Assert.Equal(["Family 1", "Zeta"], found.Select(match => match.Font.Family));
        Assert.False(patience.IsCancellationRequested);
    }

    [Fact]
    public void Threads_that_load_a_font_at_once_get_the_same_face()
    {
        const int Threads = 8;
        byte[] file = NamedFonts.Build("Text", characters: [(0x4E00, 0x9FFF)]);
        for (int round = 0; round < 20; round++)
        {
            CollectionFont font = new FontCollectionBuilder().Add(file).Build(Token).Fonts[0];
            var faces = new FontFace[Threads];
            using var gate = new Barrier(Threads);
            Thread[] threads =
            [
                .. Enumerable
                    .Range(0, Threads)
                    .Select(i => new Thread(() =>
                    {
                        gate.SignalAndWait();
                        faces[i] = font.Load();
                    })),
            ];
            Array.ForEach(threads, thread => thread.Start());
            Array.ForEach(threads, thread => thread.Join());

            Assert.All(faces, face => Assert.Same(faces[0], face));
        }
    }

    [Fact]
    public void A_folder_is_read_with_its_damaged_files_left_out()
    {
        string folder = Directory.CreateTempSubdirectory("darkraise-fonts-").FullName;
        try
        {
            string inner = Directory.CreateDirectory(Path.Combine(folder, "inner")).FullName;
            File.WriteAllBytes(Path.Combine(folder, "b.ttf"), NamedFonts.Build("Second"));
            File.WriteAllBytes(Path.Combine(inner, "a.TTF"), NamedFonts.Build("First"));
            File.WriteAllBytes(Path.Combine(folder, "damaged.otf"), [1, 2, 3]);
            File.WriteAllBytes(Path.Combine(folder, "readme.txt"), [1, 2, 3]);

            FontCollection fonts = new FontCollectionBuilder()
                .AddFolder(folder)
                .AddFile(Path.Combine(folder, "b.ttf"))
                .AddFolder(Path.Combine(folder, "missing"))
                .Build(Token);

            Assert.Equal(["Second", "First"], fonts.Fonts.Select(font => font.Family));
            Assert.Contains("damaged.otf", Assert.Single(fonts.SkippedFiles));
            Assert.Equal(1000, fonts.Fonts[1].Load(Token).UnitsPerEm);

            // A font that is gone when it is wanted has no characters.
            File.Delete(Path.Combine(folder, "b.ttf"));
            Assert.Throws<FileNotFoundException>(() => fonts.Match("Second")!.Load(Token));
            Assert.Equal(
                ["Second", "First"],
                fonts.MatchText("a", "Second", cancellationToken: Token).Select(match => match.Font.Family)
            );
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void The_system_s_folders_are_absolute()
    {
        string[] folders = [.. SystemFontFolders.All()];

        Assert.NotEmpty(folders);
        Assert.All(folders, folder => Assert.True(Path.IsPathRooted(folder), folder));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static FontCollection Collect<T>(T[] values, Func<T, byte[]> build)
    {
        var builder = new FontCollectionBuilder();
        foreach (T value in values)
            builder.Add(build(value));
        return builder.Build(Token);
    }
}

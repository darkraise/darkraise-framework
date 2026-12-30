using Darkraise.Git.Graph;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary><see cref="CommitGraph.AvatarLookFor"/>: the author tile in <see cref="Avatar"/>'s identity style.</summary>
[Collection("ThemeManager")]
public sealed class CommitGraphAvatarLookTests : IDisposable
{
    public CommitGraphAvatarLookTests() => ThemeManager.Initialize();

    public void Dispose() => ThemeManager.Initialize();

    private static CommitGraphRow Row(int index, string author = "Ada Lovelace") =>
        new(
            $"{index:x40}",
            $"{index:x8}",
            $"plain subject {index}",
            author,
            new DateTimeOffset(2026, 10, 4, 20, 53, 0, TimeSpan.Zero),
            new GraphRow(0, 0, [], 1),
            [],
            IsHead: false
        );

    private static CommitGraph Graph(params CommitGraphRow[] rows)
    {
        var graph = new CommitGraph { Rows = rows };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 220));
        return graph;
    }

    private static RecordingDrawingContext Paint(CommitGraph graph)
    {
        var ctx = new RecordingDrawingContext();
        graph.PaintForTest(ctx);
        return ctx;
    }

    private static RecordingDrawingContext.RecordedRect Tile(RecordingDrawingContext ctx) =>
        Assert.Single(ctx.Rects, rect => rect.Op == "FillRoundedRect");

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void A_look_paints_the_tint_and_the_letters_an_identity_avatar_paints(AppTheme theme)
    {
        ThemeManager.Initialize(theme);
        var graph = Graph(Row(0));
        graph.AvatarLookFor = row => new AvatarLook("al", row.Author);
        var avatar = new Avatar
        {
            Initials = "al",
            IdentityKey = "Ada Lovelace",
            UseIdentityColor = true,
        };
        var expected = new RecordingDrawingContext();
        avatar.PaintContentForTest(expected, new Rectangle(0, 0, 32, 32));

        var ctx = Paint(graph);

        Assert.Equal(avatar.CurrentBoxStyle.Background, Tile(ctx).Color);
        var letters = Assert.Single(ctx.Texts, text => text.Text == "AL");
        Assert.Equal(Assert.Single(expected.Texts).Color, letters.Color);
        Assert.Equal(Assert.Single(expected.Texts).FontStyle, letters.FontStyle);
        Assert.Equal((466f, 4f, 14f, 14f), (letters.X, letters.Y, letters.W, letters.H));
        Assert.Equal((1, 1), (letters.HAlign, letters.VAlign));
        Assert.DoesNotContain(ctx.Texts, text => text.Text == "A");
    }

    [Fact]
    public void The_colour_follows_the_identity_key_and_not_the_author_or_the_letters()
    {
        var graph = Graph(Row(0, "Ada Lovelace"));
        var tokens = ThemeManager.Current;
        foreach (var key in new[] { "ada lovelace", "grace hopper", "alan turing", "barbara liskov", "dennis ritchie" })
        {
            graph.AvatarLookFor = _ => new AvatarLook("AL", key);

            Assert.Equal(Avatar.IdentityColorFor(tokens, key), Assert.Single(Paint(graph).Texts, t => t.Text == "AL").Color);
        }
    }

    [Fact]
    public void A_look_without_a_key_hashes_its_letters_as_an_avatar_does()
    {
        var graph = Graph(Row(0));
        graph.AvatarLookFor = _ => new AvatarLook("AL", "");

        var letters = Assert.Single(Paint(graph).Texts, text => text.Text == "AL");

        Assert.Equal(Avatar.IdentityColorFor(ThemeManager.Current, "AL"), letters.Color);
    }

    [Fact]
    public void A_null_hook_a_look_without_letters_and_a_hook_that_throws_paint_the_initial_as_before()
    {
        var graph = Graph(Row(0));
        var before = Paint(graph);

        graph.AvatarLookFor = _ => default;
        AssertAsBefore();
        graph.AvatarLookFor = _ => throw new InvalidOperationException("no look");
        AssertAsBefore();
        graph.AvatarLookFor = _ => new AvatarLook("AL", "ada");
        Assert.NotEqual(before.Texts, Paint(graph).Texts);
        graph.AvatarLookFor = null;
        AssertAsBefore();

        void AssertAsBefore()
        {
            var ctx = Paint(graph);
            Assert.Equal(before.Texts, ctx.Texts);
            Assert.Equal(before.Rects, ctx.Rects);
        }
    }

    [Fact]
    public void A_picture_wins_over_the_look_and_one_that_cannot_be_drawn_leaves_it()
    {
        using var manager = new D2DRenderTargetManager(IntPtr.Zero);
        using var scope = D2DOffscreenHarness.CreateStandaloneRenderTarget(16);
        var rgb = new byte[16 * 16 * 3];
        using var picture = ImageSource.FromBytes(PngEncoder.EncodeRgb(rgb, 16, 16))!;
        var graph = Graph(Row(0));
        graph.AvatarSource = _ => picture;
        graph.AvatarLookFor = _ => new AvatarLook("AL", "ada");

        // Without a bitmap factory the recorder refuses the picture.
        Assert.Single(Paint(graph).Texts, text => text.Text == "AL");

        var ctx = new RecordingDrawingContext
        {
            RetainedBitmapFactory = (w, h) => manager.CreateRetainedBitmap(scope.RenderTarget, w, h),
        };
        graph.PaintForTest(ctx);
        Assert.Single(ctx.Images);
        Assert.DoesNotContain(ctx.Texts, text => text.Text == "AL");
        Assert.DoesNotContain(ctx.Rects, rect => rect.Op == "FillRoundedRect");
    }

    public static TheoryData<ThemePreset, Density> Themes =>
        new MatrixTheoryData<ThemePreset, Density>(
            [ThemePreset.Default, ThemePreset.Flat],
            [Density.Compact, Density.Comfortable, Density.Spacious]
        );

    // Measured by DirectWrite in the theme's own font: the recorder's fixed glyph width would prove nothing here.
    [Theory]
    [MemberData(nameof(Themes))]
    public void Two_letters_fit_the_tile_at_every_density(ThemePreset preset, Density density)
    {
        ThemeManager.Initialize(preset: preset, density: density);
        // A 28 px row has a 20 px tile, which holds the widest pair; the theme's own row can have one of 14 px.
        foreach (var (rowHeight, pair) in new[] { (28f, "WW"), (ThemeManager.Current.ListRowHeight, "MH") })
        {
            var graph = Graph(Row(0));
            graph.RowHeight = rowHeight;
            graph.AvatarLookFor = _ => new AvatarLook(pair, "ada");
            var ctx = Paint(graph);
            var tile = Tile(ctx).W;
            Assert.Equal(rowHeight - 8f, tile);
            var letters = Assert.Single(ctx.Texts, text => text.Text == pair);
            var (width, height) = (0f, 0f);

            D2DOffscreenHarness.Render(
                8,
                real => (width, height) = real.MeasureText(pair, letters.FontFamily, letters.FontSize, letters.FontStyle)
            );

            Assert.True(width > 0f && width <= tile, $"{width} px of letters at {letters.FontSize} in a {tile} px tile");
            Assert.True(height <= tile, $"{height} px high in a {tile} px tile");
        }
    }

    [Fact]
    public void Setting_the_hook_repaints()
    {
        var window = WindowTreeFixture.Create();
        var graph = Graph(Row(0));
        window.Add(graph);
        window.TakePendingInvalidation();

        graph.AvatarLookFor = _ => new AvatarLook("AL", "ada");

        Assert.NotNull(window.PendingDirtyForTest);
    }
}

using System.Numerics;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;

namespace Darkraise.Win32UI.Tests;

// What a text's shadow needs no Direct2D for: the copies a context without a blur draws, where a blurred picture lies and
// how large it is, and which pictures are kept.
public sealed class ShapedTextShadowTests
{
    private static readonly (float Left, float Top, float Right, float Bottom) Ink = (-8, -20, 108, 12);

    private static readonly Matrix3x2 Place = Matrix3x2.CreateTranslation(50, 60);

    private sealed class ContextWithoutBlur : IShapedTextContext
    {
        internal List<(float X, float Baseline, Color Color)> Draws { get; } = [];

        public ShapedText Shape(
            string text,
            string fontFamily,
            float emSize,
            int fontStyle,
            ReadOnlySpan<TextCluster> clusters
        ) => throw new NotSupportedException();

        public void Draw(ShapedText text, float x, float baseline, Color foreground) => Draws.Add((x, baseline, foreground));
    }

    [Fact]
    public void A_context_without_a_blur_scatters_faint_copies_around_the_shadows_place()
    {
        var context = new ContextWithoutBlur();
        using ShapedText text = NewText();

        ((IShapedTextContext)context).DrawShadow(text, 10, 20, new Color(255, 0, 0), 4);

        Assert.InRange(context.Draws.Count, 24, 32);
        Assert.All(context.Draws, copy => Assert.Equal(new Color(255, 0, 0, copy.Color.A), copy.Color));
        Assert.All(context.Draws, copy => Assert.InRange(copy.Color.A, 3, 20));
        Assert.Equal(10f, context.Draws.Average(copy => copy.X), 0.3f);
        Assert.Equal(20f, context.Draws.Average(copy => copy.Baseline), 0.8f);
        Assert.Equal(4, Math.Sqrt(context.Draws.Average(copy => Math.Pow(copy.X - 10, 2))), 0.6);
    }

    [Theory]
    [InlineData(0f, 255, 1)]
    [InlineData(4f, 0, 0)]
    [InlineData(1e30f, 255, 0)]
    public void Copies_are_drawn_only_where_a_shadow_is_blurred_and_shows(float deviation, byte alpha, int draws)
    {
        var context = new ContextWithoutBlur();
        using ShapedText text = NewText();

        ((IShapedTextContext)context).DrawShadow(text, 10, 20, new Color(255, 0, 0, alpha), deviation);

        Assert.Equal(draws, context.Draws.Count);
    }

    // Where two fifths of the copies lie on each other the shadow has two fifths of its own strength.
    [Theory]
    [InlineData(255, 1)]
    [InlineData(255, 6)]
    [InlineData(128, 2)]
    [InlineData(51, 4)]
    [InlineData(10, 4)]
    public void Copies_of_a_shadow_add_up_to_its_strength(byte alpha, float sigma)
    {
        (int count, Color color) = ScatteredShadow.Copies(new Color(1, 2, 3, alpha), sigma);

        double strength = 1 - Math.Pow(1 - color.A / 255.0, 0.4 * count);
        Assert.Equal(0.4 * alpha / 255, strength, 0.02);
        Assert.InRange(count, 1, 32);
    }

    // The ink and three deviations around it, out to whole pixels of the picture. A wide blur's picture has four pixels to
    // the deviation, whatever the zoom.
    [Theory]
    [InlineData(2f, 1f, -14f, -26f, 128, 44, 1f)]
    [InlineData(2f, 1.25f, -14.4f, -26.4f, 161, 56, 1.25f)]
    [InlineData(0f, 1f, -8f, -20f, 116, 32, 1f)]
    [InlineData(20f, 1f, -70f, -80f, 48, 31, 0.2f)]
    [InlineData(20f, 2f, -70f, -80f, 48, 31, 0.2f)]
    public void A_shadows_picture_holds_the_text_and_its_blur(
        float deviation,
        float zoom,
        float left,
        float top,
        int width,
        int height,
        float scale
    ) =>
        Assert.Equal(new TextShadowArea(left, top, width, height, scale), AreaOf(deviation, Matrix3x2.CreateScale(zoom) * Place));

    [Fact]
    public void A_text_that_turns_keeps_its_shadows_picture()
    {
        for (int degrees = 15; degrees < 360; degrees += 15)
            Assert.Equal(AreaOf(2, Place), AreaOf(2, Matrix3x2.CreateRotation(degrees * MathF.PI / 180) * Place));
    }

    // The target is 1,000 pixels wide; the picture reaches from 14 before the text's start to 114 after it.
    [Theory]
    [InlineData(1013f, true)]
    [InlineData(1014f, false)]
    [InlineData(-113f, true)]
    [InlineData(-114f, false)]
    public void A_shadow_that_does_not_show_gets_no_picture(float x, bool shows) =>
        Assert.Equal(shows, AreaOf(2, Matrix3x2.CreateTranslation(x, 60)) is not null);

    [Fact]
    public void A_blur_or_a_transform_that_no_picture_can_have_gets_none()
    {
        Assert.Null(AreaOf(float.PositiveInfinity, Place));
        Assert.Null(AreaOf(1e30f, Place));
        Assert.Null(AreaOf(2, Matrix3x2.CreateScale(0, 1) * Place));
        Assert.Null(AreaOf(2, Matrix3x2.CreateScale(float.NaN) * Place));
    }

    // Steps of 128 pixels, about an eighth of the 1,000 that show, and the blur's 6 on each side.
    [Fact]
    public void A_line_far_longer_than_the_screen_has_a_picture_of_what_shows_which_scrolling_keeps()
    {
        static TextShadowArea? At(float x) =>
            TextShadowArea.Of((-8, -20, 8_000_008, 12), 2, Matrix3x2.CreateTranslation(x, 60), 1000, 700, 16384);

        Assert.Equal(new TextShadowArea(3_999_994, -26, 1036, 44, 1), At(-4_000_000));
        Assert.Equal(At(-4_000_000), At(-4_000_020));
    }

    [Fact]
    public void A_picture_past_the_limits_is_made_smaller_and_still_covers_what_shows()
    {
        // A 4K screen at a scale of 3 shows 0 to 1280 and -900 to -180 of this text.
        Matrix3x2 threefold = Matrix3x2.CreateScale(3) * Matrix3x2.CreateTranslation(0, 2700);
        TextShadowArea large = Assert.NotNull(TextShadowArea.Of((-300, -900, 3000, 300), 1, threefold, 3840, 2160, 16384));
        Assert.InRange(large.Width * large.Height, 4_000_000, 4_300_000);
        Assert.True(large.Left <= 0 && large.Left + large.Width / large.Scale >= 1280);
        Assert.True(large.Top <= -900 && large.Top + large.Height / large.Scale >= -180);

        // 3,028 pixels with the blur, where a bitmap has at most 2,048 on a side.
        TextShadowArea wide = Assert.NotNull(TextShadowArea.Of((-8, -20, 3008, 12), 2, Place, 4000, 700, 2048));
        Assert.Equal(2048, wide.Width);
        Assert.Equal(2048 / 3028f, wide.Scale, 0.001f);
    }

    [Fact]
    public void A_shadows_picture_goes_with_its_text_or_when_it_was_not_drawn_for_a_while()
    {
        var released = new List<IntPtr>();
        var pictures = new TextShadowCache(100, released.Add);
        using ShapedText drawn = NewText();
        ShapedText gone = NewText();
        using ShapedText unseen = NewText();
        pictures.BeginFrame();
        Assert.True(pictures.Add(KeyOf(drawn), 1, 10));
        Assert.True(pictures.Add(KeyOf(gone), 2, 10));
        Assert.True(pictures.Add(KeyOf(unseen), 3, 10));

        gone.Dispose();
        pictures.BeginFrame();
        Assert.Equal([2], released);

        for (int frame = 0; frame < TextShadowCache.MostIdleFrames; frame++)
        {
            Assert.True(pictures.TryGet(KeyOf(drawn), out IntPtr picture));
            Assert.Equal((IntPtr)1, picture);
            pictures.BeginFrame();
        }
        Assert.Equal([2, 3], released);
        Assert.Equal((1, 10L), (pictures.Count, pictures.Bytes));

        pictures.Clear();
        Assert.Equal([2, 3, 1], released);
        Assert.Equal((0, 0L), (pictures.Count, pictures.Bytes));
    }

    // Letting go of a picture that every frame draws would have it made again in every frame.
    [Fact]
    public void A_picture_makes_room_only_when_neither_this_frame_nor_the_last_drew_it()
    {
        var released = new List<IntPtr>();
        var pictures = new TextShadowCache(100, released.Add);
        using ShapedText first = NewText();
        using ShapedText second = NewText();
        using ShapedText third = NewText();
        pictures.BeginFrame();
        Assert.True(pictures.Add(KeyOf(first), 1, 60));
        Assert.True(pictures.Add(KeyOf(second), 2, 40));
        Assert.False(pictures.Add(KeyOf(third), 3, 10));

        pictures.BeginFrame();
        Assert.True(pictures.TryGet(KeyOf(second), out _));
        Assert.False(pictures.Add(KeyOf(third), 3, 10));
        Assert.Empty(released);

        pictures.BeginFrame();
        Assert.True(pictures.TryGet(KeyOf(second), out _));
        Assert.True(pictures.Add(KeyOf(third), 3, 10));
        Assert.Equal([1], released);
        Assert.Equal((2, 50L), (pictures.Count, pictures.Bytes));
    }

    // A script that animates 500 small shadows makes that many textures in every frame.
    [Fact]
    public void Pictures_no_longer_drawn_are_limited_in_number_but_not_those_a_frame_shows()
    {
        var pictures = new TextShadowCache(long.MaxValue, static _ => { });
        using ShapedText text = NewText();
        for (int i = 0; i < 2500; i++)
        {
            if (i % 500 == 0)
                pictures.BeginFrame();
            Assert.True(pictures.Add(KeyOf(text, color: i), i, 1));
        }
        Assert.Equal(TextShadowCache.MostPictures, pictures.Count);

        pictures.Clear();
        for (int i = 0; i < 2500; i++)
            Assert.True(pictures.Add(KeyOf(text, color: i), i, 1));
        Assert.Equal(2500, pictures.Count);
    }

    private static ShapedText NewText() => new([], [], 8, 2, 30);

    private static TextShadowCache.Key KeyOf(ShapedText text, int color = 0) =>
        new(text, color, 2, new TextShadowArea(0, 0, 1, 1, 1));

    // On a target of 1,000 by 700 pixels.
    private static TextShadowArea? AreaOf(float deviation, Matrix3x2 toPixels) =>
        TextShadowArea.Of(Ink, deviation, toPixels, 1000, 700, 16384);
}

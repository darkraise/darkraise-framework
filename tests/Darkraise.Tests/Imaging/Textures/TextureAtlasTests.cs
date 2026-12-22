using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Textures;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Textures;

public sealed class TextureAtlasTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Every_image_lands_whole_in_its_own_rectangle()
    {
        (int Width, int Height)[] sizes = [(10, 6), (3, 12), (7, 7), (1, 1), (16, 2), (5, 9), (10, 6)];
        PixelBuffer[] images =
        [
            .. sizes.Select(
                (size, i) => TextureImages.Make(size.Width, size.Height, (x, y) => ((byte)(i * 30), (byte)x, (byte)y, 255))
            ),
        ];
        try
        {
            foreach (int padding in new[] { 0, 2 })
            {
                TextureAtlasResult result = TextureAtlas.Pack(images, padding, cancellationToken: Ct);
                using PixelBuffer atlas = result.Atlas;

                Assert.Equal(images.Length, result.Rects.Count);
                for (int i = 0; i < images.Length; i++)
                {
                    RectI rect = result.Rects[i];
                    Assert.Equal((sizes[i].Width, sizes[i].Height), (rect.Width, rect.Height));
                    Assert.True(rect.X >= padding && rect.Y >= padding);
                    Assert.True(rect.Right + padding <= atlas.Width && rect.Bottom + padding <= atlas.Height);
                    Assert.Equal(
                        (i * 30, rect.Width - 1, rect.Height - 1, 255),
                        TextureImages.At(atlas, rect.Right - 1, rect.Bottom - 1)
                    );
                    Assert.Equal((i * 30, 0, 0, 255), TextureImages.At(atlas, rect.X, rect.Y));
                    for (int j = 0; j < i; j++)
                    {
                        // The padded cells do not overlap either.
                        Assert.True(
                            RectI.Intersect(Cell(rect, padding), Cell(result.Rects[j], padding)).IsEmpty,
                            $"images {j} and {i} overlap"
                        );
                    }
                }
            }
        }
        finally
        {
            foreach (PixelBuffer image in images)
                image.Dispose();
        }

        static RectI Cell(RectI rect, int padding) =>
            new(rect.X - padding, rect.Y - padding, rect.Width + (2 * padding), rect.Height + (2 * padding));
    }

    [Fact]
    public void Padding_repeats_the_edge_pixels()
    {
        using PixelBuffer image = TextureImages.Make(4, 4, (x, y) => ((byte)(50 + x), (byte)(60 + y), 0, 255));

        TextureAtlasResult result = TextureAtlas.Pack([image], 3, cancellationToken: Ct);
        using PixelBuffer atlas = result.Atlas;

        Assert.Equal(new RectI(3, 3, 4, 4), result.Rects[0]);
        Assert.Equal((10, 10), (atlas.Width, atlas.Height));
        Assert.Equal((50, 60, 0, 255), TextureImages.At(atlas, 0, 0));
        Assert.Equal((53, 63, 0, 255), TextureImages.At(atlas, 9, 9));
        Assert.Equal((51, 60, 0, 255), TextureImages.At(atlas, 4, 1));
    }

    [Fact]
    public void Power_of_two_rounds_both_sides_up_and_the_rest_is_transparent()
    {
        using PixelBuffer a = TextureImages.Solid(20, 20, 1, 2, 3);
        using PixelBuffer b = TextureImages.Solid(30, 9, 4, 5, 6);

        TextureAtlasResult result = TextureAtlas.Pack([a, b], 1, powerOfTwo: true, Ct);
        using PixelBuffer atlas = result.Atlas;

        Assert.Equal(0, atlas.Width & (atlas.Width - 1));
        Assert.Equal(0, atlas.Height & (atlas.Height - 1));
        Assert.Equal((0, 0, 0, 0), TextureImages.At(atlas, atlas.Width - 1, atlas.Height - 1));
    }

    [Fact]
    public void Other_formats_are_converted_and_bad_arguments_refused()
    {
        using PixelBuffer gray = TextureImages.Gray(3, 3, (_, _) => 77);
        TextureAtlasResult result = TextureAtlas.Pack([gray], cancellationToken: Ct);
        using PixelBuffer atlas = result.Atlas;
        Assert.Equal(PixelFormat.Rgba8, atlas.Format);
        Assert.Equal((77, 77, 77, 255), TextureImages.At(atlas, 1, 1));

        Assert.Throws<ArgumentException>(() => TextureAtlas.Pack([], cancellationToken: Ct));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextureAtlas.Pack([gray], -1, cancellationToken: Ct));
        Assert.Throws<ArgumentException>(() => TextureAtlas.Pack([gray, null!], cancellationToken: Ct));
    }
}

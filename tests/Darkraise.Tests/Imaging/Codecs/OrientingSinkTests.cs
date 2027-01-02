using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed class OrientingSinkTests
{
    private const int StoredWidth = 3;
    private const int StoredHeight = 2;

    // SurfaceIngest.WriteBandOriented's result for the stored 3x2 image whose pixel (x, y) is 10y + x, captured
    // before the transform moved; rows of the oriented image, top to bottom.
    private static readonly int[][] Expected =
    [
        [0, 1, 2, 10, 11, 12],
        [2, 1, 0, 12, 11, 10],
        [12, 11, 10, 2, 1, 0],
        [10, 11, 12, 0, 1, 2],
        [0, 10, 1, 11, 2, 12],
        [10, 0, 11, 1, 12, 2],
        [12, 2, 11, 1, 10, 0],
        [2, 12, 1, 11, 0, 10],
    ];

    public static TheoryData<int, string> OrientationsAndFormats()
    {
        var data = new TheoryData<int, string>();
        for (int exif = 1; exif <= 8; exif++)
        {
            foreach (string format in new[] { "Rgba8", "Gray8", "Rgb16" })
                data.Add(exif, format);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(OrientationsAndFormats))]
    public void Writes_rows_upright(int exif, string formatName)
    {
        PixelFormat format = FormatNamed(formatName);
        bool transposed = exif >= 5;
        using PixelBuffer target = transposed
            ? PixelBuffer.Allocate(StoredHeight, StoredWidth, format)
            : PixelBuffer.Allocate(StoredWidth, StoredHeight, format);

        Orient(target, exif, format);

        Assert.Equal(Expected[exif - 1], Values(target));
        Assert.Equal(1, target.Orientation);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    [InlineData(-1)]
    public void Values_outside_one_to_eight_are_identity(int orientation)
    {
        using PixelBuffer target = PixelBuffer.Allocate(StoredWidth, StoredHeight, PixelFormat.Rgba8);

        Orient(target, orientation, PixelFormat.Rgba8);

        Assert.Equal(Expected[0], Values(target));
    }

    [Fact]
    public void Refuses_a_mismatched_header()
    {
        using PixelBuffer target = PixelBuffer.Allocate(StoredWidth, StoredHeight, PixelFormat.Rgba8);
        var sink = new OrientingSink(target, 6);
        var header = new ImageHeader(
            new SizeI(StoredWidth, StoredHeight),
            PixelFormat.Rgba8,
            6,
            null,
            new RectI(0, 0, StoredWidth, StoredHeight)
        );

        Assert.Throws<ArgumentException>(() => sink.Begin(header));
    }

    private static PixelFormat FormatNamed(string name) =>
        name switch
        {
            "Rgba8" => PixelFormat.Rgba8,
            "Gray8" => PixelFormat.Gray8,
            "Rgb16" => PixelFormat.Rgb16,
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

    // Every byte of a pixel carries its value, so a scatter that splits or reorders a pixel's bytes is caught too.
    private static void Orient(PixelBuffer target, int orientation, PixelFormat format)
    {
        int bpp = format.BytesPerPixel(0);
        // A padded stride proves the sink honours the caller's stride.
        int stride = (StoredWidth * bpp) + 3;
        var sink = new OrientingSink(target, orientation);
        sink.Begin(
            new ImageHeader(
                new SizeI(StoredWidth, StoredHeight),
                format,
                orientation,
                null,
                new RectI(0, 0, StoredWidth, StoredHeight)
            )
        );
        for (int y = 0; y < StoredHeight; y++)
        {
            byte[] row = new byte[stride];
            for (int x = 0; x < StoredWidth; x++)
                row.AsSpan(x * bpp, bpp).Fill((byte)((10 * y) + x));
            sink.WriteRows(0, y, 1, row, stride);
        }
    }

    private static int[] Values(PixelBuffer buffer)
    {
        int bpp = buffer.Format.BytesPerPixel(0);
        var values = new List<int>();
        for (int y = 0; y < buffer.Height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < buffer.Width; x++)
            {
                byte[] pixel = row.Slice(x * bpp, bpp).ToArray();
                Assert.All(pixel, b => Assert.Equal(pixel[0], b));
                values.Add(pixel[0]);
            }
        }

        return values.ToArray();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(6)]
    public void Upright_keeps_the_colour_profile(int orientation)
    {
        byte[] profile = [1, 2, 3];
        PixelBuffer picture = PixelBuffer.Allocate(3, 2, PixelFormat.Rgba8);
        picture.Orientation = orientation;
        picture.IccProfile = profile;

        using PixelBuffer upright = OrientingSink.Upright(picture);

        Assert.Equal(1, upright.Orientation);
        Assert.Equal(profile, upright.IccProfile);
    }
}

using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Tests.Video.Encoders;
using Darkraise.Transcoding;
using Darkraise.Video;
using Darkraise.Video.Encoders;

namespace Darkraise.Tests.Transcoding;

public sealed class PictureScalerTests
{
    private static readonly CicpColour s_color = new(1, 1, 1, false);

    // A slope says exactly where each sample was taken from: also those of the colours, which stand at the first of two columns.
    [Theory]
    [InlineData(ChromaFormat.Yuv420, 0)]
    [InlineData(ChromaFormat.Yuv420, 90)]
    [InlineData(ChromaFormat.Yuv420, 180)]
    [InlineData(ChromaFormat.Yuv420, 270)]
    [InlineData(ChromaFormat.Yuv422, 0)]
    [InlineData(ChromaFormat.Yuv422, 90)]
    [InlineData(ChromaFormat.Yuv444, 0)]
    [InlineData(ChromaFormat.Yuv444, 270)]
    [InlineData(ChromaFormat.Yuv440, 180)]
    public void Each_sample_is_taken_from_its_place(ChromaFormat chroma, int rotation)
    {
        const int Width = 160,
            Height = 120,
            Edge = 6;
        (int width, int height) = rotation is 90 or 270 ? (90, 120) : (120, 90);
        using VideoFrame frame = MakeSlope(Width, Height, chroma);
        var scaler = new PictureScaler(width, height, rotation, s_color, 3);

        using VideoFrame scaled = scaler.Scale(frame, TimeSpan.FromSeconds(3));

        Assert.Equal((width, height, ChromaFormat.Yuv420, 10), (scaled.Width, scaled.Height, scaled.Chroma, scaled.BitDepth));
        Assert.Equal(TimeSpan.FromSeconds(3), scaled.Time);
        for (int plane = 0; plane < 3; plane++)
        {
            ushort[] samples = scaled.ReadPlane(plane);
            (int columns, int rows) = scaled.GetPlaneSize(plane);
            for (int row = Edge; row < rows - Edge; row++)
            {
                for (int column = Edge; column < columns - Edge; column++)
                {
                    // The middle of the sample in the picture, whose sides are 1 long.
                    double x = plane == 0 ? (column + 0.5) / width : (2 * column + 0.5) / width,
                        y = (row + 0.5) / rows;
                    (double fromX, double fromY) = rotation switch
                    {
                        90 => (y, 1 - x),
                        180 => (1 - x, 1 - y),
                        270 => (1 - y, x),
                        _ => (x, y),
                    };
                    Assert.InRange(samples[row * columns + column] - SlopeAt(fromX, fromY), -0.76, 0.76);
                }
            }
        }
    }

    // A plane of colours with an odd width stands for a column more than there is.
    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void Colours_stay_at_their_place_when_the_size_is_odd(int rotation)
    {
        const int Size = 33,
            To = 32;
        using VideoFrame frame = MakeSlope(Size, Size, ChromaFormat.Yuv420);

        using VideoFrame scaled = new PictureScaler(To, To, rotation, s_color, 1).Scale(frame, TimeSpan.Zero);

        ushort[] bright = scaled.ReadPlane(0),
            colour = scaled.ReadPlane(1);
        // Three rows and columns at the edges are made of what is repeated there.
        for (int i = 3; i < To / 2 - 3; i++)
        {
            // The sample of the colours stands at the first of two columns, and between two rows.
            double same = (bright[2 * i * To + 2 * i] + bright[(2 * i + 1) * To + 2 * i]) / 2.0;
            Assert.InRange(colour[i * (To / 2) + i] - same, -2, 2);
        }
    }

    // The first picture says how large all become, and a small file can have a later one of any shape.
    [Fact]
    public void A_picture_of_quite_another_shape_does_not_take_all_memory()
    {
        using VideoFrame frame = MovingPictures.MakeFrame(2, 30_000, 0, 25);
        long before = GC.GetAllocatedBytesForCurrentThread();

        Assert.Throws<ImageLimitExceededException>(() =>
            new PictureScaler(4_000, 2, 0, s_color, 1).Scale(frame, TimeSpan.Zero).Dispose()
        );

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 100_000_000);
        using VideoFrame turned = MovingPictures.MakeFrame(270, 480, 0, 25);
        using VideoFrame scaled = new PictureScaler(480, 270, 0, s_color, 4).Scale(turned, TimeSpan.Zero);
        Assert.Equal(480, scaled.Width);
    }

    [Fact]
    public void A_picture_that_fits_already_is_not_copied()
    {
        using VideoFrame frame = MovingPictures.MakeFrame(64, 48, 0, 25);

        using VideoFrame same = new PictureScaler(64, 48, 0, s_color, 1).Scale(frame, TimeSpan.Zero);

        Assert.Equal(frame.ReadPlane(1), same.ReadPlane(1));
        Assert.Equal(s_color, same.Color);
    }

    [Fact]
    public void Threads_change_nothing()
    {
        using VideoFrame frame = MovingPictures.MakeFrame(320, 256, 5, 25);

        using VideoFrame one = new PictureScaler(202, 162, 0, s_color, 1).Scale(frame, TimeSpan.Zero),
            many = new PictureScaler(202, 162, 0, s_color, 7).Scale(frame, TimeSpan.Zero);

        for (int plane = 0; plane < 3; plane++)
            Assert.Equal(one.ReadPlane(plane), many.ReadPlane(plane));
    }

    // White is 255 in the one and 235 in the other.
    [Fact]
    public void Colours_that_mean_something_else_are_converted()
    {
        var full = new CicpColour(1, 1, 1, true);
        var picture = new Picture<ushort>((64, 64), (32, 32), (32, 32));
        picture.Planes[0].AsSpan().Fill(255);
        picture.Planes[1].AsSpan().Fill(128);
        picture.Planes[2].AsSpan().Fill(128);
        using var frame = new VideoFrame(picture, 64, 64, 8, ChromaFormat.Yuv420, full);

        using VideoFrame scaled = new PictureScaler(32, 32, 0, s_color, 1).Scale(frame, TimeSpan.Zero);

        Assert.All(scaled.ReadPlane(0), sample => Assert.Equal(235, sample));
        Assert.All(scaled.ReadPlane(1), sample => Assert.Equal(128, sample));
    }

    // One that tells only which numbers are black and white leaves the rest to the video.
    [Theory]
    [InlineData(null)]
    [InlineData(2)]
    public void Pictures_that_tell_no_colours_have_those_of_the_video(int? matrix)
    {
        var small = new CicpColour(6, 6, 6, false);
        using VideoFrame told = Make(small),
            untold = Make(matrix is { } own ? new CicpColour(2, 2, own, false) : null);
        var scaler = new PictureScaler(48, 32, 0, s_color, 1) { Source = small };

        using VideoFrame expected = scaler.Scale(told, TimeSpan.Zero),
            scaled = scaler.Scale(untold, TimeSpan.Zero);

        Assert.NotEqual(told.ReadPlane(0)[0], expected.ReadPlane(0)[0]);
        for (int plane = 0; plane < 3; plane++)
            Assert.Equal(expected.ReadPlane(plane), scaled.ReadPlane(plane));

        static VideoFrame Make(CicpColour? color)
        {
            var picture = new Picture<ushort>((96, 64), (48, 32), (48, 32));
            picture.Planes[0].AsSpan().Fill(100);
            picture.Planes[1].AsSpan().Fill(90);
            picture.Planes[2].AsSpan().Fill(200);
            return new VideoFrame(picture, 96, 64, 8, ChromaFormat.Yuv420, color);
        }
    }

    [Fact]
    public void Grey_pictures_get_colours_without_any()
    {
        var picture = new Picture<ushort>((64, 64));
        picture.Planes[0].AsSpan().Fill(500);
        using var frame = new VideoFrame(picture, 64, 64, 10, ChromaFormat.Monochrome, null);

        using VideoFrame scaled = new PictureScaler(32, 48, 0, s_color, 1).Scale(frame, TimeSpan.Zero);

        Assert.All(scaled.ReadPlane(0), sample => Assert.Equal(500, sample));
        Assert.All(scaled.ReadPlane(2), sample => Assert.Equal(512, sample));
    }

    [Theory]
    [InlineData(1920, 1080, null, 480, 854, 480)]
    [InlineData(1920, 1080, 640, 480, 640, 360)]
    [InlineData(1080, 1920, null, 480, 270, 480)]
    [InlineData(640, 360, null, 1080, 640, 360)]
    [InlineData(853, 481, null, null, 852, 480)]
    [InlineData(1000, 1000, 333, null, 332, 334)]
    [InlineData(4000, 2, 100, null, 100, 2)]
    public void Pictures_keep_their_shape_and_never_grow(int width, int height, int? most, int? highest, int wanted, int high) =>
        Assert.Equal((wanted, high), PictureFeed.SizeOf(most, highest, (width, height)));

    private static double SlopeAt(double x, double y) => 100 + 500 * x + 300 * y;

    private static VideoFrame MakeSlope(int width, int height, ChromaFormat chroma)
    {
        bool isNarrow = chroma is ChromaFormat.Yuv420 or ChromaFormat.Yuv422,
            isLow = chroma is ChromaFormat.Yuv420 or ChromaFormat.Yuv440;
        (int, int) color = (isNarrow ? (width + 1) / 2 : width, isLow ? (height + 1) / 2 : height);
        var picture = new Picture<ushort>((width, height), color, color);
        for (int plane = 0; plane < 3; plane++)
        {
            (int columns, int rows) = picture.Sizes[plane];
            for (int i = 0; i < columns * rows; i++)
            {
                double x = plane > 0 && isNarrow ? (2 * (i % columns) + 0.5) / width : (i % columns + 0.5) / width;
                double y = plane > 0 && isLow ? (2 * (i / columns) + 1.0) / height : (i / columns + 0.5) / height;
                picture.Planes[plane][i] = (ushort)Math.Round(SlopeAt(x, y));
            }
        }

        return new VideoFrame(picture, width, height, 10, chroma, s_color);
    }
}

using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Serving;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Serving;

public sealed class ServePlannerTests
{
    private static readonly CodecRegistry Codecs = CodecRegistry.CreateDefault();

    [Theory]
    [InlineData(4000, 3000, 1, ResizeMode.Fit, 1024, 1024, false, 1024, 768)]
    [InlineData(4000, 3000, 1, ResizeMode.Cover, 1024, 1024, false, 1024, 1024)]
    [InlineData(400, 300, 1, ResizeMode.Fit, 1024, 1024, false, 400, 300)]
    [InlineData(400, 300, 1, ResizeMode.Cover, 1024, 1024, false, 400, 300)]
    [InlineData(400, 300, 1, ResizeMode.Fit, 1024, 1024, true, 1024, 768)]
    [InlineData(2000, 300, 1, ResizeMode.Cover, 1024, 1024, false, 1024, 300)]
    [InlineData(4000, 3000, 1, ResizeMode.Exact, 50, 70, false, 50, 70)]
    [InlineData(400, 300, 1, ResizeMode.Exact, 5000, 70, false, 5000, 70)]
    [InlineData(1000, 10, 1, ResizeMode.Cover, 1, 1000, true, 1, 1000)]
    [InlineData(3, 1000, 1, ResizeMode.Fit, 1000, 1, false, 1, 1)]
    [InlineData(4000, 3000, 6, ResizeMode.Fit, 1024, 1024, false, 768, 1024)]
    [InlineData(4000, 3000, 8, ResizeMode.Cover, 1024, 512, false, 1024, 512)]
    public void Fit_cover_exact_sizes(
        int width,
        int height,
        int orientation,
        ResizeMode mode,
        int boxWidth,
        int boxHeight,
        bool upscale,
        int expectedWidth,
        int expectedHeight
    )
    {
        ServePlan plan = ServePlanner.Plan(
            Info(width, height, orientation),
            Request(new SizeI(boxWidth, boxHeight), mode, upscale),
            Codecs
        );

        OutputPlan output = Assert.Single(plan.Outputs);
        bool transposed = orientation >= 5;
        Assert.Equal(transposed ? new SizeI(height, width) : new SizeI(width, height), plan.OrientedSize);
        Assert.Equal(orientation, plan.Orientation);
        Assert.Equal(new SizeI(expectedWidth, expectedHeight), output.TargetSize);
        Assert.Equal(
            transposed ? new SizeI(expectedHeight, expectedWidth) : new SizeI(expectedWidth, expectedHeight),
            output.PreOrientationSize
        );
        Assert.Null(output.StoredRegion);
        Assert.Null(output.EncodeFormat);
        Assert.Equal("webp", output.Encoder.Format.Id);
    }

    [Theory]
    [InlineData(4000, 3000, 1024, 1024, 500, 0, 3000, 3000)]
    [InlineData(400, 300, 400, 300, 0, 0, 400, 300)]
    [InlineData(2000, 300, 1024, 300, 488, 0, 1024, 300)]
    [InlineData(300, 2000, 300, 1024, 0, 488, 300, 1024)]
    [InlineData(1000, 10, 1, 1000, 499, 0, 1, 10)]
    [InlineData(10, 1000, 1000, 1, 0, 499, 10, 1)]
    public void Cover_region_is_the_centred_crop(
        int width,
        int height,
        int targetWidth,
        int targetHeight,
        int x,
        int y,
        int regionWidth,
        int regionHeight
    )
    {
        RectI region = ServePlanner.CoverRegion(new SizeI(width, height), new SizeI(targetWidth, targetHeight));

        Assert.Equal(new RectI(x, y, regionWidth, regionHeight), region);
    }

    [Fact]
    public void Target_size_covers_every_output()
    {
        ImageInfo info = Info(8000, 6000, 1) with { FormatId = "jpeg" };
        ServeOutput fit = Output(new SizeI(256, 256), ResizeMode.Fit, upscale: false);
        var request = new ServeRequest
        {
            Outputs = [fit, fit with { Size = new SizeI(512, 512) }, fit with { Size = new SizeI(1024, 1024) }],
        };

        Assert.Equal(new SizeI(1024, 768), ServePlanner.Plan(info, request, Codecs).TargetSize);

        var withCover = request with
        {
            Outputs = [.. request.Outputs, fit with { Size = new SizeI(1024, 1024), Mode = ResizeMode.Cover }],
        };

        Assert.Equal(new SizeI(1366, 1024), ServePlanner.Plan(info, withCover, Codecs).TargetSize);
    }

    [Fact]
    public void Target_size_is_null_when_an_output_needs_the_stored_size()
    {
        ImageInfo info = Info(800, 600, 1);
        var request = Request(new SizeI(800, 600), ResizeMode.Fit, upscale: false);

        Assert.Null(ServePlanner.Plan(info, request, Codecs).TargetSize);
    }

    [Fact]
    public void Target_size_is_in_stored_coordinates()
    {
        // Orientation 6 stores the image 8000 wide and 6000 high; a 768x1024 oriented output is 1024x768 stored.
        ImageInfo info = Info(8000, 6000, 6);
        var request = Request(new SizeI(1024, 1024), ResizeMode.Fit, upscale: false);

        ServePlan plan = ServePlanner.Plan(info, request, Codecs);

        Assert.Equal(new SizeI(768, 1024), plan.Outputs[0].TargetSize);
        Assert.Equal(new SizeI(1024, 768), plan.TargetSize);
    }

    [Fact]
    public void Refuses_a_side_above_the_format_maximum()
    {
        ImageInfo info = Info(20000, 100, 1);
        var request = Request(new SizeI(20000, 20000), ResizeMode.Fit, upscale: true);

        var error = Assert.Throws<LimitExceededException>(() => ServePlanner.Plan(info, request, Codecs));

        Assert.Contains("webp", error.Message, StringComparison.Ordinal);
        Assert.Contains("16,383", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("webp", 16_383)]
    [InlineData("gif", 65_535)]
    [InlineData("avif", 65_536)]
    [InlineData("heic", 1_048_576)]
    [InlineData("jpeg", 65_535)]
    [InlineData("tga", 65_535)]
    [InlineData("ico", 256)]
    [InlineData("cur", 256)]
    [InlineData("png", int.MaxValue)]
    [InlineData("bmp", null)]
    [InlineData("nope", null)]
    public void Format_maximum_sides(string formatId, int? expected)
    {
        Assert.Equal(expected, ServingFormatLimits.MaxSide(formatId));
    }

    [Fact]
    public void Formats_without_alpha()
    {
        Assert.False(ServingFormatLimits.CarriesAlpha("jpeg", PixelFormat.Rgba8, null));
        Assert.False(ServingFormatLimits.CarriesAlpha("pnm", PixelFormat.Rgb8, null));
        Assert.False(ServingFormatLimits.CarriesAlpha("pnm", PixelFormat.Gray8, null));
        Assert.False(ServingFormatLimits.CarriesAlpha("bmp", PixelFormat.Rgb8, null));
        Assert.True(ServingFormatLimits.CarriesAlpha("pnm", PixelFormat.Rgba8, null));
        Assert.True(ServingFormatLimits.CarriesAlpha("bmp", PixelFormat.Bgra8, null));
        Assert.True(ServingFormatLimits.CarriesAlpha("webp", PixelFormat.Rgba8, null));
        var file = new Jpeg2000EncoderOptions();
        var bare = new Jpeg2000EncoderOptions { Container = Jpeg2000Container.Codestream };
        Assert.True(ServingFormatLimits.CarriesAlpha("jpeg2000", PixelFormat.Rgba8, null));
        Assert.True(ServingFormatLimits.CarriesAlpha("jpeg2000", PixelFormat.Rgba8, file));
        Assert.False(ServingFormatLimits.CarriesAlpha("jpeg2000", PixelFormat.Rgba8, bare));
    }

    private static ImageInfo Info(int width, int height, int orientation) =>
        new()
        {
            FormatId = "png",
            Width = width,
            Height = height,
            PixelFormat = PixelFormat.Rgba8,
            BitsPerSample = 8,
            Orientation = orientation,
        };

    private static ServeRequest Request(SizeI size, ResizeMode mode, bool upscale) =>
        new() { Outputs = [Output(size, mode, upscale)] };

    private static ServeOutput Output(SizeI size, ResizeMode mode, bool upscale) =>
        new()
        {
            Destination = Stream.Null,
            FormatId = "webp",
            Size = size,
            Mode = mode,
            AllowUpscale = upscale,
        };
}

using Darkraise.Imaging.Codecs.WebP;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// WebPEncoderOptions' defaults and the range each init accessor checks.
public sealed class WebPEncoderOptionsTests
{
    [Fact]
    public void Defaults()
    {
        var options = new WebPEncoderOptions();

        Assert.False(options.Lossless);
        Assert.Equal(75, options.Quality);
        Assert.Equal(4, options.Effort);
        Assert.False(options.Exact);
        Assert.Equal(0, options.LoopCount);
        Assert.Equal(0, options.MaxKeyframeDistance);
    }

    [Theory]
    [InlineData(nameof(WebPEncoderOptions.Quality), -1)]
    [InlineData(nameof(WebPEncoderOptions.Quality), 101)]
    [InlineData(nameof(WebPEncoderOptions.Effort), -1)]
    [InlineData(nameof(WebPEncoderOptions.Effort), 7)]
    [InlineData(nameof(WebPEncoderOptions.LoopCount), -1)]
    [InlineData(nameof(WebPEncoderOptions.LoopCount), 65_536)]
    [InlineData(nameof(WebPEncoderOptions.MaxKeyframeDistance), -1)]
    public void Out_of_range_refused(string property, int value)
    {
        var thrown = Assert.Throws<ArgumentOutOfRangeException>(() => With(property, value));
        Assert.Equal(property, thrown.ParamName);
    }

    [Theory]
    [InlineData(nameof(WebPEncoderOptions.Quality), 0)]
    [InlineData(nameof(WebPEncoderOptions.Quality), 100)]
    [InlineData(nameof(WebPEncoderOptions.Effort), 0)]
    [InlineData(nameof(WebPEncoderOptions.Effort), 6)]
    [InlineData(nameof(WebPEncoderOptions.LoopCount), 65_535)]
    [InlineData(nameof(WebPEncoderOptions.MaxKeyframeDistance), int.MaxValue)]
    public void In_range_accepted(string property, int value)
    {
        WebPEncoderOptions options = With(property, value);
        int read = property switch
        {
            nameof(WebPEncoderOptions.Quality) => options.Quality,
            nameof(WebPEncoderOptions.Effort) => options.Effort,
            nameof(WebPEncoderOptions.LoopCount) => options.LoopCount,
            _ => options.MaxKeyframeDistance,
        };
        Assert.Equal(value, read);
    }

    private static WebPEncoderOptions With(string property, int value) =>
        property switch
        {
            nameof(WebPEncoderOptions.Quality) => new WebPEncoderOptions { Quality = value },
            nameof(WebPEncoderOptions.Effort) => new WebPEncoderOptions { Effort = value },
            nameof(WebPEncoderOptions.LoopCount) => new WebPEncoderOptions { LoopCount = value },
            nameof(WebPEncoderOptions.MaxKeyframeDistance) => new WebPEncoderOptions { MaxKeyframeDistance = value },
            _ => throw new ArgumentOutOfRangeException(nameof(property), property, null),
        };
}

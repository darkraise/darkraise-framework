using Darkraise.Imaging.Resampling;
using Xunit;

namespace Darkraise.Imaging.Tests.Resampling;

public sealed class ResampleKernelTableTests
{
    public static TheoryData<ResampleFilter, double, double> KernelValues =>
        new()
        {
            { ResampleFilter.Box, 0.25, 1.0 },
            { ResampleFilter.Box, 0.5, 0.5 },
            { ResampleFilter.Box, 0.75, 0.0 },
            { ResampleFilter.Bilinear, 0.25, 0.75 },
            { ResampleFilter.Bicubic, 0.5, 0.5625 },
            { ResampleFilter.Bicubic, 1.5, -0.0625 },
            { ResampleFilter.Mitchell, 0.0, 8.0 / 9.0 },
            { ResampleFilter.Mitchell, 1.0, 1.0 / 18.0 },
            { ResampleFilter.Mitchell, 1.5, -5.0 / 144.0 },
            { ResampleFilter.Lanczos3, 0.0, 1.0 },
            { ResampleFilter.Lanczos3, 1.0, 0.0 },
            { ResampleFilter.Lanczos3, 1.5, -4.0 / (3.0 * Math.PI * Math.PI) },
        };

    [Theory]
    [MemberData(nameof(KernelValues))]
    public void Kernel_values_match_the_formulas(ResampleFilter filter, double distance, double expected)
    {
        Assert.Equal(expected, ResampleKernel.Evaluate(filter, distance), 1e-12);
        Assert.Equal(expected, ResampleKernel.Evaluate(filter, -distance), 1e-12);
    }

    [Theory]
    [InlineData(ResampleFilter.Box)]
    [InlineData(ResampleFilter.Bilinear)]
    [InlineData(ResampleFilter.Bicubic)]
    [InlineData(ResampleFilter.Mitchell)]
    [InlineData(ResampleFilter.Lanczos3)]
    public void Kernel_values_are_zero_from_the_radius_on(ResampleFilter filter)
    {
        double radius = ResampleKernel.Radius(filter);
        double atRadius = filter == ResampleFilter.Box ? 0.5 : 0.0;

        Assert.Equal(atRadius, ResampleKernel.Evaluate(filter, radius), 1e-12);
        Assert.Equal(atRadius, ResampleKernel.Evaluate(filter, -radius), 1e-12);
        foreach (double beyond in new[] { 0.125, 0.5, 1.0, 40.0 })
        {
            Assert.Equal(0.0, ResampleKernel.Evaluate(filter, radius + beyond));
            Assert.Equal(0.0, ResampleKernel.Evaluate(filter, -radius - beyond));
        }
    }

    [Fact]
    public void Radii_and_enum_values()
    {
        Assert.Equal(0.5, ResampleKernel.Radius(ResampleFilter.Box));
        Assert.Equal(1.0, ResampleKernel.Radius(ResampleFilter.Bilinear));
        Assert.Equal(2.0, ResampleKernel.Radius(ResampleFilter.Bicubic));
        Assert.Equal(2.0, ResampleKernel.Radius(ResampleFilter.Mitchell));
        Assert.Equal(3.0, ResampleKernel.Radius(ResampleFilter.Lanczos3));

        Assert.Equal(0, (byte)ResampleFilter.Nearest);
        Assert.Equal(1, (byte)ResampleFilter.Bilinear);
        Assert.Equal(2, (byte)ResampleFilter.Bicubic);
        Assert.Equal(3, (byte)ResampleFilter.Lanczos3);
        Assert.Equal(4, (byte)ResampleFilter.Box);
        Assert.Equal(5, (byte)ResampleFilter.Mitchell);
        Assert.Equal(6, Enum.GetValues<ResampleFilter>().Length);

        // What the tile resampler's table returns for Nearest: radius 0 and the triangle's value.
        Assert.Equal(0.0, ResampleKernel.Radius(ResampleFilter.Nearest));
        Assert.Equal(1.0, ResampleKernel.Evaluate(ResampleFilter.Nearest, 0.0));
        Assert.Equal(0.75, ResampleKernel.Evaluate(ResampleFilter.Nearest, 0.25));
        Assert.Equal(0.5, ResampleKernel.Evaluate(ResampleFilter.Nearest, 0.5));
    }

    [Fact]
    public void Options_defaults()
    {
        ResampleOptions options = new();

        Assert.Equal(ResampleFilter.Lanczos3, options.Filter);
        Assert.False(options.LinearLight);
        Assert.Null(options.SourceRegion);
    }
}

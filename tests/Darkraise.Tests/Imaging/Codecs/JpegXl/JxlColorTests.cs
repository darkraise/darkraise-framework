using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// D5: an XYB image whose original is an embedded ICC profile is delivered in sRGB, and DecodeToProfile with the file's
// own profile (Identify's) gives its original space: djxl's linear-sRGB reference converted to that profile. The
// conversion reads the image's native rows, 8-bit sRGB with libjxl's ordered dither, so the bounds are the suite's
// limits plus two 8-bit levels on the peak (dither and rounding) and one on the RMSE; a wrong profile anywhere in the
// chain misses by tenths.
[Trait("Category", "Conformance")]
public sealed class JxlColorTests
{
    [Fact]
    public void An_xyb_image_reaches_its_embedded_profile_through_DecodeToProfile()
    {
        var corpus = JxlCorpus.Load("jpeg-xl-full");
        var row = corpus.Cases.Single(candidate => JxlCorpus.Id(candidate) == "grayscale");
        var file = corpus.Read(row, "input.jxl");
        if (file.Data is null)
            Assert.Skip(file.SkipReason!);
        var token = TestContext.Current.CancellationToken;
        var registry = CodecRegistry.CreateDefault();
        using IByteSource source = ByteSource.FromMemory(file.Data);
        byte[] embedded = Assert.IsType<byte[]>(registry.Identify(source, cancellationToken: token).IccProfile);
        Assert.Equal(corpus.Read(row, "original.icc").Data, embedded);
        var original = ColorProfile.Parse(embedded, cancellationToken: token);
        var format = new PixelFormat(ColorModel.Gray, SampleType.Float32);

        using PixelBuffer decoded = registry.DecodeToProfile(
            source,
            original,
            out ColorConversionOutcome outcome,
            options: new ColorConversionOptions { TargetFormat = format },
            cancellationToken: token
        );

        Assert.Equal(ColorConversionOutcome.Converted, outcome);
        var reference = NpyReader.Read(corpus.PathOf(row, "reference_image.npy"));
        int height = reference.Shape[1];
        int width = reference.Shape[2];
        Assert.Equal((width, height), (decoded.Width, decoded.Height));
        Assert.Equal(1, reference.Shape[3]);
        var linear = ColorProfile.Parse(corpus.Read(row, "reference.icc").Data!, cancellationToken: token);
        var expected = new float[width * height];
        ColorTransform
            .Create(linear, format, original, format)
            .Transform(
                MemoryMarshal.AsBytes(reference.Samples.AsSpan(0, width * height)),
                MemoryMarshal.AsBytes(expected.AsSpan()),
                width * height
            );

        double peak = 0;
        double squares = 0;
        for (int y = 0; y < height; y++)
        {
            var samples = MemoryMarshal.Cast<byte, float>(decoded.GetRow(0, y));
            for (int x = 0; x < width; x++)
            {
                double difference = samples[x] - expected[(y * width) + x];
                peak = Math.Max(peak, Math.Abs(difference));
                squares += difference * difference;
            }
        }

        const double Level = 1.0 / 255;
        var limit = row.GetProperty("frames")[0];
        double rms = Math.Sqrt(squares / (width * height));
        Assert.True(
            peak <= limit.GetProperty("peak_error").GetDouble() + (2 * Level)
                && rms <= limit.GetProperty("rms_error").GetDouble() + Level,
            $"peak {peak}, rms {rms}, limits {limit}"
        );
    }
}

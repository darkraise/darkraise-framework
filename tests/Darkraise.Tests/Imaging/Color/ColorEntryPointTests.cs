using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Color;

public sealed class ColorEntryPointTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void DecodeToProfile_equals_the_transform_of_the_plain_decode()
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        byte[] adobe = ColorProfile.AdobeRgbCompatible.ToIcc().ToArray();
        AssertConvertsLikeTheTransform(registry, JpegIccFixture.WithProfile(GradientJpeg(registry), adobe), adobe);

        using (PixelBuffer gray = PixelBuffer.Allocate(16, 16, PixelFormat.Gray8))
        {
            for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                gray.GetRow(0, y)[x] = (byte)((y * 16) + x);
            byte[] gamma = IccProfileBuilder.Gray(2.2).Build();
            AssertConvertsLikeTheTransform(registry, PngIccFixture.WithProfile(gray, gamma), gamma);
        }

        using PixelBuffer planar = PixelBuffer.Allocate(8, 8, PixelFormat.YCbCr420Planar8);
        Assert.Throws<NotSupportedException>(() => ColorConverter.Convert(planar, ColorProfile.SRgb, cancellationToken: Ct));
        Assert.Throws<NotSupportedException>(() =>
            ColorConverter.Convert(planar, ColorProfile.SRgb, out _, cancellationToken: Ct)
        );

        ConformanceCase cmyk = ConformanceManifest
            .Load(VerificationAssets.Path("conformance/jpeg/manifest.json"))
            .Cases.First(c => c.Id.Contains("cmyk", StringComparison.Ordinal));
        byte[] jpeg = File.ReadAllBytes(VerificationAssets.Path("conformance/jpeg/" + cmyk.Input));
        byte[] table = IccCorpus.ReadFile("cases/profiles/cmyk-lut16.icc");
        Assert.SkipWhen(IsLfsPointer(jpeg) || IsLfsPointer(table), "the conformance LFS objects are not fetched");
        AssertConvertsLikeTheTransform(registry, JpegIccFixture.WithProfile(jpeg, table), table);
    }

    [Fact]
    public void A_plain_decode_keeps_the_stored_pixels_and_the_profile()
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        byte[] jpeg = GradientJpeg(registry);
        byte[] adobe = ColorProfile.AdobeRgbCompatible.ToIcc().ToArray();

        using PixelBuffer untagged = registry.DecodeToBuffer(ByteSource.FromMemory(jpeg), cancellationToken: Ct);
        using PixelBuffer tagged = registry.DecodeToBuffer(
            ByteSource.FromMemory(JpegIccFixture.WithProfile(jpeg, adobe)),
            cancellationToken: Ct
        );

        Assert.Null(untagged.IccProfile);
        Assert.Equal(adobe, tagged.IccProfile);
        Assert.Equal(untagged.Format, tagged.Format);
        Assert.Equal(Rows(untagged), Rows(tagged));
    }

    private static void AssertConvertsLikeTheTransform(CodecRegistry registry, byte[] file, byte[] icc)
    {
        using PixelBuffer plain = registry.DecodeToBuffer(ByteSource.FromMemory(file), cancellationToken: Ct);
        Assert.Equal(icc, plain.IccProfile);
        PixelFormat format =
            plain.Format.ColorModel == ColorModel.Rgb
                ? plain.Format
                : new PixelFormat(ColorModel.Rgb, plain.Format.SampleType, plain.Format.AlphaMode, ChannelOrder.Rgb);
        ColorTransform transform = ColorTransform.Create(ColorProfile.Parse(icc), plain.Format, ColorProfile.SRgb, format);
        int sourceRow = plain.Format.MinStride(0, plain.Width);
        int targetRow = format.MinStride(0, plain.Width);
        var expected = new byte[targetRow * plain.Height];
        for (int y = 0; y < plain.Height; y++)
            transform.Transform(plain.GetRow(0, y)[..sourceRow], expected.AsSpan(y * targetRow, targetRow), plain.Width);
        Assert.NotEqual(Rows(plain), expected);

        using PixelBuffer decoded = registry.DecodeToProfile(
            ByteSource.FromMemory(file),
            ColorProfile.SRgb,
            out ColorConversionOutcome decodeOutcome,
            cancellationToken: Ct
        );
        Assert.Equal(ColorConversionOutcome.Converted, decodeOutcome);
        Assert.Null(decoded.IccProfile);
        Assert.Equal(format, decoded.Format);
        Assert.Equal(plain.Orientation, decoded.Orientation);
        Assert.Equal(expected, Rows(decoded));

        using PixelBuffer decodedPlainly = registry.DecodeToProfile(
            ByteSource.FromMemory(file),
            ColorProfile.SRgb,
            cancellationToken: Ct
        );
        Assert.Equal(expected, Rows(decodedPlainly));

        using PixelBuffer converted = ColorConverter.Convert(
            plain,
            ColorProfile.SRgb,
            out ColorConversionOutcome convertOutcome,
            cancellationToken: Ct
        );
        Assert.Equal(ColorConversionOutcome.Converted, convertOutcome);
        Assert.Null(converted.IccProfile);
        Assert.Equal(format, converted.Format);
        Assert.Equal(expected, Rows(converted));

        using PixelBuffer convertedPlainly = ColorConverter.Convert(plain, ColorProfile.SRgb, cancellationToken: Ct);
        Assert.Equal(expected, Rows(convertedPlainly));
    }

    private static byte[] GradientJpeg(CodecRegistry registry)
    {
        using PixelBuffer gradient = PixelBuffer.Allocate(64, 64, PixelFormat.Rgb8);
        for (int y = 0; y < 64; y++)
        {
            Span<byte> row = gradient.GetRow(0, y);
            for (int x = 0; x < 64; x++)
            {
                row[x * 3] = (byte)(x * 4);
                row[(x * 3) + 1] = (byte)(y * 4);
                row[(x * 3) + 2] = (byte)((x + y) * 2);
            }
        }
        using var output = new MemoryStream();
        registry.Encode("jpeg", [new EncodeFrame(gradient)], output, new JpegEncoderOptions(), Ct);
        return output.ToArray();
    }

    private static byte[] Rows(PixelBuffer buffer)
    {
        int rowBytes = buffer.Format.MinStride(0, buffer.Width);
        var rows = new byte[rowBytes * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..rowBytes].CopyTo(rows.AsSpan(y * rowBytes));
        return rows;
    }

    private static bool IsLfsPointer(byte[] file) => file.AsSpan().StartsWith("version https://git-lfs.github.com/spec/v1"u8);
}

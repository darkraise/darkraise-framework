using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Color.Icc;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Color;

public sealed class ColorTransformCreateTests
{
    private const string SliceCmyk = "cases/profiles/cmyk-lut16.icc";

    private static readonly ColorConversionOptions Uncompensated = new() { BlackPointCompensation = false };

    // The slice profile is a Git LFS object of conformance.icc: an unfetched checkout skips, as the corpus tests do.
    private static void RequireSlice()
    {
        switch (IccCorpus.Load().Availability(SliceCmyk))
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }
    }

    [Fact]
    public void The_defaults_are_relative_colorimetric_with_compensation()
    {
        var options = new ColorConversionOptions();
        Assert.Equal(RenderingIntent.RelativeColorimetric, options.Intent);
        Assert.True(options.BlackPointCompensation);
        Assert.Null(options.TargetFormat);
        Assert.Null(options.DefaultCmykProfile);
        Assert.False(options.StrictProfiles);
        Assert.Equal(new ColorProfileLimits(), options.Limits);

        // A conversion without options is that conversion, and neither of its two nearest neighbours.
        RequireSlice();
        ColorProfile cmyk = ColorProfile.Parse(IccCorpus.ReadFile(SliceCmyk));
        byte[] source = CmykWords(512);
        byte[] byDefault = Convert(cmyk, PixelFormat.Cmyk16, ColorProfile.SRgb, PixelFormat.Rgb16, null, source, 512);
        var spelled = new ColorConversionOptions { Intent = RenderingIntent.RelativeColorimetric, BlackPointCompensation = true };
        Assert.Equal(Convert(cmyk, PixelFormat.Cmyk16, ColorProfile.SRgb, PixelFormat.Rgb16, spelled, source, 512), byDefault);
        Assert.NotEqual(
            Convert(cmyk, PixelFormat.Cmyk16, ColorProfile.SRgb, PixelFormat.Rgb16, Uncompensated, source, 512),
            byDefault
        );
        var perceptual = new ColorConversionOptions { Intent = RenderingIntent.Perceptual };
        Assert.NotEqual(
            Convert(cmyk, PixelFormat.Cmyk16, ColorProfile.SRgb, PixelFormat.Rgb16, perceptual, source, 512),
            byDefault
        );
    }

    [Theory]
    [InlineData("srgb to adobe, bgra8, compensation off", "Matrix", 0)]
    [InlineData("srgb to adobe, bgra8, compensation on", "Matrix", 0)]
    [InlineData("srgb to adobe, bgra16", "Matrix", 0)]
    [InlineData("absolute, equal white points", "Matrix", 0)]
    [InlineData("absolute, different white points, 8 bits", "Fast8", 33 * 33 * 33 * 3)]
    [InlineData("a float format", "Precise", 0)]
    [InlineData("cmyk table to srgb, 8 bits", "Fast8", 17 * 17 * 17 * 17 * 3)]
    [InlineData("cmyk table to srgb, 16 bits", "Precise", 0)]
    [InlineData("gray to a table target, 8 bits", "Fast8", 256 * 4)]
    [InlineData("rgb table source, 8 bits", "Fast8", 33 * 33 * 33 * 3)]
    public void The_path_is_chosen_at_Create(string pair, string path, int tableValues)
    {
        if (pair.StartsWith("cmyk table", StringComparison.Ordinal))
            RequireSlice();
        var absolute = new ColorConversionOptions { Intent = RenderingIntent.AbsoluteColorimetric };
        ColorProfile srgb = ColorProfile.SRgb;
        ColorProfile adobe = ColorProfile.AdobeRgbCompatible;
        ColorTransform transform = pair switch
        {
            "srgb to adobe, bgra8, compensation off" => ColorTransform.Create(
                srgb,
                PixelFormat.Bgra8,
                adobe,
                PixelFormat.Bgra8,
                Uncompensated
            ),
            "srgb to adobe, bgra8, compensation on" => ColorTransform.Create(srgb, PixelFormat.Bgra8, adobe, PixelFormat.Bgra8),
            "srgb to adobe, bgra16" => ColorTransform.Create(srgb, PixelFormat.Bgra16, adobe, PixelFormat.Bgra16),
            "absolute, equal white points" => ColorTransform.Create(srgb, PixelFormat.Bgra8, adobe, PixelFormat.Bgra8, absolute),
            "absolute, different white points, 8 bits" => ColorTransform.Create(
                ColorProfile.Parse(IccProfileBuilder.Matrix(4, whitePoint: (0.9, 0.95, 0.8)).Build()),
                PixelFormat.Bgra8,
                srgb,
                PixelFormat.Bgra8,
                absolute
            ),
            "a float format" => ColorTransform.Create(srgb, PixelFormat.RgbaFloat, adobe, PixelFormat.RgbaFloat, Uncompensated),
            "cmyk table to srgb, 8 bits" => ColorTransform.Create(
                ColorProfile.Parse(IccCorpus.ReadFile(SliceCmyk)),
                PixelFormat.Cmyk8,
                srgb,
                PixelFormat.Rgb8
            ),
            "cmyk table to srgb, 16 bits" => ColorTransform.Create(
                ColorProfile.Parse(IccCorpus.ReadFile(SliceCmyk)),
                PixelFormat.Cmyk16,
                srgb,
                PixelFormat.Rgb16
            ),
            "gray to a table target, 8 bits" => ColorTransform.Create(
                ColorProfile.Parse(IccProfileBuilder.Gray(2.2).Build()),
                PixelFormat.Gray8,
                ColorProfile.Parse(IccProfileBuilder.CmykTable(withB2A: true).Build()),
                PixelFormat.Cmyk8
            ),
            "rgb table source, 8 bits" => ColorTransform.Create(
                ColorProfile.Parse(IccProfileBuilder.RgbTable(2).Build()),
                PixelFormat.Rgb8,
                srgb,
                PixelFormat.Rgb8
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(pair)),
        };

        Assert.Equal(path, transform.Path.ToString());
        Assert.Equal(tableValues, transform.Table?.Nodes.Length ?? 0);
        Assert.False(transform.IsIdentity);
    }

    [Fact]
    public void The_matrix_path_gives_todays_bytes()
    {
        // Recorded from the transform ColorEngine.GetTransform returned for sRGB to Display P3 before Create existed.
        const string Recorded = "5218723fb68d9c9f61bd4b4a333255ea23db0aed137cbe5d2b58a11d90ac46e5";
        byte[] source = PinnedPixels();

        ColorTransform transform = ColorTransform.Create(
            ColorProfile.SRgb,
            PixelFormat.Bgra8,
            ColorProfile.DisplayP3,
            PixelFormat.Bgra8,
            Uncompensated
        );
        Assert.Equal("Matrix", transform.Path.ToString());
        var result = new byte[source.Length];
        transform.Transform(source, result, 256);
        Assert.Equal(1024, result.Length);
        Assert.Equal(Recorded, System.Convert.ToHexStringLower(SHA256.HashData(result)));

        // The same arithmetic in another layout: the colour bytes are the pinned ones, reordered.
        var rgb = new byte[256 * 3];
        for (int i = 0; i < 256; i++)
        {
            rgb[i * 3] = source[(i * 4) + 2];
            rgb[(i * 3) + 1] = source[(i * 4) + 1];
            rgb[(i * 3) + 2] = source[i * 4];
        }
        byte[] reordered = Convert(
            ColorProfile.SRgb,
            PixelFormat.Rgb8,
            ColorProfile.DisplayP3,
            PixelFormat.Rgba8,
            null,
            rgb,
            256
        );
        for (int i = 0; i < 256; i++)
        {
            Assert.Equal(result[(i * 4) + 2], reordered[i * 4]);
            Assert.Equal(result[(i * 4) + 1], reordered[(i * 4) + 1]);
            Assert.Equal(result[i * 4], reordered[(i * 4) + 2]);
            Assert.Equal(255, reordered[(i * 4) + 3]);
        }
    }

    [Fact]
    public void The_same_profile_and_format_is_the_identity()
    {
        Assert.True(ColorTransform.Create(ColorProfile.SRgb, PixelFormat.Bgra8, ColorProfile.SRgb, PixelFormat.Bgra8).IsIdentity);
        Assert.False(
            ColorTransform.Create(ColorProfile.SRgb, PixelFormat.Bgra8, ColorProfile.SRgb, PixelFormat.Bgra16).IsIdentity
        );
    }

    [Fact]
    public void Create_throws_for_a_side_without_a_path()
    {
        ColorProfile target = ColorProfile.Parse(IccProfileBuilder.CmykTable(withB2A: false).Build());
        Assert.False(target.CanBeTarget(RenderingIntent.RelativeColorimetric));
        Assert.Throws<UnsupportedFormatException>(() =>
            ColorTransform.Create(ColorProfile.SRgb, PixelFormat.Rgb8, target, PixelFormat.Cmyk8)
        );
        Assert.Throws<UnsupportedFormatException>(() =>
            ColorTransform.Create(ColorProfile.SRgb, PixelFormat.Rgb16, target, PixelFormat.Cmyk16)
        );
    }

    [Fact]
    public void The_precise_path_is_the_linked_pipeline()
    {
        RequireSlice();
        ColorProfile cmyk = ColorProfile.Parse(IccCorpus.ReadFile(SliceCmyk));
        IccPipeline link = IccLink.Build(cmyk, ColorProfile.SRgb, RenderingIntent.RelativeColorimetric, true);
        const int Pixels = 700;
        byte[] source = CmykWords(Pixels);
        ReadOnlySpan<ushort> words = MemoryMarshal.Cast<byte, ushort>(source);
        var device = new float[Pixels * 4];
        for (int i = 0; i < device.Length; i++)
            device[i] = words[i] / 65535f;
        var linked = new float[Pixels * 3];
        link.Evaluate(device, linked, Pixels);

        // 16 bits, to a layout with another channel order and alpha: clamped, rounded, alpha at its maximum.
        byte[] bgra = Convert(cmyk, PixelFormat.Cmyk16, ColorProfile.SRgb, PixelFormat.Bgra16, null, source, Pixels);
        ReadOnlySpan<ushort> result = MemoryMarshal.Cast<byte, ushort>(bgra);
        for (int pixel = 0; pixel < Pixels; pixel++)
        {
            for (int channel = 0; channel < 3; channel++)
            {
                double expected = Math.Clamp(linked[(pixel * 3) + channel], 0f, 1f) * 65535.0;
                Assert.InRange(result[(pixel * 4) + 2 - channel], expected - 0.51, expected + 0.51);
            }
            Assert.Equal(65535, result[(pixel * 4) + 3]);
        }

        // Float: the pipeline's values as they are, nothing clamped, and alpha as it came. Adobe RGB's green is
        // outside sRGB, and the second pixel is outside its own space already.
        float[] adobe = [0f, 1f, 0f, 0.25f, 1.5f, 0.5f, -0.25f, 0.5f, 0.2f, 0.4f, 0.6f, 1f];
        IccPipeline wide = IccLink.Build(
            ColorProfile.AdobeRgbCompatible,
            ColorProfile.SRgb,
            RenderingIntent.RelativeColorimetric,
            true
        );
        var colours = new float[9];
        for (int pixel = 0; pixel < 3; pixel++)
            adobe.AsSpan(pixel * 4, 3).CopyTo(colours.AsSpan(pixel * 3));
        var expectedFloats = new float[9];
        wide.Evaluate(colours, expectedFloats, 3);
        byte[] floats = Convert(
            ColorProfile.AdobeRgbCompatible,
            PixelFormat.RgbaFloat,
            ColorProfile.SRgb,
            PixelFormat.RgbaFloat,
            null,
            MemoryMarshal.AsBytes(adobe.AsSpan()).ToArray(),
            3
        );
        ReadOnlySpan<float> values = MemoryMarshal.Cast<byte, float>(floats);
        for (int pixel = 0; pixel < 3; pixel++)
        {
            for (int channel = 0; channel < 3; channel++)
                Assert.Equal(expectedFloats[(pixel * 3) + channel], values[(pixel * 4) + channel]);
            Assert.Equal(adobe[(pixel * 4) + 3], values[(pixel * 4) + 3]);
        }
        Assert.True(values[0] < 0f, "Adobe RGB's green has a negative red in sRGB, which a float target keeps.");
        Assert.True(values[4] > 1f, "A value above the source's range stays above the target's.");
        Assert.InRange(values[9], 0.01f, 0.99f);
    }

    [Fact]
    public void The_fast_path_follows_the_precise_one_and_carries_alpha()
    {
        // Four source channels: within the fast table's two levels of the linked pipeline, in the target's layout.
        RequireSlice();
        ColorProfile cmyk = ColorProfile.Parse(IccCorpus.ReadFile(SliceCmyk));
        IccPipeline link = IccLink.Build(cmyk, ColorProfile.SRgb, RenderingIntent.RelativeColorimetric, true);
        const int Pixels = 700;
        byte[] source = Bytes(Pixels * 4, seed: 11);
        var device = new float[Pixels * 4];
        for (int i = 0; i < device.Length; i++)
            device[i] = source[i] / 255f;
        var linked = new float[Pixels * 3];
        link.Evaluate(device, linked, Pixels);
        byte[] bgra = Convert(cmyk, PixelFormat.Cmyk8, ColorProfile.SRgb, PixelFormat.Bgra8, null, source, Pixels);
        for (int pixel = 0; pixel < Pixels; pixel++)
        {
            for (int channel = 0; channel < 3; channel++)
            {
                double expected = Math.Clamp(linked[(pixel * 3) + channel], 0f, 1f) * 255.0;
                Assert.InRange(bgra[(pixel * 4) + 2 - channel], expected - 2.5, expected + 2.5);
            }
            Assert.Equal(255, bgra[(pixel * 4) + 3]);
        }

        // A gray source is looked up, not interpolated: every level is the pipeline's own answer.
        ColorProfile gray = ColorProfile.Parse(IccProfileBuilder.Gray(2.2).Build());
        ColorProfile table = ColorProfile.Parse(IccProfileBuilder.CmykTable(withB2A: true).Build());
        IccPipeline grayLink = IccLink.Build(gray, table, RenderingIntent.RelativeColorimetric, true);
        var levels = new byte[256];
        var levelValues = new float[256];
        for (int i = 0; i < 256; i++)
        {
            levels[i] = (byte)i;
            levelValues[i] = i / 255f;
        }
        var inks = new float[256 * 4];
        grayLink.Evaluate(levelValues, inks, 256);
        byte[] cmykBytes = Convert(gray, PixelFormat.Gray8, table, PixelFormat.Cmyk8, null, levels, 256);
        for (int i = 0; i < inks.Length; i++)
            Assert.Equal((byte)Math.Floor((Math.Clamp(inks[i], 0f, 1f) * 255.0) + 0.5), cmykBytes[i]);
        Assert.NotEqual(cmykBytes[..4], cmykBytes[^4..]);

        // Three source channels with alpha on both sides: alpha passes through, the colour is the table's.
        ColorProfile rgbTable = ColorProfile.Parse(IccProfileBuilder.RgbTable(2).Build());
        byte[] rgba = Bytes(Pixels * 4, seed: 5);
        byte[] converted = Convert(rgbTable, PixelFormat.Rgba8, ColorProfile.SRgb, PixelFormat.Bgra8, null, rgba, Pixels);
        for (int pixel = 0; pixel < Pixels; pixel++)
        {
            // The table samples sRGB, so the conversion is close to the identity.
            for (int channel = 0; channel < 3; channel++)
                Assert.InRange(converted[(pixel * 4) + 2 - channel] - rgba[(pixel * 4) + channel], -3, 3);
            Assert.Equal(rgba[(pixel * 4) + 3], converted[(pixel * 4) + 3]);
        }
    }

    [Fact]
    public void A_transform_is_safe_from_several_threads()
    {
        const int Pixels = 4096;
        RequireSlice();
        ColorProfile cmyk = ColorProfile.Parse(IccCorpus.ReadFile(SliceCmyk));
        ColorTransform fast = ColorTransform.Create(cmyk, PixelFormat.Cmyk8, ColorProfile.SRgb, PixelFormat.Rgb8);
        ColorTransform precise = ColorTransform.Create(cmyk, PixelFormat.Cmyk16, ColorProfile.SRgb, PixelFormat.Rgb16);
        Assert.Equal("Fast8", fast.Path.ToString());
        Assert.Equal("Precise", precise.Path.ToString());

        byte[] bytes = Bytes(Pixels * 4, seed: 3);
        byte[] words = CmykWords(Pixels);
        var fastAlone = new byte[Pixels * 3];
        fast.Transform(bytes, fastAlone, Pixels);
        var preciseAlone = new byte[Pixels * 6];
        precise.Transform(words, preciseAlone, Pixels);
        Assert.Contains(fastAlone, value => value != fastAlone[0]);

        var fastResults = new byte[8][];
        var preciseResults = new byte[8][];
        using var start = new Barrier(8);
        var threads = new Thread[8];
        for (int i = 0; i < threads.Length; i++)
        {
            int index = i;
            threads[i] = new Thread(() =>
            {
                start.SignalAndWait();
                var fastResult = new byte[Pixels * 3];
                var preciseResult = new byte[Pixels * 6];
                for (int round = 0; round < 4; round++)
                {
                    fast.Transform(bytes, fastResult, Pixels);
                    precise.Transform(words, preciseResult, Pixels);
                }
                fastResults[index] = fastResult;
                preciseResults[index] = preciseResult;
            });
            threads[i].Start();
        }
        foreach (Thread thread in threads)
            thread.Join();

        for (int i = 0; i < threads.Length; i++)
        {
            Assert.Equal(fastAlone, fastResults[i]);
            Assert.Equal(preciseAlone, preciseResults[i]);
        }
    }

    private static byte[] Convert(
        ColorProfile source,
        PixelFormat sourceFormat,
        ColorProfile target,
        PixelFormat targetFormat,
        ColorConversionOptions? options,
        byte[] pixels,
        int pixelCount
    )
    {
        ColorTransform transform = ColorTransform.Create(source, sourceFormat, target, targetFormat, options);
        var result = new byte[pixelCount * targetFormat.BytesPerPixel(0)];
        transform.Transform(pixels, result, pixelCount);
        return result;
    }

    private static byte[] PinnedPixels()
    {
        var pixels = new byte[256 * 4];
        for (int i = 0; i < 256; i++)
        {
            pixels[i * 4] = (byte)i;
            pixels[(i * 4) + 1] = (byte)((i * 7) + 3);
            pixels[(i * 4) + 2] = (byte)(255 - ((i * 5) & 255));
            pixels[(i * 4) + 3] = (byte)(i * 13);
        }
        return pixels;
    }

    private static byte[] Bytes(int count, int seed)
    {
        var bytes = new byte[count];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    // Seeded 16-bit CMYK pixels over the whole cube.
    private static byte[] CmykWords(int pixelCount) => Bytes(pixelCount * 8, seed: 7);
}

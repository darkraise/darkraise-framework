using System;
using System.Threading;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Formats;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Xunit;

namespace Darkraise.Tests.Games.DontStarve;

public class KtexAdmissionTests
{
    private static readonly (KtexPixelFormat Format, int Needed)[] Formats =
    [
        (KtexPixelFormat.Dxt1, 32),
        (KtexPixelFormat.Dxt3, 64),
        (KtexPixelFormat.Dxt5, 64),
        (KtexPixelFormat.Rgba, 256),
        (KtexPixelFormat.Rgb, 192),
    ];

    private static byte[] Pattern(int length)
    {
        var bytes = new byte[length];
        for (int i = 0; i < length; i++)
            bytes[i] = (byte)(i * 31 % 251);
        return bytes;
    }

    private static KtexFile Level(KtexPixelFormat format, int width, int height, int pitch, byte[] data)
    {
        var file = new KtexFile { Header = ((uint)format & 0x1F) << 4 };
        file.Mips.Add(new KtexMip(width, height, pitch, data));
        return file;
    }

    private static KtexMip Complete(KtexPixelFormat format, int side = 8) =>
        KtexFile.FromLevels(format, [new KtexLevel(side, side, Pattern(side * side * 4))]).Mips[0];

    private static KtexFile Cut(KtexPixelFormat format, int bytes)
    {
        var mip = Complete(format);
        return Level(format, 8, 8, mip.Pitch, mip.Data[..bytes]);
    }

    private static CancellationToken Cancelled()
    {
        var source = new CancellationTokenSource();
        source.Cancel();
        return source.Token;
    }

    private static long AllocatedBy(Action call, out Exception? thrown)
    {
        thrown = null;
        long before = GC.GetAllocatedBytesForCurrentThread();
        try
        {
            call();
        }
        catch (Exception e)
        {
            thrown = e;
        }
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    [Fact]
    public void BytesNeeded_follows_the_table()
    {
        Assert.Equal(32L, KtexPixels.BytesNeeded(KtexPixelFormat.Dxt1, 8, 8, 0));
        Assert.Equal(16L, KtexPixels.BytesNeeded(KtexPixelFormat.Dxt1, 5, 3, 0));
        Assert.Equal(64L, KtexPixels.BytesNeeded(KtexPixelFormat.Dxt3, 8, 8, 0));
        Assert.Equal(64L, KtexPixels.BytesNeeded(KtexPixelFormat.Dxt5, 8, 8, 0));
        Assert.Equal(28L, KtexPixels.BytesNeeded(KtexPixelFormat.Rgba, 3, 2, 16));
        Assert.Equal(24L, KtexPixels.BytesNeeded(KtexPixelFormat.Rgba, 3, 2, 12));
        Assert.Equal(24L, KtexPixels.BytesNeeded(KtexPixelFormat.Rgba, 3, 2, 0));
        Assert.Equal(19L, KtexPixels.BytesNeeded(KtexPixelFormat.Rgb, 3, 2, 10));
        Assert.Equal(18L, KtexPixels.BytesNeeded(KtexPixelFormat.Rgb, 3, 2, 9));
        Assert.Equal(2_147_483_648L, KtexPixels.BytesNeeded(KtexPixelFormat.Dxt1, 65535, 65535, 0));
        foreach (var (format, _) in Formats)
        {
            Assert.Equal(0L, KtexPixels.BytesNeeded(format, 0, 8, 0));
            Assert.Equal(0L, KtexPixels.BytesNeeded(format, 8, 0, 0));
        }
    }

    [Fact]
    public void Admit_decides_in_order()
    {
        var limits = DecodeLimits.Default;
        Assert.Equal(KtexAdmission.UnknownFormat, KtexPixels.Admit((KtexPixelFormat)3, -1, 8, 0, 8, limits));
        Assert.Equal(KtexAdmission.Malformed, KtexPixels.Admit(KtexPixelFormat.Dxt1, -1, 8, 0, 8, limits));
        Assert.Equal(KtexAdmission.Malformed, KtexPixels.Admit(KtexPixelFormat.Dxt1, 65535, 65535, 0, 8, limits));
        Assert.Equal(
            KtexAdmission.OverLimit,
            KtexPixels.Admit(KtexPixelFormat.Dxt1, 64, 64, 0, 0, new DecodeLimits { MaxWidth = 63 })
        );
        Assert.Equal(KtexAdmission.Short, KtexPixels.Admit(KtexPixelFormat.Dxt1, 8, 8, 0, 15, limits));
        Assert.Equal(KtexAdmission.Admitted, KtexPixels.Admit(KtexPixelFormat.Dxt1, 8, 8, 0, 16, limits));
        Assert.Equal(KtexAdmission.Admitted, KtexPixels.Admit(KtexPixelFormat.Dxt1, 0, 8, 0, 0, limits));
    }

    [Fact]
    public void Decode_at_half_and_below()
    {
        foreach (var (format, needed) in Formats)
        {
            var mip = Complete(format);
            byte[] whole = Level(format, 8, 8, mip.Pitch, mip.Data).Decode(0, KtexAlpha.Premultiplied);

            byte[] half = Cut(format, needed / 2).Decode(0, KtexAlpha.Premultiplied);
            Assert.Equal(256, half.Length);
            Assert.Equal(whole[128..], half[128..]);
            Assert.All(half[..128], value => Assert.Equal(0, value));

            int held = needed / 2 - 1;
            var refused = Assert.Throws<DstFormatException>(() => Cut(format, held).Decode(0, KtexAlpha.Premultiplied));
            Assert.Equal(0, refused.Offset);
            Assert.Contains("level 0", refused.Message);
            Assert.Contains("8 x 8", refused.Message);
            Assert.Contains($"holds {held} bytes", refused.Message);
            Assert.Contains($"the {needed} it needs", refused.Message);
        }
    }

    [Fact]
    public void Decode_refuses_a_level_no_array_holds()
    {
        var file = Level(KtexPixelFormat.Dxt1, 65535, 65535, 0, new byte[8]);
        Assert.Throws<DstFormatException>(() => file.Decode(0, KtexAlpha.Straight));

        long allocated = AllocatedBy(() => file.Decode(0, KtexAlpha.Straight), out var thrown);

        Assert.IsType<DstFormatException>(thrown);
        Assert.True(allocated < 1_048_576, $"{allocated} bytes allocated");
    }

    [Fact]
    public void Decode_refuses_negative_dimensions_and_unknown_formats()
    {
        foreach (var (format, _) in Formats)
        {
            foreach (var (width, height) in new[] { (-1, 8), (8, -1) })
            {
                var file = Level(format, width, height, 0, new byte[8]);
                Assert.Equal(0, Assert.Throws<DstFormatException>(() => file.Decode(0, KtexAlpha.Straight)).Offset);
            }
        }
        foreach (int number in new[] { 3, 6, 7, 31 })
        {
            foreach (var (width, height) in new[] { (8, 8), (-1, 8), (65535, 65535) })
            {
                var file = Level((KtexPixelFormat)number, width, height, 0, new byte[8]);
                var refused = Assert.Throws<DstFormatException>(() => file.Decode(0, KtexAlpha.Straight));
                Assert.Equal(4, refused.Offset);
                Assert.Contains($"format {number}", refused.Message);
            }
        }
    }

    [Fact]
    public void Decode_of_a_zero_dimension_is_empty()
    {
        foreach (var (format, _) in Formats)
        {
            Assert.Empty(Level(format, 0, 8, 0, []).Decode(0, KtexAlpha.Straight));
            Assert.Empty(Level(format, 8, 0, 0, []).Decode(0, KtexAlpha.Straight));
        }
    }

    [Fact]
    public void Decode_allocates_one_pixel_buffer()
    {
        var file = Level(KtexPixelFormat.Dxt5, 1024, 1024, 0, Pattern(1_048_576));
        Assert.Equal(4_194_304, file.Decode(0, KtexAlpha.Straight).Length);

        long allocated = AllocatedBy(() => file.Decode(0, KtexAlpha.Straight), out var thrown);

        Assert.Null(thrown);
        Assert.True(allocated < 6_291_456, $"{allocated} bytes allocated");
    }

    [Fact]
    public void Decode_applies_the_limits()
    {
        var mip = Complete(KtexPixelFormat.Dxt5, 64);
        var file = Level(KtexPixelFormat.Dxt5, 64, 64, mip.Pitch, mip.Data);
        DecodeLimits[] tooSmall =
        [
            new DecodeLimits { MaxWidth = 63 },
            new DecodeLimits { MaxHeight = 63 },
            new DecodeLimits { MaxPixels = 4_095 },
        ];
        foreach (var limits in tooSmall)
        {
            Assert.Throws<ImageLimitExceededException>(() => file.Decode(0, KtexAlpha.Straight, limits));

            long allocated = AllocatedBy(() => file.Decode(0, KtexAlpha.Straight, limits), out var thrown);

            Assert.IsType<ImageLimitExceededException>(thrown);
            Assert.True(allocated < 8_192, $"{allocated} bytes allocated");
        }

        var exact = new DecodeLimits
        {
            MaxWidth = 64,
            MaxHeight = 64,
            MaxPixels = 4_096,
        };
        Assert.Equal(16_384, file.Decode(0, KtexAlpha.Straight, exact).Length);

        var huge = Level(KtexPixelFormat.Dxt1, 16385, 16385, 0, new byte[8]);
        Assert.Throws<ImageLimitExceededException>(() => huge.Decode(0, KtexAlpha.Straight, DecodeLimits.Default));

        long hugeAllocated = AllocatedBy(() => huge.Decode(0, KtexAlpha.Straight, DecodeLimits.Default), out var hugeThrown);

        Assert.IsType<ImageLimitExceededException>(hugeThrown);
        Assert.True(hugeAllocated < 1_048_576, $"{hugeAllocated} bytes allocated");
    }

    [Fact]
    public void Decode_cancelled_before_the_call()
    {
        var mip = Complete(KtexPixelFormat.Dxt5, 64);
        var file = Level(KtexPixelFormat.Dxt5, 64, 64, mip.Pitch, mip.Data);
        var token = Cancelled();
        Assert.ThrowsAny<OperationCanceledException>(() => file.Decode(0, KtexAlpha.Straight, DecodeLimits.Default, token));

        long allocated = AllocatedBy(() => file.Decode(0, KtexAlpha.Straight, DecodeLimits.Default, token), out var thrown);

        Assert.IsAssignableFrom<OperationCanceledException>(thrown);
        Assert.True(allocated < 8_192, $"{allocated} bytes allocated");
    }

    [Fact]
    public void Decode_old_signature_matches_default_limits()
    {
        var mip = Complete(KtexPixelFormat.Dxt5);
        var file = Level(KtexPixelFormat.Dxt5, 8, 8, mip.Pitch, mip.Data);
        Assert.Equal(file.Decode(0, KtexAlpha.Straight, DecodeLimits.Default), file.Decode(0, KtexAlpha.Straight));

        var cut = Cut(KtexPixelFormat.Dxt5, 31);
        Assert.Throws<DstFormatException>(() => cut.Decode(0, KtexAlpha.Straight));
        Assert.Throws<DstFormatException>(() => cut.Decode(0, KtexAlpha.Straight, DecodeLimits.Default));

        Assert.Throws<ArgumentNullException>(() => file.Decode(0, KtexAlpha.Straight, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => file.Decode(1, KtexAlpha.Straight));
        Assert.Throws<ArgumentOutOfRangeException>(() => file.Decode(1, KtexAlpha.Straight, DecodeLimits.Default));
    }

    [Fact]
    public void Complete_levels_decode()
    {
        foreach (var (format, needed) in Formats)
        {
            var mip = Complete(format);
            Assert.Equal(needed, mip.Data.Length);
            Assert.Equal(256, Level(format, 8, 8, mip.Pitch, mip.Data).Decode(0, KtexAlpha.Premultiplied).Length);
        }
    }

    [Fact]
    public void Stored_steps_check_the_token()
    {
        var token = Cancelled();
        foreach (var (format, _) in Formats)
        {
            var mip = Complete(format);
            Assert.ThrowsAny<OperationCanceledException>(() => KtexPixels.DecodeStored(format, mip.Data, 8, 8, mip.Pitch, token));
        }
        Assert.ThrowsAny<OperationCanceledException>(() => KtexPixels.FlipInPlace(new byte[256], 8, 8, token));
        Assert.ThrowsAny<OperationCanceledException>(() => KtexPixels.Demultiply(Pattern(256), token));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 4)]
    [InlineData(300, 5)]
    [InlineData(257, 2)]
    public void FlipInPlace_matches_Flip(int width, int height)
    {
        byte[] pixels = Pattern(width * height * 4);
        byte[] expected = KtexPixels.Flip(pixels, width, height);

        KtexPixels.FlipInPlace(pixels, width, height);

        Assert.Equal(expected, pixels);
    }
}

using System.Buffers.Binary;
using System.IO.Compression;
using Darkraise.Games.SpaceRanger.Res;
using Darkraise.Games.SpaceRanger.Res.Compression;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class Zl01StreamTests
{
    private static byte[] Pattern(int length)
    {
        var bytes = new byte[length];
        for (var i = 0; i < bytes.Length; i++)
            bytes[i] = (byte)(i * 31 % 251);
        return bytes;
    }

    private static byte[] WithSize(byte[] packed, uint size)
    {
        var copy = (byte[])packed.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(4), size);
        return copy;
    }

    private static byte[] Headed(uint size, byte[] payload)
    {
        var buffer = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, Zl01Stream.Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4), size);
        payload.CopyTo(buffer, 8);
        return buffer;
    }

    private static byte[] EmptyZlibStream()
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal)) { }
        return output.ToArray();
    }

    private static byte[] SixteenBytes() => [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];

    private static long AllocatedBy(Action call, out Exception? thrown)
    {
        thrown = null;
        var before = GC.GetAllocatedBytesForCurrentThread();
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
    public void Decompress_round_trips_at_each_size()
    {
        foreach (var length in new[] { 0, 1, 1_048_576 })
        {
            var original = Pattern(length);

            Assert.Equal(original, Zl01Stream.Decompress(Zl01Stream.Compress(original)));
        }
    }

    [Theory]
    [InlineData(2_147_483_591u, 8)]
    [InlineData(2_147_483_592u, 4)]
    [InlineData(4_294_967_295u, 4)]
    public void Decompress_refuses_a_huge_declared_size(uint declared, long offset)
    {
        foreach (var payload in new[] { EmptyZlibStream(), SixteenBytes() })
        {
            var src = Headed(declared, payload);
            AllocatedBy(() => Zl01Stream.Decompress(src), out _);

            var allocated = AllocatedBy(() => Zl01Stream.Decompress(src), out var thrown);

            var failure = Assert.IsType<ResFormatException>(thrown);
            Assert.Equal("zl01", failure.FormatName);
            Assert.Equal(offset, failure.Offset);
            Assert.True(allocated < 1_048_576, $"{allocated} bytes allocated");
        }
    }

    [Fact]
    public void Decompress_refuses_a_mismatched_stream()
    {
        var packed = Zl01Stream.Compress(Pattern(100));

        foreach (var declared in new[] { 99u, 101u, 0u })
        {
            var src = WithSize(packed, declared);

            var failure = Assert.Throws<ResFormatException>(() => Zl01Stream.Decompress(src));

            Assert.Equal("zl01", failure.FormatName);
            Assert.Equal(8, failure.Offset);
        }

        Assert.Empty(Zl01Stream.Decompress(Zl01Stream.Compress([])));
    }

    [Fact]
    public void Decompress_refuses_a_bad_header()
    {
        var cutShort = "ZL01\0\0\0"u8.ToArray();
        var foreign = "ZL02\0\0\0\0"u8.ToArray();

        foreach (var src in new[] { cutShort, foreign })
        {
            var failure = Assert.Throws<ResFormatException>(() => Zl01Stream.Decompress(src));

            Assert.Equal("zl01", failure.FormatName);
            Assert.Equal(0, failure.Offset);
        }
    }

    [Fact]
    public void Decompress_applies_the_limit()
    {
        var original = new byte[65_536];
        var src = Zl01Stream.Compress(original);
        var under = new DecodeLimits { MaxDecompressedBytes = 65_535 };
        AllocatedBy(() => Zl01Stream.Decompress(src, under), out _);

        var allocated = AllocatedBy(() => Zl01Stream.Decompress(src, under), out var thrown);

        Assert.IsType<ImageLimitExceededException>(thrown);
        Assert.True(allocated < 32_768, $"{allocated} bytes allocated");
        Assert.Equal(original, Zl01Stream.Decompress(src, new DecodeLimits { MaxDecompressedBytes = 65_536 }));
    }

    [Fact]
    public void Decompress_cancelled_before_the_call()
    {
        var src = Zl01Stream.Compress(Pattern(65_536));
        using var source = new CancellationTokenSource();
        source.Cancel();
        var token = source.Token;
        AllocatedBy(() => Zl01Stream.Decompress(src, DecodeLimits.Default, token), out _);

        var allocated = AllocatedBy(() => Zl01Stream.Decompress(src, DecodeLimits.Default, token), out var thrown);

        Assert.True(thrown is OperationCanceledException, $"{thrown?.GetType().FullName ?? "nothing"} was thrown");
        Assert.True(allocated < 8_192, $"{allocated} bytes allocated");
    }

    [Fact]
    public void Decompress_old_signature_matches_default_limits()
    {
        var valid = Zl01Stream.Compress(Pattern(100));
        var mismatched = WithSize(valid, 101);

        Assert.Equal(Zl01Stream.Decompress(valid, DecodeLimits.Default), Zl01Stream.Decompress(valid));
        Assert.Throws<ResFormatException>(() => Zl01Stream.Decompress(mismatched));
        Assert.Throws<ResFormatException>(() => Zl01Stream.Decompress(mismatched, DecodeLimits.Default));
        Assert.Throws<ArgumentNullException>(() => Zl01Stream.Decompress(valid, null!));
    }

    [Fact]
    public void Decompress_corrupt_stream_keeps_its_cause()
    {
        var src = Headed(100, SixteenBytes());

        var failure = Assert.Throws<ResFormatException>(() => Zl01Stream.Decompress(src));

        Assert.Equal(8, failure.Offset);
        Assert.IsType<InvalidDataException>(failure.InnerException);
    }
}

using System.Buffers.Binary;
using System.IO.Compression;
using Darkraise.Games.SpaceRanger.Cryptography;
using Darkraise.Games.SpaceRanger.Res;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ZlibTests
{
    [Fact]
    public void PackZL01_UnpackZL_RoundTrip()
    {
        var original = "Hello, Space Rangers!"u8.ToArray();
        var packed = Zlib.PackZL01(original);
        var unpacked = Zlib.UnpackZL(packed);

        Assert.NotNull(unpacked);
        Assert.Equal(original, unpacked);
    }

    [Fact]
    public void PackZL02_UnpackZL_RoundTrip()
    {
        var original = "Hello, Space Rangers!"u8.ToArray();
        var packed = Zlib.PackZL02(original);
        var unpacked = Zlib.UnpackZL(packed);

        Assert.NotNull(unpacked);
        Assert.Equal(original, unpacked);
    }

    [Fact]
    public void PackZL01_StartsWithZL01Signature()
    {
        var data = new byte[] { 1, 2, 3, 4, 5 };
        var packed = Zlib.PackZL01(data);

        var sig = BitConverter.ToUInt32(packed, 0);
        Assert.Equal(Zlib.ZL01Signature, sig);
    }

    [Fact]
    public void PackZL02_StartsWithZL02Signature()
    {
        var data = new byte[] { 1, 2, 3, 4, 5 };
        var packed = Zlib.PackZL02(data);

        var sig = BitConverter.ToUInt32(packed, 0);
        Assert.Equal(Zlib.ZL02Signature, sig);
    }

    [Fact]
    public void PackZL01_ContainsOriginalSize()
    {
        var data = new byte[] { 10, 20, 30, 40, 50 };
        var packed = Zlib.PackZL01(data);

        // Size is stored as uint at offset 4 (little-endian)
        var storedSize = BitConverter.ToUInt32(packed, 4);
        Assert.Equal((uint)data.Length, storedSize);
    }

    [Fact]
    public void UnpackZL_InvalidSignature_ReturnsNull()
    {
        var invalidData = new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 1, 2, 3 };
        var result = Zlib.UnpackZL(invalidData);
        Assert.Null(result);
    }

    [Fact]
    public void PackZL01_LargeData_RoundTrips()
    {
        var data = new byte[10000];
        new Random(42).NextBytes(data);

        var packed = Zlib.PackZL01(data);
        var unpacked = Zlib.UnpackZL(packed);

        Assert.NotNull(unpacked);
        Assert.Equal(data, unpacked);
    }

    [Fact]
    public void PackZL02_LargeData_RoundTrips()
    {
        var data = new byte[10000];
        new Random(42).NextBytes(data);

        var packed = Zlib.PackZL02(data);
        var unpacked = Zlib.UnpackZL(packed);

        Assert.NotNull(unpacked);
        Assert.Equal(data, unpacked);
    }

    [Fact]
    public void PackZL01_EmptyData_RoundTrips()
    {
        var packed = Zlib.PackZL01([]);
        var unpacked = Zlib.UnpackZL(packed);

        Assert.NotNull(unpacked);
        Assert.Empty(unpacked);
    }

    [Fact]
    public void ZL01Signature_HasExpectedValue()
    {
        // "ZL01" in ASCII little-endian
        Assert.Equal(0x31304c5au, Zlib.ZL01Signature);
    }

    [Fact]
    public void ZL02Signature_HasExpectedValue()
    {
        // "ZL02" in ASCII little-endian
        Assert.Equal(0x32304c5au, Zlib.ZL02Signature);
    }

    private static byte[] Pattern(int length)
    {
        var bytes = new byte[length];
        for (var i = 0; i < bytes.Length; i++)
            bytes[i] = (byte)(i * 31 % 251);
        return bytes;
    }

    private static byte[] Pack(bool zl02, byte[] data) => zl02 ? Zlib.PackZL02(data) : Zlib.PackZL01(data);

    private static string FormatName(bool zl02) => zl02 ? "zl02" : "zl01";

    private static void WriteSize(byte[] packed, bool zl02, uint size)
    {
        if (zl02)
            BinaryPrimitives.WriteUInt32BigEndian(packed.AsSpan(4), size);
        else
            BinaryPrimitives.WriteUInt32LittleEndian(packed.AsSpan(4), size);
    }

    private static byte[] WithSize(byte[] packed, bool zl02, uint size)
    {
        var copy = (byte[])packed.Clone();
        WriteSize(copy, zl02, size);
        return copy;
    }

    private static byte[] Headed(bool zl02, uint size, byte[] payload)
    {
        var buffer = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, zl02 ? Zlib.ZL02Signature : Zlib.ZL01Signature);
        WriteSize(buffer, zl02, size);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnpackZL_round_trips_at_each_size(bool zl02)
    {
        foreach (var length in new[] { 0, 1, 1_048_576 })
        {
            var original = Pattern(length);

            Assert.Equal(original, Zlib.UnpackZL(Pack(zl02, original)));
        }
    }

    [Theory]
    [InlineData(false, 2_147_483_591u, 8)]
    [InlineData(false, 2_147_483_592u, 4)]
    [InlineData(false, 4_294_967_295u, 4)]
    [InlineData(true, 2_147_483_591u, 8)]
    [InlineData(true, 2_147_483_592u, 4)]
    [InlineData(true, 4_294_967_295u, 4)]
    public void UnpackZL_refuses_a_huge_declared_size(bool zl02, uint declared, long offset)
    {
        foreach (var payload in new[] { EmptyZlibStream(), SixteenBytes() })
        {
            var src = Headed(zl02, declared, payload);
            AllocatedBy(() => Zlib.UnpackZL(src), out _);

            var allocated = AllocatedBy(() => Zlib.UnpackZL(src), out var thrown);

            var failure = Assert.IsType<ResFormatException>(thrown);
            Assert.Equal(FormatName(zl02), failure.FormatName);
            Assert.Equal(offset, failure.Offset);
            Assert.True(allocated < 1_048_576, $"{allocated} bytes allocated");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnpackZL_refuses_a_stream_longer_than_declared(bool zl02)
    {
        var src = WithSize(Pack(zl02, Pattern(100)), zl02, 99);

        var failure = Assert.Throws<ResFormatException>(() => Zlib.UnpackZL(src));

        Assert.Equal(FormatName(zl02), failure.FormatName);
        Assert.Equal(8, failure.Offset);
        Assert.IsType<InvalidDataException>(failure.InnerException);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnpackZL_refuses_a_stream_shorter_than_declared(bool zl02)
    {
        var src = WithSize(Pack(zl02, Pattern(100)), zl02, 101);

        var failure = Assert.Throws<ResFormatException>(() => Zlib.UnpackZL(src));

        Assert.Equal(FormatName(zl02), failure.FormatName);
        Assert.Equal(8, failure.Offset);
        Assert.IsType<InvalidDataException>(failure.InnerException);
    }

    [Fact]
    public void UnpackZL_short_or_foreign_buffers()
    {
        Assert.Null(Zlib.UnpackZL([1, 2, 3]));
        Assert.Null(Zlib.UnpackZL("ABCDEF"u8.ToArray()));
        Assert.Null(Zlib.UnpackZL("ABCD12345678"u8.ToArray()));

        var failure = Assert.Throws<ResFormatException>(() => Zlib.UnpackZL("ZL01\0\0"u8.ToArray()));

        Assert.Equal("zl01", failure.FormatName);
        Assert.Equal(4, failure.Offset);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnpackZL_applies_the_limit(bool zl02)
    {
        var original = new byte[65_536];
        var src = Pack(zl02, original);
        var under = new DecodeLimits { MaxDecompressedBytes = 65_535 };
        AllocatedBy(() => Zlib.UnpackZL(src, under), out _);

        var allocated = AllocatedBy(() => Zlib.UnpackZL(src, under), out var thrown);

        Assert.IsType<ImageLimitExceededException>(thrown);
        Assert.True(allocated < 32_768, $"{allocated} bytes allocated");
        Assert.Equal(original, Zlib.UnpackZL(src, new DecodeLimits { MaxDecompressedBytes = 65_536 }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnpackZL_cancelled_before_the_call(bool zl02)
    {
        var src = Pack(zl02, Pattern(65_536));
        using var source = new CancellationTokenSource();
        source.Cancel();
        var token = source.Token;
        AllocatedBy(() => Zlib.UnpackZL(src, DecodeLimits.Default, token), out _);

        var allocated = AllocatedBy(() => Zlib.UnpackZL(src, DecodeLimits.Default, token), out var thrown);

        Assert.True(thrown is OperationCanceledException, $"{thrown?.GetType().FullName ?? "nothing"} was thrown");
        Assert.True(allocated < 8_192, $"{allocated} bytes allocated");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnpackZL_old_signature_matches_default_limits(bool zl02)
    {
        var valid = Pack(zl02, Pattern(100));
        var mismatched = WithSize(valid, zl02, 101);

        Assert.Equal(Zlib.UnpackZL(valid, DecodeLimits.Default), Zlib.UnpackZL(valid));
        Assert.Throws<ResFormatException>(() => Zlib.UnpackZL(mismatched));
        Assert.Throws<ResFormatException>(() => Zlib.UnpackZL(mismatched, DecodeLimits.Default));
        Assert.Throws<ArgumentNullException>(() => Zlib.UnpackZL(valid, null!));
    }

    [Fact]
    public void UnpackZL_corrupt_stream_keeps_its_cause()
    {
        var src = Headed(zl02: false, 100, SixteenBytes());

        var failure = Assert.Throws<ResFormatException>(() => Zlib.UnpackZL(src));

        Assert.IsType<InvalidDataException>(failure.InnerException);
    }
}

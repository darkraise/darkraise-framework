using System.Buffers.Binary;
using Darkraise.Games.SpaceRanger.Res;
using Darkraise.Games.SpaceRanger.Res.Compression;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ZlibChunkStreamTests
{
    private const int HeaderSize = 8;

    private static byte[] Pattern(int length)
    {
        var bytes = new byte[length];
        for (var i = 0; i < bytes.Length; i++)
            bytes[i] = (byte)(i * 31 % 251);
        return bytes;
    }

    private static byte[] ThreeChunks() => ZlibChunkStream.Compress(Pattern(3_000), chunkSize: 1_000);

    private static int[] ChunkOffsets(byte[] packed)
    {
        var offsets = new List<int>();
        for (var at = 0; at < packed.Length; at += 4 + (int)BinaryPrimitives.ReadUInt32LittleEndian(packed.AsSpan(at)))
            offsets.Add(at);
        return [.. offsets];
    }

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

    private static ResFormatException Refused(byte[] src, int expectedSize, long offset)
    {
        var failure = Assert.Throws<ResFormatException>(() => ZlibChunkStream.Decompress(src, expectedSize, HeaderSize));

        Assert.Equal("pkg", failure.FormatName);
        Assert.Equal(offset, failure.Offset);
        return failure;
    }

    [Fact]
    public void Decompress_round_trips_three_chunks()
    {
        var original = Pattern(3_000);
        var packed = ZlibChunkStream.Compress(original, chunkSize: 1_000);

        Assert.Equal(3, ChunkOffsets(packed).Length);
        Assert.Equal(original, ZlibChunkStream.Decompress(packed, 3_000, HeaderSize));
    }

    // The last row passes the ratio check (2,100,000 x 1,032 is over the size), so only the array-length refusal stops it.
    [Theory]
    [InlineData(32, 2_147_483_591, 0)]
    [InlineData(32, 2_147_483_647, 0)]
    [InlineData(32, 33_025, 0)]
    [InlineData(32, 33_024, 4)]
    [InlineData(2_100_000, 2_147_483_647, 0)]
    public void Decompress_refuses_a_size_the_input_cannot_hold(int inputLength, int expectedSize, long offset)
    {
        var src = new byte[inputLength];
        AllocatedBy(() => ZlibChunkStream.Decompress(src, expectedSize), out _);

        var allocated = AllocatedBy(() => ZlibChunkStream.Decompress(src, expectedSize), out var thrown);

        var failure = Assert.IsType<ResFormatException>(thrown);
        Assert.Equal("pkg", failure.FormatName);
        Assert.Equal(offset, failure.Offset);
        Assert.True(allocated < 65_536, $"{allocated} bytes allocated");
    }

    [Fact]
    public void Decompress_applies_the_limit()
    {
        var original = new byte[65_536];
        var src = ZlibChunkStream.Compress(original);
        var under = new DecodeLimits { MaxDecompressedBytes = 65_535 };
        AllocatedBy(() => ZlibChunkStream.Decompress(src, 65_536, HeaderSize, under), out _);

        var allocated = AllocatedBy(() => ZlibChunkStream.Decompress(src, 65_536, HeaderSize, under), out var thrown);

        Assert.IsType<ImageLimitExceededException>(thrown);
        Assert.True(allocated < 32_768, $"{allocated} bytes allocated");
        Assert.Equal(
            original,
            ZlibChunkStream.Decompress(src, 65_536, HeaderSize, new DecodeLimits { MaxDecompressedBytes = 65_536 })
        );
    }

    [Fact]
    public void Decompress_cancelled_before_the_call()
    {
        var src = ZlibChunkStream.Compress(Pattern(65_536));
        using var source = new CancellationTokenSource();
        source.Cancel();
        var token = source.Token;
        AllocatedBy(() => ZlibChunkStream.Decompress(src, 65_536, HeaderSize, DecodeLimits.Default, token), out _);

        var allocated = AllocatedBy(
            () => ZlibChunkStream.Decompress(src, 65_536, HeaderSize, DecodeLimits.Default, token),
            out var thrown
        );

        Assert.True(thrown is OperationCanceledException, $"{thrown?.GetType().FullName ?? "nothing"} was thrown");
        Assert.True(allocated < 8_192, $"{allocated} bytes allocated");
    }

    [Fact]
    public void Decompress_old_signature_matches_default_limits()
    {
        var packed = ThreeChunks();
        var withoutTheLast = packed[..ChunkOffsets(packed)[2]];

        Assert.Equal(
            ZlibChunkStream.Decompress(packed, 3_000, HeaderSize, DecodeLimits.Default),
            ZlibChunkStream.Decompress(packed, 3_000, HeaderSize)
        );
        Refused(withoutTheLast, 3_000, withoutTheLast.Length);
        var failure = Assert.Throws<ResFormatException>(() =>
            ZlibChunkStream.Decompress(withoutTheLast, 3_000, HeaderSize, DecodeLimits.Default)
        );
        Assert.Equal(withoutTheLast.Length, failure.Offset);
        Assert.Throws<ArgumentNullException>(() => ZlibChunkStream.Decompress(packed, 3_000, HeaderSize, null!));
    }

    [Fact]
    public void Decompress_reports_malformed_chunks()
    {
        var packed = ThreeChunks();
        var offsets = ChunkOffsets(packed);

        var corrupt = (byte[])packed.Clone();
        var secondStream = offsets[1] + 4 + HeaderSize;
        corrupt.AsSpan(secondStream, offsets[2] - secondStream).Fill(0xFF);
        Assert.IsType<InvalidDataException>(Refused(corrupt, 3_000, offsets[1]).InnerException);

        byte[] shorterThanItsHeader = [4, 0, 0, 0, 0, 0, 0, 0];
        Refused(shorterThanItsHeader, 16, 0);

        Refused(packed[..(offsets[2] + 2)], 3_000, offsets[2]);

        var pastTheEnd = (byte[])packed.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(pastTheEnd, (uint)pastTheEnd.Length);
        Refused(pastTheEnd, 3_000, 0);
    }

    [Fact]
    public void Decompress_keeps_its_argument_checks()
    {
        var packed = ThreeChunks();

        Assert.Throws<ArgumentOutOfRangeException>(() => ZlibChunkStream.Decompress(packed, -1, HeaderSize));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ZlibChunkStream.Decompress(packed, -1, HeaderSize, DecodeLimits.Default)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() => ZlibChunkStream.Decompress(packed, 3_000, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ZlibChunkStream.Decompress(packed, 3_000, -1, DecodeLimits.Default));
        Assert.Throws<ArgumentOutOfRangeException>(() => ZlibChunkStream.Decompress(packed, -1, HeaderSize, null!));
    }
}

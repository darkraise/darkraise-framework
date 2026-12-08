using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Bmp;

// The ICC profile of a 124-byte header: bV5CSType at header byte 56, bV5ProfileData (an offset from the start of the
// info header, which is file byte 14) at 112 and bV5ProfileSize at 116.
public sealed class BmpIccTests
{
    private const uint Embedded = 0x4D424544; // 'MBED'
    private const uint Linked = 0x4C494E4B; // 'LINK'
    private const int PixelsEnd = 154;

    private static readonly BmpCodec Codec = new();

    // Blue, white, red, green from the top left, as Bgra8.
    private static readonly byte[] Pixels = [255, 0, 0, 255, 255, 255, 255, 255, 0, 0, 255, 255, 0, 255, 0, 255];

    private static byte[] Profile(int size)
    {
        var profile = new byte[size];
        for (int i = 0; i < size; i++)
            profile[i] = (byte)((i * 7) + 3);
        return profile;
    }

    // A 2x2 file of 24 bits with a 124-byte header: its pixel data is bytes 138 to 153 and the bytes of trailing
    // follow it. The profile fields are written as given, whatever the file holds.
    private static byte[] File(uint colourSpace, long profileAt, uint profileSize, byte[] trailing)
    {
        uint[] colours = [0x0000FF, 0xFFFFFF, 0xFF0000, 0x00FF00];
        byte[] file =
        [
            .. BmpFixture.Build(124, 2, 2, 24, 0, BmpFixture.Rows(2, 2, 24, (x, y) => colours[(y * 2) + x])),
            .. trailing,
        ];
        Assert.Equal(PixelsEnd + trailing.Length, file.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(14 + 56), colourSpace);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(14 + 112), (uint)(profileAt - 14));
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(14 + 116), profileSize);
        return file;
    }

    private static (ImageInfo Info, MemoryPixelSink Sink) Decode(IByteSource source, DecodeLimits limits)
    {
        var sink = new MemoryPixelSink();
        ImageInfo info = Codec.Decode(source, new DecodeRequest { Limits = limits }, sink, default);
        return (info, sink);
    }

    [Fact]
    public void An_embedded_profile_is_reported_by_Identify_and_Decode()
    {
        byte[] profile = Profile(3000);
        byte[] file = File(Embedded, PixelsEnd, 3000, profile);

        ImageInfo identified = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, default);
        var (decoded, sink) = Decode(ByteSource.FromMemory(file), DecodeLimits.Default);

        Assert.Equal(profile, identified.IccProfile);
        Assert.Equal(profile, decoded.IccProfile);
        Assert.Equal(profile, sink.Header!.IccProfile);
        Assert.Equal(Pixels, sink.Pixels);
        Assert.Empty(identified.Warnings);
        Assert.Empty(decoded.Warnings);
        Assert.Equal(MetadataSupport.IccProfile, Codec.MetadataSupport);
    }

    [Fact]
    public void A_profile_at_the_limit_and_at_the_end_of_the_file_is_reported()
    {
        byte[] profile = Profile(1024);
        byte[] file = File(Embedded, PixelsEnd, 1024, profile);
        var limits = DecodeLimits.Default with { MaxMetadataBytes = 1024 };

        Assert.Equal(profile, Codec.Identify(ByteSource.FromMemory(file), limits, default).IccProfile);
        Assert.Equal(profile, Decode(ByteSource.FromMemory(file), limits).Info.IccProfile);
    }

    [Theory]
    [InlineData("linked")]
    [InlineData("one byte past the end")]
    [InlineData("starts past the end")]
    [InlineData("offset near 4 GiB")]
    [InlineData("size near 4 GiB")]
    [InlineData("no size")]
    [InlineData("sRGB")]
    public void Linked_and_out_of_file_profiles_are_not_reported(string what)
    {
        byte[] trailing = Profile(3000);
        byte[] file = what switch
        {
            "linked" => File(Linked, PixelsEnd, 3000, trailing),
            "one byte past the end" => File(Embedded, PixelsEnd, 3001, trailing),
            "starts past the end" => File(Embedded, PixelsEnd + 3000, 16, trailing),
            "offset near 4 GiB" => File(Embedded, 14 + (long)uint.MaxValue, 16, trailing),
            "size near 4 GiB" => File(Embedded, PixelsEnd, uint.MaxValue, trailing),
            "no size" => File(Embedded, PixelsEnd, 0, trailing),
            _ => File(0x73524742, PixelsEnd, 3000, trailing),
        };
        // A limit the declared sizes are over: a profile that is not in the file is never charged.
        var limits = DecodeLimits.Default with
        {
            MaxMetadataBytes = 8,
        };

        ImageInfo identified = Codec.Identify(ByteSource.FromMemory(file), limits, default);
        var (decoded, sink) = Decode(ByteSource.FromMemory(file), limits);

        Assert.Null(identified.IccProfile);
        Assert.Null(decoded.IccProfile);
        Assert.Null(sink.Header!.IccProfile);
        Assert.Empty(identified.Warnings);
        Assert.Empty(decoded.Warnings);
        Assert.Equal(Pixels, sink.Pixels);
    }

    [Fact]
    public void A_profile_over_MaxMetadataBytes_throws_before_it_is_read()
    {
        byte[] file = File(Embedded, PixelsEnd, 2000, Profile(2000));
        var limits = DecodeLimits.Default with { MaxMetadataBytes = 1024 };

        using var identified = new RecordingByteSource(ByteSource.FromMemory(file));
        Assert.Throws<ImageLimitExceededException>(() => Codec.Identify(identified, limits, default));
        using var decoded = new RecordingByteSource(ByteSource.FromMemory(file));
        Assert.Throws<ImageLimitExceededException>(() => Decode(decoded, limits));

        foreach (var source in (RecordingByteSource[])[identified, decoded])
        {
            Assert.NotEmpty(source.Reads);
            Assert.DoesNotContain(source.Reads, read => read.Offset >= PixelsEnd && read.Offset < PixelsEnd + 2000);
        }
    }

    [Fact]
    public void The_profile_is_reported_beside_a_truncation_warning()
    {
        // The profile sits before the pixel data, which is cut one byte short.
        byte[] profile = Profile(64);
        byte[] whole = BmpFixture.Build(124, 2, 2, 24, 0, new byte[16], palette: profile);
        BinaryPrimitives.WriteUInt32LittleEndian(whole.AsSpan(14 + 56), Embedded);
        BinaryPrimitives.WriteUInt32LittleEndian(whole.AsSpan(14 + 112), 124);
        BinaryPrimitives.WriteUInt32LittleEndian(whole.AsSpan(14 + 116), 64);
        byte[] file = whole[..^3];

        ImageInfo identified = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, default);
        ImageInfo decoded = Decode(ByteSource.FromMemory(file), DecodeLimits.Default).Info;

        Assert.Equal(profile, identified.IccProfile);
        Assert.Equal(profile, decoded.IccProfile);
        Assert.Equal("bmp.truncated", Assert.Single(identified.Warnings).Code);
        Assert.Equal(identified.Warnings, decoded.Warnings);
    }
}

using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

public sealed class SequenceHeaderTests
{
    public static TheoryData<int> ObuHeaderCases => Av1Vectors.Indexes("obu-header");

    [Theory]
    [MemberData(nameof(ObuHeaderCases))]
    public void Matches_libaom_headers(int index)
    {
        (Av1EncodeSettings settings, SizeI size, string expected) = Case(index);

        Assert.Equal(expected, Convert.ToHexStringLower(Av1SequenceHeader.Write(settings, size)));
    }

    [Theory]
    [InlineData(8, "420", 0)]
    [InlineData(10, "420", 0)]
    [InlineData(8, "mono", 0)]
    [InlineData(10, "mono", 0)]
    [InlineData(8, "444", 1)]
    [InlineData(10, "444", 1)]
    [InlineData(12, "420", 2)]
    [InlineData(12, "mono", 2)]
    [InlineData(12, "444", 2)]
    [InlineData(8, "422", 2)]
    [InlineData(10, "422", 2)]
    public void Profiles_and_levels(int bitDepth, string layout, int profile)
    {
        Assert.Equal(profile, Av1Profiles.For(bitDepth, Layout(layout)));
    }

    [Theory]
    [InlineData(1, 1, 1, 30.0, 0)]
    [InlineData(512, 288, 1, 30.0, 0)]
    [InlineData(2049, 9, 1, 30.0, 1)]
    [InlineData(1920, 1080, 1, 30.0, 8)]
    [InlineData(6144, 384, 1, 30.0, 8)]
    [InlineData(1920, 1080, 10, 30.0, 8)]
    [InlineData(1920, 1080, 10, 60.0, 9)]
    [InlineData(1920, 1080, 10, 120.0, 12)]
    [InlineData(512, 288, 10, 151.0, 8)]
    [InlineData(4096, 2176, 1, 30.0, 12)]
    [InlineData(4096, 2176, 10, 120.0, 14)]
    [InlineData(8448, 16, 1, 30.0, 16)]
    [InlineData(16384, 2176, 1, 30.0, 16)]
    [InlineData(8192, 4352, 10, 240.0, 31)]
    [InlineData(8193, 8193, 1, 30.0, 31)]
    [InlineData(16385, 1, 1, 30.0, 31)]
    public void Levels_follow_the_level_table(int width, int height, int frames, double frameRate, int level)
    {
        Assert.Equal(level, Av1Levels.Select(new SizeI(width, height), frames, frameRate));
    }

    [Theory]
    [MemberData(nameof(ObuHeaderCases))]
    public void Config_record(int index)
    {
        (Av1EncodeSettings settings, SizeI size, string expected) = Case(index);
        byte[] libaom = Convert.FromHexString(expected);
        (int profile, int level) = ProfileAndLevel(libaom);
        (int x, int y) = settings.Layout switch
        {
            Av1ChromaLayout.Y444 => (0, 0),
            Av1ChromaLayout.Y422 => (1, 0),
            _ => (1, 1),
        };

        byte[] record = Av1SequenceHeader.ConfigRecord(settings, size);

        Assert.Equal(0x81, record[0]);
        Assert.Equal((profile << 5) | level, record[1]);
        int flags =
            ((settings.BitDepth > 8 ? 1 : 0) << 6)
            | ((settings.BitDepth == 12 ? 1 : 0) << 5)
            | ((settings.Layout == Av1ChromaLayout.Mono ? 1 : 0) << 4)
            | (x << 3)
            | (y << 2);
        Assert.Equal(flags, record[2]);
        Assert.Equal(0, record[3]);
        Assert.Equal(libaom, record[4..]);
    }

    [Fact]
    public void Obu_sizes_are_leb128()
    {
        byte[] small = ObuWriter.Write(ObuType.Frame, new byte[127]);
        byte[] large = ObuWriter.Write(ObuType.Frame, new byte[300]);
        byte[] empty = ObuWriter.Write(ObuType.SequenceHeader, []);

        Assert.Equal(new byte[] { 0x32, 0x7F }, small[..2]);
        Assert.Equal(129, small.Length);
        Assert.Equal(new byte[] { 0x32, 0xAC, 0x02 }, large[..3]);
        Assert.Equal(303, large.Length);
        Assert.Equal(new byte[] { 0x0A, 0x00 }, empty);
    }

    [Fact]
    public void Refuses_what_no_header_can_carry()
    {
        var settings = new Av1EncodeSettings { Layout = Av1ChromaLayout.Y420, MatrixCoefficients = 0 };
        Assert.Throws<ArgumentException>(() => Av1SequenceHeader.Write(settings, new SizeI(8, 8)));
        Assert.Throws<ArgumentException>(() => Av1SequenceHeader.Write(new Av1EncodeSettings(), new SizeI(8, 8), frames: 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => Av1SequenceHeader.Write(new Av1EncodeSettings(), new SizeI(65537, 8)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Av1Profiles.For(9, Av1ChromaLayout.Y420));
    }

    private static (Av1EncodeSettings Settings, SizeI Size, string Expected) Case(int index)
    {
        JsonElement vector = Av1Vectors.Load("obu-header")[index];
        JsonElement input = vector.GetProperty("in");
        var settings = new Av1EncodeSettings
        {
            BitDepth = input.GetProperty("depth").GetInt32(),
            Layout = Layout(input.GetProperty("layout").GetString()),
            FullRange = input.GetProperty("fullRange").GetInt32() == 1,
            MatrixCoefficients = input.GetProperty("matrix").GetInt32(),
            ColourPrimaries = input.GetProperty("primaries").GetInt32(),
            TransferCharacteristics = input.GetProperty("transfer").GetInt32(),
            StillPicture = input.GetProperty("still").GetInt32() == 1,
            Speed = input.GetProperty("speed").GetInt32(),
        };
        var size = new SizeI(input.GetProperty("width").GetInt32(), input.GetProperty("height").GetInt32());
        return (settings, size, vector.GetProperty("out").GetString()!);
    }

    private static Av1ChromaLayout Layout(string? name) =>
        name switch
        {
            "mono" => Av1ChromaLayout.Mono,
            "420" => Av1ChromaLayout.Y420,
            "422" => Av1ChromaLayout.Y422,
            "444" => Av1ChromaLayout.Y444,
            _ => throw new InvalidDataException($"layout '{name}'"),
        };

    // seq_profile and seq_level_idx[0] read from libaom's OBU: after the header byte and a one-byte size, the reduced
    // header puts the level at bit 5 and the full header at bit 24.
    private static (int Profile, int Level) ProfileAndLevel(byte[] obu)
    {
        Assert.True(obu[1] < 0x80);
        byte[] payload = obu[2..];
        int Bits(int offset, int count)
        {
            int value = 0;
            for (int i = offset; i < offset + count; i++)
                value = (value << 1) | ((payload[i >> 3] >> (7 - (i & 7))) & 1);
            return value;
        }

        bool reduced = Bits(4, 1) == 1;
        return (Bits(0, 3), Bits(reduced ? 5 : 24, 5));
    }
}

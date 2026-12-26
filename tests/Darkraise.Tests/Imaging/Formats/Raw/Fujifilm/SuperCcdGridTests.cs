using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Fujifilm;
using Darkraise.Imaging.Primitives;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Tests.Imaging.Formats.Raw.Fujifilm;

// The hashes are those of dcraw 9.28's own lines (crop_masked_pixels, fuji_rotate), compiled around the samples made here.
public class SuperCcdGridTests
{
    [Theory]
    [InlineData(64, 90, true, 109, "4ace7d2464e4bd8a")]
    [InlineData(63, 80, true, 103, "f9170f446327550c")]
    [InlineData(96, 40, false, 88, "240057abab1ec787")]
    [InlineData(90, 33, false, 78, "0221cc4f334f76a8")]
    public void The_stored_samples_stand_in_the_diamond_as_dcraw_puts_them(
        int width,
        int height,
        bool hasShiftedRows,
        int side,
        string sha256
    )
    {
        var grid = SuperCcdGrid.Create(new SizeI(width, height), hasShiftedRows);
        Assert.Equal((new SizeI(width, height), new SizeI(side, side - 1)), (grid.Stored, grid.Diamond));

        foreach (int workers in (int[])[1, 8])
        {
            RawPicture stored = Picture(grid.Stored, 1, i => (ushort)((uint)i * 40503 + 12345 >> 3));
            using RawPicture diamond = new SuperCcdDiamondCorrection(grid).Apply(stored, CameraStream.Context(workers));

            Assert.Equal((side, side - 1, 1), (diamond.Width, diamond.Height, diamond.Channels));
            Assert.True(diamond.Mosaic!.IsBayer);
            Assert.Equal(sha256, Hash(diamond));
        }
    }

    [Theory]
    [InlineData(64, 90, true, 89, 63, "38f3e7f4448c8491")]
    [InlineData(63, 80, true, 87, 56, "02f40f8183677630")]
    [InlineData(96, 40, false, 66, 56, "43af6a2baa83b73f")]
    [InlineData(90, 33, false, 62, 46, "68fad3b6297ae4a6")]
    public void The_diamond_is_turned_as_dcraw_turns_it(
        int width,
        int height,
        bool hasShiftedRows,
        int turnedWidth,
        int turnedHeight,
        string sha256
    )
    {
        var grid = SuperCcdGrid.Create(new SizeI(width, height), hasShiftedRows);
        Assert.Equal(new SizeI(turnedWidth, turnedHeight), grid.Turned);

        foreach (int workers in (int[])[1, 8])
        {
            RawPicture diamond = Picture(grid.Diamond, 3, i => (ushort)((uint)i * 52429 + 777 >> 5));
            using RawPicture turned = new SuperCcdTurnCorrection(grid).Apply(diamond, CameraStream.Context(workers));

            Assert.Equal((turnedWidth, turnedHeight, 3), (turned.Width, turned.Height, turned.Channels));
            Assert.Null(turned.Mosaic);
            Assert.Equal(sha256, Hash(turned));
        }
    }

    // dcraw's colours at the places of the stored samples.
    [Theory]
    [InlineData(64, 90, true, "02112011")]
    [InlineData(63, 80, true, "02112011")]
    [InlineData(96, 40, false, "01212101")]
    [InlineData(90, 33, false, "01212101")]
    public void The_colours_of_the_stored_samples_repeat_as_the_diamonds_ask(
        int width,
        int height,
        bool hasShiftedRows,
        string colors
    )
    {
        RawMosaic mosaic = SuperCcdGrid.Create(new SizeI(width, height), hasShiftedRows).StoredMosaic;

        Assert.Equal(hasShiftedRows ? (2, 4) : (4, 2), (mosaic.Columns, mosaic.Rows));
        Assert.Equal(colors, string.Concat(mosaic.Colors));
    }

    [Fact]
    public void A_correction_counts_the_picture_it_makes()
    {
        var grid = SuperCcdGrid.Create(new SizeI(64, 90), hasShiftedRows: true);

        Assert.Equal(109 * 108 * 2, new SuperCcdDiamondCorrection(grid).ExtraBytes(64, 90, 1));
        Assert.Equal(89 * 63 * 3 * 2, new SuperCcdTurnCorrection(grid).ExtraBytes(109, 108, 3));
    }

    [Theory]
    [InlineData(3, 100)]
    [InlineData(100, 3)]
    [InlineData(60_000, 200)]
    [InlineData(200, 60_000)]
    public void A_sensor_of_a_few_places_or_a_long_narrow_one_is_refused(int width, int height) =>
        Assert.Throws<MalformedFileException>(() => SuperCcdGrid.Create(new SizeI(width, height), hasShiftedRows: false));

    private static RawPicture Picture(SizeI size, int channels, Func<int, ushort> sample)
    {
        int stride = size.Width * channels * sizeof(ushort);
        var picture = new RawPicture(CodecBuffers.Rent(stride * size.Height), 0, stride, size.Width, size.Height, channels, null);
        for (int y = 0, i = 0; y < size.Height; y++)
        {
            Span<ushort> row = picture.Row(y);
            for (int x = 0; x < row.Length; x++, i++)
                row[x] = sample(i);
        }

        return picture;
    }

    private static string Hash(RawPicture picture)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int y = 0; y < picture.Height; y++)
            hash.AppendData(MemoryMarshal.AsBytes(picture.Row(y)));
        return Convert.ToHexStringLower(hash.GetHashAndReset())[..16];
    }
}

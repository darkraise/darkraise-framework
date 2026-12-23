using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Heic.Hevc;
using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Syntax;

public class HevcParameterSetsTests
{
    public static TheoryData<string> All() => HeicEncodeCorpus.Ids(_ => true);

    // A field of the sets that differs from the reference's, where the slice depends on it, changes the picture.
    [Theory]
    [MemberData(nameof(All))]
    public void The_reference_slice_behind_the_sets_decodes_to_the_reference_picture(string id)
    {
        HeicEncodeCase row = HeicEncodeCorpus.Case(id);
        HevcEncoderInput input = HeicEncodeCorpus.Input(row);
        HevcPicture picture = new HevcDecoder().DecodePicture(
            [
                HevcParameterSets.Vps(input, row.Settings),
                HevcParameterSets.Sps(input, row.Settings),
                HevcParameterSets.Pps(row.Settings),
                HeicEncodeCorpus.Slice(row),
            ],
            TestContext.Current.CancellationToken
        );
        Assert.Equal((row.CodedWidth, row.CodedHeight), Shown(picture.Sps));
        (ushort[], int)[] planes = row.HasChroma
            ? [(picture.Y, picture.Width), (picture.Cb!, picture.ChromaWidth), (picture.Cr!, picture.ChromaWidth)]
            : [(picture.Y, picture.Width)];
        Assert.Equal(row.Reconstruction, HeicEncodeCorpus.Hash(row, planes));
    }

    // Kvazaar's window of a 4:0:0 picture is half as large, which this one's decoded size shows.
    [Theory]
    [InlineData(false, 34, 18)]
    [InlineData(true, 34, 18)]
    [InlineData(true, 40, 24)]
    public void The_window_shows_the_input_size(bool hasChroma, int width, int height)
    {
        HevcSps sps = ReadSps(Input(width, height, hasChroma), 8);
        Assert.Equal((40, 24), (sps.Width, sps.Height));
        Assert.Equal((width, height), Shown(sps));
    }

    // general_profile_idc, the compatibility flags, the constraint flags of Table A.2 and general_level_idc.
    // Without the flag a decoder infers limited range, and an alpha picture, which has no colr property, would be widened.
    [Theory]
    [InlineData(8, true)]
    [InlineData(10, true)]
    [InlineData(8, false)]
    [InlineData(10, false)]
    public void The_sequence_states_full_range_and_no_colour(int depth, bool hasChroma)
    {
        HevcVui vui = Assert.IsType<HevcVui>(ReadSps(Input(16, 16, hasChroma), depth).Vui);

        Assert.True(vui.VideoFullRange);
        Assert.False(vui.ColourDescriptionPresent);
    }

    [Theory]
    [InlineData(8, true, "0370000000B000000000001E")]
    [InlineData(10, true, "0220000000B000000000001E")]
    [InlineData(8, false, "0408000000BFC8000000001E")]
    [InlineData(10, false, "0408000000BDC8000000001E")]
    public void The_configuration_names_the_profile_and_the_format(int depth, bool hasChroma, string profile)
    {
        HevcEncoderInput input = Input(34, 18, hasChroma);
        var settings = new HevcEncoderSettings(depth, 30, HevcSearchEffort.Slow);
        var picture = new HevcEncodedPicture(
            HevcParameterSets.Vps(input, settings),
            HevcParameterSets.Sps(input, settings),
            HevcParameterSets.Pps(settings),
            []
        );
        byte[] record = HevcParameterSets.Configuration(picture);

        string format = (hasChroma, depth) switch
        {
            (true, 8) => "FDF8F8",
            (true, _) => "FDFAFA",
            (false, 8) => "FCF8F8",
            _ => "FCFAFA",
        };
        Assert.Equal("01" + profile + "F000FC" + format + "00000F03", Convert.ToHexString(record.AsSpan(0, 23)));
        Assert.Equal(0xA0, record[23]);
        HevcConfiguration read = HevcConfiguration.Parse(record);
        Assert.Equal(4, read.LengthSize);
        Assert.Equal([picture.Vps, picture.Sps, picture.Pps], read.Units.Select(unit => unit.ToArray()));
    }

    // Table A.8: MaxLumaPs, and sides of at most the square root of eight times it.
    [Theory]
    [InlineData(192, 192, 30)]
    [InlineData(200, 192, 60)]
    [InlineData(536, 8, 30)]
    [InlineData(544, 8, 60)]
    [InlineData(480, 256, 60)]
    [InlineData(480, 264, 63)]
    [InlineData(8, 992, 63)]
    [InlineData(512, 480, 63)]
    [InlineData(520, 480, 90)]
    [InlineData(960, 576, 90)]
    [InlineData(960, 584, 93)]
    [InlineData(1280, 768, 93)]
    [InlineData(1288, 768, 120)]
    [InlineData(2176, 1024, 120)]
    [InlineData(2184, 1024, 150)]
    [InlineData(4216, 8, 120)]
    [InlineData(4224, 8, 150)]
    [InlineData(4096, 2176, 150)]
    [InlineData(4096, 2184, 180)]
    [InlineData(8440, 8, 150)]
    [InlineData(8, 8448, 180)]
    [InlineData(8192, 4352, 180)]
    [InlineData(16888, 2104, 180)]
    public void The_level_is_the_smallest_that_holds_the_picture(int width, int height, int level) =>
        Assert.Equal(level, HevcLevels.For(width, height));

    [Theory]
    [InlineData(8192, 4360)]
    [InlineData(16896, 8)]
    [InlineData(8, 16896)]
    public void A_picture_beyond_the_highest_level_is_refused(int width, int height) =>
        Assert.Throws<ArgumentException>(() => HevcLevels.For(width, height));

    private static (int Width, int Height) Shown(HevcSps sps) =>
        (sps.Width - sps.CropLeft - sps.CropRight, sps.Height - sps.CropTop - sps.CropBottom);

    private static HevcSps ReadSps(HevcEncoderInput input, int depth) =>
        HevcSps.Read(
            HevcNalUnit.Parse(HevcParameterSets.Sps(input, new HevcEncoderSettings(depth, 30, HevcSearchEffort.Slow))),
            null
        );

    private static HevcEncoderInput Input(int width, int height, bool hasChroma)
    {
        ushort[]? chroma = hasChroma ? new ushort[width * height / 4] : null;
        return HevcEncoderInput.Whole(width, height, new ushort[width * height], chroma, chroma);
    }
}

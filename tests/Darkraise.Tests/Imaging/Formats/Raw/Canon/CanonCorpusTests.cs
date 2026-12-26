using System.Text.Json;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Canon;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Tests.Imaging.Formats.Raw.Canon;

// Every cut of conformance/raw-vendor-canon against what LibRaw reads from it.
public class CanonCorpusTests
{
    private const string EosD30 = "canon-eos-d30";
    private const string Eos5Ds = "canon-eos-5ds";

    public static TheoryData<string> Cases => [.. VendorCase.Load(CanonFiles.Part).Select(item => item.Id)];

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_samples_and_facts_are_the_references(string id)
    {
        LaterFolder.SkipWithout(id);
        VendorCase item = CanonFiles.Case(id);
        using IByteSource source = item.Open();
        IRawFormatReader reader = CanonFiles.Reader(item.Extension);
        RawDecodeContext context = CameraStream.Context();

        using RawFrame frame = reader.ReadFrame(source, context);
        item.AssertSamples(frame);

        RawFrameFacts facts = frame.Facts;
        RectI area = item.Area("area");

        // LibRaw leaves out the last column and row of an area that the file states and no table has.
        if (id == Eos5Ds)
            area = area with { Width = area.Width + 1, Height = area.Height + 1 };
        Assert.Equal(area, facts.ActiveArea);
        double white = item.Facts.GetProperty("white").GetDouble();
        Assert.All(facts.Levels.White, level => Assert.Equal(white, level));
        if (frame.Channels == 3)
        {
            Assert.Null(facts.Mosaic);
            Assert.Equal([0, 0, 0], facts.Levels.Black);
        }
        else
        {
            Assert.Equal(Array.ConvertAll(item.Black(), level => (double)level), Expand(facts.Levels));
            uint filters = item.Facts.GetProperty("filters").GetUInt32();
            byte[] colors = [.. Enumerable.Range(0, 4).Select(place => Color(filters, place))];
            Assert.Equal(colors, facts.Mosaic!.Colors);
        }

        // The camera balanced the D30's picture itself and did not store the gains, which LibRaw reports as -1.
        float[] gains = [.. item.Facts.GetProperty("camMul").EnumerateArray().Take(3).Select(gain => gain.GetSingle())];
        Assert.Equal(id == EosD30 ? [0, 0, 0] : gains, facts.Color.CamMul[..3]);
        Assert.Equal(item.Facts.GetProperty("make").GetString(), facts.Color.Make);
        Assert.Equal(item.Facts.GetProperty("model").GetString(), facts.Color.Model);
        Assert.Equal(facts.Color.CamMul, reader.ReadColor(source, context).CamMul);

        var size = reader.ReadSize(source, context);
        Assert.Equal((facts.Crop.Width, facts.Crop.Height), (size.Width, size.Height));
        Assert.Equal(facts.Crop, RectI.Intersect(facts.Crop, new RectI(0, 0, area.Width, area.Height)));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Eight_workers_give_the_bytes_of_one(string id)
    {
        VendorCase item = CanonFiles.Case(id);
        using IByteSource source = item.Open();
        IRawFormatReader reader = CanonFiles.Reader(item.Extension);

        using RawFrame one = reader.ReadFrame(source, CameraStream.Context(1));
        using RawFrame eight = reader.ReadFrame(source, CameraStream.Context(8));

        item.AssertSamples(one);
        item.AssertSamples(eight);
    }

    // The EOS 40D's sRAW states a part of 1,936 of its 1,944 columns, the 5DS one as large as the picture.
    [Theory]
    [InlineData("canon-eos-40d", 1936, 32)]
    [InlineData(Eos5Ds, 8688, 24)]
    public void The_picture_is_the_part_the_camera_states(string id, int width, int height)
    {
        using IByteSource source = CanonFiles.Case(id).Open();

        var size = new CanonCr2Reader().ReadSize(source, CameraStream.Context());

        Assert.Equal((width, height), (size.Width, size.Height));
    }

    // The mRAW of the EOS 50D and 5D Mark II states the part of the sRAW, 2,352 by 1,568 of 3,267 by 2,178.
    [Theory]
    [InlineData(1400, 29, 1944, 40)]
    [InlineData(1500, 38, 1500, 38)]
    [InlineData(1900, 20, 1900, 20)]
    public void A_part_far_from_both_sides_of_a_small_raw_is_another_picture_s(int width, int height, int shown, int rows)
    {
        // Tag 0x9A of the cut holds 0, 1936, 32, 0, 0.
        byte[] stated = CameraStream.Hex("00000000 90070000 20000000 00000000 00000000");
        using IByteSource inner = CanonFiles.Case("canon-eos-40d").Open();
        byte[] head = new byte[64 * 1024];
        inner.ReadAt(0, head);
        int place = head.AsSpan().IndexOf(stated);
        Assert.True(place > 0);
        using var source = new CanonFiles.Damaged(
            inner,
            inner.Length,
            (place + 4, (byte)width),
            (place + 5, (byte)(width >> 8)),
            (place + 8, (byte)height)
        );

        var size = new CanonCr2Reader().ReadSize(source, CameraStream.Context());

        Assert.Equal((shown, rows), (size.Width, size.Height));
    }

    private static double[] Expand(RawLevels levels) =>
        levels.Black.Length == 1 ? [.. Enumerable.Repeat(levels.Black[0], 4)] : levels.Black;

    [Fact]
    public void The_EOS_1D_has_a_preview_of_plain_rows()
    {
        using IByteSource source = CanonFiles.Case("canon-eos-1d").Open();

        RawPreview preview = Assert.Single(CanonFiles.Reader(".tif").ReadPreviews(source, CameraStream.Context()));

        Assert.Equal(new RawPreview(RawPreviewKind.Rgb8, 9472, 165_888, 288, 192, 1), preview);
    }

    // LibRaw's number of the two greens is 1 and 3.
    private static byte Color(uint filters, int place)
    {
        int color = (int)(filters >> (((place >> 1 << 1) | (place & 1)) << 1)) & 3;
        return (byte)(color == 3 ? 1 : color);
    }
}

using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Canon;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Tests.Imaging.Formats.Raw.Canon;

// The boxes and facts of a CR3, which need no decoder of its samples.
public class CanonCr3Tests
{
    private const string Sx70 = "canon-powershot-sx70-hs";
    private const string Eos250D = "canon-eos-250d";

    [Theory]
    [InlineData(Sx70)]
    [InlineData(Eos250D)]
    public void The_facts_are_the_references(string id)
    {
        LaterFolder.SkipWithout(id);
        VendorCase item = CanonFiles.Cr3Case(id);
        using IByteSource source = item.Open();
        RawDecodeContext context = CameraStream.Context();
        Cr3File file = Cr3File.Open(source, context);
        Cr3Picture stored = file.Picture!;
        var picture = new CanonPicture(
            file.ReadCamera(),
            (int)stored.Width,
            (int)stored.Height,
            stored.Stream.Bits,
            stored.Layout,
            file.Names.Orientation,
            context
        );

        using RawFrame frame = picture.Read(Clear, context);

        RawFrameFacts facts = frame.Facts;
        Assert.Equal(item.Area("area"), facts.ActiveArea);
        Assert.Equal(Array.ConvertAll(item.Black(), level => (double)level), facts.Levels.Black);
        Assert.Equal(item.Facts.GetProperty("white").GetDouble(), Assert.Single(facts.Levels.White));
        Assert.Equal([0, 1, 1, 2], facts.Mosaic!.Colors);
        Assert.Equal(item.Facts.GetProperty("model").GetString(), facts.Color.Model);
        float[] gains = [.. item.Facts.GetProperty("camMul").EnumerateArray().Take(3).Select(gain => gain.GetSingle())];
        Assert.Equal(gains, facts.Color.CamMul[..3]);
        Assert.Equal(gains, new CanonCr3Reader().ReadColor(source, context).CamMul[..3]);

        static void Clear(RawFrame frame)
        {
            for (int y = 0; y < frame.Height; y++)
                frame.Row(y).Clear();
        }
    }

    // The first raw track is a picture of 1,444 columns for the camera's screen.
    [Theory]
    [InlineData(Sx70, 5344, 6539656L, 23167232L)]
    [InlineData(Eos250D, 6288, 3600227L, 10426880L)]
    public void The_track_of_the_most_samples_is_the_picture(string id, int width, long offset, long length)
    {
        using IByteSource source = CanonFiles.Cr3Case(id).Open();

        Cr3Picture picture = Cr3File.Open(source, CameraStream.Context()).Picture!;

        Assert.Equal((width, 48u), ((int)picture.Width, picture.Height));
        Assert.Equal((offset, length, 14), (picture.Stream.Offset, picture.Stream.Length, picture.Stream.Bits));
        Assert.Equal([0xFF, 0x00, 0x00, 0x30, 0x01, 0x00], picture.Header[..6]);
        Assert.Equal(52, picture.Header.Length);
    }

    [Fact]
    public void The_thumbnail_is_a_preview()
    {
        using IByteSource source = CanonFiles.Cr3Case(Sx70).Open();

        RawPreview preview = Assert.Single(new CanonCr3Reader().ReadPreviews(source, CameraStream.Context()));

        Assert.Equal(new RawPreview(RawPreviewKind.Jpeg, 6632, 18_516, 160, 120, 1), preview);
    }

    // Without the files of Formats/Raw/LibRaw the samples are refused by name; with them they are read.
    [Fact]
    public void Only_the_samples_need_a_decoder_that_may_be_missing()
    {
        VendorCase item = CanonFiles.Cr3Case(Sx70);
        using IByteSource source = item.Open();
        var reader = new CanonCr3Reader();
        RawDecodeContext context = CameraStream.Context();

        var size = reader.ReadSize(source, context);
        Assert.Equal((5344, 48), (size.Width, size.Height));
        if (!HasLaterRows)
        {
            var refusal = Assert.Throws<UnsupportedFormatException>(() => reader.ReadFrame(source, context));
            Assert.Contains("CR3", refusal.Message, StringComparison.Ordinal);
            return;
        }

        using RawFrame frame = reader.ReadFrame(source, context);
        item.AssertSamples(frame);
    }

    // Bits at places 32 and 56 say that the decoded depth stands at place 84.
    [Fact]
    public void A_picture_of_fewer_bits_has_the_depth_it_is_decoded_to()
    {
        byte[] header = new byte[88];
        (header[24], header[25], header[26], header[32], header[56], header[84]) = (10, 0x40, 0x30, 0x80, 0x40, 14);

        Assert.Equal(14, Cr3Picture.BitsOf(header));
        header[56] = 0;
        Assert.Equal(10, Cr3Picture.BitsOf(header));
        Assert.Equal(10, Cr3Picture.BitsOf(header.AsSpan(0, 60)));
    }

    // The preview of about 1,600 columns lies in a box of Canon's beside `moov`. Its header has the width at 6 and the bytes of
    // the JPEG at 12.
    [Fact]
    public void The_larger_preview_has_its_size_and_place()
    {
        byte[] jpeg = CameraStream.Hex("FFD8 FFC0 000B 08 0438 0654 01 011100 FFD9");
        byte[] header = CameraStream.Hex("00000000 0001 0654 0438 0001");
        byte[] preview = Box("PRVW", [.. header, 0, 0, 0, (byte)jpeg.Length, .. jpeg]);
        byte[] uuid = CameraStream.Hex("eaf42b5e1c984b88b9fbb7dc406e4d16");
        byte[] canon = CameraStream.Hex("85c0b687820f11e08111f4ce462b6a48");
        byte[] names = CameraStream.Hex("49492A00 08000000 0100 1001 0200 02000000 52000000 00000000");
        byte[] start =
        [
            .. Box("ftyp", [.. "crx "u8, 0, 0, 0, 1]),
            .. Box("moov", Box("uuid", [.. canon, .. Box("CMT1", names)])),
        ];
        byte[] file = [.. start, .. Box("uuid", [.. uuid, .. new byte[8], .. preview])];
        using IByteSource source = CameraStream.Source(file);

        RawPreview found = Assert.Single(new CanonCr3Reader().ReadPreviews(source, CameraStream.Context()));

        long place = file.Length - jpeg.Length;
        Assert.Equal(new RawPreview(RawPreviewKind.Jpeg, place, jpeg.Length, 1620, 1080, 1), found);
    }

    [Fact]
    public void A_file_without_the_cameras_directory_is_refused()
    {
        byte[] file = [0, 0, 0, 16, .. "ftypcrx "u8, 0, 0, 0, 1];

        Assert.Throws<MalformedFileException>(() => Cr3File.Open(CameraStream.Source(file), CameraStream.Context()));
    }

    // Whether this build has the files that come from LibRaw: the rows that only its table has, and the decoder.
    private static bool HasLaterRows => CameraTable.TryFind("Canon", "PowerShot SX70 HS", out _);

    private static byte[] Box(string type, ReadOnlySpan<byte> payload) =>
        [0, 0, (byte)(payload.Length + 8 >> 8), (byte)(payload.Length + 8), .. Encoding.ASCII.GetBytes(type), .. payload];
}

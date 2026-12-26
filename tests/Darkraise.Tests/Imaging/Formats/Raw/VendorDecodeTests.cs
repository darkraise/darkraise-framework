using Darkraise.Assets;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Codecs.Raw;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Tests.Imaging.Formats.Raw;

// Whole decodes by the public decoder, which knows a file by its content alone.
public class VendorDecodeTests
{
    // One cut of each reader, and more of the makers with several forms.
    [Theory]
    [InlineData("canon", "canon-eos-5d-mark-ii")]
    [InlineData("canon", "canon-eos-40d")]
    [InlineData("canon", "canon-eos-d30")]
    [InlineData("libraw", "canon-powershot-sx70-hs")]
    [InlineData("nikon-sony", "nikon-d3-lossless-14-bits")]
    [InlineData("nikon-sony", "sony-dslr-a700")]
    [InlineData("fujifilm", "fujifilm-x-pro1")]
    [InlineData("fujifilm", "fujifilm-finepix-s5000")]
    [InlineData("compact", "olympus-e-pm2")]
    [InlineData("compact", "panasonic-dmc-lx7")]
    [InlineData("compact", "pentax-k10d")]
    [InlineData("compact", "samsung-nx300")]
    [InlineData("medium", "phase-one-p65plus")]
    [InlineData("medium", "hasselblad-h3d")]
    [InlineData("gopro", "gopro-hero7-black--smallest")]
    [InlineData("legacy", "minolta-dimage-5")]
    [InlineData("legacy", "kodak-dc120")]
    [InlineData("legacy", "leaf-aptus-22")]
    [InlineData("legacy", "epson-r-d1")]
    [InlineData("sigma", "sigma-dp2-merrill")]
    public void A_file_decodes_to_the_size_its_header_gives(string part, string id)
    {
        LaterFolder.SkipWithout(id);
        using IByteSource source = Assert.Single(VendorCase.Load(part), item => item.Id == id).Open();
        SizeI size = RawFormats.Resolve(source).ReadSize(source, CameraStream.Context());
        var sink = new CountingSink();

        RawCameraColor color = new RawDecoder().DecodeCameraSpace(
            source,
            DecodeLimits.Default,
            sink,
            TestContext.Current.CancellationToken
        );

        Assert.Equal((size, size.Height), (sink.Size, sink.Rows));
        Assert.True(sink.IsVaried, "every pixel is the same");
        Assert.NotEqual("", color.Make);
        Assert.Equal(color.RgbCam, new RawDecoder().ReadCameraColor(source, DecodeLimits.Default).RgbCam);
    }

    // The catalogue asks the readers before the codecs, which would give a TIFF's first directory, a thumbnail.
    [Theory]
    [InlineData("canon", "canon-eos-1d")]
    [InlineData("canon", "canon-eos-d30")]
    [InlineData("nikon-sony", "nikon-1-v1")]
    [InlineData("fujifilm", "fujifilm-finepix-s5000")]
    [InlineData("medium", "phase-one-h25")]
    [InlineData("legacy", "kodak-dcs520c")]
    public async Task A_file_in_a_folder_is_an_image_of_the_catalogue(string part, string id)
    {
        VendorCase item = Assert.Single(VendorCase.Load(part), item => item.Id == id);
        using IByteSource source = item.Open();
        SizeI size = RawFormats.Resolve(source).ReadSize(source, CameraStream.Context());
        byte[] file = new byte[source.Length];
        Assert.Equal(file.Length, source.ReadAt(0, file));
        string folder = Directory.CreateTempSubdirectory("darkraise-raw-").FullName;
        try
        {
            await File.WriteAllBytesAsync(
                Path.Combine(folder, "picture" + item.Extension),
                file,
                TestContext.Current.CancellationToken
            );

            AssetCatalog catalog = await AssetCatalog.ScanAsync(folder, cancellationToken: TestContext.Current.CancellationToken);

            AssetEntry entry = Assert.Single(catalog.Entries);
            Assert.Equal((AssetKind.Image, size.Width, size.Height), (entry.Kind, entry.Width, entry.Height));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // The stored places of these previews are inside the cuts.
    [Theory]
    [InlineData("fujifilm", "fujifilm-x-t10")]
    [InlineData("libraw", "canon-powershot-sx70-hs")]
    [InlineData("medium", "phase-one-p65plus")]
    public void A_preview_is_found_by_the_reader_of_the_file(string part, string id)
    {
        using IByteSource source = Assert.Single(VendorCase.Load(part), item => item.Id == id).Open();

        Assert.NotEmpty(RawFormats.Resolve(source).ReadPreviews(source, CameraStream.Context()));
    }

    // The rows of these are not in the cuts, so they are drawn black; the files of the nightly set have theirs.
    [Theory]
    [InlineData("legacy", "epson-r-d1", 160, 120)]
    [InlineData("legacy", "kodak-dc120", 80, 60)]
    public void A_stored_preview_is_drawn_upright(string part, string id, int width, int height)
    {
        using IByteSource source = Assert.Single(VendorCase.Load(part), item => item.Id == id).Open();
        using var sink = new BufferSink();

        Assert.True(new RawDecoder().DecodePreview(source, DecodeLimits.Default, new SizeI(100, 100), sink));

        using PixelBuffer preview = sink.TakeBuffer();
        Assert.Equal((width, height, 1), (preview.Width, preview.Height, preview.Orientation));
    }

    // The temperature and tint of the balance the camera chose. A matrix or gains of a wrong scale put them far outside.
    [Theory]
    [MemberData(nameof(VendorRawCorpusTests.Cases), MemberType = typeof(VendorRawCorpusTests))]
    public void The_as_shot_balance_is_one_of_a_light(string part, string id)
    {
        LaterFolder.SkipWithout(id);
        using IByteSource source = Assert.Single(VendorCase.Load(part), item => item.Id == id).Open();
        RawCameraColor color;
        try
        {
            color = new RawDecoder().ReadCameraColor(source, DecodeLimits.Default);
        }
        catch (RawDecodeException) when (!LaterFolder.IsPresent)
        {
            return;
        }

        bool hasMatrix = color.RgbCam is not [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0];
        Assert.SkipUnless(hasMatrix && color.CamMul[1] > 0, "The file states no matrix or no balance.");

        Matrix3 toCamera = RawColorMath.XyzToCamera(color);
        RawColorMath.ReadingFor(_ => toCamera, RawColorMath.AsShotGains(color), out double temperature, out double tint, out _);

        Assert.InRange(temperature, 2500, 9000);
        Assert.InRange(tint, -50, 50);
    }

    // What a host reads of a folder with small limits, whoever made the cameras.
    [Theory]
    [MemberData(nameof(VendorRawCorpusTests.Cases), MemberType = typeof(VendorRawCorpusTests))]
    public void The_colour_facts_do_not_depend_on_the_limits_of_a_picture(string part, string id)
    {
        using IByteSource source = Assert.Single(VendorCase.Load(part), item => item.Id == id).Open();
        DecodeLimits limits = DecodeLimits.Default with { MaxWidth = 1, MaxHeight = 1, MaxPixels = 1 };
        RawCameraColor expected;
        try
        {
            expected = new RawDecoder().ReadCameraColor(source, DecodeLimits.Default);
        }
        catch (RawDecodeException) when (!LaterFolder.IsPresent)
        {
            return;
        }

        RawCameraColor color = new RawDecoder().ReadCameraColor(source, limits);

        Assert.Equal((expected.Make, expected.Model), (color.Make, color.Model));
        Assert.Equal(expected.CamMul, color.CamMul);
        Assert.Throws<ImageLimitExceededException>(() =>
            new RawDecoder().DecodeCameraSpace(source, limits, new CountingSink(), CancellationToken.None)
        );
    }

    // A Phase One's hold up to 16 MB of its file.
    [Fact]
    public void What_the_corrections_hold_is_let_go_before_the_interpolation()
    {
        using RawFrame frame = CameraStream.Frame(8, 4);
        frame.Facts = frame.Facts with
        {
            Mosaic = new RawMosaic(2, 2, [0, 1, 1, 2]),
            StoredCorrections = [new NoCorrection()],
            LinearCorrections = [new NoCorrection()],
        };
        var sink = new WatchingSink(() => frame.Facts.StoredCorrections.Count + frame.Facts.LinearCorrections.Count);

        RawPipeline.Run(new FrameReader(frame), CameraStream.Source([0]), sink, CameraStream.Context());

        Assert.Equal(0, sink.AtBegin);
    }

    // The profiles of the cameras since 2021 are made for the maker's new name.
    [Fact]
    public void A_camera_of_OM_Digital_Solutions_keeps_its_makers_name()
    {
        using IByteSource source = Assert.Single(VendorCase.Load("libraw"), item => item.Id == "om-system-3").Open();

        RawCameraColor color = new RawDecoder().ReadCameraColor(source, DecodeLimits.Default);

        Assert.Equal(("OM Digital Solutions", "OM-3"), (color.Make, color.Model));
    }

    private sealed class NoCorrection : RawCorrection
    {
        public override RawPicture Apply(RawPicture picture, RawDecodeContext context) => picture;
    }

    private sealed class WatchingSink(Func<int> watch) : IPixelSink
    {
        public int AtBegin { get; private set; } = -1;

        public void Begin(ImageHeader header) => AtBegin = watch();

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) { }
    }

    private sealed class FrameReader(RawFrame frame) : IRawFormatReader
    {
        public IReadOnlyList<RawFileKind> Kinds => [];

        public RawCameraColor ReadColor(IByteSource source, RawDecodeContext context) => frame.Facts.Color;

        public SizeI ReadSize(IByteSource source, RawDecodeContext context) => new(frame.Width, frame.Height);

        public RawFrame ReadFrame(IByteSource source, RawDecodeContext context) => frame;

        public IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context) => [];
    }
}

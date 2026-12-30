using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Assets;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.MediumFormat;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Codecs.Raw;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;
using Darkraise.Tests.Imaging.Formats.Raw.MediumFormat;
using AssetKind = Darkraise.Assets.AssetKind;

namespace Darkraise.Tests.Imaging.Formats.Raw;

// The nightly corpus conformance/raw-vendor-full: a whole file of each way the cameras store their samples. Its cases/ are
// fetched by raw_vendor_full.py --materialize; until then every row skips.
[Trait("Category", "Corpus")]
public class VendorRawFullCorpusTests
{
    private const string Part = "full";

    private static readonly Lazy<Dictionary<string, VendorCase>> s_cases = new(() =>
        VendorCase.Load(Part).ToDictionary(item => item.Id, StringComparer.Ordinal)
    );

    // LibRaw mends the columns that types 131 and 137 of these two files' lists name by a rule of its own, which dcraw does
    // not have: their corrected samples are not compared.
    private static readonly HashSet<string> s_mendedByLibRaw = ["phase-one-h25", "phase-one-p25"];

    // The files refused, and what the refusal names.
    private static readonly Dictionary<string, string> s_refused = new()
    {
        ["canon-powershot-g1"] = "PowerShot G1",
        ["nikon-z6-3"] = "High Efficiency",
        ["sony-dsc-f828"] = "DSC-F828",
        ["sony-ilce-7m4"] = "YCbCr",
        ["sony-ilce-7m5"] = "32766",
    };

    // The files in which the decoder finds none.
    private static readonly HashSet<string> s_withoutPreview =
    [
        "gopro-hero11-black",
        "gopro-hero7-black",
        "kodak-dcs760c",
        "panasonic-dmc-fz8",
    ];

    public static TheoryData<string> Read => [.. s_cases.Value.Keys.Where(id => !s_refused.ContainsKey(id))];

    public static TheoryData<string, string> Refused
    {
        get
        {
            var cases = new TheoryData<string, string>();
            foreach ((string id, string name) in s_refused)
                cases.Add(id, name);
            return cases;
        }
    }

    [Fact]
    public void The_corpus_lists_every_file() =>
        Assert.Equal((102, 5), (s_cases.Value.Count, s_cases.Value.Values.Count(item => item.IsRefused)));

    [Theory]
    [MemberData(nameof(Read))]
    public void A_camera_file_has_the_samples_and_the_facts_of_the_reference(string id)
    {
        VendorCase item = s_cases.Value[id];
        using IByteSource source = Open(item);
        using RawFrame frame = RawFormats.Resolve(source).ReadFrame(source, CameraStream.Context(workers: 4));

        Assert.Equal(item.Hash("samples"), Hash(frame.Height, y => frame.Row(y)));
        VendorReference.AssertFacts(item, frame);
        if (item.Facts.TryGetProperty("phaseOne", out _) && !s_mendedByLibRaw.Contains(id))
        {
            using RawPicture picture = MediumCorpusTests.Corrected(frame, workers: 4);
            Assert.Equal(item.Hash("corrected"), Hash(picture.Height, y => picture.Row(y)));
        }
    }

    // From the file to the sink, by the public decoder.
    [Theory]
    [MemberData(nameof(Read))]
    public void A_camera_file_decodes_to_the_size_its_reader_states(string id)
    {
        using IByteSource source = Open(s_cases.Value[id]);
        SizeI size = RawFormats.Resolve(source).ReadSize(source, CameraStream.Context());
        var sink = new CountingSink();

        new RawDecoder().DecodeCameraSpace(source, DecodeLimits.Default, sink, TestContext.Current.CancellationToken);

        Assert.Equal(size, sink.Size);
        Assert.Equal(size.Height, sink.Rows);
        Assert.True(sink.IsVaried, "every pixel is the same");
    }

    // A Bayer mosaic of any form takes its samples once, 2 MB a thread and the pipeline's rows. Four threads each hold what the
    // interpolation of X-Trans makes of 512 rows, up to 41 MB for the 7,752 columns of the widest file. The pictures of three
    // channels that a correction or the sensor makes are not bounded here.
    [Theory]
    [MemberData(nameof(Read))]
    public void A_mosaic_takes_its_samples_and_a_bounded_rest(string id)
    {
        const long BesideBayer = 90_000_000;
        const long BesideXTrans = 175_000_000;
        using IByteSource source = Open(s_cases.Value[id]);
        IRawFormatReader reader = RawFormats.Resolve(source);
        long samples;
        long beside;
        using (RawFrame frame = reader.ReadFrame(source, CameraStream.Context(workers: 8)))
        {
            Assert.SkipUnless(
                frame.Facts is { Mosaic: not null, LinearCorrections.Count: 0, PictureCorrections.Count: 0 },
                "The file's picture is no upright mosaic."
            );
            samples = 2L * frame.Width * frame.Height;
            beside = frame.Facts.Mosaic.Columns == 6 ? BesideXTrans : BesideBayer;
        }

        Assert.InRange(VendorMemoryTests.Requested(reader, source), samples, samples + beside);
    }

    // Each turned as its header says, the preview and the raw picture stand alike: a preview that the camera stores upright
    // beside samples that lie on their side would be wider where the picture is higher.
    [Theory]
    [MemberData(nameof(Read))]
    public void A_camera_files_preview_stands_as_its_picture(string id)
    {
        using IByteSource source = Open(s_cases.Value[id]);
        var preview = new HeaderSink();
        bool hasPreview = new RawDecoder().DecodePreview(
            source,
            DecodeLimits.Default,
            new SizeI(1024, 1024),
            preview,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(!s_withoutPreview.Contains(id), hasPreview);
        // The DC120's pixels are not square: its picture is higher than wide until a host stretches it.
        if (!hasPreview || id == "kodak-dc120")
            return;

        using RawFrame frame = RawFormats.Resolve(source).ReadFrame(source, CameraStream.Context(workers: 4));
        (bool isWide, bool isHigh) = Form(preview.Header!.Size, preview.Header.Orientation);
        (bool isPictureWide, bool isPictureHigh) = Form(
            new SizeI(frame.Facts.Crop.Width, frame.Facts.Crop.Height),
            frame.Facts.Orientation
        );
        Assert.False(isWide && isPictureHigh || isHigh && isPictureWide, $"{preview.Header.Size} {preview.Header.Orientation}");

        static (bool IsWide, bool IsHigh) Form(SizeI size, int orientation)
        {
            (int width, int height) = orientation >= 5 ? (size.Height, size.Width) : (size.Width, size.Height);
            return (width > height, height > width);
        }
    }

    [Fact]
    public async Task A_folder_of_the_files_is_a_catalogue_of_images()
    {
        RequireLaterFolder();
        string folder = Path.Combine(VerificationAssets.LocateRoot(), "conformance", $"raw-vendor-{Part}", "cases");
        Assert.SkipUnless(Directory.Exists(folder), $"The files of raw-vendor-{Part} are not fetched.");

        AssetCatalog catalog = await AssetCatalog.ScanAsync(folder, TestContext.Current.CancellationToken);

        Assert.NotEmpty(catalog.Entries);
        Assert.All(
            catalog.Entries,
            entry =>
            {
                Assert.Equal(AssetKind.Image, entry.Kind);
                if (s_refused.ContainsKey(Path.GetFileNameWithoutExtension(entry.RelativePath)))
                    return;
                using IByteSource source = ByteSource.FromFile(Path.Combine(folder, entry.RelativePath));
                SizeI size = RawFormats.Resolve(source).ReadSize(source, CameraStream.Context());
                Assert.Equal((size.Width, size.Height), (entry.Width, entry.Height));
            }
        );
    }

    [Theory]
    [MemberData(nameof(Refused))]
    public void A_form_that_is_not_read_is_named(string id, string name)
    {
        using IByteSource source = Open(s_cases.Value[id]);

        var failure = Assert.Throws<UnsupportedFormatException>(() =>
            RawFormats.Resolve(source).ReadFrame(source, CameraStream.Context())
        );

        Assert.Contains(name, failure.Message, StringComparison.Ordinal);
    }

    private static IByteSource Open(VendorCase item)
    {
        RequireLaterFolder();
        string file = $"raw-vendor-{Part}/{item.File}";
        switch (MetadataCorpus.SourceAvailability(file))
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }

        return ByteSource.FromFile(VerificationAssets.Path("conformance/" + file));
    }

    // Many of the files need a decoder or a number of Formats/Raw/LibRaw.
    private static void RequireLaterFolder() =>
        Assert.SkipUnless(LaterFolder.IsPresent, "The build has none of LibRaw's decoders and numbers.");

    private static string Hash(int height, Func<int, ReadOnlySpan<ushort>> row)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int y = 0; y < height; y++)
            hash.AppendData(MemoryMarshal.AsBytes(row(y)));
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private sealed class HeaderSink : IPixelSink
    {
        public ImageHeader? Header { get; private set; }

        public void Begin(ImageHeader header) => Header = header;

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) { }
    }
}

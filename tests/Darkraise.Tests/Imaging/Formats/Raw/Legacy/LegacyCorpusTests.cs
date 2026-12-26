using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Legacy;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;
using static Darkraise.Tests.Imaging.Formats.Raw.CompactMakers;

namespace Darkraise.Tests.Imaging.Formats.Raw.Legacy;

// Kodak, Leaf, Minolta and Epson against LibRaw, on the cuts of conformance/raw-vendor-legacy.
public class LegacyCorpusTests
{
    private static readonly IRawFormatReader[] s_readers =
    [
        new KodakReader(),
        new LeafMosReader(),
        new MinoltaMrwReader(),
        new EpsonErfReader(),
    ];

    public static TheoryData<string> Cases => [.. VendorCase.Load("legacy").Select(item => item.Id)];

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_sample_and_fact_is_the_reference_s(string id)
    {
        LaterFolder.SkipWithout(id);
        VendorCase item = LegacyCase(id);
        using IByteSource source = item.Open();
        IRawFormatReader reader = LegacyReader(source);
        RawDecodeContext context = Context();

        using RawFrame frame = reader.ReadFrame(source, context);

        item.AssertSamples(frame);
        RawFrameFacts facts = frame.Facts;
        Assert.Equal(item.Area("area"), facts.ActiveArea);
        Assert.Equal(White(item), Assert.Single(facts.Levels.White));
        Assert.Equal(item.Black(), Places(facts.Levels));
        Assert.Equal(Colors(item), facts.Mosaic!.Colors);
        Assert.Equal(
            (item.Facts.GetProperty("make").GetString(), item.Facts.GetProperty("model").GetString()),
            (facts.Color.Make, facts.Color.Model)
        );
        AssertColor(item, facts.Color);
        int orientation = item.Facts.GetProperty("flip").GetInt32() switch
        {
            3 => 3,
            5 => 8,
            6 => 6,
            _ => 1,
        };
        Assert.Equal(orientation, facts.Orientation);
        RectI crop = item.Facts.TryGetProperty("crop", out _) ? item.Area("crop") : item.Area("area");
        Assert.Equal(RectI.Intersect(crop, item.Area("area")), facts.Crop);

        Assert.Equal(new SizeI(facts.Crop.Width, facts.Crop.Height), reader.ReadSize(source, context));
        RawCameraColor color = reader.ReadColor(source, context);
        Assert.Equal(facts.Color.CamMul, color.CamMul);
        Assert.Equal(facts.Color.RgbCam, color.RgbCam);
        Assert.Equal((facts.Color.Make, facts.Color.Model), (color.Make, color.Model));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Eight_workers_give_the_same_samples(string id)
    {
        VendorCase item = LegacyCase(id);
        using IByteSource source = item.Open();

        using RawFrame frame = LegacyReader(source).ReadFrame(source, Context(workers: 8));

        item.AssertSamples(frame);
    }

    // Uncompressed samples may lack the second half of their rows, as cameras' short files do.
    [Theory]
    [MemberData(nameof(Cases))]
    public void A_file_cut_at_an_eighth_of_its_bytes_fails_with_a_format_exception(string id)
    {
        VendorCase item = LegacyCase(id);
        byte[] file = LegacyBytes(id);
        using IByteSource whole = item.Open();
        IRawFormatReader reader = LegacyReader(whole);
        int kept = item.Ranges.Sum(range => range.Length);
        for (int eighth = 0; eighth < 8; eighth++)
        {
            int end = 0;
            int left = kept * eighth / 8;
            foreach ((int offset, int length) in item.Ranges)
            {
                if (left > 0)
                    end = offset + Math.Min(left, length);
                left -= length;
            }

            Exception? failure = Failure(reader, file[..end], Context());

            Assert.True(failure is FileFormatException || (failure is null && eighth >= 4), $"{end} bytes: {failure}");
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Damage_fails_with_a_format_exception_or_not_at_all(string id)
    {
        const int Mutations = 200;
        VendorCase item = LegacyCase(id);
        byte[] file = LegacyBytes(id);
        using IByteSource whole = item.Open();
        IRawFormatReader reader = LegacyReader(whole);
        (int Offset, int Length)[] ranges = [.. item.Ranges];
        (int Offset, int Length) samples = ranges.MaxBy(range => range.Offset > 0 ? range.Length : 0);
        var random = new Random(20261226);
        DecodeLimits limits = DecodeLimits.Default with { MaxPixels = 1 << 20, MaxDecompressedBytes = 64 << 20 };
        for (int i = 0; i < Mutations; i++)
        {
            // Half of them in the samples, a quarter in the first kilobyte, the others anywhere.
            (int offset, int length) = (i & 3) switch
            {
                0 => (0, 1024),
                1 => ranges[random.Next(ranges.Length)],
                _ => samples,
            };
            int at = offset + random.Next(length);
            byte sound = file[at];
            file[at] ^= (byte)(1 << random.Next(8));

            Exception? failure = Failure(reader, file, Context(limits: limits));

            Assert.True(failure is null or FileFormatException, $"{file[at]} at {at}: {failure}");
            file[at] = sound;
        }
    }

    // The first size passes a limit; the second is allowed, but not with so few samples behind it. The DC120 states none.
    [Theory]
    [InlineData("minolta-dynax-5d", 26, 24, 2, false)]
    [InlineData("epson-r-d1", 1316, 1328, 4, false)]
    [InlineData("kodak-p880", 5006, 5018, 2, true)]
    [InlineData("kodak-dcs520c", 1106, 1118, 2, false)]
    [InlineData("kodak-dcs760c", 12080, 12092, 2, false)]
    [InlineData("leaf-aptus-22", 30, 42, 4, false)]
    public void A_size_beyond_the_file_or_the_limits_rents_no_frame(string id, int widthAt, int heightAt, int bytes, bool little)
    {
        byte[] file = LegacyBytes(id);
        using IByteSource whole = LegacyCase(id).Open();
        IRawFormatReader reader = LegacyReader(whole);
        foreach (ushort side in (ushort[])[60_000, 16_002])
        {
            foreach (int at in (int[])[widthAt, heightAt])
            {
                Span<byte> place = file.AsSpan(at + (little ? 0 : bytes - sizeof(ushort)));
                if (little)
                    BinaryPrimitives.WriteUInt16LittleEndian(place, side);
                else
                    BinaryPrimitives.WriteUInt16BigEndian(place, side);
            }

            Exception? failure = null;

            long requested = Requested(() => failure = Failure(reader, file, Context()));

            Assert.IsAssignableFrom<FileFormatException>(failure);
            Assert.InRange(requested, 0, 1 << 20);
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Samples_over_the_input_limit_are_refused(string id)
    {
        using IByteSource source = LegacyCase(id).Open();
        DecodeLimits limits = DecodeLimits.Default with { MaxInputBytes = 1000 };

        Assert.Throws<ImageLimitExceededException>(() => LegacyReader(source).ReadFrame(source, Context(limits: limits)));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_cancelled_decode_stops(string id)
    {
        using IByteSource source = LegacyCase(id).Open();
        IRawFormatReader reader = LegacyReader(source);
        Assert.Throws<OperationCanceledException>(() => reader.ReadFrame(source, Context(token: new CancellationToken(true))));
    }

    [Theory]
    [InlineData("leaf-aptus-22", "Jpeg 13129 24132 332x244 1")]
    [InlineData("kodak-dc120", "Rgb8 1280 14400 80x60 1")]
    [InlineData("epson-r-d1", "Rgb8 1508 57600 160x120 1")]
    [InlineData("minolta-dynax-5d", "")]
    public void The_previews_are_those_the_file_holds_whole(string id, string expected)
    {
        using IByteSource source = LegacyCase(id).Open();

        IReadOnlyList<RawPreview> previews = LegacyReader(source).ReadPreviews(source, Context());

        string[] actual =
        [
            .. previews.Select(preview =>
                $"{preview.Kind} {preview.Offset} {preview.Length} {preview.Width}x{preview.Height} {preview.Orientation}"
            ),
        ];
        Assert.Equal(expected, string.Join(", ", actual));
    }

    private static IRawFormatReader LegacyReader(IByteSource source)
    {
        RawFileKind kind = RawSniffer.IdentifyRaw(source);
        return Assert.Single(s_readers, reader => reader.Kinds.Contains(kind));
    }

    private static VendorCase LegacyCase(string id) => Assert.Single(VendorCase.Load("legacy"), item => item.Id == id);

    private static byte[] LegacyBytes(string id)
    {
        using IByteSource source = LegacyCase(id).Open();
        byte[] file = new byte[source.Length];
        Assert.Equal(file.Length, source.ReadAt(0, file));
        return file;
    }

    // Whether the table holds LibRaw's rows, which state newer numbers for some cameras than dcraw's.
    private static bool HasLaterRows => CameraTable.TryFind("Kodak", "PIXPRO AZ901", out _);

    private static int White(VendorCase item) =>
        item.Id == "kodak-p880" && !HasLaterRows ? 4095 : item.Facts.GetProperty("white").GetInt32();

    private static void AssertColor(VendorCase item, RawCameraColor color)
    {
        double[] gains = Numbers(item, "camMul");

        // LibRaw's gains of a file that states none are 0, 1, 0.
        if (gains[0] == 0)
        {
            Assert.Equal([0, 0, 0, 0], color.CamMul);
        }
        else
        {
            for (int i = 0; i < 3; i++)
                Assert.Equal(gains[i] / gains[1], (double)color.CamMul[i] / color.CamMul[1], 1e-6);
        }

        if (!HasLaterRows && item.Id is ("minolta-dimage-5" or "leaf-aptus-22"))
            return;
        double[] matrix = Numbers(item, "rgbCam");
        for (int i = 0; i < matrix.Length; i++)
            Assert.Equal(matrix[i], color.RgbCam[i], 1e-5);
    }

    private static double[] Numbers(VendorCase item, string name) =>
        [.. item.Facts.GetProperty(name).EnumerateArray().Select(value => value.GetDouble())];

    private static IEnumerable<int> Places(RawLevels levels) =>
        Enumerable
            .Range(0, 4)
            .Select(place =>
                (int)levels.Black[place / 2 % levels.BlackRows * levels.BlackColumns + place % 2 % levels.BlackColumns]
            );

    // LibRaw names the second green 3.
    private static byte[] Colors(VendorCase item)
    {
        uint filters = item.Facts.GetProperty("filters").GetUInt32();
        return
        [
            .. Enumerable
                .Range(0, 4)
                .Select(place => (byte)(filters >> (place * 2) & 3))
                .Select(color => color == 3 ? (byte)1 : color),
        ];
    }
}

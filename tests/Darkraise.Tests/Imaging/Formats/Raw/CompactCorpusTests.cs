using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;
using static Darkraise.Tests.Imaging.Formats.Raw.CompactMakers;

namespace Darkraise.Tests.Imaging.Formats.Raw;

// Panasonic, Olympus, Pentax and Samsung against LibRaw, on the cuts of conformance/raw-vendor-compact.
public class CompactCorpusTests
{
    public static TheoryData<string> Cases => [.. VendorCase.Load("compact").Select(item => item.Id)];

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_sample_and_fact_is_the_reference_s(string id)
    {
        LaterFolder.SkipWithout(id);
        VendorCase item = Case(id);
        using IByteSource source = item.Open();
        IRawFormatReader reader = ReaderOf(source);
        RawDecodeContext context = Context();

        using RawFrame frame = reader.ReadFrame(source, context);

        item.AssertSamples(frame);
        RawFrameFacts facts = frame.Facts;
        Assert.Equal(item.Area("area"), facts.ActiveArea);
        Assert.Equal(item.Facts.GetProperty("white").GetInt32(), Assert.Single(facts.Levels.White));
        Assert.Equal(item.Black(), Places(facts.Levels));
        Assert.Equal(Colors(item), facts.Mosaic!.Colors);
        Assert.Equal(Gains(item), facts.Color.CamMul.Take(3).Select(gain => (double)gain / facts.Color.CamMul[1]), Near);

        RectI whole = facts.ActiveArea with { X = 0, Y = 0 };
        Assert.Equal(facts.Crop, RectI.Intersect(facts.Crop, whole));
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
        VendorCase item = Case(id);
        using IByteSource source = item.Open();

        using RawFrame frame = ReaderOf(source).ReadFrame(source, Context(workers: 8));

        item.AssertSamples(frame);
    }

    // Uncompressed samples may lack the second half of their rows, as cameras' short files do.
    [Theory]
    [MemberData(nameof(Cases))]
    public void A_file_cut_at_an_eighth_of_its_bytes_fails_with_a_format_exception(string id)
    {
        VendorCase item = Case(id);
        byte[] file = Bytes(id);
        using IByteSource whole = item.Open();
        IRawFormatReader reader = ReaderOf(whole);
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
        VendorCase item = Case(id);
        byte[] file = Bytes(id);
        using IByteSource whole = item.Open();
        IRawFormatReader reader = ReaderOf(whole);
        (int Offset, int Length)[] ranges = [.. item.Ranges];
        var random = new Random(20261224);
        DecodeLimits limits = DecodeLimits.Default with { MaxPixels = 1 << 20, MaxDecompressedBytes = 64 << 20 };
        for (int i = 0; i < Mutations; i++)
        {
            // Half of them in the samples, a quarter in the first kilobyte, the others anywhere.
            (int offset, int length) = (i & 3) switch
            {
                0 => (0, 1024),
                1 => ranges[random.Next(ranges.Length)],
                _ => ranges.MaxBy(range => range.Offset > 0 ? range.Length : 0),
            };
            int at = offset + random.Next(length);
            byte sound = file[at];
            file[at] ^= (byte)(1 << random.Next(8));

            Exception? failure = Failure(reader, file, Context(limits: limits));

            Assert.True(failure is null or FileFormatException, $"{file[at]} at {at}: {failure}");
            file[at] = sound;
        }
    }

    // The first two pass no limit check; the third size is allowed, but not with so few samples behind it.
    [Theory]
    [MemberData(nameof(Cases))]
    public void A_size_beyond_the_file_or_the_limits_rents_no_frame(string id)
    {
        byte[] file = Bytes(id);
        using IByteSource whole = Case(id).Open();
        IRawFormatReader reader = ReaderOf(whole);
        bool isPanasonic = file[2] == 0x55;
        ushort[] beside = isPanasonic ? [2, 3] : [256, 257, 258, 273];
        foreach (uint side in (uint[])[60_000, 16_002])
        {
            Patch(file, isPanasonic ? (ushort)2 : (ushort)256, side, beside);
            Patch(file, isPanasonic ? (ushort)3 : (ushort)257, side, beside);
            Exception? failure = null;

            long requested = Requested(() => failure = Failure(reader, file, Context()));

            Assert.IsAssignableFrom<FileFormatException>(failure);
            Assert.InRange(requested, 0, 1 << 20);
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_cancelled_decode_stops(string id)
    {
        using IByteSource source = Case(id).Open();
        IRawFormatReader reader = ReaderOf(source);
        Assert.Throws<OperationCanceledException>(() => reader.ReadFrame(source, Context(token: new CancellationToken(true))));
    }

    private static readonly EqualityComparer<double> Near = EqualityComparer<double>.Create(
        (left, right) => Math.Abs(left - right) < 1e-6,
        _ => 0
    );

    private static IEnumerable<double> Gains(VendorCase item)
    {
        double[] gains = [.. item.Facts.GetProperty("camMul").EnumerateArray().Take(3).Select(gain => gain.GetDouble())];
        return gains.Select(gain => gain / gains[1]);
    }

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

using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Fujifilm;
using Darkraise.Imaging.Formats.Raw.MediumFormat;
using Darkraise.Imaging.Formats.Raw.Nikon;
using Darkraise.Imaging.Formats.Raw.Olympus;
using Darkraise.Imaging.Formats.Raw.Panasonic;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Tests.Imaging.Formats.Raw.LibRaw;

// Every cut whose decoder is one of this folder's, but Canon's, through its maker's reader.
public class LaterDecodersCutTests
{
    private static readonly Dictionary<string, IRawFormatReader> s_readers = new()
    {
        [".raf"] = new FujifilmRafReader(),
        [".rw2"] = new PanasonicRw2Reader(),
        [".orf"] = new OlympusOrfReader(),
        [".nef"] = new NikonReader(),
        [".iiq"] = new PhaseOneReader(),
    };

    public static TheoryData<string> Cuts =>
        [.. VendorCase.Load("libraw").Where(item => item.Extension != ".cr3").Select(item => item.Id)];

    [Theory]
    [MemberData(nameof(Cuts))]
    public void Every_sample_is_the_references_with_any_number_of_workers(string id)
    {
        VendorCase item = Case(id);
        using IByteSource source = item.Open();
        foreach (int workers in (int[])[1, 8])
        {
            using RawFrame frame = s_readers[item.Extension].ReadFrame(source, CameraStream.Context(workers));

            item.AssertSamples(frame);
        }
    }

    [Theory]
    [MemberData(nameof(Cuts))]
    public void The_facts_are_the_references(string id)
    {
        VendorCase item = Case(id);
        using IByteSource source = item.Open();
        using RawFrame frame = s_readers[item.Extension].ReadFrame(source, CameraStream.Context());

        RawFrameFacts facts = frame.Facts;
        Assert.Equal(RectI.Intersect(item.Area("area"), new RectI(0, 0, frame.Width, frame.Height)), facts.ActiveArea);
        double[] gains = [.. item.Facts.GetProperty("camMul").EnumerateArray().Take(3).Select(gain => gain.GetDouble())];
        int white = item.Facts.GetProperty("white").GetInt32();
        if (item.Extension == ".nef")
        {
            // The camera has applied the gains the reference states.
            gains = [1, 1, 1];
            Assert.Null(facts.Mosaic);
        }

        if (item.Facts.TryGetProperty("phaseOne", out JsonElement back))
            white -= back.GetProperty("black").GetInt32();

        Assert.All(facts.Levels.White, level => Assert.Equal(white, level));
        int[] black = item.Black(facts.Levels.BlackColumns, facts.Levels.BlackRows);
        for (int i = 0; i < facts.Levels.Black.Length; i++)
            Assert.Equal(black[i % black.Length], facts.Levels.Black[i]);
        float[] actual = facts.Color.CamMul;
        Assert.Equal(gains[0] / gains[1], actual[0] / actual[1], 1e-5);
        Assert.Equal(gains[2] / gains[1], actual[2] / actual[1], 1e-5);
    }

    [Fact]
    public void A_Phase_Ones_corrections_give_the_references_picture()
    {
        VendorCase item = Case("phase-one-iq180");
        using IByteSource source = item.Open();
        using RawFrame frame = new PhaseOneReader().ReadFrame(source, CameraStream.Context());
        RawFrameFacts facts = frame.Facts;
        var picture = new RawPicture(frame.TakeSamples(), 0, frame.Width * 2, frame.Width, frame.Height, 1, facts.Mosaic);
        foreach (RawCorrection correction in facts.StoredCorrections)
            picture = correction.Apply(picture, CameraStream.Context());

        using (picture)
            item.AssertCorrected(picture);
    }

    // A cut keeps a little more than its rows need, so only a file without a good part of them must fail.
    [Theory]
    [MemberData(nameof(Cuts))]
    public void A_file_without_the_end_of_its_samples_fails_with_a_format_exception(string id)
    {
        const int Eighths = 8;
        const int Slack = 3;
        VendorCase item = Case(id);
        byte[] file = Whole(item);
        int kept = item.Ranges.Sum(range => range.Length);
        for (int eighth = 0; eighth < Eighths; eighth++)
        {
            int left = kept * eighth / Eighths;
            int end = 0;
            foreach ((int offset, int length) in item.Ranges)
            {
                if (left > 0)
                    end = offset + Math.Min(left, length);
                left -= length;
            }

            Exception? failure = Failure(item, file.AsMemory(0, end), CameraStream.Context(2));

            Assert.True(
                failure is FileFormatException || (failure is null && eighth >= Eighths - Slack),
                $"{end} bytes: {failure}"
            );
        }
    }

    [Theory]
    [MemberData(nameof(Cuts))]
    public void Damage_fails_with_a_format_exception_or_not_at_all(string id)
    {
        const int Changes = 200;
        VendorCase item = Case(id);
        byte[] file = Whole(item);
        (int Offset, int Length)[] ranges = [.. item.Ranges];
        var random = new Random(20261226);
        DecodeLimits limits = DecodeLimits.Default with { MaxPixels = 1 << 20, MaxDecompressedBytes = 64 << 20 };
        for (int i = 0; i < Changes; i++)
        {
            // The coders' tables lie in the first range, all but the samples of most files; the others are samples.
            (int offset, int length) = i % 2 == 0 ? ranges[0] : ranges[random.Next(ranges.Length)];
            int at = offset + random.Next(i % 4 == 0 ? Math.Min(length, 2048) : length);
            byte sound = file[at];
            file[at] = (byte)random.Next(256);

            Exception? failure = Failure(item, file, CameraStream.Context(limits: limits));

            Assert.True(failure is null or FileFormatException, $"{file[at]} at {at}: {failure}");
            file[at] = sound;
        }
    }

    [Theory]
    [MemberData(nameof(Cuts))]
    public void Samples_over_the_input_limit_and_a_cancelled_decode_stop(string id)
    {
        VendorCase item = Case(id);
        byte[] file = Whole(item);
        DecodeLimits limits = DecodeLimits.Default with { MaxInputBytes = 1000 };

        Assert.IsType<ImageLimitExceededException>(Failure(item, file, CameraStream.Context(limits: limits)));
        Assert.IsAssignableFrom<OperationCanceledException>(
            Failure(item, file, CameraStream.Context(2, token: new CancellationToken(canceled: true)))
        );
    }

    // On one worker nothing is read any more but the rest of the rows taken at once, 16 of them: a Phase One's one by one, and
    // Panasonic's turned blocks in ten pieces.
    [Theory]
    [MemberData(nameof(Cuts))]
    public void A_decode_cancelled_during_a_read_of_its_samples_stops(string id)
    {
        int most =
            id == "phase-one-iq180" ? 15
            : id.StartsWith("panasonic-dc-gh5s", StringComparison.Ordinal) ? 9
            : 0;
        VendorCase item = Case(id);
        using var cancellation = new CancellationTokenSource();
        using var source = new CancellingSource(item.Open(), cancellation);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            s_readers[item.Extension].ReadFrame(source, CameraStream.Context(token: cancellation.Token))
        );

        Assert.True(cancellation.IsCancellationRequested);
        Assert.InRange(source.ReadsAfter, 0, most);
    }

    // The head is a number of the length the maker note states, and no part of the samples.
    [Fact]
    public void Olympus_samples_without_the_head_their_file_states_are_refused()
    {
        VendorCase item = Case("om-system-3");
        byte[] file = Whole(item);
        file[item.Ranges[^1].Offset] = 1;

        Assert.IsType<MalformedFileException>(Failure(item, file, CameraStream.Context()));
    }

    private static VendorCase Case(string id) => VendorCase.Load("libraw").Single(item => item.Id == id);

    private static byte[] Whole(VendorCase item)
    {
        using IByteSource source = item.Open();
        byte[] file = new byte[source.Length];
        Assert.Equal(file.Length, source.ReadAt(0, file));
        return file;
    }

    private static Exception? Failure(VendorCase item, ReadOnlyMemory<byte> file, RawDecodeContext context) =>
        Record.Exception(() =>
        {
            using IByteSource source = ByteSource.FromMemory(file);
            s_readers[item.Extension].ReadFrame(source, context).Dispose();
        });
}

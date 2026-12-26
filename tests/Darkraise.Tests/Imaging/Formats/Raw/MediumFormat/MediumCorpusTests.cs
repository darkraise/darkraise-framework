using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.MediumFormat;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;
using RectI = Darkraise.Imaging.Primitives.RectI;
using SizeI = Darkraise.Imaging.Primitives.SizeI;

namespace Darkraise.Tests.Imaging.Formats.Raw.MediumFormat;

public class MediumCorpusTests
{
    private const string Part = "medium";

    public static TheoryData<string> Cases => [.. VendorCase.Load(Part).Select(item => item.Id)];

    public static TheoryData<string> PhaseOneCases =>
        [.. VendorCase.Load(Part).Select(item => item.Id).Where(id => id.StartsWith("phase-one", StringComparison.Ordinal))];

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_frame_holds_the_samples_and_facts_of_the_reference(string id)
    {
        LaterFolder.SkipWithout(id);
        VendorCase item = Case(id);
        using IByteSource source = item.Open();
        using RawFrame frame = Reader(id).ReadFrame(source, CameraStream.Context(workers: 3));

        item.AssertSamples(frame);
        RawFrameFacts facts = frame.Facts;
        VendorCase sized = Sized(item);
        Assert.Equal(RectI.Intersect(sized.Area("area"), new RectI(0, 0, frame.Width, frame.Height)), facts.ActiveArea);
        Assert.Equal(Pattern(sized), facts.Mosaic!.Colors);
        float[] gains = [.. item.Facts.GetProperty("camMul").EnumerateArray().Select(value => value.GetSingle())];
        for (int i = 0; i < 3; i++)
            Assert.Equal(gains[i], facts.Color.CamMul[i], 1e-5);
        if (item.Facts.TryGetProperty("phaseOne", out var back))
        {
            int format = back.GetProperty("format").GetInt32();
            int white = format is 3 or 5 or 8 ? 65_532 : 65_535;
            Assert.Equal([0], facts.Levels.Black);
            Assert.Equal([white - back.GetProperty("black").GetInt32()], facts.Levels.White);
        }
        else
        {
            Assert.All(facts.Levels.Black, black => Assert.Equal(item.Black()[0], black));
            Assert.Equal([item.Facts.GetProperty("white").GetDouble()], facts.Levels.White);
        }
    }

    [Theory]
    [MemberData(nameof(PhaseOneCases))]
    public void The_stored_corrections_give_the_corrected_samples_of_the_reference(string id)
    {
        VendorCase item = Case(id);
        using IByteSource source = item.Open();
        using RawPicture picture = Corrected(new PhaseOneReader().ReadFrame(source, CameraStream.Context()), workers: 3);

        item.AssertCorrected(picture);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_number_of_workers_changes_nothing(string id)
    {
        using IByteSource source = Case(id).Open();

        Assert.Equal(Decoded(source, id, 1), Decoded(source, id, 8));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_size_is_that_of_the_part_to_show(string id)
    {
        using IByteSource source = Case(id).Open();
        using RawFrame frame = Reader(id).ReadFrame(source, CameraStream.Context());

        Assert.Equal(
            new SizeI(frame.Facts.Crop.Width, frame.Facts.Crop.Height),
            Reader(id).ReadSize(source, CameraStream.Context())
        );
    }

    // The names as the files spell them, which LibRaw does not keep. The two Hasselblads' files state a matrix, and so does the
    // IQ3 100MP's, which counts in a build without LibRaw's rows; LibRaw takes one of its own table, which is rounded to four
    // digits: by up to 5e-4 another one.
    [Theory]
    [InlineData("phase-one-p65plus", "Phase One", "P65+", 1e-5)]
    [InlineData("phase-one-p65plus-l", "Phase One", "P65+", 1e-5)]
    [InlineData("phase-one-iq3-100mp", "Phase One", "IQ3 100MP", 5e-4)]
    [InlineData("phase-one-h25", "Phase One", "H 25", 1e-5)]
    [InlineData("hasselblad-h3d", "Hasselblad", "H3D", 5e-4)]
    [InlineData("hasselblad-x1d", "Hasselblad", "X1D", 5e-4)]
    public void The_colour_is_that_of_the_reference(string id, string make, string model, double tolerance)
    {
        VendorCase item = Case(id);
        using IByteSource source = item.Open();

        RawCameraColor color = Reader(id).ReadColor(source, CameraStream.Context());

        Assert.Equal((make, model), (color.Make, color.Model));
        AssertNear("rgbCam", color.RgbCam);
        // The matrix of the IQ3 100MP is from balanced samples: LibRaw's gains for daylight are 1, those here the balance.
        AssertNear("preMul", color.PreMul, id == "phase-one-iq3-100mp" ? Numbers("camMul") : [1, 1, 1, 0]);

        double[] Numbers(string fact) => [.. item.Facts.GetProperty(fact).EnumerateArray().Select(value => value.GetDouble())];

        void AssertNear(string fact, float[] actual, double[]? factors = null)
        {
            double[] expected = Numbers(fact);
            for (int i = 0; i < factors?.Length; i++)
                expected[i] *= factors[i];
            for (int i = 0; i < expected.Length; i++)
                Assert.Equal(expected[i], actual[i], tolerance);
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_cut_file_fails_with_a_format_exception(string id)
    {
        using IByteSource source = Case(id).Open();
        byte[] file = Whole(source);
        for (int eighth = 0; eighth < 8; eighth++)
        {
            ReadOnlyMemory<byte> part = file.AsMemory(0, (int)((long)file.Length * eighth / 8));
            Exception? failure = Record.Exception(() => Decoded(ByteSource.FromMemory(part), id, 2));

            // A whole cut of the Hasselblad files ends before the bytes that were left out.
            Assert.True(failure is null or FileFormatException, $"{eighth}/8: {failure}");
            if (eighth == 0 || id.StartsWith("phase-one", StringComparison.Ordinal))
                Assert.IsAssignableFrom<FileFormatException>(failure);
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Changed_bytes_fail_only_with_a_format_exception(string id)
    {
        const int Changes = 200;
        VendorCase item = Case(id);
        using IByteSource source = item.Open();
        byte[] file = Whole(source);
        var random = new Random(41);
        DecodeLimits limits = DecodeLimits.Default with { MaxPixels = 4_000_000 };
        for (int change = 0; change < Changes; change++)
        {
            // Every range as often as any other: the directories are among the small ones.
            (int offset, int length) = item.Ranges[random.Next(item.Ranges.Count)];
            int at = offset + random.Next(length);
            byte before = file[at];
            file[at] = (byte)random.Next(256);
            Exception? failure = Record.Exception(() => Decoded(ByteSource.FromMemory(file), id, 1, limits));
            Assert.True(failure is null or FileFormatException, $"Byte {at} as {file[at]}: {failure}");
            file[at] = before;
        }
    }

    private static VendorCase Case(string id) => VendorCase.Load(Part).Single(item => item.Id == id);

    // LibRaw knows a Hasselblad's borders by the columns and the rows, so it finds them in the whole file alone.
    private static VendorCase Sized(VendorCase item) =>
        item.Facts.TryGetProperty("phaseOne", out _) ? item : VendorCase.Load("full").Single(whole => whole.Id == item.Id);

    private static IRawFormatReader Reader(string id) =>
        id.StartsWith("phase-one", StringComparison.Ordinal) ? new PhaseOneReader() : new HasselbladReader();

    // The reference's pattern: two bits a place, the second green as 3.
    private static byte[] Pattern(VendorCase item)
    {
        uint filters = item.Facts.GetProperty("filters").GetUInt32();
        return
        [
            .. Enumerable
                .Range(0, 4)
                .Select(place => (byte)(filters >> place * 2 & 3))
                .Select(color => color == 3 ? (byte)1 : color),
        ];
    }

    // The hash of the samples after the stored corrections.
    private static string Decoded(IByteSource source, string id, int workers, DecodeLimits? limits = null)
    {
        RawFrame frame = Reader(id).ReadFrame(source, CameraStream.Context(workers, limits));
        using RawPicture picture = Corrected(frame, workers);
        return Hash(picture);
    }

    internal static RawPicture Corrected(RawFrame frame, int workers = 1)
    {
        using (frame)
        {
            var picture = new RawPicture(
                frame.TakeSamples(),
                0,
                frame.Width * 2,
                frame.Width,
                frame.Height,
                1,
                frame.Facts.Mosaic
            );
            foreach (RawCorrection correction in frame.Facts.StoredCorrections)
                picture = correction.Apply(picture, CameraStream.Context(workers));
            return picture;
        }
    }

    internal static string Hash(RawPicture picture)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int y = 0; y < picture.Height; y++)
            hash.AppendData(MemoryMarshal.AsBytes(picture.Row(y)));
        return Convert.ToHexStringLower(hash.GetHashAndReset())[..16];
    }

    private static byte[] Whole(IByteSource source)
    {
        byte[] file = new byte[source.Length];
        Assert.Equal(file.Length, source.ReadAt(0, file));
        return file;
    }
}

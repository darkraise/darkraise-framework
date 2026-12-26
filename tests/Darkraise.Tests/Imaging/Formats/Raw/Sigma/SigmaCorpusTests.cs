using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Sigma;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;
using RectI = Darkraise.Imaging.Primitives.RectI;
using SizeI = Darkraise.Imaging.Primitives.SizeI;

namespace Darkraise.Tests.Imaging.Formats.Raw.Sigma;

public class SigmaCorpusTests
{
    private const string Part = "sigma";

    public static TheoryData<string> Cases => [.. VendorCase.Load(Part).Select(item => item.Id)];

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_frame_holds_the_samples_of_the_reference(string id)
    {
        using IByteSource source = Case(id).Open();
        using RawFrame frame = new SigmaX3fReader().ReadFrame(source, CameraStream.Context(workers: 3));

        Case(id).AssertSamples(frame);
    }

    // LibRaw's areas and levels come from a table of its own, not from the file, and it states no balance. These follow from
    // the settings in the file by hand, and the black from the reference's samples.
    [Theory]
    [MemberData(nameof(Cases))]
    public void The_settings_state_the_area_the_levels_and_the_colours(string id)
    {
        SigmaFacts expected = s_facts[id];
        using IByteSource source = Case(id).Open();
        using RawFrame frame = new SigmaX3fReader().ReadFrame(source, CameraStream.Context());
        RawFrameFacts facts = frame.Facts;

        Assert.Equal(("Sigma", expected.Model), (facts.Color.Make, facts.Color.Model));
        Assert.Equal(expected.Area, facts.ActiveArea);
        Assert.Equal(
            new SizeI(expected.Area.Width, expected.Area.Height),
            new SigmaX3fReader().ReadSize(source, CameraStream.Context())
        );
        Assert.Equal(expected.White, facts.Levels.White);
        AssertClose(expected.Black, facts.Levels.Black, 1e-9);
        AssertClose([.. expected.Gains, 0], [.. facts.Color.CamMul], 2e-6);
        AssertClose([.. expected.Daylight, 0], [.. facts.Color.PreMul], 2e-6);
        double[] matrix = [.. facts.Color.RgbCam.Where((_, i) => i % 4 != 3)];
        AssertClose(expected.Matrix, matrix, 5e-6);
    }

    private sealed record SigmaFacts(
        string Model,
        RectI Area,
        double[] White,
        double[] Black,
        double[] Gains,
        double[] Daylight,
        double[] Matrix
    );

    private static readonly Dictionary<string, SigmaFacts> s_facts = new()
    {
        ["sigma-sd14"] = new(
            "SD14",
            new RectI(24, 16, 2640, 24),
            [5989, 5929, 6007],
            [68.89535928143712, 69.4186377245509, 69.42193113772456],
            [1.87322, 1.676086, 1.798804],
            [1.87322, 1.676086, 1.798804],
            [2.663058, -1.58004, -0.083018, -2.516135, 5.223357, -1.707223, 1.420926, -5.30724, 4.886315]
        ),
        ["sigma-dp1"] = new(
            "DP1",
            new RectI(24, 16, 2640, 24),
            [2990, 3077, 3074],
            [0.6335329341317365, 0.6838323353293413, 0.6607035928143713],
            [1.390625, 1.030736, 1.03891],
            [1.28512, 1.022741, 1.120135],
            [3.648413, -4.421899, 1.773486, -1.297309, 3.133425, -0.836117, 1.039217, -3.633469, 3.594252]
        ),
        ["sigma-dp2-merrill"] = new(
            "DP2 Merrill",
            new RectI(64, 36, 576, 60),
            [4095, 4095, 4095],
            [31, 30.947916666666668, 30.817708333333332],
            [2.143891, 1.180718, 0.863922],
            [2.470154, 1.180684, 0.775202],
            [3.75775, -4.117448, 1.359699, -1.984861, 3.742859, -0.757998, 1.211119, -5.446475, 5.235356]
        ),
        ["sigma-sd-quattro"] = new(
            "sd Quattro",
            new RectI(216, 10, 5424, 12),
            [16383, 16383, 16383],
            [2053.473484848485, 2052.1813446969695, 2052.1596827651515],
            [1.032747, 1.049988, 1.0337],
            [1.035374, 1.049712, 1.044724],
            [3.149749, -3.238742, 1.088993, -1.428746, 3.198325, -0.769579, 0.998219, -4.317006, 4.318787]
        ),
    };

    private static void AssertClose(double[] expected, double[] actual, double tolerance)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
            Assert.Equal(expected[i], actual[i], tolerance);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_number_of_workers_changes_nothing(string id)
    {
        using IByteSource source = Case(id).Open();

        Assert.Equal(Decoded(source, 1), Decoded(source, 8));
    }

    // What one worker holds is enough for a decode that may use eight.
    [Theory]
    [MemberData(nameof(Cases))]
    public void A_decode_takes_fewer_workers_before_it_refuses(string id)
    {
        using IByteSource source = Case(id).Open();
        long least = Requested(source, CameraStream.Context(1));
        RawDecodeContext narrow = CameraStream.Context(8, DecodeLimits.Default with { MaxDecompressedBytes = least });

        Assert.InRange(Requested(source, narrow), 1, least);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void More_samples_than_a_decode_may_read_are_refused_before_the_frame_is_rented(string id)
    {
        using IByteSource source = Case(id).Open();
        RawDecodeContext context = CameraStream.Context(limits: DecodeLimits.Default with { MaxInputBytes = 1000 });
        SizeI size = new SigmaX3fReader().ReadSize(source, context);
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => new SigmaX3fReader().ReadFrame(source, context));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(requested, 0, (long)size.Width * size.Height * 6 - 1);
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

            Assert.ThrowsAny<FileFormatException>(() => Decoded(ByteSource.FromMemory(part), 2));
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
            // Every range as often as any other: the directory is the smallest.
            (int offset, int length) = item.Ranges[random.Next(item.Ranges.Count)];
            int at = offset + random.Next(length);
            byte before = file[at];
            file[at] = (byte)random.Next(256);
            Exception? failure = Record.Exception(() => Decoded(ByteSource.FromMemory(file), 1 + change % 3, limits));
            Assert.True(failure is null or FileFormatException, $"Byte {at} as {file[at]}: {failure}");
            file[at] = before;
        }
    }

    private static VendorCase Case(string id) => VendorCase.Load(Part).Single(item => item.Id == id);

    private static string Decoded(IByteSource source, int workers, DecodeLimits? limits = null)
    {
        using RawFrame frame = new SigmaX3fReader().ReadFrame(source, CameraStream.Context(workers, limits));
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int y = 0; y < frame.Height; y++)
            hash.AppendData(MemoryMarshal.AsBytes(frame.Row(y)));
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static long Requested(IByteSource source, RawDecodeContext context)
    {
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            new SigmaX3fReader().ReadFrame(source, context).Dispose();
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        return requested;
    }

    private static byte[] Whole(IByteSource source)
    {
        byte[] file = new byte[source.Length];
        Assert.Equal(file.Length, source.ReadAt(0, file));
        return file;
    }
}

using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Nikon;
using Darkraise.Imaging.Formats.Raw.Sony;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.Nikon;

// Cuts of camera files against what LibRaw reads from them (conformance/raw-vendor-nikon-sony).
public class NikonSonyCorpusTests
{
    private static readonly IReadOnlyList<VendorCase> s_cases = VendorCase.Load("nikon-sony");

    public static TheoryData<string> Cases => [.. s_cases.Select(item => item.Id)];

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_sample_is_the_references_on_any_number_of_workers(string id)
    {
        LaterFolder.SkipWithout(id);
        VendorCase item = Find(id);
        foreach (int workers in (int[])[1, 8])
        {
            using IByteSource source = item.Open();
            using RawFrame frame = Reader(item).ReadFrame(source, Context(workers));
            item.AssertSamples(frame);
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_facts_are_the_references(string id)
    {
        LaterFolder.SkipWithout(id);
        VendorCase item = Find(id);
        using IByteSource source = item.Open();
        using RawFrame frame = Reader(item).ReadFrame(source, Context());
        RawFrameFacts facts = frame.Facts;

        Assert.Equal(item.Area("area"), facts.ActiveArea);
        Assert.Equal(Crop(item), facts.Crop);
        Assert.Equal(item.Black(), Black(facts.Levels));
        Assert.Equal([item.Facts.GetProperty("white").GetDouble()], facts.Levels.White);
        Assert.Null(facts.Levels.Table);
        Assert.Equal(Pattern(item.Facts.GetProperty("filters").GetUInt32()), facts.Mosaic!.Colors);
        Assert.Equal(1, facts.Orientation);
        Assert.Equal(
            (item.Facts.GetProperty("make").GetString(), item.Facts.GetProperty("model").GetString()),
            (facts.Color.Make, facts.Color.Model)
        );

        float[] expected = [.. item.Facts.GetProperty("camMul").EnumerateArray().Select(gain => gain.GetSingle())];
        Assert.Equal(expected[0] / expected[1], facts.Color.CamMul[0] / facts.Color.CamMul[1], 1e-5);
        Assert.Equal(expected[2] / expected[1], facts.Color.CamMul[2] / facts.Color.CamMul[1], 1e-5);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_headers_alone_give_the_frames_size_and_colours(string id)
    {
        VendorCase item = Find(id);
        using IByteSource source = item.Open();
        IRawFormatReader reader = Reader(item);
        using RawFrame frame = reader.ReadFrame(source, Context());

        Assert.Equal(new SizeI(frame.Facts.Crop.Width, frame.Facts.Crop.Height), reader.ReadSize(source, Context()));
        RawCameraColor color = reader.ReadColor(source, Context());
        Assert.Equal(frame.Facts.Color.CamMul, color.CamMul);
        Assert.Equal(frame.Facts.Color.RgbCam, color.RgbCam);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_file_that_ends_early_fails_with_a_format_exception_only(string id)
    {
        VendorCase item = Find(id);
        using IByteSource source = item.Open();
        int kept = item.Ranges.Sum(range => range.Length);
        for (int eighth = 0; eighth < 8; eighth++)
        {
            using var cut = new Changed(source, PlaceOf(item, (int)((long)kept * eighth / 8)), []);
            AssertFormatFailure(Failure(item, cut), $"{eighth} eighths");
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_damaged_file_fails_with_a_format_exception_only(string id)
    {
        const int Damages = 200;
        const int HeaderBytes = 4096;
        VendorCase item = Find(id);
        using IByteSource source = item.Open();
        int kept = item.Ranges.Sum(range => range.Length);
        var random = new Random(20261225);
        for (int i = 0; i < Damages; i++)
        {
            // Half of them in the first entries, which say what the rest is.
            int place = random.Next(i % 2 == 0 ? HeaderBytes : kept);
            byte value = (byte)random.Next(256);
            using var damaged = new Changed(source, source.Length, [(PlaceOf(item, place), value)]);
            AssertFormatFailure(Failure(item, damaged), $"{value} at {PlaceOf(item, place)}");
        }
    }

    private static void AssertFormatFailure(Exception? failure, string what) =>
        Assert.True(failure is null or FileFormatException, $"{what}: {failure}");

    private static Exception? Failure(VendorCase item, IByteSource source)
    {
        DecodeLimits limits = DecodeLimits.Default with { MaxPixels = 1 << 23 };
        return Record.Exception(() => Reader(item).ReadFrame(source, Context(2, limits)).Dispose());
    }

    private static VendorCase Find(string id) => s_cases.Single(item => item.Id == id);

    private static IRawFormatReader Reader(VendorCase item) =>
        item.Facts.GetProperty("make").GetString() == "Nikon" ? new NikonReader() : new SonyReader();

    // The reference counts the crop from the stored frame, and a cut has fewer rows than its file states.
    private static RectI Crop(VendorCase item)
    {
        RectI area = item.Area("area");
        var whole = new RectI(0, 0, area.Width, area.Height);
        if (!item.Facts.TryGetProperty("crop", out JsonElement _))
            return whole;

        RectI crop = item.Area("crop");
        return RectI.Intersect(crop with { X = crop.X - area.X, Y = crop.Y - area.Y }, whole);
    }

    private static int[] Black(RawLevels levels)
    {
        int[] black = new int[4];
        for (int place = 0; place < black.Length; place++)
            black[place] = (int)
                levels.Black[place / 2 % levels.BlackRows * levels.BlackColumns + place % 2 % levels.BlackColumns];
        return black;
    }

    // Two bits a place, the top-left one lowest; both greens have an odd number.
    private static byte[] Pattern(uint filters)
    {
        byte[] colors = new byte[4];
        for (int place = 0; place < colors.Length; place++)
            colors[place] = (byte)(filters >> (place * 2) & 3) is 3 ? (byte)1 : (byte)(filters >> (place * 2) & 3);
        return colors;
    }

    private static long PlaceOf(VendorCase item, int place)
    {
        foreach ((int offset, int length) in item.Ranges)
        {
            if (place < length)
                return offset + place;
            place -= length;
        }

        return item.Ranges[^1].Offset + item.Ranges[^1].Length;
    }

    private sealed class Changed(IByteSource source, long length, (long Offset, byte Value)[] bytes) : IByteSource
    {
        public long Length => length;

        public int ReadAt(long offset, Span<byte> buffer)
        {
            int count = source.ReadAt(offset, buffer[..(int)Math.Clamp(length - offset, 0, buffer.Length)]);
            foreach ((long place, byte value) in bytes)
            {
                if (place >= offset && place < offset + count)
                    buffer[(int)(place - offset)] = value;
            }

            return count;
        }

        public void Dispose() { }
    }
}

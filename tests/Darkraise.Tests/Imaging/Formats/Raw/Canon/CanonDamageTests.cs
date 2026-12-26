using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Canon;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;
using RectI = Darkraise.Imaging.Primitives.RectI;
using SizeI = Darkraise.Imaging.Primitives.SizeI;

namespace Darkraise.Tests.Imaging.Formats.Raw.Canon;

public class CanonDamageTests
{
    private const string Mark2 = "canon-eos-5d-mark-ii";
    private const string Eos40D = "canon-eos-40d";
    private const string Eos10D = "canon-eos-10d";
    private const string Sx70 = "canon-powershot-sx70-hs";

    // A header may state a large picture that the rest of the file does not contradict; the tests need no such memory.
    private static readonly DecodeLimits s_limits = DecodeLimits.Default with { MaxPixels = 20_000_000 };

    public static TheoryData<string> Files => [Mark2, "canon-eos-1d", Eos40D, "canon-eos-7d", Eos10D, "canon-eos-d30", Sx70];

    [Theory]
    [MemberData(nameof(Files))]
    public void A_cut_file_fails_only_with_a_format_exception(string id)
    {
        VendorCase item = Case(id);
        IRawFormatReader reader = CanonFiles.Reader(item.Extension);
        long kept = item.Ranges.Sum(range => (long)range.Length);
        for (int eighth = 0; eighth < 8; eighth++)
        {
            using var source = new CanonFiles.Damaged(item.Open(), Place(item, kept * eighth / 8));

            Exception? failure = Read(reader, source);

            Assert.True(failure is null or FileFormatException, $"{eighth}/8: {failure}");
            if (eighth < 4)
                Assert.NotNull(failure);
        }
    }

    // One to four bytes changed, in the headers as often as anywhere.
    [Theory]
    [MemberData(nameof(Files))]
    public void Changed_bytes_fail_only_with_a_format_exception(string id)
    {
        VendorCase item = Case(id);
        IRawFormatReader reader = CanonFiles.Reader(item.Extension);
        using IByteSource whole = item.Open();
        long kept = item.Ranges.Sum(range => (long)range.Length);
        (int stream, int length) = item.Ranges.MaxBy(range => range.Length);
        var random = new Random(20261224);
        for (int run = 0; run < 200; run++)
        {
            (long, byte)[] changes = new (long, byte)[random.Next(1, 5)];
            for (int i = 0; i < changes.Length; i++)
            {
                long place = random.Next(4) switch
                {
                    0 => random.Next(1024),
                    1 => stream + random.Next(256),
                    2 => stream + random.Next(length),
                    _ => Place(item, random.NextInt64(kept)),
                };
                changes[i] = (place, (byte)random.Next(256));
            }

            Exception? failure = Read(reader, new CanonFiles.Damaged(whole, whole.Length, changes));

            Assert.True(failure is null or FileFormatException, $"{string.Join(", ", changes)}: {failure}");
        }
    }

    [Theory]
    [InlineData(Mark2)]
    [InlineData(Eos40D)]
    [InlineData(Eos10D)]
    [InlineData(Sx70)]
    public void A_picture_of_60000_by_60000_is_refused_before_it_is_rented(string id)
    {
        const long Most = 512 * 1024;
        VendorCase item = Case(id);
        IRawFormatReader reader = CanonFiles.Reader(item.Extension);
        using IByteSource inner = item.Open();
        byte[] head = new byte[64 * 1024];
        (long, byte)[] changes;
        switch (id)
        {
            case Eos10D:
                // The width and height of record 0x1031.
                changes = [.. Number(7_785_642, 60_000, 2, false), .. Number(7_785_644, 60_000, 2, false)];
                break;
            case Sx70:
                inner.ReadAt(0, head);
                int header = head.AsSpan().LastIndexOf("CMP1"u8) + 4;
                changes = [.. Number(header + 8, 60_000, 4, true), .. Number(header + 12, 60_000, 4, true)];
                break;
            default:
                // The height and width of the JPEG frame, whose four components make four columns for the 5D Mark II.
                long stream = item.Ranges[^1].Offset;
                inner.ReadAt(stream, head);
                long frame = stream + head.AsSpan().IndexOf([(byte)0xFF, (byte)0xC3]) + 5;
                changes = [.. Number(frame, 60_000, 2, true), .. Number(frame + 2, id == Mark2 ? 15_000u : 60_000u, 2, true)];
                break;
        }

        var source = new CanonFiles.Damaged(inner, inner.Length, changes);
        RawDecodeContext context = CameraStream.Context();
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => reader.ReadFrame(source, context));
            Assert.Throws<ImageLimitExceededException>(() => reader.ReadSize(source, context));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(requested, 0, Most);
    }

    // The sensor's numbers, tag 0xE0, in 32 bits: a corner before the frame, borders far behind it, and for the small raw a
    // negative size with the frame's product.
    [Theory]
    [InlineData(Mark2, 2896u, 24u, 0xFFFF_FFF6u, 0xFFFF_FFF6u, 2895u, 23u)]
    [InlineData(Mark2, 2896u, 24u, 0u, 0u, 65_534u, 65_534u)]
    [InlineData(Eos40D, 0xFFFF_F868u, 0xFFFF_FFD8u, 0u, 0u, 1943u, 39u)]
    public void The_sensor_a_file_describes_stays_in_its_picture(
        string id,
        uint width,
        uint height,
        uint left,
        uint top,
        uint right,
        uint bottom
    )
    {
        VendorCase item = Case(id);
        using IByteSource inner = item.Open();
        byte[] head = new byte[64 * 1024];
        inner.ReadAt(0, head);
        int entry = head.AsSpan().IndexOf(CameraStream.Hex("E000 0300 11000000"));
        uint place = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(entry + 8));
        uint[] numbers = [36, width, height, 1, 1, left, top, right, bottom];
        IEnumerable<(long, byte)> values = numbers.SelectMany((number, i) => Number(place + 4 * i, number, 4, false));
        using var source = new CanonFiles.Damaged(
            inner,
            inner.Length,
            [.. Number(entry + 2, 4, 2, false), .. Number(entry + 4, (uint)numbers.Length, 4, false), .. values]
        );
        var reader = new CanonCr2Reader();

        using RawFrame frame = reader.ReadFrame(source, CameraStream.Context());

        RawFrameFacts facts = frame.Facts;
        (RectI area, RectI crop) = (facts.ActiveArea, facts.Crop);
        Assert.False(area.IsEmpty || crop.IsEmpty);
        Assert.Equal(area, RectI.Intersect(area, new RectI(0, 0, frame.Width, frame.Height)));
        Assert.Equal(crop, RectI.Intersect(crop, new RectI(0, 0, area.Width, area.Height)));
        Assert.Equal(new SizeI(crop.Width, crop.Height), reader.ReadSize(source, CameraStream.Context()));
    }

    [Theory]
    [InlineData(Mark2)]
    [InlineData(Eos40D)]
    [InlineData(Eos10D)]
    public void A_decode_ends_soon_after_it_is_cancelled(string id)
    {
        VendorCase item = Case(id);
        using var cancellation = new CancellationTokenSource();
        long stream = id == Eos10D ? 26 + 514 : item.Ranges[^1].Offset;
        using var source = new CancellingSource(item.Open(), stream, cancellation);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            CanonFiles.Reader(item.Extension).ReadFrame(source, CameraStream.Context(token: cancellation.Token))
        );
        Assert.InRange(source.ReadAfter, 0, 256 * 1024);
    }

    private static VendorCase Case(string id) => id == Sx70 ? CanonFiles.Cr3Case(id) : CanonFiles.Case(id);

    // Where the byte of a number lies in the camera's file.
    private static long Place(VendorCase item, long kept)
    {
        foreach ((int offset, int length) in item.Ranges)
        {
            if (kept < length)
                return offset + kept;
            kept -= length;
        }

        return item.Ranges[^1].Offset + item.Ranges[^1].Length;
    }

    private static Exception? Read(IRawFormatReader reader, IByteSource source)
    {
        RawDecodeContext context = CameraStream.Context(limits: s_limits);
        return Record.Exception(() => reader.ReadPreviews(source, context))
            ?? Record.Exception(() => reader.ReadColor(source, context))
            ?? Record.Exception(() => reader.ReadSize(source, context))
            ?? Record.Exception(() => reader.ReadFrame(source, context).Dispose());
    }

    private static IEnumerable<(long, byte)> Number(long offset, uint value, int size, bool bigEndian)
    {
        for (int i = 0; i < size; i++)
            yield return (offset + i, (byte)(value >> (8 * (bigEndian ? size - 1 - i : i))));
    }

    // Cancels when the large reads of the stream's window begin.
    private sealed class CancellingSource(IByteSource inner, long stream, CancellationTokenSource cancellation) : IByteSource
    {
        public long ReadAfter { get; private set; }

        public long Length => inner.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            if (offset >= stream && destination.Length > 32 * 1024)
                cancellation.Cancel();
            if (cancellation.IsCancellationRequested)
                ReadAfter += destination.Length;
            return inner.ReadAt(offset, destination);
        }

        public void Dispose() => inner.Dispose();
    }
}

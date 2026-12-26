using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Dng;
using Darkraise.Imaging.Formats.Raw.GoPro;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.GoPro;

public class Vc5DecoderTests
{
    private const string Smallest = "gopro-hero7-black--smallest";
    private const int Side = 34;

    // Places in the stream of the smallest picture: what precedes its first two subbands.
    private const int Component = 120;
    private const int Subband = 124;
    private const int Precision = 128;
    private const int Codeblock = 140;
    private const int SecondSubband = 168;
    private const int SecondQuantization = 184;

    [Theory]
    [InlineData(4, 12, 3)] // components
    [InlineData(16, 84, 1)] // the form of the picture
    [InlineData(20, 106, 4)] // the pattern
    [InlineData(24, 107, 1)]
    [InlineData(28, 108, 2)]
    [InlineData(32, 102, 10)] // bits
    [InlineData(36, 109, 0x1000)] // a prescale of 1
    [InlineData(36, 101, 10)] // bits again
    [InlineData(40, 0x4004, 9)] // a chunk that is not optional
    [InlineData(100, -0x2600, 0)] // a layer
    [InlineData(104, 120, 2)] // an unknown tag that is not optional
    [InlineData(Precision, 35, 17)]
    [InlineData(SecondQuantization, 109, 0)] // another prescale after the first subband
    public void A_form_that_cameras_do_not_write_is_refused(int at, int tag, int value) =>
        AssertRefused<UnsupportedFormatException>(new GprFile(Smallest).Pair(at, tag, value));

    [Theory]
    [InlineData(0, 0x5643, 0x2D36)] // the marker
    [InlineData(8, 20, Side + 2)] // another width
    [InlineData(8, 21, Side)] // two heights
    [InlineData(28, -200, 0)] // no samples of a pattern, and a header that goes on after it
    [InlineData(Component, 62, 4)]
    [InlineData(Subband, 48, 10)]
    [InlineData(SecondSubband, 48, 0)] // the first subband again
    [InlineData(SecondQuantization, 53, 0)]
    [InlineData(SecondQuantization, 53, 0x8000)]
    [InlineData(Codeblock, -0x6000, 0)]
    [InlineData(Codeblock, -0x6000, 0xFFFF)]
    public void A_damaged_structure_is_refused(int at, int tag, int value) =>
        AssertRefused<MalformedFileException>(new GprFile(Smallest).Pair(at, tag, value));

    [Fact]
    public void An_optional_tag_nobody_knows_is_passed_over()
    {
        using RawFrame frame = Frame(Side, Side);
        using RawFrame expected = Frame(Side, Side);

        new GprFile(Smallest).Decode(expected, Context());
        new GprFile(Smallest).Pair(104, -200, 1).Decode(frame, Context());

        for (int y = 0; y < Side; y++)
            Assert.Equal(expected.Row(y), frame.Row(y));
    }

    [Fact]
    public void A_stream_of_tags_without_an_end_is_over_the_limit()
    {
        var file = new GprFile(Smallest);
        byte[] tags = [.. Enumerable.Repeat(Hex("FF380000"), 5000).SelectMany(pair => pair)];

        AssertRefused<ImageLimitExceededException>(file.End([.. file.Bytes.AsSpan(GprFile.StreamOffset, 40), .. tags]));
    }

    [Theory]
    [InlineData(32, 34)] // two columns in the last wavelet's bands
    [InlineData(34, 32)]
    [InlineData(35, 34)]
    [InlineData(34, 35)]
    public void A_picture_without_room_for_three_wavelets_is_refused(int width, int height)
    {
        using RawFrame frame = Frame(width, height);

        Assert.Throws<UnsupportedFormatException>(() => new GprFile(Smallest).Decode(frame, Context()));
    }

    [Theory]
    [InlineData(new byte[] { 2, 1, 1, 0 }, 16383)]
    [InlineData(new byte[] { 0, 1, 1, 2 }, 4095)]
    [InlineData(new byte[] { 0, 1, 1, 2 }, 65535)]
    [InlineData(new byte[] { 1, 2, 0, 1 }, 16383)]
    public void A_mosaic_whose_samples_are_not_known_is_refused(byte[] colors, int white)
    {
        using RawFrame frame = Frame(Side, Side, white);

        Assert.Throws<UnsupportedFormatException>(() =>
            Vc5Decoder.Decode(ByteSource.FromMemory(new byte[64]), 0, 64, new RawMosaic(2, 2, colors), frame, Context())
        );
    }

    [Fact]
    public void A_file_of_60000_by_60000_samples_allocates_nothing_for_them()
    {
        IByteSource file = ByteSource.FromMemory(new GprFile(Smallest).Size(60_000, 60_000).Bytes);
        DecodeLimits limits = DecodeLimits.Default with { MaxPixels = long.MaxValue };

        long requested = Requested(() =>
            Assert.Throws<ImageLimitExceededException>(() => new DngReader().ReadFrame(file, Context(limits: limits)))
        );

        Assert.InRange(requested, 0, 100_000);
    }

    [Fact]
    public void A_GPR_larger_than_its_stream_rents_no_frame()
    {
        IByteSource file = ByteSource.FromMemory(new GprFile(Smallest).Size(16384, 16384).Bytes);

        long requested = Requested(() => Assert.Throws<MalformedFileException>(() => new DngReader().ReadFrame(file, Context())));

        Assert.InRange(requested, 0, 100_000);
    }

    // More workers take less memory rather than fail, so a limit has one answer on every machine.
    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    public void What_a_decode_holds_beside_the_frame_counts_against_the_limit_as_with_one_worker(int workers)
    {
        const int Width = 498;
        const int Height = 380;
        const long Picture = Width * Height * sizeof(ushort);
        var file = new GprFile("gopro-hero7-black");
        using RawFrame expected = Frame(Width, Height);
        using RawFrame frame = Frame(Width, Height);
        file.Decode(expected, Context());
        long needed = Requested(() => file.Decode(expected, Context()));

        DecodeLimits enough = DecodeLimits.Default with { MaxDecompressedBytes = Picture + needed };
        DecodeLimits tooFew = enough with { MaxDecompressedBytes = Picture + needed - 1 };
        long held = Requested(() => file.Decode(frame, Context(workers, enough)));
        long refused = Requested(() =>
            Assert.Throws<ImageLimitExceededException>(() => file.Decode(frame, Context(workers, tooFew)))
        );

        Assert.InRange(needed, 2_600_000, 2_700_000);
        Assert.Equal(needed, held);
        Assert.Equal(0, refused);
        for (int y = 0; y < Height; y++)
            Assert.Equal(expected.Row(y), frame.Row(y));
    }

    [Fact]
    public void A_stream_longer_than_the_limit_is_refused()
    {
        var file = new GprFile(Smallest);
        using RawFrame frame = Frame(Side, Side);
        long length = file.Bytes.Length - GprFile.StreamOffset;

        file.Decode(frame, Context(limits: DecodeLimits.Default with { MaxInputBytes = length }));
        Assert.Throws<ImageLimitExceededException>(() =>
            file.Decode(frame, Context(limits: DecodeLimits.Default with { MaxInputBytes = length - 1 }))
        );
    }

    [Fact]
    public void A_cut_stream_is_refused_on_any_number_of_workers()
    {
        var file = new GprFile("gopro-hero7-black");
        byte[] stream = file.Bytes[GprFile.StreamOffset..];
        for (int eighth = 0; eighth < 8; eighth++)
        {
            file.End(stream.AsSpan(0, stream.Length * eighth / 8));
            Assert.IsType<MalformedFileException>(Failure(file, 498, 380, 1));
            Assert.IsType<MalformedFileException>(Failure(file, 498, 380, 8));
        }
    }

    // The failure is the first component's, so more workers do not change it.
    [Fact]
    public void A_stream_with_changed_bytes_fails_only_as_documented_and_the_same_on_any_number_of_workers()
    {
        var random = new Random(9);
        var file = new GprFile(Smallest);
        byte[] sound = [.. file.Bytes];
        int failed = 0;
        for (int i = 0; i < 400; i++)
        {
            sound.CopyTo(file.Bytes, 0);
            for (int change = random.Next(3); change >= 0; change--)
                file.Bytes[random.Next(GprFile.StreamOffset, sound.Length)] = (byte)random.Next(256);

            Exception? one = Failure(file, Side, Side, 1);
            Exception? eight = Failure(file, Side, Side, 8);

            Assert.True(one is null or FileFormatException, $"{i}: {one}");
            Assert.Equal((one?.GetType(), one?.Message), (eight?.GetType(), eight?.Message));
            failed += one is null ? 0 : 1;
        }

        Assert.InRange(failed, 100, 399);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    public void A_cancelled_decode_stops(int workers)
    {
        using RawFrame frame = Frame(Side, Side);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            new GprFile(Smallest).Decode(frame, Context(workers, token: new CancellationToken(true)))
        );
    }

    // Before anything is rented for the picture.
    private static void AssertRefused<TException>(GprFile file)
        where TException : FileFormatException
    {
        using RawFrame frame = Frame(Side, Side);

        long requested = Requested(() => Assert.Throws<TException>(() => file.Decode(frame, Context())));

        Assert.Equal(0, requested);
    }

    private static Exception? Failure(GprFile file, int width, int height, int workers)
    {
        using RawFrame frame = Frame(width, height);
        return Record.Exception(() => file.Decode(frame, Context(workers)));
    }

    private static RawFrame Frame(int width, int height, int white = 16383)
    {
        RawFrame frame = Cameras.CameraStream.Frame(width, height);
        frame.Facts = frame.Facts with
        {
            Levels = new RawLevels { Black = [0], White = [white] },
        };
        return frame;
    }

    private static long Requested(Action action)
    {
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            action();
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        return requested;
    }
}

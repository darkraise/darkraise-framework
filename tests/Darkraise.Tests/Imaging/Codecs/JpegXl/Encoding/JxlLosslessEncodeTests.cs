using System.Buffers;
using System.Buffers.Binary;
using System.Collections;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Memory;
using Darkraise.IO;
using static Darkraise.Imaging.Tests.Codecs.JpegXl.Encoding.JxlEncodeFiles;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl.Encoding;

// Whole files of the lossless encoder and of the JPEG recompression against conformance/jpeg-xl-encode.
public sealed class JxlLosslessEncodeTests
{
    private const string Wide = "lossless-wide-e7";
    private const uint Jxll = 0x6A786C6C;
    private const uint Jxlc = 0x6A786C63;
    private const uint Jxlp = 0x6A786C70;
    private const uint Jbrd = 0x6A627264;

    public static TheoryData<string> LosslessCases => Cases("lossless", id => id != Wide);

    public static TheoryData<string> JpegCases => Cases("jpeg", _ => true);

    public static TheoryData<string> Formats => [.. Codec.EncodeFormats.Select(FormatName)];

    public static TheoryData<string, int> Photographs
    {
        get
        {
            var rows = new TheoryData<string, int>();
            foreach (JsonElement row in Rows("photographs").Where(row => row.GetProperty("distance").GetDouble() == 0))
            {
                rows.Add(row.GetProperty("image").GetString()!, row.GetProperty("effort").GetInt32());
            }

            return rows;
        }
    }

    public static TheoryData<string> Accepted => Conformance(size => size is not null);

    public static TheoryData<string> Refused => Conformance(size => size is null);

    [Theory]
    [MemberData(nameof(LosslessCases))]
    public void A_file_is_the_reference_byte_for_byte_and_gives_the_source_back(string id)
    {
        using PixelBuffer source = Source(JxlEncodeCorpus.Source(id));
        byte[] file = Encode(source, Effort(id), new ImageMetadata(IccProfile: JxlEncodeCorpus.Profile(id)));
        JxlEncodeCorpus.Keep(id + ".jxl", file);

        AssertGivesBack(source, file);
        Assert.Equal(JxlEncodeCorpus.Encoded(id), file);
    }

    // libjxl writes a picture over 2,048 pixels in its streaming mode, which fixes choices this encoder searches for.
    [Fact]
    public void A_wide_file_gives_the_source_back_in_the_reference_size()
    {
        using PixelBuffer source = Source(JxlEncodeCorpus.Source(Wide));
        byte[] file = Encode(source, 7);
        JxlEncodeCorpus.Keep(Wide + ".jxl", file);

        AssertGivesBack(source, file);
        Assert.InRange(file.Length, 1, JxlEncodeCorpus.Encoded(Wide).Length * 1.02);
    }

    [Theory]
    [Trait("Category", "Corpus")]
    [MemberData(nameof(Photographs))]
    public void A_photograph_has_the_reference_size(string image, int effort)
    {
        using PixelBuffer source = Source(File.ReadAllBytes(VerificationAssets.Path($"benchmark/png/images/{image}.png")));
        byte[] file = Encode(source, effort);
        JxlEncodeCorpus.Keep($"{image}-d0-e{effort}.jxl", file);

        AssertGivesBack(source, file);
        JsonElement row = Rows("photographs")
            .Single(row =>
                row.GetProperty("image").GetString() == image
                && row.GetProperty("effort").GetInt32() == effort
                && row.GetProperty("distance").GetDouble() == 0
            );
        Assert.Equal(row.GetProperty("bytes").GetInt32(), file.Length);
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void Every_format_comes_back_exactly(string name)
    {
        PixelFormat format = Codec.EncodeFormats.Single(entry => FormatName(entry) == name);
        using PixelBuffer source = Drawn(301, 67, format, seed: 5);
        byte[] file = Encode(source, 5);
        JxlEncodeCorpus.Keep($"format-{name}.pam", Pam(source));
        JxlEncodeCorpus.Keep($"format-{name}.jxl", file);

        AssertGivesBack(source, file);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void Every_effort_gives_back_pictures_of_every_layout(int effort)
    {
        foreach (var (width, height) in new[] { (1, 1), (400, 400), (401, 3), (3, 513), (2049, 5), (6, 2300) })
        {
            using PixelBuffer source = Drawn(width, height, PixelFormat.Rgba8, seed: width);
            AssertGivesBack(source, Encode(source, effort));
        }
    }

    [Fact]
    public void Colour_under_transparent_alpha_is_kept()
    {
        using PixelBuffer source = PixelBuffer.Allocate(40, 30, PixelFormat.Rgba8);
        for (int y = 0; y < source.Height; y++)
        {
            for (int x = 0; x < source.Width; x++)
            {
                byte[] pixel = [(byte)(x * 6), (byte)(y * 8), (byte)(x * y), 0];
                pixel.CopyTo(source.GetRow(0, y)[(4 * x)..]);
            }
        }

        AssertGivesBack(source, Encode(source, 7));
    }

    [Theory]
    [MemberData(nameof(JpegCases))]
    public void A_recompressed_JPEG_has_the_reference_codestream_and_comes_back(string id)
    {
        byte[] jpeg = JxlEncodeCorpus.Source(id);
        byte[] file = Recompress(jpeg, Effort(id))!;
        JxlEncodeCorpus.Keep(id + ".jxl", file);

        Assert.Equal(Codestream(JxlEncodeCorpus.Encoded(id)), Codestream(file));
        Assert.Equal(jpeg, Reconstruct(file));
        Assert.InRange(file.Length, 1, JxlEncodeCorpus.Encoded(id).Length * 1.005);
    }

    [Theory]
    [MemberData(nameof(Accepted))]
    public void A_JPEG_the_reference_takes_comes_back_byte_for_byte(string name)
    {
        byte[] jpeg = File.ReadAllBytes(JpegPath(name));
        byte[] file = Recompress(jpeg)!;
        JxlEncodeCorpus.Keep($"recompressed-{Path.GetFileNameWithoutExtension(name)}.jxl", file);

        Assert.Equal(jpeg, Reconstruct(file));
    }

    [Fact]
    public void Recompressed_JPEGs_are_no_larger_than_the_reference_s()
    {
        long ours = JpegCases.Sum(row => (long)Recompress(JxlEncodeCorpus.Source(row.Data), Effort(row.Data))!.Length);
        long reference = JpegCases.Sum(row => (long)JxlEncodeCorpus.Encoded(row.Data).Length);
        foreach (JsonElement row in Rows("recompressed").Where(row => row.GetProperty("bytes").ValueKind == JsonValueKind.Number))
        {
            ours += Recompress(File.ReadAllBytes(JpegPath(row.GetProperty("file").GetString()!)))!.Length;
            reference += row.GetProperty("bytes").GetInt32();
        }

        Assert.InRange(ours, 1, (long)(reference * 1.005));
    }

    [Theory]
    [MemberData(nameof(Refused))]
    public void A_JPEG_the_reference_refuses_is_refused_and_writes_nothing(string name)
    {
        using var output = new MemoryStream();
        using IByteSource source = ByteSource.FromFile(JpegPath(name));
        bool written = false;
        Exception? failure = Record.Exception(() =>
            written = Codec.TryRecompressJpeg(source, output, null, DecodeLimits.Default, CancellationToken.None)
        );

        Assert.False(written);
        Assert.True(failure is null or MalformedFileException, failure?.ToString());
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void A_recompressed_JPEG_keeps_its_orientation_and_its_metadata()
    {
        byte[] file = Recompress(JxlEncodeCorpus.Source("jpeg-exif-rotated-e7"))!;
        ImageInfo info = Identify(file);

        Assert.Equal(6, info.Orientation);
        Assert.NotNull(info.Exif);
        Assert.Equal(
            ["JXL ", "ftyp", "jbrd", "Exif", "jxlc"],
            Boxes(file)
                .Select(box =>
                    System.Text.Encoding.ASCII.GetString(BitConverter.GetBytes(BinaryPrimitives.ReverseEndianness(box.Type)))
                )
        );
    }

    [Fact]
    public void A_JPEG_over_a_limit_is_refused_and_writes_nothing()
    {
        byte[] jpeg = JxlEncodeCorpus.Source("jpeg-photo-444-e7");
        foreach (
            DecodeLimits limits in new[]
            {
                new DecodeLimits { MaxInputBytes = jpeg.Length - 1 },
                new DecodeLimits { MaxPixels = 100 },
                new DecodeLimits { MaxDecompressedBytes = 10_000 },
            }
        )
        {
            using var output = new MemoryStream();
            using IByteSource source = ByteSource.FromMemory(jpeg);

            Assert.Throws<ImageLimitExceededException>(() =>
                Codec.TryRecompressJpeg(source, output, null, limits, CancellationToken.None)
            );
            Assert.Equal(0, output.Length);
        }
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.5)]
    [InlineData(0.0)]
    public void A_cut_JPEG_is_malformed(double share)
    {
        byte[] jpeg = JxlEncodeCorpus.Source("jpeg-photo-420-e7");
        using var output = new MemoryStream();
        using IByteSource source = ByteSource.FromMemory(jpeg.AsMemory(0, (int)((jpeg.Length - 2) * share)));

        Assert.Throws<MalformedFileException>(() =>
            Codec.TryRecompressJpeg(source, output, null, DecodeLimits.Default, CancellationToken.None)
        );
        Assert.Equal(0, output.Length);
    }

    // The bytes after the end of the picture are missing, so what is there is a whole JPEG.
    [Fact]
    public void A_source_that_ends_before_its_length_is_refused()
    {
        byte[] jpeg = JxlEncodeCorpus.Source("jpeg-photo-420-e7");
        using var source = new ShortSource(jpeg, length: jpeg.Length + 1000);
        using var output = new MemoryStream();

        Assert.Throws<MalformedFileException>(() =>
            Codec.TryRecompressJpeg(source, output, null, DecodeLimits.Default, CancellationToken.None)
        );
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void A_cancelled_recompression_writes_nothing()
    {
        using var cancellation = new CancellationTokenSource();
        using var source = new CancellingSource(JxlEncodeCorpus.Source("jpeg-photo-420-e7"), cancellation);
        using var output = new MemoryStream();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            Codec.TryRecompressJpeg(source, output, null, DecodeLimits.Default, cancellation.Token)
        );
        Assert.Equal(0, output.Length);
    }

    // Four megabytes of comments: the box is written piece by piece, and the tenth piece is the last.
    [Fact]
    public void A_recompression_cancelled_while_the_comments_are_written_stops_there_and_writes_nothing()
    {
        byte[] jpeg = JxlEncodeCorpus.Source("jpeg-photo-420-e7");
        byte[] comment = new byte[65_537];
        new Random(65_533).NextBytes(comment);
        new byte[] { 0xFF, 0xFE, 0xFF, 0xFF }.CopyTo(comment, 0);
        byte[] file = [.. jpeg[..2], .. Enumerable.Repeat(comment, 64).SelectMany(segment => segment), .. jpeg[2..]];

        using var cancellation = new CancellationTokenSource();
        using IByteSource source = ByteSource.FromMemory(file);
        using var output = new MemoryStream();
        int pieces = 0;
        JxlCheckpoints.Hook = (checkpoint, value) =>
        {
            // Only the box starts a part at 0: the comparison before it counts the whole file.
            if (checkpoint == JxlCheckpoint.JpegBytes && value == 0 && ++pieces == 10)
            {
                cancellation.Cancel();
            }
        };
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() =>
                Codec.TryRecompressJpeg(source, output, null, DecodeLimits.Default, cancellation.Token)
            );
        }
        finally
        {
            JxlCheckpoints.Hook = null;
        }

        Assert.Equal(10, pieces);
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void An_animation_keeps_its_frames_delays_and_loops()
    {
        PixelBuffer[] pictures = [.. Enumerable.Range(1, 5).Select(seed => Drawn(70, 45, PixelFormat.Rgba8, seed))];
        TimeSpan[] delays =
        [
            TimeSpan.FromMilliseconds(40),
            TimeSpan.Zero,
            TimeSpan.FromDays(100),
            TimeSpan.MaxValue,
            TimeSpan.FromSeconds(3),
        ];
        EncodeFrame[] frames = [.. pictures.Zip(delays, (picture, delay) => new EncodeFrame(picture, delay))];
        var options = new JpegXlEncoderOptions { Lossless = true, LoopCount = 9 };
        byte[] file = EncodeFile(frames, options);
        ImageInfo info = Identify(file);

        Assert.Equal(5, info.FrameCount);
        Assert.Equal(9, info.Animation!.LoopCount);
        Assert.Equal(
            [40, 1, 4_294_967_295, 4_294_967_295, 3000],
            info.Animation.FrameDelays.Select(delay => delay.TotalMilliseconds)
        );
        for (int i = 0; i < pictures.Length; i++)
        {
            using PixelBuffer decoded = Decode(file, i);
            Assert.Equal(Samples(pictures[i]), Samples(decoded));
            pictures[i].Dispose();
        }
    }

    [Fact]
    public void Pushed_frames_make_the_pulled_file()
    {
        using PixelBuffer first = Drawn(90, 33, PixelFormat.Rgb8, 1);
        using PixelBuffer second = Drawn(90, 33, PixelFormat.Rgb8, 2);
        EncodeFrame[] frames = [new(first, TimeSpan.FromMilliseconds(20)), new(second, TimeSpan.FromMilliseconds(30))];
        var options = new JpegXlEncoderOptions { Lossless = true };
        using var output = new MemoryStream();
        using IPushEncodeSession session = ((IPushEncodingCodec)Codec).BeginPush(output, options, CancellationToken.None);
        long one = session.Add(frames[0]);
        long two = session.Add(frames[1]);

        Assert.True(0 < one && one < two, $"{one}, {two}");
        Assert.Equal(0, output.Length);
        session.Finish();
        Assert.Equal(EncodeFile(frames, options), output.ToArray());
        Assert.InRange(two, 1, output.Length);
        Assert.Throws<InvalidOperationException>(() => session.Add(frames[0]));
        Assert.Throws<InvalidOperationException>(session.Finish);
    }

    [Fact]
    public void A_first_frame_that_failed_is_not_part_of_the_file()
    {
        using var memory = new UnreadableMemory(9 * 9);
        using PixelBuffer unreadable = PixelBuffer.Wrap(memory.Memory, 9, 9, PixelFormat.Gray8, 9);
        using PixelBuffer picture = Drawn(20, 10, PixelFormat.Rgb8, 1);
        var options = new JpegXlEncoderOptions { Lossless = true };
        using var output = new MemoryStream();
        using IPushEncodeSession empty = ((IPushEncodingCodec)Codec).BeginPush(output, options, CancellationToken.None);
        using IPushEncodeSession session = ((IPushEncodingCodec)Codec).BeginPush(output, options, CancellationToken.None);

        Assert.Throws<InvalidOperationException>(() => empty.Add(new EncodeFrame(unreadable)));
        Assert.Equal("frame", Assert.Throws<ArgumentException>(empty.Finish).ParamName);
        Assert.Equal(0, output.Length);
        Assert.Throws<InvalidOperationException>(() => session.Add(new EncodeFrame(unreadable)));
        session.Add(new EncodeFrame(picture));
        session.Finish();
        Assert.Equal(Encode(picture, 7), output.ToArray());
    }

    [Fact]
    public void One_frame_with_a_delay_is_a_still()
    {
        using PixelBuffer picture = Drawn(20, 20, PixelFormat.Gray8, 1);
        var options = new JpegXlEncoderOptions { Lossless = true };

        Assert.Equal(Encode(picture, 7), EncodeFile([new EncodeFrame(picture, TimeSpan.FromSeconds(1))], options));
    }

    [Fact]
    public void Metadata_and_orientation_come_back()
    {
        byte[] profile = JxlEncodeCorpus.Profile("lossless-odd-p3-e7")!;
        byte[] exif = [0x4D, 0x4D, 0, 42, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, 3, 0, 0, 0, 0, 0, 0];
        byte[] xmp = "<x:xmpmeta xmlns:x='adobe:ns:meta/'/>"u8.ToArray();
        using PixelBuffer picture = Drawn(31, 17, PixelFormat.Rgb8, 1);
        picture.Orientation = 8;
        byte[] file = Encode(picture, 7, new ImageMetadata(profile, exif, xmp));
        ImageInfo info = Identify(file);

        Assert.Equal(8, info.Orientation);
        Assert.Equal(profile, info.IccProfile);
        Assert.Equal(xmp, info.Xmp);
        exif[19] = 8;
        Assert.Equal(exif, info.Exif);
        AssertGivesBack(picture, file);
    }

    [Fact]
    public void A_file_without_blocks_is_a_bare_codestream_that_holds_the_orientation()
    {
        using PixelBuffer picture = Drawn(31, 17, PixelFormat.Rgb8, 1);
        picture.Orientation = 5;
        byte[] file = Encode(picture, 7, new ImageMetadata([], [], []));

        Assert.Equal([0xFF, 0x0A], file[..2]);
        Assert.Equal(5, Identify(file).Orientation);
        Assert.Null(Identify(file).Exif);
    }

    [Fact]
    public void Samples_over_12_bits_are_signalled_as_level_10()
    {
        using PixelBuffer picture = Drawn(9, 9, PixelFormat.GrayAlpha16, 1);
        byte[] file = Encode(picture, 7);
        var (_, payload) = Boxes(file).Single(box => box.Type == Jxll);

        Assert.Equal([10], payload);
    }

    [Theory]
    [InlineData("gray8", "lossless-odd-p3-e7")]
    [InlineData("rgb8", "lossy-gray8-profile-d1-e7")]
    public void A_profile_of_other_colours_is_refused(string format, string profile)
    {
        using PixelBuffer picture = Drawn(9, 9, Codec.EncodeFormats.Single(entry => FormatName(entry) == format), 1);

        Assert.Throws<ArgumentException>(() => Encode(picture, 7, new ImageMetadata(ProfileOf(profile))));
    }

    // Readers take a profile that decodes to more than 256 times its stream for a damaged file.
    [Fact]
    public void A_profile_no_reader_would_take_is_refused()
    {
        byte[] profile = new byte[200_000];
        JxlEncodeCorpus.Profile("lossless-odd-p3-e7")!.CopyTo(profile, 0);
        using PixelBuffer picture = Drawn(9, 9, PixelFormat.Rgb8, 1);
        using var output = new MemoryStream();
        var options = new JpegXlEncoderOptions { Lossless = true, Metadata = new ImageMetadata(profile) };

        Assert.Throws<ArgumentException>(() => Codec.Encode([new EncodeFrame(picture)], output, options, default));
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void Pictures_and_sequences_it_cannot_encode_are_refused()
    {
        using PixelBuffer picture = Drawn(9, 9, PixelFormat.Rgb8, 1);
        using PixelBuffer wider = Drawn(10, 9, PixelFormat.Rgb8, 1);
        using PixelBuffer gray = Drawn(9, 9, PixelFormat.Gray8, 1);
        using PixelBuffer half = PixelBuffer.Allocate(9, 9, PixelFormat.RgbaHalf);
        var options = new JpegXlEncoderOptions { Lossless = true };

        Assert.Throws<ArgumentException>(() => EncodeFile([], options));
        Assert.Throws<ArgumentException>(() => EncodeFile([new(half)], options));
        Assert.Throws<ArgumentException>(() => EncodeFile([new(picture), new(wider)], options));
        Assert.Throws<ArgumentException>(() => EncodeFile([new(picture), new(gray)], options));
    }

    [Theory]
    [InlineData(262_145, 1)]
    [InlineData(1, 262_145)]
    [InlineData(16_385, 16_384)]
    public void A_picture_over_the_size_limits_is_refused_before_its_samples_are_read(int width, int height)
    {
        using var memory = new UnreadableMemory(width * height);
        using PixelBuffer picture = PixelBuffer.Wrap(memory.Memory, width, height, PixelFormat.Gray8, width);

        Assert.Throws<ArgumentException>(() => Encode(picture, 7));
    }

    [Fact]
    public void A_cancelled_encode_writes_nothing()
    {
        using PixelBuffer picture = Drawn(300, 200, PixelFormat.Rgb8, 1);
        var options = new JpegXlEncoderOptions { Lossless = true };
        using var output = new MemoryStream();
        using var cancellation = new CancellationTokenSource();

        IEnumerable<EncodeFrame> Frames()
        {
            yield return new EncodeFrame(picture);
            cancellation.Cancel();
            yield return new EncodeFrame(picture);
        }

        Assert.ThrowsAny<OperationCanceledException>(() => Codec.Encode(Frames(), output, options, cancellation.Token));
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void An_encode_cancelled_after_its_last_frame_writes_nothing()
    {
        using PixelBuffer picture = Drawn(30, 20, PixelFormat.Rgb8, 1);
        var options = new JpegXlEncoderOptions { Lossless = true };
        using var output = new MemoryStream();
        using var cancellation = new CancellationTokenSource();

        IEnumerable<EncodeFrame> Frames()
        {
            yield return new EncodeFrame(picture);
            cancellation.Cancel();
        }

        Assert.ThrowsAny<OperationCanceledException>(() => Codec.Encode(Frames(), output, options, cancellation.Token));
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void Finishing_after_a_cancelled_first_frame_is_cancelled_too()
    {
        using PixelBuffer drawn = Drawn(30, 20, PixelFormat.Rgb8, 1);
        using var cancellation = new CancellationTokenSource();
        using var memory = new WatchedMemory(drawn, 5, cancellation.Cancel);
        using PixelBuffer picture = PixelBuffer.Wrap(memory.Memory, 30, 20, PixelFormat.Rgb8, 90);
        var options = new JpegXlEncoderOptions { Lossless = true };
        using var output = new MemoryStream();
        using IPushEncodeSession session = ((IPushEncodingCodec)Codec).BeginPush(output, options, cancellation.Token);

        Assert.ThrowsAny<OperationCanceledException>(() => session.Add(new EncodeFrame(picture)));
        Assert.ThrowsAny<OperationCanceledException>(session.Finish);
        Assert.Equal(0, output.Length);
    }

    // The last look at the token, which a JPEG's recompression has nowhere else between its last section and the output.
    [Fact]
    public void A_cancelled_token_stops_the_file_writer_before_its_first_byte()
    {
        using PixelBuffer picture = Drawn(30, 20, PixelFormat.Rgb8, 1);
        var colours = JxlFileWriter.ExactColours(gray: false, hasProfile: false);
        JxlCodecMetadata metadata = JxlFileWriter.Describe(30, 20, 8, colours, alpha: false, lossy: false, orientation: 1);
        var parameters = new JxlEncoderParameters(JxlFrameKind.Lossless, 0, 7);
        JxlEncodedFrame frame = JxlFrameEncoder.EncodeLossless(picture, metadata, parameters, CancellationToken.None);
        Assert.True(JxlFileWriter.TryWriteImageHeader(metadata, null, out byte[] header, CancellationToken.None));
        var boxes = new JxlFileBoxes(null, "<x/>"u8.ToArray(), null);
        using var output = new MemoryStream();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            JxlFileWriter.Write(output, metadata, 0, header, [frame], boxes, new CancellationToken(canceled: true))
        );
        Assert.Equal(0, output.Length);
    }

    // A search that never looked at the token would run for seconds after it is cancelled and end with a result. The row
    // length is asked for right before each search of a stream; the token is cancelled a while after the given one starts.
    // Few symbols without a pattern have many short matches, which the greedy search looks at one by one; a repeated block has
    // a match to the end at every value, which only the search for the least cost follows from each of them.
    [Theory]
    [InlineData(nameof(JxlLz77Method.BackwardReferences), 1, 4_000_000, 4_000_000)]
    [InlineData(nameof(JxlLz77Method.Optimal), 2, 40_000, 64)]
    public void A_token_cancelled_during_a_match_search_stops_it(string method, int search, int count, int period)
    {
        var random = new Random(1);
        var tokens = new JxlToken[count];
        for (int i = 0; i < count; i++)
        {
            tokens[i] = i < period ? new JxlToken(0, (uint)random.Next(4)) : tokens[i - period];
        }

        var stream = new JxlTokenBuffer();
        stream.Replace(tokens, count);
        using var cancellation = new LateCancellation();
        var widths = new WatchedWidths(search, () => cancellation.Start(TimeSpan.FromMilliseconds(200)));
        var parameters = new JxlHistogramParameters { Lz77 = Enum.Parse<JxlLz77Method>(method), ImageWidths = widths };

        Assert.ThrowsAny<OperationCanceledException>(() => JxlLz77.Apply(parameters, 1, [stream], 224, cancellation.Token));
    }

    // A picture of 2,100 pixels is read group by group while it is written, so its last rows are read after most sections.
    [Theory]
    [InlineData(400, 700, 0)]
    [InlineData(400, 700, 699)]
    [InlineData(2100, 300, 0)]
    [InlineData(2100, 300, 2690)]
    public void A_token_cancelled_while_a_row_is_read_stops_the_encode(int width, int height, int rowsBefore)
    {
        using PixelBuffer drawn = Drawn(width, height, PixelFormat.Rgb8, 1);
        using var cancellation = new CancellationTokenSource();
        using var memory = new WatchedMemory(drawn, rowsBefore, cancellation.Cancel);
        using PixelBuffer picture = PixelBuffer.Wrap(memory.Memory, width, height, PixelFormat.Rgb8, width * 3);
        var options = new JpegXlEncoderOptions { Lossless = true, Effort = 3 };
        using var output = new MemoryStream();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            Codec.Encode([new EncodeFrame(picture)], output, options, cancellation.Token)
        );
        Assert.Equal(0, output.Length);
    }

    // Whichever stage sees the token, the output holds nothing or, when the encode was faster, the whole file.
    [Fact]
    public void A_token_cancelled_at_any_time_leaves_nothing_or_the_whole_file()
    {
        using PixelBuffer picture = Drawn(500, 300, PixelFormat.Rgb8, 1);
        byte[] whole = Encode(picture, 7);
        var clock = Stopwatch.StartNew();
        Encode(picture, 7);
        TimeSpan time = clock.Elapsed;
        int stopped = 0;
        for (double share = 0.1; share < 1; share += 0.2)
        {
            using var output = new MemoryStream();
            using var cancellation = new LateCancellation();
            cancellation.Start(time * share);
            Exception? failure = Record.Exception(() =>
                Codec.Encode([new EncodeFrame(picture)], output, new JpegXlEncoderOptions { Lossless = true }, cancellation.Token)
            );

            Assert.True(failure is null or OperationCanceledException, failure?.ToString());
            Assert.Equal(failure is null ? whole : [], output.ToArray());
            stopped += failure is null ? 0 : 1;
        }

        Assert.True(stopped > 0, "No encode was cancelled.");
    }

    private static TheoryData<string> Cases(string kind, Func<string, bool> selected) =>
        [
            .. Rows("cases")
                .Where(row => row.GetProperty("kind").GetString() == kind)
                .Select(row => row.GetProperty("id").GetString()!)
                .Where(selected),
        ];

    private static TheoryData<string> Conformance(Func<int?, bool> selected) =>
        [
            .. Rows("recompressed")
                .Where(row =>
                    selected(row.GetProperty("bytes") is { ValueKind: JsonValueKind.Number } size ? size.GetInt32() : null)
                )
                .Select(row => row.GetProperty("file").GetString()!),
        ];

    private static int Effort(string id) => JxlEncodeCorpus.Case(id).GetProperty("effort").GetInt32();

    private static byte[] ProfileOf(string id) => JxlEncodeCorpus.Profile(id)!;

    private static string JpegPath(string name) => VerificationAssets.Path($"conformance/jpeg/cases/{name}");

    private static byte[] Encode(PixelBuffer picture, int effort, ImageMetadata? metadata = null) =>
        EncodeFile(
            [new EncodeFrame(picture)],
            new JpegXlEncoderOptions
            {
                Lossless = true,
                Effort = effort,
                Metadata = metadata,
            }
        );

    private static byte[]? Recompress(byte[] jpeg, int effort = 7)
    {
        using var output = new MemoryStream();
        using IByteSource source = ByteSource.FromMemory(jpeg);
        var options = new JpegXlEncoderOptions { Effort = effort };
        return Codec.TryRecompressJpeg(source, output, options, DecodeLimits.Default, CancellationToken.None)
            ? output.ToArray()
            : null;
    }

    private static byte[] Reconstruct(byte[] file)
    {
        using var output = new MemoryStream();
        using IByteSource source = ByteSource.FromMemory(file);
        Assert.True(Codec.TryReconstructJpeg(source, output, DecodeLimits.Default, CancellationToken.None));
        return output.ToArray();
    }

    private static void AssertGivesBack(PixelBuffer source, byte[] file)
    {
        using PixelBuffer decoded = Decode(file);
        Assert.Equal((source.Width, source.Height), (decoded.Width, decoded.Height));
        Assert.True(Samples(source).AsSpan().SequenceEqual(Samples(decoded)), "The decoded samples are not the source's.");
    }

    private static byte[] Pam(PixelBuffer picture)
    {
        bool wide = picture.Format.SampleType == SampleType.UInt16;
        int channels = picture.Format.BytesPerPixel(0) / (wide ? 2 : 1);
        string kind = channels switch
        {
            1 => "GRAYSCALE",
            2 => "GRAYSCALE_ALPHA",
            3 => "RGB",
            _ => "RGB_ALPHA",
        };
        byte[] header = System.Text.Encoding.ASCII.GetBytes(
            $"P7\nWIDTH {picture.Width}\nHEIGHT {picture.Height}\nDEPTH {channels}\nMAXVAL {(wide ? 65535 : 255)}\nTUPLTYPE {kind}\nENDHDR\n"
        );
        ushort[] samples = Samples(picture);
        return wide
            ? [.. header, .. samples.SelectMany(sample => new[] { (byte)(sample >> 8), (byte)sample })]
            : [.. header, .. samples.Select(sample => (byte)sample)];
    }

    private static byte[] Codestream(byte[] file) =>
        [
            .. Boxes(file)
                .Where(box => box.Type is Jxlc or Jxlp)
                .SelectMany(box => box.Type == Jxlp ? box.Payload.Skip(4) : box.Payload),
        ];

    // Cancels its token a while after it was started, on a thread of its own: a timer's callback waits for one of the pool,
    // which the tests keep busy.
    private sealed class LateCancellation : IDisposable
    {
        private readonly CancellationTokenSource _source = new();
        private Thread? _thread;

        public CancellationToken Token => _source.Token;

        public void Start(TimeSpan delay)
        {
            _thread = new Thread(() =>
            {
                Thread.Sleep(delay);
                _source.Cancel();
            });
            _thread.Start();
        }

        public void Dispose()
        {
            _thread?.Join();
            _source.Dispose();
        }
    }

    // The row length 0 of one stream, whose reader is noticed at its given search.
    private sealed class WatchedWidths(int search, Action noticed) : IReadOnlyList<int>
    {
        private int _searches;

        public int Count => 1;

        public int this[int index]
        {
            get
            {
                if (++_searches == search)
                {
                    noticed();
                }

                return 0;
            }
        }

        public IEnumerator<int> GetEnumerator() => throw new NotSupportedException();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // Ends before its length, as a file does that was cut while it was read.
    private sealed class ShortSource(byte[] bytes, long length) : IByteSource
    {
        public long Length => length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            var rest = bytes.AsSpan((int)Math.Min(offset, bytes.Length));
            int count = Math.Min(destination.Length, rest.Length);
            rest[..count].CopyTo(destination);
            return count;
        }

        public void Dispose() { }
    }

    // Cancels at its first read.
    private sealed class CancellingSource(byte[] bytes, CancellationTokenSource cancellation) : IByteSource
    {
        public long Length => bytes.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            cancellation.Cancel();
            int count = (int)Math.Min(destination.Length, bytes.Length - offset);
            bytes.AsSpan((int)offset, count).CopyTo(destination);
            return count;
        }

        public void Dispose() { }
    }
}

// The bytes a whole encode holds at its peak, the finished sections included.
[Trait("Category", "Corpus")]
[Trait("Category", "EncodeMemory")]
[Collection(JxlMemoryGroup.Name)]
public sealed class JxlLosslessMemoryTests
{
    [Theory]
    [InlineData(2048, 40)]
    [InlineData(3072, 4)]
    public void An_encode_stays_within_its_bytes_per_pixel(int width, int bytesPerPixel)
    {
        using PixelBuffer picture = JxlEncodeCorpus.Mosaic(width);
        long pixels = (long)picture.Width * picture.Height;
        using var output = new CountingStream();
        long peak = LiveBytesMeter.PeakOf(
            pixels * bytesPerPixel,
            () =>
                new JpegXlCodec().Encode(
                    [new EncodeFrame(picture)],
                    output,
                    new JpegXlEncoderOptions { Lossless = true },
                    default
                )
        );

        TestContext.Current.SendDiagnosticMessage(
            $"{width}: {(double)peak / pixels:F1} bytes per pixel, {(double)output.Position / pixels:F2} of them written"
        );
        Assert.InRange(peak, 1, pixels * bytesPerPixel);
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class JxlMemoryGroup
{
    public const string Name = "JPEG XL encode memory";
}

using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.LibRaw;
using Darkraise.IO;

namespace Darkraise.Tests.Imaging.Formats.Raw.LibRaw;

public class CrxDecoderTests
{
    // LibRaw's own decoder goes wrong at the lower edge of a wavelet tile with another one below, which no camera writes.
    [Theory]
    [InlineData(0, 142, 92, 48, 48)]
    [InlineData(1, 92, 100, 92, 100)]
    [InlineData(1, 94, 142, 48, 48)]
    [InlineData(2, 142, 174, 48, 64)]
    [InlineData(3, 174, 210, 64, 80)]
    [InlineData(3, 94, 210, 94, 80)]
    [InlineData(3, 210, 94, 80, 94)]
    public void Tiles_join_without_a_trace(int levels, int width, int height, int tileWidth, int tileHeight)
    {
        (CrxFile file, byte[] bytes) = CrxWriter.Write(width, height, tileWidth, tileHeight, levels, Picture);

        using RawFrame frame = file.Decode(ByteSource.FromMemory(bytes), 3);

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
                Assert.True(Picture(x, y) == frame.Row(y)[x], $"Column {x} of row {y} differs.");
        }
    }

    [Fact]
    public void A_band_may_change_its_quantizer_on_every_line()
    {
        (CrxFile file, byte[] bytes) = CrxWriter.Write(96, 92, 96, 92, 1, Coarse, changesQuantizer: true);

        using RawFrame frame = file.Decode(ByteSource.FromMemory(bytes), 1);

        for (int y = 0; y < frame.Height; y++)
        {
            for (int x = 0; x < frame.Width; x++)
                Assert.True(Coarse(x, y) == frame.Row(y)[x], $"Column {x} of row {y} differs.");
        }
    }

    [Theory]
    [InlineData(4, 0x03, "CRX of version 0x300 is not supported.")]
    [InlineData(24, 15, "CRX of 4 planes of 15 bits, mosaic 0 and encoding 0 is not supported.")]
    [InlineData(24, 8, "CRX of 4 planes of 8 bits, mosaic 0 and encoding 0 is not supported.")]
    [InlineData(25, 0x44, "CRX of 4 planes of 14 bits, mosaic 4 and encoding 0 is not supported.")]
    [InlineData(25, 0x30, "CRX of 3 planes of 14 bits, mosaic 0 and encoding 0 is not supported.")]
    [InlineData(26, 0x21, "CRX of encoding 2 is not supported.")]
    [InlineData(26, 0x04, "CRX of 4 wavelet levels is not supported.")]
    public void A_form_no_camera_writes_is_refused_by_name(int place, byte value, string message)
    {
        (CrxFile file, byte[] bytes) = Small();
        file.Header[place] = value;

        var refusal = Assert.Throws<UnsupportedFormatException>(() => file.Decode(ByteSource.FromMemory(bytes), 1));

        Assert.Equal(message, refusal.Message);
    }

    [Theory]
    [InlineData(60_000, 60_000, 60_000, 60_000)] // Not the frame's size.
    [InlineData(96, 92, 20, 92)]
    [InlineData(96, 92, 90, 92)]
    [InlineData(96, 92, 98, 92)]
    [InlineData(96, 92, 96, 45)]
    [InlineData(96, 92, 0, 0)]
    public void Impossible_sizes_are_refused_before_anything_is_allocated(int width, int height, int tileWidth, int tileHeight)
    {
        (CrxFile file, byte[] bytes) = Small();
        int[] numbers = [width, height, tileWidth, tileHeight];
        for (int i = 0; i < numbers.Length; i++)
            BinaryPrimitives.WriteInt32BigEndian(file.Header.AsSpan(8 + 4 * i), numbers[i]);
        using RawFrame frame = CrxFile.Frame(96, 92);

        long asked = 0;
        CodecBuffers.AcquiredForTests = size => asked += size;
        try
        {
            Assert.Throws<MalformedFileException>(() =>
                LaterDecoders.Crx(ByteSource.FromMemory(bytes), file.Stream, file.Header, frame, Context(8))
            );
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }

        // At most the stream's table.
        Assert.InRange(asked, 0, bytes.Length);
    }

    [Fact]
    public void Tiles_without_end_are_over_the_limit()
    {
        (CrxFile file, byte[] bytes) = Small();
        int[] numbers = [4400, 4400, 44, 44];
        for (int i = 0; i < numbers.Length; i++)
            BinaryPrimitives.WriteInt32BigEndian(file.Header.AsSpan(8 + 4 * i), numbers[i]);

        Assert.Throws<ImageLimitExceededException>(() => file.Decode(ByteSource.FromMemory(bytes), 1));
    }

    [Fact]
    public void A_decode_stops_when_it_is_cancelled()
    {
        (CrxFile file, byte[] bytes) = Small();

        Assert.Throws<OperationCanceledException>(() =>
            file.Decode(ByteSource.FromMemory(bytes), 2, cancellationToken: new CancellationToken(canceled: true))
        );
    }

    // The planes take several windows of the file each, so a decode that went on would read more.
    [Fact]
    public void A_plane_is_left_when_the_decode_is_cancelled()
    {
        (CrxFile file, byte[] bytes) = CrxWriter.Write(512, 512, 512, 512, 0, Picture);
        using var cancellation = new CancellationTokenSource();
        using var source = new CancellingSource(ByteSource.FromMemory(bytes), cancellation);

        Assert.Throws<OperationCanceledException>(() => file.Decode(source, 1, cancellationToken: cancellation.Token));

        Assert.Equal(0, source.ReadsAfter);
    }

    [Fact]
    public void A_stream_over_the_input_limit_is_refused()
    {
        (CrxFile file, byte[] bytes) = Small();
        DecodeLimits limits = DecodeLimits.Default with { MaxInputBytes = bytes.Length };

        file.Decode(ByteSource.FromMemory(bytes), 1, limits: limits).Dispose();

        limits = limits with { MaxInputBytes = bytes.Length - 1 };
        Assert.Throws<ImageLimitExceededException>(() => file.Decode(ByteSource.FromMemory(bytes), 1, limits: limits));
    }

    // Every band of every tile states the first one's place and all the bytes there are.
    [Fact]
    public void Bands_that_share_their_bytes_are_damaged()
    {
        (CrxFile file, byte[] bytes) = CrxWriter.Write(96, 96, 48, 48, 0, Picture);
        int table = BinaryPrimitives.ReadInt32BigEndian(file.Header.AsSpan(28));
        for (int entry = 0; entry < table; entry += 12)
        {
            bool isBand = bytes[entry + 1] == 3;
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(entry + 4), isBand ? bytes.Length - table : 0);
        }

        var refusal = Assert.Throws<MalformedFileException>(() => file.Decode(ByteSource.FromMemory(bytes), 1));

        Assert.Equal($"The parts of a CRX stream take more than its {bytes.Length - table} bytes.", refusal.Message);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void A_stream_cut_anywhere_fails_with_a_format_exception(int workers)
    {
        (CrxFile file, byte[] bytes) = Small();
        for (int part = 0; part < 8; part++)
        {
            int length = bytes.Length * part / 8;
            CrxFile cut = file with { Stream = file.Stream with { Length = length } };

            Assert.Throws<MalformedFileException>(() => cut.Decode(ByteSource.FromMemory(bytes), workers));
            Assert.Throws<MalformedFileException>(() => file.Decode(ByteSource.FromMemory(bytes.AsMemory(0, length)), workers));
        }
    }

    // The band states its bytes; they end before its lines do.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, 2)]
    [InlineData(2, 1)]
    [InlineData(2, 300)]
    public void A_band_without_enough_bytes_is_damaged(int levels, int missing)
    {
        (CrxFile file, byte[] bytes) = CrxWriter.Write(96, 92, 96, 92, levels, Picture);
        int lastBandOfFirstPlane = 12 + 12 + 3 * levels * 12;
        bytes[lastBandOfFirstPlane + 10] |= (byte)(missing >> 8);
        bytes[lastBandOfFirstPlane + 11] |= (byte)missing;

        Assert.Throws<MalformedFileException>(() => file.Decode(ByteSource.FromMemory(bytes), 1));
    }

    [Fact]
    public void A_quantizer_of_a_band_below_zero_is_damaged()
    {
        (CrxFile file, byte[] bytes) = CrxWriter.Write(96, 92, 96, 92, 1, Coarse, changesQuantizer: true);
        int firstBand = BinaryPrimitives.ReadInt32BigEndian(file.Header.AsSpan(28));
        // Nine zeros and a one: 5 less than the 4 before it.
        (bytes[firstBand], bytes[firstBand + 1]) = (0x00, 0x40);

        var refusal = Assert.Throws<MalformedFileException>(() => file.Decode(ByteSource.FromMemory(bytes), 1));

        Assert.Equal("The quantiser of a CRX band leaves its range.", refusal.Message);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(2, false)]
    [InlineData(1, true)]
    public void Damaged_bytes_fail_only_with_a_format_exception(int levels, bool changesQuantizer)
    {
        (CrxFile file, byte[] bytes) = CrxWriter.Write(
            96,
            92,
            48,
            48,
            levels,
            changesQuantizer ? Coarse : Picture,
            changesQuantizer
        );
        int table = BinaryPrimitives.ReadInt32BigEndian(file.Header.AsSpan(28));
        var random = new Random(levels);
        int failures = 0;
        for (int round = 0; round < 200; round++)
        {
            byte[] damaged = [.. bytes];
            byte[] header = [.. file.Header];
            for (int i = 0; i <= round % 4; i++)
            {
                byte[] target = i == 3 ? header : damaged;
                int end = round % 2 == 0 ? Math.Min(table, target.Length) : target.Length;
                target[random.Next(end)] = (byte)random.Next(256);
            }

            // Sizes stay the frame's, or most rounds would end at the first check.
            file.Header.AsSpan(8, 8).CopyTo(header.AsSpan(8));
            try
            {
                (file with { Header = header }).Decode(ByteSource.FromMemory(damaged), 1).Dispose();
            }
            catch (FileFormatException)
            {
                failures++;
            }
        }

        Assert.InRange(failures, 50, 200);
    }

    private static (CrxFile File, byte[] Bytes) Small() => CrxWriter.Write(96, 92, 96, 92, 2, Picture);

    private static RawDecodeContext Context(int workers) => new(DecodeLimits.Default, workers, default);

    // What the coarser quantisers of a band leave whole.
    private static int Coarse(int x, int y) => Picture(x, y) & ~0xFF;

    // Noise, a slope, a flat part for the runs, and jumps over the whole range for the escaped codes.
    private static int Picture(int x, int y)
    {
        if ((x / 16 + y / 24) % 5 == 0)
            return 8192;
        if ((x * 7 + y * 13) % 97 == 0)
            return (x & 1) * 16383;

        uint noise = (uint)(x * 73856093 ^ y * 19349663) * 2654435761;
        return 2000 + 40 * x + 11 * y + (int)(noise >> 27);
    }
}

using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Panasonic;
using Darkraise.IO;
using Darkraise.IO.Containers;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Tests.Imaging.Formats.Raw.LibRaw;

// Streams and tables no camera writes, which a decoder must refuse, and one small picture worked out by hand.
public class LaterDecodersFormTests
{
    private const int Width = 768;
    private const int Rows = 6;
    private static readonly RawMosaic s_bayer = new(2, 2, [0, 1, 1, 2]);

    // The codes of a Phase One's sizes: one less than before, as before, one more, and nine; and four samples of 14 bits.
    private const string Less = "01";
    private const string Same = "10";
    private const string More = "11";
    private const string Nine = "0000000";
    private const string FourWhole = "00000000000000000000000000000000000000000000000000000000";

    [Fact]
    public void A_compressed_RAF_of_one_stripe_is_read()
    {
        using RawFrame frame = CameraStream.Frame(Width, Rows);

        Assert.Null(Record.Exception(() => ReadRaf(Raf(), frame)));
    }

    [Theory]
    [InlineData(0, 0x4A, "signature")]
    [InlineData(2, 2, "neither lossless nor lossy")]
    [InlineData(3, 7, "unknown sensor")]
    [InlineData(4, 13, "unknown depth")]
    [InlineData(6, 12, "more rows than groups")]
    [InlineData(10, 24, "a width past the stripes")]
    [InlineData(11, 2, "a narrower stripe")]
    [InlineData(13, 2, "more stripes than the width has")]
    [InlineData(13, 0, "no stripe")]
    [InlineData(15, 2, "more groups than rows")]
    [InlineData(16, 0, "a stripe of no bytes", 4)]
    public void A_compressed_RAF_with_another_header_is_refused(int at, byte value, string what, int count = 1)
    {
        byte[] stream = Raf();
        stream.AsSpan(at, count).Fill(value);
        using RawFrame frame = CameraStream.Frame(Width, Rows);

        Assert.True(Record.Exception(() => ReadRaf(stream, frame)) is MalformedFileException, what);
    }

    [Fact]
    public void A_compressed_RAF_of_another_size_than_its_frame_is_refused()
    {
        using RawFrame frame = CameraStream.Frame(Width, Rows * 2);

        Assert.Throws<MalformedFileException>(() => ReadRaf(Raf(), frame));
    }

    // Columns or rows nobody writes would show what the rented frame held before.
    [Theory]
    [InlineData(1, 1536, 6)]
    [InlineData(2, 768, 6)]
    [InlineData(1, 768, 12)]
    public void A_compressed_RAF_whose_stripes_do_not_make_up_its_size_is_refused(byte stripes, int width, int height)
    {
        byte[] stream = Raf();
        BinaryPrimitives.WriteUInt16BigEndian(stream.AsSpan(5), (ushort)height);
        BinaryPrimitives.WriteUInt16BigEndian(stream.AsSpan(7), (ushort)(stripes * Width));
        BinaryPrimitives.WriteUInt16BigEndian(stream.AsSpan(9), (ushort)width);
        stream[13] = stripes;
        BinaryPrimitives.WriteUInt32BigEndian(stream.AsSpan(16), 8192);
        BinaryPrimitives.WriteUInt32BigEndian(stream.AsSpan(20), 8192);
        using RawFrame frame = CameraStream.Frame(width, height);

        Assert.Throws<MalformedFileException>(() => ReadRaf(stream, frame));
    }

    // 35 zeros and a one, then the level less one in 12 bits: there are 4096 levels, from 0 on.
    [Theory]
    [InlineData(0xFE, false)]
    [InlineData(0xFF, true)]
    public void A_level_of_a_compressed_RAF_past_the_last_one_is_refused(byte end, bool isRefused)
    {
        byte[] stream = Raf([0, 0, 0, 0, 0x1F, end]);
        using RawFrame frame = CameraStream.Frame(Width, Rows);

        AssertFailure(isRefused, Record.Exception(() => ReadRaf(stream, frame)));
    }

    // The level after them, 4095, is one of the 4096.
    [Fact]
    public void More_zeros_than_a_code_of_a_compressed_RAF_has_are_refused()
    {
        byte[] stream = Raf([.. new byte[4096], 0xFF, 0xF7]);
        using RawFrame frame = CameraStream.Frame(Width, Rows);

        Assert.Throws<MalformedFileException>(() => ReadRaf(stream, frame));
    }

    // Each of the six contexts has 768 samples, in 768 bits and 120 low ones, and the last four samples have 47 bits more: 689
    // bytes and 4 bits. The last 12 bits are zeros, like those a decoder reads after the end.
    [Theory]
    [InlineData(690, false)]
    [InlineData(689, true)]
    [InlineData(688, true)]
    public void A_compressed_RAF_stripe_that_ends_before_its_samples_do_is_refused(int length, bool isRefused)
    {
        byte[] stream = Raf(PlainSamples());
        BinaryPrimitives.WriteUInt32BigEndian(stream.AsSpan(16), (uint)length);
        using RawFrame frame = CameraStream.Frame(Width, Rows);

        Exception? failure = Record.Exception(() => ReadRaf(stream, frame));

        AssertFailure(isRefused, failure);
        if (!isRefused)
        {
            ushort[] zeros = new ushort[Width];
            AssertRows(frame, zeros, zeros, zeros, zeros, zeros, [.. new ushort[762], 4095, 4095, 0, 0, 4095, 4095]);
        }
    }

    // Every sample takes a bit or more, so the stripe is longer than what one read gives.
    [Fact]
    public void A_compressed_RAF_stripe_is_left_when_the_decode_is_cancelled()
    {
        const int Groups = 200;
        byte[] stream = Raf(new byte[192 * 1024], Groups);
        stream.AsSpan(32).Fill(0xFF);
        using RawFrame frame = CameraStream.Frame(Width, Groups * Rows);
        using var cancellation = new CancellationTokenSource();
        using var source = new CancellingSource(CameraStream.Source(stream), cancellation);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            LaterDecoders.Fujifilm(
                source,
                new RawStream(0, stream.Length, 12),
                s_bayer,
                frame,
                CameraStream.Context(token: cancellation.Token)
            )
        );

        Assert.Equal(0, source.ReadsAfter);
    }

    // Overlapping strips leave columns nobody writes, which would show what the rented frame held before.
    [Theory]
    [InlineData(0x45, 6, 0)]
    [InlineData(0x47, 2, 2)]
    [InlineData(0x47, 2, 0)]
    [InlineData(0x48, 2, 22)]
    [InlineData(0x40, 0, 0)]
    public void Panasonic_strips_that_do_not_make_up_the_picture_are_refused(int tag, int at, ushort value)
    {
        byte[] file = Whole("panasonic-dc-s5m2");
        using IByteSource source = ByteSource.FromMemory(file);
        TiffIfd directory = VendorTiff.Open(source, 0, CameraStream.Context()).Directories[0];
        int table = (int)directory.Find((ushort)tag)!.Value.ValueOrOffset;
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(table + at), value);

        Assert.Throws<MalformedFileException>(() => new PanasonicRw2Reader().ReadFrame(source, CameraStream.Context()));
    }

    // The only code is a zero bit, for no difference, so a strip of 24 rows takes three bytes a column. Zeros follow its end.
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void A_Panasonic_strip_that_ends_before_its_samples_do_is_refused(int missing, bool isRefused)
    {
        const int Zeros = 0x10000;
        int[] widths = [3136, 2872];
        byte[] file = Whole("panasonic-dc-s5m2");
        using IByteSource source = ByteSource.FromMemory(file);
        TiffIfd directory = VendorTiff.Open(source, 0, CameraStream.Context()).Directories[0];
        Write(0x40, 0, 1);
        Write(0x40, 2, 1);
        for (int i = 0; i < widths.Length; i++)
        {
            Write(0x44, 2 + i * 4, Zeros * (i + 1));
            Write(0x46, 2 + i * 4, (widths[i] * 3 - missing) * 8);
        }

        Exception? failure = Record.Exception(() =>
        {
            using RawFrame frame = new PanasonicRw2Reader().ReadFrame(source, CameraStream.Context());
            AssertRows(frame, [.. Enumerable.Repeat(new ushort[6008], 24)]);
        });

        AssertFailure(isRefused, failure);

        void Write(ushort tag, int at, int value) =>
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan((int)directory.Find(tag)!.Value.ValueOrOffset + at), value);
    }

    [Theory]
    [InlineData(5, 14, 10, typeof(MalformedFileException))]
    [InlineData(6, 14, 14, typeof(MalformedFileException))]
    [InlineData(6, 12, 11, typeof(MalformedFileException))]
    [InlineData(7, 12, 9, typeof(MalformedFileException))]
    [InlineData(7, 13, 9, typeof(UnsupportedFormatException))]
    public void Panasonic_rows_of_no_whole_blocks_or_of_another_depth_are_refused(int format, int bits, int width, Type failure)
    {
        using IByteSource source = CameraStream.Source(new byte[0x8000]);
        using RawFrame frame = CameraStream.Frame(width, 1);
        VendorTiff tiff = Tiff();

        Assert.IsType(
            failure,
            Record.Exception(() =>
                LaterDecoders.Panasonic(
                    source,
                    new RawStream(0, source.Length, bits),
                    format,
                    tiff.Reader,
                    tiff.Directories[0],
                    frame,
                    CameraStream.Context()
                )
            )
        );
    }

    // White of 2549, black of 0, and chromas of 2048, which are none. The camera's curve ends at 16287.
    [Fact]
    public void A_Nikon_small_raws_grey_pixels_have_three_equal_samples()
    {
        using IByteSource source = CameraStream.Source([0xF5, 0x09, 0x00, 0x00, 0x08, 0x80]);
        using RawFrame frame = Small(2);

        LaterDecoders.NikonSmall(source, new RawStream(0, source.Length, 12), frame, CameraStream.Context());

        Assert.Equal<ushort>([16287, 16287, 16287, 0, 0, 0], frame.Row(0).ToArray());
    }

    // The rows that follow the read in which the token is cancelled are not decoded: none of a band read at once, and the first
    // one of a Phase One's, which are read one by one.
    [Theory]
    [InlineData("Nikon", 0)]
    [InlineData("Panasonic", 0)]
    [InlineData("Phase One", 1)]
    public void Rows_are_not_decoded_once_the_decode_is_cancelled(string maker, int decoded)
    {
        const ushort Untouched = 0x7777;
        const int Rows = 16;
        VendorTiff tiff = Tiff();
        using RawFrame frame = maker switch
        {
            "Nikon" => Small(1368),
            "Panasonic" => CameraStream.Frame(352, Rows),
            _ => CameraStream.Frame(1368, Rows),
        };
        for (int y = 0; y < frame.Height; y++)
            frame.Row(y).Fill(Untouched);
        using var cancellation = new CancellationTokenSource();
        using var source = new CancellingSource(CameraStream.Source(new byte[0x8000]), cancellation);
        var stream = new RawStream(0, source.Length, 14);
        RawDecodeContext context = CameraStream.Context(token: cancellation.Token);

        Assert.ThrowsAny<OperationCanceledException>(() =>
        {
            if (maker == "Nikon")
                LaterDecoders.NikonSmall(source, stream, frame, context);
            else if (maker == "Panasonic")
                LaterDecoders.Panasonic(source, stream, 6, tiff.Reader, tiff.Directories[0], frame, context);
            else
                LaterDecoders.PhaseOneSv2(source, stream, 0, frame, context);
        });

        for (int y = decoded; y < frame.Height; y++)
            Assert.Equal(-1, frame.Row(y).IndexOfAnyExcept(Untouched));
    }

    [Fact]
    public void A_Nikon_small_raw_of_half_a_pair_or_too_few_bytes_is_refused()
    {
        using IByteSource source = CameraStream.Source(new byte[9]);
        var stream = new RawStream(0, source.Length, 12);
        using RawFrame half = Small(3);
        using RawFrame large = Small(4);

        Assert.Throws<MalformedFileException>(() => LaterDecoders.NikonSmall(source, stream, half, CameraStream.Context()));
        Assert.Throws<MalformedFileException>(() => LaterDecoders.NikonSmall(source, stream, large, CameraStream.Context()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(40)]
    [InlineData(uint.MaxValue)]
    public void A_Phase_One_row_outside_the_samples_or_cut_short_is_refused(uint start)
    {
        // The table of the rows' starts, then 40 bytes of samples: too few for 64 columns of one bit or more.
        byte[] file = new byte[44];
        BinaryPrimitives.WriteUInt32LittleEndian(file, start);
        using IByteSource source = CameraStream.Source(file);
        using RawFrame frame = CameraStream.Frame(256, 1);

        Assert.Throws<MalformedFileException>(() =>
            LaterDecoders.PhaseOneSv2(source, new RawStream(4, 40, 16), 0, frame, CameraStream.Context())
        );
    }

    // The size of the differences changes by one from eight columns to the next, for the even and the odd ones, and is 0 to 9; 9
    // stands for whole samples. After the two codes of a size a one says that the differences have no more bits.
    [Theory]
    [InlineData(8, Same + Same + "1", false)]
    [InlineData(8, Less + Same + "1", true)]
    [InlineData(8, Same + Less + "1", true)]
    [InlineData(16, Nine + Same + "1" + FourWhole + Same + Same + "1", false)]
    [InlineData(16, Nine + Same + "1" + FourWhole + More + Same + "1", true)]
    [InlineData(16, Same + Nine + "1" + FourWhole + Same + More + "1", true)]
    public void A_Phase_One_difference_of_no_possible_size_is_refused(int width, string samples, bool isRefused)
    {
        const int Bytes = 64;
        string bits = (new string('0', 16) + samples).PadRight(Bytes * 8, '0');
        byte[] file = new byte[sizeof(uint) + Bytes];
        for (int i = 0; i < Bytes; i += sizeof(uint))
        {
            BinaryPrimitives.WriteUInt32LittleEndian(
                file.AsSpan(sizeof(uint) + i),
                Convert.ToUInt32(bits.Substring(i * 8, 32), 2)
            );
        }

        using IByteSource source = CameraStream.Source(file);
        using RawFrame frame = CameraStream.Frame(width, 1);

        Exception? failure = Record.Exception(() =>
            LaterDecoders.PhaseOneSv2(source, new RawStream(sizeof(uint), Bytes, 16), 0, frame, CameraStream.Context())
        );

        AssertFailure(isRefused, failure);
        if (!isRefused)
            Assert.Equal(new ushort[width], frame.Row(0).ToArray());
    }

    // 32 samples of 17 bits each.
    [Theory]
    [InlineData(68, false)]
    [InlineData(67, true)]
    public void Olympus_samples_that_end_before_the_picture_does_are_refused(int length, bool isRefused)
    {
        using RawFrame frame = CameraStream.Frame(16, 2);

        Exception? failure = Record.Exception(() => ReadOlympus(new int[32], frame, length));

        AssertFailure(isRefused, failure);
        if (!isRefused)
            AssertRows(frame, new ushort[16], new ushort[16]);
    }

    // The fifth sample of the third row has -2147483648 before it, 1 above and 0 above that one before. Its slope has no
    // absolute value in 32 bits and counts as flat, as in LibRaw: the sample is the mean, -1073741824, whose low half is 0.
    [Fact]
    public void An_Olympus_sample_beside_the_smallest_number_is_read()
    {
        using RawFrame frame = CameraStream.Frame(5, 3);

        ReadOlympus([0, 0, 0, 0, 1, 0, 0, 0, 0, 0, -32768, 0, -2147450880, 0, 0], frame);

        AssertRows(frame, [0, 0, 0, 0, 1], [0, 0, 0, 0, 0], [32768, 0, 0, 0, 0]);
    }

    // Differences from the predicted samples, each a sign, a one after the zeros its bits past the lowest 15 count, and those 15.
    private static void ReadOlympus(int[] differences, RawFrame frame, int? length = null)
    {
        (ushort Tag, ushort Value)[] numbers = [(0x646, 65535), (0x649, 15), (0x651, 15), (0x652, 65535), (0x653, 1)];
        const int EntryBytes = 12;
        byte[] note = new byte[2 + numbers.Length * EntryBytes];
        note[0] = (byte)numbers.Length;
        for (int i = 0; i < numbers.Length; i++)
        {
            Span<byte> entry = note.AsSpan(2 + i * EntryBytes);
            BinaryPrimitives.WriteUInt16LittleEndian(entry, numbers[i].Tag);
            entry[2] = 3;
            entry[4] = 1;
            BinaryPrimitives.WriteUInt16LittleEndian(entry[8..], numbers[i].Value);
        }

        byte[] head = [1, 0, 0];
        byte[] samples = Packed(
            string.Concat(
                differences.Select(difference =>
                {
                    int code = difference < 0 ? ~difference : difference;
                    string low = Convert.ToString(code & 0x7FFF, 2).PadLeft(15, '0');
                    return (difference < 0 ? "1" : "0") + new string('0', code >> 15) + "1" + low;
                })
            )
        );
        using IByteSource tags = CameraStream.Source(note);
        using IByteSource source = CameraStream.Source([.. head, .. samples]);
        LaterDecoders.Olympus14(
            source,
            new RawStream(0, head.Length + (length ?? samples.Length), 14),
            MakerNote.Open(tags, 0, note.Length, 0, true, "Olympus", CameraStream.Context())!,
            frame,
            CameraStream.Context()
        );
    }

    // The highest bit of each byte first, and zeros up to a whole byte.
    private static byte[] Packed(string bits)
    {
        byte[] bytes = new byte[(bits.Length + 7) / 8];
        for (int i = 0; i < bits.Length; i++)
            bytes[i / 8] |= (byte)((bits[i] - '0') << (7 - i % 8));
        return bytes;
    }

    private static void AssertFailure(bool isRefused, Exception? failure) =>
        Assert.Equal(isRefused ? typeof(MalformedFileException) : null, failure?.GetType());

    private static void AssertRows(RawFrame frame, params ushort[][] rows)
    {
        for (int y = 0; y < rows.Length; y++)
            Assert.Equal(rows[y], frame.Row(y).ToArray());
    }

    // A stripe of zeros: for each a one and the low bits of its context, whose sum stays 64. The last four are one level below,
    // which wraps to 4095, as escapes: 35 zeros, a one and the level less one in 12 bits.
    private static byte[] PlainSamples()
    {
        const int Columns = Width / 2;
        const int Lead = 8;
        int left = Width * Rows;
        var bits = new StringBuilder();
        int[] counts = [1, 1, 1, 1, 1, 1];
        for (int pass = 0; pass < 6; pass++)
        {
            int odd = 1;
            for (int even = 0; odd < Columns; )
            {
                if (even < Columns)
                {
                    WritePair(pass % 3);
                    even += 2;
                }

                if (even > Lead)
                {
                    WritePair(3 + pass % 3);
                    odd += 2;
                }
            }
        }

        return Packed(bits.ToString());

        void WritePair(int context)
        {
            for (int line = 0; line < 2; line++)
            {
                bool isEscape = left-- <= 4;
                int lowBits = counts[context] < 64 ? 6 - BitOperations.Log2((uint)counts[context]++) : 0;
                bits.Append('0', isEscape ? 35 : 0).Append('1').Append('0', isEscape ? 12 : lowBits);
            }
        }
    }

    private static void ReadRaf(byte[] stream, RawFrame frame)
    {
        using IByteSource source = CameraStream.Source(stream);
        LaterDecoders.Fujifilm(source, new RawStream(0, stream.Length, 12), s_bayer, frame, CameraStream.Context());
    }

    // Lossless samples of 12 bits in one stripe, whose bits are ones after `start`: codes without a zero.
    private static byte[] Raf(byte[]? start = null, int groups = 1)
    {
        const int Head = 32;
        byte[] stream = new byte[Head + Math.Max(start?.Length ?? 0, 16 * 1024)];
        stream.AsSpan(Head).Fill(0xFF);
        start?.CopyTo(stream, Head);
        BinaryPrimitives.WriteUInt16BigEndian(stream, 0x4953);
        stream[2] = 1;
        stream[4] = 12;
        BinaryPrimitives.WriteUInt16BigEndian(stream.AsSpan(5), (ushort)(groups * Rows));
        BinaryPrimitives.WriteUInt16BigEndian(stream.AsSpan(7), Width);
        BinaryPrimitives.WriteUInt16BigEndian(stream.AsSpan(9), Width);
        BinaryPrimitives.WriteUInt16BigEndian(stream.AsSpan(11), Width);
        stream[13] = 1;
        BinaryPrimitives.WriteUInt16BigEndian(stream.AsSpan(14), (ushort)groups);
        BinaryPrimitives.WriteUInt32BigEndian(stream.AsSpan(16), (uint)(stream.Length - Head));
        return stream;
    }

    private static RawFrame Small(int width)
    {
        using RawFrame one = CameraStream.Frame(width, 1);
        return RawFrame.Create(width, 1, 3, false, one.Facts, DecodeLimits.Default);
    }

    private static VendorTiff Tiff()
    {
        using IByteSource source = CameraStream.Source(Whole("panasonic-dc-s5m2"));
        return VendorTiff.Open(source, 0, CameraStream.Context());
    }

    private static byte[] Whole(string id)
    {
        using IByteSource source = VendorCase.Load("libraw").Single(item => item.Id == id).Open();
        byte[] file = new byte[source.Length];
        Assert.Equal(file.Length, source.ReadAt(0, file));
        return file;
    }
}

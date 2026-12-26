using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Legacy;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Codecs.Raw;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.Legacy;

public class MinoltaMrwReaderTests
{
    private const int Width = 4;
    private const int Height = 2;
    private const byte Words = 0x52;
    private const byte Packed = 0x59;

    [Theory]
    [InlineData(Words, "0123 0456 0789 0ABC 0DEF 0001 0002 0003")]
    [InlineData(Packed, "123456 789ABC DEF001 002003")]
    public void The_storage_method_tells_words_from_packed_samples(byte storage, string samples)
    {
        using RawFrame frame = Read(File("DiMAGE 7", Hex(samples), storage));

        Assert.Equal([0x123, 0x456, 0x789, 0xABC], frame.Row(0).ToArray());
        Assert.Equal([0xDEF, 1, 2, 3], frame.Row(1).ToArray());
        Assert.Equal([0, 1, 1, 2], frame.Facts.Mosaic!.Colors);
        Assert.Equal([1, 2, 4, 0], frame.Facts.Color.CamMul);
        Assert.Equal([3965], frame.Facts.Levels.White);
    }

    [Fact]
    public void The_DiMAGE_A200_starts_with_green_and_blue_and_states_its_gains_in_another_order()
    {
        using RawFrame frame = Read(File("DiMAGE A200", new byte[12], Packed));

        Assert.Equal([1, 2, 0, 1], frame.Facts.Mosaic!.Colors);
        Assert.Equal([3, 4, 2, 0], frame.Facts.Color.CamMul);
    }

    // One camera under three names; the table lists one of them, without the letter.
    [Theory]
    [InlineData("DYNAX 7D", "DYNAX 7")]
    [InlineData("MAXXUM 7D", "DYNAX 7")]
    [InlineData("ALPHA-7 DIGITAL", "DYNAX 7")]
    [InlineData("DYNAX 5D", "DYNAX 5")]
    [InlineData("MAXXUM 5D", "DYNAX 5")]
    [InlineData("ALPHA SWEET DIGITAL", "DYNAX 5")]
    [InlineData("ALPHA-5 DIGITAL", "DYNAX 5")]
    public void A_reflex_camera_has_the_same_facts_under_each_of_its_names(string model, string listed)
    {
        using RawFrame frame = Read(File(model, new byte[12], Packed));

        Assert.Equal([4091], frame.Facts.Levels.White);
        Assert.Equal(model, frame.Facts.Color.Model);
        Assert.Equal(VendorFacts.Color("Minolta", listed, []).RgbCam, frame.Facts.Color.RgbCam);
    }

    [Fact]
    public void Another_storage_method_is_refused_by_name()
    {
        var refusal = Assert.Throws<UnsupportedFormatException>(() => Read(File("DiMAGE 7", new byte[12], 0x51)));

        Assert.Contains("method 81", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("PRD")]
    [InlineData("TTW")]
    public void A_file_without_its_size_or_its_camera_is_damaged(string missing)
    {
        byte[] file = File("DiMAGE 7", new byte[12], Packed);
        int at = file.AsSpan().IndexOf("\0"u8.ToArray().Concat(missing.Select(letter => (byte)letter)).ToArray());
        file[at + 1] = (byte)'X';

        Assert.Throws<MalformedFileException>(() => Read(file));
    }

    [Fact]
    public void Blocks_without_end_are_not_followed()
    {
        byte[] file = new byte[1 << 20];
        "\0MRM"u8.CopyTo(file);
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(4), file.Length - 8);

        Assert.Throws<MalformedFileException>(() => Read(file));
    }

    // The first cameras hold the JPEG stream in the maker note, the later ones its place; the first byte is lost in both.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_preview_is_read_without_its_first_byte(bool isInNote)
    {
        byte[] jpeg = RawDecoderPreviewTests.Jpeg(24, 16);
        jpeg[0] = 0;
        using IByteSource source = ByteSource.FromMemory(
            File("DiMAGE 7", new byte[12], Packed, new TiffPreview(jpeg, isInNote).Add)
        );
        using var sink = new BufferSink();

        Assert.True(new RawDecoder().DecodePreview(source, DecodeLimits.Default, new SizeI(100, 100), sink));

        using PixelBuffer preview = sink.TakeBuffer();
        Assert.Equal((24, 16), (preview.Width, preview.Height));
    }

    // The note is a directory whose offsets count from the TIFF structure, and it follows the Exif directory that names it.
    private sealed class TiffPreview(byte[] jpeg, bool isInNote)
    {
        public void Add(TiffTestFile tiff, TiffTestDirectory first)
        {
            const int Undefined = 7;
            const int Long = 4;
            const int NoteBytes = 2 + 2 * 12 + 4;
            TiffTestDirectory exif = tiff.NewDirectory().Bytes(37500, Undefined, new byte[NoteBytes + jpeg.Length]);
            first.Pointer(34665, exif);
            byte[] built = tiff.Build();
            int entry = built.AsSpan().IndexOf((ReadOnlySpan<byte>)[0x92, 0x7C, 0, Undefined]);
            int note = BinaryPrimitives.ReadInt32BigEndian(built.AsSpan(entry + 8));
            byte[] value = new byte[NoteBytes + jpeg.Length];
            value[1] = 2;
            if (isInNote)
            {
                Entry(0, 0x0040, Long, 1, 0);
                Entry(1, 0x0081, Undefined, jpeg.Length, note + NoteBytes);
            }
            else
            {
                Entry(0, 0x0088, Long, 1, note + NoteBytes);
                Entry(1, 0x0089, Long, 1, jpeg.Length);
            }

            jpeg.CopyTo(value, NoteBytes);
            exif.Remove(37500);
            exif.Bytes(37500, Undefined, value);

            void Entry(int index, ushort tag, ushort type, int count, int field)
            {
                Span<byte> at = value.AsSpan(2 + index * 12);
                BinaryPrimitives.WriteUInt16BigEndian(at, tag);
                BinaryPrimitives.WriteUInt16BigEndian(at[2..], type);
                BinaryPrimitives.WriteInt32BigEndian(at[4..], count);
                BinaryPrimitives.WriteInt32BigEndian(at[8..], field);
            }
        }
    }

    private static RawFrame Read(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return new MinoltaMrwReader().ReadFrame(source, Context());
    }

    private static byte[] File(string model, byte[] samples, byte storage, Action<TiffTestFile, TiffTestDirectory>? change = null)
    {
        var tiff = new TiffTestFile(little: false);
        TiffTestDirectory first = tiff.Add(tiff.NewDirectory()).Ascii(271, "Minolta Co., Ltd.").Ascii(272, model);
        change?.Invoke(tiff, first);
        byte[] blocks =
        [
            .. Block("PRD", [.. new byte[8], 0, Height, 0, Width, 0, Height, 0, Width, 12, 12, storage, 0, 0, 0, 0, 1]),
            .. Block("TTW", tiff.Build()),
            .. Block("WBG", Hex("02020202 0001 0002 0003 0004")),
        ];
        byte[] head = [.. "\0MRM"u8, 0, 0, 0, 0];
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), blocks.Length);
        return [.. head, .. blocks, .. samples];
    }

    private static byte[] Block(string name, byte[] value)
    {
        byte[] length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, value.Length);
        return [0, .. name.Select(letter => (byte)letter), .. length, .. value];
    }
}

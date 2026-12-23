using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Compression;
using Darkraise.Imaging.Formats.Raw.Dng;
using Darkraise.IO;

namespace Darkraise.Tests.Imaging.Codecs.Raw.Dng;

public class DngReaderTests
{
    [Fact]
    public void A_frame_has_the_samples_of_the_file()
    {
        ushort[] samples = [.. Enumerable.Range(0, DngTestFile.Width * DngTestFile.Height).Select(i => (ushort)(i * 1000))];
        using RawFrame frame = Frame(
            DngTestFile.Build(raw => raw.Strip([.. samples.SelectMany(sample => (byte[])[(byte)sample, (byte)(sample >> 8)])]))
        );

        Assert.Equal(
            (DngTestFile.Width, DngTestFile.Height, 1, false),
            (frame.Width, frame.Height, frame.Channels, frame.IsFloat)
        );
        for (int y = 0; y < frame.Height; y++)
            Assert.Equal(samples.AsSpan(y * frame.Width, frame.Width), frame.Row(y));
    }

    // The upper 16 bits of these samples are all 0.
    [Fact]
    public void Integers_over_16_bits_keep_the_bits_a_low_white_level_needs()
    {
        uint[] samples = [.. Enumerable.Range(0, DngTestFile.Width * DngTestFile.Height).Select(i => (uint)i * 1000)];
        using RawFrame frame = Frame(
            DngTestFile.Build(raw => raw.Set(258, 3, 32).Long(50717, 47000).Strip([.. samples.SelectMany(BitConverter.GetBytes)]))
        );

        Assert.Equal([47000], frame.Facts.Levels.White);
        for (int y = 0; y < frame.Height; y++)
        {
            Assert.Equal(
                samples.Skip(y * frame.Width).Take(frame.Width).Select(sample => (float)sample),
                frame.FloatRow(y).ToArray()
            );
        }
    }

    // dng_validate reads the same samples from both files. The first strip or tile of each case.
    [Theory]
    [InlineData("lossy-jpeg-gray")]
    [InlineData("lossy-jpeg-rgb-444")]
    [InlineData("jpeg-dct-12")]
    public void A_file_may_state_the_tables_of_its_JPEG_streams_once(string id)
    {
        RawCorpusCase sample = RawCorpusCase.Get(id);
        byte[] whole = File.ReadAllBytes(sample.FilePath);
        RawSegmentLayout layout = DngTestFile.Layout(whole);
        (byte[] tables, byte[] stream) = DngTestFile.SplitTables(whole.AsSpan((int)layout.Offsets[0], (int)layout.ByteCounts[0]));
        int channels = layout.Compression == 34892 && id.Contains("rgb", StringComparison.Ordinal) ? 3 : 1;
        byte[] WithStream(bool withTables) =>
            DngTestFile.Build(raw =>
            {
                raw.Set(256, 4, (ulong)layout.SegmentWidth).Set(257, 4, (ulong)layout.SegmentHeight);
                raw.Set(278, 4, (ulong)layout.SegmentHeight).Set(259, 3, (ulong)layout.Compression);
                raw.Set(258, 3, [.. Enumerable.Repeat((ulong)layout.BitsPerSample, channels)]).Set(277, 3, (ulong)channels);
                raw.Set(262, 3, 34892).Strip(stream);
                if (withTables)
                    raw.Bytes(347, 7, tables);
            });

        using RawFrame expected = Frame(whole);
        using RawFrame shared = Frame(WithStream(withTables: true));

        for (int y = 0; y < shared.Height; y++)
            Assert.Equal(expected.Row(y)[..shared.Row(y).Length], shared.Row(y));
        Assert.Throws<MalformedFileException>(() => Frame(WithStream(withTables: false)));
    }

    // The limits are those of the picture, and its size is read without a look at its tiles.
    [Fact]
    public void A_tile_may_reach_past_the_limits_of_the_picture()
    {
        ushort[] samples = [.. Enumerable.Range(0, 32 * 32).Select(i => (ushort)i)];
        byte[] file = DngTestFile.Build(raw =>
            raw.Remove(278).Long(322, 32).Long(323, 32).Segments([MemoryMarshal.AsBytes<ushort>(samples).ToArray()], tiles: true)
        );
        RawDecodeContext context = RawCorpusCase.Context() with
        {
            Limits = DecodeLimits.Default with
            {
                MaxWidth = DngTestFile.Width,
                MaxHeight = DngTestFile.Height,
                MaxPixels = DngTestFile.Width * DngTestFile.Height,
            },
        };

        using RawFrame frame = new DngReader().ReadFrame(ByteSource.FromMemory(file), context);

        Assert.Equal(new(8, 6), new DngReader().ReadSize(ByteSource.FromMemory(file), context));
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7], frame.Row(0).ToArray());
        Assert.Equal([160, 161, 162, 163, 164, 165, 166, 167], frame.Row(5).ToArray());
    }

    // The colour planes of an opcode of the third list are those of the demosaiced picture.
    [Theory]
    [InlineData("opcode-trim", 1, 0, 0)]
    [InlineData("opcode-trim-linear", 0, 1, 0)]
    [InlineData("opcode3-gain-map-rgb", 0, 0, 1)]
    public void The_corrections_of_each_list_are_handed_on_apart(string id, int stored, int linear, int picture)
    {
        using RawFrame frame = Frame(File.ReadAllBytes(RawCorpusCase.Get(id).FilePath));

        Assert.Equal(
            (stored, linear, picture),
            (frame.Facts.StoredCorrections.Count, frame.Facts.LinearCorrections.Count, frame.Facts.PictureCorrections.Count)
        );
    }

    // Five strips, each the whole stream of a case.
    [Theory]
    [InlineData("lossy-jpeg-gray")]
    [InlineData("jxl-mosaic")]
    public void The_number_of_workers_changes_no_sample_of_a_codec(string id)
    {
        byte[] whole = File.ReadAllBytes(RawCorpusCase.Get(id).FilePath);
        RawSegmentLayout layout = DngTestFile.Layout(whole);
        byte[] stream = whole.AsSpan((int)layout.Offsets[0], (int)layout.ByteCounts[0]).ToArray();
        byte[] file = DngTestFile.Build(raw =>
            raw.Set(256, 4, (ulong)layout.SegmentWidth)
                .Set(257, 4, (ulong)layout.SegmentHeight * 5)
                .Set(278, 4, (ulong)layout.SegmentHeight)
                .Set(258, 3, (ulong)layout.BitsPerSample)
                .Set(259, 3, (ulong)layout.Compression)
                .Segments([stream, stream, stream, stream, stream])
        );

        using RawFrame expected = Frame(whole);
        using RawFrame one = Frame(file);
        using RawFrame eight = Frame(file, workers: 8);

        for (int y = 0; y < one.Height; y++)
        {
            Assert.Equal(expected.Row(y % expected.Height), one.Row(y));
            Assert.Equal(one.Row(y), eight.Row(y));
        }
    }

    [Theory]
    [InlineData("refuse-compression")]
    [InlineData("refuse-mandatory-opcode")]
    public void A_form_no_part_of_the_decoder_takes_is_unsupported(string id) =>
        Assert.Throws<UnsupportedFormatException>(() => Frame(File.ReadAllBytes(RawCorpusCase.Get(id).FilePath)));

    private static RawFrame Frame(byte[] file, int workers = 1) =>
        new DngReader().ReadFrame(ByteSource.FromMemory(file), RawCorpusCase.Context(workers));
}

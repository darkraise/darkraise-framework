using System.Buffers.Binary;
using System.Text.Json;
using System.Text.RegularExpressions;
using Darkraise.AotTests.Modules;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// Identify and ReadInfo against every row of both JPEG XL corpora: the displayed frames, their names and delays, the
// metadata keys djxl reports, the orientation, the size of djxl's oriented reference, the jbrd box and the metadata
// boxes. No pixel is decoded.
[Trait("Category", "Conformance")]
public sealed class JxlIdentifyTests
{
    public static TheoryData<string, string> Rows()
    {
        var rows = new TheoryData<string, string>();
        foreach (var corpus in JxlCorpus.Both)
        {
            foreach (var row in corpus.Cases)
                rows.Add(corpus.Name, JxlCorpus.Id(row));
        }

        return rows;
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void Identify_reports_what_djxl_reports(string corpusName, string id)
    {
        var corpus = JxlCorpus.Load(corpusName);
        var row = corpus.Cases.Single(candidate => JxlCorpus.Id(candidate) == id);
        var file = corpus.Read(row, "input.jxl");
        if (file.Data is null)
            Assert.Skip(file.SkipReason!);

        var codec = new JpegXlCodec();
        using IByteSource source = ByteSource.FromMemory(file.Data);
        ImageInfo info = codec.Identify(source, DecodeLimits.Default, TestContext.Current.CancellationToken);
        JpegXlInfo jxl = codec.ReadInfo(source, DecodeLimits.Default, TestContext.Current.CancellationToken);

        var frames = row.GetProperty("frames").EnumerateArray().ToArray();
        Assert.Equal(frames.Length, info.FrameCount);
        Assert.Equal(frames.Select(frame => frame.GetProperty("name").GetString()), jxl.FrameNames);
        if (frames.Any(frame => frame.TryGetProperty("duration", out _)))
        {
            Assert.NotNull(info.Animation);
            Assert.Equal(frames.Length, info.Animation.FrameDelays.Count);
            for (int i = 0; i < frames.Length; i++)
                Assert.Equal(frames[i].GetProperty("duration").GetDouble(), info.Animation.FrameDelays[i].TotalSeconds, 6);
        }

        // The generator records jxlinfo's num_loops on every animated synthetic row (0 loops forever).
        if (row.TryGetProperty("loops", out var loops))
            Assert.Equal(loops.GetInt32(), Assert.IsType<AnimationInfo>(info.Animation).LoopCount);
        else if (row.GetProperty("set").GetString() == "synthetic")
            Assert.Null(info.Animation);

        var metadata = row.GetProperty("metadata");
        Assert.Equal(metadata.GetProperty("intensity_target").GetDouble(), jxl.IntensityTarget, 3);
        Assert.Equal(metadata.GetProperty("min_nits").GetDouble(), jxl.MinNits, 3);
        Assert.Equal(metadata.GetProperty("relative_to_max_display").GetInt32() != 0, jxl.RelativeToMaxDisplay);
        Assert.Equal(metadata.GetProperty("linear_below").GetDouble(), jxl.LinearBelow, 3);
        Assert.Equal(
            metadata.GetProperty("extra_channel_type").EnumerateArray().Select(type => type.GetString()),
            jxl.ExtraChannels.Select(channel => channel.Type.ToString())
        );
        Assert.Equal(
            metadata.GetProperty("bits_per_sample").EnumerateArray().Select(bits => bits.GetInt32()),
            [jxl.BitsPerSample, .. jxl.ExtraChannels.Select(channel => channel.BitsPerSample)]
        );
        Assert.Equal(
            metadata.GetProperty("exp_bits_per_sample").EnumerateArray().Select(bits => bits.GetInt32()),
            [jxl.ExponentBitsPerSample, .. jxl.ExtraChannels.Select(channel => channel.ExponentBitsPerSample)]
        );
        Assert.Equal(jxl.BitsPerSample, info.BitsPerSample);

        if (id.StartsWith("synth-orientation-", StringComparison.Ordinal))
            Assert.Equal(
                int.Parse(id["synth-orientation-".Length..], System.Globalization.CultureInfo.InvariantCulture),
                info.Orientation
            );
        Assert.Equal(jxl.Orientation, info.Orientation);

        // djxl's reference is (frames, height, width, channels) after orientation, which swaps the axes for 5 to 8.
        int[] shape = ReferenceShape(corpus.PathOf(row, "reference_image.npy"));
        bool swapped = info.Orientation >= 5;
        Assert.Equal(swapped ? shape[1] : shape[2], info.Width);
        Assert.Equal(swapped ? shape[2] : shape[1], info.Height);

        bool reconstructed = row.TryGetProperty("reconstructedJpeg", out var flag) && flag.GetBoolean();
        Assert.Equal(reconstructed, jxl.HasJpegReconstruction);

        string[] boxes = row.TryGetProperty("boxes", out var listed)
            ? [.. listed.EnumerateArray().Select(box => box.GetString()!)]
            : [];
        if (boxes.Contains("Exif"))
            Assert.True(Assert.IsType<byte[]>(info.Exif)[0] is (byte)'M' or (byte)'I', "the Exif block starts at its byte order");
        if (boxes.Contains("xml "))
            Assert.Contains(
                "x:xmpmeta",
                System.Text.Encoding.UTF8.GetString(Assert.IsType<byte[]>(info.Xmp)),
                StringComparison.Ordinal
            );
        if (boxes.Contains("brob"))
            Assert.True(info.Exif is not null || info.Xmp is not null, "a brob box gives its Exif or XMP block");
    }

    [Theory]
    [InlineData("synth-crop-empty-canvas")]
    [InlineData("jbrd-progressive")]
    [InlineData("synth-mod-palette")]
    [InlineData("synth-mc-gray8")]
    [InlineData("synth-vardct-d4")]
    [InlineData("synth-lf-frame-1")]
    public void The_AOT_samples_are_the_corpus_files(string id)
    {
        var file = JxlCorpus.Commit.Read(JxlCorpus.Commit.Cases.Single(row => JxlCorpus.Id(row) == id), "input.jxl");
        byte[] sample = id switch
        {
            "synth-crop-empty-canvas" => JpegXlSamples.Animation,
            "jbrd-progressive" => JpegXlSamples.Container,
            "synth-mc-gray8" => JpegXlSamples.Modular,
            "synth-vardct-d4" => JpegXlSamples.VarDct,
            "synth-lf-frame-1" => JpegXlSamples.LfFrame,
            _ => JpegXlSamples.Palette,
        };
        Assert.Equal(file.Data, sample);
    }

    // An empty block is no block, stored as such or compressed.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_empty_xml_box_gives_no_XMP(bool isCompressed)
    {
        using var pixels = Darkraise.Imaging.Pixels.PixelBuffer.Allocate(8, 8, Darkraise.Imaging.Pixels.PixelFormat.Gray8);
        using var output = new MemoryStream();
        new JpegXlCodec().Encode([new EncodeFrame(pixels)], output, new JpegXlEncoderOptions(), CancellationToken.None);
        byte[] codestream = output.ToArray();
        Assert.Equal([0xFF, 0x0A], codestream[..2]);
        using var brotli = new MemoryStream();
        using (var stream = new System.IO.Compression.BrotliStream(brotli, System.IO.Compression.CompressionMode.Compress, true))
            stream.Write("<x/>"u8);
        byte[] some = isCompressed ? Box("brob", [.. "xml "u8, .. brotli.ToArray()]) : Box("xml ", "<x/>"u8);
        byte[] none = isCompressed ? Box("brob", [.. "xml "u8, 0x06]) : Box("xml ", []);

        Assert.Null(Identify(none).Xmp);
        Assert.Equal("<x/>"u8.ToArray(), Identify([.. none, .. some]).Xmp);

        ImageInfo Identify(byte[] boxes)
        {
            byte[] file =
            [
                .. Box("JXL ", [0x0D, 0x0A, 0x87, 0x0A]),
                .. Box("ftyp", "jxl \0\0\0\0jxl "u8),
                .. boxes,
                .. Box("jxlc", codestream),
            ];
            using var source = ByteSource.FromMemory(file);
            return new JpegXlCodec().Identify(source, DecodeLimits.Default, CancellationToken.None);
        }

        static byte[] Box(string type, ReadOnlySpan<byte> payload)
        {
            byte[] box = new byte[8 + payload.Length];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
            System.Text.Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
            payload.CopyTo(box.AsSpan(8));
            return box;
        }
    }

    private static int[] ReferenceShape(string path)
    {
        using var stream = File.OpenRead(path);
        byte[] head = new byte[4096];
        int read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        int length =
            head[6] == 1
                ? BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(8))
                : (int)BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(8));
        int start = head[6] == 1 ? 10 : 12;
        string header = System.Text.Encoding.ASCII.GetString(head, start, Math.Min(length, read - start));
        var match = Regex.Match(header, @"'shape':\s*\(([^)]*)\)");
        Assert.True(match.Success, $"{path}: no shape in {header}");
        return
        [
            .. match
                .Groups[1]
                .Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(int.Parse),
        ];
    }
}

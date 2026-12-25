using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Modular;
using Darkraise.Imaging.Codecs.JpegXl.Simd;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl.Encoding;

public sealed class JxlForwardTransformTests
{
    private const JxlTransformId Rct = JxlTransformId.Rct;

    // The frames of one group. A lossy frame's image is its alpha alone.
    [Theory]
    [InlineData("lossless-photo-e7")]
    [InlineData("lossless-photo-e3")]
    [InlineData("lossless-photo-e4")]
    [InlineData("lossless-photo-e5")]
    [InlineData("lossless-photo-e6")]
    [InlineData("lossless-graphic-e7")]
    [InlineData("lossless-graphic-e3")]
    [InlineData("lossless-graphic-e5")]
    [InlineData("lossless-odd-e7")]
    [InlineData("lossless-gray8-e7")]
    [InlineData("lossless-gradient-e7")]
    [InlineData("lossless-gray16-e7")]
    [InlineData("lossless-rgb16-e7")]
    [InlineData("lossless-alpha-e7")]
    [InlineData("lossless-alpha16-e7")]
    [InlineData("lossless-tiny-e7")]
    [InlineData("lossless-row-e7")]
    [InlineData("lossless-alpha-e3")]
    [InlineData("lossless-odd-p3-e7")]
    [InlineData("lossless-tiny-srgb-table-e7")]
    [InlineData("lossy-alpha-d1-e7")]
    [InlineData("lossy-alpha16-d1-e7")]
    public void A_frame_of_one_group_is_transformed_as_the_reference_does(string id)
    {
        bool isLossy = JxlEncodeCorpus.Case(id).GetProperty("kind").GetString() == "lossy";
        var parameters = new JxlEncoderParameters(
            isLossy ? JxlFrameKind.Lossy : JxlFrameKind.Lossless,
            isLossy ? 1 : 0,
            JxlEncodeCorpus.Case(id).GetProperty("effort").GetInt32()
        );
        JxlEncodeImage source = ReadPnm(JxlEncodeCorpus.Source(id));
        JxlEncodeImage image = Copy(source, isLossy ? 3 : 0);
        JxlEncodeImage samples = Copy(image);

        JxlModularTransforms.ApplyGlobal(image, parameters, localTrees: false, CancellationToken.None);
        JxlModularTransforms.ApplyGroup(image, parameters, wholeFrame: true, CancellationToken.None);

        AssertStream(JxlEncodeCorpus.Trace(id), 0, image);
        AssertInverts(samples, image);
    }

    // A frame over 2048 pixels gives each group its own tree and takes no palettes as a whole. libjxl then records no
    // streams, so its choices are read from the groups' headers in its file: two sections come before the groups of a
    // frame with two DC groups, and its table of contents puts the sections in another order.
    [Fact]
    public void The_groups_of_a_wide_frame_are_transformed_as_the_reference_does()
    {
        const string id = "lossless-wide-e7";
        JxlEncodeImage image = ReadPnm(JxlEncodeCorpus.Source(id));
        var parameters = new JxlEncoderParameters(JxlFrameKind.Lossless, 0, 7);
        JxlGroupHeader[] expected = ReadGroupHeaders(JxlEncodeCorpus.Encoded(id));

        JxlModularTransforms.ApplyGlobal(image, parameters, localTrees: true, CancellationToken.None);
        JxlEncodeImage[] groups = Cut(image, 256);

        Assert.Empty(image.Transforms);
        Assert.Equal(9, groups.Length);
        for (int i = 0; i < groups.Length; i++)
        {
            JxlEncodeImage samples = Copy(groups[i]);
            JxlModularTransforms.ApplyGroup(groups[i], parameters, wholeFrame: false, CancellationToken.None);

            Assert.Equal(expected[i].Transforms.Select(Describe), groups[i].Transforms.Select(Describe));
            AssertInverts(samples, groups[i]);
        }
    }

    // Six groups under one tree: flat colours beside a photograph, with an alpha of every value in the first row of groups
    // and an opaque one in the second. The transforms and the SHA-256 of all samples, in stream order, are those
    // tools/conformance/jxl_trace.cc records for the same picture.
    [Theory]
    [InlineData(
        3,
        new[] { "Palette(2, 1, 222) Rct(1, 6)", "", "", "", "", "", "" },
        "6ac0d78db4a880992a14c28d2d327682228ee96998d148fc7d17198a5db1c297"
    )]
    [InlineData(
        5,
        new[]
        {
            "Palette(2, 1, 222)",
            "Palette(0, 3, 9)",
            "Rct(0, 10)",
            "Rct(0, 10)",
            "Palette(0, 4, 8)",
            "Rct(0, 10)",
            "Rct(0, 10)",
        },
        "1bcf1f2ea1eb853b070bccad9193cd424d5530a8b69177d9ae9aafbc2019b95c"
    )]
    [InlineData(
        7,
        new[]
        {
            "Palette(2, 1, 222)",
            "Palette(0, 3, 9)",
            "Rct(0, 26)",
            "Rct(0, 10)",
            "Palette(0, 4, 8)",
            "Rct(0, 26)",
            "Rct(0, 10)",
        },
        "7db1152899cca5ebc2673b37e29ba2471b5280979301aed7ba6dca46b5a4246a"
    )]
    public void A_frame_of_several_groups_is_transformed_as_the_reference_does(int effort, string[] transforms, string hash)
    {
        JxlEncodeImage graphic = ReadPnm(JxlEncodeCorpus.Source("lossless-graphic-e7"));
        JxlEncodeImage photo = ReadPnm(JxlEncodeCorpus.Source("lossless-photo-e7"));
        JxlEncodeImage image = Picture(600, 300, 8, 4, Sample);
        JxlEncodeImage samples = Copy(image);
        var parameters = new JxlEncoderParameters(JxlFrameKind.Lossless, 0, effort);

        JxlModularTransforms.ApplyGlobal(image, parameters, localTrees: false, CancellationToken.None);
        AssertInverts(samples, image);
        JxlEncodeImage[] groups = Cut(image, 256);
        foreach (JxlEncodeImage group in groups)
        {
            samples = Copy(group);
            JxlModularTransforms.ApplyGroup(group, parameters, wholeFrame: false, CancellationToken.None);
            AssertInverts(samples, group);
        }

        Assert.Equal(transforms, new[] { image }.Concat(groups).Select(Names));
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (JxlEncodeChannel channel in image.Channels.Take(image.MetaChannels).Concat(groups.SelectMany(g => g.Channels)))
        {
            sha.AppendData(MemoryMarshal.AsBytes<int>(channel.Samples));
        }

        Assert.Equal(hash, Convert.ToHexStringLower(sha.GetHashAndReset()));

        int Sample(int x, int y, int c)
        {
            JxlEncodeImage source = x < 256 ? graphic : photo;
            return c < 3 ? source.Channels[c].Row(y % source.Height)[x % source.Width]
                : y < 256 ? (x + y) & 255
                : 255;
        }
    }

    // Colours every decoder knows, (32, 95) and (0, 255), are used often and get entries, in gray one for each of the
    // cube's colours that differ in the channel gray does not have; (223, 159) is used once and keeps its implicit index,
    // the last of its equals. The expected samples are jxl_trace's for these pictures.
    [Fact]
    public void Implicit_colours_get_palette_entries_only_when_they_are_common()
    {
        int[][] gray =
        [
            .. Enumerable.Repeat<int[]>([32, 95], 12),
            .. Enumerable.Repeat<int[]>([1, 2], 12),
            [223, 159],
            .. Enumerable.Repeat<int[]>([3, 4], 11),
            .. Enumerable.Repeat<int[]>([0, 255], 11),
            [200, 7],
        ];
        int[][] rgb =
        [
            .. Enumerable.Repeat<int[]>([32, 95, 159], 12),
            .. Enumerable.Repeat<int[]>([1, 2, 3], 12),
            [223, 159, 32],
            .. Enumerable.Repeat<int[]>([3, 4, 5], 3),
            .. Enumerable.Repeat<int[]>([0, 255, 127], 19),
            [200, 7, 9],
        ];
        JxlEncodeImage grayImage = Picture(24, 2, 8, 2, (x, y, c) => gray[(y * 24) + x][c]);
        JxlEncodeImage rgbImage = Picture(24, 2, 8, 3, (x, y, c) => rgb[(y * 24) + x][c]);

        Transform(grayImage);
        Transform(rgbImage);

        Assert.Equal(["Palette(0, 2, 12)", "Palette(0, 3, 5)"], [Names(grayImage), Names(rgbImage)]);
        Assert.Equal(
            [1, 3, 200, 32, 32, 32, 32, 0, 0, 0, 0, 0, 2, 4, 7, 95, 95, 95, 95, 255, 255, 255, 255, 255],
            grayImage.Channels[0].Samples
        );
        Assert.Equal(
            [
                .. Enumerable.Repeat(6, 12),
                .. Enumerable.Repeat(0, 12),
                71,
                .. Enumerable.Repeat(1, 11),
                .. Enumerable.Repeat(11, 11),
                2,
            ],
            grayImage.Channels[1].Samples
        );
        Assert.Equal([0, 32, 1, 3, 200, 255, 95, 2, 4, 7, 127, 159, 3, 5, 9], rgbImage.Channels[0].Samples);
        Assert.Equal(
            [.. Enumerable.Repeat(1, 12), .. Enumerable.Repeat(2, 12), 16, 3, 3, 3, .. Enumerable.Repeat(0, 19), 4],
            rgbImage.Channels[1].Samples
        );
    }

    [Fact]
    public void A_palette_of_implicit_colours_alone_is_empty()
    {
        JxlEncodeImage image = Picture(2, 1, 8, 3, (x, _, _) => x * 255);
        JxlEncodeImage samples = Copy(image);

        Transform(image);

        Assert.Equal("Palette(0, 3, 0)", Names(image));
        Assert.Equal([64, 188], image.Channels[1].Samples);
        AssertInverts(samples, image);
    }

    // 0.587 x 9 = 0.299 x 15 + 0.114 x 7: the lumas are the same float, and std::sort may put such colours either way round.
    [Fact]
    public void Colours_of_equal_rank_keep_the_order_of_their_first_use()
    {
        JxlEncodeImage image = Picture(16, 16, 8, 3, (x, y, c) => x < 8 ? new[] { 15, 0, 7 }[c] : new[] { 0, 9, 0 }[c]);

        Transform(image);

        Assert.Equal("Palette(0, 3, 2)", Names(image));
        Assert.Equal([15, 0, 0, 9, 7, 0], image.Channels[0].Samples);
    }

    [Theory]
    [InlineData(256)]
    [InlineData(257)]
    public void A_picture_of_few_colours_gets_a_palette_of_all_its_channels(int colors)
    {
        JxlEncodeImage image = Picture(
            128,
            128,
            8,
            3,
            (x, y, c) =>
            {
                int color = ((y * 128) + (x * 7)) % colors;
                return c switch
                {
                    0 => color & 255,
                    1 => color >> 8,
                    _ => 1,
                };
            }
        );
        JxlEncodeImage samples = Copy(image);

        Transform(image);

        Assert.Equal($"Palette(0, 3, {colors})", Names(image));
        AssertInverts(samples, image);
    }

    // Nothing is gained by a palette of one colour. Every candidate codes a black picture in no bits, so the first is taken.
    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 70)]
    [InlineData(70, 1)]
    [InlineData(30, 40)]
    public void A_picture_of_one_colour_gets_no_palette(int width, int height)
    {
        JxlEncodeImage image = Picture(width, height, 8, 3, (_, _, _) => 0);
        JxlEncodeImage samples = Copy(image);

        Transform(image);

        Assert.Equal("Rct(0, 6)", Names(image));
        AssertInverts(samples, image);
    }

    // Every corner of the 16-bit cube, whose differences need one bit more. Hand computed for the seventh corner, red and
    // green full: YCoCg gives 32767 + 32768 / 2, 65535 and 32768; type 26, the blue less the others' mean, gives -65535.
    [Fact]
    public void Every_colour_transform_of_16_bit_samples_stays_within_17_bits_and_inverts()
    {
        JxlEncodeImage samples = Picture(8, 1, 16, 3, (x, _, c) => ((x >> c) & 1) * 65535);
        for (int type = 1; type < 42; type++)
        {
            JxlEncodeImage image = Copy(samples);

            JxlForwardRct.Apply(image, 0, type, CancellationToken.None);

            AssertInverts(samples, image);
            Assert.All(image.Channels.SelectMany(channel => channel.Samples), v => Assert.InRange(v, -65535, 65535));
            if (type is 6 or 26)
            {
                Assert.Equal(
                    type == 6 ? [49151, 65535, 32768] : [65535, -65535, 0],
                    image.Channels.Select(channel => channel.Samples[3])
                );
            }
        }
    }

    // The residual 40 is stored as 80, whose symbol leaves four raw bits, and the residual 0 has a symbol of its own: two
    // symbols at one bit each.
    [Fact]
    public void An_estimate_adds_the_entropy_of_the_symbols_and_the_raw_bits() =>
        Assert.Equal(6f, JxlModularCost.Estimate(Picture(2, 1, 8, 1, (_, _, _) => 40), CancellationToken.None), 1e-4f);

    [Fact]
    public void An_estimate_is_the_same_without_vectors()
    {
        JxlEncodeImage image = ReadPnm(JxlEncodeCorpus.Source("lossless-rgb16-e7"));
        JxlEncodeImage corners = Picture(71, 9, 16, 3, (x, y, c) => (((x * 5) + (y * 3) + c) % 7 % 2) * 65535);
        JxlForwardRct.Apply(image, 0, JxlForwardRct.YCoCg, CancellationToken.None);
        JxlForwardRct.Apply(corners, 0, JxlForwardRct.YCoCg, CancellationToken.None);
        float vectors = JxlModularCost.Estimate(image, CancellationToken.None);
        float cornerVectors = JxlModularCost.Estimate(corners, CancellationToken.None);

        using IDisposable forced = JxlSimd.Force(SimdWidth.Scalar);

        Assert.Equal(vectors, JxlModularCost.Estimate(image, CancellationToken.None));
        Assert.Equal(cornerVectors, JxlModularCost.Estimate(corners, CancellationToken.None));
    }

    [Fact]
    public void A_cancelled_token_stops_every_stage()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        JxlEncodeImage image = Picture(8, 8, 8, 3, (x, y, c) => (x * y) + c);
        var fast = new JxlEncoderParameters(JxlFrameKind.Lossless, 0, 3);
        var slow = new JxlEncoderParameters(JxlFrameKind.Lossless, 0, 7);
        Action[] stages =
        [
            () => JxlModularTransforms.ApplyGlobal(image, slow, localTrees: false, source.Token),
            () => JxlModularTransforms.ApplyGlobal(image, fast, localTrees: true, source.Token),
            () => JxlModularTransforms.ApplyGroup(image, slow, wholeFrame: false, source.Token),
            () => JxlModularTransforms.ApplyGroup(image, slow, wholeFrame: true, source.Token),
            () => JxlForwardPalette.ApplyToColors(image, 0, 3, 1024, source.Token),
            () => JxlForwardPalette.ApplyToChannel(image, 0, 0, 51, 40, source.Token),
        ];

        Assert.All(stages, stage => Assert.Throws<OperationCanceledException>(stage));
        Assert.Empty(image.Transforms);
    }

    // The candidates are measured through a window of two rows and written into the group's own arrays.
    [Fact]
    public void A_group_is_searched_without_a_copy_of_its_samples()
    {
        Assert.SkipWhen(
            typeof(JxlEncodeImage).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The bound holds for a Release build; unoptimised code allocates each time it reads a constant span."
        );
        JxlEncodeImage photo = ReadPnm(JxlEncodeCorpus.Source("lossless-photo-e7"));
        JxlEncodeImage group = Picture(256, 256, 8, 3, (x, y, c) => photo.Channels[c].Row(y % photo.Height)[x]);
        int[][] arrays = [.. group.Channels.Select(channel => channel.Samples)];
        var parameters = new JxlEncoderParameters(JxlFrameKind.Lossless, 0, 7);
        long before = GC.GetAllocatedBytesForCurrentThread();

        JxlModularTransforms.ApplyGroup(group, parameters, wholeFrame: false, CancellationToken.None);

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.InRange(allocated, 0, arrays[0].Length * sizeof(int));
        Assert.Equal(arrays, group.Channels.Select(channel => channel.Samples));
    }

    // A frame of one group at the highest effort.
    private static void Transform(JxlEncodeImage image)
    {
        var parameters = new JxlEncoderParameters(JxlFrameKind.Lossless, 0, 7);
        JxlModularTransforms.ApplyGlobal(image, parameters, localTrees: false, CancellationToken.None);
        JxlModularTransforms.ApplyGroup(image, parameters, wholeFrame: true, CancellationToken.None);
    }

    // Rct(first channel, type) or Palette(first channel, channels, colours).
    private static string Names(JxlEncodeImage image) =>
        string.Join(
            " ",
            image.Transforms.Select(t =>
                t.Id == Rct ? $"Rct({t.BeginC}, {t.RctType})" : $"Palette({t.BeginC}, {t.NumC}, {t.NbColors})"
            )
        );

    private static JxlEncodeImage Picture(int width, int height, int bitDepth, int channels, Func<int, int, int, int> sample)
    {
        var image = new JxlEncodeImage(width, height, bitDepth);
        for (int c = 0; c < channels; c++)
        {
            int[] samples = new int[width * height];
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i] = sample(i % width, i / width, c);
            }

            image.Channels.Add(new JxlEncodeChannel(width, height, 0, 0, samples));
        }

        return image;
    }

    internal static JxlGroupHeader[] ReadGroupHeaders(byte[] file)
    {
        JxlHeaderInfo info = JxlHeader.Read(file, new JxlReadLimits(int.MaxValue, int.MaxValue));
        byte[] frame = file[(int)info.FirstFrameOffset..];
        var reader = new JxlBitReader(frame);
        JxlFrameHeader header = JxlFrameHeader.Read(JxlFields.Reading(reader), info.Codec, isPreview: false);
        JxlFrameDimensions dimensions = header.Dimensions(info.Codec);
        JxlToc toc = JxlToc.Read(
            reader,
            JxlToc.Entries(dimensions, header.Passes.NumPasses),
            new JxlDecodeBudget(DecodeLimits.Default)
        );
        int firstGroup = 2 + (int)dimensions.NumDcGroups;
        var groups = new JxlGroupHeader[(int)dimensions.NumGroups];
        int position = (int)(reader.Position / 8);
        for (int i = 0; i < toc.Sizes.Length; i++)
        {
            if (toc.Ids[i] >= firstGroup)
            {
                groups[toc.Ids[i] - firstGroup] = JxlGroupHeader.Read(new JxlBitReader(frame.AsMemory(position)));
            }

            position += (int)toc.Sizes[i];
        }

        return groups;
    }

    private static void AssertStream(JxlEncodeTrace trace, int stream, JxlEncodeImage actual)
    {
        int[] expected = trace.Values<int>($"stream/{stream}/transforms");
        Assert.Equal(expected.Chunk(7).Select(Describe), actual.Transforms.Select(Describe));
        int channels = 0;
        for (; trace.Has($"stream/{stream}/channel/{channels}"); channels++)
        {
            JxlEncodeChannel channel = actual.Channels[channels];
            Assert.Equal([channel.Height, channel.Width], trace.Dims($"stream/{stream}/channel/{channels}"));
            Assert.Equal(trace.Values<int>($"stream/{stream}/channel/{channels}"), channel.Samples);
        }

        Assert.Equal(channels, actual.Channels.Count);
    }

    // A transform's seven numbers; 0 for those its kind does not use, where libjxl leaves the fields' defaults.
    private static (JxlTransformId, int, int, int, int, int, int) Describe(int[] values) =>
        (JxlTransformId)values[0] == Rct
            ? (Rct, values[1], values[2], 0, 0, 0, 0)
            : ((JxlTransformId)values[0], values[1], 0, values[3], values[4], values[5], values[6]);

    private static (JxlTransformId, int, int, int, int, int, int) Describe(JxlTransform transform) =>
        Describe([
            (int)transform.Id,
            transform.BeginC,
            transform.RctType,
            transform.NumC,
            transform.NbColors,
            transform.NbDeltas,
            (int)transform.Predictor,
        ]);

    private static (JxlTransformId, int, int, int, int, int, int) Describe(JxlEncodeTransform transform) =>
        (
            transform.Id,
            transform.BeginC,
            transform.RctType,
            transform.NumC,
            transform.NbColors,
            transform.NbDeltas,
            (int)transform.Predictor
        );

    // Writes the transforms as a stream's header holds them, gives them with the coded channels to the decoder, and
    // compares what it undoes them to.
    private static void AssertInverts(JxlEncodeImage samples, JxlEncodeImage coded)
    {
        var writer = new JxlBitWriter();
        foreach (JxlEncodeTransform transform in coded.Transforms)
        {
            WriteTransform(writer, transform);
        }

        writer.ZeroPadToByte();
        var reader = new JxlBitReader(writer.Written.ToArray());
        var budget = new JxlDecodeBudget(DecodeLimits.Default);
        var image = new JxlModularImage(coded.Width, coded.Height, coded.BitDepth);
        foreach (JxlEncodeChannel channel in samples.Channels)
        {
            image.Channels.Add(JxlChannel.Placeholder(channel.Width, channel.Height, channel.HShift, channel.VShift));
        }

        for (int i = 0; i < coded.Transforms.Count; i++)
        {
            var transform = JxlTransform.Read(reader);
            transform.MetaApply(image, budget);
            image.Transforms.Add(transform);
        }

        Assert.Equal(coded.MetaChannels, image.MetaChannels);
        Assert.Equal(coded.Channels.Select(Shape), image.Channels.Select(c => (c.Width, c.Height, c.HShift, c.VShift)));
        for (int c = 0; c < image.Channels.Count; c++)
        {
            image.Channels[c].Allocate(budget);
            coded.Channels[c].Samples.CopyTo(image.Channels[c].Pixels, 0);
        }

        image.UndoTransforms(JxlWpHeader.Default, budget, CancellationToken.None);

        Assert.Equal(samples.Channels.Count, image.Channels.Count);
        for (int c = 0; c < samples.Channels.Count; c++)
        {
            Assert.Equal(samples.Channels[c].Samples, image.Channels[c].Pixels);
        }
    }

    private static (int, int, int, int) Shape(JxlEncodeChannel channel) =>
        (channel.Width, channel.Height, channel.HShift, channel.VShift);

    private static void WriteTransform(JxlBitWriter writer, JxlEncodeTransform transform)
    {
        writer.WriteU32((uint)transform.Id, JxlU32.Val(0), JxlU32.Val(1), JxlU32.Val(2), JxlU32.Val(3));
        writer.WriteU32(
            (uint)transform.BeginC,
            JxlU32.BitsOffset(3, 0),
            JxlU32.BitsOffset(6, 8),
            JxlU32.BitsOffset(10, 72),
            JxlU32.BitsOffset(13, 1096)
        );
        if (transform.Id == Rct)
        {
            writer.WriteU32(
                (uint)transform.RctType,
                JxlU32.Val(6),
                JxlU32.BitsOffset(2, 0),
                JxlU32.BitsOffset(4, 2),
                JxlU32.BitsOffset(6, 10)
            );
            return;
        }

        writer.WriteU32((uint)transform.NumC, JxlU32.Val(1), JxlU32.Val(3), JxlU32.Val(4), JxlU32.BitsOffset(13, 1));
        writer.WriteU32(
            (uint)transform.NbColors,
            JxlU32.BitsOffset(8, 0),
            JxlU32.BitsOffset(10, 256),
            JxlU32.BitsOffset(12, 1280),
            JxlU32.BitsOffset(16, 5376)
        );
        writer.WriteU32((uint)transform.NbDeltas, JxlU32.Val(0), JxlU32.Val(1), JxlU32.Val(2), JxlU32.Val(3));
        writer.WriteBits((ulong)transform.Predictor, 4);
    }

    // The frame's groups in stream order, without its meta channels.
    internal static JxlEncodeImage[] Cut(JxlEncodeImage image, int size)
    {
        var groups = new List<JxlEncodeImage>();
        for (int top = 0; top < image.Height; top += size)
        {
            for (int left = 0; left < image.Width; left += size)
            {
                int width = Math.Min(size, image.Width - left);
                int height = Math.Min(size, image.Height - top);
                var group = new JxlEncodeImage(width, height, image.BitDepth);
                foreach (JxlEncodeChannel channel in image.Channels.Skip(image.MetaChannels))
                {
                    int[] samples = new int[width * height];
                    for (int y = 0; y < height; y++)
                    {
                        channel.Row(top + y).Slice(left, width).CopyTo(samples.AsSpan(y * width));
                    }

                    group.Channels.Add(new JxlEncodeChannel(width, height, 0, 0, samples));
                }

                groups.Add(group);
            }
        }

        return [.. groups];
    }

    internal static JxlEncodeImage Copy(JxlEncodeImage image, int firstChannel = 0)
    {
        var copy = new JxlEncodeImage(image.Width, image.Height, image.BitDepth) { MetaChannels = image.MetaChannels };
        foreach (JxlEncodeChannel channel in image.Channels.Skip(firstChannel))
        {
            copy.Channels.Add(channel with { Samples = [.. channel.Samples] });
        }

        return copy;
    }

    // A binary PGM, PPM or PAM with one line per header entry, as the corpus holds them.
    internal static JxlEncodeImage ReadPnm(byte[] file)
    {
        static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);

        int position = 0;
        string[] Line()
        {
            int length = file.AsSpan(position).IndexOf((byte)'\n');
            string line = System.Text.Encoding.ASCII.GetString(file, position, length);
            position += length + 1;
            return line.Split(' ');
        }

        string magic = Line()[0];
        string[] size = Line();
        int channels = magic == "P5" ? 1 : 3;
        int maximum;
        if (magic == "P7")
        {
            size = [size[1], Line()[1]];
            channels = Number(Line()[1]);
            maximum = Number(Line()[1]);
            while (Line()[0] != "ENDHDR") { }
        }
        else
        {
            maximum = Number(Line()[0]);
        }

        int width = Number(size[0]);
        int height = Number(size[1]);
        int bytes = maximum > 255 ? 2 : 1;
        var image = new JxlEncodeImage(width, height, bytes * 8);
        for (int c = 0; c < channels; c++)
        {
            int[] samples = new int[width * height];
            for (int i = 0; i < samples.Length; i++)
            {
                int at = position + (((i * channels) + c) * bytes);
                samples[i] = bytes == 1 ? file[at] : (file[at] << 8) | file[at + 1];
            }

            image.Channels.Add(new JxlEncodeChannel(width, height, 0, 0, samples));
        }

        return image;
    }
}

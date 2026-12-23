using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Color;
using Darkraise.Imaging.Codecs.JpegXl.Container;
using Darkraise.Imaging.Codecs.JpegXl.Encoding;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Simd;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Simd;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl.Encoding;

public sealed class JxlFoundationTests
{
    private static readonly JxlReadLimits Limits = new(DecodeLimits.Default.MaxMetadataBytes, DecodeLimits.Default.MaxItems);

    [Fact]
    public void Bits_written_at_every_position_are_read_back()
    {
        var random = new Random(1);
        for (int start = 0; start < 8; start++)
        {
            for (int count = 0; count <= 56; count++)
            {
                ulong value = (ulong)random.NextInt64() & ((1ul << count) - 1);
                var writer = new JxlBitWriter();
                writer.WriteBits((1ul << start) - 1, start);
                writer.WriteBits(value, count);
                writer.WriteBits(5, 3);

                Assert.Equal(start + count + 3, writer.Position);
                JxlBitReader reader = Read(writer);
                Assert.Equal((1u << start) - 1, reader.ReadBits(start));
                ulong low = reader.ReadBits(Math.Min(count, 32));
                Assert.Equal(value, low | ((ulong)reader.ReadBits(Math.Max(count - 32, 0)) << 32));
                Assert.Equal(5u, reader.ReadBits(3));
            }
        }
    }

    [Fact]
    public void Appending_equals_writing_the_same_bits_at_every_position_of_both()
    {
        var random = new Random(2);
        byte[] bits = new byte[160];
        random.NextBytes(bits);
        for (int start = 0; start < 16; start++)
        {
            for (int count = 0; count < 150; count++)
            {
                var appended = new JxlBitWriter();
                var other = new JxlBitWriter();
                var whole = new JxlBitWriter();
                Write(appended, 0, start);
                Write(other, start, start + count);
                appended.Append(other);
                Write(appended, start + count, start + count + 9);
                Write(whole, 0, start + count + 9);

                Assert.Equal(whole.Position, appended.Position);
                whole.ZeroPadToByte();
                appended.ZeroPadToByte();
                Assert.Equal(whole.Written, appended.Written);
            }
        }

        void Write(JxlBitWriter writer, int from, int to)
        {
            for (int i = from; i < to; i++)
            {
                writer.WriteBits((ulong)bits[i % bits.Length] & 1, 1);
            }
        }
    }

    [Fact]
    public void Written_bytes_are_refused_inside_a_byte_and_padded_with_zeros()
    {
        var writer = new JxlBitWriter();
        writer.WriteBits(0b101, 3);

        Assert.Throws<InvalidOperationException>(() => writer.Written.Length);
        writer.ZeroPadToByte();
        writer.ZeroPadToByte();
        Assert.Equal([0b101], writer.Written.ToArray());
    }

    // The distributions hold 0..15 in four bits, 3 directly, 0..3 and 2..5 in two bits: a direct value beats all, two
    // bits beat the earlier four, and of 2's two distributions of two bits the first is taken.
    [Theory]
    [InlineData(3, 0b01, 2)]
    [InlineData(2, 0b10_10, 4)]
    [InlineData(5, 0b11_11, 4)]
    [InlineData(9, 0b1001_00, 6)]
    public void A_U32_takes_the_direct_value_then_the_fewest_bits_then_the_first(uint value, uint bits, int count)
    {
        var writer = new JxlBitWriter();
        writer.WriteU32(value, JxlU32.BitsOffset(4, 0), JxlU32.Val(3), JxlU32.BitsOffset(2, 0), JxlU32.BitsOffset(2, 2));

        Assert.Equal(count, writer.Position);
        Assert.Equal(bits, Read(writer).ReadBits(count));
    }

    [Fact]
    public void A_U32_no_distribution_holds_is_refused()
    {
        var writer = new JxlBitWriter();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            writer.WriteU32(16, JxlU32.BitsOffset(4, 0), JxlU32.Val(3), JxlU32.BitsOffset(2, 0), JxlU32.BitsOffset(2, 2))
        );
        writer.WriteU32(uint.MaxValue, JxlU32.Val(0), JxlU32.Val(1), JxlU32.BitsOffset(8, 0), JxlU32.BitsOffset(32, 0));
        Assert.Equal(34, writer.Position);
    }

    // Selector, then nothing, 4 bits less 1, 8 bits less 17, or 12 bits, groups of 8 behind a 1 and a last group of 4.
    [Theory]
    [InlineData(0ul, "00")]
    [InlineData(1ul, "0000 01")]
    [InlineData(16ul, "1111 01")]
    [InlineData(17ul, "00000000 10")]
    [InlineData(272ul, "11111111 10")]
    [InlineData(273ul, "0 000100010001 11")]
    [InlineData(4095ul, "0 111111111111 11")]
    [InlineData(4096ul, "0 00000001 1 000000000000 11")]
    [InlineData(0xFFF_FFFFul, "0 11111111 1 11111111 1 111111111111 11")]
    [InlineData(
        0x1234_5678_9ABC_DEF0ul,
        "0001 1 00100011 1 01000101 1 01100111 1 10001001 1 10101011 1 11001101 1 111011110000 11"
    )]
    [InlineData(ulong.MaxValue, "1111 1 11111111 1 11111111 1 11111111 1 11111111 1 11111111 1 11111111 1 111111111111 11")]
    public void A_U64_is_written_in_its_shortest_form(ulong value, string lastBitFirst)
    {
        var writer = new JxlBitWriter();
        writer.WriteU64(value);

        string bits = lastBitFirst.Replace(" ", "", StringComparison.Ordinal);
        Assert.Equal(bits.Length, writer.Position);
        JxlBitReader reader = Read(writer);
        Assert.Equal(bits, string.Concat(Enumerable.Range(0, bits.Length).Select(_ => reader.ReadBits(1)).Reverse()));
        Assert.Equal(value, Read(writer).ReadU64());
    }

    // 9 * 128 / 2040 is 1.0010000100(10000100...) * 2^-1 and 11 * 128 / 2040 is 1.0110000101(10000101...) * 2^-1, which
    // rounding would raise by one. From 2^-14 down the mantissa is a multiple of 2^-24.
    [Theory]
    [InlineData(1f, 0b0_01111_0000000000)]
    [InlineData(-1f, 0b1_01111_0000000000)]
    [InlineData(9 * 128 / 2040f, 0b0_01110_0010000100)]
    [InlineData(11 * 128 / 2040f, 0b0_01110_0110000101)]
    [InlineData(6.103515625e-05f, 0b0_00001_0000000000)]
    [InlineData(4.57763671875e-05f, 0b0_00000_1100000000)]
    [InlineData(2.2351741790771484e-07f, 0b0_00000_0000000011)]
    [InlineData(-5.9604644775390625e-08f, 0b1_00000_0000000001)]
    [InlineData(5.96e-08f, 0)]
    [InlineData(-5.96e-08f, 0)]
    [InlineData(-0f, 0)]
    [InlineData(65504f, 0b0_11110_1111111111)]
    [InlineData(-65535f, 0b1_11110_1111111111)]
    public void An_F16_cuts_its_mantissa_off(float value, uint bits)
    {
        var writer = new JxlBitWriter();
        writer.WriteF16(value);

        Assert.Equal(16, writer.Position);
        Assert.Equal(bits, Read(writer).ReadBits(16));
    }

    [Theory]
    [InlineData(65536f)]
    [InlineData(-65536f)]
    [InlineData(float.NegativeInfinity)]
    [InlineData(float.NaN)]
    public void An_F16_out_of_range_is_refused(float value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new JxlBitWriter().WriteF16(value));

    [Fact]
    public void A_token_buffer_keeps_order_through_growth_replacement_and_clearing()
    {
        var buffer = new JxlTokenBuffer();
        for (uint i = 0; i < 100; i++)
        {
            buffer.Add(i, i * 3);
        }

        Assert.Equal(Enumerable.Range(0, 100).Select(i => ((uint)i, (uint)i * 3)), Values());
        buffer.Replace([new JxlToken(1, 2), new JxlToken(3, 4, isLz77Length: true), new JxlToken(5, 6)], 2);
        buffer.Add(7, 8);
        Assert.Equal([(1u, 2u), (3u, 4u), (7u, 8u)], Values());
        buffer.Clear();
        Assert.Equal(0, buffer.Count);

        (uint, uint)[] Values() => Array.ConvertAll(buffer.Tokens.ToArray(), token => (token.Context, token.Value));
    }

    // Every operation but the fused one has the value of the scalar lane the decoder's kernels are checked against.
    [Fact]
    public void Eight_lanes_compute_what_one_does()
    {
        var random = new Random(3);
        float[][] inputs = [.. Enumerable.Range(0, 3).Select(_ => Values())];
        AssertSame((x, y, _) => x + y, (x, y, _) => x + y);
        AssertSame((x, y, _) => x - y, (x, y, _) => x - y);
        AssertSame((x, y, _) => x * y, (x, y, _) => x * y);
        AssertSame((x, y, _) => x / y, (x, y, _) => x / y);
        AssertSame(JxlFloat8.MulAdd, (x, y, z) => (x * y) + z);
        AssertSame((x, _, _) => JxlFloat8.Abs(x), (x, _, _) => JxlScalarLane.Abs(x));
        AssertSame((x, _, _) => JxlFloat8.Sqrt(JxlFloat8.Abs(x)), (x, _, _) => JxlScalarLane.Sqrt(JxlScalarLane.Abs(x)));
        AssertSame((x, _, _) => JxlFloat8.Floor(x), (x, _, _) => JxlScalarLane.Floor(x));
        AssertSame((x, y, _) => JxlFloat8.Min(x, y), (x, y, _) => JxlScalarLane.Min(x, y));
        AssertSame((x, y, _) => JxlFloat8.Max(x, y), (x, y, _) => JxlScalarLane.Max(x, y));
        AssertSame((x, y, _) => JxlFloat8.CopySign(x, y), (x, y, _) => JxlScalarLane.CopySign(x, y));
        AssertSame((x, y, z) => JxlFloat8.IfLess(x, y, z, x), (x, y, z) => JxlScalarLane.IfLess(x, y, z, x));
        AssertSame((x, y, z) => JxlFloat8.IfLess(x, x, y, z), (x, y, z) => JxlScalarLane.IfLess(x, x, y, z));
        AssertSame((x, y, z) => JxlFloat8.IfLessOrEqual(x, x, y, z), (x, y, z) => JxlScalarLane.IfLessOrEqual(x, x, y, z));
        AssertSame(
            (x, _, _) => JxlFloat8.Mantissa(JxlFloat8.Abs(x), out JxlFloat8 exponent) + exponent,
            (x, _, _) => JxlScalarLane.Mantissa(JxlScalarLane.Abs(x), out JxlScalarLane exponent) + exponent
        );
        AssertSame(
            (x, _, _) => JxlFloat8.PowerOfTwo(JxlFloat8.Floor(x)),
            (x, _, _) => JxlScalarLane.PowerOfTwo(JxlScalarLane.Floor(x))
        );

        float[] Values() => [.. Enumerable.Range(0, 64).Select(_ => (random.NextSingle() - 0.5f) * 200)];

        void AssertSame(
            Func<JxlFloat8, JxlFloat8, JxlFloat8, JxlFloat8> lanes,
            Func<JxlScalarLane, JxlScalarLane, JxlScalarLane, JxlScalarLane> scalar
        )
        {
            float[] actual = new float[64];
            float[] expected = new float[64];
            for (int i = 0; i < 64; i++)
            {
                expected[i] = scalar(new(inputs[0][i]), new(inputs[1][i]), new(inputs[2][i])).Value;
                if (i % JxlFloat8.Count == 0)
                {
                    JxlFloat8 value = lanes(Load(0, i), Load(1, i), Load(2, i));
                    JxlFloat8.Store(value, ref actual[0], (nuint)i);
                }
            }

            Assert.Equal(expected, actual);
        }

        JxlFloat8 Load(int input, int index) => JxlFloat8.Load(ref inputs[input][0], (nuint)index);
    }

    // The heights around every distribution's edges, each with the width of every fixed ratio and with others.
    [Fact]
    public void Every_size_is_read_back()
    {
        int sizes = 0;
        foreach (long height in (long[])[1, 2, 7, 8, 9, 64, 248, 255, 256, 257, 264, 511, 512, 513, 8192, 8193, 262144, 1 << 30])
        {
            long[] widths =
            [
                height,
                height * 12 / 10,
                height * 4 / 3,
                height * 3 / 2,
                height * 16 / 9,
                height * 5 / 4,
                height * 2,
                1,
                8,
                200,
                256,
                257,
                262144,
            ];
            foreach (long width in widths)
            {
                AssertReadBack(new JxlCodecMetadata(width, height, DefaultImage, JxlCustomTransform.Default));
                sizes++;
            }
        }

        Assert.Equal(18 * 13, sizes);
    }

    // ISO/IEC 18181-1 A.3: small, 5 bits of height / 8 - 1, the ratio 1:1; then two all_default flags.
    [Fact]
    public void A_default_image_header_is_as_short_as_it_can_be()
    {
        var writer = new JxlBitWriter();
        JxlHeaderFields.WriteImageHeader(writer, new JxlCodecMetadata(16, 16, DefaultImage, JxlCustomTransform.Default));

        Assert.Equal(16 + 9 + 2, writer.Position);
        writer.ZeroPadToByte();
        Assert.Equal([0xFF, 0x0A, 0b0100_0011, 0b110], writer.Written.ToArray());
    }

    public static TheoryData<string> Images => [.. ImageRecords.Keys];

    [Theory]
    [MemberData(nameof(Images))]
    public void An_image_record_is_read_back(string name) =>
        AssertReadBack(new JxlCodecMetadata(34, 21, ImageRecords[name], JxlCustomTransform.Default));

    [Fact]
    public void A_custom_transform_is_read_back()
    {
        JxlCustomTransform standard = JxlCustomTransform.Default;
        JxlCustomTransform[] transforms =
        [
            standard with
            {
                InverseMatrix = [1, 0, 0, 0, 1, 0, 0, 0, 1],
                OpsinBiases = [0.5f, 0.25f, 0],
                QuantBiases = [1, 1, 1, 0.5f],
            },
            standard with
            {
                Upsampling2Weights = [.. Enumerable.Range(0, 15).Select(i => i / 16f)],
                Upsampling8Weights = [.. Enumerable.Range(0, 210).Select(i => i / 256f)],
            },
            standard with
            {
                Upsampling4Weights = [.. Enumerable.Range(0, 55).Select(i => -i / 64f)],
            },
        ];

        Assert.All(transforms, transform => AssertReadBack(new JxlCodecMetadata(34, 21, DefaultImage, transform)));
    }

    public static TheoryData<string> Frames => [.. FrameRecords.Keys];

    [Theory]
    [MemberData(nameof(Frames))]
    public void A_frame_record_is_read_back(string name)
    {
        var (image, change) = FrameRecords[name];
        var codec = new JxlCodecMetadata(300, 200, ImageRecords[image], JxlCustomTransform.Default);
        JxlFrameHeader header = change(JxlFrameHeader.Read(JxlFields.Defaults, codec, isPreview: false));
        var writer = new JxlBitWriter();

        JxlHeaderFields.WriteFrameHeader(writer, header, codec);

        JxlBitReader reader = Read(writer);
        AssertContent(header, JxlFrameHeader.Read(JxlFields.Reading(reader), codec, isPreview: false));
        Assert.Equal(writer.Position, (reader.Position + 7) / 8 * 8);
    }

    [Fact]
    public void A_value_its_header_field_cannot_hold_is_refused()
    {
        var codec = new JxlCodecMetadata(300, 200, DefaultImage, JxlCustomTransform.Default);
        JxlFrameHeader header = Modular(JxlFrameHeader.Read(JxlFields.Defaults, codec, isPreview: false));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            JxlHeaderFields.WriteFrameHeader(new JxlBitWriter(), header with { GroupSizeShift = 4 }, codec)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            JxlHeaderFields.WriteImageHeader(new JxlBitWriter(), codec with { Height = 0 })
        );
    }

    [Fact]
    public void A_default_frame_header_is_one_bit()
    {
        var codec = new JxlCodecMetadata(300, 200, ImageRecords["alpha"], JxlCustomTransform.Default);
        var writer = new JxlBitWriter();
        JxlHeaderFields.WriteFrameHeader(writer, JxlFrameHeader.Read(JxlFields.Defaults, codec, isPreview: false), codec);

        Assert.Equal(1, writer.Position);
    }

    [Fact]
    public void A_table_of_contents_is_read_back()
    {
        int[] sizes = [0, 1023, 1024, 17407, 17408, 4211711, 4211712, (1 << 30) + 4211711];
        var writer = new JxlBitWriter();
        writer.WriteBits(0b11, 2);
        JxlHeaderFields.WriteToc(writer, sizes);

        // A bit for the permutation and the padding end the first byte.
        Assert.Equal(8 + (2 * (2 + 10)) + (2 * (2 + 14)) + (2 * (2 + 22)) + (2 * (2 + 30)), writer.Position);
        JxlBitReader reader = Read(writer);
        reader.Skip(2);
        JxlToc toc = JxlToc.Read(reader, sizes.Length, new JxlDecodeBudget(DecodeLimits.Default));
        Assert.Equal(sizes, Array.ConvertAll(toc.Sizes, size => (int)size));
        Assert.Equal(Enumerable.Range(0, sizes.Length), toc.Ids);
    }

    public static TheoryData<string> Cases => [.. JxlEncodeCorpusIds()];

    // The image header up to the ICC stream, then the frame header and its table of contents, bit for bit. libjxl writes a
    // lossless picture over 2048 pixels as it streams, so its table begins with a permutation, which this encoder never
    // writes; the sizes after it are compared all the same.
    [Theory]
    [MemberData(nameof(Cases))]
    public void The_headers_of_a_reference_file_are_written_back(string id)
    {
        byte[] file = ReadCodestream(id);
        JxlHeaderInfo info = JxlHeader.Read(file, Limits);
        long iccStart = JxlHeader.ReadLayout(file).IccStreamStart;
        var writer = new JxlBitWriter();
        JxlHeaderFields.WriteImageHeader(writer, info.Codec);
        Assert.Equal(iccStart, writer.Position);
        AssertSameBits(file, writer);

        byte[] frame = file[(int)info.FirstFrameOffset..];
        var reader = new JxlBitReader(frame);
        JxlFrameHeader header = JxlFrameHeader.Read(JxlFields.Reading(reader), info.Codec, isPreview: false);
        long tocStart = reader.Position;
        long entries = JxlToc.Entries(header.Dimensions(info.Codec), header.Passes.NumPasses);
        JxlToc toc = JxlToc.Read(reader, entries, new JxlDecodeBudget(DecodeLimits.Default));
        int end = (int)(reader.Position / 8);
        writer = new JxlBitWriter();
        JxlHeaderFields.WriteFrameHeader(writer, header, info.Codec);
        Assert.Equal(tocStart, writer.Position);
        JxlHeaderFields.WriteToc(writer, Array.ConvertAll(toc.Sizes, size => (int)size));

        byte[] written = writer.Written.ToArray();
        bool isPermuted = !toc.Ids.SequenceEqual(Enumerable.Range(0, toc.Ids.Length));
        Assert.Equal(id == "lossless-wide-e7", isPermuted);
        if (isPermuted)
        {
            int sizes = written.Length - ((int)(tocStart / 8) + 1);
            Assert.Equal(frame[(end - sizes)..end], written[^sizes..]);
            writer = new JxlBitWriter();
            JxlHeaderFields.WriteFrameHeader(writer, header, info.Codec);
            AssertSameBits(frame, writer);
        }
        else
        {
            Assert.Equal(frame[..end], written);
        }
    }

    // LoopFilterFromParams.
    [Theory]
    [MemberData(nameof(Cases))]
    public void The_filters_are_the_reference_ones(string id)
    {
        JsonElement entry = JxlEncodeCorpus.Case(id);
        byte[] file = ReadCodestream(id);
        JxlHeaderInfo info = JxlHeader.Read(file, Limits);
        var reader = new JxlBitReader(file.AsMemory((int)info.FirstFrameOffset));
        JxlFrameHeader header = JxlFrameHeader.Read(JxlFields.Reading(reader), info.Codec, isPreview: false);

        var parameters = new JxlEncoderParameters(
            Enum.Parse<JxlFrameKind>(entry.GetProperty("kind").GetString()!, ignoreCase: true),
            entry.TryGetProperty("distance", out JsonElement distance) ? distance.GetSingle() : 0,
            entry.GetProperty("effort").GetInt32()
        );

        Assert.Equal(
            (header.LoopFilter.Gaborish, header.LoopFilter.EpfIterations),
            (parameters.Gaborish, parameters.EpfIterations)
        );
    }

    private static JxlImageMetadata DefaultImage { get; } = JxlImageMetadata.Read(JxlFields.Defaults, out _);

    // What an image says that no field's default says, by name.
    private static Dictionary<string, JxlImageMetadata> ImageRecords { get; } = MakeImages();

    private static Dictionary<string, JxlImageMetadata> MakeImages()
    {
        JxlImageMetadata image = DefaultImage with { AllDefault = false };
        JxlImageMetadata exact = image with { XybEncoded = false };
        JxlExtraChannelInfo alpha = JxlExtraChannelInfo.Read(JxlFields.Defaults);
        var depth16 = new JxlBitDepth(false, 16, 0);
        JxlColorEncoding srgb = JxlColorEncoding.Srgb;
        var images = new Dictionary<string, JxlImageMetadata>
        {
            ["default"] = DefaultImage,
            ["lossless"] = exact,
            ["ten bits"] = image with { BitDepth = new JxlBitDepth(false, 10, 0) },
            ["sixteen bits"] = exact with { BitDepth = depth16, Modular16BitBufferSufficient = false },
            ["float"] = image with { BitDepth = new JxlBitDepth(true, 32, 8) },
            ["half"] = image with { BitDepth = new JxlBitDepth(true, 16, 5) },
            ["alpha"] = exact with { ExtraChannels = [alpha] },
            ["alpha of sixteen bits"] = image with { ExtraChannels = [alpha with { BitDepth = depth16 }] },
            ["animation"] = image with { Animation = new JxlAnimationHeader(1000, 1, 0, false) },
            ["animation with alpha"] = exact with
            {
                ExtraChannels = [alpha],
                Animation = new JxlAnimationHeader(30000, 1001, 7, false),
            },
            ["animation with timecodes"] = image with { Animation = new JxlAnimationHeader(24, 1, 70000, true) },
            ["intrinsic size"] = image with { IntrinsicSize = (640, 480) },
            ["preview"] = image with { PreviewSize = (320, 200) },
            ["preview off eighths"] = image with { PreviewSize = (65, 1345) },
            ["tone mapping"] = image with { ToneMapping = new JxlToneMappingInfo(4000, 0.5f, true, 0.25f) },
            ["two extra channels"] = image with
            {
                ExtraChannels =
                [
                    alpha with
                    {
                        AlphaAssociated = true,
                        Name = "Dur\u00e9e",
                    },
                    alpha with
                    {
                        Type = JxlExtraChannelType.Depth,
                        DimShift = 3,
                    },
                ],
            },
            ["every other extra channel"] = image with
            {
                ExtraChannels =
                [
                    alpha with
                    {
                        Type = JxlExtraChannelType.SpotColor,
                        SpotColor = [1, 0.5f, 0.25f, 2],
                        Name = new string('s', 20),
                    },
                    alpha with
                    {
                        Type = JxlExtraChannelType.SelectionMask,
                        DimShift = 1,
                        Name = new string('m', 1071),
                    },
                    alpha with
                    {
                        Type = JxlExtraChannelType.Black,
                    },
                    alpha with
                    {
                        Type = JxlExtraChannelType.Cfa,
                        CfaChannel = 30,
                    },
                    alpha with
                    {
                        Type = JxlExtraChannelType.Thermal,
                    },
                ],
            },
        };
        for (int orientation = 2; orientation <= 8; orientation++)
        {
            images[$"orientation {orientation}"] = image with { Orientation = orientation };
        }

        (string Name, JxlColorEncoding Encoding)[] colors =
        [
            ("gray", srgb with { ColorSpace = JxlColorSpace.Gray }),
            ("profile", srgb with { WantIcc = true }),
            ("gray profile", srgb with { WantIcc = true, ColorSpace = JxlColorSpace.Gray }),
            ("profile of an unknown space", srgb with { WantIcc = true, ColorSpace = JxlColorSpace.Unknown }),
            ("P3", srgb with { Primaries = JxlPrimaries.P3 }),
            ("PQ", srgb with { Primaries = JxlPrimaries.Bt2100, Transfer = JxlTransfer.Pq }),
            ("perceptual DCI", srgb with { WhitePoint = JxlWhitePoint.Dci, RenderingIntent = JxlRenderingIntent.Perceptual }),
            (
                "custom",
                srgb with
                {
                    WhitePoint = JxlWhitePoint.Custom,
                    White = new JxlCustomXy(345700, 358500),
                    Primaries = JxlPrimaries.Custom,
                    Red = new JxlCustomXy(734700, 265300),
                    Green = new JxlCustomXy(-159600, 1840400),
                    Blue = new JxlCustomXy(36600, -100),
                    Transfer = JxlTransfer.Gamma,
                    Gamma = 5555556,
                }
            ),
            (
                "XYB",
                srgb with
                {
                    ColorSpace = JxlColorSpace.Xyb,
                    Transfer = JxlTransfer.Gamma,
                    Gamma = 3333333,
                    RenderingIntent = JxlRenderingIntent.Absolute,
                }
            ),
        ];
        foreach (var (name, encoding) in colors)
        {
            images[name] = exact with { ColorEncoding = encoding };
        }

        return images;
    }

    // A frame of an image of 300 x 200, as a change to the one whose fields all have their defaults.
    private static Dictionary<string, (string Image, Func<JxlFrameHeader, JxlFrameHeader> Change)> FrameRecords { get; } =
        new()
        {
            ["default"] = ("default", frame => frame),
            ["lossless"] = ("lossless", frame => Modular(frame)),
            ["lossless with small groups"] = ("alpha", frame => Modular(frame) with { GroupSizeShift = 0 }),
            ["quantiser scales"] = ("alpha of sixteen bits", frame => frame with { XQmScale = 5, BQmScale = 1 }),
            ["filters"] = (
                "default",
                frame => frame with { LoopFilter = frame.LoopFilter with { Gaborish = false, EpfIterations = 1 } }
            ),
            ["custom filters"] = (
                "default",
                frame =>
                    frame with
                    {
                        LoopFilter = frame.LoopFilter with
                        {
                            GaborishWeights = [0.5f, 0.25f, 0.125f, 0.5f, 0.25f, 0.125f],
                            EpfSharpLut = [0, 0.5f, 1, 1.5f, 2, 2.5f, 3, 3.5f],
                            EpfChannelScale = [1, 2, 3],
                            EpfPass1ZeroFlush = 0.5f,
                            EpfPass2ZeroFlush = 0.625f,
                            EpfQuantMul = 0.375f,
                            EpfPass0SigmaScale = 0.75f,
                            EpfPass2SigmaScale = 7,
                            EpfBorderSadMul = 0.875f,
                        },
                    }
            ),
            ["custom filters of a modular frame"] = (
                "default",
                frame => Modular(frame) with { LoopFilter = frame.LoopFilter with { EpfIterations = 3, EpfSigmaForModular = 2 } }
            ),
            ["subsampled YCbCr"] = (
                "lossless",
                frame =>
                    frame with
                    {
                        ColorTransform = JxlColorTransform.YCbCr,
                        ChromaSubsampling = new JxlChromaSubsampling([0, 1, 0]),
                        Flags = JxlFrameHeader.SkipAdaptiveDcSmoothing,
                        XQmScale = 2,
                        BQmScale = 2,
                    }
            ),
            ["animation frame"] = (
                "animation with alpha",
                frame =>
                    Modular(frame) with
                    {
                        Duration = 40,
                        IsLast = false,
                        SaveAsReference = 1,
                        SaveBeforeColorTransform = true,
                    }
            ),
            ["last animation frame"] = ("animation", frame => frame with { Duration = 1000 }),
            ["frame with a timecode"] = ("animation with timecodes", frame => frame with { Duration = 1, Timecode = 0x01020304 }),
            ["cropped frame"] = (
                "animation with alpha",
                frame =>
                    Modular(frame) with
                    {
                        CustomSizeOrOrigin = true,
                        X0 = -3,
                        Y0 = 20,
                        XSize = 250,
                        YSize = 3000,
                        Blending = new JxlBlendingInfo(JxlBlendMode.Blend, 0, true, 2),
                        ExtraChannelBlending = [new JxlBlendingInfo(JxlBlendMode.Mul, 0, true, 1)],
                        IsLast = false,
                    }
            ),
            ["crop that covers the image"] = (
                "default",
                frame =>
                    frame with
                    {
                        CustomSizeOrOrigin = true,
                        X0 = -1,
                        XSize = 301,
                        YSize = 200,
                        IsLast = false,
                        SaveBeforeColorTransform = true,
                        Name = "layer",
                    }
            ),
            ["reference frame"] = (
                "default",
                frame =>
                    frame with
                    {
                        FrameType = JxlFrameType.ReferenceOnly,
                        ExtraChannelBlending = [],
                        CustomSizeOrOrigin = true,
                        XSize = 64,
                        YSize = 64,
                        IsLast = false,
                        SaveAsReference = 3,
                        SaveBeforeColorTransform = true,
                    }
            ),
            ["LF frame"] = (
                "default",
                frame =>
                    Modular(frame) with
                    {
                        FrameType = JxlFrameType.Dc,
                        DcLevel = 2,
                        IsLast = false,
                        SaveBeforeColorTransform = true,
                    }
            ),
            ["frame over an LF frame"] = ("alpha", frame => frame with { Flags = JxlFrameHeader.UseDcFrame }),
            ["progressive frame"] = ("default", frame => frame with { Passes = new JxlPasses(3, 2, [2, 1, 0], [4, 2], [0, 1]) }),
            ["upsampled frame"] = ("two extra channels", frame => frame with { Upsampling = 2, ExtraChannelUpsampling = [4, 8] }),
        };

    private static JxlFrameHeader Modular(JxlFrameHeader frame) =>
        frame with
        {
            Encoding = JxlFrameEncoding.Modular,
            XQmScale = 2,
            BQmScale = 2,
            LoopFilter = frame.LoopFilter with { Gaborish = false, EpfIterations = 0 },
        };

    private static IEnumerable<string> JxlEncodeCorpusIds()
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(JxlEncodeCorpus.Root, "encode.json")));
        return
        [
            .. document.RootElement.GetProperty("cases").EnumerateArray().Select(entry => entry.GetProperty("id").GetString()!),
        ];
    }

    private static byte[] ReadCodestream(string id)
    {
        using IByteSource source = ByteSource.FromMemory(JxlEncodeCorpus.Encoded(id));
        JxlCodestream codestream = JxlCodestream.Open(source, Limits, CancellationToken.None);
        byte[] bytes = new byte[codestream.Length];
        codestream.Fetch(0, bytes);
        return bytes;
    }

    private static JxlBitReader Read(JxlBitWriter writer)
    {
        writer.ZeroPadToByte();
        return new JxlBitReader(writer.Written.ToArray());
    }

    private static void AssertReadBack(JxlCodecMetadata metadata)
    {
        var writer = new JxlBitWriter();
        JxlHeaderFields.WriteImageHeader(writer, metadata);
        long end = writer.Position;
        JxlBitReader reader = Read(writer);

        Assert.Equal(0x0AFFu, reader.ReadBits(16));
        var fields = JxlFields.Reading(reader);
        var (width, height) = JxlImageMetadata.ReadSize(fields);
        JxlImageMetadata image = JxlImageMetadata.Read(fields, out _);
        AssertContent(metadata, new JxlCodecMetadata(width, height, image, JxlCustomTransform.Read(fields, image.XybEncoded)));
        Assert.Equal(end, reader.Position);
    }

    // An array in a record compares by reference, so equal records are compared member by member.
    private static void AssertContent(object expected, object actual) => Assert.Equivalent(expected, actual, strict: true);

    private static void AssertSameBits(ReadOnlyMemory<byte> file, JxlBitWriter writer)
    {
        long count = writer.Position;
        JxlBitReader actual = Read(writer);
        var expected = new JxlBitReader(file);
        while (actual.Position < count)
        {
            int bits = (int)Math.Min(8, count - actual.Position);
            Assert.True(expected.Peek(bits) == actual.Peek(bits), $"The bits from {actual.Position} on differ.");
            expected.Skip(bits);
            actual.Skip(bits);
        }
    }
}

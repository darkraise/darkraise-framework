using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Dds;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using RectI = Darkraise.Imaging.Primitives.RectI;
using SizeI = Darkraise.Imaging.Primitives.SizeI;

namespace Darkraise.Imaging.Tests.Codecs.Dds;

public sealed class DdsCodecTests
{
    private const uint R8Unorm = 61;

    private static readonly DdsCodec Codec = new();

    // ---------------------------------------------------------------- block formats outside Pillow's reach

    // Mode 11 (bits 00011): one region, six 10-bit endpoints stored untransformed; zero indices pick endpoint 0.
    private static byte[] Bc6hMode11(int red, int green, int blue)
    {
        UInt128 bits = 0b00011;
        int position = 5;
        foreach (int endpoint in new[] { red, green, blue, red, green, blue })
        {
            bits |= (UInt128)(uint)(endpoint & 0x3FF) << position;
            position += 10;
        }
        byte[] block = new byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(block, (ulong)bits);
        BinaryPrimitives.WriteUInt64LittleEndian(block.AsSpan(8), (ulong)(bits >> 64));
        return block;
    }

    private static ushort[] Halves(PixelBuffer buffer) =>
        [.. System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(DdsFixture.Bytes(buffer))];

    // The D3D unquantisation: a signed 10-bit endpoint v becomes ((|v| << 15) + 0x4000) >> 9, saturating at 511, then
    // * 31 >> 5 with the sign as the half's sign bit; an unsigned one ((v << 16) + 0x8000) >> 10, then * 31 >> 6.
    [Theory]
    [InlineData(96, true, 1, -1, 511, 0x005D, 0x805D, 0x7BFF)]
    [InlineData(96, true, 0, -511, -512, 0x0000, 0xFBFF, 0xFBFF)]
    [InlineData(95, false, 1, 0x3FF, 0, 0x002E, 0x7BFF, 0x0000)]
    public void Bc6h_endpoints_unquantise_with_their_sign(
        uint dxgi,
        bool isSigned,
        int red,
        int green,
        int blue,
        int expectedRed,
        int expectedGreen,
        int expectedBlue
    )
    {
        using PixelBuffer buffer = DdsFixture.Decode(DdsFixture.Dx10(dxgi, 4, 4, Bc6hMode11(red, green, blue)));

        Assert.Equal(PixelFormat.RgbaHalf, buffer.Format);
        Assert.Equal(
            isSigned ? "BC6H_SF16" : "BC6H_UF16",
            DdsFixture.Describe(DdsFixture.Dx10(dxgi, 4, 4, new byte[16])).FormatName
        );
        ushort[] halves = Halves(buffer);
        for (int p = 0; p < 16; p++)
            Assert.Equal(
                [(ushort)expectedRed, (ushort)expectedGreen, (ushort)expectedBlue, (ushort)0x3C00],
                halves[(p * 4)..((p * 4) + 4)]
            );
    }

    [Fact]
    public void Bc6h_signed_endpoints_mirror_in_the_sign_bit()
    {
        foreach (int value in new[] { 1, 37, 200, 510 })
        {
            using PixelBuffer positive = DdsFixture.Decode(DdsFixture.Dx10(96, 4, 4, Bc6hMode11(value, value, value)));
            using PixelBuffer negative = DdsFixture.Decode(DdsFixture.Dx10(96, 4, 4, Bc6hMode11(-value, -value, -value)));
            ushort[] plus = Halves(positive);
            ushort[] minus = Halves(negative);
            for (int i = 0; i < plus.Length; i++)
                Assert.Equal(i % 4 == 3 ? plus[i] : (ushort)(plus[i] | 0x8000), minus[i]);
            Assert.True((Half)BitConverter.UInt16BitsToHalf(plus[0]) > (Half)0, $"{value}");
        }
    }

    [Theory]
    [InlineData(95, 0b10011)]
    [InlineData(96, 0b10111)]
    [InlineData(95, 0b11011)]
    [InlineData(96, 0b11111)]
    public void Bc6h_reserved_modes_decode_as_opaque_black(uint dxgi, byte mode)
    {
        byte[] block = [mode, .. Enumerable.Range(1, 15).Select(i => (byte)(i * 37))];

        using PixelBuffer buffer = DdsFixture.Decode(DdsFixture.Dx10(dxgi, 4, 4, block));

        ushort[] halves = Halves(buffer);
        for (int p = 0; p < 16; p++)
            Assert.Equal([0, 0, 0, 0x3C00], halves[(p * 4)..((p * 4) + 4)]);
    }

    [Fact]
    public void Bc7_reserved_mode_decodes_as_transparent_black()
    {
        using PixelBuffer buffer = DdsFixture.Decode(DdsFixture.Dx10(98, 5, 3, new byte[32]));

        Assert.Equal(PixelFormat.Rgba8, buffer.Format);
        Assert.Equal((5, 3), (buffer.Width, buffer.Height));
        Assert.All(DdsFixture.Bytes(buffer), b => Assert.Equal(0, b));
    }

    // A signed endpoint is shifted by 128 before interpolating, so a SNORM block decodes as the UNORM block whose
    // endpoints have their top bit flipped.
    [Theory]
    [InlineData(0x7F, 0x80)]
    [InlineData(0x80, 0x7F)]
    [InlineData(0x10, 0xF0)]
    [InlineData(0xC3, 0x81)]
    public void Bc4_snorm_is_unorm_shifted_by_128(byte red0, byte red1)
    {
        byte[] indices = [0x88, 0xC6, 0xFA, 0x05, 0x77, 0x3E];
        byte[] signedBlock = [red0, red1, .. indices];
        byte[] unsignedBlock = [(byte)(red0 ^ 0x80), (byte)(red1 ^ 0x80), .. indices];

        using PixelBuffer signedBuffer = DdsFixture.Decode(DdsFixture.Dx10(81, 4, 4, signedBlock));
        using PixelBuffer unsignedBuffer = DdsFixture.Decode(DdsFixture.Dx10(80, 4, 4, unsignedBlock));

        Assert.Equal(PixelFormat.Gray8, signedBuffer.Format);
        Assert.Equal(DdsFixture.Bytes(unsignedBuffer), DdsFixture.Bytes(signedBuffer));
        using PixelBuffer legacy = DdsFixture.Decode(DdsFixture.FourCcFile("BC4S", 4, 4, signedBlock));
        Assert.Equal(DdsFixture.Bytes(signedBuffer), DdsFixture.Bytes(legacy));
    }

    [Fact]
    public void Bc5_snorm_fills_blue_with_the_shifted_zero()
    {
        byte[] channel = [0x7F, 0x80, 0x88, 0xC6, 0xFA, 0x05, 0x77, 0x3E];
        byte[] block = [.. channel, .. channel];

        using PixelBuffer snorm = DdsFixture.Decode(DdsFixture.Dx10(84, 4, 4, block));
        using PixelBuffer unorm = DdsFixture.Decode(DdsFixture.Dx10(83, 4, 4, block));

        Assert.Equal(PixelFormat.Rgb8, snorm.Format);
        byte[] s = DdsFixture.Bytes(snorm);
        byte[] u = DdsFixture.Bytes(unorm);
        for (int p = 0; p < 16; p++)
        {
            Assert.Equal(128, s[(p * 3) + 2]);
            Assert.Equal(0, u[(p * 3) + 2]);
            Assert.Equal(s[p * 3], s[(p * 3) + 1]);
        }
    }

    // DXT2 and DXT4 store premultiplied colour in the BC2 and BC3 layouts: the same samples, labelled premultiplied.
    [Theory]
    [InlineData("DXT2", "DXT3")]
    [InlineData("DXT4", "DXT5")]
    public void Premultiplied_fourccs_decode_as_their_straight_twins(string premultiplied, string straight)
    {
        byte[] block = [0x10, 0x32, 0x54, 0x76, 0x98, 0xBA, 0xDC, 0xFE, 0x1F, 0xF8, 0xE0, 0x07, 0x1B, 0x6C, 0xB1, 0xE4];

        using PixelBuffer actual = DdsFixture.Decode(DdsFixture.FourCcFile(premultiplied, 4, 4, block));
        using PixelBuffer expected = DdsFixture.Decode(DdsFixture.FourCcFile(straight, 4, 4, block));

        Assert.Equal(AlphaMode.Premultiplied, actual.Format.AlphaMode);
        Assert.Equal(
            new PixelFormat(
                expected.Format.ColorModel,
                expected.Format.SampleType,
                AlphaMode.Premultiplied,
                expected.Format.ChannelOrder
            ),
            actual.Format
        );
        Assert.Equal(DdsFixture.Bytes(expected), DdsFixture.Bytes(actual));
        Assert.Equal(premultiplied, DdsFixture.Describe(DdsFixture.FourCcFile(premultiplied, 4, 4, block)).FormatName);
    }

    // ---------------------------------------------------------------- uncompressed formats

    private static byte[] HalfBytes(params float[] values) =>
        [.. values.SelectMany(v => BitConverter.GetBytes(BitConverter.HalfToUInt16Bits((Half)v)))];

    private static byte[] FloatBytes(params float[] values) => [.. values.SelectMany(BitConverter.GetBytes)];

    private static byte[] U16(params ushort[] values) => [.. values.SelectMany(v => BitConverter.GetBytes(v))];

    private static byte[] U32(params uint[] values) => [.. values.SelectMany(v => BitConverter.GetBytes(v))];

    private static byte[] Sequence(int count) => [.. Enumerable.Range(1, count).Select(i => (byte)(i * 11))];

    // Each a 2x1 image: the file, its expected output format, its expected output bytes and its format name.
    private static readonly Dictionary<string, (byte[] File, PixelFormat Format, byte[] Expected, string Name)> PixelCases = new()
    {
        ["dx10 rgba16"] = (DdsFixture.Dx10(11, 2, 1, Sequence(16)), PixelFormat.Rgba16, Sequence(16), "R16G16B16A16_UNORM"),
        ["dx10 rgba half"] = (
            DdsFixture.Dx10(10, 2, 1, HalfBytes(0.5f, -1, 2, 1, 0, 65504, -0.25f, 0)),
            PixelFormat.RgbaHalf,
            HalfBytes(0.5f, -1, 2, 1, 0, 65504, -0.25f, 0),
            "R16G16B16A16_FLOAT"
        ),
        ["dx10 rgba float"] = (
            DdsFixture.Dx10(2, 2, 1, FloatBytes(0.5f, -1, 2, 1, 0, 1e6f, -0.25f, 0)),
            PixelFormat.RgbaFloat,
            FloatBytes(0.5f, -1, 2, 1, 0, 1e6f, -0.25f, 0),
            "R32G32B32A32_FLOAT"
        ),
        ["dx10 rgb float"] = (
            DdsFixture.Dx10(6, 2, 1, FloatBytes(0.5f, -1, 2, 3, 4, 5)),
            PixelFormat.RgbaFloat,
            FloatBytes(0.5f, -1, 2, 1, 3, 4, 5, 1),
            "R32G32B32_FLOAT"
        ),
        ["dx10 rg float"] = (
            DdsFixture.Dx10(16, 2, 1, FloatBytes(0.5f, -1, 2, 3)),
            PixelFormat.RgbaFloat,
            FloatBytes(0.5f, -1, 0, 1, 2, 3, 0, 1),
            "R32G32_FLOAT"
        ),
        ["dx10 r float"] = (
            DdsFixture.Dx10(41, 2, 1, FloatBytes(0.25f, -3)),
            PixelFormat.RgbaFloat,
            FloatBytes(0.25f, 0.25f, 0.25f, 1, -3, -3, -3, 1),
            "R32_FLOAT"
        ),
        ["dx10 rg half"] = (
            DdsFixture.Dx10(34, 2, 1, HalfBytes(0.5f, -2, 1, 4)),
            PixelFormat.RgbaHalf,
            HalfBytes(0.5f, -2, 0, 1, 1, 4, 0, 1),
            "R16G16_FLOAT"
        ),
        ["dx10 r half"] = (
            DdsFixture.Dx10(54, 2, 1, HalfBytes(0.25f, 8)),
            PixelFormat.RgbaHalf,
            HalfBytes(0.25f, 0.25f, 0.25f, 1, 8, 8, 8, 1),
            "R16_FLOAT"
        ),
        ["dx10 r16"] = (DdsFixture.Dx10(56, 2, 1, U16(0x1234, 0xFEDC)), PixelFormat.Gray16, U16(0x1234, 0xFEDC), "R16_UNORM"),
        ["dx10 rg16"] = (
            DdsFixture.Dx10(35, 2, 1, U16(0x0102, 0x0304, 0x0506, 0x0708)),
            PixelFormat.Rgb16,
            U16(0x0102, 0x0304, 0, 0x0506, 0x0708, 0),
            "R16G16_UNORM"
        ),
        ["dx10 a8"] = (DdsFixture.Dx10(65, 2, 1, [0x40, 0xC0]), PixelFormat.Rgba8, [0, 0, 0, 0x40, 0, 0, 0, 0xC0], "A8_UNORM"),
        ["dx10 r10g10b10a2"] = (
            DdsFixture.Dx10(24, 2, 1, U32(0x3FFu | (0x200u << 20) | (2u << 30), (0x3FFu << 10) | (1u << 20) | (3u << 30))),
            PixelFormat.Rgba16,
            U16(0xFFFF, 0, 0x8020, 0xAAAA, 0, 0xFFFF, 0x0040, 0xFFFF),
            "R10G10B10A2_UNORM"
        ),
        ["dx10 b5g6r5"] = (
            DdsFixture.Dx10(85, 2, 1, U16(0xF800, 0x07E0)),
            PixelFormat.Rgba8,
            [255, 0, 0, 255, 0, 255, 0, 255],
            "B5G6R5_UNORM"
        ),
        ["dx10 b5g5r5a1"] = (
            DdsFixture.Dx10(86, 2, 1, U16(0xFC00, 0x001F)),
            PixelFormat.Rgba8,
            [255, 0, 0, 255, 0, 0, 255, 0],
            "B5G5R5A1_UNORM"
        ),
        ["dx10 b4g4r4a4"] = (
            DdsFixture.Dx10(115, 2, 1, U16(0x1234, 0xF0F0)),
            PixelFormat.Rgba8,
            [0x22, 0x33, 0x44, 0x11, 0, 255, 0, 255],
            "B4G4R4A4_UNORM"
        ),
        ["dx10 b8g8r8x8"] = (
            DdsFixture.Dx10(88, 2, 1, [1, 2, 3, 9, 4, 5, 6, 0]),
            PixelFormat.Bgra8,
            [1, 2, 3, 255, 4, 5, 6, 255],
            "B8G8R8X8_UNORM"
        ),
        ["legacy l16"] = (
            DdsFixture.Legacy(2, 1, DdsFixture.Luminance, U16(0x1234, 0xFEDC), bitCount: 16, red: 0xFFFF),
            PixelFormat.Gray16,
            U16(0x1234, 0xFEDC),
            "L16"
        ),
        ["legacy a16b16g16r16"] = (
            DdsFixture.FourCcFile(36, 2, 1, Sequence(16)),
            PixelFormat.Rgba16,
            Sequence(16),
            "A16B16G16R16"
        ),
        ["legacy a16b16g16r16f"] = (
            DdsFixture.FourCcFile(113, 2, 1, HalfBytes(0.5f, -1, 2, 1, 0, 3, -0.25f, 0)),
            PixelFormat.RgbaHalf,
            HalfBytes(0.5f, -1, 2, 1, 0, 3, -0.25f, 0),
            "A16B16G16R16F"
        ),
        ["legacy r16f"] = (
            DdsFixture.FourCcFile(111, 2, 1, HalfBytes(0.25f, 8)),
            PixelFormat.RgbaHalf,
            HalfBytes(0.25f, 0.25f, 0.25f, 1, 8, 8, 8, 1),
            "R16F"
        ),
        ["legacy r32f"] = (
            DdsFixture.FourCcFile(114, 2, 1, FloatBytes(0.25f, -3)),
            PixelFormat.RgbaFloat,
            FloatBytes(0.25f, 0.25f, 0.25f, 1, -3, -3, -3, 1),
            "R32F"
        ),
        ["legacy a8"] = (
            DdsFixture.Legacy(2, 1, DdsFixture.AlphaOnly, [0x40, 0xC0], bitCount: 8, alpha: 0xFF),
            PixelFormat.Rgba8,
            [0, 0, 0, 0x40, 0, 0, 0, 0xC0],
            "A8"
        ),
        ["legacy a4l4"] = (
            DdsFixture.Legacy(
                2,
                1,
                DdsFixture.Luminance | DdsFixture.AlphaPixels,
                [0x5A, 0xF0],
                bitCount: 8,
                red: 0x0F,
                alpha: 0xF0
            ),
            PixelFormat.GrayAlpha8,
            [170, 85, 0, 255],
            "A4L4"
        ),
        ["legacy r5g6b5"] = (
            DdsFixture.Legacy(2, 1, DdsFixture.Rgb, U16(0x07E0, 0x001F), bitCount: 16, red: 0xF800, green: 0x07E0, blue: 0x001F),
            PixelFormat.Rgba8,
            [0, 255, 0, 255, 0, 0, 255, 255],
            "R5G6B5"
        ),
        // An alpha mask without an alpha flag is padding: the pixel is opaque.
        ["legacy x1r5g5b5"] = (
            DdsFixture.Legacy(
                2,
                1,
                DdsFixture.Rgb,
                U16(0x8000, 0x7C1F),
                bitCount: 16,
                red: 0x7C00,
                green: 0x03E0,
                blue: 0x001F,
                alpha: 0x8000
            ),
            PixelFormat.Rgba8,
            [0, 0, 0, 255, 255, 0, 255, 255],
            "R5G5B5"
        ),
    };

    public static IEnumerable<TheoryDataRow<string>> PixelCaseNames() =>
        PixelCases.Keys.Select(k => new TheoryDataRow<string>(k));

    [Theory]
    [MemberData(nameof(PixelCaseNames))]
    public void Uncompressed_formats_decode_to_their_output_format(string name)
    {
        var (file, format, expected, formatName) = PixelCases[name];

        using PixelBuffer buffer = DdsFixture.Decode(file);

        Assert.Equal(format, buffer.Format);
        Assert.Equal(expected, DdsFixture.Bytes(buffer));
        DdsTextureInfo texture = DdsFixture.Describe(file);
        Assert.Equal(formatName, texture.FormatName);
        Assert.False(texture.IsBlockCompressed);
    }

    // ---------------------------------------------------------------- layout, frame order and Describe

    private static IEnumerable<(int Item, int Face, int Mip, int Slice, int Size)> CubeArrayOrder()
    {
        for (int item = 0; item < 2; item++)
        for (int face = 0; face < 6; face++)
        for (int mip = 0; mip < 3; mip++)
            yield return (item, face, mip, 0, 4 >> mip);
    }

    private static byte[] CubeArray() =>
        DdsFixture.Dx10(
            R8Unorm,
            4,
            4,
            DdsFixture.FramesFilled(CubeArrayOrder().Select(s => (s.Size, s.Size))),
            misc: 4,
            arraySize: 2,
            mips: 3
        );

    private static readonly (int Mip, int Slice, int Size)[] VolumeOrder =
    [
        (0, 0, 4),
        (0, 1, 4),
        (0, 2, 4),
        (0, 3, 4),
        (1, 0, 2),
        (1, 1, 2),
        (2, 0, 1),
    ];

    private static byte[] VolumeFile() =>
        DdsFixture.Dx10(
            R8Unorm,
            4,
            4,
            DdsFixture.FramesFilled(VolumeOrder.Select(s => (s.Size, s.Size))),
            resource: 4,
            mips: 3,
            depth: 4
        );

    [Fact]
    public void Cube_array_lists_items_then_faces_then_mips()
    {
        DdsTextureInfo texture = DdsFixture.Describe(CubeArray());

        Assert.Equal(DdsDimension.Cube, texture.Dimension);
        Assert.Equal(
            (4, 4, 1, 3, 6, 2),
            (texture.Width, texture.Height, texture.Depth, texture.MipCount, texture.FaceCount, texture.ArraySize)
        );
        Assert.True(texture.HasDx10Header);
        Assert.Equal("R8_UNORM", texture.FormatName);
        Assert.Equal(
            CubeArrayOrder().Select((s, frame) => new DdsSubImage(frame, s.Item, s.Face, s.Mip, s.Slice, s.Size, s.Size)),
            texture.SubImages
        );
        Assert.Equal(texture.SubImages[(1 * 18) + (3 * 3) + 2], texture.Find(1, 3, 2, 0));
        Assert.Null(texture.Find(2, 0, 0, 0));
        Assert.Null(texture.Find(0, 0, 3, 0));
        Assert.Null(texture.Find(0, 0, 0, 1));
    }

    [Fact]
    public void Volume_lists_mips_then_their_halving_slices()
    {
        DdsTextureInfo texture = DdsFixture.Describe(VolumeFile());

        Assert.Equal(DdsDimension.Texture3D, texture.Dimension);
        Assert.Equal(4, texture.Depth);
        Assert.Equal(
            VolumeOrder.Select((s, frame) => new DdsSubImage(frame, 0, 0, s.Mip, s.Slice, s.Size, s.Size)),
            texture.SubImages
        );
        Assert.Equal(5, texture.Find(0, 0, 1, 1)?.Frame);
    }

    [Fact]
    public void Legacy_cube_lists_only_its_stored_faces()
    {
        uint caps2 = 0x200 | 0x400 | 0x1000;
        byte[] file = DdsFixture.Legacy(
            2,
            2,
            DdsFixture.Luminance,
            DdsFixture.FramesFilled([(2, 2), (2, 2)]),
            bitCount: 8,
            red: 0xFF,
            caps2: caps2
        );

        DdsTextureInfo texture = DdsFixture.Describe(file);

        Assert.Equal(DdsDimension.Cube, texture.Dimension);
        Assert.Equal(2, texture.FaceCount);
        Assert.False(texture.HasDx10Header);
        Assert.Equal([0, 2], texture.SubImages.Select(s => s.Face));
        Assert.Equal(1, texture.Find(0, 2, 0, 0)?.Frame);
        Assert.Null(texture.Find(0, 1, 0, 0));
        using PixelBuffer face = DdsFixture.Decode(file, new DecodeRequest { Frame = 1 });
        Assert.All(DdsFixture.Bytes(face), b => Assert.Equal(1, b));
    }

    [Fact]
    public void One_dimensional_texture_halves_its_width()
    {
        byte[] file = DdsFixture.Dx10(
            R8Unorm,
            8,
            1,
            DdsFixture.FramesFilled([(8, 1), (4, 1), (2, 1), (1, 1)]),
            resource: 2,
            mips: 4
        );

        DdsTextureInfo texture = DdsFixture.Describe(file);

        Assert.Equal(DdsDimension.Texture1D, texture.Dimension);
        Assert.Equal([8, 4, 2, 1], texture.SubImages.Select(s => s.Width));
        Assert.All(texture.SubImages, s => Assert.Equal(1, s.Height));
    }

    [Fact]
    public void Identify_reports_every_sub_image_as_a_frame()
    {
        using var source = ByteSource.FromMemory(CubeArray());

        ImageInfo info = Codec.Identify(source, DecodeLimits.Default, CancellationToken.None);

        Assert.Equal("dds", info.FormatId);
        Assert.Equal((4, 4), (info.Width, info.Height));
        Assert.Equal(36, info.FrameCount);
        Assert.Equal(PixelFormat.Gray8, info.PixelFormat);
        Assert.Null(info.Animation);
        Assert.True(Codec.Sniff(CubeArray()));
        Assert.False(Codec.Sniff("DDS \0\0\0\0"u8));
    }

    [Fact]
    public void DecodeFrames_delivers_every_sub_image_at_its_own_size_from_the_requested_frame()
    {
        using var source = ByteSource.FromMemory(CubeArray());
        using var frames = new FrameRecorder();

        Codec.DecodeFrames(source, new DecodeRequest { Frame = 2 }, frames, CancellationToken.None);

        var order = CubeArrayOrder().ToArray();
        Assert.Equal(Enumerable.Range(2, 34), frames.Indices);
        Assert.All(frames.Delays, d => Assert.Equal(TimeSpan.Zero, d));
        for (int i = 0; i < frames.Indices.Count; i++)
        {
            int frame = frames.Indices[i];
            PixelBuffer buffer = frames.Buffer(i);
            Assert.Equal((order[frame].Size, order[frame].Size), (buffer.Width, buffer.Height));
            Assert.All(DdsFixture.Bytes(buffer), b => Assert.Equal(frame, b));
        }
    }

    [Fact]
    public void DecodeFrames_stops_where_the_sink_declines()
    {
        using var source = ByteSource.FromMemory(VolumeFile());
        using var frames = new FrameRecorder(declineAt: 3);

        Codec.DecodeFrames(source, new DecodeRequest(), frames, CancellationToken.None);

        Assert.Equal([0, 1, 2], frames.Indices);
    }

    [Fact]
    public void DecodeFrames_crops_each_sub_image_to_the_region()
    {
        using var images = new FrameRecorder();
        using var source = ByteSource.FromMemory(CubeArray());

        // The array's first level of each face is 4x4; the region is in each sub-image's own coordinates.
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Codec.DecodeFrames(source, new DecodeRequest { Region = new RectI(1, 1, 2, 3) }, images, CancellationToken.None)
        );

        DdsSubImage first = DdsCodec.Describe(source, DecodeLimits.Default, CancellationToken.None).SubImages[0];
        Assert.True(first.Width > 3 && first.Height > 3);
        Assert.Equal((2, 3), (images.Buffer(0).Width, images.Buffer(0).Height));
    }

    [Fact]
    public void DecodeFrames_reads_the_header_once()
    {
        using var source = new RecordingByteSource(ByteSource.FromMemory(CubeArray()));
        using var frames = new FrameRecorder();

        Codec.DecodeFrames(source, new DecodeRequest(), frames, CancellationToken.None);

        Assert.Equal(36, frames.Indices.Count);
        Assert.Single(source.Reads, read => read.Offset == 0);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(36)]
    public void A_frame_outside_the_file_is_refused(int frame)
    {
        using var source = ByteSource.FromMemory(CubeArray());
        using var sink = new BufferSink();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Codec.Decode(source, new DecodeRequest { Frame = frame }, sink, CancellationToken.None)
        );
    }

    // ---------------------------------------------------------------- TargetSize picks a mip level

    private static byte[] MipChain() =>
        DdsFixture.Dx10(R8Unorm, 16, 16, DdsFixture.FramesFilled([(16, 16), (8, 8), (4, 4), (2, 2), (1, 1)]), mips: 5);

    [Theory]
    [InlineData(0, -1, -1, 0)]
    [InlineData(0, 20, 20, 0)]
    [InlineData(0, 16, 16, 0)]
    [InlineData(0, 9, 9, 0)]
    [InlineData(0, 8, 8, 1)]
    [InlineData(0, 5, 3, 1)]
    [InlineData(0, 4, 4, 2)]
    [InlineData(0, 1, 1, 4)]
    [InlineData(1, 2, 2, 3)]
    [InlineData(3, 16, 16, 3)]
    public void TargetSize_picks_the_smallest_covering_mip(int frame, int width, int height, int expectedMip)
    {
        SizeI? target = width < 0 ? null : new SizeI(width, height);

        using PixelBuffer buffer = DdsFixture.Decode(MipChain(), new DecodeRequest { Frame = frame, TargetSize = target });

        Assert.Equal((16 >> expectedMip, 16 >> expectedMip), (buffer.Width, buffer.Height));
        Assert.All(DdsFixture.Bytes(buffer), b => Assert.Equal(expectedMip, b));
    }

    [Fact]
    public void TargetSize_stays_on_the_requested_item_and_face()
    {
        DdsTextureInfo texture = DdsFixture.Describe(CubeArray());
        int frame = texture.Find(1, 3, 0, 0)!.Value.Frame;

        using PixelBuffer buffer = DdsFixture.Decode(
            CubeArray(),
            new DecodeRequest { Frame = frame, TargetSize = new SizeI(1, 1) }
        );

        Assert.Equal((1, 1), (buffer.Width, buffer.Height));
        Assert.Equal(texture.Find(1, 3, 2, 0)!.Value.Frame, DdsFixture.Bytes(buffer)[0]);
    }

    [Fact]
    public void TargetSize_is_ignored_in_a_volume()
    {
        using PixelBuffer buffer = DdsFixture.Decode(VolumeFile(), new DecodeRequest { Frame = 1, TargetSize = new SizeI(1, 1) });

        Assert.Equal((4, 4), (buffer.Width, buffer.Height));
        Assert.All(DdsFixture.Bytes(buffer), b => Assert.Equal(1, b));
    }

    // ---------------------------------------------------------------- limits, damage and refusals

    private static void AssertIdentifyThrows<T>(byte[] file, DecodeLimits? limits = null, string? message = null)
        where T : Exception
    {
        using var source = ByteSource.FromMemory(file);
        var ex = Assert.Throws<T>(() => Codec.Identify(source, limits ?? DecodeLimits.Default, CancellationToken.None));
        if (message is not null)
            Assert.Contains(message, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Limits_refuse_an_oversized_texture()
    {
        byte[] file = DdsFixture.Dx10(R8Unorm, 100, 10, new byte[1000]);

        AssertIdentifyThrows<ImageLimitExceededException>(file, new DecodeLimits { MaxWidth = 99 });
        AssertIdentifyThrows<ImageLimitExceededException>(file, new DecodeLimits { MaxHeight = 9 });
        AssertIdentifyThrows<ImageLimitExceededException>(file, new DecodeLimits { MaxPixels = 999 });
        AssertIdentifyThrows<ImageLimitExceededException>(file, new DecodeLimits { MaxInputBytes = file.Length - 1 });
    }

    private static readonly DecodeLimits Unlimited = new()
    {
        MaxWidth = int.MaxValue,
        MaxHeight = int.MaxValue,
        MaxPixels = long.MaxValue,
        MaxDecompressedBytes = long.MaxValue,
        MaxInputBytes = long.MaxValue,
    };

    [Theory]
    [InlineData(71, 1, int.MaxValue)]
    [InlineData(71, 1, int.MaxValue - 3)]
    [InlineData(71, int.MaxValue, 1)]
    [InlineData(71, int.MaxValue, int.MaxValue)]
    [InlineData(2, int.MaxValue, int.MaxValue)]
    public void A_size_near_the_largest_int_does_not_pass_as_a_small_one(uint dxgi, int width, int height) =>
        AssertIdentifyThrows<MalformedFileException>(DdsFixture.Dx10(dxgi, width, height, new byte[128]), Unlimited, "truncated");

    [Theory]
    [InlineData(71, 8 / 4)]
    [InlineData(2, 16)]
    [InlineData(54, 2)]
    public void A_row_that_no_array_holds_is_a_limit(uint dxgi, int bytesPerPixelRow)
    {
        const int Width = 1 << 28;
        using var source = new HeaderThenZeros(DdsFixture.Dx10(dxgi, Width, 1, []), (long)Width * bytesPerPixelRow);

        Assert.Equal(Width, Codec.Identify(source, Unlimited, CancellationToken.None).Width);
        Assert.Throws<ImageLimitExceededException>(() =>
            Codec.Decode(source, new DecodeRequest { Limits = Unlimited }, new NullSink(), CancellationToken.None)
        );
    }

    private sealed class NullSink : IPixelSink
    {
        public void Begin(ImageHeader header) { }

        public void WriteRows(int plane, int y, int rows, ReadOnlySpan<byte> pixels, int stride) { }
    }

    private sealed class HeaderThenZeros(byte[] header, long payload) : IByteSource
    {
        public long Length => header.Length + payload;

        public int ReadAt(long offset, Span<byte> buffer)
        {
            int count = (int)Math.Clamp(Length - offset, 0, buffer.Length);
            buffer[..count].Clear();
            if (offset < header.Length)
                header.AsSpan((int)offset, Math.Min(count, header.Length - (int)offset)).CopyTo(buffer);
            return count;
        }

        public void Dispose() { }
    }

    [Fact]
    public void Limits_refuse_too_many_sub_images()
    {
        AssertIdentifyThrows<ImageLimitExceededException>(MipChain(), new DecodeLimits { MaxFrames = 4 }, "5 sub-images");
        AssertIdentifyThrows<ImageLimitExceededException>(CubeArray(), new DecodeLimits { MaxFrames = 1 }, "2 array items");
        AssertIdentifyThrows<ImageLimitExceededException>(VolumeFile(), new DecodeLimits { MaxFrames = 3 }, "4 slices");
        using var source = ByteSource.FromMemory(MipChain());
        Assert.Equal(5, Codec.Identify(source, new DecodeLimits { MaxFrames = 5 }, CancellationToken.None).FrameCount);
    }

    [Fact]
    public void Limits_refuse_a_sub_image_past_the_decompressed_bytes()
    {
        byte[] file = DdsFixture.Dx10(2, 16, 16, new byte[16 * 16 * 16]);
        var limits = new DecodeLimits { MaxDecompressedBytes = (16 * 16 * 16) - 1 };
        using var source = ByteSource.FromMemory(file);
        using var sink = new BufferSink();

        Assert.Equal(1, Codec.Identify(source, limits, CancellationToken.None).FrameCount);
        Assert.Throws<ImageLimitExceededException>(() =>
            Codec.Decode(source, new DecodeRequest { Limits = limits }, sink, CancellationToken.None)
        );
    }

    [Fact]
    public void Damaged_headers_are_malformed()
    {
        AssertIdentifyThrows<MalformedFileException>(MipChain()[..^1], message: "truncated");
        AssertIdentifyThrows<MalformedFileException>(MipChain()[..140], message: "DX10 header is truncated");
        AssertIdentifyThrows<MalformedFileException>(
            DdsFixture.Dx10(R8Unorm, 4, 4, new byte[21], mips: 4),
            message: "4 mip levels"
        );
        AssertIdentifyThrows<MalformedFileException>(
            DdsFixture.Dx10(R8Unorm, 4, 4, new byte[16], arraySize: 0),
            message: "0 items"
        );
        AssertIdentifyThrows<MalformedFileException>(DdsFixture.Dx10(R8Unorm, 4, 2, new byte[8], resource: 2), message: "1D");
        AssertIdentifyThrows<MalformedFileException>(
            DdsFixture.Dx10(R8Unorm, 4, 4, new byte[32], resource: 4, arraySize: 2, depth: 1)
        );
        AssertIdentifyThrows<MalformedFileException>(DdsFixture.Dx10(R8Unorm, 4, 4, new byte[16], resource: 5));
        AssertIdentifyThrows<MalformedFileException>(DdsFixture.Dx10(R8Unorm, 0, 4, []), message: "width 0");
        AssertIdentifyThrows<MalformedFileException>(
            DdsFixture.Legacy(2, 2, DdsFixture.Luminance, new byte[4], bitCount: 8, red: 0xFF, caps2: 0x200)
        );
        AssertIdentifyThrows<MalformedFileException>("DDS \x7C\0\0\0"u8.ToArray());
        AssertIdentifyThrows<MalformedFileException>(new byte[200]);
    }

    [Fact]
    public void A_mip_chain_reaching_one_pixel_is_accepted()
    {
        DdsTextureInfo texture = DdsFixture.Describe(DdsFixture.Dx10(R8Unorm, 4, 4, new byte[21], mips: 3));

        Assert.Equal(3, texture.MipCount);
        Assert.Equal(1, DdsFixture.Describe(DdsFixture.Dx10(R8Unorm, 4, 4, new byte[16])).MipCount);
    }

    [Fact]
    public void Unsupported_formats_say_which()
    {
        AssertIdentifyThrows<UnsupportedFormatException>(DdsFixture.Dx10(67, 4, 4, new byte[64]), message: "DXGI format 67");
        AssertIdentifyThrows<UnsupportedFormatException>(DdsFixture.FourCcFile("YUY2", 4, 4, new byte[32]), message: "YUY2");
        AssertIdentifyThrows<UnsupportedFormatException>(
            DdsFixture.Legacy(4, 4, 0x20, new byte[16], bitCount: 8),
            message: "palette"
        );
        AssertIdentifyThrows<UnsupportedFormatException>(
            DdsFixture.Legacy(4, 4, DdsFixture.Rgb, new byte[8], bitCount: 4, red: 0xF),
            message: "4 bits"
        );
        AssertIdentifyThrows<UnsupportedFormatException>(
            DdsFixture.Legacy(4, 4, DdsFixture.Rgb, new byte[16], bitCount: 8, red: 0x1FF),
            message: "past the 8-bit pixel"
        );
    }

    [Fact]
    public void Encoding_needs_a_frame()
    {
        using var output = new MemoryStream();

        // DdsEncoderTests cover the encoder; here only that the codec no longer refuses to encode.
        Assert.Throws<ArgumentException>(() => Codec.Encode([], output, new EncoderOptions(), CancellationToken.None));
        Assert.Equal(0, output.Length);
        Assert.True(Codec.Capabilities.HasFlag(CodecCapabilities.Decode | CodecCapabilities.MultiFrameDecode));
    }

    // ---------------------------------------------------------------- cancellation

    [Fact]
    public void A_cancelled_token_stops_every_entry_point()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        using var source = ByteSource.FromMemory(MipChain());
        using var sink = new BufferSink();
        using var frames = new FrameRecorder();

        Assert.ThrowsAny<OperationCanceledException>(() => Codec.Identify(source, DecodeLimits.Default, cancelled.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => DdsCodec.Describe(source, DecodeLimits.Default, cancelled.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => Codec.Decode(source, new DecodeRequest(), sink, cancelled.Token));
        Assert.ThrowsAny<OperationCanceledException>(() =>
            Codec.DecodeFrames(source, new DecodeRequest(), frames, cancelled.Token)
        );
        Assert.Empty(frames.Indices);
    }

    [Fact]
    public void Cancelling_between_frames_ends_DecodeFrames()
    {
        using var cancel = new CancellationTokenSource();
        using var source = ByteSource.FromMemory(MipChain());
        using var frames = new FrameRecorder(onBegin: index =>
        {
            if (index == 2)
                cancel.Cancel();
        });

        Assert.ThrowsAny<OperationCanceledException>(() => Codec.DecodeFrames(source, new DecodeRequest(), frames, cancel.Token));
        Assert.Equal([0, 1, 2], frames.Indices);
    }

    private sealed class FrameRecorder(int declineAt = int.MaxValue, Action<int>? onBegin = null) : IFrameSink, IDisposable
    {
        private readonly List<BufferSink> _sinks = [];
        private readonly List<PixelBuffer> _taken = [];

        public List<int> Indices { get; } = [];

        public List<TimeSpan> Delays { get; } = [];

        public PixelBuffer Buffer(int i)
        {
            while (_taken.Count <= i)
                _taken.Add(_sinks[_taken.Count].TakeBuffer());
            return _taken[i];
        }

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            if (index == declineAt)
                return null;
            Indices.Add(index);
            Delays.Add(delay);
            onBegin?.Invoke(index);
            var sink = new BufferSink();
            _sinks.Add(sink);
            return sink;
        }

        public void Dispose()
        {
            foreach (PixelBuffer buffer in _taken)
                buffer.Dispose();
            foreach (BufferSink sink in _sinks)
                sink.Dispose();
        }
    }
}

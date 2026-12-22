using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Dds;

internal enum DdsEncoding
{
    Bc1,
    Bc2,
    Bc3,
    Bc4,
    Bc5,
    Bc6h,
    Bc7,
    Pixels,
}

// How a pixel format's stored row becomes the output row.
internal enum DdsPixelKind
{
    Copy,
    OpaqueBgrx8,
    B5G6R5,
    B5G5R5A1,
    B4G4R4A4,
    R10G10B10A2,
    Alpha8,
    Two8,
    Two16,
    HalfGrey,
    HalfTwo,
    FloatGrey,
    FloatTwo,
    FloatThree,
    Masked,
}

internal readonly record struct DdsMasks(uint Red, uint Green, uint Blue, uint Alpha);

internal sealed record DdsFormat(
    string Name,
    DdsEncoding Encoding,
    int BitsPerPixel,
    PixelFormat Output,
    int BitsPerSample,
    DdsPixelKind Kind = DdsPixelKind.Copy,
    bool IsSrgb = false,
    bool Signed = false
)
{
    public DdsMasks Masks { get; init; }

    public bool IsBlockCompressed => Encoding != DdsEncoding.Pixels;

    public int BlockBytes => Encoding is DdsEncoding.Bc1 or DdsEncoding.Bc4 ? 8 : 16;

    // The stored bytes of one row of blocks, or of one row of pixels.
    public long RowBytes(int width) =>
        IsBlockCompressed ? (long)Math.Max(1, (width + 3) / 4) * BlockBytes : (((long)width * BitsPerPixel) + 7) / 8;

    // The stored rows: rows of blocks, or rows of pixels.
    public int StoredRows(int height) => IsBlockCompressed ? Math.Max(1, (height + 3) / 4) : height;

    private static readonly PixelFormat Rgba8Premultiplied = new(
        ColorModel.Rgb,
        SampleType.UInt8,
        AlphaMode.Premultiplied,
        ChannelOrder.Rgb
    );

    private static DdsFormat Block(string name, DdsEncoding encoding, bool srgb = false) =>
        new(name, encoding, 0, PixelFormat.Rgba8, 8, IsSrgb: srgb);

    private static DdsFormat Bc4(string name, bool signed) => new(name, DdsEncoding.Bc4, 0, PixelFormat.Gray8, 8, Signed: signed);

    private static DdsFormat Bc5(string name, bool signed) => new(name, DdsEncoding.Bc5, 0, PixelFormat.Rgb8, 8, Signed: signed);

    private static DdsFormat Bc6h(string name, bool signed) =>
        new(name, DdsEncoding.Bc6h, 0, PixelFormat.RgbaHalf, 16, Signed: signed);

    private static DdsFormat Pixels(
        string name,
        int bits,
        PixelFormat output,
        int bitsPerSample,
        DdsPixelKind kind,
        bool srgb = false
    ) => new(name, DdsEncoding.Pixels, bits, output, bitsPerSample, kind, srgb);

    // DXGI_FORMAT values; a typeless block or 8-bit format decodes as its UNORM form.
    public static DdsFormat? FromDxgi(uint dxgi) =>
        dxgi switch
        {
            2 => Pixels("R32G32B32A32_FLOAT", 128, PixelFormat.RgbaFloat, 32, DdsPixelKind.Copy),
            6 => Pixels("R32G32B32_FLOAT", 96, PixelFormat.RgbaFloat, 32, DdsPixelKind.FloatThree),
            10 => Pixels("R16G16B16A16_FLOAT", 64, PixelFormat.RgbaHalf, 16, DdsPixelKind.Copy),
            11 => Pixels("R16G16B16A16_UNORM", 64, PixelFormat.Rgba16, 16, DdsPixelKind.Copy),
            16 => Pixels("R32G32_FLOAT", 64, PixelFormat.RgbaFloat, 32, DdsPixelKind.FloatTwo),
            24 => Pixels("R10G10B10A2_UNORM", 32, PixelFormat.Rgba16, 10, DdsPixelKind.R10G10B10A2),
            27 => Pixels("R8G8B8A8_TYPELESS", 32, PixelFormat.Rgba8, 8, DdsPixelKind.Copy),
            28 => Pixels("R8G8B8A8_UNORM", 32, PixelFormat.Rgba8, 8, DdsPixelKind.Copy),
            29 => Pixels("R8G8B8A8_UNORM_SRGB", 32, PixelFormat.Rgba8, 8, DdsPixelKind.Copy, srgb: true),
            34 => Pixels("R16G16_FLOAT", 32, PixelFormat.RgbaHalf, 16, DdsPixelKind.HalfTwo),
            35 => Pixels("R16G16_UNORM", 32, PixelFormat.Rgb16, 16, DdsPixelKind.Two16),
            41 => Pixels("R32_FLOAT", 32, PixelFormat.RgbaFloat, 32, DdsPixelKind.FloatGrey),
            49 => Pixels("R8G8_UNORM", 16, PixelFormat.Rgb8, 8, DdsPixelKind.Two8),
            54 => Pixels("R16_FLOAT", 16, PixelFormat.RgbaHalf, 16, DdsPixelKind.HalfGrey),
            56 => Pixels("R16_UNORM", 16, PixelFormat.Gray16, 16, DdsPixelKind.Copy),
            61 => Pixels("R8_UNORM", 8, PixelFormat.Gray8, 8, DdsPixelKind.Copy),
            65 => Pixels("A8_UNORM", 8, PixelFormat.Rgba8, 8, DdsPixelKind.Alpha8),
            70 => Block("BC1_TYPELESS", DdsEncoding.Bc1),
            71 => Block("BC1_UNORM", DdsEncoding.Bc1),
            72 => Block("BC1_UNORM_SRGB", DdsEncoding.Bc1, srgb: true),
            73 => Block("BC2_TYPELESS", DdsEncoding.Bc2),
            74 => Block("BC2_UNORM", DdsEncoding.Bc2),
            75 => Block("BC2_UNORM_SRGB", DdsEncoding.Bc2, srgb: true),
            76 => Block("BC3_TYPELESS", DdsEncoding.Bc3),
            77 => Block("BC3_UNORM", DdsEncoding.Bc3),
            78 => Block("BC3_UNORM_SRGB", DdsEncoding.Bc3, srgb: true),
            79 => Bc4("BC4_TYPELESS", signed: false),
            80 => Bc4("BC4_UNORM", signed: false),
            81 => Bc4("BC4_SNORM", signed: true),
            82 => Bc5("BC5_TYPELESS", signed: false),
            83 => Bc5("BC5_UNORM", signed: false),
            84 => Bc5("BC5_SNORM", signed: true),
            85 => Pixels("B5G6R5_UNORM", 16, PixelFormat.Rgba8, 6, DdsPixelKind.B5G6R5),
            86 => Pixels("B5G5R5A1_UNORM", 16, PixelFormat.Rgba8, 5, DdsPixelKind.B5G5R5A1),
            87 => Pixels("B8G8R8A8_UNORM", 32, PixelFormat.Bgra8, 8, DdsPixelKind.Copy),
            88 => Pixels("B8G8R8X8_UNORM", 32, PixelFormat.Bgra8, 8, DdsPixelKind.OpaqueBgrx8),
            90 => Pixels("B8G8R8A8_TYPELESS", 32, PixelFormat.Bgra8, 8, DdsPixelKind.Copy),
            91 => Pixels("B8G8R8A8_UNORM_SRGB", 32, PixelFormat.Bgra8, 8, DdsPixelKind.Copy, srgb: true),
            92 => Pixels("B8G8R8X8_TYPELESS", 32, PixelFormat.Bgra8, 8, DdsPixelKind.OpaqueBgrx8),
            93 => Pixels("B8G8R8X8_UNORM_SRGB", 32, PixelFormat.Bgra8, 8, DdsPixelKind.OpaqueBgrx8, srgb: true),
            94 => Bc6h("BC6H_TYPELESS", signed: false),
            95 => Bc6h("BC6H_UF16", signed: false),
            96 => Bc6h("BC6H_SF16", signed: true),
            97 => Block("BC7_TYPELESS", DdsEncoding.Bc7),
            98 => Block("BC7_UNORM", DdsEncoding.Bc7),
            99 => Block("BC7_UNORM_SRGB", DdsEncoding.Bc7, srgb: true),
            115 => Pixels("B4G4R4A4_UNORM", 16, PixelFormat.Rgba8, 4, DdsPixelKind.B4G4R4A4),
            _ => null,
        };

    private const uint FourFlag = 0x4;
    private const uint AlphaPixels = 0x1;
    private const uint AlphaOnly = 0x2;
    private const uint Rgb = 0x40;
    private const uint Luminance = 0x20000;

    // A legacy pixel format with no DX10 header, or null with the reason it is not read.
    public static DdsFormat? FromLegacy(uint flags, uint fourCc, int bitCount, DdsMasks masks, out string? reason)
    {
        reason = null;
        if ((flags & FourFlag) != 0)
        {
            DdsFormat? format = fourCc switch
            {
                0x31545844 => Block("DXT1", DdsEncoding.Bc1),
                0x32545844 => new DdsFormat("DXT2", DdsEncoding.Bc2, 0, Rgba8Premultiplied, 8),
                0x33545844 => Block("DXT3", DdsEncoding.Bc2),
                0x34545844 => new DdsFormat("DXT4", DdsEncoding.Bc3, 0, Rgba8Premultiplied, 8),
                0x35545844 => Block("DXT5", DdsEncoding.Bc3),
                0x31495441 => Bc4("ATI1", signed: false),
                0x55344342 => Bc4("BC4U", signed: false),
                0x53344342 => Bc4("BC4S", signed: true),
                0x32495441 => Bc5("ATI2", signed: false),
                0x55354342 => Bc5("BC5U", signed: false),
                0x53354342 => Bc5("BC5S", signed: true),
                36 => Pixels("A16B16G16R16", 64, PixelFormat.Rgba16, 16, DdsPixelKind.Copy),
                111 => Pixels("R16F", 16, PixelFormat.RgbaHalf, 16, DdsPixelKind.HalfGrey),
                112 => Pixels("G16R16F", 32, PixelFormat.RgbaHalf, 16, DdsPixelKind.HalfTwo),
                113 => Pixels("A16B16G16R16F", 64, PixelFormat.RgbaHalf, 16, DdsPixelKind.Copy),
                114 => Pixels("R32F", 32, PixelFormat.RgbaFloat, 32, DdsPixelKind.FloatGrey),
                115 => Pixels("G32R32F", 64, PixelFormat.RgbaFloat, 32, DdsPixelKind.FloatTwo),
                116 => Pixels("A32B32G32R32F", 128, PixelFormat.RgbaFloat, 32, DdsPixelKind.Copy),
                _ => null,
            };
            if (format is null)
                reason = $"The DDS FourCC {FourCcText(fourCc)} is not supported.";
            return format;
        }

        if (bitCount is not (8 or 16 or 24 or 32))
        {
            reason = $"A DDS pixel format of {bitCount} bits is not supported.";
            return null;
        }
        uint all = bitCount == 32 ? uint.MaxValue : (1u << bitCount) - 1;
        if (((masks.Red | masks.Green | masks.Blue | masks.Alpha) & ~all) != 0)
        {
            reason = $"A DDS channel mask reaches past the {bitCount}-bit pixel.";
            return null;
        }

        bool hasAlpha = (flags & (AlphaPixels | AlphaOnly)) != 0 && masks.Alpha != 0;
        DdsMasks kept = hasAlpha ? masks : masks with { Alpha = 0 };
        if ((flags & Luminance) != 0)
        {
            if (masks.Red == 0)
            {
                reason = "A DDS luminance format has no luminance mask.";
                return null;
            }
            if (!hasAlpha && bitCount == 16 && masks.Red == 0xFFFF)
                return Pixels("L16", 16, PixelFormat.Gray16, 16, DdsPixelKind.Copy);
            string name = hasAlpha ? $"A{Bits(masks.Alpha)}L{Bits(masks.Red)}" : $"L{Bits(masks.Red)}";
            return new DdsFormat(
                name,
                DdsEncoding.Pixels,
                bitCount,
                hasAlpha ? PixelFormat.GrayAlpha8 : PixelFormat.Gray8,
                Bits(masks.Red),
                DdsPixelKind.Masked
            )
            {
                Masks = kept with { Green = 0, Blue = 0 },
            };
        }
        if ((flags & Rgb) != 0)
        {
            if ((masks.Red | masks.Green | masks.Blue) == 0)
            {
                reason = "A DDS RGB format has no colour masks.";
                return null;
            }
            int widest = Math.Max(Bits(masks.Red), Math.Max(Bits(masks.Green), Bits(masks.Blue)));
            return new DdsFormat(
                MaskName(kept, hasAlpha),
                DdsEncoding.Pixels,
                bitCount,
                PixelFormat.Rgba8,
                widest,
                DdsPixelKind.Masked
            )
            {
                Masks = kept,
            };
        }
        if ((flags & AlphaOnly) != 0 && masks.Alpha != 0)
        {
            return new DdsFormat(
                $"A{Bits(masks.Alpha)}",
                DdsEncoding.Pixels,
                bitCount,
                PixelFormat.Rgba8,
                Bits(masks.Alpha),
                DdsPixelKind.Masked
            )
            {
                Masks = new DdsMasks(0, 0, 0, masks.Alpha),
            };
        }
        reason = $"The DDS pixel format flags 0x{flags:X} (palette, YUV or bump map) are not supported.";
        return null;
    }

    private static int Bits(uint mask) => System.Numerics.BitOperations.PopCount(mask);

    // D3DFMT-style names: channels from the most significant bit down, X for padding.
    private static string MaskName(DdsMasks masks, bool hasAlpha)
    {
        var channels = new List<(uint Mask, char Letter)>(4) { (masks.Red, 'R'), (masks.Green, 'G'), (masks.Blue, 'B') };
        if (hasAlpha)
            channels.Add((masks.Alpha, 'A'));
        channels.RemoveAll(c => c.Mask == 0);
        channels.Sort((a, b) => b.Mask.CompareTo(a.Mask));
        var name = new System.Text.StringBuilder();
        foreach (var (mask, letter) in channels)
            name.Append(letter).Append(Bits(mask));
        return name.ToString();
    }

    public static string FourCcText(uint fourCc)
    {
        Span<char> text = stackalloc char[4];
        for (int i = 0; i < 4; i++)
        {
            char c = (char)((fourCc >> (8 * i)) & 0xFF);
            if (c is < ' ' or > '~')
                return fourCc.ToString(System.Globalization.CultureInfo.InvariantCulture);
            text[i] = c;
        }
        return new string(text);
    }
}

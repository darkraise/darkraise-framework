using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.Win32UI.Imaging;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Bmp;

// The managed BMP reader against WIC, which decoded every .bmp before it: each variant WIC accepts gives the
// same pixels, except the variants of DiffersFromWic, whose pixels are asserted for both readers. The two
// variants WIC rejects and the managed reader accepts are asserted as such. Windows only, since WIC is the oracle.
public sealed class BmpWicParityTests
{
    private const int W = 13;
    private const int H = 7;

    private static uint Index(int x, int y, int bits) => (uint)(((x * 7) + (y * 13) + 5) % (1 << bits));

    private static uint Colour24(int x, int y) => (uint)((x * 0x0A0B0C) + (y * 0x030507)) & 0xFFFFFF;

    private static uint Word16(int x, int y) => (uint)((x * 2311) + (y * 977)) & 0xFFFF;

    private static uint Word32(int x, int y) => (uint)((x * 0x01030507) + (y * 0x0B0D1113)) | 0x10000000u;

    private static byte[] Indexed(int headerSize, int bits, int paletteEntries, int colorsUsed = 0) =>
        BmpFixture.Build(
            headerSize,
            W,
            H,
            bits,
            0,
            BmpFixture.Rows(W, H, bits, (x, y) => Index(x, y, bits)),
            BmpFixture.Palette(paletteEntries, headerSize == 12 ? 3 : 4),
            colorsUsed: colorsUsed
        );

    private static byte[] Bitfields(int headerSize, int bits, params uint[] masks) =>
        BmpFixture.Build(headerSize, W, H, bits, 3, BmpFixture.Rows(W, H, bits, bits == 16 ? Word16 : Word32), masks: masks);

    private static readonly Dictionary<string, Func<byte[]>> Variants = new()
    {
        ["1-bit"] = () => Indexed(40, 1, 2),
        ["4-bit"] = () => Indexed(40, 4, 16),
        ["8-bit"] = () => Indexed(40, 8, 256),
        ["1-bit core header"] = () => Indexed(12, 1, 2),
        ["4-bit core header"] = () => Indexed(12, 4, 16),
        ["8-bit core header"] = () => Indexed(12, 8, 256),
        ["8-bit short palette"] = () => Indexed(40, 8, 10, colorsUsed: 10),
        ["24-bit"] = () => BmpFixture.Build(40, W, H, 24, 0, BmpFixture.Rows(W, H, 24, Colour24)),
        ["24-bit top-down"] = () => BmpFixture.Build(40, W, -H, 24, 0, BmpFixture.Rows(W, H, 24, Colour24, topDown: true)),
        ["24-bit core header"] = () => BmpFixture.Build(12, W, H, 24, 0, BmpFixture.Rows(W, H, 24, Colour24)),
        ["16-bit 555"] = () => BmpFixture.Build(40, W, H, 16, 0, BmpFixture.Rows(W, H, 16, Word16)),
        ["16-bit 565"] = () => Bitfields(40, 16, 0xF800, 0x07E0, 0x001F),
        ["16-bit 565 V5"] = () => Bitfields(124, 16, 0xF800, 0x07E0, 0x001F, 0),
        ["16-bit 4444"] = () => Bitfields(108, 16, 0x0F00, 0x00F0, 0x000F, 0xF000),
        ["16-bit 1555"] = () => Bitfields(108, 16, 0x7C00, 0x03E0, 0x001F, 0x8000),
        ["32-bit"] = () => BmpFixture.Build(40, W, H, 32, 0, BmpFixture.Rows(W, H, 32, Word32)),
        ["32-bit V5"] = () =>
            BmpFixture.Build(124, W, H, 32, 0, BmpFixture.Rows(W, H, 32, Word32), masks: [0xFF0000, 0xFF00, 0xFF, 0xFF000000]),
        ["32-bit bitfields"] = () => Bitfields(40, 32, 0xFF0000, 0xFF00, 0xFF),
        ["32-bit bitfields V3 alpha"] = () => Bitfields(56, 32, 0xFF0000, 0xFF00, 0xFF, 0xFF000000),
        ["32-bit bitfields V4 alpha"] = () => Bitfields(108, 32, 0xFF0000, 0xFF00, 0xFF, 0xFF000000),
        ["32-bit bitfields V5 alpha"] = () => Bitfields(124, 32, 0xFF0000, 0xFF00, 0xFF, 0xFF000000),
        ["32-bit bitfields V4 no alpha mask"] = () => Bitfields(108, 32, 0xFF0000, 0xFF00, 0xFF, 0),
        ["32-bit bitfields 10-10-10-2"] = () => Bitfields(108, 32, 0x3FF00000, 0x000FFC00, 0x000003FF, 0xC0000000),
        ["32-bit bitfields alpha in the low byte"] = () => Bitfields(108, 32, 0xFF000000, 0xFF0000, 0xFF00, 0xFF),
        ["32-bit bitfields swapped colours"] = () => Bitfields(108, 32, 0xFF, 0xFF00, 0xFF0000, 0xFF000000),
        ["32-bit bitfields 4-bit alpha"] = () => Bitfields(108, 32, 0xFF0000, 0xFF00, 0xFF, 0x0F000000),
        ["32-bit bitfields 7-bit alpha"] = () => Bitfields(108, 32, 0xFF0000, 0xFF00, 0xFF, 0x7F000000),
        ["RLE8"] = () =>
            BmpFixture.Build(
                40,
                W,
                H,
                8,
                1,
                [3, 2, 0, 4, 9, 8, 7, 6, 0, 0, 2, 5, 0, 2, 2, 1, 4, 3, 0, 1],
                BmpFixture.Palette(256, 4)
            ),
        ["RLE4"] = () =>
            BmpFixture.Build(
                40,
                W,
                H,
                4,
                2,
                [5, 0x12, 0, 3, 0x45, 0x60, 0, 0, 0, 2, 3, 0, 6, 0x9A, 0, 1],
                BmpFixture.Palette(16, 4)
            ),
    };

    // The variants the managed reader decodes differently from WIC by the owner's ruling of 2026-12-07
    // (tools/conformance/bmp_outcome_changes.json; tools/tests/test_bmp_outcome_changes.py holds this list to it): an
    // alpha mask counts whatever its width or place, and a pixel no run-length command paints is transparent, where
    // WIC reads every pixel of these files opaque. Each entry gives the managed pixel at (x, y), worked out by hand
    // from the variant's masks or commands.
    private static readonly Dictionary<string, Func<int, int, (byte B, byte G, byte R, byte A)>> DiffersFromWic = new()
    {
        ["16-bit 4444"] = (x, y) => Argb4444(Word16(x, y)),
        ["16-bit 1555"] = (x, y) => Argb1555(Word16(x, y)),
        ["32-bit bitfields V3 alpha"] = (x, y) => Argb8888(Word32(x, y)),
        ["32-bit bitfields 10-10-10-2"] = (x, y) => Argb2101010(Word32(x, y)),
        ["32-bit bitfields alpha in the low byte"] = (x, y) => Rgba8888(Word32(x, y)),
        ["32-bit bitfields swapped colours"] = (x, y) => Abgr8888(Word32(x, y)),
        ["32-bit bitfields 4-bit alpha"] = (x, y) => WithAlpha(Argb8888(Word32(x, y)), Four(Word32(x, y) >> 24)),
        ["32-bit bitfields 7-bit alpha"] = (x, y) => WithAlpha(Argb8888(Word32(x, y)), Seven(Word32(x, y) >> 24)),
        ["RLE8"] = (x, y) =>
            Painted(
                x,
                y,
                (0, 0, 2),
                (1, 0, 2),
                (2, 0, 2),
                (3, 0, 9),
                (4, 0, 8),
                (5, 0, 7),
                (6, 0, 6),
                (0, 1, 5),
                (1, 1, 5),
                (4, 2, 3),
                (5, 2, 3),
                (6, 2, 3),
                (7, 2, 3)
            ),
        ["RLE4"] = (x, y) =>
            Painted(
                x,
                y,
                (0, 0, 1),
                (1, 0, 2),
                (2, 0, 1),
                (3, 0, 2),
                (4, 0, 1),
                (5, 0, 4),
                (6, 0, 5),
                (7, 0, 6),
                (3, 1, 9),
                (4, 1, 10),
                (5, 1, 9),
                (6, 1, 10),
                (7, 1, 9),
                (8, 1, 10)
            ),
    };

    private static (byte B, byte G, byte R, byte A) Bgra(uint b, uint g, uint r, uint a) =>
        ((byte)(b & 255), (byte)(g & 255), (byte)(r & 255), (byte)(a & 255));

    // A channel narrower than eight bits widens by repeating its bits; a ten-bit channel keeps its top eight.
    private static uint Four(uint v) => (v & 15) * 17;

    private static uint Five(uint v) => ((v & 31) << 3) | ((v & 31) >> 2);

    private static uint Seven(uint v) => ((v & 127) << 1) | ((v & 127) >> 6);

    private static uint Ten(uint v) => (v & 0x3FF) >> 2;

    private static (byte B, byte G, byte R, byte A) Argb4444(uint w) => Bgra(Four(w), Four(w >> 4), Four(w >> 8), Four(w >> 12));

    private static (byte B, byte G, byte R, byte A) Argb1555(uint w) =>
        Bgra(Five(w), Five(w >> 5), Five(w >> 10), ((w >> 15) & 1) * 255);

    private static (byte B, byte G, byte R, byte A) Argb8888(uint w) => Bgra(w, w >> 8, w >> 16, w >> 24);

    private static (byte B, byte G, byte R, byte A) Argb2101010(uint w) =>
        Bgra(Ten(w), Ten(w >> 10), Ten(w >> 20), (w >> 30) * 85);

    private static (byte B, byte G, byte R, byte A) WithAlpha((byte B, byte G, byte R, byte A) pixel, uint alpha) =>
        (pixel.B, pixel.G, pixel.R, (byte)(alpha & 255));

    // Red in the top byte, then green, blue and alpha.
    private static (byte B, byte G, byte R, byte A) Rgba8888(uint w) => Bgra(w >> 8, w >> 16, w >> 24, w);

    // Alpha in the top byte, then blue, green and red.
    private static (byte B, byte G, byte R, byte A) Abgr8888(uint w) => Bgra(w >> 16, w >> 8, w, w >> 24);

    // The pixel at (x, y) of an image whose painted pixels are the dots, each a palette index of BmpFixture.Palette
    // at a column and a row counted from the bottom; any other pixel is transparent.
    private static (byte B, byte G, byte R, byte A) Painted(int x, int y, params (int X, int YFromBottom, int Index)[] dots)
    {
        foreach (var (dotX, yFromBottom, index) in dots)
        {
            if (dotX == x && H - 1 - yFromBottom == y)
                return Bgra((uint)(index * 29) + 3, (uint)(index * 53) + 7, (uint)(index * 97) + 1, 255);
        }
        return default;
    }

    public static TheoryData<string> VariantNames() => [.. Variants.Keys.Where(name => !DiffersFromWic.ContainsKey(name))];

    public static TheoryData<string> DifferingVariantNames() => [.. DiffersFromWic.Keys];

    private static MemoryPixelSink Managed(byte[] file)
    {
        var sink = new MemoryPixelSink();
        new BmpCodec().Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, CancellationToken.None);
        return sink;
    }

    private static MemoryPixelSink Wic(byte[] file)
    {
        using var factory = new WicFactory();
        var sink = new MemoryPixelSink();
        new WicDecoder(factory).DecodeToSink(file, sink, CancellationToken.None, out _);
        return sink;
    }

    [Theory]
    [MemberData(nameof(VariantNames))]
    public void EveryVariantWicAccepts_DecodesAsWicDecodesIt(string variant)
    {
        byte[] file = Variants[variant]();

        var managed = Managed(file);
        var wic = Wic(file);

        Assert.Equal(wic.Format, managed.Format);
        Assert.Equal(wic.Size, managed.Size);
        int at = managed.Pixels.AsSpan().CommonPrefixLength(wic.Pixels);
        Assert.True(
            at == managed.Pixels.Length,
            at < managed.Pixels.Length
                ? $"first differing byte {at}: managed {managed.Pixels[at]}, WIC {wic.Pixels[at]}"
                : "lengths differ"
        );
    }

    [Theory]
    [MemberData(nameof(DifferingVariantNames))]
    public void EveryVariantRuledToDiffer_DecodesAsRuled_WhereWicReadsItOpaque(string variant)
    {
        byte[] file = Variants[variant]();
        var expected = DiffersFromWic[variant];

        var managed = Managed(file);
        var wic = Wic(file);

        Assert.Equal(wic.Format, managed.Format);
        Assert.Equal(wic.Size, managed.Size);
        bool differs = false;
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                var (b, g, r, a) = expected(x, y);
                Assert.Equal(new byte[] { b, g, r, a }, managed.Pixel8At(x, y));
                Assert.Equal(new byte[] { b, g, r, 255 }, wic.Pixel8At(x, y));
                differs |= a != 255;
            }
        }
        Assert.True(differs, "the variant no longer differs from WIC");
    }

    // The managed reader is deliberately more lenient than WIC in two places.
    [Fact]
    public void TheFiftyTwoByteHeader_AndAPaletteCutShort_OpenOnlyInTheManagedReader()
    {
        byte[] v2 = Bitfields(52, 32, 0xFF0000, 0xFF00, 0xFF);
        byte[] cutPalette = Indexed(40, 8, 4);

        Assert.Equal(W * H * 4, Managed(v2).Pixels.Length);
        Assert.Equal(W * H * 4, Managed(cutPalette).Pixels.Length);
        Assert.ThrowsAny<FileFormatException>(() => Wic(v2));
        Assert.ThrowsAny<FileFormatException>(() => Wic(cutPalette));
    }
}

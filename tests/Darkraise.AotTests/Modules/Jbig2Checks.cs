using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jbig2;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.AotTests.Modules;

// The JBIG2 codec under NativeAOT: each procedure and both entropy coders over small files, each page compared by the
// SHA-256 of its packed rows. The files are rows of conformance/jbig2, but for the text in arithmetic coding, which
// jbig2enc 0.32 wrote (-s) from a 64x32 page of three letters.
internal static class Jbig2Checks
{
    private const string Module = "Imaging/Codecs/Jbig2";

    private static readonly byte[] Generic = Convert.FromHexString(
        "974A42320D0A1A0A01000000010000000030000100000013000000210000000600000000000000004100000000000126000100000030"
            + "00000021000000060000000000000000000803FFFDFF02FEFEFE741F0AE1FCD63150D1AE0CB69C1120ACDE9153D9FFAC000000023100"
            + "01000000000000000333000000000000"
    );

    private static readonly byte[] GenericTemplate3 = Convert.FromHexString(
        "974A42320D0A1A0A0100000001000000003000010000001300000009000000050000000000000000410000000000012600010000001C"
            + "00000009000000050000000000000000000602FF42E34351683FFFAC00000002310001000000000000000333000000000000"
    );

    private static readonly byte[] Refined = Convert.FromHexString(
        "974A42320D0A1A0A0100000001000000003000010000001300000009000000040000000000000000410000000000012400010000001E"
            + "00000009000000040000000000000000000003FFFDFF02FEFEFE8CF0FFAC000000022A2001010000001A000000090000000400000000"
            + "000000000402FFFFFFFFC674FFAC"
    );

    private static readonly byte[] Text = Convert.FromHexString(
        "974A42320D0A1A0A0100000001000000000001000000002D000003FFFDFF02FEFEFE0000000200000002451070A669B33A3B90D3C6A7"
            + "16994C28DDB8D656D8EACB5D11FFAC000000013000010000001300000040000000200000000000000000000000000000020622000100"
            + "00001D00000040000000200000000000000000000000000000049E94FF58FFAC0000000331000100000000"
    );

    private static readonly byte[] HuffmanText = Convert.FromHexString(
        "974A42320D0A1A0A0100000001000000003000010000001300000028000000140000000000000000410000000000010000010000002B"
            + "00010000000100000001EBE2BF001F00001F000023800067A0007FFC78DFB878FF20D8FC7C18FE3C2000400000000206200101000000"
            + "460000002800000014000000000000000000801315400000000101000000000000000000000000000000000000AE8818997C410BF14D"
            + "CF7BE00050E7DE6FB57754BDF63FFFAC40"
    );

    private static readonly byte[] Halftone = Convert.FromHexString(
        "974A42320D0A1A0A010000000100000000300001000000130000003D0000002B0000000000000000410000000000011000010000000C"
            + "000503000000015F46CDFFAC0000000216200101000000350000003D0000002B000000000000000000000000000B0000000900000000"
            + "00000000050000001230108C9BDAD2ABC11376FBBFFFAC"
    );

    internal static void Register(List<Check> checks)
    {
        checks.Add(new(Module, "JBIG2 decodes generic, MMR and refined regions", Generics));
        checks.Add(new(Module, "JBIG2 decodes symbols and text in both codings", Symbols));
        checks.Add(new(Module, "JBIG2 decodes a halftone", Halftones));
    }

    private static void Generics(CheckContext context)
    {
        Require(context, Generic, 33, 6, "8c3d864c5f66c0158d55e70972c9af79d2c48da072f05f12ad31ec18b2c2d195");
        Require(context, GenericTemplate3, 9, 5, "17ea431fecd6801e6cbd5811ad68093880b9fc6aeaa0d2c9b07f0d07ba3d1815");
        Require(context, Refined, 9, 4, "1b3964faecb7e28317f7a647d2cecc78fc94bc48f198b9bafe3f47dfbacb40a2");

        // One MMR line of four white and four black pixels, horizontal mode (001 1011 011), on a page of one line.
        byte[] mmr =
        [
            .. (ReadOnlySpan<byte>)[0x97, 0x4A, 0x42, 0x32, 0x0D, 0x0A, 0x1A, 0x0A, 3],
            .. (ReadOnlySpan<byte>)[0, 0, 0, 0, 48, 0, 1, 0, 0, 0, 19],
            .. (ReadOnlySpan<byte>)[0, 0, 0, 8, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
            .. (ReadOnlySpan<byte>)[0, 0, 0, 1, 38, 0, 1, 0, 0, 0, 20],
            .. (ReadOnlySpan<byte>)[0, 0, 0, 8, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0b0011_0110, 0b1100_0000],
        ];
        using PixelBuffer line = Decode(context, mmr, 8, 1);
        context.Require(
            line.GetRow(0, 0)[..8].SequenceEqual((ReadOnlySpan<byte>)[255, 255, 255, 255, 0, 0, 0, 0]),
            $"the MMR line is {Convert.ToHexString(line.GetRow(0, 0)[..8])}"
        );
    }

    private static void Symbols(CheckContext context)
    {
        Require(context, Text, 64, 32, "093cccc15c61ade62f145c8dd87d5560ed45f648dfb5663b884098cf94477bde");
        Require(context, HuffmanText, 40, 20, "ba77ead5c143703317676fb57c12ffe608ab4485893756ff5ba2a067570367de");
    }

    private static void Halftones(CheckContext context) =>
        Require(context, Halftone, 61, 43, "6738d67b16fd67f97690fa23699b4414b3d47c9c192852fc94d0a3c08223eb1b");

    private static void Require(CheckContext context, byte[] file, int width, int height, string sha256)
    {
        using PixelBuffer page = Decode(context, file, width, height);
        var packed = new byte[(width + 7) / 8 * height];
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<byte> row = page.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                if (row[x] == 0)
                    packed[((width + 7) / 8 * y) + (x >> 3)] |= (byte)(0x80 >> (x & 7));
            }
        }

        string found = Convert.ToHexStringLower(SHA256.HashData(packed));
        context.Require(found == sha256, $"the {width}x{height} page is {found}, not {sha256}");
    }

    private static PixelBuffer Decode(CheckContext context, byte[] file, int width, int height)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        PixelBuffer page = CodecRegistry.CreateDefault().DecodeToBuffer(source);
        context.Require(
            page.Format == PixelFormat.Gray8 && page.Width == width && page.Height == height,
            $"decoded {page.Width}x{page.Height} {page.Format}, not {width}x{height} Gray8"
        );
        return page;
    }
}

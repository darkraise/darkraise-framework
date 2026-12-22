using System;
using System.Buffers.Binary;
using Darkraise.Games.DontStarve.Formats;
using Xunit;

namespace Darkraise.Tests.Games.DontStarve;

public class KtexDxt3Tests
{
    // Pillow 12.3.0's RGBA bytes for the fixture level, top-down. Made with: python3 -I dxt3_fixture.py <scratch dir>
    //
    // import base64, struct, sys
    // from PIL import Image
    //
    // blocks = bytearray()
    // for k in range(16):
    //     nib = [(k + i) % 16 for i in range(16)]
    //     blocks += bytes(nib[2 * j] | nib[2 * j + 1] << 4 for j in range(8))
    //     hi = 0x8410 + k * 0x0841
    //     lo = 0x0421 + k * 0x0020
    //     c0, c1 = (hi, lo) if k % 2 == 0 else (lo, hi)
    //     blocks += struct.pack("<HH", c0, c1)
    //     seq = [0x1B, 0x6C, 0xB1, 0xC6]
    //     blocks += bytes(seq[k % 4:] + seq[:k % 4])
    // assert len(blocks) == 256
    // header = bytearray(124)
    // struct.pack_into("<I", header, 0, 124)
    // struct.pack_into("<I", header, 4, 0x00081007)
    // struct.pack_into("<I", header, 8, 16)
    // struct.pack_into("<I", header, 12, 16)
    // struct.pack_into("<I", header, 16, 256)
    // struct.pack_into("<I", header, 72, 32)
    // struct.pack_into("<I", header, 76, 0x4)
    // header[80:84] = b"DXT3"
    // struct.pack_into("<I", header, 104, 0x1000)
    // path = sys.argv[1] + "/fixture.dds"
    // open(path, "wb").write(b"DDS " + bytes(header) + bytes(blocks))
    // rgba = Image.open(path).convert("RGBA")
    // assert rgba.size == (16, 16)
    // print(base64.b64encode(rgba.tobytes()).decode())
    private const string PillowRgba =
        "LIQxAFiDWhEAhggihIKEMwCKCBFdimAiLoo0M4yKjEQAjggilJKUMzGPNkRikGVVNJQ5M5yanEQAkghVaJdqZoSChEQshDFVWINa"
        + "ZgCGCHeMioxVAIoIZl2KYHcuijSIYpBlZgCOCHeUkpSIMY82mWiXanc0lDmInJqcmQCSCKoAhgiIhIKEmSyEMapYg1q7Loo0mYyK"
        + "jKoAigi7XYpgzDGPNqpikGW7AI4IzJSSlN0Akgi7aJdqzDSUOd2cmpzuWINazACGCN2EgoTuLIQx/12KYN0uijTujIqM/wCKCACU"
        + "kpTuMY82/2KQZQAAjggRnJqc/wCSCABol2oRNJQ5IjeaPERunnBVAJYIZqWipXcAmghVc6R2ZjmfP3etqq2IAJ4IZrWytXc8pEGI"
        + "eKt7mT+qRHe9ur2IAKIImX6ygKqloqWIN5o8mW6ecKoAlgi7raqtmQCaCKpzpHa7OZ8/zHire6oAngi7tbK1zDykQd1+soC7P6pE"
        + "zL26vd0AogjuAJYIzKWipd03mjzubp5w/zmfP92tqq3uAJoI/3OkdgA8pEHueKt7/wCeCAC1srURAKII/36ygAA/qkQRvbq9Im6e"
        + "cAAAlggRpaKlIjeaPDNzpHYROZ8/Iq2qrTMAmghEtbK1IjykQTN4q3tEAJ4IVb26vTMAoghEfrKAVT+qRGZCr0eIhLmGmQCmCKrG"
        + "w8a7AKoImYnAjKpEtUq7zsvOzACuCKrW09a7R7pMzI7Gkd1Kv0+73tvezACyCN2UzZbuxsPGzEKvR92EuYbuAKYI/87Lzt0Aqgju"
        + "icCM/0S1SgCOxpHuAK4I/9bT1gBHukwRlM2W/0q/TwDe294RALIIIgCmCADGw8YRQq9HIoS5hjNEtUoRzsvOIgCqCDOJwIxER7pM"
        + "Io7GkTMArghE1tPWVQCyCDOUzZZESr9PVd7b3maEuYZEAKYIVcbDxmZCr0d3icCMVUS1SmbOy853AKoIiNbT1mZHukx3jsaRiACu"
        + "CJne2953ALIIiJTNlplKv0+qTcVSzJrUnN0Atgju5+Pn/wC6CN2f2qLuT8pV/+/r7wAAvgju9/P3/1LPVwCk4acRVdVa///7/wAA"
        + "wwgRquisIufj5wBNxVIRmtScIgC2CDPv6+8RALoIIp/aojNPylVEpOGnIgC+CDP38/dEUs9XVarorDNV1VpE//v/VQDDCGYAtghE"
        + "5+PnVU3FUmaa1Jx3T8pVVe/r72YAugh3n9qiiFLPV2ak4ad3AL4IiPfz95kAwwh3quisiFXVWpn/+/+qmtSciAC2CJnn4+eqTcVS"
        + "u5/aoplPylWq7+vvuwC6CMz38/eqUs9Xu6Thp8wAvgjd//v/uwDDCMyq6KzdVdVa7g==";

    private static byte[] Fixture()
    {
        byte[] sequence = [0x1B, 0x6C, 0xB1, 0xC6];
        var data = new byte[256];
        for (int k = 0; k < 16; k++)
        {
            var block = data.AsSpan(k * 16, 16);
            for (int j = 0; j < 8; j++)
                block[j] = (byte)(((k + 2 * j) % 16) | (((k + 2 * j + 1) % 16) << 4));
            ushort hi = (ushort)(0x8410 + k * 0x0841);
            ushort lo = (ushort)(0x0421 + k * 0x0020);
            BinaryPrimitives.WriteUInt16LittleEndian(block[8..], k % 2 == 0 ? hi : lo);
            BinaryPrimitives.WriteUInt16LittleEndian(block[10..], k % 2 == 0 ? lo : hi);
            for (int i = 0; i < 4; i++)
                block[12 + i] = sequence[(i + k) % 4];
        }
        return data;
    }

    private static byte[] Pattern(int width, int height)
    {
        var rgba = new byte[width * height * 4];
        for (int i = 0; i < rgba.Length; i++)
            rgba[i] = (byte)(i * 37 % 256);
        return rgba;
    }

    private static byte[] BlockOf(byte[] rgba, int width, int gx, int gy)
    {
        var block = new byte[64];
        for (int py = 0; py < 4; py++)
            Array.Copy(rgba, ((gy * 4 + py) * width + gx * 4) * 4, block, py * 16, 16);
        return block;
    }

    [Fact]
    public void Decode_matches_pillow()
    {
        var file = new KtexFile { Header = ((uint)KtexPixelFormat.Dxt3 << 4) | (1u << 9) | (1u << 13) };
        file.Mips.Add(new KtexMip(16, 16, 64, Fixture()));
        byte[] topDown = Convert.FromBase64String(PillowRgba);
        var expected = new byte[topDown.Length];
        for (int y = 0; y < 16; y++)
            Array.Copy(topDown, y * 64, expected, (15 - y) * 64, 64);

        byte[] actual = file.Decode(0, KtexAlpha.Premultiplied);

        Assert.Equal(1024, topDown.Length);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Block_coders_agree_with_the_level_coders()
    {
        byte[] fixture = Fixture();
        byte[] level = BlockCompression.DecodeBc2(fixture, 16, 16);
        for (int k = 0; k < 16; k++)
        {
            var decoded = new byte[64];
            BlockCompression.DecodeBc2Block(fixture.AsSpan(k * 16, 16), decoded);
            Assert.Equal(BlockOf(level, 16, k % 4, k / 4), decoded);
        }

        byte[] pattern = Pattern(16, 16);
        byte[] encoded = BlockCompression.EncodeBc2(pattern, 16, 16);
        Assert.Equal(256, encoded.Length);
        for (int k = 0; k < 16; k++)
        {
            var fromImage = new byte[16];
            var fromBlock = new byte[16];
            BlockCompression.EncodeBc2Block(pattern, 16, 16, k % 4, k / 4, fromImage);
            BlockCompression.EncodeBc2Block(BlockOf(pattern, 16, k % 4, k / 4), fromBlock);
            Assert.Equal(encoded.AsSpan(k * 16, 16).ToArray(), fromImage);
            Assert.Equal(encoded.AsSpan(k * 16, 16).ToArray(), fromBlock);
        }
    }

    [Fact]
    public void Encode_round_trips_alpha_levels()
    {
        var rgba = new byte[16 * 16 * 4];
        for (int p = 0; p < 256; p++)
        {
            rgba[p * 4] = 200;
            rgba[p * 4 + 1] = 100;
            rgba[p * 4 + 2] = 50;
            rgba[p * 4 + 3] = (byte)p;
        }

        byte[] bytes = KtexEncoder.Encode(rgba, 16, 16, KtexPixelFormat.Dxt3);

        Assert.Equal(1u, (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4)) >> 4) & 0x1F);
        var single = KtexFile.Parse(bytes);
        Assert.Single(single.Mips);
        Assert.Equal(256, single.Mips[0].Data.Length);
        Assert.True(KtexDecoder.TryDecode(bytes, out var image));
        Assert.Equal((16, 16), (image!.Width, image.Height));
        for (int p = 0; p < 256; p++)
            Assert.Equal((p * 15 + 127) / 255 * 17, image.Rgba[p * 4 + 3]);

        var chain = KtexFile.Parse(KtexEncoder.Encode(rgba, 16, 16, KtexPixelFormat.Dxt3, mipCount: 5));
        Assert.Equal(5, chain.Mips.Count);
        for (int level = 0; level < 5; level++)
        {
            var m = chain.Mips[level];
            Assert.Equal((16 >> level, 16 >> level), (m.Width, m.Height));
            Assert.Equal((m.Width + 3) / 4 * ((m.Height + 3) / 4) * 16, m.Data.Length);
            Assert.Equal(m.Width * m.Height * 4, chain.Decode(level, KtexAlpha.Straight).Length);
        }
    }

    [Fact]
    public void Encode_keeps_an_opaque_flat_colour()
    {
        byte[] colour = [200, 100, 50, 255];
        var rgba = new byte[16 * 16 * 4];
        for (int p = 0; p < 256; p++)
            colour.CopyTo(rgba, p * 4);

        Assert.True(KtexDecoder.TryDecode(KtexEncoder.Encode(rgba, 16, 16, KtexPixelFormat.Dxt3), out var image));

        for (int p = 0; p < 256; p++)
        {
            for (int c = 0; c < 3; c++)
                Assert.InRange(image!.Rgba[p * 4 + c], colour[c] - 8, colour[c] + 8);
            Assert.Equal(255, image!.Rgba[p * 4 + 3]);
        }
    }

    [Fact]
    public void MaxWidth_and_width_refusal()
    {
        Assert.Equal(16380, KtexEncoder.MaxWidth(KtexPixelFormat.Dxt3));
        Assert.Throws<ArgumentOutOfRangeException>(() => KtexEncoder.Encode(new byte[16381 * 4], 16381, 1, KtexPixelFormat.Dxt3));
    }
}

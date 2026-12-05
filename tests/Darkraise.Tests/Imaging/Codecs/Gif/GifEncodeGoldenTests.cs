using System.Security.Cryptography;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.IO.Compression;
using Xunit;
using SizeI = Darkraise.Imaging.Primitives.SizeI;

namespace Darkraise.Imaging.Tests.Codecs.Gif;

// SHA-256 of the files GifCodecTests encodes, recorded from the encoder as it was before GIF moved onto the shared
// LZW, so the move is proven byte for byte for the single-frame rows. The animated rows were re-recorded when each
// frame after the first became the region that changed (spec §5), so they now pin that frame optimisation.
public sealed class GifEncodeGoldenTests
{
    private static readonly Dictionary<string, string> Goldens = new()
    {
        ["three-frames-loop"] = "00eb7b1cd34b34776ce65ea055f886199a891a98e28481932f3300fde5c04a3a",
        ["three-frames-once"] = "fe26887495a59abe52b3b4d86326ea933ea8f2143f7e09e349f22dae3a916ce2",
        // Re-recorded from LzwEncoder. The first frame (minimum code size 2) ends where a decoder widens on the last
        // code, and GifLzw wrote that End code one bit narrow; its file hashed
        // 00f08dbfdad1a0f1365590c644da74e9105ad9032935950819f64da6124efff5.
        ["two-frames"] = "2f245a3636e389b46f0e2893bd45c84df06e09a88922660e295b523dca46ecdb",
        ["loop-forever"] = "626872187b61b082519a22a47c99b8d21b88801e43eed6292dbf295f3f5953a1",
        ["loop-once"] = "b7b095c2de40921bc612ccaa97d19d0ecce825b447c33aa5b3431e5c8c36e5e0",
        ["still"] = "8443fc7015c4d7b27ed76d2d8b01a42a5276a1d359a7e2075c4d0fd1a4636985",
        ["palette-1"] = "2ba8c7d25ea5cef272ec8238cd68a8b1e70e012e7077d26fde4ee5c37f056247",
        ["palette-2"] = "5f4c7b5aebb98d6d5636a41f757d898f9a46aced90bacc2d8d3d9a26a280b2eb",
        ["palette-3"] = "4dc909b6c4a5db19c1981144fb5e59043067cbfd3efffc7367a61dce5668841b",
        ["palette-5-transparent"] = "02018811317a5f793963e66f79526a6e2fa51ed48bd713acd424924e2a997cce",
        ["palette-17"] = "aab8097a34809af9598a2e48721f1c3238ec15b274777ed7064ed44a422052ae",
        ["palette-128-transparent"] = "66a250047ed35ebba772d8a8dab0420ae802b8de108a48d3a488896680e4670f",
        ["palette-129"] = "4a4e39001e2a92a1eac68569e429ba983ba640f8c618105fe3ad5cb269b5d0f6",
        ["palette-255"] = "4f1e662fd8079812d7d4384acac8ee716cef1788bdeffc876dd13037c5fb9048",
        ["palette-255-transparent"] = "d7267eee6763f36986744384de786bd2142e071c2c3dbd683a76617bc354005b",
        ["noisy"] = "a71e1ea881b08728f2dc8d74b83b8255d2670f26572e1986503dc90cb6d579a2",
        ["dither-off"] = "5484e0ef89a44a9c6152f4f7485f9e3a308b6f84062dad72ff18ab5069eda5ad",
        ["lzw-long"] = "354450d82fe0f23a1f641a0f1ede59573d7e947a02d68b51b757591f40c96762",
    };

    public static TheoryData<string> Cases() => new(Goldens.Keys);

    [Theory]
    [MemberData(nameof(Cases))]
    public void Encoder_output_matches_todays_goldens(string name)
    {
        string actual = Convert.ToHexString(SHA256.HashData(Encode(name))).ToLowerInvariant();
        string golden = Goldens[name];
        if (golden.Length == 0)
            Assert.Fail($"capture {name} {actual}");
        Assert.Equal(golden, actual);
    }

    private static byte[] Encode(string name)
    {
        switch (name)
        {
            case "three-frames-loop":
            case "three-frames-once":
                return GifCodecTests.Write(
                    new SizeI(GifCodecTests.W, GifCodecTests.H),
                    name == "three-frames-loop",
                    false,
                    (GifCodecTests.Frame(1), 10),
                    (GifCodecTests.Frame(2), 4),
                    (GifCodecTests.Frame(3), 100)
                );
            case "two-frames":
            {
                byte[] first = GifCodecTests.Bgra(
                    5,
                    4,
                    (x, y) => x == 2 && y == 1 ? GifCodecTests.Colour(0, 0) : GifCodecTests.Colour(x % 3)
                );
                byte[] second = GifCodecTests.Bgra(
                    5,
                    4,
                    (x, y) => (x + y) % 5 == 0 ? GifCodecTests.Colour(100 + y, 127) : GifCodecTests.Colour((10 * y) + x)
                );
                return GifCodecTests.Write(new SizeI(5, 4), true, false, (first, 3), (second, 4));
            }
            case "loop-forever":
            case "loop-once":
            {
                byte[] pixels = GifCodecTests.Bgra(2, 2, (x, y) => GifCodecTests.Colour(x + y));
                return GifCodecTests.Write(new SizeI(2, 2), name == "loop-forever", false, (pixels, 5));
            }
            case "still":
            {
                byte[] pixels = GifCodecTests.Bgra(3, 3, (x, y) => GifCodecTests.Colour((y * 3) + x));
                return GifCodecTests.Write(new SizeI(3, 3), false, false, (pixels, 0));
            }
            case "noisy":
            {
                var random = new Random(1234);
                byte[] pixels = GifCodecTests.Bgra(200, 150, (_, _) => GifCodecTests.Colour(random.Next(200)));
                return GifCodecTests.Write(new SizeI(200, 150), false, false, (pixels, 2));
            }
            case "dither-off":
            {
                byte[] pixels = GifCodecTests.Bgra(8, 8, (x, y) => GifCodecTests.Colour((y * 8) + x));
                return GifCodecTests.Write(new SizeI(8, 8), true, false, (pixels, 4));
            }
            case "lzw-long":
            {
                var random = new Random(5);
                byte[] indices = new byte[60_000];
                for (int i = 0; i < indices.Length; i++)
                    indices[i] = (byte)random.Next(4);
                using var stream = new MemoryStream();
                var writer = new GifSubBlockWriter(stream);
                var encoder = new LzwEncoder(LzwOptions.Gif(2), writer);
                encoder.Encode(indices);
                encoder.Finish();
                writer.Complete();
                return stream.ToArray();
            }
            default:
            {
                // palette-<colours>[-transparent]
                string[] parts = name.Split('-');
                int colours = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
                bool withTransparent = parts.Length == 3;
                int width = colours + (withTransparent ? 1 : 0);
                byte[] pixels = GifCodecTests.Bgra(
                    width,
                    3,
                    (x, y) => x < colours ? GifCodecTests.Colour((x + y) % colours) : GifCodecTests.Colour(0, 0)
                );
                return GifCodecTests.Write(new SizeI(width, 3), false, false, (pixels, 2));
            }
        }
    }
}

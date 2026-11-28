using System.Security.Cryptography;
using Darkraise.Imaging.Codecs.Gif;
using Xunit;
using SizeI = Darkraise.Imaging.Primitives.SizeI;

namespace Darkraise.Imaging.Tests.Codecs.Gif;

// SHA-256 of the files GifCodecTests encodes, recorded from the encoder as it was before GIF moved onto the shared
// LZW, so the move is proven byte for byte.
public sealed class GifEncodeGoldenTests
{
    private static readonly Dictionary<string, string> Goldens = new()
    {
        ["three-frames-loop"] = "",
        ["three-frames-once"] = "",
        ["two-frames"] = "",
        ["loop-forever"] = "",
        ["loop-once"] = "",
        ["still"] = "",
        ["palette-1"] = "",
        ["palette-2"] = "",
        ["palette-3"] = "",
        ["palette-5-transparent"] = "",
        ["palette-17"] = "",
        ["palette-128-transparent"] = "",
        ["palette-129"] = "",
        ["palette-255"] = "",
        ["palette-255-transparent"] = "",
        ["noisy"] = "",
        ["dither-off"] = "",
        ["dither-on"] = "",
        ["lzw-long"] = "",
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
            case "dither-on":
            {
                byte[] pixels = GifCodecTests.Bgra(8, 8, (x, y) => GifCodecTests.Colour((y * 8) + x));
                return GifCodecTests.Write(new SizeI(8, 8), true, name == "dither-on", (pixels, 4));
            }
            case "lzw-long":
            {
                var random = new Random(5);
                byte[] indices = new byte[60_000];
                for (int i = 0; i < indices.Length; i++)
                    indices[i] = (byte)random.Next(4);
                using var stream = new MemoryStream();
                GifLzw.Encode(indices, 2, stream);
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

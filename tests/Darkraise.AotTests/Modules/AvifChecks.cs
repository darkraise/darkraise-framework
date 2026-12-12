using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Avif.Av1.Simd;
using Darkraise.Imaging.Pixels;

namespace Darkraise.AotTests.Modules;

// Encodes of inputs generated from fixed seeds (the aot job checks out without LFS), each at the scalar, 128-bit and
// 256-bit widths, compared with the SHA-256 the JIT run gave: the encoder is integer-only, so every platform and width
// must produce these bytes.
internal static class AvifChecks
{
    private const string Module = "Imaging/Codecs/Avif";
    private static readonly SimdWidth[] Widths = [SimdWidth.Scalar, SimdWidth.V128, SimdWidth.V256];

    internal static void Register(List<Check> checks)
    {
        checks.Add(
            new(
                Module,
                "8-bit 4:2:0 at speed 6 encodes to its pinned bytes",
                c =>
                    Encode(
                        c,
                        Input(c, PixelFormat.Rgb8, seed: 4001),
                        new AvifEncoderOptions { Quality = 55, Speed = 6 },
                        "70249e632d07a2ba069e85c2696413f08d1274a5b7733f7e5eafc3666d223544"
                    )
            )
        );
        checks.Add(
            new(
                Module,
                "8-bit 4:2:0 at speed 9 encodes to its pinned bytes",
                c =>
                    Encode(
                        c,
                        Input(c, PixelFormat.Rgb8, seed: 4001),
                        new AvifEncoderOptions { Quality = 55, Speed = 9 },
                        "43f9abf55a5db699c701aa55e1cc69d76716c8939b04e3ac50ab007ab293d23b"
                    )
            )
        );
        checks.Add(
            new(
                Module,
                "10-bit 4:4:4 encodes to its pinned bytes",
                c =>
                    Encode(
                        c,
                        Input(c, PixelFormat.Rgb16, seed: 4002),
                        new AvifEncoderOptions
                        {
                            Quality = 70,
                            Speed = 9,
                            BitDepth = 10,
                            Subsampling = ChromaSubsampling.Y444,
                        },
                        "a37da3900feedb1b4f20f625d9607b7182975081e38481e34459413a44329472"
                    )
            )
        );
        checks.Add(
            new(
                Module,
                "lossless RGBA encodes to its pinned bytes",
                c =>
                    Encode(
                        c,
                        Input(c, PixelFormat.Rgba8, seed: 4003),
                        new AvifEncoderOptions { Lossless = true, Speed = 9 },
                        "7e836e515e1cea4a74ee39bcce80c63db4b903467409d2e1e1ea06b4ef7fcf10"
                    )
            )
        );
    }

    private static void Encode(CheckContext context, PixelBuffer input, AvifEncoderOptions options, string expected)
    {
        using (input)
        {
            foreach (SimdWidth width in Widths)
            {
                using var stream = new MemoryStream();
                using (Av1Simd.Force(width))
                    new AvifCodec().Encode([new EncodeFrame(input)], stream, options, CancellationToken.None);
                string hash = Convert.ToHexStringLower(SHA256.HashData(stream.ToArray()));
                context.Require(hash == expected, $"the {width} encode is {hash}, not {expected}");
            }
        }
    }

    // Seeded noise over two gradients and a hard-edged block, so smooth, directional and Paeth predictions all win.
    private static PixelBuffer Input(CheckContext context, PixelFormat format, int seed)
    {
        const int width = 40;
        const int height = 28;
        Random random = context.Random(seed);
        int channels = format.ChannelCount;
        bool wide = format == PixelFormat.Rgb16;
        var image = PixelBuffer.Allocate(width, height, format);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                bool block = x is >= 14 and < 26 && y is >= 8 and < 20;
                for (int channel = 0; channel < channels; channel++)
                {
                    int value = channel switch
                    {
                        0 => block ? 230 : (x * 6) + random.Next(-8, 9),
                        1 => block ? 25 : (y * 8) + random.Next(-8, 9),
                        2 => ((x + y) * 3) + random.Next(-4, 5),
                        _ => block ? 128 : 255 - (x * 2),
                    };
                    value = Math.Clamp(value, 0, 255);
                    if (wide)
                    {
                        ushort sample = (ushort)((value * 257) ^ random.Next(0, 64));
                        int at = ((x * channels) + channel) * 2;
                        row[at] = (byte)sample;
                        row[at + 1] = (byte)(sample >> 8);
                    }
                    else
                    {
                        row[(x * channels) + channel] = (byte)value;
                    }
                }
            }
        }
        return image;
    }
}

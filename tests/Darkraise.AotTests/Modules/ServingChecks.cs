using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Serving;
using Darkraise.IO;

namespace Darkraise.AotTests.Modules;

// One serve of a JPEG built in memory to a PNG and a JPEG tier, compared with the SHA-256 the JIT run gave. Mitchell is
// polynomial (Lanczos3 calls Math.Sin, whose last bit differs between C runtimes), so the bytes must match everywhere.
internal static class ServingChecks
{
    internal static void Register(List<Check> checks) =>
        checks.Add(new("Imaging/Serving", "a JPEG serves to PNG and JPEG tiers with Mitchell", Serve));

    private static void Serve(CheckContext context)
    {
        using IByteSource source = ByteSource.FromMemory(Jpeg(context));
        using var png = new MemoryStream();
        using var jpeg = new MemoryStream();
        var request = new ServeRequest
        {
            Outputs =
            [
                new ServeOutput
                {
                    Destination = png,
                    FormatId = "png",
                    Size = new SizeI(60, 60),
                    Filter = ResampleFilter.Mitchell,
                },
                new ServeOutput
                {
                    Destination = jpeg,
                    FormatId = "jpeg",
                    Size = new SizeI(24, 24),
                    Mode = ResizeMode.Cover,
                    Filter = ResampleFilter.Mitchell,
                },
            ],
        };

        ServeResult result = ImageServer.Serve(source, request);

        context.Require(result.Outputs[0].Size == new SizeI(60, 45), $"the PNG tier is {result.Outputs[0].Size}");
        context.Require(result.Outputs[1].Size == new SizeI(24, 24), $"the JPEG tier is {result.Outputs[1].Size}");
        Pinned(context, "PNG", png, "de4a95966d6f535c282c97031d12d68929262ceff051cb4c6038cbd67651d60b");
        Pinned(context, "JPEG", jpeg, "36a4d505e49a140bd321fae8f1db210a402aca33bf6d554b734e485128c2bae4");
    }

    private static void Pinned(CheckContext context, string label, MemoryStream stream, string expected)
    {
        string hash = Convert.ToHexStringLower(SHA256.HashData(stream.ToArray()));
        context.Require(hash == expected, $"the {label} tier is {hash}, not {expected}");
    }

    private static byte[] Jpeg(CheckContext context)
    {
        const int width = 96;
        const int height = 72;
        Random random = context.Random(4101);
        using var image = PixelBuffer.Allocate(width, height, PixelFormat.Rgb8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                row[x * 3] = (byte)((x * 255 / width) ^ random.Next(0, 16));
                row[(x * 3) + 1] = (byte)(y * 255 / height);
                row[(x * 3) + 2] = (byte)((x * 7) ^ (y * 5));
            }
        }
        using var stream = new MemoryStream();
        new JpegCodec().Encode([new EncodeFrame(image)], stream, new JpegEncoderOptions(), CancellationToken.None);
        return stream.ToArray();
    }
}

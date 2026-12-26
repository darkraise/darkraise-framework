using System.Buffers;
using System.IO.Compression;
using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Bits;
using Darkraise.IO.Containers;

namespace Darkraise.AotTests.Modules;

// The camera raw decoder under NativeAOT, on files built here: a Bayer mosaic in one lossless JPEG strip, a picture of
// 32-bit floats in a Deflate strip, and a raw of a kind no reader takes.
internal static class RawChecks
{
    private const string Module = "Imaging/Formats/Raw";

    internal static void Register(List<Check> checks)
    {
        checks.Add(new(Module, "a DNG of a lossless JPEG mosaic decodes to camera space", Mosaic));
        checks.Add(new(Module, "a DNG of Deflate floats decodes to camera space", Floats));
        checks.Add(new(Module, "a raw of an unknown kind is refused by name", Unknown));
    }

    // 40x32 samples of 2,048 at red and blue and 2,049 at green, under a white level of 4,000.
    private static void Mosaic(CheckContext context)
    {
        const int Width = 40;
        const int Height = 32;
        var stream = new ArrayBufferWriter<byte>();
        stream.Write((byte[])[0xFF, 0xD8, 0xFF, 0xC4, 0, 21, 0, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1]);
        stream.Write((byte[])[0xFF, 0xC3, 0, 11, 12, 0, Height, 0, Width, 1, 1, 0x11, 0]);
        stream.Write((byte[])[0xFF, 0xDA, 0, 8, 1, 1, 0, 1, 0, 0]);
        // A difference of 0 takes the bit 0, one of 1 or -1 the bits 10 and its sign.
        var bits = new MsbBitWriter(stream);
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                int predicted =
                    x > 0 ? Sample(x - 1, y)
                    : y > 0 ? Sample(x, y - 1)
                    : 2048;
                int difference = Sample(x, y) - predicted;
                if (difference == 0)
                    bits.Write(0, 1);
                else
                    bits.Write(difference > 0 ? 0b101u : 0b100u, 3);
            }
        }

        bits.PadToByte(false);
        bits.Flush();
        stream.Write((byte[])[0xFF, 0xD9]);
        byte[] file = TiffChecks.Build(
            ifd =>
            {
                Common(ifd, Width, Height, compression: 7, photometric: 32803);
                ifd.Add(258, 3, [16]);
                ifd.Add(277, 3, [1]);
                ifd.Add(33421, 3, [2, 2]);
                ifd.Add(33422, 1, [0, 1, 1, 2]);
                ifd.Add(50717, 3, [4000]);
            },
            273,
            279,
            [stream.WrittenSpan.ToArray()]
        );

        // 2,048 / 4,000 and 2,049 / 4,000 of 65,535.
        Decode(context, file, new SizeI(Width, Height), (_, _) => (33554, 33570, 33554));

        static int Sample(int x, int y) => 2048 + ((x ^ y) & 1);
    }

    // 16x8 pixels of three floats, blue rising by a sixteenth a column.
    private static void Floats(CheckContext context)
    {
        const int Width = 16;
        const int Height = 8;
        var samples = new float[Width * Height * 3];
        for (int i = 0; i < Width * Height; i++)
        {
            samples[i * 3] = 0.25f;
            samples[(i * 3) + 1] = 0.75f;
            samples[(i * 3) + 2] = i % Width / 16f;
        }

        using var packed = new MemoryStream();
        using (var deflate = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true))
            deflate.Write(MemoryMarshal.AsBytes(samples.AsSpan()));
        byte[] file = TiffChecks.Build(
            ifd =>
            {
                Common(ifd, Width, Height, compression: 8, photometric: 34892);
                ifd.Add(258, 3, [32, 32, 32]);
                ifd.Add(277, 3, [3]);
                ifd.Add(339, 3, [3, 3, 3]);
            },
            273,
            279,
            [packed.ToArray()]
        );

        // The sixteenths of 65,535, rounded.
        ushort[] sixteenths =
        [
            0,
            4096,
            8192,
            12288,
            16384,
            20480,
            24576,
            28672,
            32768,
            36863,
            40959,
            45055,
            49151,
            53247,
            57343,
            61439,
        ];
        Decode(context, file, new SizeI(Width, Height), (x, _) => (16384, 49151, sixteenths[x]));
    }

    private static void Unknown(CheckContext context)
    {
        // A Mamiya MEF: a TIFF whose maker has no reader.
        byte[] file = TiffChecks.Build(
            ifd =>
            {
                ifd.Add(256, 4, [1]);
                ifd.Add(257, 4, [1]);
                ifd.AddAscii(271, "Mamiya");
            },
            273,
            279,
            [
                [0],
            ]
        );
        using IByteSource source = ByteSource.FromMemory(file);
        try
        {
            new RawDecoder().ReadCameraColor(source, DecodeLimits.Default);
            context.Require(false, "a MEF was read");
        }
        catch (RawDecodeException e)
        {
            context.Require(e.Message.Contains("a camera's own TIFF", StringComparison.Ordinal), e.Message);
        }
    }

    private static void Common(TiffIfdBuilder ifd, int width, int height, ulong compression, ulong photometric)
    {
        ifd.Add(254, 4, [0]);
        ifd.Add(256, 4, [(ulong)width]);
        ifd.Add(257, 4, [(ulong)height]);
        ifd.Add(259, 3, [compression]);
        ifd.Add(262, 3, [photometric]);
        ifd.Add(278, 4, [(ulong)height]);
        ifd.Add(50706, 1, [1, 4, 0, 0]);
        // From XYZ to the camera, under D65.
        ifd.AddRationals(
            50721,
            10,
            [
                (6722, 10000),
                (-635, 10000),
                (-963, 10000),
                (-4287, 10000),
                (12460, 10000),
                (2028, 10000),
                (-908, 10000),
                (2162, 10000),
                (5668, 10000),
            ]
        );
        // A balance of 1 keeps the interpolation exact on flat colours; another drops a sample's fraction.
        ifd.AddRationals(50728, 5, [(1, 1), (1, 1), (1, 1)]);
        ifd.Add(50778, 3, [21]);
    }

    private static void Decode(
        CheckContext context,
        byte[] file,
        SizeI size,
        Func<int, int, (int Red, int Green, int Blue)> expected
    )
    {
        using var sink = new BufferSink();
        RawCameraColor color;
        using (IByteSource source = ByteSource.FromMemory(file))
            color = new RawDecoder().DecodeCameraSpace(source, DecodeLimits.Default, sink);
        using PixelBuffer image = sink.TakeBuffer();
        // Each row of the camera's matrix adds up to 1: the camera's white is white.
        for (int row = 0; row < 3; row++)
        {
            float sum = color.RgbCam[row * 4] + color.RgbCam[(row * 4) + 1] + color.RgbCam[(row * 4) + 2];
            context.Require(Math.Abs(sum - 1) < 1e-5f, $"row {row} of the camera's matrix adds up to {sum}");
        }

        context.Require(
            image.Format == PixelFormat.Bgra16 && image.Width == size.Width && image.Height == size.Height,
            $"decoded {image.Width}x{image.Height} {image.Format}, not {size.Width}x{size.Height} Bgra16"
        );
        for (int y = 0; y < size.Height; y++)
        {
            ReadOnlySpan<ushort> row = MemoryMarshal.Cast<byte, ushort>(image.GetRow(0, y));
            for (int x = 0; x < size.Width; x++)
            {
                (int red, int green, int blue) = expected(x, y);
                if (row[x * 4] != blue || row[(x * 4) + 1] != green || row[(x * 4) + 2] != red || row[(x * 4) + 3] != 65535)
                {
                    context.Require(
                        false,
                        $"pixel ({x}, {y}) is {row[(x * 4) + 2]}, {row[(x * 4) + 1]}, {row[x * 4]}, not {red}, {green}, {blue}"
                    );
                    return;
                }
            }
        }
    }
}

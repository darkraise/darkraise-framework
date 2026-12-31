using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Heic.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Files;

// Frames, the files the encoder makes of them, and what HeicCodec reads back.
internal static class HeicStills
{
    // A PNG of conformance/avif-encode/sources.
    internal static PixelBuffer Source(string name)
    {
        using IByteSource file = ByteSource.FromFile(
            VerificationAssets.Path(Path.Combine("conformance", "avif-encode", "sources", $"{name}.png"))
        );
        return CodecRegistry.CreateDefault().DecodeToBuffer(file);
    }

    // An 8-bit frame whose samples are functions of their channel and position.
    internal static PixelBuffer Paint(SizeI size, PixelFormat format, Func<int, int, int, int> sample)
    {
        var buffer = PixelBuffer.Allocate(size.Width, size.Height, format);
        int channels = format.ChannelCount;
        for (int y = 0; y < size.Height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int at = 0; at < size.Width * channels; at++)
                row[at] = (byte)sample(at % channels, at / channels, y);
        }

        return buffer;
    }

    // Flat areas whose colour steps every 1,024 columns, chroma included, so a misplaced tile shows; alpha falls with y.
    internal static int Smooth(int channel, int x, int y) =>
        channel == 3 ? 255 - y : 40 + (60 * channel) + (x / 1024 * (5 + (3 * channel)) % 80) + (y / 16);

    internal static byte[] Encode(
        PixelBuffer source,
        HeicEncoderOptions options,
        Action<HevcEncoderPicture>? finished = null,
        CancellationToken cancellationToken = default
    )
    {
        using var output = new MemoryStream();
        HeicStillEncoder.Encode([new EncodeFrame(source)], output, options, cancellationToken, finished);
        return output.ToArray();
    }

    internal static (ImageInfo Info, PixelBuffer Pixels) Decode(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        using var sink = new BufferSink();
        ImageInfo info = new HeicCodec().Decode(source, new DecodeRequest(), sink, CancellationToken.None);
        return (info, sink.TakeBuffer());
    }

    // The peak signal to noise ratio over the colour channels, or over alpha alone, each sample as a part of its format's
    // full scale.
    internal static double Psnr(PixelBuffer expected, PixelBuffer actual, bool alpha = false)
    {
        int channels = expected.Format.ChannelCount;
        int first = alpha ? channels - 1 : 0;
        int end = alpha || expected.Format.AlphaMode == AlphaMode.None ? channels : channels - 1;
        double error = 0;
        for (int y = 0; y < expected.Height; y++)
        {
            for (int x = 0; x < expected.Width; x++)
            {
                for (int c = first; c < end; c++)
                {
                    double difference = Sample(expected, (x * channels) + c, y) - Sample(actual, (x * channels) + c, y);
                    error += difference * difference;
                }
            }
        }

        return -10 * Math.Log10(error / ((double)expected.Width * expected.Height * (end - first)));
    }

    private static double Sample(PixelBuffer buffer, int at, int y) =>
        buffer.Format.SampleType == SampleType.UInt16
            ? MemoryMarshal.Cast<byte, ushort>(buffer.GetRow(0, y))[at] / 65535.0
            : buffer.GetRow(0, y)[at] / 255.0;
}

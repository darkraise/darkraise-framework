using System.Text;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Compression;

namespace Darkraise.Imaging.Codecs.Gif;

/// <summary>
/// The GIF codec: encodes one or more straight <see cref="PixelFormat.Bgra8"/> frames as a GIF89a, each frame
/// full-canvas with its own palette and disposal 2 (restore to background). It does not decode.
/// </summary>
public sealed class GifCodec : IImageCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public GifCodec() { }

    private static readonly ImageFormatInfo Info = new("gif", "GIF", ["image/gif"], [".gif"]);

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities => CodecCapabilities.Encode | CodecCapabilities.MultiFrameEncode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => [PixelFormat.Bgra8];

    /// <inheritdoc />
    public MetadataSupport MetadataSupport => MetadataSupport.None;

    /// <inheritdoc />
    public int SniffLength => 4;

    /// <inheritdoc />
    public bool Sniff(ReadOnlySpan<byte> header) => header.StartsWith("GIF8"u8);

    /// <inheritdoc />
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        return Describe(GifBlockReader.Read(source, limits, cancellationToken));
    }

    // Every frame is delivered as Rgba8 at the canvas size; one frame is a still with no animation (Decision 8 and 9:
    // loop count in plays, delays as stored centiseconds).
    internal static ImageInfo Describe(GifFile gif) =>
        new()
        {
            FormatId = Info.Id,
            Width = gif.CanvasWidth,
            Height = gif.CanvasHeight,
            PixelFormat = PixelFormat.Rgba8,
            BitsPerSample = 8,
            FrameCount = gif.Frames.Count,
            Animation =
                gif.Frames.Count > 1
                    ? new AnimationInfo
                    {
                        LoopCount = gif.LoopCount,
                        FrameDelays = [.. gif.Frames.Select(f => TimeSpan.FromTicks(f.DelayCs * 100_000L))],
                    }
                    : null,
            Warnings = gif.Warnings,
            IccProfile = gif.IccProfile,
            Xmp = gif.Xmp,
        };

    /// <inheritdoc />
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The GIF codec does not decode.");

    /// <inheritdoc />
    public void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        EncoderOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        var gif = options as GifEncoderOptions ?? new GifEncoderOptions();
        SizeI? canvas = null;
        foreach (EncodeFrame frame in frames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PixelBuffer buffer = frame.Buffer;
            if (buffer.Format != PixelFormat.Bgra8)
                throw new ArgumentException($"GIF encodes Bgra8, not {buffer.Format}.", nameof(frames));
            var size = new SizeI(buffer.Width, buffer.Height);
            if (canvas is null)
            {
                if (size.Width > ushort.MaxValue || size.Height > ushort.MaxValue)
                    throw new ArgumentException("A GIF side must be 1 to 65,535 pixels.", nameof(frames));
                canvas = size;
                WriteHeader(output, size, gif.LoopForever);
            }
            else if (size != canvas)
            {
                throw new ArgumentException(
                    $"Every frame must be {canvas.Value.Width}x{canvas.Value.Height}, not {size.Width}x{size.Height}.",
                    nameof(frames)
                );
            }
            long centiseconds = frame.Delay.Ticks / (TimeSpan.TicksPerMillisecond * 10);
            if (centiseconds is < 0 or > ushort.MaxValue)
                throw new ArgumentException($"A GIF frame delay must be 0 to {ushort.MaxValue} centiseconds.", nameof(frames));
            WriteFrame(output, buffer, size, (int)centiseconds, gif.Dither, cancellationToken);
        }
        if (canvas is null)
            throw new ArgumentException("There is no frame to encode.", nameof(frames));
        output.WriteByte(0x3B);
    }

    private static void WriteHeader(Stream output, SizeI size, bool loopForever)
    {
        output.Write("GIF89a"u8);
        WriteU16(output, size.Width);
        WriteU16(output, size.Height);
        // No global table; the 0x70 marks 8-bit source colour depth.
        output.Write([0x70, 0, 0]);
        if (loopForever)
        {
            output.Write([0x21, 0xFF, 11]);
            output.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"));
            output.Write([3, 1, 0, 0, 0]);
        }
    }

    private static void WriteFrame(
        Stream output,
        PixelBuffer buffer,
        SizeI size,
        int delayCentiseconds,
        bool dither,
        CancellationToken cancellationToken
    )
    {
        int rowBytes = size.Width * 4;
        byte[] tight = CodecBuffers.Rent(rowBytes * size.Height);
        GifIndexed frame;
        try
        {
            for (int y = 0; y < size.Height; y++)
            {
                if (y % 256 == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                buffer.GetRow(0, y).CopyTo(tight.AsSpan(y * rowBytes, rowBytes));
            }
            frame = GifQuantizer.Quantize(tight.AsSpan(0, rowBytes * size.Height), size, dither);
        }
        finally
        {
            CodecBuffers.Return(tight);
        }

        bool transparent = frame.TransparentIndex >= 0;
        output.Write([0x21, 0xF9, 4, (byte)(transparent ? 0x09 : 0x08)]);
        WriteU16(output, delayCentiseconds);
        output.Write([(byte)(transparent ? frame.TransparentIndex : 0), 0]);

        int entries = frame.PaletteRgb.Length / 3;
        int bits = 1;
        while ((1 << bits) < entries)
            bits++;
        output.WriteByte(0x2C);
        WriteU16(output, 0);
        WriteU16(output, 0);
        WriteU16(output, size.Width);
        WriteU16(output, size.Height);
        output.WriteByte((byte)(0x80 | (bits - 1)));
        var table = new byte[(1 << bits) * 3];
        frame.PaletteRgb.CopyTo(table, 0);
        output.Write(table);

        cancellationToken.ThrowIfCancellationRequested();
        int minCodeSize = Math.Max(2, bits);
        output.WriteByte((byte)minCodeSize);
        var writer = new GifSubBlockWriter(output);
        var encoder = new LzwEncoder(LzwOptions.Gif(minCodeSize), writer);
        encoder.Encode(frame.Indices);
        encoder.Finish();
        writer.Complete();
    }

    private static void WriteU16(Stream output, int value)
    {
        output.WriteByte((byte)value);
        output.WriteByte((byte)(value >> 8));
    }
}

using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl.Encoding;

// What the tests of whole files share: the rows of encode.json, drawn pictures, and encoding and decoding with the codec.
internal static class JxlEncodeFiles
{
    public static readonly JpegXlCodec Codec = new();
    private static readonly CodecRegistry Sources = CodecRegistry.CreateDefault();

    public static List<JsonElement> Rows(string name)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(JxlEncodeCorpus.Root, "encode.json")));
        return [.. document.RootElement.GetProperty(name).EnumerateArray().Select(row => row.Clone())];
    }

    public static string FormatName(PixelFormat format)
    {
        string colours =
            format.ColorModel == ColorModel.Gray ? "gray"
            : format.ChannelOrder == ChannelOrder.Bgr ? "bgr"
            : "rgb";
        string alpha =
            format.AlphaMode == AlphaMode.None ? ""
            : format.ColorModel == ColorModel.Gray ? "alpha"
            : "a";
        return colours + alpha + (format.SampleType == SampleType.UInt16 ? "16" : "8");
    }

    public static PixelBuffer Source(byte[] file) => Sources.DecodeToBuffer(ByteSource.FromMemory(file));

    public static byte[] EncodeFile(IEnumerable<EncodeFrame> frames, EncoderOptions options)
    {
        using var output = new MemoryStream();
        Codec.Encode(frames, output, options, CancellationToken.None);
        return output.ToArray();
    }

    public static ImageInfo Identify(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return Codec.Identify(source, DecodeLimits.Default, CancellationToken.None);
    }

    public static PixelBuffer Decode(byte[] file, int frame = 0)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        using var sink = new BufferSink();
        Codec.Decode(source, new DecodeRequest { Frame = frame }, sink, CancellationToken.None);
        return sink.TakeBuffer();
    }

    // Every sample in row order, colours as red, green and blue.
    public static ushort[] Samples(PixelBuffer picture)
    {
        PixelFormat format = picture.Format;
        bool wide = format.SampleType == SampleType.UInt16;
        int channels = format.BytesPerPixel(0) / (wide ? 2 : 1);
        ushort[] samples = new ushort[picture.Width * picture.Height * channels];
        for (int y = 0; y < picture.Height; y++)
        {
            Span<byte> row = picture.GetRow(0, y);
            Span<ushort> target = samples.AsSpan(y * picture.Width * channels, picture.Width * channels);
            for (int i = 0; i < target.Length; i++)
            {
                int place = i;
                if (format.ChannelOrder == ChannelOrder.Bgr && i % channels < 3)
                {
                    place = i + 2 - (2 * (i % channels));
                }

                target[i] = wide ? MemoryMarshal.Cast<byte, ushort>(row)[place] : row[place];
            }
        }

        return samples;
    }

    // Bands of a slope with noise beside flat rectangles, so that groups differ in what suits them.
    public static PixelBuffer Drawn(int width, int height, PixelFormat format, int seed)
    {
        var random = new Random(seed);
        var picture = PixelBuffer.Allocate(width, height, format);
        bool wide = format.SampleType == SampleType.UInt16;
        int channels = format.BytesPerPixel(0) / (wide ? 2 : 1);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = picture.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                bool flat = ((x / 90) + (y / 40)) % 3 == 0;
                for (int c = 0; c < channels; c++)
                {
                    int value = flat ? (40 * c) + (seed * 7) : (x * (c + 1)) + (y * 2) + random.Next(5);
                    if (wide)
                    {
                        MemoryMarshal.Cast<byte, ushort>(row)[(x * channels) + c] = (ushort)((value * 97) + random.Next(9));
                    }
                    else
                    {
                        row[(x * channels) + c] = (byte)value;
                    }
                }
            }
        }

        return picture;
    }

    public static List<(uint Type, byte[] Payload)> Boxes(byte[] file)
    {
        var boxes = new List<(uint, byte[])>();
        for (int position = 0; position < file.Length; )
        {
            int size = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(position));
            uint type = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(position + 4));
            boxes.Add((type, file[(position + 8)..(position + size)]));
            position += size;
        }

        return boxes;
    }
}

// Counts what is written and keeps nothing.
internal sealed class CountingStream : Stream
{
    private long _length;

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => _length;
    public override long Position
    {
        get => _length;
        set => throw new NotSupportedException();
    }

    public override void Flush() { }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => _length += count;

    public override void Write(ReadOnlySpan<byte> buffer) => _length += buffer.Length;
}

// A picture's memory whose pixels nobody may look at.
internal sealed class UnreadableMemory(int length) : MemoryManager<byte>
{
    public override Memory<byte> Memory => CreateMemory(length);

    public override Span<byte> GetSpan() => throw new InvalidOperationException("The pixels are read.");

    public override MemoryHandle Pin(int elementIndex = 0) => throw new NotSupportedException();

    public override void Unpin() { }

    protected override void Dispose(bool disposing) { }
}

// The pixels of picture, whose reader is noticed once it has taken more than reads spans.
internal sealed class WatchedMemory(PixelBuffer picture, int reads, Action noticed) : MemoryManager<byte>
{
    private readonly byte[] _pixels = picture.GetPlane(0).ToArray();
    private int _reads;

    public override Memory<byte> Memory => CreateMemory(_pixels.Length);

    public override Span<byte> GetSpan()
    {
        if (_reads++ == reads)
        {
            noticed();
        }

        return _pixels;
    }

    public override MemoryHandle Pin(int elementIndex = 0) => throw new NotSupportedException();

    public override void Unpin() { }

    protected override void Dispose(bool disposing) { }
}

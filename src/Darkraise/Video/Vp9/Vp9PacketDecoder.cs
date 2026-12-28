using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Media;

namespace Darkraise.Video.Vp9;

/// <summary>Decodes the packets of a track of VP9, each of which may hold several frames.</summary>
internal sealed class Vp9PacketDecoder(MediaTrack track, VideoDecodeOptions options) : VideoPacketDecoder("VP9", track, options)
{
    private readonly Vp9FrameDecoder _decoder = new(options.Limits, options.ThreadCount);

    private protected override bool TryDecodeNext(in MediaPacket packet)
    {
        ReadOnlySpan<byte> data = packet.Data.Span;
        try
        {
            Span<int> sizes = stackalloc int[8];
            int count = ReadIndex(data, sizes);
            foreach (int size in sizes[..count])
            {
                if (size > data.Length)
                    throw new MalformedFileException("A frame is longer than its packet.");
                // A frame without bytes stands for one that was left out.
                if (size > 0)
                    Decode(data[..size], packet);
                data = data[size..];
            }

            // Without an index one frame may follow the other, and zeros may follow the last.
            while (count == 0 && data.ContainsAnyExcept((byte)0))
            {
                data = data[Decode(data, packet)..];
                data = data[Math.Max(data.IndexOfAnyExcept((byte)0), 0)..];
            }
        }
        catch (MalformedFileException)
        {
            _decoder.Forget();
            return false;
        }

        return true;
    }

    private protected override void Forget() => _decoder.Forget();

    private int Decode(ReadOnlySpan<byte> data, in MediaPacket packet)
    {
        int length = _decoder.Decode(data, out Vp9Reference? shown);
        if (shown is null)
            return length;
        Vp9Format format = shown.Format;
        Show(
            new VideoFrame(shown.Picture, shown.Width, shown.Height, format.Depth, ChromaOf(format), shown.Color)
            {
                Time = TimeOf(packet.Time),
                Duration = TimeOf(packet.Duration),
                IsKey = _decoder.IsKey,
            }
        );
        return length;
    }

    private static ChromaFormat ChromaOf(Vp9Format format) =>
        format.IsHalfWide
            ? format.IsHalfHigh
                ? ChromaFormat.Yuv420
                : ChromaFormat.Yuv422
            : format.IsHalfHigh
                ? ChromaFormat.Yuv440
                : ChromaFormat.Yuv444;

    // Reads how long the frames are, which may stand at the end of a packet.
    private static int ReadIndex(ReadOnlySpan<byte> data, Span<int> sizes)
    {
        if (data.IsEmpty)
            return 0;
        byte mark = data[^1];
        if ((mark & 0xE0) != 0xC0)
            return 0;
        int count = (mark & 7) + 1,
            bytes = (mark >> 3 & 3) + 1,
            length = 2 + bytes * count;
        if (data.Length < length || data[^length] != mark)
            return 0;
        ReadOnlySpan<byte> index = data.Slice(data.Length - length + 1, bytes * count);
        Span<byte> number = stackalloc byte[4];
        for (int i = 0; i < count; i++)
        {
            number.Clear();
            index.Slice(i * bytes, bytes).CopyTo(number);
            sizes[i] = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(number), int.MaxValue);
        }

        return count;
    }
}

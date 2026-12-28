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
        Vp9Reference? shown = null;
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
                    _decoder.Decode(data[..size], out shown);
                data = data[size..];
            }

            // Without an index a frame may follow one that shows another again, and zeros may follow the last.
            bool isMore = count == 0 && !data.IsEmpty;
            while (isMore)
            {
                data = data[_decoder.Decode(data, out shown)..];
                int next = data.IndexOfAnyExcept((byte)0);
                isMore = next >= 0;
                data = data[Math.Max(next, 0)..];
            }
        }
        catch (MalformedFileException)
        {
            _decoder.Forget();
            return false;
        }

        // As in libvpx a packet has one picture, that of its last frame.
        if (shown is not null)
            Show(shown, packet);
        return true;
    }

    private protected override void Forget() => _decoder.Forget();

    private void Show(Vp9Reference shown, in MediaPacket packet)
    {
        Vp9Format format = shown.Format;
        Show(
            new VideoFrame(shown.Picture, shown.Width, shown.Height, format.Depth, ChromaOf(format), shown.Color)
            {
                Time = TimeOf(packet.Time),
                Duration = TimeOf(packet.Duration),
                IsKey = _decoder.IsKey,
            }
        );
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

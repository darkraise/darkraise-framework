using System.Text;

namespace Darkraise.Audio.Metadata.Id3;

/// <summary>Writes ID3 2.4.</summary>
internal static class Id3Writer
{
    private const int MaxSize = (1 << 28) - 1;

    internal static void WriteFrame(MemoryStream stream, Id3Frame frame)
    {
        stream.Write(Encoding.ASCII.GetBytes(frame.Id));
        WriteSize(stream, frame.Data.Length);
        stream.Write([0, 0]);
        stream.Write(frame.Data);
    }

    /// <summary>Writes a tag, or nothing when there are no frames: a tag has at least one.</summary>
    /// <param name="frames">The frames.</param>
    /// <param name="room">How long the tag of the file was, whose place the new one takes if it fits.</param>
    internal static byte[] Write(List<Id3Frame> frames, long room)
    {
        if (frames.Count == 0)
            return [];
        using var stream = new MemoryStream();
        stream.Write("ID3\u0004\0\0"u8);
        WriteSize(stream, 0);
        foreach (Id3Frame frame in frames)
            WriteFrame(stream, frame);
        long length = stream.Length <= room && room <= int.MaxValue ? room : stream.Length + 2048;
        stream.SetLength(length);
        stream.Position = 6;
        WriteSize(stream, length - 10);
        return stream.ToArray();
    }

    private static void WriteSize(MemoryStream stream, long size)
    {
        if (size > MaxSize)
            throw new ArgumentException("An ID3 tag holds at most 256 MiB.");
        stream.Write([(byte)(size >> 21), (byte)((size >> 14) & 127), (byte)((size >> 7) & 127), (byte)(size & 127)]);
    }

    internal static int ReadSize(ReadOnlySpan<byte> bytes) =>
        ((bytes[0] & 127) << 21) | ((bytes[1] & 127) << 14) | ((bytes[2] & 127) << 7) | (bytes[3] & 127);
}

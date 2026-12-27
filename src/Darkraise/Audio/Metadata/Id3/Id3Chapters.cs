using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Darkraise.Audio.Metadata.Id3;

/// <summary>The chapters of a podcast: a frame for each, and one that lists them (ID3v2 Chapter Frame Addendum).</summary>
internal static class Id3Chapters
{
    // One list counts its chapters in a byte.
    private const int MaxList = 255;

    /// <summary>How long the part before the frames within a chapter or a list is; null when it is cut off.</summary>
    internal static int? HeadLength(string id, ReadOnlySpan<byte> data)
    {
        int end = data.IndexOf((byte)0);
        if (end < 0)
            return null;
        int at = end + 1;
        if (id == "CHAP")
            return at + 16 <= data.Length ? at + 16 : null;
        if (at + 2 > data.Length)
            return null;
        int count = data[at + 1];
        at += 2;
        for (int i = 0; i < count; i++)
        {
            int length = data[at..].IndexOf((byte)0);
            if (length < 0)
                return null;
            at += length + 1;
        }

        return at;
    }

    internal static List<AudioChapter> Read(List<Id3Frame> frames)
    {
        var chapters = new List<AudioChapter>();
        foreach (Id3Frame frame in frames)
        {
            if (frame.Id != "CHAP" || HeadLength("CHAP", frame.Data) is not { } head)
                continue;
            uint start = BinaryPrimitives.ReadUInt32BigEndian(frame.Data.AsSpan(head - 16));
            (string title, _) = Split(frame.Data.AsSpan(head));
            if (start != uint.MaxValue)
                chapters.Add(new(TimeSpan.FromMilliseconds(start), title));
        }

        return [.. chapters.OrderBy(chapter => chapter.Start)];
    }

    // The title of a chapter, and its other frames: a picture or an address.
    private static (string Title, byte[] Others) Split(ReadOnlySpan<byte> frames)
    {
        string? title = null;
        using var others = new MemoryStream();
        while (frames.Length > 10)
        {
            int size = Id3Writer.ReadSize(frames[4..]);
            if (size > frames.Length - 10)
                break;
            if (!frames.StartsWith("TIT2"u8))
                others.Write(frames[..(10 + size)]);
            else if (size > 1)
                title ??= Id3Text.ReadFirst(frames[10], frames.Slice(11, size - 1));
            frames = frames[(10 + size)..];
        }

        return (title ?? "", others.ToArray());
    }

    /// <summary>Writes chapters.</summary>
    /// <param name="chapters">The chapters.</param>
    /// <param name="duration">How long the file plays.</param>
    /// <param name="old">The frames of the file. What a chapter that starts at the same time has besides its title is kept.</param>
    internal static List<Id3Frame> Write(IReadOnlyList<AudioChapter> chapters, TimeSpan? duration, List<Id3Frame> old)
    {
        var others = new Dictionary<uint, byte[]>();
        foreach (Id3Frame frame in old)
        {
            if (frame.Id == "CHAP" && HeadLength("CHAP", frame.Data) is { } head)
                others.TryAdd(
                    BinaryPrimitives.ReadUInt32BigEndian(frame.Data.AsSpan(head - 16)),
                    Split(frame.Data.AsSpan(head)).Others
                );
        }

        var frames = new List<Id3Frame>();
        if (chapters.Count == 0)
            return frames;
        if (chapters.Count > MaxList * MaxList)
            throw new ArgumentException($"An ID3 tag has at most {MaxList * MaxList} chapters.", nameof(chapters));
        string[] ids = [.. Enumerable.Range(0, chapters.Count).Select(number => Name("chp", number))];
        if (ids.Length <= MaxList)
            frames.Add(List("toc", true, ids));
        else
        {
            string[][] parts = [.. ids.Chunk(MaxList)];
            frames.Add(List("toc", true, [.. parts.Select((_, number) => Name("toc", number))]));
            frames.AddRange(parts.Select((part, number) => List(Name("toc", number), false, part)));
        }

        Span<byte> numbers = stackalloc byte[16];
        for (int i = 0; i < chapters.Count; i++)
        {
            uint start = (uint)chapters[i].Start.TotalMilliseconds;
            uint end = i + 1 < chapters.Count ? (uint)chapters[i + 1].Start.TotalMilliseconds : LastEnd(start);
            using var stream = new MemoryStream();
            stream.Write(Encoding.ASCII.GetBytes(ids[i]));
            stream.WriteByte(0);
            BinaryPrimitives.WriteUInt32BigEndian(numbers, start);
            BinaryPrimitives.WriteUInt32BigEndian(numbers[4..], end);
            // The places in the file, which are not used when they are all ones.
            numbers[8..].Fill(0xFF);
            stream.Write(numbers);
            Id3Writer.WriteFrame(stream, new("TIT2", Id3Text.Write(chapters[i].Title)));
            if (others.Remove(start, out byte[]? kept))
                stream.Write(kept);
            frames.Add(new("CHAP", stream.ToArray()));
        }

        return frames;

        uint LastEnd(uint start) => Math.Max(start, (uint)Math.Clamp(duration?.TotalMilliseconds ?? 0, 0, uint.MaxValue - 1));
    }

    private static string Name(string kind, int number) => string.Create(CultureInfo.InvariantCulture, $"{kind}{number}");

    private static Id3Frame List(string id, bool isFirst, string[] children)
    {
        // Ordered, and for the first list that no other names it.
        byte flags = (byte)(isFirst ? 3 : 1);
        return new(
            "CTOC",
            [
                .. Encoding.ASCII.GetBytes(id),
                0,
                flags,
                (byte)children.Length,
                .. children.SelectMany(child => (byte[])[.. Encoding.ASCII.GetBytes(child), 0]),
            ]
        );
    }
}

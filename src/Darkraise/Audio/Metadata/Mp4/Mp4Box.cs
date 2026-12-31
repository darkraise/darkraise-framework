using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;

namespace Darkraise.Audio.Metadata.Mp4;

/// <summary>A part of an MP4 file: a type of four letters, and bytes or more parts (ISO/IEC 14496-12).</summary>
internal sealed class Mp4Box(string type)
{
    private const int MaxDepth = 16;

    private static readonly HashSet<string> s_containers =
    [
        "moov",
        "trak",
        "mdia",
        "minf",
        "stbl",
        "udta",
        "meta",
        "ilst",
        "tref",
        "mvex",
        "moof",
        "traf",
        "mfra",
    ];

    internal string Type { get; set; } = type;

    /// <summary>The bytes, or for a part with others those before the first of them.</summary>
    internal byte[] Data { get; set; } = [];

    internal List<Mp4Box>? Children { get; private init; }

    /// <summary>Bytes behind the last part within this one.</summary>
    internal byte[] Tail { get; private set; } = [];

    /// <summary>Where the bytes were in what was read.</summary>
    internal int Offset { get; private init; }

    internal static Mp4Box With(string type, params ReadOnlySpan<Mp4Box> children) => new(type) { Children = [.. children] };

    internal static Mp4Box Of(string type, byte[] data) => new(type) { Data = data };

    internal Mp4Box? Find(string type) => Children?.Find(one => one.Type == type);

    internal Mp4Box? Find(params ReadOnlySpan<string> path)
    {
        Mp4Box? found = this;
        foreach (string type in path)
            found = found?.Find(type);
        return found;
    }

    /// <summary>Reads the parts in some bytes.</summary>
    internal static List<Mp4Box> ReadAll(
        TagSource source,
        ReadOnlySpan<byte> bytes,
        int offset,
        string parent,
        out int read,
        int depth = 0
    )
    {
        if (depth > MaxDepth)
            throw new MalformedFileException("The parts of the MP4 file are nested too deeply.");
        var boxes = new List<Mp4Box>();
        read = 0;
        // The list of a user's data may end with four zeros.
        while (bytes.Length - read >= 8)
        {
            ReadOnlySpan<byte> left = bytes[read..];
            uint size = BinaryPrimitives.ReadUInt32BigEndian(left);
            int header = 8;
            if (
                size == 1
                && left.Length >= 16
                && BinaryPrimitives.ReadUInt64BigEndian(left[8..]) is <= int.MaxValue and var large
            )
                (size, header) = ((uint)large, 16);
            if (size == 0)
                size = (uint)left.Length;
            if (size < header || size > (uint)left.Length)
                throw new MalformedFileException($"A part of the MP4 file within {parent} is longer than what it is in.");
            source.CountItem();
            string type = Encoding.Latin1.GetString(left.Slice(4, 4));
            ReadOnlySpan<byte> content = left[header..(int)size];
            int start = offset + read + header;
            // The parts of a list of tags have parts too, whatever their type is.
            boxes.Add(
                s_containers.Contains(type) || parent == "ilst"
                    ? ReadContainer(source, type, content, start, depth)
                    : new Mp4Box(type) { Data = content.ToArray(), Offset = start }
            );
            read += (int)size;
        }

        return boxes;
    }

    private static Mp4Box ReadContainer(TagSource source, string type, ReadOnlySpan<byte> content, int offset, int depth)
    {
        // It has a version, but not in files of QuickTime.
        int before = type == "meta" && content.Length >= 4 && !(content.Length >= 8 && content[4..].StartsWith("hdlr"u8)) ? 4 : 0;
        List<Mp4Box> children = ReadAll(source, content[before..], offset + before, type, out int read, depth + 1);
        return new Mp4Box(type)
        {
            Data = content[..before].ToArray(),
            Children = children,
            Tail = content[(before + read)..].ToArray(),
            Offset = offset,
        };
    }

    internal long Length => 8L + Data.Length + (Children?.Sum(one => one.Length) ?? 0) + Tail.Length;

    internal void Write(Stream destination)
    {
        long length = Length;
        if (length > int.MaxValue)
            throw new ArgumentException("The tags of the MP4 file are too long.");
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(size, (uint)length);
        destination.Write(size);
        destination.Write(Encoding.Latin1.GetBytes(Type));
        destination.Write(Data);
        foreach (Mp4Box one in Children ?? [])
            one.Write(destination);
        destination.Write(Tail);
    }
}

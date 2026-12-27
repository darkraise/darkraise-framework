using System.Buffers.Binary;
using Darkraise.Imaging;

namespace Darkraise.Audio.Metadata.Flac;

/// <summary>The blocks before the sound of a FLAC file.</summary>
internal sealed class FlacTags
{
    private const int MaxBlockBytes = (1 << 24) - 1;
    private const byte StreamInfo = 0;
    private const byte Padding = 1;
    private const byte Comment = 4;
    private const byte Picture = 6;

    private readonly TagSource _source;
    private readonly long _start;
    private readonly long _end;
    private readonly List<(byte Type, byte[] Data)> _blocks = [];
    private readonly VorbisComment _comment = new();
    private readonly Dictionary<AudioPicture, byte[]> _pictures = new(TagChanges.PictureComparer.Instance);

    /// <summary>Reads the blocks.</summary>
    /// <param name="source">The file.</param>
    /// <param name="start">Where the FLAC part begins: behind an ID3 tag, if there is one.</param>
    internal FlacTags(TagSource source, long start)
    {
        _source = source;
        _start = start;
        long offset = start + 4;
        Span<byte> buffer = stackalloc byte[4];
        for (bool isLast = false; !isLast; )
        {
            ReadOnlySpan<byte> header = source.Peek(offset, buffer);
            if (header.Length < 4)
                throw new MalformedFileException("The FLAC file ends within its headers.");
            source.CountItem();
            isLast = (header[0] & 0x80) != 0;
            byte type = (byte)(header[0] & 0x7F);
            int length = (header[1] << 16) | (header[2] << 8) | header[3];
            if (type == 127)
                throw new MalformedFileException("A header of the FLAC file has no known kind.");
            if (type != Padding)
                _blocks.Add((type, source.Read(offset + 4, length)));
            else if (length > source.Length - offset - 4)
                throw new MalformedFileException("The FLAC file ends within its headers.");
            offset += 4 + length;
        }

        _end = offset;
        if (_blocks.Count == 0 || _blocks[0].Type != StreamInfo || _blocks[0].Data.Length < 18)
            throw new MalformedFileException("The FLAC file does not begin with its stream information.");
        ulong packed = BinaryPrimitives.ReadUInt64BigEndian(_blocks[0].Data.AsSpan(10));
        uint rate = (uint)(packed >> 44);
        long frames = (long)(packed & 0xF_FFFF_FFFF);
        if (_blocks.FirstOrDefault(one => one.Type == Comment).Data is { } comment)
            _comment = VorbisComment.Parse(comment, source);
        var pictures = new List<AudioPicture>();
        foreach ((byte type, byte[] data) in _blocks)
        {
            if (type != Picture || VorbisComment.ReadPicture(data) is not { } picture)
                continue;
            pictures.Add(picture);
            _pictures.TryAdd(picture, data);
        }

        Info = new(
            AudioFormat.Flac,
            rate == 0 || frames == 0 ? null : TimeSpan.FromSeconds((double)frames / rate),
            _comment.Read(pictures, source)
        );
    }

    internal AudioTagInfo Info { get; }

    internal void Write(TagChanges changes, Stream destination)
    {
        _comment.Apply(changes, withPictures: false);
        List<(byte Type, byte[] Data)> blocks = [.. _blocks];
        int at = blocks.FindIndex(one => one.Type == Comment);
        if (at >= 0)
            blocks[at] = (Comment, _comment.Write());
        else
            blocks.Insert(1, (Comment, _comment.Write()));
        if (changes.Pictures)
        {
            blocks.RemoveAll(one => one.Type == Picture && VorbisComment.ReadPicture(one.Data) is not null);
            // The block of a picture that stays says how large it is, too.
            blocks.AddRange(
                changes.After.Pictures.Select(one =>
                    (Picture, _pictures.GetValueOrDefault(one) ?? VorbisComment.WritePicture(one))
                )
            );
        }

        if (blocks.Any(one => one.Data.Length > MaxBlockBytes))
            throw new ArgumentException("A FLAC file cannot hold a picture or comments of 16 MiB or more.", nameof(changes));

        // The sound stays where it is if there is room, so that a program that syncs files copies little.
        long used = 4 + blocks.Sum(one => 4L + one.Data.Length);
        long left = _end - _start - used;
        bool fits = left == 0 || left is >= 4 and <= 4 + MaxBlockBytes;
        long padding = fits ? left - 4 : 4096;

        _source.Copy(0, _start + 4, destination);
        for (int i = 0; i < blocks.Count; i++)
        {
            WriteHeader(destination, blocks[i].Type, blocks[i].Data.Length, isLast: padding < 0 && i == blocks.Count - 1);
            destination.Write(blocks[i].Data);
        }

        if (padding >= 0)
        {
            WriteHeader(destination, Padding, (int)padding, isLast: true);
            destination.Write(new byte[padding]);
        }

        _source.Copy(_end, _source.Length - _end, destination);
    }

    private static void WriteHeader(Stream destination, byte type, int length, bool isLast) =>
        destination.Write([(byte)(type | (isLast ? 0x80 : 0)), (byte)(length >> 16), (byte)(length >> 8), (byte)length]);
}

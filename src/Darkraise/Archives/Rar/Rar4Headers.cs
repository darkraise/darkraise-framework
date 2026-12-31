using System.Buffers.Binary;
using System.Text;
using Darkraise.Archives.Reading;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Archives.Rar;

/// <summary>The headers of RAR before version 5, after libarchive (BSD; Andres Mejia) and the <c>technote.txt</c> of RAR.</summary>
internal sealed class Rar4Headers(ArchiveOptions options, CancellationToken cancellationToken)
    : RarHeaders(options, cancellationToken)
{
    private const int BlockBytes = 7;
    private const int UnicodeComment = 1;

    private bool _isCommentUnicode;

    internal override string CommentOf(byte[] text) =>
        _isCommentUnicode ? Encoding.Unicode.GetString(text) : ArchiveNames.Decode(text, isUtf8: false, Options).TrimEnd('\0');

    internal override bool Read(IByteSource source)
    {
        long at = RarReader.Mark4.Length;
        byte[] start = new byte[BlockBytes];
        while (source.ReadAt(at, start) == BlockBytes)
        {
            byte type = start[2];
            int flags = BinaryPrimitives.ReadUInt16LittleEndian(start.AsSpan(3)),
                size = BinaryPrimitives.ReadUInt16LittleEndian(start.AsSpan(5));
            if (size < BlockBytes)
                throw Damaged();
            Account(size);
            byte[] header = new byte[size];
            if (source.ReadAt(at, header) != size)
                throw Damaged();
            var reader = new HeaderReader(header);
            reader.Take(BlockBytes);
            at += size;
            long data = 0;
            switch (type)
            {
                case 0x73 when (flags & 0x80) != 0:
                    throw Encrypted();
                case 0x74:
                case 0x7A:
                    if (
                        (Crc32.Compute(header.AsSpan(2)) & 0xFFFF) != BinaryPrimitives.ReadUInt16LittleEndian(header)
                        && !IgnoresChecksums
                    )
                        throw Damaged();
                    data = ReadFile(ref reader, type == 0x7A, flags, source, at);
                    break;
                case 0x7B:
                    return (flags & 1) != 0;
                case < 0x72 or > 0x7B:
                    throw Damaged();
                default:
                    if ((flags & 0x8000) != 0)
                        data = reader.UInt32();
                    break;
            }

            if (data > source.Length - at)
                return false;
            at += data;
        }

        return true;
    }

    private long ReadFile(ref HeaderReader reader, bool isService, int flags, IByteSource source, long at)
    {
        long packed = reader.UInt32(),
            length = reader.UInt32();
        int system = reader.Byte();
        uint crc = reader.UInt32(),
            time = reader.UInt32();
        int version = reader.Byte(),
            method = reader.Byte() - 0x30,
            nameSize = reader.UInt16();
        uint attributes = reader.UInt32();
        bool isLarge = (flags & 0x100) != 0;
        if (isLarge)
        {
            packed |= (long)reader.UInt32() << 32;
            length |= (long)reader.UInt32() << 32;
        }

        // A length of ones only is one that was not known.
        long? known = length == (isLarge ? -1 : uint.MaxValue) ? null : length;
        if (packed < 0 || known < 0)
            throw Damaged();
        string name = NameOf(reader.Take(nameSize), (flags & 0x200) != 0);
        if ((flags & 0x400) != 0)
            reader.Take(8);
        bool isFolder = (flags & 0xE0) == 0xE0,
            isUnix = system is 3 or 5;
        uint mode = isUnix ? (attributes >> 12) & 15 : 0;
        var file = new RarFile
        {
            Path = name,
            Kind =
                isFolder || mode == 4 || (!isUnix && (attributes & 0x10) != 0) ? ArchiveEntryKind.Folder
                : mode == 0xA ? ArchiveEntryKind.Link
                : mode is 0 or 8 ? ArchiveEntryKind.File
                : ArchiveEntryKind.Other,
            Length = known,
            Method = method is > 0 and <= 5 && (packed > 0 || known != 0) ? method : 0,
            IsSolid = (flags & 0x10) != 0 && !isService,
            Dictionary = 0,
            IsEncrypted = (flags & 4) != 0,
            Refusal =
                method is < 0 or > 5 ? "The entry is packed with a method that is not known."
                : method > 0 && version < 29 ? "The entry is packed as RAR did it before version 2.9, which is not read."
                : null,
            Modified = TimeOf(time, (flags & 0x1000) != 0, ref reader),
            Crc = crc,
        };
        if (!isService)
        {
            Add(file, source, at, packed, (flags & 1) != 0, (flags & 2) != 0);
        }
        else if (name == "CMT" && Comment is null && (flags & 3) == 0)
        {
            file.Parts.Add((source, at, Math.Min(packed, source.Length - at)));
            _isCommentUnicode = (attributes & UnicodeComment) != 0;
            Comment = file;
        }

        return packed;
    }

    private static DateTimeOffset? TimeOf(uint dos, bool isExtended, ref HeaderReader reader)
    {
        DateTimeOffset? time = ArchiveTime.FromDos(dos);
        if (!isExtended || reader.Left < 2)
            return time;
        int flags = reader.UInt16() >> 12,
            count = flags & 3;
        if ((flags & 8) == 0 || reader.Left < count)
            return time;
        int ticks = 0;
        for (int i = 0; i < count; i++)
            ticks = (reader.Byte() << 16) | (ticks >> 8);
        return time?.AddSeconds((flags & 4) != 0 ? 1 : 0).AddTicks(ticks);
    }

    // A name comes in the encoding of the computer that wrote it, then packed in UTF-16; or in UTF-8 alone.
    private string NameOf(ReadOnlySpan<byte> name, bool isUnicode)
    {
        int end = isUnicode ? name.IndexOf((byte)0) : -1;
        if (end < 0)
            return ArchiveNames.Decode(name, isUtf8: false, Options);
        ReadOnlySpan<byte> packed = name[(end + 1)..];
        var text = new StringBuilder();
        int at = 0,
            high = Next(packed),
            flags = 0,
            left = 0;
        while (at < packed.Length)
        {
            if (left == 0)
            {
                flags = Next(packed);
                left = 8;
            }

            left -= 2;
            if (at >= packed.Length)
                break;
            switch ((flags >> left) & 3)
            {
                case 0:
                    text.Append((char)Next(packed));
                    break;
                case 1:
                    text.Append((char)((high << 8) | Next(packed)));
                    break;
                case 2:
                    int low = Next(packed);
                    text.Append((char)((Next(packed) << 8) | low));
                    break;
                default:
                    int length = Next(packed),
                        add = (length & 0x80) != 0 ? Next(packed) : 0,
                        top = (length & 0x80) != 0 ? high << 8 : 0;
                    for (int i = (length & 0x7F) + 2; i > 0 && text.Length < end; i--)
                        text.Append((char)(top | ((name[text.Length] + add) & 0xFF)));
                    break;
            }
        }

        return text.ToString();

        int Next(ReadOnlySpan<byte> bytes) => at < bytes.Length ? bytes[at++] : 0;
    }
}

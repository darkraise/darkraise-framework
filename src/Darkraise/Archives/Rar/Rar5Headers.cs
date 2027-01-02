using System.Globalization;
using System.Text;
using Darkraise.Archives.Reading;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Archives.Rar;

/// <summary>The headers of RAR 5, after the description of the format by its maker.</summary>
internal sealed class Rar5Headers(ArchiveOptions options, CancellationToken cancellationToken)
    : RarHeaders(options, cancellationToken)
{
    private const int MaxHeader = 1 << 21;

    internal override string CommentOf(byte[] text) => Encoding.UTF8.GetString(text).TrimEnd('\0');

    internal override bool Read(IByteSource source)
    {
        long at = RarReader.Mark5.Length;
        byte[] start = new byte[16];
        while (at < source.Length)
        {
            int count = source.ReadAt(at, start);
            var sizes = new HeaderReader(start.AsSpan(0, count));
            uint crc = sizes.UInt32();
            ulong size = sizes.RarNumber();
            if (size is 0 or > MaxHeader || at + sizes.Position + (long)size > source.Length)
                throw Damaged();
            Account((int)size);
            byte[] header = new byte[sizes.Position - 4 + (int)size];
            if (source.ReadAt(at + 4, header) != header.Length || (Crc32.Compute(header) != crc && !IgnoresChecksums))
                throw Damaged();
            var reader = new HeaderReader(header);
            reader.RarNumber();
            ulong type = reader.RarNumber(),
                flags = reader.RarNumber(),
                extra = (flags & 1) != 0 ? reader.RarNumber() : 0,
                data = (flags & 2) != 0 ? reader.RarNumber() : 0;
            at += 4 + header.Length;
            if (extra > (ulong)reader.Left || data > long.MaxValue)
                throw Damaged();
            switch (type)
            {
                case 2:
                case 3:
                    ReadFile(ref reader, (int)extra, type == 3, flags, source, at, (long)data);
                    break;
                case 4:
                    throw Encrypted();
                case 5:
                    return reader.Left > 0 && (reader.RarNumber() & 1) != 0;
            }

            if ((long)data > source.Length - at)
                return false;
            at += (long)data;
        }

        return true;
    }

    private void ReadFile(
        ref HeaderReader reader,
        int extraSize,
        bool isService,
        ulong blockFlags,
        IByteSource source,
        long at,
        long packed
    )
    {
        ulong flags = reader.RarNumber(),
            length = reader.RarNumber(),
            attributes = reader.RarNumber();
        DateTimeOffset? modified = (flags & 2) != 0 ? ArchiveTime.FromUnix(reader.UInt32()) : null;
        uint? crc = (flags & 4) != 0 ? reader.UInt32() : null;
        ulong packing = reader.RarNumber(),
            system = reader.RarNumber(),
            nameSize = reader.RarNumber();
        if (nameSize > (ulong)reader.Left)
            throw Damaged();
        string name = Encoding.UTF8.GetString(reader.Take((long)nameSize));
        var extra = new Extra { Modified = modified };
        if (extraSize <= reader.Left)
        {
            reader.Take(reader.Left - extraSize);
            extra.Read(ref reader);
        }

        int version = (int)(packing & 0x3F);
        ulong mode = system == 1 ? (attributes >> 12) & 15 : 0;
        if ((flags & 8) == 0 && length > long.MaxValue)
            throw Damaged();
        var file = new RarFile
        {
            // An older version of a file is named as RAR itself names it.
            Path = extra.Version == 0 ? name : string.Create(CultureInfo.InvariantCulture, $"{name};{extra.Version}"),
            Kind =
                (flags & 1) != 0 ? ArchiveEntryKind.Folder
                : extra.LinkTarget is not null ? ArchiveEntryKind.Link
                : mode is 0 or 8 ? ArchiveEntryKind.File
                : ArchiveEntryKind.Other,
            // A link names the length and the checksum of what it leads to, without having them.
            Length =
                extra.LinkTarget is not null ? 0
                : (flags & 8) != 0 ? null
                : (long)length,
            Method = packed == 0 && (length == 0 || extra.LinkTarget is not null) ? 0 : (int)(packing >> 7) & 7,
            IsSolid = (packing & 0x40) != 0,
            Dictionary = 0x20000L << ((int)(packing >> 10) & 15),
            IsEncrypted = extra.IsEncrypted,
            Refusal = version == 0 ? null : "The entry is packed as RAR 7 does it, which is not read.",
            Modified = extra.Modified,
            LinkTarget = extra.LinkTarget,
            Crc = extra.LinkTarget is null ? crc : null,
            Digest = extra.LinkTarget is null ? extra.Digest : null,
        };
        if (!isService)
        {
            Add(file, source, at, packed, (blockFlags & 8) != 0, (blockFlags & 16) != 0);
        }
        else if (name == "CMT" && Comment is null && (blockFlags & 24) == 0)
        {
            file.Parts.Add((source, at, packed));
            Comment = file;
        }
    }

    private ref struct Extra
    {
        internal DateTimeOffset? Modified;
        internal byte[]? Digest;
        internal string? LinkTarget;
        internal bool IsEncrypted;
        internal ulong Version;

        internal void Read(ref HeaderReader reader)
        {
            while (reader.Left > 0)
            {
                ulong size = reader.RarNumber();
                // A record that does not fit is left out with what follows, as the archive is fine without it.
                if (size > (ulong)reader.Left)
                    return;
                var record = new HeaderReader(reader.Take((long)size));
                try
                {
                    ReadRecord(ref record);
                }
                catch (MalformedFileException)
                {
                    // Neither is a damaged one needed: what it says is checked by the checksum, or only a time.
                }
            }
        }

        private void ReadRecord(ref HeaderReader record)
        {
            switch (record.RarNumber())
            {
                case 1:
                    IsEncrypted = true;
                    break;
                case 2 when record.RarNumber() == 0:
                    Digest = record.Take(32).ToArray();
                    break;
                case 3:
                    ReadTime(ref record);
                    break;
                case 4:
                    record.RarNumber();
                    Version = record.RarNumber();
                    break;
                case 5:
                {
                    ulong type = record.RarNumber();
                    record.RarNumber();
                    ulong length = record.RarNumber();
                    if (length > (ulong)record.Left)
                        throw Damaged();
                    if (type is >= 1 and <= 5)
                        LinkTarget = Encoding.UTF8.GetString(record.Take((long)length));
                    break;
                }
            }
        }

        private void ReadTime(ref HeaderReader record)
        {
            ulong flags = record.RarNumber();
            if ((flags & 2) == 0)
                return;
            if ((flags & 1) == 0)
            {
                Modified = ArchiveTime.FromFileTime(record.UInt64()) ?? Modified;
                return;
            }

            uint seconds = record.UInt32();
            record.Take(((flags & 4) != 0 ? 4 : 0) + ((flags & 8) != 0 ? 4 : 0));
            int part = (flags & 0x10) != 0 ? (int)(record.UInt32() & 0x3FFFFFFF) : 0;
            Modified = ArchiveTime.FromUnix(seconds, Math.Min(part, 999_999_999));
        }
    }
}

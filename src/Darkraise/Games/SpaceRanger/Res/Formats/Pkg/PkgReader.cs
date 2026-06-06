using System;
using System.Collections.Generic;
using System.Text;
using Darkraise.Games.SpaceRanger.Res.Io;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Pkg;

public static class PkgReader
{
    internal const int FileRecArrayHeaderSize = 12;
    internal const int EntrySize = 158;
    internal const int NameFieldSize = 63;
    internal const int EntryNameOffset = 8;
    internal const int EntryDataTypeOffset = 134;
    internal const int EntryOffsetFieldOffset = 150;

    public static PkgArchive Read(ReadOnlySpan<byte> data)
    {
        if (!TryRead(data, out PkgArchive? archive))
        {
            throw new Darkraise.Games.SpaceRanger.Res.ResFormatException("pkg", 0, "Input is not a recognizable PKG archive.");
        }
        return archive!;
    }

    public static bool TryRead(ReadOnlySpan<byte> data, out PkgArchive? archive)
    {
        archive = null;
        if (data.Length < 4 + FileRecArrayHeaderSize)
        {
            return false;
        }

        var reader = new SpanReader(data);
        uint rootOffset = reader.ReadUInt32LE();
        if (rootOffset < 4 || rootOffset > data.Length - FileRecArrayHeaderSize)
        {
            return false;
        }

        try
        {
            PkgDirectory root = ReadDirectory(data, (int)rootOffset);
            archive = new PkgArchive(data.ToArray(), root);
            return true;
        }
        catch (Darkraise.Games.SpaceRanger.Res.ResFormatException)
        {
            return false;
        }
    }

    private static PkgDirectory ReadDirectory(ReadOnlySpan<byte> data, int offset)
    {
        if (offset < 0 || offset + FileRecArrayHeaderSize > data.Length)
        {
            throw new Darkraise.Games.SpaceRanger.Res.ResFormatException(
                "pkg",
                offset,
                $"FileRecArray header extends past end of buffer."
            );
        }

        var reader = new SpanReader(data);
        reader.Seek(offset);
        reader.Skip(4); // magic1 (writer: 0xAA)
        int count = (int)reader.ReadUInt32LE();
        reader.Skip(4); // magic2 (writer: 0x9E)

        if (count < 0 || count > 0xFFFF)
        {
            throw new Darkraise.Games.SpaceRanger.Res.ResFormatException(
                "pkg",
                offset + 4,
                $"Implausible FileRecArray count {count}."
            );
        }

        int entriesStart = offset + FileRecArrayHeaderSize;
        if ((long)entriesStart + (long)count * EntrySize > data.Length)
        {
            throw new Darkraise.Games.SpaceRanger.Res.ResFormatException(
                "pkg",
                entriesStart,
                $"FileRecArray entries extend past end of buffer."
            );
        }

        var entries = new List<PkgEntry>(count);
        for (int i = 0; i < count; i++)
        {
            int entryOffset = entriesStart + i * EntrySize;
            PkgEntry? entry = ReadEntry(data, entryOffset);
            if (entry is not null)
            {
                entries.Add(entry);
            }
        }

        return new PkgDirectory(offset, entries);
    }

    private static PkgEntry? ReadEntry(ReadOnlySpan<byte> data, int entryOffset)
    {
        var reader = new SpanReader(data);
        reader.Seek(entryOffset);

        int sizeInArc = (int)reader.ReadUInt32LE();
        int size = (int)reader.ReadUInt32LE();
        string fullName = ReadFixedString(data.Slice(entryOffset + EntryNameOffset, NameFieldSize));
        string name = ReadFixedString(data.Slice(entryOffset + EntryNameOffset + NameFieldSize, NameFieldSize));
        reader.Seek(entryOffset + EntryDataTypeOffset);
        int dataType = (int)reader.ReadUInt32LE();
        reader.Seek(entryOffset + EntryOffsetFieldOffset);
        int offset = (int)reader.ReadUInt32LE();

        if (dataType < 1 || dataType > 3)
        {
            // Mirror the VB6 filter that drops entries outside the 1..3 DataType range.
            return null;
        }

        var entry = new PkgEntry(
            Name: name,
            FullName: fullName,
            SizeInArc: sizeInArc,
            Size: size,
            Type: (PkgEntryType)dataType,
            Offset: offset
        );

        if (entry.Type == PkgEntryType.Folder)
        {
            entry = entry with { Subdirectory = ReadDirectory(data, offset) };
        }

        return entry;
    }

    private static string ReadFixedString(ReadOnlySpan<byte> data)
    {
        int len = data.IndexOf((byte)0);
        if (len < 0)
        {
            len = data.Length;
        }
        return Encoding.Latin1.GetString(data[..len]);
    }
}

using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Pkg;

public static class PkgReader
{
    internal const int FileRecArrayHeaderSize = 12;
    internal const int EntrySize = 158;
    internal const int NameFieldSize = 63;
    internal const int EntryNameOffset = 8;
    internal const int EntryDataTypeOffset = 134;
    internal const int EntryOffsetFieldOffset = 150;

    /// <summary>
    /// Open a PKG archive from a file without loading it into memory. The returned archive streams
    /// entry payloads on demand and holds only an open file handle — dispose it to release the handle.
    /// </summary>
    public static PkgArchive Open(string path)
    {
        if (!TryOpen(path, out PkgArchive? archive) || archive is null)
        {
            throw new Darkraise.Games.SpaceRanger.Res.ResFormatException("pkg", 0, "Input is not a recognizable PKG archive.");
        }
        return archive;
    }

    /// <summary>
    /// Try to open a PKG archive from a file (low memory). On failure the file handle is released and
    /// <paramref name="archive"/> is null. On success the caller owns the archive and must dispose it.
    /// </summary>
    public static bool TryOpen(string path, out PkgArchive? archive)
    {
        archive = null;
        FileHandlePkgByteSource? source = null;
        try
        {
            source = new FileHandlePkgByteSource(path);
            if (TryReadCore(source, out archive) && archive is not null)
            {
                return true;
            }
            source.Dispose();
            return false;
        }
        catch
        {
            source?.Dispose();
            archive = null;
            return false;
        }
    }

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
        // Copy into an owned array so the in-memory source can outlive this call (spans cannot).
        return TryReadCore(new ArrayPkgByteSource(data.ToArray()), out archive);
    }

    /// <summary>
    /// Wrap an already-owned array as an archive without copying it. Used by <see cref="PkgBuilder"/>,
    /// which assembles the bytes itself and re-parses them to fill in entry offsets.
    /// </summary>
    internal static PkgArchive ReadArray(byte[] data)
    {
        if (!TryReadCore(new ArrayPkgByteSource(data), out PkgArchive? archive) || archive is null)
        {
            throw new Darkraise.Games.SpaceRanger.Res.ResFormatException("pkg", 0, "Input is not a recognizable PKG archive.");
        }
        return archive;
    }

    private static bool TryReadCore(IPkgByteSource source, out PkgArchive? archive)
    {
        archive = null;
        if (source.Length < 4 + FileRecArrayHeaderSize)
        {
            return false;
        }

        Span<byte> rootField = stackalloc byte[4];
        source.Read(0, rootField);
        uint rootOffset = BinaryPrimitives.ReadUInt32LittleEndian(rootField);
        if (rootOffset < 4 || rootOffset > source.Length - FileRecArrayHeaderSize)
        {
            return false;
        }

        try
        {
            PkgDirectory root = ReadDirectory(source, (int)rootOffset);
            archive = new PkgArchive(source, root);
            return true;
        }
        catch (Darkraise.Games.SpaceRanger.Res.ResFormatException)
        {
            return false;
        }
    }

    private static PkgDirectory ReadDirectory(IPkgByteSource source, int offset)
    {
        if (offset < 0 || offset + FileRecArrayHeaderSize > source.Length)
        {
            throw new Darkraise.Games.SpaceRanger.Res.ResFormatException(
                "pkg",
                offset,
                $"FileRecArray header extends past end of buffer."
            );
        }

        Span<byte> header = stackalloc byte[FileRecArrayHeaderSize];
        source.Read(offset, header);
        // header layout: magic1 (writer 0xAA) | count | magic2 (writer 0x9E)
        int count = (int)BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(4, 4));

        if (count < 0 || count > 0xFFFF)
        {
            throw new Darkraise.Games.SpaceRanger.Res.ResFormatException(
                "pkg",
                offset + 4,
                $"Implausible FileRecArray count {count}."
            );
        }

        int entriesStart = offset + FileRecArrayHeaderSize;
        long blockLen = (long)count * EntrySize;
        if (entriesStart + blockLen > source.Length)
        {
            throw new Darkraise.Games.SpaceRanger.Res.ResFormatException(
                "pkg",
                entriesStart,
                $"FileRecArray entries extend past end of buffer."
            );
        }

        // Read the whole record block once, parse the flat entries, then release the buffer before
        // recursing into sub-directories so at most one block per tree depth is held at a time.
        var entries = new List<PkgEntry>(count);
        if (count > 0)
        {
            byte[] rented = ArrayPool<byte>.Shared.Rent((int)blockLen);
            try
            {
                Span<byte> block = rented.AsSpan(0, (int)blockLen);
                source.Read(entriesStart, block);
                for (int i = 0; i < count; i++)
                {
                    PkgEntry? entry = ParseEntry(block.Slice(i * EntrySize, EntrySize), entriesStart + i * EntrySize);
                    if (entry is not null)
                    {
                        entries.Add(entry);
                    }
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }

        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].Type == PkgEntryType.Folder)
            {
                entries[i] = entries[i] with { Subdirectory = ReadDirectory(source, entries[i].Offset) };
            }
        }

        return new PkgDirectory(offset, entries);
    }

    private static PkgEntry? ParseEntry(ReadOnlySpan<byte> rec, int entryOffset)
    {
        int sizeInArc = (int)BinaryPrimitives.ReadUInt32LittleEndian(rec.Slice(0, 4));
        int size = (int)BinaryPrimitives.ReadUInt32LittleEndian(rec.Slice(4, 4));
        string fullName = ReadFixedString(rec.Slice(EntryNameOffset, NameFieldSize));
        string name = ReadFixedString(rec.Slice(EntryNameOffset + NameFieldSize, NameFieldSize));
        int dataType = (int)BinaryPrimitives.ReadUInt32LittleEndian(rec.Slice(EntryDataTypeOffset, 4));
        int offset = (int)BinaryPrimitives.ReadUInt32LittleEndian(rec.Slice(EntryOffsetFieldOffset, 4));

        if (dataType < 1 || dataType > 3)
        {
            // Mirror the VB6 filter that drops entries outside the 1..3 DataType range.
            return null;
        }

        return new PkgEntry(
            Name: name,
            FullName: fullName,
            SizeInArc: sizeInArc,
            Size: size,
            Type: (PkgEntryType)dataType,
            Offset: offset
        );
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

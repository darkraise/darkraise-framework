using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Pkg;

public static class PkgWriter
{
    // FileRecArray header constants (match VB6 originals).
    private const uint Magic1 = 0xAA;
    private const uint Magic2 = 0x9E;

    private const int EntrySize = 158;
    private const int NameFieldSize = 63;
    private const int FileRecArrayHeaderSize = 12;

    // The VB6 writer wrote the DataType value into the first 4 bytes of the
    // "reserved" region (entry bytes 138-149); the remaining 8 bytes are zero.
    // We replicate this so that round-trip tests remain byte-identical.
    private const int Reserved1Offset = 138;
    private const int OffsetFieldOffset = 150;

    public static byte[] Write(PkgArchive archive)
    {
        // Pull the raw compressed bodies from the existing archive verbatim
        // (everything after the 4-byte preamble for each file/zl entry).
        var payloads = new List<byte[]>();
        CollectPayloads(archive, archive.Root, payloads);
        return WriteTree(archive.Root, payloads.ToArray());
    }

    /// <summary>
    /// Serializes <paramref name="root"/> and its associated payload array into PKG bytes.
    /// <paramref name="payloads"/> must be in depth-first, files-before-subdirectories order,
    /// matching the order produced by <see cref="CollectPayloads"/> and PkgBuilder.BuildAsync.
    /// </summary>
    public static byte[] WriteTree(PkgDirectory root, byte[][] payloads)
    {
        // Layout: [4-byte rootOffset] [all directories, depth-first] [all payloads, DFS files-first]
        //
        // Step 1 — plan directory layout starting at offset 4.
        var layout = new Layout();
        int cursor = 4; // rootOffset field
        PlanDirectories(root, ref cursor, layout);

        // Step 2 — plan payload layout (follows all directories).
        int payloadIdx = 0;
        PlanPayloads(root, payloads, ref cursor, ref payloadIdx, layout);

        // Step 3 — allocate and fill.
        byte[] buffer = new byte[cursor];

        // rootOffset = start of the root directory table.
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(0, 4), (uint)layout.DirOffsets[root]);

        EmitDirectories(root, buffer, layout);

        int payloadIdx2 = 0;
        EmitPayloads(root, payloads, buffer, layout, ref payloadIdx2);

        return buffer;
    }

    // -----------------------------------------------------------------------
    // Layout planner
    // -----------------------------------------------------------------------

    private sealed class Layout
    {
        // Absolute offset where each directory's FileRecArray header starts.
        public readonly Dictionary<PkgDirectory, int> DirOffsets = new(ReferenceEqualityComparer.Instance);

        // Absolute offset where each entry's 4-byte preamble starts.
        public readonly Dictionary<PkgEntry, int> PayloadOffsets = new(ReferenceEqualityComparer.Instance);
    }

    private static void PlanDirectories(PkgDirectory dir, ref int cursor, Layout layout)
    {
        layout.DirOffsets[dir] = cursor;
        cursor += FileRecArrayHeaderSize + dir.Entries.Count * EntrySize;
        // Depth-first: recurse into sub-directories in encounter order.
        foreach (PkgEntry entry in dir.Entries)
        {
            if (entry.Type == PkgEntryType.Folder && entry.Subdirectory is not null)
            {
                PlanDirectories(entry.Subdirectory, ref cursor, layout);
            }
        }
    }

    private static void PlanPayloads(PkgDirectory dir, byte[][] payloads, ref int cursor, ref int payloadIdx, Layout layout)
    {
        foreach (PkgEntry entry in dir.Entries)
        {
            if (entry.Type is PkgEntryType.File or PkgEntryType.Zl)
            {
                layout.PayloadOffsets[entry] = cursor;
                cursor += 4 + payloads[payloadIdx].Length; // 4-byte preamble + body
                payloadIdx++;
            }
            else if (entry.Type == PkgEntryType.Folder && entry.Subdirectory is not null)
            {
                PlanPayloads(entry.Subdirectory, payloads, ref cursor, ref payloadIdx, layout);
            }
        }
    }

    // -----------------------------------------------------------------------
    // Emitters
    // -----------------------------------------------------------------------

    private static void EmitDirectories(PkgDirectory dir, byte[] buffer, Layout layout)
    {
        int at = layout.DirOffsets[dir];

        // 12-byte FileRecArray header.
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(at, 4), Magic1);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(at + 4, 4), (uint)dir.Entries.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(at + 8, 4), Magic2);

        int entryBlockStart = at + FileRecArrayHeaderSize;

        for (int i = 0; i < dir.Entries.Count; i++)
        {
            PkgEntry entry = dir.Entries[i];
            int es = entryBlockStart + i * EntrySize;
            Span<byte> rec = buffer.AsSpan(es, EntrySize);
            rec.Clear();

            int sizeInArc;
            int size;
            int entryOffset;

            if (entry.Type is PkgEntryType.File or PkgEntryType.Zl)
            {
                entryOffset = layout.PayloadOffsets[entry];
                sizeInArc = entry.SizeInArc;
                size = entry.Size;
            }
            else
            {
                PkgDirectory sub = entry.Subdirectory!;
                entryOffset = layout.DirOffsets[sub];
                // The VB6 writer stored 0 for both SizeInArc and Size on folder entries.
                sizeInArc = 0;
                size = 0;
            }

            BinaryPrimitives.WriteUInt32LittleEndian(rec.Slice(0, 4), (uint)sizeInArc);
            BinaryPrimitives.WriteUInt32LittleEndian(rec.Slice(4, 4), (uint)size);
            WriteFixedString(rec.Slice(8, NameFieldSize), entry.FullName);
            WriteFixedString(rec.Slice(8 + NameFieldSize, NameFieldSize), entry.Name);
            BinaryPrimitives.WriteUInt32LittleEndian(rec.Slice(134, 4), (uint)entry.Type);
            // bytes 138-149: first 4 bytes = DataType (observed VB6 behaviour); bytes 142-149 = 0x00.
            BinaryPrimitives.WriteUInt32LittleEndian(rec.Slice(Reserved1Offset, 4), (uint)entry.Type);
            BinaryPrimitives.WriteUInt32LittleEndian(rec.Slice(OffsetFieldOffset, 4), (uint)entryOffset);
            // bytes 154-157: zero (already cleared by rec.Clear()).
        }

        // Recurse into child directories.
        foreach (PkgEntry entry in dir.Entries)
        {
            if (entry.Type == PkgEntryType.Folder && entry.Subdirectory is not null)
            {
                EmitDirectories(entry.Subdirectory, buffer, layout);
            }
        }
    }

    private static void EmitPayloads(PkgDirectory dir, byte[][] payloads, byte[] buffer, Layout layout, ref int payloadIdx)
    {
        foreach (PkgEntry entry in dir.Entries)
        {
            if (entry.Type is PkgEntryType.File or PkgEntryType.Zl)
            {
                byte[] body = payloads[payloadIdx++];
                int at = layout.PayloadOffsets[entry];
                // Preamble: the VB6 writer stored the compressed stream length here.
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(at, 4), (uint)body.Length);
                body.CopyTo(buffer, at + 4);
            }
            else if (entry.Type == PkgEntryType.Folder && entry.Subdirectory is not null)
            {
                EmitPayloads(entry.Subdirectory, payloads, buffer, layout, ref payloadIdx);
            }
        }
    }

    // -----------------------------------------------------------------------
    // CollectPayloads — extracts raw bodies from an existing archive.
    // -----------------------------------------------------------------------

    private static void CollectPayloads(PkgArchive archive, PkgDirectory dir, List<byte[]> payloads)
    {
        foreach (PkgEntry entry in dir.Entries)
        {
            if (entry.Type is PkgEntryType.File or PkgEntryType.Zl)
            {
                int bodyStart = entry.Offset + 4;
                int bodyLen = entry.SizeInArc - 4;
                byte[] body = new byte[bodyLen];
                archive.Source.Read(bodyStart, body);
                payloads.Add(body);
            }
            else if (entry.Type == PkgEntryType.Folder && entry.Subdirectory is not null)
            {
                CollectPayloads(archive, entry.Subdirectory, payloads);
            }
        }
    }

    // -----------------------------------------------------------------------
    // WriteFixedString
    // -----------------------------------------------------------------------

    private static void WriteFixedString(Span<byte> dest, string value)
    {
        dest.Clear();
        if (string.IsNullOrEmpty(value))
        {
            return;
        }
        int charCount = Math.Min(value.Length, dest.Length - 1);
        Encoding.Latin1.GetBytes(value.AsSpan(0, charCount), dest);
    }
}

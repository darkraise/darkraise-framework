// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/parser/cpdf_parser.cpp)
// Version: 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO;

namespace Darkraise.Pdf.Objects;

/// <summary>Follows the cross-reference tables and streams of a file, from the newest to the oldest.</summary>
/// <param name="source">The file.</param>
/// <param name="file">What the objects belong to.</param>
/// <param name="origin">Where the file's header is, from which offsets count.</param>
internal sealed class CrossReferenceReader(IByteSource source, PdfFile file, long origin)
{
    private const int EntryBytes = 32;

    /// <summary>All entries, or null when they cannot be read and the file has to be searched for its objects.</summary>
    internal CrossReferences? Read(CancellationToken cancellationToken)
    {
        if (FindStart() is not { } start)
            return null;
        CrossReferences? all = null;
        var seen = new HashSet<long>();
        for (long at = start; at > 0 && seen.Add(at); )
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ReadSection(at) is not { } section)
                return null;
            at = section.Trailer["Prev"] is PdfNumber before ? before.ToInt64() : 0;
            if (all is null)
            {
                all = section;
                all.Start = start;
            }
            else
                all.AddOlder(section);
        }

        return all;
    }

    // The number after the last "startxref", which is near the end of the file.
    private long? FindStart()
    {
        const int Tail = 4096;
        long from = Math.Max(source.Length - Tail, 0);
        byte[] tail = new byte[source.Length - from];
        int read = source.ReadAt(from, tail);
        int found = tail.AsSpan(0, read).LastIndexOf("startxref"u8);
        if (found < 0)
            return null;
        using var reader = new PdfReader(source, file) { Position = from + found + 9 };
        return reader.TryReadInteger(out long start) && start > 0 && start < source.Length ? start : null;
    }

    private CrossReferences? ReadSection(long at)
    {
        if (at > source.Length - origin)
            return null;
        using var reader = new PdfReader(source, file) { Position = origin + at };
        PdfToken token = reader.Next();
        if (token == PdfToken.Keyword && reader.IsKeyword("xref"u8))
        {
            if (ReadTable(reader) is not { } table)
                return null;
            bool hasHidden = table.Trailer["XRefStm"] is PdfNumber { Value: > 0 };
            if (hasHidden && ReadStream(((PdfNumber)table.Trailer["XRefStm"]).ToInt64()) is { } hidden)
                table.AddHidden(hidden);
            return table;
        }

        return token == PdfToken.Number ? ReadStream(at) : null;
    }

    private CrossReferences? ReadTable(PdfReader reader)
    {
        var table = new CrossReferences();
        PdfToken token = reader.Next();
        while (token == PdfToken.Number)
        {
            if (!reader.TryGetInteger(out long first) || !reader.TryReadInteger(out long count) || first > int.MaxValue)
                return null;
            token = reader.Next();
            for (long i = 0; i < count && token == PdfToken.Number; i++)
            {
                if (!reader.TryGetInteger(out long offset) || !reader.TryReadInteger(out long generation))
                    return null;
                if (reader.Next() != PdfToken.Keyword)
                    return null;
                bool isFree = reader.IsKeyword("f"u8);
                if (!isFree && !reader.IsKeyword("n"u8))
                    return null;
                // The list of deleted objects begins with object 0; some files count from 1 instead.
                if (i == 0 && first == 1 && isFree && offset == 0 && generation == 65_535)
                    first = 0;
                long number = first + i;
                if (number > int.MaxValue)
                    return null;
                file.Structure.Charge(EntryBytes);
                // An object that was never used is no object that was deleted, so an older section may still have it.
                if (isFree && generation > 0)
                    table.Set((int)number, new PdfEntry(PdfEntryKind.Free, 0, 0));
                else if (!isFree && offset > 0)
                    table.Set((int)number, new PdfEntry(PdfEntryKind.Plain, offset, (int)Math.Min(generation, int.MaxValue)));
                token = reader.Next();
            }
        }

        if (token != PdfToken.Keyword || !reader.IsKeyword("trailer"u8) || reader.ReadObject(null) is not PdfDictionary trailer)
            return null;
        table.SetTrailer(trailer);
        return table;
    }

    private CrossReferences? ReadStream(long at)
    {
        if (at > source.Length - origin)
            return null;
        using var reader = new PdfReader(source, file) { Position = origin + at };
        if (reader.ReadIndirect(mayUseObjectStreams: false)?.Value is not PdfStream stream)
            return null;
        PdfDictionary dictionary = stream.Dictionary;
        if (dictionary["W"] is not PdfArray { Count: >= 3 } widths)
            return null;
        int[] width = [.. Enumerable.Range(0, 3).Select(i => widths[i] is PdfNumber number ? number.ToInt32() : 0)];
        if (width.Any(bytes => bytes is < 0 or > 8))
            return null;
        int total = width.Sum();
        if (total == 0)
            return null;

        var section = new CrossReferences { IsStream = true };
        section.SetTrailer(dictionary);
        ReadOnlySpan<byte> data = stream.Decode(file.Structure, file.Limits.MaxStreamBytes).Bytes.Span;
        PdfArray index =
            dictionary.GetArray("Index") ?? new PdfArray([PdfNumber.Create(0, true), PdfNumber.Create(int.MaxValue, true)]);
        for (int part = 0; part + 1 < index.Count; part += 2)
        {
            if (index[part] is not PdfNumber { Value: >= 0 } first || index[part + 1] is not PdfNumber { Value: > 0 } count)
                continue;
            long number = first.ToInt64(),
                end = number + count.ToInt32();
            for (; number < end && number <= int.MaxValue && data.Length >= total; number++, data = data[total..])
            {
                file.Structure.Charge(EntryBytes);
                // Without a kind every object is a plain one.
                long kind = width[0] == 0 ? 1 : ReadField(data, 0, width[0]),
                    place = ReadField(data, width[0], width[1]);
                int last = (int)Math.Min(ReadField(data, width[0] + width[1], width[2]), int.MaxValue);
                PdfEntry? entry = kind switch
                {
                    0 => new PdfEntry(PdfEntryKind.Free, 0, 0),
                    1 when place > 0 => new PdfEntry(PdfEntryKind.Plain, place, last),
                    2 when place is > 0 and <= int.MaxValue => new PdfEntry(PdfEntryKind.Packed, place, last),
                    _ => null,
                };
                if (entry is { } known)
                    section.Set((int)number, known);
            }
        }

        return section;
    }

    private static long ReadField(ReadOnlySpan<byte> data, int start, int length)
    {
        long value = 0;
        foreach (byte next in data.Slice(start, length))
            value = (value << 8) | next;
        return value & long.MaxValue;
    }
}

// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/name.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Text.Fonts.Sfnt;

internal readonly record struct NameRecord(int Platform, int Encoding, int Language, int NameId, int Length, int Offset);

// The records stay in the table's bytes and a string is decoded when it is asked for: 65,535 records may all point at
// the same 64 KiB of storage.
internal sealed class NameTable
{
    private const int HeaderBytes = 6;
    private const int RecordBytes = 12;
    private const int UnicodePlatform = 0;
    private const int MacintoshPlatform = 1;
    private const int IsoPlatform = 2;
    private const int WindowsPlatform = 3;
    private const int WindowsEnglish = 0x0409;

    // The most string bytes one search decodes, so a table of undecodable records costs a bounded amount of work.
    private const long MaxDecodedBytes = 1 << 20;

    private readonly ReadOnlyMemory<byte> _data;
    private readonly int _storage;

    private NameTable(ReadOnlyMemory<byte> data, int count, int storage)
    {
        _data = data;
        Count = count;
        _storage = storage;
    }

    public int Count { get; }

    // Version 1's language tags follow the records, as the OpenType specification places them; ttf-parser reads them
    // first.
    public static NameTable Parse(ReadOnlyMemory<byte> data)
    {
        var reader = new FontReader(data.Span, "name table");
        int version = reader.ReadUInt16();
        int count = reader.ReadUInt16();
        int storage = reader.ReadUInt16();
        if (version > 1)
        {
            throw new MalformedFileException($"The name table has the version {version}.");
        }

        if (reader.Remaining / RecordBytes < count)
        {
            throw new MalformedFileException(
                $"The name table declares {count} records and holds {reader.Remaining / RecordBytes}."
            );
        }

        return storage <= data.Length
            ? new NameTable(data, count, storage)
            : throw new MalformedFileException($"The name table's strings start at {storage}, past its {data.Length} bytes.");
    }

    public NameRecord GetRecord(int index)
    {
        var reader = new FontReader(_data.Span.Slice(HeaderBytes + (RecordBytes * index), RecordBytes), "name record");
        return new NameRecord(
            reader.ReadUInt16(),
            reader.ReadUInt16(),
            reader.ReadUInt16(),
            reader.ReadUInt16(),
            reader.ReadUInt16(),
            reader.ReadUInt16()
        );
    }

    public string? Find(int nameId) => FindAll([nameId], out _)[0];

    // One string per name id, in fontTools' getDebugName order: the Windows English one, then the first Macintosh
    // English one before it, then the last of any kind. An empty string counts as none. All the ids share one pass each
    // way and one decoding budget, so what a hostile table costs does not grow with the ids asked for; `decoded` is the
    // string bytes spent, failed attempts included.
    public string?[] FindAll(ReadOnlySpan<int> nameIds, out long decoded)
    {
        long budget = MaxDecodedBytes;
        var windows = new string?[nameIds.Length];
        var macintosh = new string?[nameIds.Length];
        for (int i = 0; i < Count && budget > 0; i++)
        {
            NameRecord record = GetRecord(i);
            int slot = nameIds.IndexOf(record.NameId);
            if (slot < 0 || windows[slot] is not null)
            {
                continue;
            }

            if (record is { Platform: WindowsPlatform, Language: WindowsEnglish })
            {
                windows[slot] = Decode(record, ref budget);
            }
            else if (record is { Platform: MacintoshPlatform, Language: 0 } && macintosh[slot] is null)
            {
                macintosh[slot] = Decode(record, ref budget);
            }
        }

        var names = new string?[nameIds.Length];
        int open = 0;
        for (int slot = 0; slot < names.Length; slot++)
        {
            names[slot] = !string.IsNullOrEmpty(windows[slot]) ? windows[slot] : macintosh[slot];
            if (string.IsNullOrEmpty(names[slot]))
            {
                // An empty Windows English string ends the search: fontTools never looks past it.
                names[slot] = windows[slot];
                open += names[slot] is null ? 1 : 0;
            }
        }

        for (int i = Count - 1; i >= 0 && open > 0 && budget > 0; i--)
        {
            NameRecord record = GetRecord(i);
            int slot = nameIds.IndexOf(record.NameId);
            if (slot >= 0 && names[slot] is null)
            {
                names[slot] = Decode(record, ref budget);
                open -= names[slot] is null ? 0 : 1;
            }
        }

        for (int slot = 0; slot < names.Length; slot++)
        {
            names[slot] = names[slot] is { Length: > 0 } name ? name : null;
        }

        decoded = MaxDecodedBytes - Math.Max(budget, 0);
        return names;
    }

    public string? Find(int nameId, int windowsLanguage)
    {
        long budget = MaxDecodedBytes;
        for (int i = 0; i < Count; i++)
        {
            NameRecord record = GetRecord(i);
            if (
                record.NameId == nameId
                && record.Platform == WindowsPlatform
                && record.Language == windowsLanguage
                && Decode(record, ref budget) is { } name
            )
            {
                return name;
            }
        }

        return null;
    }

    public static bool IsUnicode(NameRecord record) =>
        record.Platform == UnicodePlatform || record is { Platform: WindowsPlatform, Encoding: 0 or 1 or 10 };

    // Empty when the record's bytes are outside the table.
    public ReadOnlySpan<byte> GetBytes(NameRecord record) =>
        _storage + record.Offset + record.Length <= _data.Length ? _data.Span.Slice(_storage + record.Offset, record.Length) : [];

    // Null when the record's bytes are outside the table or are not text in its encoding.
    public string? Decode(NameRecord record)
    {
        long budget = record.Length;
        return Decode(record, ref budget);
    }

    private string? Decode(NameRecord record, ref long budget)
    {
        budget -= record.Length;
        if (budget < 0 || _storage + record.Offset + record.Length > _data.Length)
        {
            return null;
        }

        ReadOnlySpan<byte> bytes = _data.Span.Slice(_storage + record.Offset, record.Length);
        Encoding? encoding = EncodingOf(record);
        if (encoding is null)
        {
            return null;
        }

        if (encoding.CodePage == Encoding.ASCII.CodePage && !Ascii.IsValid(bytes))
        {
            return null;
        }

        if (encoding.CodePage == Encoding.BigEndianUnicode.CodePage && bytes.Length % 2 == 1 && bytes[^1] == 0)
        {
            bytes = bytes[..^1];
        }

        AllocationHook.Report(2L * bytes.Length);
        string text = encoding.GetString(bytes);
        return text.Contains('�', StringComparison.Ordinal) ? null : text;
    }

    private static Encoding? EncodingOf(NameRecord record) =>
        record.Platform switch
        {
            UnicodePlatform => Encoding.BigEndianUnicode,
            MacintoshPlatform => record.Encoding switch
            {
                0 => CodePage(MacintoshRomanPage(record.Language)),
                1 => CodePage(10001),
                2 => CodePage(10002),
                3 => CodePage(10003),
                6 => CodePage(10006),
                7 => CodePage(10007),
                25 => CodePage(10008),
                29 => CodePage(10029),
                35 => CodePage(10081),
                37 => CodePage(10079),
                _ => Encoding.ASCII,
            },
            IsoPlatform => record.Encoding switch
            {
                1 => Encoding.BigEndianUnicode,
                2 => Encoding.Latin1,
                _ => Encoding.ASCII,
            },
            WindowsPlatform => record.Encoding switch
            {
                0 or 1 or 10 => Encoding.BigEndianUnicode,
                2 => CodePage(932),
                3 => CodePage(936),
                4 => CodePage(950),
                5 => CodePage(949),
                6 => CodePage(1361),
                _ => Encoding.ASCII,
            },
            _ => Encoding.ASCII,
        };

    // Encoding 0 is named Roman, but these Macintosh languages are written with their own variant of it.
    private static int MacintoshRomanPage(int language) =>
        language switch
        {
            15 => 10079,
            17 => 10081,
            18 => 10082,
            (>= 24 and <= 28) or 36 or (>= 38 and <= 40) => 10029,
            37 => 10010,
            _ => 10000,
        };

    // Asked of the provider directly: registering it would change every encoding lookup of the host process.
    private static Encoding? CodePage(int page) =>
        CodePagesEncodingProvider.Instance.GetEncoding(
            page,
            EncoderFallback.ReplacementFallback,
            DecoderFallback.ReplacementFallback
        );
}

// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/cmap/mod.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Text.Fonts.Sfnt;

// The character maps of a face in file order, the one to use for Unicode, and what to warn of when some were left out.
internal sealed record CmapTable(IReadOnlyList<CharacterMap> Maps, CharacterMap? Best, string? Damage)
{
    private const int RecordBytes = 8;

    // At least what one encoding record costs to parse and keep. Every record is charged, readable or not: 65,535 of them
    // may name the same subtable, in each face of a collection.
    private const int ParsedRecordBytes = 192;

    private const int RecordsPerTokenCheck = 1_024;

    // fontTools' getBestCmap order, which is HarfBuzz's: the larger repertoire first, then Windows before Unicode.
    private static readonly (int Platform, int Encoding)[] Preference =
    [
        (3, 10),
        (0, 6),
        (0, 4),
        (3, 1),
        (0, 3),
        (0, 2),
        (0, 1),
        (0, 0),
    ];

    public static CmapTable None { get; } = new([], null, null);

    public static CmapTable Parse(ReadOnlyMemory<byte> data, int glyphCount, LoadContext context)
    {
        var reader = new FontReader(data.Span, "cmap table");
        reader.Skip(2);
        int count = reader.ReadUInt16();
        if (reader.Remaining / RecordBytes < count)
        {
            throw new MalformedFileException(
                $"The cmap table declares {count} subtables and holds {reader.Remaining / RecordBytes} records."
            );
        }

        context.Charge((long)ParsedRecordBytes * count, "cmap table");
        AllocationHook.Report((long)ParsedRecordBytes * count);
        var subtables = new List<(int Platform, int Encoding, CmapSubtable Subtable)>(count);
        int best = -1;
        int bestRank = Preference.Length;
        int firstDamaged = -1;
        for (int i = 0; i < count; i++)
        {
            if (i % RecordsPerTokenCheck == 0)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
            }

            int platform = reader.ReadUInt16();
            int encoding = reader.ReadUInt16();
            uint offset = reader.ReadUInt32();
            if (offset > data.Length || CmapSubtable.Read(data[(int)offset..]) is not { } subtable)
            {
                firstDamaged = firstDamaged < 0 ? i : firstDamaged;
                continue;
            }

            int rank = Array.IndexOf(Preference, (platform, encoding));
            if (rank >= 0 && rank < bestRank)
            {
                best = subtables.Count;
                bestRank = rank;
            }

            subtables.Add((platform, encoding, subtable));
        }

        CmapSubtable? defaults = best < 0 ? null : subtables[best].Subtable;
        var maps = new CharacterMap[subtables.Count];
        for (int i = 0; i < maps.Length; i++)
        {
            (int platform, int encoding, CmapSubtable subtable) = subtables[i];
            maps[i] = new CharacterMap(platform, encoding, subtable, defaults, glyphCount);
        }

        string? damage =
            firstDamaged < 0
                ? null
                : $"{count - maps.Length} of the cmap table's {count} subtables cannot be read and are left out, the first at "
                    + $"index {firstDamaged}.";
        return new CmapTable(Array.AsReadOnly(maps), best < 0 ? null : maps[best], damage);
    }
}

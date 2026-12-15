// Origin: https://github.com/google/woff2/blob/v1.0.3/src/woff2_dec.cc
// Version: woff2 1.0.3, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;
using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts.Woff;

// A WOFF2 font or collection: every table in one Brotli stream, the outlines and the advances of a TrueType font in a form
// of their own that packs better. The faces of a collection share the tables they both name.
internal sealed class Woff2File
{
    private readonly Woff2Directory _directory;
    private readonly byte[][] _stored;
    private readonly LoadContext _context;
    private readonly Woff2FontBytes _bytes = new();
    private readonly TableRecord?[] _records;
    private readonly Dictionary<int, RebuiltGlyphs> _glyphs = [];
    private readonly Dictionary<(int Table, int Glyf, int Metrics), TableRecord> _metrics = [];

    private Woff2File(Woff2Directory directory, byte[][] stored, LoadContext context)
    {
        _directory = directory;
        _stored = stored;
        _context = context;
        _records = new TableRecord?[stored.Length];
    }

    private readonly record struct RebuiltGlyphs(TableRecord Glyf, TableRecord Loca, short[] LeftEdges);

    public static bool IsWoff2(ReadOnlySpan<byte> start) => start.StartsWith("wOF2"u8);

    // Unpacks and rebuilds every table, for a font that is kept.
    public static SfntDirectory[] Load(FontBytes file, LoadContext context)
    {
        var directory = Woff2Directory.Read(file, context.Limits);
        byte[]?[] stored = Woff2Stream.Unpack(file, directory, directory.Tables.Length, isKept: static _ => true, context);
        return new Woff2File(directory, stored!, context).Rebuild();
    }

    // Unpacks the stream as far as the last table a description is read from, and keeps those tables only. The others are
    // known by their tags and have no bytes.
    public static SfntDirectory[] Open(FontBytes file, LoadContext context)
    {
        var directory = Woff2Directory.Read(file, context.Limits);
        int count = 1 + Array.FindLastIndex(directory.Tables, table => SfntDescription.IsReadFrom(table.Tag));
        byte[]?[] stored = Woff2Stream.Unpack(file, directory, count, SfntDescription.IsReadFrom, context);
        var bytes = new Woff2FontBytes();
        TableRecord[] records =
        [
            .. directory.Tables.Select((table, i) => bytes.Add(table.Tag, i < count ? stored[i] : default(ReadOnlyMemory<byte>))),
        ];
        return [.. directory.Faces.Select(face => SfntDirectory.FromTables(bytes, [.. face.Tables.Select(i => records[i])]))];
    }

    private SfntDirectory[] Rebuild()
    {
        var checksum = new Woff2Checksum(_directory);
        var faces = new SfntDirectory[_directory.Faces.Length];
        for (int i = 0; i < faces.Length; i++)
        {
            _context.CancellationToken.ThrowIfCancellationRequested();
            Woff2Face face = _directory.Faces[i];
            int glyf = Find(face, SfntTag.Glyf);
            faces[i] = SfntDirectory.FromTables(_bytes, RebuildTables(face, glyf));
            int head = Find(face, SfntTag.Head);
            if (head >= 0)
            {
                bool isGlyfRebuilt = glyf >= 0 && _directory.Tables[glyf].IsTransformed;
                checksum.Adjust(face, faces[i], _stored[head], isGlyfRebuilt, _context.CancellationToken);
            }
        }

        return faces;
    }

    private TableRecord[] RebuildTables(Woff2Face face, int glyf)
    {
        int loca = Find(face, SfntTag.Loca);
        CheckPair(glyf, loca);
        RebuiltGlyphs? glyphs = glyf >= 0 && _directory.Tables[glyf].IsTransformed ? RebuildGlyphs(glyf, loca) : null;
        var records = new TableRecord[face.Tables.Length];
        for (int i = 0; i < records.Length; i++)
        {
            int place = face.Tables[i];
            Woff2Table table = _directory.Tables[place];
            records[i] =
                !table.IsTransformed ? _records[place] ??= _bytes.Add(table.Tag, _stored[place])
                : table.Tag == SfntTag.Hmtx ? RebuildMetrics(face, place, glyf, glyphs)
                // The face's first glyf and loca tables are not transformed, so this one repeats a tag.
                : glyphs is not { } rebuilt
                    ? throw new MalformedFileException($"The font has two {SfntTag.ToText(table.Tag)} tables.")
                : table.Tag == SfntTag.Glyf ? rebuilt.Glyf
                : rebuilt.Loca;
        }

        return records;
    }

    // A face has both tables or neither, both transformed or neither, and in a collection one right after the other.
    private void CheckPair(int glyf, int loca)
    {
        bool isPair =
            glyf < 0 || loca < 0
                ? glyf == loca
                : _directory.Tables[glyf].IsTransformed == _directory.Tables[loca].IsTransformed
                    && (!_directory.IsCollection || loca == glyf + 1);
        if (!isPair)
        {
            throw new MalformedFileException("The WOFF2 font's glyf and loca tables do not belong together.");
        }
    }

    private RebuiltGlyphs RebuildGlyphs(int glyf, int loca)
    {
        if (!_glyphs.TryGetValue(glyf, out RebuiltGlyphs rebuilt))
        {
            var glyphs = Woff2Glyphs.Rebuild(
                _stored[glyf],
                _directory.Tables[glyf].Length,
                _directory.Tables[loca].Length,
                _context
            );
            rebuilt = new RebuiltGlyphs(
                _bytes.Add(SfntTag.Glyf, glyphs.Glyf),
                _bytes.Add(SfntTag.Loca, glyphs.Loca),
                glyphs.LeftEdges
            );
            _glyphs.Add(glyf, rebuilt);
        }

        return rebuilt;
    }

    private TableRecord RebuildMetrics(Woff2Face face, int hmtx, int glyf, RebuiltGlyphs? glyphs)
    {
        int hhea = Find(face, SfntTag.Hhea);
        if (hhea < 0 || glyphs is null)
        {
            throw new MalformedFileException("The WOFF2 font's hmtx table is transformed without the tables it depends on.");
        }

        int metrics = MetricsHeader.Parse(_stored[hhea], "hhea").MetricCount;
        if (!_metrics.TryGetValue((hmtx, glyf, metrics), out TableRecord record))
        {
            byte[] table = Woff2Metrics.Rebuild(_stored[hmtx], metrics, glyphs.Value.LeftEdges, _context);
            record = _bytes.Add(SfntTag.Hmtx, table);
            _metrics.Add((hmtx, glyf, metrics), record);
        }

        return record;
    }

    private int Find(Woff2Face face, uint tag)
    {
        int index = Array.FindIndex(face.Tables, place => _directory.Tables[place].Tag == tag);
        return index < 0 ? -1 : face.Tables[index];
    }
}

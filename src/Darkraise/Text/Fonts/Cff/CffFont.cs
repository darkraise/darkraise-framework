// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/cff/cff1.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Text.Fonts.Cff;

// What some of the glyphs share: all of them, or in a CID-keyed font those of one font dictionary. The transform is null
// when the glyphs are written in the font's own units.
internal sealed record CffFontPart(CffFontDict Dict, CffPrivateDict Private, CffIndex Subroutines, FontMatrix? Transform);

// A CFF font: a CFF table, the same data alone, or a CFF2 table. Glyph programs are read when asked for.
internal sealed partial class CffFont
{
    private const int HeaderBytes = 4;
    private const int MaxParts = 256;
    private const int GlyphsPerTokenCheck = 1_024;

    // Names are far shorter, but a string may be as long as the file, and every glyph may name the same one.
    private const int MaxStringBytes = 1_024;

    private const string Structure = "CFF font";
    private const string FontDictsStructure = "FDArray INDEX";
    private const string GlyphsStructure = "CharStrings INDEX";
    private const string GlobalSubroutinesStructure = "list of global subroutines";

    private static readonly FontMatrix DefaultMatrix = new(0.001, 0, 0, 0.001, 0, 0);

    private readonly CffIndex _names;
    private readonly CffIndex _strings;
    private readonly CffFontPart[] _parts;
    private readonly byte[] _partOfGlyph;
    private ReadOnlyMemory<byte> _table;

    private CffFont(
        CffIndex names,
        CffIndex strings,
        CffFontDict top,
        CffIndex globalSubroutines,
        CffIndex charStrings,
        CffCharset charset,
        CffEncoding? encoding,
        FontMatrix matrix,
        CffFontPart[] parts,
        byte[] partOfGlyph,
        FontLimits limits
    )
    {
        _names = names;
        _strings = strings;
        Top = top;
        GlobalSubroutines = globalSubroutines;
        CharStrings = charStrings;
        Charset = charset;
        Encoding = encoding;
        Matrix = matrix;
        _parts = parts;
        _partOfGlyph = partOfGlyph;
        Limits = limits;
    }

    public CffFontDict Top { get; }

    public CffIndex GlobalSubroutines { get; }

    public CffIndex CharStrings { get; }

    public CffCharset Charset { get; }

    // Null for a CID-keyed font, which has none, and for one in an sfnt font.
    public CffEncoding? Encoding { get; }

    // From the units the outlines are sent in to text space.
    public FontMatrix Matrix { get; }

    public ReadOnlySpan<CffFontPart> Parts => _parts;

    public int GlyphCount => CharStrings.Count;

    public static CffFont Parse(ReadOnlyMemory<byte> table, bool standsAlone, LoadContext context)
    {
        var header = new FontReader(table.Span, Structure);
        int major = header.ReadByte();
        if (major != 1)
        {
            throw new UnsupportedFormatException($"The data is not a CFF font of version 1: it starts with {major}.");
        }

        header.Skip(1);
        int headerBytes = header.ReadByte();
        if (headerBytes < HeaderBytes)
        {
            throw new MalformedFileException($"The CFF header has {headerBytes} bytes; it needs {HeaderBytes}.");
        }

        CheckOffset(table, headerBytes, "Name INDEX");
        var names = CffIndex.Parse(table, headerBytes, "Name INDEX");
        var dicts = CffIndex.Parse(table, names.End, "Top DICT INDEX");
        var strings = CffIndex.Parse(table, dicts.End, "String INDEX");
        var globalSubroutines = CffIndex.Parse(table, strings.End, GlobalSubroutinesStructure);
        CffFontDict top = ParseDict(dicts[0], "Top DICT", context);
        if (top.CharstringType != 2)
        {
            throw new UnsupportedFormatException($"The CFF font has charstrings of type {top.CharstringType}; type 2 is read.");
        }

        CffIndex charStrings = ParseGlyphs(table, top);
        CheckOffset(table, top.Charset, "CFF charset");
        var charset = CffCharset.Parse(table.Span[top.Charset..], top, charStrings.Count, context);
        CffEncoding? encoding = null;
        if (standsAlone && !top.IsCidKeyed)
        {
            CheckOffset(table, top.Encoding, "CFF encoding");
            encoding = CffEncoding.Parse(table.Span[top.Encoding..], top, charset, charStrings.Count);
        }

        FontMatrix matrix = top.Matrix ?? DefaultMatrix;
        CffFontPart[] parts = top.IsCidKeyed ? ParseParts(table, top, ref matrix, context) : [ParsePart(table, top, context)];
        byte[] partOfGlyph = top.IsCidKeyed ? ParseSelection(table, top, charStrings.Count, parts.Length, context) : [];
        return new CffFont(
            names,
            strings,
            top,
            globalSubroutines,
            charStrings,
            charset,
            encoding,
            matrix,
            parts,
            partOfGlyph,
            context.Limits
        )
        {
            _table = table,
        };
    }

    public FontLimits Limits { get; }

    public CffFontPart PartOf(int glyphId) => _parts[GetPartIndex(glyphId)];

    public int GetPartIndex(int glyphId) => _partOfGlyph.Length == 0 ? 0 : _partOfGlyph[glyphId];

    // Null when the font does not hold the string, or it is too long to be a name.
    public string? GetString(int? id)
    {
        if (id is not { } value || value < 0)
        {
            return null;
        }

        ReadOnlySpan<string> shared = CffStandardStrings.All;
        if (value < shared.Length)
        {
            return shared[value];
        }

        return Decode(_strings, value - shared.Length);
    }

    // Empty when the font does not hold the string.
    public ReadOnlySpan<byte> GetStringBytes(int? id)
    {
        int shared = CffStandardStrings.All.Length;
        if (id is not { } value || value < 0)
        {
            return [];
        }

        return value < shared ? System.Text.Encoding.Latin1.GetBytes(CffStandardStrings.All[value])
            : _strings.TryGet(value - shared, out ReadOnlyMemory<byte> text) ? text.Span
            : [];
    }

    public ReadOnlySpan<byte> GetNameBytes() => _names.TryGet(0, out ReadOnlyMemory<byte> name) ? name.Span : [];

    // The private dictionary of one of the font's own dictionaries, as it is in a table of version 1.
    public ReadOnlyMemory<byte> GetPrivateDict(CffFontDict dict) =>
        dict.Private is { } place ? _table.Slice(place.Offset, place.Length) : default;

    // Null for a glyph the font does not name; a CID-keyed font names none.
    public string? GetGlyphName(int glyphId) => Top.IsCidKeyed ? null : GetString(Charset.GetId(glyphId));

    public int FindStandardGlyph(double code)
    {
        int id = !Top.IsCidKeyed && code is >= 0 and <= 255 ? CffEncoding.GetStandardId((int)code) : 0;
        int glyph = id == 0 ? -1 : Charset.FindGlyph(id);
        return glyph >= 0 && glyph < GlyphCount
            ? glyph
            : throw new MalformedFileException($"It is built from the character {code}, which the font does not hold.");
    }

    public PostScriptDescription Describe() =>
        new()
        {
            Matrix = Matrix,
            Bounds = Top.Bounds,
            PostScriptName = Decode(_names, 0),
            FamilyName = GetString(Top.FamilyName),
            FullName = GetString(Top.FullName),
            Version = GetString(Top.Version),
            Weight = GetString(Top.Weight),
            ItalicAngle = Top.ItalicAngle,
            IsFixedPitch = Top.IsFixedPitch,
            UnderlinePosition = Top.UnderlinePosition,
            UnderlineThickness = Top.UnderlineThickness,
        };

    // The width of every glyph, for a font without hmtx. One whose program is damaged has the default width.
    public float[] ReadWidths(LoadContext context)
    {
        context.Charge((long)sizeof(float) * GlyphCount, Structure);
        float[] widths = AllocationHook.Allocate<float>(GlyphCount);
        for (int glyph = 0; glyph < widths.Length; glyph++)
        {
            if (glyph % GlyphsPerTokenCheck == 0)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
            }

            CffFontPart part = PartOf(glyph);
            var work = new GlyphWork(context.Limits, context.CancellationToken);
            double width;
            try
            {
                width = Type2Program.ReadWidth(this, glyph, work);
            }
            catch (Exception e) when (e is MalformedFileException or ImageLimitExceededException)
            {
                width = part.Private.DefaultWidth;
            }

            // A small font can hold many glyphs that each call subroutines up to the limit of one glyph.
            context.Charge(work.Done, Structure);
            float advance = (float)(width * (part.Transform?.A ?? 1));
            widths[glyph] = float.IsFinite(advance) ? advance : 0;
        }

        return widths;
    }

    // `scales` says how far each region of the variation store applies; empty is the font's default.
    public FontBounds? Send(
        int glyphId,
        ReadOnlyMemory<float> scales,
        IGlyphOutlineSink? sink,
        CancellationToken cancellationToken,
        MetricWork? metric = null
    )
    {
        var bounded = new BoundingSink(sink);
        Build(glyphId, scales, cancellationToken, metric).Send(bounded);
        return bounded.Bounds;
    }

    // The box of the control points; null for a glyph without an outline.
    public FontBounds? GetBounds(int glyphId, ReadOnlyMemory<float> scales = default, MetricWork? metric = null)
    {
        var bounded = new BoundingSink(null);
        Build(glyphId, scales, metric?.CancellationToken ?? CancellationToken.None, metric).Send(bounded);
        return bounded.Bounds;
    }

    private static string? Decode(CffIndex strings, int index) =>
        strings.TryGet(index, out ReadOnlyMemory<byte> text) && text.Length <= MaxStringBytes
            ? System.Text.Encoding.Latin1.GetString(text.Span)
            : null;

    private OutlineBuffer Build(
        int glyphId,
        ReadOnlyMemory<float> scales,
        CancellationToken cancellationToken,
        MetricWork? metric = null
    )
    {
        var work = new GlyphWork(Limits, cancellationToken, metric);
        var outline = new OutlineBuffer(work, PartOf(glyphId).Transform);
        try
        {
            Type2Program.Draw(this, glyphId, scales, work, outline);
        }
        catch (MalformedFileException e)
        {
            throw GlyphWork.Damaged(glyphId, e);
        }

        return outline;
    }

    private static CffFontDict ParseDict(
        ReadOnlyMemory<byte> data,
        string structure,
        LoadContext context,
        bool isVersion2 = false
    )
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        context.Charge(data.Length, structure);
        return CffFontDict.Parse(data.Span, structure, isVersion2);
    }

    private static CffIndex ParseGlyphs(ReadOnlyMemory<byte> table, CffFontDict top, bool isVersion2 = false)
    {
        CheckOffset(table, top.CharStrings, GlyphsStructure);
        CffIndex glyphs =
            top.CharStrings == 0
                ? CffIndex.Empty(GlyphsStructure)
                : CffIndex.Parse(table, top.CharStrings, GlyphsStructure, isVersion2);
        return glyphs.Count is > 0 and <= ushort.MaxValue
            ? glyphs
            : throw new MalformedFileException($"The CFF font has {glyphs.Count} glyphs; 1 to {ushort.MaxValue} are valid.");
    }

    private static CffFontPart ParsePart(
        ReadOnlyMemory<byte> table,
        CffFontDict dict,
        LoadContext context,
        bool isVersion2 = false
    )
    {
        CffPrivateDict shared = CffPrivateDict.Empty;
        var subroutines = CffIndex.Empty("list of local subroutines");
        if (dict.Private is { } place)
        {
            CheckOffset(table, (long)place.Offset + place.Length, "Private DICT");
            // Every font dictionary may name the same long one.
            context.Charge(place.Length, "Private DICT");
            shared = CffPrivateDict.Parse(table.Span.Slice(place.Offset, place.Length), isVersion2);
            if (shared.Subroutines is { } offset)
            {
                CheckOffset(table, (long)place.Offset + offset, "list of local subroutines");
                subroutines = CffIndex.Parse(table, place.Offset + offset, "list of local subroutines", isVersion2);
            }
        }

        return new CffFontPart(dict, shared, subroutines, null);
    }

    // The font dictionaries of a CID-keyed font. Each may have a matrix of its own, applied before the top one.
    private static CffFontPart[] ParseParts(
        ReadOnlyMemory<byte> table,
        CffFontDict top,
        ref FontMatrix matrix,
        LoadContext context
    )
    {
        CffIndex dicts = ParseFontDicts(table, top);
        var parts = new CffFontPart[dicts.Count];
        var matrices = new FontMatrix[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            CffFontDict dict = ParseDict(dicts[i], "Font DICT", context);
            parts[i] = ParsePart(table, dict, context);
            matrices[i] = (dict.Matrix, top.Matrix) switch
            {
                ({ } own, { } outer) => own.Then(outer),
                ({ } own, null) => own,
                _ => matrix,
            };
        }

        // Outlines are sent in the top matrix's units. One that only passes the dictionaries' matrices on has none, and
        // the first dictionary's then stand for the font.
        if (top.Matrix is not { } units || Math.Round(1 / Math.Abs(units.A)) <= 1)
        {
            matrix = matrices[0];
        }

        for (int i = 0; i < parts.Length; i++)
        {
            if (matrices[i] != matrix)
            {
                FontMatrix back =
                    matrix.Invert() ?? throw new MalformedFileException("The CID-keyed font's matrix flattens every glyph.");
                parts[i] = parts[i] with { Transform = matrices[i].Then(back) };
            }
        }

        return parts;
    }

    private static CffIndex ParseFontDicts(ReadOnlyMemory<byte> table, CffFontDict top, bool isVersion2 = false)
    {
        CheckOffset(table, top.FontDicts, FontDictsStructure);
        CffIndex dicts =
            top.FontDicts == 0
                ? CffIndex.Empty(FontDictsStructure)
                : CffIndex.Parse(table, top.FontDicts, FontDictsStructure, isVersion2);
        return dicts.Count is > 0 and <= MaxParts
            ? dicts
            : throw new MalformedFileException($"The CFF font has {dicts.Count} font dictionaries; 1 to {MaxParts} are valid.");
    }

    // FDSelect: the font dictionary of each glyph. Version 2 adds a format with wider numbers.
    private static byte[] ParseSelection(
        ReadOnlyMemory<byte> table,
        CffFontDict top,
        int glyphCount,
        int partCount,
        LoadContext context,
        bool isVersion2 = false
    )
    {
        const string structure = "FDSelect";
        CheckOffset(table, top.FontSelect, structure);
        if (top.FontSelect == 0)
        {
            throw new MalformedFileException("The CFF font does not say which font dictionary each glyph uses.");
        }

        var reader = new FontReader(table.Span[top.FontSelect..], structure);
        int format = reader.ReadByte();
        if (format is not (0 or 3) && !(format == 4 && isVersion2))
        {
            throw new MalformedFileException($"The FDSelect has the format {format}.");
        }

        context.Charge(glyphCount, structure);
        byte[] selection = AllocationHook.Allocate<byte>(glyphCount);
        if (format == 0)
        {
            int start = top.FontSelect + reader.Position;
            reader.Skip(glyphCount);
            table.Span.Slice(start, glyphCount).CopyTo(selection);
        }
        else
        {
            bool isWide = format == 4;
            long ranges = isWide ? reader.ReadUInt32() : reader.ReadUInt16();
            long first = isWide ? reader.ReadUInt32() : reader.ReadUInt16();
            long covered = 0;
            for (long i = 0; i < ranges && first == covered && covered < glyphCount; i++)
            {
                int part = isWide ? reader.ReadUInt16() : reader.ReadByte();
                long next = isWide ? reader.ReadUInt32() : reader.ReadUInt16();
                if (part >= partCount)
                {
                    throw PastLastPart();
                }

                if (next <= first)
                {
                    break;
                }

                selection.AsSpan((int)first..(int)Math.Min(next, glyphCount)).Fill((byte)part);
                covered = first = next;
            }

            if (covered < glyphCount)
            {
                throw new MalformedFileException($"The FDSelect covers {covered} of the font's {glyphCount} glyphs in order.");
            }
        }

        return selection.AsSpan().ContainsAnyExceptInRange((byte)0, (byte)(partCount - 1)) ? throw PastLastPart() : selection;

        MalformedFileException PastLastPart() => new($"The FDSelect names a font dictionary past the last of {partCount}.");
    }

    private static void CheckOffset(ReadOnlyMemory<byte> table, long offset, string structure)
    {
        if (offset > table.Length)
        {
            throw new MalformedFileException(
                $"The {structure} lies at {offset}, past the end of the {table.Length}-byte CFF data."
            );
        }
    }
}

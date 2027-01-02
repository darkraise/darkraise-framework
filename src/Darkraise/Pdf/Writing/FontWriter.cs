using System.Buffers.Binary;
using System.Security.Cryptography;
using Darkraise.Pdf.Objects;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.Subsetting;
using Darkraise.Text.Shaping;

namespace Darkraise.Pdf.Writing;

/// <summary>
/// A font of a file that is being written: it numbers the glyphs as they are used, and is written with those alone at the end.
/// </summary>
/// <param name="font">The font.</param>
/// <param name="reference">The number its dictionary will have.</param>
/// <param name="isVertical">Whether its glyphs follow each other downwards, which a file says by another font.</param>
internal sealed class FontWriter(FontInstance font, PdfReference reference, bool isVertical = false)
{
    private const int MostPerBlock = 100;
    private const int MostComposed = 1 << 14;

    private readonly Dictionary<ushort, ushort> _ids = new() { [0] = 0 };
    private readonly List<ushort> _glyphs = [0];
    private readonly Dictionary<ushort, string> _texts = [];
    private readonly Dictionary<(ComposedGlyph Glyph, string Text), ushort> _composedIds = [];
    private readonly Dictionary<int, ComposedGlyph> _composed = [];
    private readonly Dictionary<ushort, VerticalMetrics> _verticals = [];

    internal PdfReference Reference => reference;

    /// <summary>The code of a glyph, which is its place in the font that will be written.</summary>
    internal ushort GetCode(ushort glyph)
    {
        if (!_ids.TryGetValue(glyph, out ushort id))
        {
            id = (ushort)_glyphs.Count;
            _ids.Add(glyph, id);
            _glyphs.Add(glyph);
        }

        return id;
    }

    /// <summary>
    /// The code of a glyph that is composed for a text and says it, or null when the file's font has no room for one more.
    /// </summary>
    internal ushort? GetCode(ComposedGlyph glyph, string text)
    {
        if (_composedIds.TryGetValue((glyph, text), out ushort id))
            return id;
        // The font's own glyphs may all be used too, as letters or as parts.
        if (_composed.Count >= Math.Min(MostComposed, ushort.MaxValue - font.Face.GlyphCount))
            return null;
        id = (ushort)_glyphs.Count;
        _composedIds.Add((glyph, text), id);
        _composed.Add(id, glyph);
        _glyphs.Add(0);
        return id;
    }

    /// <summary>What the pen moves after a glyph, in thousandths of an em, as the file says it.</summary>
    /// <remarks>PDFium takes whole numbers alone, and leaves out what comes after the point.</remarks>
    internal double GetWidth(ushort glyph) => Math.Round(ToThousandths(font.GetAdvanceWidth(glyph)));

    /// <inheritdoc cref="GetWidth(ushort)"/>
    internal double GetWidth(ComposedGlyph glyph) => Math.Round(ToThousandths(glyph.Advance));

    /// <summary>
    /// How the file places a glyph in a line down the page: as where it is used first, so that anything else has to be said there.
    /// </summary>
    internal VerticalMetrics GetVertical(in ShapedGlyph glyph)
    {
        if (!_verticals.TryGetValue(glyph.GlyphId, out VerticalMetrics metrics))
        {
            metrics = new VerticalMetrics(ToWhole(-glyph.YAdvance), ToWhole(-glyph.XOffset), ToWhole(-glyph.YOffset));
            _verticals.Add(glyph.GlyphId, metrics);
        }

        return metrics;

        int ToWhole(double value) => (int)Math.Clamp(Math.Round(ToThousandths(value)), -short.MaxValue, short.MaxValue);
    }

    /// <summary>
    /// Whether glyphs stand for a text by themselves. A glyph stands for the text it is first used for; any other has to be
    /// said beside it.
    /// </summary>
    internal bool Says(ReadOnlySpan<ushort> glyphs, string text)
    {
        if (glyphs.Length == 1)
        {
            if (_texts.TryAdd(glyphs[0], text))
                return true;
            return _texts[glyphs[0]] == text;
        }

        int at = 0;
        foreach (ushort glyph in glyphs)
        {
            if (!_texts.TryGetValue(glyph, out string? part) || string.CompareOrdinal(text, at, part, 0, part.Length) != 0)
                return false;
            at += part.Length;
        }

        return at == text.Length;
    }

    internal void Write(PdfFileWriter file, CancellationToken cancellationToken)
    {
        const int Symbolic = 4;
        string encoding = isVertical ? "Identity-V" : "Identity-H";
        FontFace face = font.Face;
        FontSubset subset = FontSubsetter.Create(font, _glyphs.ToArray(), _composed, cancellationToken);
        bool isTrueType = subset.Format == FontSubsetFormat.TrueType;
        string name = GetTag(subset.Data.Span) + "+" + GetName(face);

        PdfDictionary program = isTrueType
            ? Values.Dictionary(("Length1", Values.Integer(subset.Data.Length)))
            : Values.Dictionary(("Subtype", Values.Name("CIDFontType0C")));
        double ascent = ToThousandths(font.Metrics.Ascender);
        FontStyle style = face.Style;
        PdfReference descriptor = file.Add(
            Values.Dictionary(
                ("Type", Values.Name("FontDescriptor")),
                ("FontName", Values.Name(name)),
                ("Flags", Values.Integer(Symbolic | (style.IsMonospaced ? 1 : 0) | (style.IsItalic || style.IsOblique ? 64 : 0))),
                ("FontBBox", GetBox(face.Bounds)),
                ("ItalicAngle", Values.Number(GetItalicAngle(face))),
                ("Ascent", Rounded(ascent)),
                ("Descent", Rounded(ToThousandths(font.Metrics.Descender))),
                ("CapHeight", Rounded(font.Metrics.CapHeight is { } height ? ToThousandths(height) : ascent)),
                ("StemV", Values.Integer(GetStem(style.WeightClass))),
                (isTrueType ? "FontFile2" : "FontFile3", file.AddStream(program, subset.Data))
            )
        );
        PdfReference glyphs = file.Add(
            Values.Dictionary(
                ("Type", Values.Name("Font")),
                ("Subtype", Values.Name(isTrueType ? "CIDFontType2" : "CIDFontType0")),
                ("BaseFont", Values.Name(name)),
                (
                    "CIDSystemInfo",
                    Values.Dictionary(
                        ("Registry", Values.Text("Adobe")),
                        ("Ordering", Values.Text("Identity")),
                        ("Supplement", Values.Integer(0))
                    )
                ),
                ("FontDescriptor", descriptor),
                ("DW", Values.Integer(0)),
                ("W", Values.Array(Values.Integer(0), Values.Numbers(_glyphs.Select(WidthOf)))),
                ("W2", isVertical ? Values.Array(Values.Integer(0), Values.Numbers(_glyphs.SelectMany(VerticalOf))) : null),
                ("CIDToGIDMap", isTrueType ? Values.Name("Identity") : null)
            )
        );
        file.Write(
            reference.Number,
            Values.Dictionary(
                ("Type", Values.Name("Font")),
                ("Subtype", Values.Name("Type0")),
                ("BaseFont", Values.Name(isTrueType ? name : $"{name}-{encoding}")),
                ("Encoding", Values.Name(encoding)),
                ("DescendantFonts", Values.Array(glyphs)),
                ("ToUnicode", _texts.Count + _composed.Count == 0 ? null : file.AddStream(PdfDictionary.Empty, WriteTexts()))
            )
        );

        double WidthOf(ushort glyph, int code) =>
            _composed.TryGetValue(code, out ComposedGlyph? made) ? GetWidth(made) : GetWidth(glyph);

        double[] VerticalOf(ushort glyph) =>
            _verticals.TryGetValue(glyph, out VerticalMetrics metrics) ? [-metrics.Advance, metrics.X, metrics.Y] : [0, 0, 0];
    }

    /// <summary>
    /// How far the pen moves down after a glyph, and where it is over the glyph's own origin before, in thousandths of an em.
    /// </summary>
    internal readonly record struct VerticalMetrics(int Advance, int X, int Y);

    // Six letters that tell this choice of glyphs from others of the same font.
    private static string GetTag(ReadOnlySpan<byte> data)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(data, hash);
        Span<char> tag = stackalloc char[6];
        for (int i = 0; i < tag.Length; i++)
            tag[i] = (char)('A' + (hash[i] % 26));
        return new string(tag);
    }

    private static string GetName(FontFace face)
    {
        const int Longest = 63;
        string name = face.Names.PostScriptName ?? face.Names.FullName ?? face.Names.Family ?? "";
        string plain = string.Concat(name.Where(one => one is > ' ' and <= '~' && !"()<>[]{}/%#".Contains(one)).Take(Longest));
        return plain.Length > 0 ? plain : "Font";
    }

    private static double GetItalicAngle(FontFace face)
    {
        const int AngleAt = 4;
        return face.TryGetTable("post", out ReadOnlyMemory<byte> post) && post.Length >= AngleAt + sizeof(int)
            ? Math.Round(BinaryPrimitives.ReadInt32BigEndian(post.Span[AngleAt..]) / 65536.0, 3)
            : 0;
    }

    // How thick upright stems are, which no font file says: what other writers take for a weight.
    private static int GetStem(int weight) => 50 + (int)Math.Pow(weight / 65.0, 2);

    private static PdfNumber Rounded(double value) => Values.Number(Math.Round(value, 3));

    private double ToThousandths(double value) => value * 1000 / font.Face.UnitsPerEm;

    private PdfArray GetBox(FontBounds box) =>
        Values.Array(((double[])[box.XMin, box.YMin, box.XMax, box.YMax]).Select(value => Rounded(ToThousandths(value))));

    // Which text each code stands for (ISO 32000-1, 9.10.3).
    private ReadOnlyMemory<byte> WriteTexts()
    {
        var map = new SyntaxWriter();
        map.Raw(
            """
            /CIDInit /ProcSet findresource begin
            12 dict begin
            begincmap
            /CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def
            /CMapName /Adobe-Identity-UCS def
            /CMapType 2 def
            1 begincodespacerange
            <0000> <FFFF>
            endcodespacerange

            """.ReplaceLineEndings("\n")
        );
        (ushort Code, string Text)[] all =
        [
            .. _texts
                .Select(pair => (Code: _ids[pair.Key], Text: pair.Value))
                .Concat(_composedIds.Select(pair => (Code: pair.Value, pair.Key.Text)))
                .OrderBy(pair => pair.Code),
        ];
        foreach ((ushort Code, string Text)[] block in all.Chunk(MostPerBlock))
        {
            map.Integer(block.Length).Raw("beginbfchar\n");
            foreach ((ushort code, string text) in block)
                map.Hex([(byte)(code >> 8), (byte)code]).Hex(Values.Unicode(text).AsSpan(2)).Raw("\n");
            map.Raw("endbfchar\n");
        }

        map.Raw("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
        return map.Written;
    }
}

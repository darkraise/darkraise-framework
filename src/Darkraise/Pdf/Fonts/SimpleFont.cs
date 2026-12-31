// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/font/cpdf_simplefont.cpp, cpdf_facebasedsimplefont.cpp, cpdf_type1font.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Fonts;

/// <summary>A font whose codes are bytes.</summary>
internal abstract class SimpleFont(PdfDictionary dictionary, PdfFile file, PdfWork work, CancellationToken cancellationToken)
    : PdfFont(dictionary, file, work, cancellationToken)
{
    private readonly string?[] _names = new string?[256];

    protected string[] Texts { get; } = [.. Enumerable.Repeat("", 256)];

    protected FontEncodingKind Encoding { get; set; }

    /// <summary>Whether the file names glyphs of its own choice.</summary>
    protected bool HasDifferences { get; private set; }

    internal override string GetText(uint code) => base.GetText(code) is { Length: > 0 } text ? text : Texts[(byte)code];

    internal override uint? FindSpace() =>
        base.FindSpace() is > 0 and uint code ? code
        : Array.IndexOf(Texts, " ") is >= 0 and int own ? (uint)own
        : null;

    /// <summary>The glyph name of a code, from the file's own names or an encoding.</summary>
    protected string? GetName(FontEncodingKind encoding, int code) => _names[code] ?? FontEncodings.GetName(encoding, code);

    protected void ReadEncoding(bool isEmbedded, bool isTrueType)
    {
        switch (Dictionary["Encoding"])
        {
            case PdfNull when Name == "Symbol":
                Encoding = isTrueType ? FontEncodingKind.MsSymbol : FontEncodingKind.AdobeSymbol;
                break;
            case PdfNull when !isEmbedded && Encoding == FontEncodingKind.BuiltIn:
                Encoding = FontEncodingKind.WinAnsi;
                break;
            case PdfName name when Encoding is not (FontEncodingKind.AdobeSymbol or FontEncodingKind.ZapfDingbats):
                if (!Flags.HasFlag(FontFlags.Symbolic) || Name != "Symbol")
                    Encoding = Parse(name.Value, takesExpert: false);
                else if (!isTrueType)
                    Encoding = FontEncodingKind.AdobeSymbol;
                break;
            case PdfDictionary own:
                if (Encoding is not (FontEncodingKind.AdobeSymbol or FontEncodingKind.ZapfDingbats))
                    Encoding = Parse(own.GetName("BaseEncoding"), takesExpert: !isTrueType);
                if ((!isEmbedded || isTrueType) && Encoding == FontEncodingKind.BuiltIn)
                    Encoding = FontEncodingKind.Standard;
                ReadDifferences(own.GetArray("Differences"));
                break;
        }
    }

    private FontEncodingKind Parse(string? name, bool takesExpert) =>
        name switch
        {
            "WinAnsiEncoding" => FontEncodingKind.WinAnsi,
            "MacRomanEncoding" => FontEncodingKind.MacRoman,
            "MacExpertEncoding" => takesExpert ? FontEncodingKind.MacExpert : FontEncodingKind.WinAnsi,
            "PDFDocEncoding" => FontEncodingKind.PdfDoc,
            _ => Encoding,
        };

    private void ReadDifferences(PdfArray? differences)
    {
        if (differences is null)
            return;
        HasDifferences = true;
        uint code = 0;
        for (int i = 0; i < differences.Count; i++)
        {
            if (differences[i] is PdfName name)
            {
                if (code < 256)
                    _names[code] = name.Value.Length == 0 ? null : name.Value;
                code++;
            }
            else if (differences[i] is var other and not PdfNull)
            {
                code = (uint)((other as PdfNumber)?.ToInt32() ?? 0);
            }
        }
    }
}

/// <summary>A font whose codes are bytes and whose glyphs are in a <see cref="FontProgram"/>.</summary>
internal abstract class OutlineFont(PdfDictionary dictionary, PdfFile file, PdfWork work, CancellationToken cancellationToken)
    : SimpleFont(dictionary, file, work, cancellationToken)
{
    protected const int NoGlyph = 0xFFFF;
    private const int NoWidth = 0xFFFF;
    private static readonly GlyphBox NoBox = new(-1, -1, -1, -1);

    private readonly Lock _lock = new();
    private readonly int[] _widths = [.. Enumerable.Repeat(NoWidth, 256)];
    private readonly GlyphBox[] _boxes = [.. Enumerable.Repeat(NoBox, 256)];
    private bool _takesOwnWidths;

    protected int[] Glyphs { get; } = [.. Enumerable.Repeat(NoGlyph, 256)];

    internal override bool HasOtherWidths => !IsEmbedded && !_takesOwnWidths && StandardFonts.Find(Name) is null;

    internal override int GetGlyph(uint code) => code <= 0xFF && Glyphs[code] is var glyph and not NoGlyph ? glyph : -1;

    internal override int GetWidth(uint code)
    {
        int index = code > 0xFF ? 0 : (int)code;
        lock (_lock)
        {
            if (_widths[index] == NoWidth)
            {
                Measure(index);
                if (_widths[index] == NoWidth)
                    _widths[index] = 0;
            }

            return _widths[index];
        }
    }

    internal override GlyphBox GetBox(uint code)
    {
        int index = code > 0xFF ? 0 : (int)code;
        lock (_lock)
        {
            if (_boxes[index].Left == -1)
                Measure(index);
            return _boxes[index];
        }
    }

    protected void FillWidths(int width) => Array.Fill(_widths, width);

    protected abstract void MapGlyphs(FontProgram program);

    protected void Load(PdfWork work, CancellationToken cancellationToken)
    {
        PdfDictionary? descriptor = Dictionary.GetDictionary("FontDescriptor");
        if (descriptor is not null)
            ReadDescriptor(descriptor, work, cancellationToken);
        ReadWidths(descriptor);
        if (IsEmbedded)
            Name = StandardFonts.RemoveSubsetPrefix(Name);
        else
            Program = StandardFonts.Substitute(Name, this is TrueTypeFont, Flags, GetSubstituteWeight(), ItalicAngle);
        if (!Flags.HasFlag(FontFlags.Symbolic))
            Encoding = FontEncodingKind.Standard;
        ReadEncoding(IsEmbedded, Program!.IsTrueType);
        MapGlyphs(Program);
        if (Flags.HasFlag(FontFlags.AllCapitals))
            UseCapitals();
        CompleteMetrics();
    }

    private int GetSubstituteWeight() =>
        (
            Weight > 0 ? Math.Min(Weight, 800)
            : StemWidth < 140 ? StemWidth * 5L
            : (StemWidth * 4L) + 140
        )
            is var weight
                and >= 200
                and <= 800
            ? (int)weight
            : 400;

    private void ReadWidths(PdfDictionary? descriptor)
    {
        PdfArray? widths = Dictionary.GetArray("Widths");
        _takesOwnWidths = widths is null;
        if (widths is null)
            return;
        if (descriptor?["MissingWidth"] is PdfNumber missing)
            FillWidths((ushort)missing.ToInt32());
        int first = Dictionary.GetInt32("FirstChar"),
            last = Dictionary.GetInt32("LastChar");
        if (first is < 0 or > 255)
            return;
        if (last <= 0 || last >= first + widths.Count)
            last = first + widths.Count - 1;
        for (int code = first; code <= Math.Min(last, 255); code++)
            _widths[code] = (ushort)Get(widths, code - first);
    }

    // The width and the box of a glyph, as far as the file does not give them.
    private void Measure(int code)
    {
        const int Space = 32;
        int glyph = Glyphs[code];
        if (glyph == NoGlyph)
        {
            if (IsEmbedded || code == Space)
                return;
            Measure(Space);
            _boxes[code] = _boxes[Space];
            if (_takesOwnWidths)
                _widths[code] = _widths[Space];
            return;
        }

        if (Program!.GetBox(glyph, CancellationToken.None) is not { } box)
            return;
        if (_takesOwnWidths)
        {
            int own = Program.GetWidth(glyph);
            if (_widths[code] == NoWidth)
            {
                _widths[code] = (ushort)own;
            }
            else if (own != 0 && !IsEmbedded)
            {
                box = box with
                {
                    Right = (int)((long)box.Right * _widths[code] / own),
                    Left = (int)((long)box.Left * _widths[code] / own),
                };
            }
        }

        _boxes[code] = box;
    }

    private void UseCapitals()
    {
        foreach ((int first, int last) in ((int, int)[])[('a', 'z'), (0xE0, 0xF6), (0xF8, 0xFD)])
        {
            for (int code = first; code <= last; code++)
            {
                if (Glyphs[code] != NoGlyph && IsEmbedded)
                    continue;
                int capital = code - 32;
                Glyphs[code] = Glyphs[capital];
                if (_widths[capital] != 0)
                {
                    _widths[code] = _widths[capital];
                    _boxes[code] = _boxes[capital];
                }
            }
        }
    }
}

/// <summary>A Type 1 font, or any font whose kind the file does not say.</summary>
internal sealed class Type1Font : OutlineFont
{
    internal Type1Font(PdfDictionary dictionary, PdfFile file, PdfWork work, CancellationToken cancellationToken)
        : base(dictionary, file, work, cancellationToken)
    {
        if (StandardFonts.Find(Name) is { } standard)
        {
            Name = StandardFonts.GetName(standard);
            bool isSymbolic = StandardFonts.IsSymbolic(standard);
            Flags = Dictionary.GetDictionary("FontDescriptor")?["Flags"] switch
            {
                PdfNumber flags => (FontFlags)flags.ToInt32(),
                _ => isSymbolic ? FontFlags.Symbolic : FontFlags.Nonsymbolic,
            };
            if (StandardFonts.IsFixed(standard))
                FillWidths(600);
            Encoding = standard switch
            {
                StandardFont.Symbol => FontEncodingKind.AdobeSymbol,
                StandardFont.Dingbats => FontEncodingKind.ZapfDingbats,
                _ when Flags.HasFlag(FontFlags.Nonsymbolic) => FontEncodingKind.Standard,
                _ => FontEncodingKind.BuiltIn,
            };
        }

        Load(work, cancellationToken);
    }

    protected override void MapGlyphs(FontProgram program)
    {
        GlyphMap? map = program.Unicode;
        if (program.Maps is not ([] or [{ Kind: GlyphMapKind.Unicode }]))
            map = program.Maps[program.Maps[0].Kind == GlyphMapKind.Unicode ? 1 : 0];
        if (Flags.HasFlag(FontFlags.Symbolic))
        {
            MapSymbols(program, map);
            return;
        }

        for (int code = 0; code < 256; code++)
        {
            if (GetName(Encoding, code) is not { } name)
                continue;
            Texts[code] = GetNameText(name);
            Glyphs[code] = program.FindGlyph(name);
            if (Glyphs[code] != 0)
                continue;
            if (name is not (".notdef" or "space"))
            {
                Glyphs[code] = program.Unicode?.Find(Texts[code]) ?? map?.Find(code) ?? 0;
            }
            else
            {
                Texts[code] = " ";
                Glyphs[code] = NoGlyph;
            }
        }
    }

    // Only a font of ornaments means one by such a name: in others "a10" is the tenth glyph, or the tenth letter.
    private string GetNameText(string name) =>
        FontEncodings.GetText(name) is { Length: > 0 } text ? text
        : Name.Contains("Dingbats", StringComparison.Ordinal) ? FontEncodings.GetOrnament(name)
        : "";

    private void MapSymbols(FontProgram program, GlyphMap? map)
    {
        for (int code = 0; code < 256; code++)
        {
            string? name = GetName(Encoding, code);
            Glyphs[code] = name is null ? map?.Find(code) ?? 0 : program.FindGlyph(name);
            if (name is null && Glyphs[code] != 0)
                name = program.GetGlyphName(Glyphs[code]);
            if (name is not null)
                Texts[code] = GetNameText(name);
        }
    }
}

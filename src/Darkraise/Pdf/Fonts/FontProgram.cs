// Origin: https://pdfium.googlesource.com/pdfium/ (core/fxge/cfx_face.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Pdf.Objects;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.Cff;
using Darkraise.Text.Fonts.Sfnt;
using Darkraise.Text.Fonts.TrueType;
using Darkraise.Text.Fonts.Type1;

namespace Darkraise.Pdf.Fonts;

/// <summary>A box around a glyph, in thousandths of the font's size.</summary>
internal readonly record struct GlyphBox(int Left, int Bottom, int Right, int Top)
{
    internal bool IsEmpty => Left == Right || Bottom == Top;
}

/// <summary>The font of a font dictionary: one the file has, or a standard one in its place.</summary>
/// <remarks>It answers as FreeType does, whose choices PDFium builds on.</remarks>
internal sealed class FontProgram
{
    private const int MicrosoftPlatform = 3;
    private const int AdobePlatform = 7;

    // What FreeType adds to the characters of names, unless the font has names of their own for them.
    private static readonly (char Character, string Name)[] ExtraCharacters =
    [
        ('\u0394', "Delta"),
        ('\u03A9', "Omega"),
        ('\u2215', "fraction"),
        ('\u00AD', "hyphen"),
        ('\u02C9', "macron"),
        ('\u03BC', "mu"),
        ('\u2219', "periodcentered"),
        ('\u00A0', "space"),
        ('\u021A', "Tcommaaccent"),
        ('\u021B', "tcommaaccent"),
    ];

    private readonly FontFace _face;
    private readonly Lazy<Dictionary<string, int>> _glyphOfName;
    private readonly Dictionary<int, int>? _glyphOfCid;
    private readonly FontMatrix _toUnits;

    private FontProgram(FontFace face)
    {
        _face = face;
        _glyphOfName = new Lazy<Dictionary<string, int>>(MapNames);
        if (face.Data is CffFace { Font: { Top.IsCidKeyed: true } font })
        {
            _glyphOfCid = new Dictionary<int, int>(font.GlyphCount);
            for (int glyph = font.GlyphCount - 1; glyph > 0; glyph--)
                _glyphOfCid[font.Charset.GetId(glyph) ?? 0] = glyph;
            _glyphOfCid[0] = 0;
        }

        int units = face.UnitsPerEm;
        _toUnits = face.FontMatrix.Then(new FontMatrix(units, 0, 0, units, 0, 0));
        // Not every number of units has an exact inverse.
        if (Math.Abs(_toUnits.A - 1) < 1e-4 && _toUnits.B == 0 && _toUnits.C == 0 && Math.Abs(_toUnits.D - 1) < 1e-4)
            _toUnits = new FontMatrix(1, 0, 0, 1, _toUnits.E, _toUnits.F);
        Maps = GetMaps();
        Unicode = FindUnicode();
    }

    /// <summary>The maps from characters or codes to glyphs.</summary>
    internal IReadOnlyList<GlyphMap> Maps { get; }

    /// <summary>The map from Unicode characters, or null.</summary>
    internal GlyphMap? Unicode { get; }

    internal FontInstance Instance => _face.DefaultInstance;

    /// <summary>Whether it is a TrueType font, not only one in a TrueType font's container.</summary>
    internal bool IsTrueType => _face.Format == FontFormat.TrueType;

    internal bool HasGlyphNames => _glyphOfName.Value.Count > 0;

    internal GlyphBox Box
    {
        get
        {
            FontBounds box = _face.Bounds;
            return new GlyphBox(Scale(box.XMin), Scale(box.YMin), Scale(box.XMax), Scale(box.YMax));
        }
    }

    internal int Ascent => Scale(Instance.Metrics.Ascender);

    internal int Descent => Scale(Instance.Metrics.Descender);

    /// <summary>Loads a font; null when it is none.</summary>
    internal static FontProgram? Load(ReadOnlyMemory<byte> data, PdfWork work, CancellationToken cancellationToken)
    {
        // The font, its tables unpacked and its names.
        work.Charge(4L * data.Length);
        if (TryLoad(data, cancellationToken) is { } program)
            return program;
        work.Charge(8L * data.Length);
        return FontRepair.Repair(data.Span) is { } repaired ? TryLoad(repaired, cancellationToken) : null;
    }

    private static FontProgram? TryLoad(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        try
        {
            // A CFF font without tables around it begins with its version.
            FontReadOptions? options = data.Span is [1, _, >= 4, ..] ? new() { Format = FontFormat.Cff } : null;
            return new FontProgram(FontFile.Read(data, options, cancellationToken).Faces[0]);
        }
        catch (FileFormatException)
        {
            return null;
        }
    }

    /// <summary>The glyph of a name, or 0.</summary>
    internal int FindGlyph(string name) => _glyphOfName.Value.GetValueOrDefault(name);

    internal string? GetGlyphName(int glyph) => _face.GetGlyphName((ushort)glyph);

    /// <summary>The map a platform and an encoding of the font's name, or null.</summary>
    internal GlyphMap? FindMap(int platform, int encoding) =>
        Maps.FirstOrDefault(map => map.Platform == platform && map.Encoding == encoding);

    /// <summary>The glyph a number of a font's dictionary stands for; -1 when the font lacks it.</summary>
    /// <remarks>In a font with the glyphs of a character collection, the number is not the glyph's place but its CID.</remarks>
    internal int GetGlyph(int number)
    {
        if ((uint)number > ushort.MaxValue)
            return -1;
        int glyph = _glyphOfCid is null || number == 0 ? number : _glyphOfCid.GetValueOrDefault(number);
        return glyph < _face.GlyphCount && (glyph > 0 || number == 0) ? glyph : -1;
    }

    /// <summary>How far a glyph moves the next one.</summary>
    internal int GetWidth(int number) =>
        GetGlyph(number) is var glyph and >= 0 ? Scale(MathF.Round(Instance.GetAdvanceWidth((ushort)glyph))) : 0;

    /// <summary>The box of a glyph's points; null when the font lacks it or it is damaged.</summary>
    internal GlyphBox? GetBox(int number, CancellationToken cancellationToken)
    {
        int glyph = GetGlyph(number);
        if (glyph < 0)
            return null;
        FontBounds? found;
        try
        {
            if (_face.Data is SfntFace { TrueType: { } outlines })
            {
                found = Place(outlines.GetDeclaredBounds(glyph), outlines, glyph, cancellationToken);
            }
            else
            {
                var bounds = new BoundingSink(null);
                Instance.GetOutline((ushort)glyph, new TransformingSink(bounds, _toUnits), cancellationToken);
                found = bounds.Bounds;
            }
        }
        catch (FileFormatException)
        {
            return null;
        }

        FontBounds box = found ?? default;
        return new GlyphBox(Scale(box.XMin), Scale(box.YMin), Scale(box.XMax), Scale(box.YMax));
    }

    // A glyph begins where the font's metrics say, which may not be where its points do. One made of others may take the
    // metrics of one of them.
    private static FontBounds? Place(FontBounds? bounds, TrueTypeGlyphs outlines, int glyph, CancellationToken cancellationToken)
    {
        if (bounds is not { } box || outlines.GetPhantoms(glyph, box, []).Origin == 0)
            return bounds;
        float origin = outlines.Build(glyph, default, cancellationToken).Phantoms.Origin;
        return new FontBounds(box.XMin - origin, box.YMin, box.XMax - origin, box.YMax);
    }

    private int Scale(float value)
    {
        int units = _face.UnitsPerEm;
        double whole = Math.Floor((double)value);
        return units == 0 ? (int)whole : (int)Math.Clamp(((whole * 1000) + (units / 2)) / units, int.MinValue, int.MaxValue);
    }

    // Of glyphs with the same name the first has it.
    private Dictionary<string, int> MapNames()
    {
        var names = new Dictionary<string, int>();
        for (int glyph = 0; glyph < _face.GlyphCount; glyph++)
        {
            if (_face.GetGlyphName((ushort)glyph) is { Length: > 0 } name)
                names.TryAdd(name, glyph);
        }

        return names;
    }

    private List<GlyphMap> GetMaps()
    {
        const int VariationSequences = 14;
        List<GlyphMap> maps =
        [
            .. _face
                .CharacterMaps.Where(map => _face.Data is SfntFace && map.Format != VariationSequences)
                .Select(map => new GlyphMap(map.PlatformId, map.EncodingId, map.TryGetGlyph)),
        ];
        bool hasUnicode =
            _face.Format == FontFormat.TrueType
                ? maps.Exists(map => map.Kind == GlyphMapKind.Unicode)
                : maps.Exists(map => map is { Platform: MicrosoftPlatform, Encoding: 1 } or { Platform: 0 });
        if (!hasUnicode && MapCharacters() is { Count: > 0 } glyphs)
            maps.Add(new GlyphMap(MicrosoftPlatform, 1, Look(glyphs)));

        // The encoding of a font without a container.
        Dictionary<int, int>? codes = _face.Data switch
        {
            CffFace { Font: { Encoding: { } encoding } font } => Enumerable
                .Range(0, 256)
                .ToDictionary(code => code, code => encoding.GetGlyph((byte)code)),
            Type1Face { Font.Dictionary.Encoding: { } encoding } => Enumerable
                .Range(0, 256)
                .ToDictionary(code => code, code => encoding[code] is { } name ? FindGlyph(name) : 0),
            _ => null,
        };
        if (codes is not null)
            maps.Add(new GlyphMap(AdobePlatform, 2, Look(codes)));
        return maps;
    }

    private static GlyphMap.Finder Look(Dictionary<int, int> glyphs) =>
        (int code, out ushort glyph) => (glyph = (ushort)glyphs.GetValueOrDefault(code)) != 0;

    // A name with an ending is another form of the glyph without it, and counts only when that one is missing.
    private Dictionary<int, int> MapCharacters()
    {
        var plain = new Dictionary<int, int>();
        var forms = new Dictionary<int, int>();
        foreach ((string name, int glyph) in _glyphOfName.Value.OrderBy(entry => entry.Value))
        {
            string text = FontEncodings.GetText(name);
            if (glyph != 0 && Rune.DecodeFromUtf16(text, out Rune character, out int length) == 0 && length == text.Length)
                (name.Contains('.') ? forms : plain).TryAdd(character.Value, glyph);
        }

        foreach ((char character, string name) in ExtraCharacters)
        {
            if (FindGlyph(name) is var glyph and > 0)
                plain.TryAdd(character, glyph);
        }

        foreach ((int character, int glyph) in forms)
            plain.TryAdd(character, glyph);
        return plain;
    }

    // One of all of Unicode, else any; of several the last.
    private GlyphMap? FindUnicode() =>
        Maps.LastOrDefault(map => map is { Platform: MicrosoftPlatform, Encoding: 10 } or { Platform: 0, Encoding: 4 })
        ?? Maps.LastOrDefault(map => map.Kind == GlyphMapKind.Unicode);

    // A font may lean its glyphs, or stretch them, by its matrix.
    private sealed class TransformingSink(IGlyphOutlineSink sink, FontMatrix matrix) : IGlyphOutlineSink
    {
        public void MoveTo(float x, float y)
        {
            Vector2 to = Apply(x, y);
            sink.MoveTo(to.X, to.Y);
        }

        public void LineTo(float x, float y)
        {
            Vector2 to = Apply(x, y);
            sink.LineTo(to.X, to.Y);
        }

        public void QuadraticTo(float controlX, float controlY, float x, float y)
        {
            Vector2 control = Apply(controlX, controlY),
                to = Apply(x, y);
            sink.QuadraticTo(control.X, control.Y, to.X, to.Y);
        }

        public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y)
        {
            Vector2 first = Apply(control1X, control1Y),
                second = Apply(control2X, control2Y),
                to = Apply(x, y);
            sink.CubicTo(first.X, first.Y, second.X, second.Y, to.X, to.Y);
        }

        public void Close() => sink.Close();

        private Vector2 Apply(float x, float y)
        {
            (double left, double up) = matrix.Apply(x, y);
            return new Vector2((float)left, (float)up);
        }
    }
}

internal enum GlyphMapKind
{
    None,
    Unicode,
    Symbol,
    MacRoman,
    ShiftJis,
    Gb2312,
    Big5,
    Johab,
    Font,
}

/// <summary>A map of a font from characters or codes to glyphs.</summary>
internal sealed class GlyphMap(int platform, int encoding, GlyphMap.Finder finder)
{
    internal delegate bool Finder(int code, out ushort glyph);

    internal int Platform => platform;

    internal int Encoding => encoding;

    internal GlyphMapKind Kind =>
        (platform, encoding) switch
        {
            (0, _) or (2, 1) or (3, 1 or 10) => GlyphMapKind.Unicode,
            (1, 0) => GlyphMapKind.MacRoman,
            (3, 0) => GlyphMapKind.Symbol,
            (3, 2) => GlyphMapKind.ShiftJis,
            (3, 3) => GlyphMapKind.Gb2312,
            (3, 4) => GlyphMapKind.Big5,
            (3, 6) => GlyphMapKind.Johab,
            (7, _) => GlyphMapKind.Font,
            _ => GlyphMapKind.None,
        };

    /// <summary>The glyph of a character or code, or 0.</summary>
    internal int Find(int code) => finder(code, out ushort glyph) ? glyph : 0;

    /// <summary>The glyph of a text of one character, or 0.</summary>
    internal int Find(string text) =>
        text.Length > 0 && Rune.DecodeFromUtf16(text, out Rune character, out _) == 0 ? Find(character.Value) : 0;
}

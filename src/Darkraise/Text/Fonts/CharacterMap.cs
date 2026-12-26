using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts;

/// <summary>
/// One table of a face that maps character codes to glyphs. What a code means depends on the platform and encoding: a
/// Unicode code point, a byte of a Macintosh encoding, or a symbol font's private code. It never changes, so several
/// threads may use it at once.
/// </summary>
public sealed class CharacterMap
{
    private const int MaxCode = 0x10FFFF;
    private const int StepsPerTokenCheck = 4_096;

    private readonly CmapSubtable _subtable;
    private readonly CmapSubtable? _defaults;
    private readonly int _glyphCount;

    internal CharacterMap(int platformId, int encodingId, CmapSubtable subtable, CmapSubtable? defaults, int glyphCount)
    {
        PlatformId = platformId;
        EncodingId = encodingId;
        _subtable = subtable;
        _defaults = defaults;
        _glyphCount = glyphCount;
    }

    /// <summary>The platform: 0 for Unicode, 1 for Macintosh, 3 for Windows.</summary>
    public int PlatformId { get; }

    /// <summary>The platform's encoding, such as 1 (Unicode BMP), 10 (all of Unicode) or 0 (symbol) for Windows.</summary>
    public int EncodingId { get; }

    /// <summary>
    /// The OpenType subtable format, from 0 to 14. Only format 14 holds variation sequences, and nothing else. The map of a
    /// Type1 font, which is made from its glyph names, has the format 12.
    /// </summary>
    public int Format => _subtable.Format;

    /// <summary>Finds the glyph of a character code.</summary>
    /// <param name="code">The code, in this map's encoding.</param>
    /// <param name="glyphId">Receives the glyph, or 0.</param>
    /// <returns>False when the map has no glyph of this font for the code; a format 14 map never has one.</returns>
    public bool TryGetGlyph(int code, out ushort glyphId) => Found(Lookup(_subtable, code), out glyphId);

    // The glyph a code maps to without the glyph count check, for the shaper: HarfBuzz's cmap answers any nonzero id
    // the subtable holds, and its tests expect ids past the font's glyphs.
    internal bool TryGetUncheckedGlyph(int code, out int glyphId)
    {
        glyphId = Lookup(_subtable, code);
        return glyphId != 0;
    }

    /// <summary>
    /// Finds the glyph of a Unicode variation sequence, a character followed by a variation selector. A sequence that
    /// asks for the character's usual glyph answers with the one <see cref="FontFace.CharacterMap"/> gives.
    /// </summary>
    /// <param name="codePoint">The character.</param>
    /// <param name="variationSelector">The selector, such as 0xFE0F.</param>
    /// <param name="glyphId">Receives the glyph, or 0.</param>
    /// <returns>False when the font does not list the sequence or this map is not of format 14.</returns>
    public bool TryGetGlyph(int codePoint, int variationSelector, out ushort glyphId)
    {
        int glyph = 0;
        if (_subtable is VariationSubtable variations && IsCode(codePoint) && IsCode(variationSelector))
        {
            glyph = variations.GetGlyph(codePoint, variationSelector, out bool isDefault);
            if (isDefault && _defaults is not null)
            {
                glyph = Lookup(_defaults, codePoint);
            }
        }

        return Found(glyph, out glyphId);
    }

    /// <summary>
    /// Lists the codes that have a glyph, each once and in ascending order, and so at most 1,114,112 of them. Every entry
    /// is what <see cref="TryGetGlyph(int, out ushort)"/> answers for its code.
    /// </summary>
    /// <param name="cancellationToken">Stops the enumeration.</param>
    /// <returns>The entries; none for a format 14 map.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public IEnumerable<CharacterMapping> EnumerateMappings(CancellationToken cancellationToken = default)
    {
        long next = 0;
        int steps = 0;
        for (int i = 0; i < _subtable.RangeCount; i++)
        {
            CheckToken(steps++);
            CodeRange range = _subtable.GetRange(i);
            long last = Math.Min(range.Last, MaxCode);
            for (long code = Math.Max(range.First, next); code <= last; code++)
            {
                CheckToken(steps++);
                if (TryGetGlyph((int)code, out ushort glyph))
                {
                    yield return new CharacterMapping((int)code, glyph);
                }
            }

            next = Math.Max(next, last + 1);
        }

        void CheckToken(int step)
        {
            if (step % StepsPerTokenCheck == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
    }

    private static int Lookup(CmapSubtable subtable, int code) => IsCode(code) ? subtable.GetGlyph(code) : 0;

    private static bool IsCode(int code) => (uint)code <= MaxCode;

    private bool Found(int glyph, out ushort glyphId)
    {
        glyphId = glyph < _glyphCount ? (ushort)glyph : (ushort)0;
        return glyphId != 0;
    }
}

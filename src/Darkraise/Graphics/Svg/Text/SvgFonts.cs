using System.Buffers.Binary;
using System.Collections.Concurrent;
using Darkraise.Graphics.Text;
using Darkraise.Imaging;
using Darkraise.Text.FontCollections;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;

namespace Darkraise.Graphics.Svg.Text;

/// <summary>The fonts of a rasterizer, kept ready between its drawings, on any number of threads.</summary>
internal sealed class SvgFontStore(FontCollection? fonts)
{
    private const int MaxKept = 64;

    private readonly ConcurrentDictionary<FontMatch, ShapingFont> _ready = [];

    internal FontCollection Collection => fonts ?? FontCollection.System;

    /// <summary>The font, or null for a file that is damaged or gone.</summary>
    internal ShapingFont? Load(FontMatch match, CancellationToken cancellationToken)
    {
        if (_ready.TryGetValue(match, out ShapingFont? font))
            return font;
        if (_ready.Count >= MaxKept)
            _ready.Clear();
        try
        {
            FontInstance instance = match.Load(cancellationToken);
            return _ready.GetOrAdd(match, ShapingFont.Create(instance, cancellationToken: cancellationToken));
        }
        catch (Exception e) when (e is FileFormatException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>The fonts of one drawing.</summary>
internal sealed class SvgFonts(SvgFontStore store, GraphicsLimits limits, CancellationToken cancellationToken)
{
    private readonly Dictionary<ShapingFont, SvgFont> _fonts = [];

    internal SvgFont this[ShapingFont font] => _fonts[font];

    /// <summary>The fonts that show a text, the first being the one its style names; null when there is none.</summary>
    internal FontFallback? Find(SvgTextFont style, string text)
    {
        FontCollection all = store.Collection;
        string[] families = [.. style.Families.Split('\n').Where(family => IsGeneric(family) || all.Contains(family)), "serif"];
        var found = new List<ShapingFont>();
        // The other families come before the system's own choice.
        foreach (string family in families[..^1])
        {
            if (all.Match(family, style.Request) is { } match)
                Add(match);
        }

        foreach (FontMatch match in all.MatchText(text, families[0], style.Request, style.Language, cancellationToken))
            Add(match);
        return found.Count == 0 ? null : new FontFallback(found);

        void Add(FontMatch match)
        {
            if (store.Load(match, cancellationToken) is not { } font || found.Contains(font))
                return;
            found.Add(font);
            if (!_fonts.ContainsKey(font))
                _fonts.Add(font, new SvgFont(font.Instance, match, limits));
        }
    }

    private static bool IsGeneric(string family) => family is "serif" or "sans-serif" or "cursive" or "fantasy" or "monospace";
}

/// <summary>A font with its measures, in ems.</summary>
internal sealed class SvgFont
{
    // What a font without a bold or an italic face is changed by.
    private const double MadeBold = 1 / 24.0;
    private const double MadeSlant = 0.2;

    internal SvgFont(FontInstance font, FontMatch match, GraphicsLimits limits)
    {
        Painter = new GlyphPainter(
            font,
            new GlyphStyle { Embolden = match.NeedsBold ? MadeBold : 0, Slant = match.NeedsSlant ? MadeSlant : 0 },
            limits
        );
        FontMetrics metrics = font.Metrics;
        double em = font.Face.UnitsPerEm;
        UnitsPerEm = em;
        Ascent = metrics.Ascender / em;
        Descent = metrics.Descender / em;
        Pictures = SvgGlyphTable.Read(font.Face);
        MiddleHeight = (metrics.XHeight is > 0 and { } height ? height / em : (Ascent - Descent) * 0.45) / 2;
        UnderlineHeight = metrics.UnderlinePosition / em ?? -1 / 9.0;
        LineThickness = metrics.UnderlineThickness is > 0 and { } thickness ? thickness / em : 1 / 12.0;
        LineThroughHeight = metrics.StrikeoutPosition / em ?? MiddleHeight;
        (SubscriptDepth, SuperscriptHeight) = (0.2, 0.4);
        const int SubscriptAt = 16,
            SuperscriptAt = 24;
        if (font.Face.TryGetTable("OS/2", out ReadOnlyMemory<byte> table) && table.Length >= SuperscriptAt + 2)
        {
            SubscriptDepth = BinaryPrimitives.ReadInt16BigEndian(table.Span[SubscriptAt..]) / em;
            SuperscriptHeight = BinaryPrimitives.ReadInt16BigEndian(table.Span[SuperscriptAt..]) / em;
        }
    }

    internal GlyphPainter Painter { get; }

    /// <summary>The glyphs the font holds as documents, or null.</summary>
    internal SvgGlyphTable? Pictures { get; }

    internal double UnitsPerEm { get; }

    internal double Ascent { get; }

    /// <summary>Negative below the baseline.</summary>
    internal double Descent { get; }

    /// <summary>Half the height of an x.</summary>
    internal double MiddleHeight { get; }

    internal double UnderlineHeight { get; }

    internal double LineThroughHeight { get; }

    internal double LineThickness { get; }

    internal double SubscriptDepth { get; }

    internal double SuperscriptHeight { get; }

    /// <summary>How high above the letters' baseline a named line of the font lies.</summary>
    internal double GetBaseline(string? name) =>
        name switch
        {
            "before-edge" or "text-before-edge" or "text-top" => Ascent,
            "middle" => MiddleHeight,
            "central" => (Ascent + Descent) / 2,
            "after-edge" or "text-after-edge" or "ideographic" or "text-bottom" => Descent,
            "hanging" => Ascent * 0.8,
            "mathematical" => Ascent * 0.5,
            _ => 0,
        };
}

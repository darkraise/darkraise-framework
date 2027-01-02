using Darkraise.Graphics;
using Darkraise.Graphics.Text;
using Darkraise.Imaging;
using Darkraise.Layout.Text;
using Darkraise.Text.FontCollections;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;
using Darkraise.Web.Fonts;

namespace Darkraise.Documents.Rendering;

/// <summary>
/// Measures the text of a page with the fonts of a <see cref="FontCollection"/>, on any system: with kerning, ligatures and the
/// letter forms of every script the shaper knows, and with other fonts for the characters a font lacks.
/// </summary>
/// <remarks>
/// A run without a <see cref="TextRunContext"/> is a paragraph from left to right of its own, in which words from right to left
/// have their order; one with a context has one direction from end to end. Not thread-safe.
/// </remarks>
public sealed class ShapedTextMeasurer : ITextMeasurer
{
    // What a font without a bold or an italic face is changed by, in ems, as for the text of SVG files.
    private const double MadeBold = 1 / 24.0;
    private const double MadeSlant = 0.2;
    private const string LastFamily = "serif";

    private readonly FontCollection _fonts;
    private readonly string? _language;
    private readonly CancellationToken _cancellationToken;
    private readonly Dictionary<FontQuery, int> _handles = [];
    private readonly List<Entry> _entries = [];
    private readonly Dictionary<FontMatch, ShapedFont?> _loaded = [];
    private readonly Dictionary<(string Family, int Weight, bool IsItalic), IReadOnlyList<ShapedFont>> _own = [];
    private readonly Dictionary<string, List<OwnFont>> _ownFamilies = new(StringComparer.OrdinalIgnoreCase);

    bool ITextMeasurer.ShapesVertically => true;

    /// <summary>Creates a measurer.</summary>
    /// <param name="fonts">The fonts; null for the system's.</param>
    /// <param name="language">The text's language as a BCP 47 tag, which picks letter forms and Chinese, Japanese or Korean fonts.</param>
    /// <param name="cancellationToken">Stops the reading of fonts and the shaping.</param>
    public ShapedTextMeasurer(
        FontCollection? fonts = null,
        string? language = null,
        CancellationToken cancellationToken = default
    )
    {
        _fonts = fonts ?? FontCollection.System;
        _language = language is { Length: > 0 and <= 64 } ? language : null;
        _cancellationToken = cancellationToken;
    }

    // One font query: its fonts in order, and those found for the characters none of them has.
    private sealed record Entry(FontQuery Query, FontRequest Request, float Size, IReadOnlyList<ShapedFont> Fonts)
    {
        internal Dictionary<int, ShapedFont> Others { get; } = [];
    }

    private sealed record OwnFont(int Lightest, int Heaviest, bool IsItalic, FontFace Face);

    /// <summary>Adds a font of the document's own, which goes before the collection's fonts of that family.</summary>
    internal void AddFont(string family, int lightest, int heaviest, bool isItalic, FontFace face)
    {
        if (!_ownFamilies.TryGetValue(family, out List<OwnFont>? fonts))
            _ownFamilies[family] = fonts = [];
        fonts.Add(new OwnFont(lightest, heaviest, isItalic, face));
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">No font of the collection can be read.</exception>
    public FontHandle ResolveFont(FontQuery query)
    {
        if (_handles.TryGetValue(query, out int handle))
            return new FontHandle(handle);
        float weight = float.IsFinite(query.Weight) ? Math.Clamp(query.Weight, 1, 1000) : 400;
        var request = new FontRequest((int)MathF.Round(weight), IsItalic: query.Slant != FontSlant.Normal);
        var fonts = new List<ShapedFont>();
        foreach (string family in query.Families ?? [])
        {
            IReadOnlyList<ShapedFont> own = OwnFontsOf(family, request);
            foreach (ShapedFont one in own)
                Add(one);
            if (own.Count == 0 && IsKnown(family) && _fonts.Match(family, request) is { } match)
                Add(Load(match));
        }

        if (fonts.Count == 0 && _fonts.Match(LastFamily, request) is { } last)
            Add(Load(last));
        if (fonts.Count == 0)
            Add(
                _fonts
                    .Fonts.Select(font => _fonts.Match(font.Family, request))
                    .OfType<FontMatch>()
                    .Select(Load)
                    .FirstOrDefault(font => font is not null)
            );
        if (fonts.Count == 0)
            throw new InvalidOperationException("There is no font to set the text in.");
        handle = _entries.Count;
        _entries.Add(new Entry(query, request, float.IsFinite(query.Size) ? Math.Max(0, query.Size) : 0, fonts));
        _handles[query] = handle;
        return new FontHandle(handle);

        void Add(ShapedFont? font)
        {
            if (font is not null && !fonts.Contains(font))
                fonts.Add(font);
        }
    }

    /// <inheritdoc/>
    public FontLineMetrics GetMetrics(FontHandle font)
    {
        Entry entry = EntryOf(font);
        return entry.Fonts[0].GetMetrics(entry.Size);
    }

    /// <inheritdoc/>
    public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics) =>
        MeasureRun(font, text, null, caretOffsets, out metrics);

    /// <inheritdoc/>
    public void MeasureRun(
        FontHandle font,
        ReadOnlySpan<char> text,
        TextRunContext? context,
        Span<float> caretOffsets,
        out FontLineMetrics metrics
    )
    {
        if (caretOffsets.Length < text.Length + 1)
            throw new ArgumentException("The span is shorter than the text plus one.", nameof(caretOffsets));
        Entry entry = EntryOf(font);
        metrics = entry.Fonts[0].GetMetrics(entry.Size);
        Span<float> carets = caretOffsets[..(text.Length + 1)];
        carets.Clear();
        if (text.IsEmpty || entry.Size == 0)
            return;
        ShapedText.Measure(Shape(entry, text.ToString(), context), entry.Size, text, carets);
    }

    /// <inheritdoc/>
    public bool TryWriteOutline(FontHandle font, string text, IReadOnlyList<float> advances, IGlyphOutlineSink sink) =>
        TryWriteOutline(font, text, null, advances, sink);

    /// <inheritdoc/>
    public bool TryWriteOutline(
        FontHandle font,
        string text,
        TextRunContext? context,
        IReadOnlyList<float> advances,
        IGlyphOutlineSink sink
    )
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(advances);
        ArgumentNullException.ThrowIfNull(sink);
        foreach (PlacedRun placed in Place(font, text, context, advances))
            ShapedText.WriteOutline(placed, sink, _cancellationToken);
        return true;
    }

    /// <summary>
    /// The glyphs of a run from left to right, each cluster as wide as the layout made its characters. What that adds is to
    /// the right of the cluster, as in Chrome, in a run from right to left too. Upright letters follow each other downwards, and
    /// what the layout adds is below them.
    /// </summary>
    internal IReadOnlyList<PlacedRun> Place(FontHandle font, string text, TextRunContext? context, IReadOnlyList<float> advances)
    {
        Entry entry = EntryOf(font);
        if (text.Length == 0 || entry.Size == 0)
            return [];
        double across = context is { IsUpright: true } ? entry.Fonts[0].GetMetrics(entry.Size).Middle : 0;
        return ShapedText.Place(Shape(entry, text, context), entry.Size, advances, across);
    }

    private Entry EntryOf(FontHandle font) =>
        font.Value >= 0 && font.Value < _entries.Count
            ? _entries[font.Value]
            : throw new ArgumentException("The handle is not one this measurer returned.", nameof(font));

    // The runs of a text as they lie from left to right, with the places of its clusters in it.
    private IEnumerable<(GlyphRun Run, ShapedFont Font)> Shape(Entry entry, string text, TextRunContext? context)
    {
        string shown = ShapedText.WithoutControls(text);
        var styles = new List<TextStyleRun>();
        var fonts = new Dictionary<ShapingFont, ShapedFont>();
        ShapedFont? current = null;
        int start = 0;
        foreach (TextRange cluster in Graphemes.Enumerate(shown))
        {
            ShapedFont font = FontOf(entry, shown.AsSpan(cluster.Start, cluster.Length), current);
            if (font != current && current is not null)
                Close(cluster.Start);
            current = font;
        }

        Close(shown.Length);
        return ShapedText.Shape(shown, styles, fonts, context, entry.Size, _language, _cancellationToken);

        void Close(int end)
        {
            fonts[current!.Shaping] = current;
            styles.Add(new TextStyleRun(start, end - start, current.Fallback, entry.Size, [], _language));
            start = end;
        }
    }

    // The font of a character with its marks: the first of the query's that has it, else one the collection has for it. What
    // needs no glyph stays with what is before it.
    private ShapedFont FontOf(Entry entry, ReadOnlySpan<char> cluster, ShapedFont? before)
    {
        int codePoint = -1;
        bool isEmoji = false;
        for (int i = 0; i < cluster.Length; )
        {
            int found = Utf16.Read(cluster, i, out int width);
            i += width;
            isEmoji |= found == 0xFE0F;
            if (codePoint < 0 && !UnicodeFunctions.IsDefaultIgnorable(found))
                codePoint = found;
        }

        if (codePoint < 0)
            return before ?? entry.Fonts[0];
        if (!isEmoji)
            foreach (ShapedFont font in entry.Fonts)
                if (font.Shaping.HasGlyph(codePoint))
                    return font;
        int key = isEmoji ? ~codePoint : codePoint;
        if (entry.Others.TryGetValue(key, out ShapedFont? other))
            return other;
        string family = entry.Query.Families?.FirstOrDefault(IsKnown) ?? LastFamily,
            text = char.ConvertFromUtf32(codePoint is >= 0xD800 and <= 0xDFFF ? 0xFFFD : codePoint) + (isEmoji ? "\uFE0F" : "");
        other =
            _fonts
                .MatchText(text, family, entry.Request, _language, _cancellationToken)
                .Reverse()
                .Select(Load)
                .FirstOrDefault(font => font?.Shaping.HasGlyph(codePoint) == true)
            ?? entry.Fonts[0];
        return entry.Others[key] = other;
    }

    private bool IsKnown(string family) => _fonts.Contains(family) || FamilyNames.HasStandIns(family);

    private ShapedFont? Load(FontMatch match)
    {
        if (_loaded.TryGetValue(match, out ShapedFont? font))
            return font;
        try
        {
            font = new ShapedFont(
                match.Load(_cancellationToken),
                StyleOf(match.NeedsBold, match.NeedsSlant),
                cancellationToken: _cancellationToken
            );
        }
        catch (Exception e) when (e is FileFormatException or IOException or UnauthorizedAccessException)
        {
            font = null;
        }

        return _loaded[match] = font;
    }

    // The faces nearest to a request, the last first. A document may give one in parts, each with some of the letters.
    private IReadOnlyList<ShapedFont> OwnFontsOf(string family, FontRequest request)
    {
        if (!_ownFamilies.TryGetValue(family, out List<OwnFont>? fonts))
            return [];
        (string, int, bool) key = (family, request.Weight, request.IsItalic);
        if (_own.TryGetValue(key, out IReadOnlyList<ShapedFont>? known))
            return known;
        (int, int) best = fonts.Min(DistanceTo);
        return _own[key] = [.. fonts.Where(font => DistanceTo(font) == best).Reverse().Select(Create).OfType<ShapedFont>()];

        (int, int) DistanceTo(OwnFont font) =>
            (
                font.IsItalic == request.IsItalic ? 0 : 1,
                Math.Abs(request.Weight - Math.Clamp(request.Weight, font.Lightest, font.Heaviest))
            );

        ShapedFont? Create(OwnFont font) => CreateOwn(font, request);
    }

    private ShapedFont? CreateOwn(OwnFont nearest, FontRequest request)
    {
        int weight = Math.Clamp(request.Weight, nearest.Lightest, nearest.Heaviest);
        try
        {
            FontInstance instance = nearest.Face.Axes.Any(axis => axis.Tag == "wght")
                ? nearest.Face.CreateInstance(new FontVariation("wght", weight))
                : nearest.Face.DefaultInstance;
            return new ShapedFont(
                instance,
                StyleOf(request.Weight >= 600 && weight < 600, request.IsItalic && !nearest.IsItalic),
                cancellationToken: _cancellationToken
            );
        }
        catch (FileFormatException)
        {
            return null;
        }
    }

    private static GlyphStyle StyleOf(bool isMadeBold, bool isMadeSlanted) =>
        new() { Embolden = isMadeBold ? MadeBold : 0, Slant = isMadeSlanted ? MadeSlant : 0 };
}

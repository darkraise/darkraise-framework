using Darkraise.Css.Values;
using Darkraise.Graphics.Text;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;

namespace Darkraise.Web.Fonts;

/// <summary>
/// Measures a page's text: what is in one of its own fonts is shaped here, and all else the host measures. Each character
/// takes the first font of its style's families that has it. The handles of styles that name a font of the page are negative.
/// </summary>
internal sealed class PageFontMeasurer(ITextMeasurer host, PageFonts fonts) : IPageTextMeasurer
{
    // Styles of other sizes or settings; past it all of them are resolved afresh, with the text set in them.
    internal const int MaxEntries = 4096;

    // The characters whose font one style knows.
    private const int MaxCharacters = 4096;

    // Every character below is one alone, with no mark upon it.
    private const char FirstMark = '\u0300';

    // Skia's: how much bolder it makes small text and large text.
    private const float SmallBold = 1 / 24f;
    private const float LargeBold = 1 / 32f;
    private const float SmallText = 9;
    private const float LargeText = 36;
    private const double MadeSlant = 0.25;

    private static readonly HashSet<string> Generic = new(StringComparer.OrdinalIgnoreCase)
    {
        "serif",
        "sans-serif",
        "monospace",
        "cursive",
        "fantasy",
        "system-ui",
        "math",
        "emoji",
        "fangsong",
        "ui-serif",
        "ui-sans-serif",
        "ui-monospace",
        "ui-rounded",
    };

    private readonly Dictionary<FontQuery, int> _handles = [];
    private readonly List<Entry> _entries = [];
    private int _forgotten;
    private int _generation;

    /// <summary>A font for some characters: the host's, with the page's in its place where there is one.</summary>
    private sealed record Choice(FontHandle Host, ShapedPageFont? Font, PageFontFace? Awaited);

    /// <summary>Faces of the page, or a family of the host.</summary>
    private readonly record struct Family(string Name, List<PageFontFace>? Faces);

    private sealed class Entry(FontQuery query)
    {
        public FontQuery Query { get; } = query;

        public FaceRequest Request { get; } = RequestOf(query);

        public int Generation { get; set; } = -1;

        public List<Family> Families { get; } = [];

        // One past the last family of the page: from there on the host chooses.
        public int OwnEnd { get; set; }

        public Dictionary<int, Choice> Choices { get; } = [];

        public Dictionary<PageFontFace, ShapedPageFont?> Fonts { get; } = [];

        public Dictionary<int, FontHandle> Hosts { get; } = [];
    }

    public bool HasPageFonts => fonts.Families.Count > 0;

    public bool HasMoved => fonts.HasMoved || _entries.Count > MaxEntries;

    public int Version => fonts.Version;

    bool ITextMeasurer.ShapesVertically => host.ShapesVertically;

    public bool IsMoved(FontQuery query)
    {
        if (_entries.Count > MaxEntries)
            return IsOwn(query);
        FaceRequest request = RequestOf(query);
        foreach (string family in query.Families)
            if (!Generic.Contains(family) && fonts.IsMoved(family, request))
                return true;
        return false;
    }

    public void Settle()
    {
        if (!HasMoved)
            return;
        fonts.Settle();
        _generation++;
        if (_entries.Count <= MaxEntries)
            return;
        _forgotten += _entries.Count;
        _entries.Clear();
        _handles.Clear();
    }

    public FontHandle ResolveFont(FontQuery query)
    {
        if (!IsOwn(query))
            return host.ResolveFont(ForHost(query, query.Families));
        if (!_handles.TryGetValue(query, out int handle))
        {
            _entries.Add(new Entry(query));
            _handles[query] = handle = -_forgotten - _entries.Count;
        }
        return new FontHandle(handle);
    }

    public FontHandle HostFontOf(FontHandle font) =>
        font.Value >= 0 ? font
        : EntryOf(font) is { } entry ? HostFrom(entry, 0)
        : host.ResolveFont(new FontQuery([], 16));

    // Those of the first font that is there for a space.
    public FontLineMetrics GetMetrics(FontHandle font)
    {
        if (EntryOf(font) is not { } entry)
            return host.GetMetrics(HostFontOf(font));
        bool isAwaited = false;
        for (int i = 0; i < entry.OwnEnd; i++)
        {
            if (entry.Families[i].Faces is not { } faces)
            {
                if (HostHas(entry.Families[i].Name, ' '))
                    return host.GetMetrics(HostFrom(entry, i));
                continue;
            }
            foreach (PageFontFace face in faces)
            {
                fonts.Step(1);
                if (!face.Covers(' '))
                    continue;
                // A box without text of its own asks for its font too: its lines are as high as that.
                if (!face.InUse && !isAwaited)
                {
                    fonts.Ask(face);
                    isAwaited = face is { Status: FontFaceStatus.Loading or FontFaceStatus.Loaded, IsLate: false };
                }
                if (!face.InUse)
                    continue;
                float size = SizeOf(entry, face);
                if (InstalledOf(face, size) is { } installed)
                    return fonts.Lines(ShapedPageFont.Overridden(host.GetMetrics(installed), face, size));
                if (FontOf(entry, face) is { } own)
                    return own.Metrics;
            }
        }
        return host.GetMetrics(HostFrom(entry, entry.OwnEnd));
    }

    public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics) =>
        MeasureRun(font, text, null, caretOffsets, out metrics);

    public void MeasureRun(
        FontHandle font,
        ReadOnlySpan<char> text,
        TextRunContext? context,
        Span<float> caretOffsets,
        out FontLineMetrics metrics
    )
    {
        if (EntryOf(font) is not { } entry)
        {
            MeasureInHost(HostFontOf(font), text, context, caretOffsets, out metrics);
            return;
        }
        if (caretOffsets.Length < text.Length + 1)
            throw new ArgumentException("The span is shorter than the text plus one.", nameof(caretOffsets));
        metrics = GetMetrics(font);
        caretOffsets[..(text.Length + 1)].Clear();
        float left = 0;
        bool isPlain = IsPlain(text);
        for (int start = 0; start < text.Length; )
        {
            Choice choice = NextPart(entry, text, start, isPlain, out int end);
            ReadOnlySpan<char> part = text[start..end];
            Span<float> offsets = caretOffsets[start..(end + 1)];
            TextRunContext? around = TextRunContext.OfPart(context, text, start, end - start);
            if (choice.Font?.TryMeasure(part, around, offsets) != true)
                MeasureInHost(choice.Host, part, around, offsets, out _);
            foreach (ref float offset in offsets)
                offset += left;
            left = offsets[^1];
            start = end;
        }
    }

    // A host that takes no context has the overload without one alone.
    private void MeasureInHost(
        FontHandle font,
        ReadOnlySpan<char> text,
        TextRunContext? context,
        Span<float> caretOffsets,
        out FontLineMetrics metrics
    )
    {
        if (context is null)
            host.MeasureRun(font, text, caretOffsets, out metrics);
        else
            host.MeasureRun(font, text, context, caretOffsets, out metrics);
    }

    public bool TryWriteOutline(FontHandle font, string text, IReadOnlyList<float> advances, IGlyphOutlineSink sink) =>
        TryWriteOutline(font, text, null, advances, sink);

    public bool TryWriteOutline(
        FontHandle font,
        string text,
        TextRunContext? context,
        IReadOnlyList<float> advances,
        IGlyphOutlineSink sink
    )
    {
        if (EntryOf(font) is null)
            return WriteInHost(HostFontOf(font), text, context, advances, sink);
        bool isWhole = true;
        float left = 0;
        int room = PageTextFont.MostPoints;
        IReadOnlyList<TextPart> parts = PartsOf(font, text);
        foreach (TextPart part in context is { IsRightToLeft: true } ? parts.Reverse() : parts)
        {
            string shown = text[part.Start..part.End];
            TextRunContext? around = TextRunContext.OfPart(context, text, part.Start, part.End - part.Start);
            float[] own = [.. advances.Skip(part.Start).Take(part.End - part.Start)];
            float top = around is { IsUpright: true }
                ? GetMetrics(font).Middle - (part.Font?.Metrics ?? host.GetMetrics(part.Host)).Middle
                : 0;
            if (part.IsHidden) { }
            else if (part.Font is { } page)
                room -= page.WriteOutline(shown, around, own, sink, left, top, room);
            else
                isWhole &= WriteInHost(part.Host, shown, around, own, new PlacedGlyphSink(sink, 1, left, top));
            left += own.Sum();
        }
        return isWhole;
    }

    private bool WriteInHost(
        FontHandle font,
        string text,
        TextRunContext? context,
        IReadOnlyList<float> advances,
        IGlyphOutlineSink sink
    ) =>
        context is null
            ? host.TryWriteOutline(font, text, advances, sink)
            : host.TryWriteOutline(font, text, context, advances, sink);

    public IReadOnlyList<TextPart> PartsOf(FontHandle font, string text)
    {
        if (EntryOf(font) is not { } entry)
            return [new TextPart(0, text.Length, HostFontOf(font), null, false)];
        var parts = new List<TextPart>();
        bool isPlain = IsPlain(text);
        for (int start = 0; start < text.Length; )
        {
            Choice choice = NextPart(entry, text, start, isPlain, out int end);
            parts.Add(new TextPart(start, end, choice.Host, choice.Font, choice.Awaited is { Period: FontPeriod.Block }));
            start = end;
        }
        return parts.Count > 0 ? parts : [new TextPart(0, 0, HostFrom(entry, 0), null, false)];
    }

    private static FaceRequest RequestOf(FontQuery query) =>
        new(
            float.IsFinite(query.Weight) ? Math.Clamp(query.Weight, 1, 1000) : 400,
            query.Traits?.Stretch ?? FontTraits.NormalStretch,
            query.Slant == FontSlant.Normal ? 0 : query.Traits?.Angle ?? PageFontFace.ItalicAngle
        );

    private bool IsOwn(FontQuery query)
    {
        if (HasPageFonts)
            foreach (string family in query.Families)
                if (fonts.Families.ContainsKey(family) && !Generic.Contains(family))
                    return true;
        return false;
    }

    private static FontQuery ForHost(FontQuery query, IReadOnlyList<string> families) =>
        query.Traits is null && ReferenceEquals(families, query.Families)
            ? query
            : new FontQuery(families, query.Size, query.Weight, query.Slant);

    private Entry? EntryOf(FontHandle font)
    {
        int index = -font.Value - 1 - _forgotten;
        if (font.Value >= 0 || index < 0 || index >= _entries.Count)
            return null;
        Entry entry = _entries[index];
        if (entry.Generation != _generation)
            Refresh(entry);
        return entry;
    }

    /// <summary>Lets go of the faces that styles had before the last layout, which no text may ask for again.</summary>
    internal void LetGo()
    {
        foreach (Entry entry in _entries)
            if (entry.Generation != _generation)
                Refresh(entry);
    }

    private void Refresh(Entry entry)
    {
        entry.Generation = _generation;
        entry.Families.Clear();
        entry.Choices.Clear();
        entry.Fonts.Clear();
        entry.Hosts.Clear();
        entry.OwnEnd = 0;
        foreach (string name in entry.Query.Families)
        {
            bool isOwn = fonts.Families.TryGetValue(name, out List<PageFontFace>? family) && !Generic.Contains(name);
            entry.Families.Add(new Family(name, isOwn ? FontMatching.Match(family!, entry.Request) : null));
            if (isOwn)
                entry.OwnEnd = entry.Families.Count;
        }
    }

    // The font of the host's families from a place in the list on.
    private FontHandle HostFrom(Entry entry, int from)
    {
        if (entry.Hosts.TryGetValue(from, out FontHandle known))
            return known;
        string[] families = [.. entry.Families.Skip(from).Where(family => family.Faces is null).Select(family => family.Name)];
        return entry.Hosts[from] = host.ResolveFont(ForHost(entry.Query, families));
    }

    // Text without marks, each of whose characters is a cluster.
    private static bool IsPlain(ReadOnlySpan<char> text) => text.IndexOfAnyExceptInRange('\0', (char)(FirstMark - 1)) < 0;

    private Choice NextPart(Entry entry, ReadOnlySpan<char> text, int start, bool isPlain, out int end)
    {
        end = start;
        Choice? first = null;
        while (end < text.Length)
        {
            int length = 1;
            Choice? choice;
            if (isPlain)
                choice = text[end] < ' ' ? null : Choose(entry, text[end]);
            else
            {
                GraphemeEnumerator clusters = Graphemes.Enumerate(text[end..]);
                length = clusters.MoveNext() ? Math.Max(1, clusters.Current.Length) : 1;
                choice = ChooseCluster(entry, text.Slice(end, length));
            }
            if (choice is not null && first is not null && choice != first)
                break;
            first ??= choice;
            end += length;
        }
        return first ?? Choose(entry, ' ');
    }

    // Null for what needs no glyph, which stays with what is beside it.
    private Choice? ChooseCluster(Entry entry, ReadOnlySpan<char> cluster)
    {
        Choice? choice = null;
        for (int i = 0; i < cluster.Length; )
        {
            int codePoint = Utf16.Read(cluster, i, out int width);
            i += width;
            if (codePoint < ' ' || UnicodeFunctions.IsDefaultIgnorable(codePoint))
                continue;
            if (choice is null)
                choice = Choose(entry, codePoint);
            else if (choice.Font?.HasGlyph(codePoint) == false)
                return choice with { Host = HostFrom(entry, 0), Font = null };
        }
        return choice;
    }

    private Choice Choose(Entry entry, int codePoint)
    {
        if (entry.Choices.TryGetValue(codePoint, out Choice? known))
            return known;
        if (entry.Choices.Count >= MaxCharacters)
            entry.Choices.Clear();
        return entry.Choices[codePoint] = Find(entry, codePoint);
    }

    private Choice Find(Entry entry, int codePoint)
    {
        PageFontFace? awaited = null;
        for (int i = 0; i < entry.OwnEnd; i++)
        {
            (string name, List<PageFontFace>? faces) = entry.Families[i];
            if (faces is null)
            {
                if (HostHas(name, codePoint))
                    return new Choice(HostFrom(entry, i), null, awaited);
                continue;
            }
            foreach (PageFontFace face in faces)
            {
                fonts.Step(1 + face.RangeCount);
                if (!face.Covers(codePoint))
                    continue;
                if (awaited is null && !face.InUse)
                    fonts.Ask(face);
                if (face.InUse)
                {
                    if (InstalledOf(face, SizeOf(entry, face)) is { } installed)
                        return new Choice(installed, null, awaited);
                    if (FontOf(entry, face) is { } font && font.HasGlyph(codePoint))
                        return new Choice(HostFrom(entry, 0), font, awaited);
                }
                else if (face is { Status: FontFaceStatus.Loading or FontFaceStatus.Loaded, IsLate: false })
                    awaited ??= face;
            }
        }
        return new Choice(HostFrom(entry, entry.OwnEnd), null, awaited);
    }

    private bool HostHas(string family, int codePoint) => Generic.Contains(family) || host.HasCharacter(family, codePoint);

    private FontHandle? InstalledOf(PageFontFace face, float size) =>
        face.Installed is { } name ? host.ResolveInstalled(name, size) : null;

    private static float SizeOf(Entry entry, PageFontFace face) =>
        float.IsFinite(entry.Query.Size) ? Math.Max(0, entry.Query.Size * face.SizeAdjust) : 0;

    private ShapedPageFont? FontOf(Entry entry, PageFontFace face)
    {
        if (entry.Fonts.TryGetValue(face, out ShapedPageFont? known))
            return known;
        float size = SizeOf(entry, face);
        ShapedFont? font =
            size > 0 && face.File is not null ? fonts.Open(face, file => Make(file, entry, face, size, fonts.Outlines)) : null;
        return entry.Fonts[face] = font is null
            ? null
            : new ShapedPageFont(
                fonts,
                face,
                font,
                size,
                face.Features + face.FeaturesOf(entry.Query.Traits?.Alternates ?? "") + entry.Query.Traits?.Features
            );
    }

    private static ShapedFont Make(PageFontFile file, Entry entry, PageFontFace face, float size, OutlineStock outlines)
    {
        FaceRequest request = entry.Request;
        string variations =
            file.Face.Axes.Count == 0
                ? ""
                : file.OnAxes(
                    (entry.Query.Traits?.IsSizedOptically == false ? "" : FontTraits.Setting("opsz", size))
                        + FontTraits.Setting("wght", face.HasWeight ? face.Weight.Nearest(request.Weight) : request.Weight)
                        + FontTraits.Setting("wdth", face.HasStretch ? face.Stretch.Nearest(request.Stretch) : request.Stretch)
                        + FontTraits.Setting("slnt", -(face.HasStyle ? face.Slope.Nearest(request.Slope) : request.Slope))
                        + FontTraits.Setting("ital", face.IsItalic ? 1 : 0)
                        + face.Variations
                        + entry.Query.Traits?.Variations
                );
        var style = new GlyphStyle
        {
            Embolden =
                FontMatching.IsMadeBold(face, request) && (face.HasWeight || !file.HasAxis("wght"))
                    ? BoldOf(MathF.Round(size))
                    : 0,
            Slant = FontMatching.IsMadeSlanted(face, request) && (face.HasStyle || !file.HasAxis("slnt")) ? MadeSlant : 0,
        };
        return file.Get(variations, style, outlines);
    }

    private static double BoldOf(float size) =>
        SmallBold + (LargeBold - SmallBold) * (Math.Clamp(size, SmallText, LargeText) - SmallText) / (LargeText - SmallText);
}

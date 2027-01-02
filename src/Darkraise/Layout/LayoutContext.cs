using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Values;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout;

/// <summary>
/// A font as layout uses it: Chrome rounds the ascent and descent to whole device pixels, and a normal line height is
/// their sum and the rounded line gap.
/// </summary>
internal readonly record struct FontInfo(
    FontHandle Handle,
    FontLineMetrics Metrics,
    float Ascent,
    float Descent,
    float LineHeight,
    float Size,
    float DevicePixelRatio
)
{
    // The line height `normal` gives.
    internal float NormalLineHeight => Ascent + Descent + Rounded(Metrics.LineGap, DevicePixelRatio);

    // From the top of a line of a height to its text's: half of what is left over, floored to whole device pixels.
    internal float HalfLeading(float lineHeight) =>
        MathF.Floor((lineHeight - Ascent - Descent) / 2 * DevicePixelRatio + 1f / 256) / DevicePixelRatio;

    // The metrics of a line whose baseline goes through the middle of the letters. Of an odd height the larger half is above, as
    // in Chrome.
    internal FontInfo Central
    {
        get
        {
            float height = Ascent + Descent;
            float above = MathF.Ceiling(MathF.Round(height * DevicePixelRatio) / 2) / DevicePixelRatio;
            return this with { Ascent = above, Descent = height - above };
        }
    }

    // A width that follows from the font's characters, as a field's does, in whole device pixels.
    internal float WholeWidth(float width) => MathF.Ceiling(width * DevicePixelRatio - 1f / 128) / DevicePixelRatio;

    internal static float Rounded(float value, float devicePixelRatio) =>
        MathF.Floor(value * devicePixelRatio + 0.5f) / devicePixelRatio;
}

/// <summary>What <c>letter-spacing</c> and <c>word-spacing</c> add to the advances of a text.</summary>
internal readonly record struct TextSpacing(float Letter, float Word)
{
    // A percentage is one of the text's own font size.
    internal static TextSpacing Of(ComputedStyle style) =>
        new(
            style.Length(BoxStyles.LetterSpacing, (float)style.FontSize),
            style.Length(BoxStyles.WordSpacing, (float)style.FontSize)
        );

    // The units of a text that take no letter spacing, for After; null for none.
    internal bool[]? KeptTogether(ReadOnlySpan<char> text) => Letter == 0 ? null : Characters.KeptTogether(text);

    // What a unit of the text advances further. The carets inside a character stay at its start, so the unit that ends it
    // takes the letter spacing.
    internal float After(char c, bool takesLetter) =>
        (takesLetter && Characters.TakesSpacing(c) ? Letter : 0) + (c is ' ' or '\u00A0' ? Word : 0);

    // The advance of each unit of a text with these caret offsets, with the spacing; kept is what KeptTogether gives of it.
    internal float[] Advances(ReadOnlySpan<char> text, ReadOnlySpan<float> carets, ReadOnlySpan<bool> kept)
    {
        float[] advances = new float[text.Length];
        int next = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (i == next)
                next += Characters.LengthAt(text, i);
            advances[i] = carets[i + 1] - carets[i] + After(text[i], takesLetter: i + 1 == next && (kept.IsEmpty || !kept[i]));
        }
        return advances;
    }
}

/// <summary>What one layout pass shares: the measurer, the breaker, the viewport and the fonts resolved so far.</summary>
internal sealed class LayoutContext
{
    // The generic families whose names, in quotes, ask for a font called so, which no computer has. Chrome takes system-ui
    // either way, and FangSong is a font of Windows.
    private static readonly HashSet<string> NotFonts = new(StringComparer.OrdinalIgnoreCase)
    {
        "serif",
        "sans-serif",
        "monospace",
        "cursive",
        "fantasy",
        "math",
        "emoji",
        "ui-serif",
        "ui-sans-serif",
        "ui-monospace",
        "ui-rounded",
    };

    private static int s_passes;

    private readonly Dictionary<ComputedStyle, FontInfo> _fonts = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<HtmlElement, CaseLanguage> _languages = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(FontHandle, string, bool), float> _advances = [];
    private readonly Dictionary<ComputedStyle, FontHandle> _smallFonts = new(ReferenceEqualityComparer.Instance);

    internal LayoutContext(ITextMeasurer measurer, ILineBreaker breaker, float viewportWidth, float viewportHeight)
    {
        (Measurer, Breaker, ViewportWidth, ViewportHeight) = (measurer, breaker, viewportWidth, viewportHeight);
        Pass = Since = Interlocked.Increment(ref s_passes);
    }

    internal ITextMeasurer Measurer { get; }

    internal ILineBreaker Breaker { get; }

    internal float ViewportWidth { get; }

    internal float ViewportHeight { get; }

    // The document is in quirks mode; and whether what stands on a line alone makes its height, as in limited-quirks mode too.
    internal bool IsQuirky { get; init; }

    internal bool HasQuirkyLines { get; init; }

    // The natural size of an image element's source, oriented; null while none is known.
    internal Func<HtmlElement, ImageSize?>? ImageSizes { get; init; }

    // The natural size of a background image, asked when the display list is built; null while none is known.
    internal Func<CssUrl, HtmlElement?, ImageSize?>? BackgroundSizes { get; init; }

    // Whether the file of an object element could not be shown, which then shows its content.
    internal Func<HtmlElement, bool>? IsBroken { get; init; }

    // What each form field shows (its value, checkedness and position), read when the display list is built; without
    // it a field paints its markup's checkedness and no value.
    internal Func<HtmlElement, FieldPaint?>? Fields { get; init; }

    // Whether a box of the page lays its content out vertically.
    internal bool IsVertical { get; set; }

    // The box layouts this pass has made, and how many it may make before flex layout stops measuring.
    internal int BoxLayouts { get; set; }

    internal int MaxBoxLayouts { get; init; } = LayoutLimits.MaxBoxLayouts;

    // The time and the memory the pass may take.
    internal LayoutBudget Budget { get; init; } = new(meter: null);

    // The flex or grid item that is laid out, and the tracks it takes as a subgrid.
    internal (LayoutBox? Box, SubgridTracks? Columns, SubgridTracks? Rows) Subgrid { get; set; }

    internal void Step(int count) => Budget.Step(count);

    // How many flows of columns are being laid out around the current box.
    internal int ColumnDepth { get; set; }

    // How often a flow at each depth has been cut: that moves what was laid out in it, which then stands for no other layout.
    private readonly List<int> _cuts = [0];

    internal int Cuts => ColumnDepth < _cuts.Count ? _cuts[ColumnDepth] : 0;

    internal void HasCut()
    {
        while (_cuts.Count <= ColumnDepth)
            _cuts.Add(0);
        _cuts[ColumnDepth]++;
    }

    // How many cells whose content may be laid out twice, for a percentage of their height, are being laid out around the box.
    internal int FilledCells { get; set; }

    internal bool OverBudget => BoxLayouts > MaxBoxLayouts;

    // Layout skipped a measure or a relayout because the pass was over its budget.
    internal bool BudgetSpent { get; set; }

    // Set while a wrapping flex column is laid out for its intrinsic width: one inside it takes its widest item's, so that
    // neither the work nor the stack grows with each level.
    internal bool MeasuresColumns { get; set; }

    // How often such a measure, or that of a box whose lines lie across its container's, left what is in a box other than this pass had laid it out: what was remembered of a layout in this
    // pass before then may not stand.
    internal int Overwrites { get; set; }

    // The floats of the block formatting context being laid out; null where it has none.
    internal FloatSpace? Floats { get; set; }

    // Tells this pass's memoized intrinsic sizes and inline contents from an earlier pass's.
    internal int Pass { get; }

    // The pass that made the oldest boxes of the tree: what was remembered on a box since then stands, as a box is taken over
    // from an earlier pass only while nothing in it changed.
    internal int Since { get; private init; }

    // A box that was placed for good has another size now: the pass over the boxes of an earlier one is of no use.
    internal bool IsUnsettled { get; set; }

    // Whether the boxes remember their layouts for the next pass.
    internal bool Keeps { get; set; }

    // The sizes images had as they were laid out, by which the next pass tells which of them moves something.
    internal Dictionary<HtmlElement, ImageSize?> AskedImages { get; private init; } = new(ReferenceEqualityComparer.Instance);

    // The same for the pictures of content: url(), and for what became of the files of object elements.
    internal Dictionary<(CssUrl Picture, HtmlElement? Origin), ImageSize?> AskedPictures { get; private init; } = [];

    internal Dictionary<HtmlElement, bool> AskedBroken { get; private init; } = new(ReferenceEqualityComparer.Instance);

    internal int AskedCount => AskedImages.Count + AskedPictures.Count + AskedBroken.Count;

    // A pass over boxes of an earlier one.
    internal static LayoutContext After(LayoutContext last, LayoutBudget budget) =>
        new(last.Measurer, last.Breaker, last.ViewportWidth, last.ViewportHeight)
        {
            Since = last.Since,
            Keeps = true,
            AskedImages = last.AskedImages,
            AskedPictures = last.AskedPictures,
            AskedBroken = last.AskedBroken,
            Budget = budget,
            ImageSizes = last.ImageSizes,
            MaxBoxLayouts = last.MaxBoxLayouts,
            Fields = last.Fields,
            BackgroundSizes = last.BackgroundSizes,
            IsBroken = last.IsBroken,
            IsQuirky = last.IsQuirky,
            HasQuirkyLines = last.HasQuirkyLines,
        };

    // Whether the content of a box is laid out as a pass left it: in an earlier one only where it was placed for good as well.
    internal bool Holds(LayoutBox box, int pass, int overwrites) =>
        pass == Pass ? overwrites == Overwrites : pass >= Since && box.IsSettled;

    internal ImageSize? ImageSizeOf(HtmlElement element)
    {
        ImageSize? size = ImageSizes?.Invoke(element);
        if (Keeps)
            AskedImages[element] = size;
        return size;
    }

    internal ImageSize? PictureSizeOf(CssUrl picture, HtmlElement? origin)
    {
        ImageSize? size = BackgroundSizes?.Invoke(picture, origin);
        if (Keeps)
            AskedPictures[(picture, origin)] = size;
        return size;
    }

    internal bool IsShownBroken(HtmlElement element)
    {
        bool isBroken = IsBroken!(element);
        if (Keeps)
            AskedBroken[element] = isBroken;
        return isBroken;
    }

    // The font a style asks for, before a measurer resolves it.
    internal static FontQuery QueryOf(ComputedStyle style) =>
        new(
            Families(style.Get(BoxStyles.FontFamily)),
            (float)style.FontSize,
            Weight(style.Get(BoxStyles.FontWeight)),
            Slant(style.Get(BoxStyles.FontStyle))
        )
        {
            Traits = FontTraits.Of(style),
        };

    internal static (double Ex, double Ch) UnitsOf(ElementFont font, ITextMeasurer measurer)
    {
        var query = new FontQuery(Families(font.Family), (float)font.Size, Weight(font.Weight), Slant(font.Style))
        {
            Traits = FontTraits.Of(font.Stretch, font.Style),
        };
        FontLineMetrics metrics = measurer.GetMetrics(measurer.ResolveFont(query));
        return (metrics.XHeight, metrics.ZeroAdvance);
    }

    // The boxes have other styles now, of the same fonts.
    internal void ForgetStyles()
    {
        _fonts.Clear();
        _smallFonts.Clear();
    }

    // The font of a style's small capitals.
    internal FontHandle SmallFontOf(ComputedStyle style)
    {
        if (_smallFonts.TryGetValue(style, out FontHandle font))
            return font;
        StepFamilies(style);
        return _smallFonts[style] = Measurer.ResolveFont(SmallCaps.QueryOf(style));
    }

    private void StepFamilies(ComputedStyle style)
    {
        if (style.Get(BoxStyles.FontFamily) is CssValueList families)
            Step(families.Items.Count);
    }

    internal FontInfo FontOf(ComputedStyle style)
    {
        if (_fonts.TryGetValue(style, out FontInfo font))
            return font;
        StepFamilies(style);
        FontHandle handle = Measurer.ResolveFont(QueryOf(style));
        FontLineMetrics metrics = Measurer.GetMetrics(handle);
        double pixels = style.Lengths.DevicePixelRatio;
        float ratio = (float)pixels;
        float ascent = FontInfo.Rounded(metrics.Ascent, ratio);
        float descent = FontInfo.Rounded(metrics.Descent, ratio);
        float normal = ascent + descent + FontInfo.Rounded(metrics.LineGap, ratio);
        float lineHeight = style.Get(BoxStyles.LineHeight) switch
        {
            CssNumericLiteral { Unit: CssUnit.None } number => Multiplied(number.Value),
            CssNumeric length => LengthOf(length),
            _ => normal,
        };
        font = new FontInfo(handle, metrics, ascent, descent, lineHeight, (float)style.FontSize, ratio);
        _fonts[style] = font;
        return font;

        // Chrome multiplies the nearest layout unit of the font size and cuts the product to one, and takes the nearest one of a
        // length: 1.5 times 11.5pt is less than 23px, and 1.5 times 14.4px is more than 21.6px.
        float Multiplied(double number) =>
            (float)(
                Math.Truncate(
                    Math.Clamp((float)number * (float)(Math.Floor(style.FontSize * pixels * 64 + 0.5) / 64), 0f, 1 << 24) * 64.0
                )
                / 64
                / pixels
            );

        float LengthOf(CssNumeric length)
        {
            var units = new LayoutUnits(pixels);
            return units.Pixels(units.Count(length.Resolve(style.Lengths, style.FontSize)));
        }
    }

    internal float AdvanceOf(FontInfo font, string text, bool isUpright = false)
    {
        if (!_advances.TryGetValue((font.Handle, text, isUpright), out float advance))
        {
            float[] carets = new float[text.Length + 1];
            if (isUpright)
                Measurer.MeasureRun(font.Handle, text, TextRunContext.Upright, carets, out _);
            else
                Measurer.MeasureRun(font.Handle, text, carets, out _);
            _advances[(font.Handle, text, isUpright)] = advance = carets[text.Length];
        }
        return advance;
    }

    internal float SpaceAdvance(FontInfo font) => AdvanceOf(font, " ");

    // The advance of each unit of a field's text with its spacing; carets are its offsets without.
    internal float[] SpacedAdvances(FontInfo font, string text, TextSpacing spacing, out float[] carets)
    {
        carets = new float[text.Length + 1];
        Measurer.MeasureRun(font.Handle, text, carets, out _);
        return spacing.Advances(text, carets, spacing.KeptTogether(text));
    }

    // The width a field that is sized by its text gives it. As in Chrome a space that begins the text has no word spacing here.
    internal float SpacedWidth(FontInfo font, string text, TextSpacing spacing)
    {
        float width = AdvanceOf(font, text);
        if (spacing == default)
            return width;
        bool[]? kept = spacing.KeptTogether(text);
        int next = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (i == next)
                next += Characters.LengthAt(text, i);
            width += spacing.After(text[i], takesLetter: i + 1 == next && kept?[i] is not true);
        }
        return text.StartsWith(' ') ? width - spacing.Word : width;
    }

    // An element's text as text-transform shows it. Before is the character in front of the text, or NUL; origins holds the
    // place in the text each character shown comes from, null where every one kept its own.
    internal string Transform(string text, ComputedStyle style, HtmlElement? element, char before, out int[]? origins)
    {
        origins = null;
        return style.Keyword(BoxStyles.TextTransform) switch
        {
            "uppercase" => TextCase.ToUpper(text, LanguageOf(element), out origins),
            "lowercase" => TextCase.ToLower(text, LanguageOf(element), out origins),
            "capitalize" => TextCase.Capitalize(text, before),
            _ => text,
        };
    }

    internal string Capitals(string text, HtmlElement? element, out int[]? origins) =>
        TextCase.ToUpper(text, LanguageOf(element), out origins);

    // By the nearest lang attribute, even an empty one. The elements up to it remember the answer, so that the texts of a deep
    // tree do not each walk all of it.
    private CaseLanguage LanguageOf(HtmlElement? element)
    {
        var language = CaseLanguage.None;
        HtmlElement? above = element;
        for (; above is not null && !_languages.TryGetValue(above, out language); above = FlatTree.Parent(above))
            if (above.GetAttributeValue("lang") is { } name)
            {
                language = TextCase.LanguageOf(name);
                break;
            }
        for (; element != above; element = FlatTree.Parent(element!))
            _languages[element!] = language;
        return language;
    }

    // More than any page needs; each size and weight of a style looks each of them up.
    private const int MostFamilies = 256;

    private static IReadOnlyList<string> Families(CssValue value)
    {
        IReadOnlyList<CssValue> items = value is CssValueList list ? list.Items : [value];
        return
        [
            .. items
                .Take(MostFamilies)
                .Where(item => item is not CssString quoted || !NotFonts.Contains(quoted.Text))
                .Select(item =>
                    item switch
                    {
                        CssString s => s.Text,
                        CssKeyword k => k.Name,
                        CssCustomIdent c => c.Name,
                        _ => item.ToString() ?? "",
                    }
                ),
        ];
    }

    private static float Weight(CssValue value) => value is CssNumericLiteral weight ? (float)weight.Value : 400;

    private static FontSlant Slant(CssValue value)
    {
        if (value is CssValueList { Items: [CssKeyword first, ..] })
            value = first;
        return value switch
        {
            CssKeyword { Name: "italic" } => FontSlant.Italic,
            CssKeyword { Name: "oblique" } => FontSlant.Oblique,
            _ => FontSlant.Normal,
        };
    }
}

/// <summary>What a form field shows, as the page's field state gives it.</summary>
/// <param name="Text">The text drawn in the field (a value, a masked password, a placeholder or a chosen option); null for none.</param>
/// <param name="IsPlaceholder">Whether the text is the placeholder.</param>
/// <param name="TextStyle">The text's style when it is not the field's own (the placeholder's).</param>
/// <param name="IsChecked">Whether a checkbox or radio button is checked.</param>
/// <param name="Fraction">A range's position from 0 to 1.</param>
/// <param name="List">A list box's options.</param>
/// <param name="IsIndeterminate">Whether a checkbox is neither checked nor not.</param>
internal readonly record struct FieldPaint(
    string? Text,
    bool IsPlaceholder,
    ComputedStyle? TextStyle,
    bool IsChecked,
    float Fraction,
    FieldOptions? List = null,
    bool IsIndeterminate = false
);

/// <summary>The options a list box shows: which is chosen, and the rows the latest paint gave them.</summary>
internal sealed class FieldOptions(IReadOnlyList<string> labels, IReadOnlyList<bool> disabled, Func<int, bool> isChosen)
{
    internal IReadOnlyList<string> Labels => labels;

    internal IReadOnlyList<bool> Disabled => disabled;

    internal bool IsChosen(int option) => isChosen(option);

    // The first chosen option, which is kept in view.
    internal int Selected { get; set; } = -1;

    // The option in the first row; a paint moves it the least that shows the chosen one.
    internal int Top { get; set; }

    internal float RowHeight { get; set; }
}

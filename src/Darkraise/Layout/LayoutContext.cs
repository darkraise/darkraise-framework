using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout;

/// <summary>
/// A font as layout uses it: Chrome rounds the ascent and descent to whole pixels, and a normal line height is their
/// sum and the rounded line gap.
/// </summary>
internal readonly record struct FontInfo(
    FontHandle Handle,
    FontLineMetrics Metrics,
    float Ascent,
    float Descent,
    float LineHeight,
    float Size
)
{
    // The line height `normal` gives.
    internal float NormalLineHeight => Ascent + Descent + MathF.Floor(Metrics.LineGap + 0.5f);
}

/// <summary>What one layout pass shares: the measurer, the breaker, the viewport and the fonts resolved so far.</summary>
internal sealed class LayoutContext(ITextMeasurer measurer, ILineBreaker breaker, float viewportWidth, float viewportHeight)
{
    private static int s_passes;

    private readonly Dictionary<ComputedStyle, FontInfo> _fonts = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(FontHandle, string), float> _advances = [];

    internal ITextMeasurer Measurer { get; } = measurer;

    internal ILineBreaker Breaker { get; } = breaker;

    internal float ViewportWidth { get; } = viewportWidth;

    internal float ViewportHeight { get; } = viewportHeight;

    // The natural size of an image element's source, oriented; null while none is known.
    internal Func<HtmlElement, ImageSize?>? ImageSizes { get; init; }

    // The natural size of a background image, asked when the display list is built; null while none is known.
    internal Func<CssUrl, HtmlElement?, ImageSize?>? BackgroundSizes { get; init; }

    // What each form field shows (its value, checkedness and position), read when the display list is built; without
    // it a field paints its markup's checkedness and no value.
    internal Func<HtmlElement, FieldPaint?>? Fields { get; init; }

    // The box layouts this pass has made, and how many it may make before flex layout stops measuring.
    internal int BoxLayouts { get; set; }

    internal int MaxBoxLayouts { get; init; } = LayoutLimits.MaxBoxLayouts;

    // The time and the memory the pass may take.
    internal LayoutBudget Budget { get; init; } = new(meter: null);

    internal void Step(int count) => Budget.Step(count);

    internal bool OverBudget => BoxLayouts > MaxBoxLayouts;

    // Flex layout skipped a measure or a relayout because the pass was over its budget.
    internal bool BudgetSpent { get; set; }

    // Tells this pass's memoized intrinsic sizes and inline contents from an earlier pass's.
    internal int Pass { get; } = Interlocked.Increment(ref s_passes);

    // The font a style asks for, before a measurer resolves it.
    internal static FontQuery QueryOf(ComputedStyle style) =>
        new(Families(style.Get(BoxStyles.FontFamily)), (float)style.FontSize, Weight(style), Slant(style));

    internal FontInfo FontOf(ComputedStyle style)
    {
        if (_fonts.TryGetValue(style, out FontInfo font))
            return font;
        if (style.Get(BoxStyles.FontFamily) is CssValueList families)
            Step(families.Items.Count);
        FontHandle handle = Measurer.ResolveFont(QueryOf(style));
        FontLineMetrics metrics = Measurer.GetMetrics(handle);
        float ascent = MathF.Floor(metrics.Ascent + 0.5f);
        float descent = MathF.Floor(metrics.Descent + 0.5f);
        float normal = ascent + descent + MathF.Floor(metrics.LineGap + 0.5f);
        float lineHeight = style.Get(BoxStyles.LineHeight) switch
        {
            CssNumericLiteral { Unit: CssUnit.None } number => BoxStyles.Snap(number.Value * style.FontSize),
            CssNumeric length => BoxStyles.Snap(length.Resolve(style.Lengths, style.FontSize)),
            _ => normal,
        };
        font = new FontInfo(handle, metrics, ascent, descent, lineHeight, (float)style.FontSize);
        _fonts[style] = font;
        return font;
    }

    internal float AdvanceOf(FontInfo font, string text)
    {
        if (!_advances.TryGetValue((font.Handle, text), out float advance))
        {
            float[] carets = new float[text.Length + 1];
            Measurer.MeasureRun(font.Handle, text, carets, out _);
            _advances[(font.Handle, text)] = advance = carets[text.Length];
        }
        return advance;
    }

    internal float SpaceAdvance(FontInfo font) => AdvanceOf(font, " ");

    private static IReadOnlyList<string> Families(CssValue value)
    {
        IReadOnlyList<CssValue> items = value is CssValueList list ? list.Items : [value];
        return
        [
            .. items.Select(item =>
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

    private static float Weight(ComputedStyle style) =>
        style.Get(BoxStyles.FontWeight) is CssNumericLiteral weight ? (float)weight.Value : 400;

    private static FontSlant Slant(ComputedStyle style)
    {
        CssValue value = style.Get(BoxStyles.FontStyle);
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
/// <param name="TextColor">The text's colour when it is not the field's own (the placeholder's).</param>
/// <param name="IsChecked">Whether a checkbox or radio button is checked.</param>
/// <param name="Fraction">A range's position from 0 to 1.</param>
/// <param name="List">A list box's options.</param>
internal readonly record struct FieldPaint(
    string? Text,
    bool IsPlaceholder,
    Painting.DisplayColor? TextColor,
    bool IsChecked,
    float Fraction,
    FieldOptions? List = null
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

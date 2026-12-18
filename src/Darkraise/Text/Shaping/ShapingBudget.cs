using Darkraise.Imaging;
using Darkraise.Text.Fonts;

namespace Darkraise.Text.Shaping;

// What is left of one call's caps when it shapes several items (shaping plan D11): a TextBlock's glyphs, operations and
// metric work are capped over its whole text, each floor counted once, so splitting a text into many items buys no more
// than one Shape over all of it would. With fonts of different limits, each cap takes the smallest.
internal sealed class ShapingBudget
{
    private ShapingBudget(long glyphs, long operations, long metricWork, CancellationToken cancellationToken)
    {
        Glyphs = glyphs;
        Operations = operations;
        MetricWork = new MetricWork(metricWork, cancellationToken);
    }

    public long Glyphs { get; private set; }

    public long Operations { get; set; }

    public MetricWork MetricWork { get; }

    public static ShapingBudget For(IEnumerable<ShapingFont> fonts, ReadOnlySpan<char> text, CancellationToken cancellationToken)
    {
        long characters = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (!(char.IsLowSurrogate(text[i]) && i > 0 && char.IsHighSurrogate(text[i - 1])))
            {
                characters++;
            }
        }

        long glyphs = long.MaxValue;
        long operations = long.MaxValue;
        long metricWork = long.MaxValue;
        foreach (ShapingFont font in fonts)
        {
            ShapingLimits limits = font.Limits;
            glyphs = Math.Min(glyphs, limits.GlyphCap(characters));
            operations = Math.Min(operations, limits.OperationCap(characters));
            metricWork = Math.Min(metricWork, limits.MaxMetricWork);
        }

        return new ShapingBudget(glyphs, operations, metricWork, cancellationToken);
    }

    public void SpendGlyphs(long count)
    {
        if (count > Glyphs)
        {
            throw new ImageLimitExceededException("Shaping made more glyphs than ShapingLimits.MaxGlyphFactor allows.");
        }

        Glyphs -= count;
    }

    public void SpendOperations(long count)
    {
        if (count > Operations)
        {
            throw new ImageLimitExceededException("Shaping took more operations than ShapingLimits.MaxOperationFactor allows.");
        }

        Operations -= count;
    }
}

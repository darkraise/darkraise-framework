using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Text.Portable;

// A stretch of the text in one style, after the runs' own styles were laid over the text's.
internal readonly record struct TextSegment(
    int Start,
    int End,
    string FontFamily,
    FontWeight Weight,
    FontStyle Style,
    double SizePt,
    ColorRgba Color
)
{
    // Runs may overlap: the later one decides, for each thing it sets.
    public static List<TextSegment> Of(TextContent content)
    {
        int length = content.Text.Length;
        StyleRun[] runs = [.. content.Runs.Where(run => run.LengthUtf16 > 0 && run.StartUtf16 < length && End(run) > 0)];
        int[] cuts =
        [
            .. runs.SelectMany(run => new[] { Math.Max(run.StartUtf16, 0), (int)Math.Min(End(run), length) })
                .Append(0)
                .Append(length)
                .Distinct()
                .Order(),
        ];
        TextStyle style = content.Style;
        var segments = new List<TextSegment>();
        for (int i = 0; i + 1 < cuts.Length; i++)
        {
            var segment = new TextSegment(
                cuts[i],
                cuts[i + 1],
                style.FontFamily,
                style.Weight,
                style.Style,
                style.SizePt,
                style.Color
            );
            foreach (StyleRun run in runs)
            {
                if (run.StartUtf16 > segment.Start || End(run) < segment.End)
                    continue;
                RunStyleOverrides own = run.Overrides;
                segment = segment with
                {
                    FontFamily = own.FontFamily ?? segment.FontFamily,
                    Weight = own.Weight ?? segment.Weight,
                    Style = own.Style ?? segment.Style,
                    SizePt = own.SizePt ?? segment.SizePt,
                    Color = own.Color ?? segment.Color,
                };
            }

            segments.Add(segment);
        }

        return segments;

        static long End(StyleRun run) => (long)run.StartUtf16 + run.LengthUtf16;
    }
}

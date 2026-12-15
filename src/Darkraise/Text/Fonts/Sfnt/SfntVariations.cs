using Darkraise.Imaging;
using Darkraise.Text.Fonts.Variations;

namespace Darkraise.Text.Fonts.Sfnt;

// The tables that say how a variable face changes along its axes. Each is optional, and a damaged one is left out.
internal sealed class SfntVariations
{
    private readonly FvarTable _axes;
    private readonly AvarTable? _bends;

    private SfntVariations(FvarTable axes, AvarTable? bends)
    {
        _axes = axes;
        _bends = bends;
    }

    public GvarTable? Outlines { get; private init; }

    public MetricsVariations? Horizontal { get; private init; }

    public MetricsVariations? Vertical { get; private init; }

    public MvarTable? Metrics { get; private init; }

    public static SfntVariations Load(SfntDirectory directory, FvarTable axes, LoadContext context, List<FontWarning> warnings)
    {
        AvarTable? bends = Optional(SfntTag.Avar, data => AvarTable.Parse(data), table => table.AxisCount);
        if (bends is { IsPartial: true })
        {
            warnings.Add(new FontWarning("avar", "Only the version 1 part of the version 2 avar table is applied."));
        }

        return new SfntVariations(axes, bends)
        {
            Outlines = Optional(SfntTag.Gvar, data => GvarTable.Parse(data, context.CancellationToken), table => table.AxisCount),
            Horizontal = Optional(SfntTag.Hvar, data => MetricsVariations.Parse(data, isVertical: false, context)),
            Vertical = Optional(SfntTag.Vvar, data => MetricsVariations.Parse(data, isVertical: true, context)),
            Metrics = Optional(SfntTag.Mvar, data => MvarTable.Parse(data, context)),
        };

        // Collection members may share a table and differ in their axes, so the count is checked for each.
        T? Optional<T>(uint tag, Func<ReadOnlyMemory<byte>, T> parse, Func<T, int>? countAxes = null)
            where T : class =>
            SfntDescription.Optional(
                directory,
                tag,
                warnings,
                record =>
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    T table = context.Share(record, () => parse(directory.Data(record)));
                    return countAxes is null || countAxes(table) == axes.Axes.Count
                        ? table
                        : throw new MalformedFileException(
                            $"The {SfntTag.ToText(tag)} table is for {countAxes(table)} axes; the font has {axes.Axes.Count}."
                        );
                }
            );
    }

    public float[] Normalize(ReadOnlySpan<FontVariation> settings)
    {
        float[] location = _axes.Normalize(settings);
        _bends?.Map(location);
        return location;
    }
}

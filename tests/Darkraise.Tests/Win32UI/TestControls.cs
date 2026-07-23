using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Tests.Win32UI;

/// <summary>Leaf control painting a sentinel fill so render tests can find its world-space
/// rect; FixedMeasure keeps re-measures stable after arrange overwrites Width/Height.</summary>
internal sealed class Marker : Control
{
    public static readonly Color DefaultFill = new(1, 2, 3, 255);

    public Color Fill { get; init; } = DefaultFill;
    public Size? FixedMeasure { get; init; }
    public bool ReadOnlyVisual { get; init; }

    protected internal override bool IsReadOnlyVisual => ReadOnlyVisual;

    public override Size MeasureOverride(Size available) => FixedMeasure ?? base.MeasureOverride(available);

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) =>
        ctx.FillRectangle(0, 0, Width, Height, Fill);
}

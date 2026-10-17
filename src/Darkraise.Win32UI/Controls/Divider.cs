namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public class Divider : Control
{
    public Divider()
    {
        UsesBoxModel = true;
    }

    private Orientation _orientation = Orientation.Horizontal;

    public Orientation Orientation
    {
        get => _orientation;
        set
        {
            if (_orientation == value)
                return;
            _orientation = value;
            Invalidate();
            RequestHostLayout(); // measure swaps the stretch/1px axes with the orientation
        }
    }

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        if (Orientation == Orientation.Horizontal)
            ThemeRenderer.DrawDivider(
                ctx,
                contentArea.X,
                contentArea.Y + contentArea.Height / 2f,
                contentArea.X + contentArea.Width,
                contentArea.Y + contentArea.Height / 2f
            );
        else
            ThemeRenderer.DrawDivider(
                ctx,
                contentArea.X + contentArea.Width / 2f,
                contentArea.Y,
                contentArea.X + contentArea.Width / 2f,
                contentArea.Y + contentArea.Height
            );
    }

    public override Size MeasureOverride(Size available)
    {
        // Under an unbounded constraint (e.g. inside a ScrollViewer) stretching would return int.MaxValue
        // and overflow the host's extent accumulation; fall back to a small finite length instead.
        int stretchW = available.Width < int.MaxValue / 2 ? available.Width : 24;
        int stretchH = available.Height < int.MaxValue / 2 ? available.Height : 24;
        var insets = InflateByBoxInsets(Size.Empty);
        return Orientation == Orientation.Horizontal
            ? new Size(HasExplicitWidth ? AuthoredWidth : stretchW, HasExplicitHeight ? AuthoredHeight : 1 + insets.Height)
            : new Size(HasExplicitWidth ? AuthoredWidth : 1 + insets.Width, HasExplicitHeight ? AuthoredHeight : stretchH);
    }
}

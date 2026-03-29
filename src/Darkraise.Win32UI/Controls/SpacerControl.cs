namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public class SpacerControl : Control
{
    private readonly int _size;

    public SpacerControl(int size = 0)
    {
        _size = size;
        UsesBoxModel = true;
    }

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaint(PaintEventArgs e) { }

    public override Size MeasureOverride(Size available) =>
        _size > 0 ? new Size(_size, _size) : Size.Empty;
}

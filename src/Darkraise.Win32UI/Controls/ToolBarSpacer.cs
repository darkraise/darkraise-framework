namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A flexible, zero-size spacer that <see cref="Darkraise.Win32UI.Layout.ToolBarLayout"/> grows to absorb the
/// remaining main-axis space, pushing the items after it to the far end of the <see cref="ToolBar"/>. For a
/// fixed gap use <see cref="SpacerControl"/> instead.
/// </summary>
internal sealed class ToolBarSpacer : Control
{
    public ToolBarSpacer()
    {
        UsesBoxModel = true;
    }

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaint(PaintEventArgs e) { }

    // Contributes no intrinsic size; the layout assigns it the leftover main-axis extent.
    public override Size MeasureOverride(Size available) => Size.Empty;
}

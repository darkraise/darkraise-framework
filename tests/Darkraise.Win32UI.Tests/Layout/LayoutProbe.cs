namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>A fixed-size child that records the space its layout offered it and the rectangle it was arranged into.</summary>
internal sealed class LayoutProbe(int desiredWidth, int desiredHeight) : Control
{
    public Size LastAvailable { get; private set; }

    public Rectangle ArrangedBounds { get; private set; }

    public override Size MeasureOverride(Size available)
    {
        LastAvailable = available;
        return new Size(desiredWidth, desiredHeight);
    }

    public override void ArrangeOverride(Rectangle bounds) => ArrangedBounds = bounds;

    protected override string GetWindowClassName() => "LayoutProbe";
}

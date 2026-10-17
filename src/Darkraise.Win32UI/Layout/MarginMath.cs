namespace Darkraise.Win32UI.Layout;

/// <summary>
/// The one margin rule every layout applies: a child is offered the space minus its margin, reserves its size plus its
/// margin, and is arranged into its slot deflated by its margin. Nothing goes below zero, and an unbounded (hug) offer
/// stays unbounded, so a child that tests for one still sees it.
/// </summary>
internal static class MarginMath
{
    public static Size Shrink(Size available, Margin margin) =>
        new(ShrinkAxis(available.Width, margin.Horizontal), ShrinkAxis(available.Height, margin.Vertical));

    public static Size Grow(Size size, Margin margin) =>
        new(Add(size.Width, margin.Horizontal), Add(size.Height, margin.Vertical));

    public static Rectangle Deflate(Rectangle slot, Margin margin) =>
        new(
            slot.X + margin.Left,
            slot.Y + margin.Top,
            Math.Max(slot.Width - margin.Horizontal, 0),
            Math.Max(slot.Height - margin.Vertical, 0)
        );

    public static int Add(int extent, int inset) => (int)Math.Min((long)extent + inset, int.MaxValue);

    private static int ShrinkAxis(int extent, int margin) => extent >= int.MaxValue / 2 ? extent : Math.Max(extent - margin, 0);
}

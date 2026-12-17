namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// <see cref="Button.ShowsChevron"/>: the ▾ a menu button draws, where it sits in each layout, its colour, and
/// the width it adds to the measure.
/// </summary>
[Collection("ThemeManager")]
public sealed class ButtonChevronTests : IDisposable
{
    public ButtonChevronTests() => ThemeManager.Initialize();

    public void Dispose() => ThemeManager.Initialize();

    private static readonly Color IconHue = Color.FromArgb(0x7D, 0x8B, 0xEE);

    private static Size Measure(Button button) => button.Measure(new Size(int.MaxValue, int.MaxValue));

    // A label narrower than its 32 px icon, so the stacked width is set by the icon row, not the label.
    private static Button Stacked(bool chevron) =>
        new()
        {
            Text = "i",
            Icon = IconKind.Undo,
            IconSize = 32f,
            IconPosition = Button.IconPlacement.Above,
            Size = ButtonSize.Sm,
            ShowsChevron = chevron,
        };

    private static Button Inline(bool chevron) =>
        new()
        {
            Text = "Open in",
            Icon = IconKind.ExternalLink,
            ShowsChevron = chevron,
        };

    private static Button IconOnly(bool chevron) => new() { Icon = IconKind.Undo, ShowsChevron = chevron };

    private static void FillSlot(IDrawingContext ctx, float x, float y, float size, Color foreground) =>
        ctx.FillRectangle(x, y, size, size, foreground);

    private static RecordingDrawingContext Render(Button button)
    {
        button.IsVisualNode = true;
        button.Variant = ButtonVariant.Ghost;
        button.CustomIcon = FillSlot;
        button.IconColor = IconHue;
        var size = Measure(button);
        button.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(button, ctx, button.Width, button.Height);
        return ctx;
    }

    private static RecordingDrawingContext.RecordedRect IconSlot(RecordingDrawingContext ctx, Button button) =>
        ctx.Rects.Single(r => r.Op == "FillRectangle" && r.W == button.IconSize && r.H == button.IconSize);

    private static RecordingDrawingContext.RecordedRect Chevron(RecordingDrawingContext ctx) =>
        ctx.Rects.Single(r => r.Op == "FillPath");

    [Fact]
    public void Default_IsOff_AndPaintsNoChevron()
    {
        var button = Inline(chevron: false);

        Assert.False(new Button().ShowsChevron);
        Assert.DoesNotContain(Render(button).Rects, r => r.Op == "FillPath");
    }

    [Fact]
    public void IconOnly_WithChevron_IsWiderThanTall()
    {
        var plain = Measure(IconOnly(chevron: false));
        var withChevron = Measure(IconOnly(chevron: true));

        Assert.Equal(plain.Width, plain.Height);
        Assert.Equal(plain.Height, withChevron.Height);
        Assert.True(withChevron.Width > withChevron.Height, $"{withChevron.Width} x {withChevron.Height}");
    }

    [Fact]
    public void EveryLayout_GrowsByTheSameChevronWidth_AndKeepsItsHeight()
    {
        var stacked = (Measure(Stacked(false)), Measure(Stacked(true)));
        var inline = (Measure(Inline(false)), Measure(Inline(true)));
        var iconOnly = (Measure(IconOnly(false)), Measure(IconOnly(true)));

        int chevron = iconOnly.Item2.Width - iconOnly.Item1.Width;
        Assert.True(chevron > 0);
        Assert.Equal(chevron, stacked.Item2.Width - stacked.Item1.Width);
        Assert.Equal(chevron, inline.Item2.Width - inline.Item1.Width);
        Assert.Equal(stacked.Item1.Height, stacked.Item2.Height);
        Assert.Equal(inline.Item1.Height, inline.Item2.Height);
    }

    [Fact]
    public void ShowsChevron_RequestsAHostLayout()
    {
        var host = new LayoutCountingHost { IsVisualNode = false };
        var button = new Button { Text = "Branch" };
        host.Add(button);
        button.IsVisualNode = true;
        int before = host.Layouts;

        button.ShowsChevron = true;

        Assert.True(host.Layouts > before);
    }

    [Fact]
    public void IconAbove_PaintsTheChevronRightOfTheIcon_CentredOnIt()
    {
        var button = Stacked(chevron: true);
        var ctx = Render(button);

        var icon = IconSlot(ctx, button);
        var chevron = Chevron(ctx);
        Assert.True(chevron.X >= icon.X + icon.W, $"chevron at {chevron.X}, icon ends at {icon.X + icon.W}");
        Assert.True(chevron.X + chevron.W <= button.Width);
        Assert.Equal(icon.Y + (icon.H / 2f), chevron.Y + (chevron.H / 2f), 1);
        Assert.True(chevron.Y + chevron.H < ctx.Texts.Single().Y, "the chevron sits on the icon's row, above the label");
    }

    [Fact]
    public void Inline_PaintsTheChevronAfterTheLabel()
    {
        var button = Inline(chevron: true);
        var ctx = Render(button);

        var text = ctx.Texts.Single();
        var chevron = Chevron(ctx);
        Assert.True(IconSlot(ctx, button).X < text.X);
        // The recorded text box is the measured width plus one pixel.
        Assert.True(chevron.X >= text.X + text.W - 1f, $"chevron at {chevron.X}, label ends at {text.X + text.W - 1f}");
        Assert.True(chevron.X + chevron.W <= button.Width);
        Assert.Equal(button.Height / 2f, chevron.Y + (chevron.H / 2f), 1);
    }

    [Fact]
    public void IconOnly_PaintsTheChevronRightOfTheIcon()
    {
        var button = IconOnly(chevron: true);
        var ctx = Render(button);

        var icon = IconSlot(ctx, button);
        var chevron = Chevron(ctx);
        Assert.True(chevron.X >= icon.X + icon.W);
        Assert.True(chevron.X + chevron.W <= button.Width);
        Assert.Equal(icon.Y + (icon.H / 2f), chevron.Y + (chevron.H / 2f), 1);
    }

    [Fact]
    public void Chevron_TakesTheIconsColour_NotTheLabels()
    {
        var button = Inline(chevron: true);
        var ctx = Render(button);

        Assert.Equal(IconSlot(ctx, button).Color, Chevron(ctx).Color);
        Assert.Equal(IconHue, Chevron(ctx).Color);
        Assert.NotEqual(ctx.Texts.Single().Color, Chevron(ctx).Color);
    }

    private sealed class LayoutCountingHost : Panel
    {
        public int Layouts { get; private set; }

        public override void PerformLayout() => Layouts++;
    }
}

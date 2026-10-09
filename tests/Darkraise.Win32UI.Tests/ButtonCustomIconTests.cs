namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ButtonCustomIconTests
{
    public ButtonCustomIconTests() => ThemeManager.Initialize();

    private static void Arrange(Button button)
    {
        button.IsVisualNode = true;
        var size = button.Measure(new Size(2000, 2000));
        button.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
    }

    private static RecordingDrawingContext Render(Button button)
    {
        Arrange(button);
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(button, ctx, button.Width, button.Height);
        return ctx;
    }

    private static void FillSlot(IDrawingContext ctx, float x, float y, float size, Color foreground) =>
        ctx.FillRectangle(x, y, size, size, foreground);

    [Fact]
    public void CustomIcon_PaintsThroughTheDelegate_NotTheLucideStroke()
    {
        var button = new Button { Text = "Add", CustomIcon = FillSlot };

        var ctx = Render(button);

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath");
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.W == button.IconSize && r.H == button.IconSize);
    }

    [Fact]
    public void CustomIcon_ReceivesTheIconSlotAndForeground()
    {
        float seenX = -1f,
            seenY = -1f,
            seenSize = 0f;
        Color seen = default;
        var button = new Button
        {
            Text = "Add",
            CustomIcon = (ctx, x, y, size, foreground) =>
            {
                seenX = x;
                seenY = y;
                seenSize = size;
                seen = foreground;
            },
        };

        var recorder = Render(button);

        // Pin the layout contract, not the metrics. An absolute x here would encode the machine's
        // installed font: MeasureOverride sizes the button through DirectWrite while the paint path
        // measures the text again through the drawing context, which is a stub under test.
        var text = recorder.Texts.Single(t => t.Text == "Add");
        Assert.Equal(seenX + button.IconSize + ThemeManager.Current.SpacingSm, text.X, 2);
        Assert.Equal(button.Height / 2f, seenY + (button.IconSize / 2f), 1);
        Assert.Equal(button.IconSize, seenSize);
        Assert.NotEqual(default(Color), seen);
    }

    [Fact]
    public void CustomIcon_WinsOverIcon()
    {
        var button = new Button
        {
            Text = "Add",
            Icon = IconKind.Plus,
            CustomIcon = FillSlot,
        };

        var ctx = Render(button);

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath");
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.W == button.IconSize && r.H == button.IconSize);
    }

    [Fact]
    public void CustomIcon_ReservesTheSameWidthAsALucideIcon()
    {
        var textOnly = new Button { Text = "Continue" }
            .MeasureOverride(new Size(400, 400))
            .Width;
        var lucide = new Button { Text = "Continue", Icon = IconKind.Plus }
            .MeasureOverride(new Size(400, 400))
            .Width;
        var custom = new Button { Text = "Continue", CustomIcon = FillSlot }
            .MeasureOverride(new Size(400, 400))
            .Width;

        Assert.Equal(lucide, custom);
        Assert.True(custom > textOnly, $"{custom} !> {textOnly}");
    }

    [Fact]
    public void CustomIcon_Alone_MeasuresSquareLikeAnIconOnlyButton()
    {
        var measured = new Button { CustomIcon = FillSlot }.MeasureOverride(new Size(400, 400));

        Assert.Equal(ThemeManager.Current.Cell, measured.Height);
        Assert.Equal(measured.Height, measured.Width);
    }

    [Fact]
    public void CustomIcon_ChangesTheMeasuredWidthBothWays()
    {
        var button = new Button { Text = "Add" };
        var before = button.MeasureOverride(new Size(400, 400)).Width;

        button.CustomIcon = FillSlot;
        var after = button.MeasureOverride(new Size(400, 400)).Width;

        Assert.True(after > before, $"{after} !> {before}");
        button.CustomIcon = null;
        Assert.Equal(before, button.MeasureOverride(new Size(400, 400)).Width);
    }

    [Fact]
    public void IconColor_OverridesTheForegroundHandedToACustomPainter()
    {
        Color seen = default;
        var accent = Color.FromArgb(0x7D, 0x8B, 0xEE);
        var button = new Button
        {
            Text = "If",
            IconColor = accent,
            CustomIcon = (ctx, x, y, size, foreground) =>
            {
                seen = foreground;
                FillSlot(ctx, x, y, size, foreground);
            },
        };

        Render(button);

        Assert.Equal(accent, seen);
    }

    [Fact]
    public void IconColor_AlsoColoursALucideGlyph()
    {
        var accent = Color.FromArgb(0x9D, 0xC5, 0x3F);
        var button = new Button { Icon = IconKind.Plus, IconColor = accent };

        var ctx = Render(button);

        // The glyph is stroked, so the override has to reach the stroke colour and not only the
        // custom-painter path — a caller colouring an icon means the icon, whichever draws it.
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath" && r.Color == accent);
    }

    [Fact]
    public void IconColor_LeavesTheLabelOnTheVariantsOwnForeground()
    {
        var accent = Color.FromArgb(0xE0, 0x74, 0x8C);
        var coloured = new Button
        {
            Text = "Var",
            Icon = IconKind.Plus,
            IconColor = accent,
        };
        var plain = new Button { Text = "Var", Icon = IconKind.Plus };

        var colouredText = Render(coloured).Texts.Single();
        var plainText = Render(plain).Texts.Single();

        // Only the glyph takes the hue. A label dragged onto an arbitrary colour would leave the
        // variant's contrast ladder, which is the thing the ladder exists to guarantee.
        Assert.Equal(plainText.Color, colouredText.Color);
        Assert.NotEqual(accent, colouredText.Color);
    }
}

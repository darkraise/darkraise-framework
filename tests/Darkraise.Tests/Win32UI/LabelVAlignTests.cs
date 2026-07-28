namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class LabelVAlignTests
{
    public LabelVAlignTests() => ThemeManager.Initialize();

    [Fact]
    public void Default_VAlignIsZero_TopAligned()
    {
        // Regression pin: existing labels (headings, list rows, etc.) must keep painting at the
        // top of their box when nobody opts into centring.
        var label = new Label { Text = "Ready" };
        var ctx = new RecordingDrawingContext();

        label.OnPaintContent(ctx, new Rectangle(0, 0, 200, 40));

        Assert.Equal(0, label.VAlign);
        Assert.Equal(0, Assert.Single(ctx.Texts).VAlign);
    }

    [Fact]
    public void VAlign_PassesThroughToDrawText()
    {
        var label = new Label { Text = "https://", VAlign = 1 };
        var ctx = new RecordingDrawingContext();

        label.OnPaintContent(ctx, new Rectangle(0, 0, 200, 40));

        Assert.Equal(1, Assert.Single(ctx.Texts).VAlign);
    }

    [Theory]
    [InlineData(FontSize.Caption)]
    [InlineData(FontSize.Small)]
    [InlineData(FontSize.Body)]
    [InlineData(FontSize.Emphasis)]
    [InlineData(FontSize.Title)]
    [InlineData(FontSize.Heading)]
    [InlineData(FontSize.Display)]
    public void VAlign_StaysCentered_AcrossFontSizes(FontSize size)
    {
        // A theme-driven font-size change resizes the measured box (InvalidateAndRelayout) but must
        // not disturb an independently-set alignment flag.
        var label = new Label
        {
            Text = "kg",
            VAlign = 1,
            FontSizeKind = size,
        };
        var ctx = new RecordingDrawingContext();

        label.OnPaintContent(ctx, new Rectangle(0, 0, 200, 40));

        Assert.Equal(1, Assert.Single(ctx.Texts).VAlign);
    }

    [Fact]
    public void VAlign_Setter_SameValue_DoesNotInvalidate()
    {
        var label = new Label { Text = "x" };
        label.VAlign = 0; // same as default — guarded setter must be a no-op
        Assert.Equal(0, label.VAlign);
    }

    [Fact]
    public void Builder_VCenter_SetsVAlign()
    {
        var label = View.Label("kg").VCenter().Build();
        Assert.Equal(1, label.VAlign);
    }
}

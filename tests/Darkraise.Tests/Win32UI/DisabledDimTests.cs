namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// G3: disabled collapses to a single mechanism — the renderer's opacity layer at
/// <see cref="ThemeTokens.DisabledOpacity"/>, wrapping border + fills + content. Per-control disabled
/// recolor branches are gone; a disabled control paints its NORMAL state colors, dimmed.
/// </summary>
[Collection("ThemeManager")]
public class DisabledDimTests
{
    public DisabledDimTests() => ThemeManager.Initialize();

    [Fact]
    public void DisabledNode_PushesOpacityAtDisabledOpacityToken()
    {
        var marker = new Marker
        {
            Width = 40,
            Height = 20,
            IsVisualNode = true,
            Enabled = false,
        };

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(marker, ctx, 40, 20);

        Assert.Contains(ctx.OpacityPushes, o => MathF.Abs(o - ThemeManager.Current.DisabledOpacity) < 0.001f);
    }

    [Fact]
    public void EnabledNode_PushesNoOpacity()
    {
        var marker = new Marker
        {
            Width = 40,
            Height = 20,
            IsVisualNode = true,
        };

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(marker, ctx, 40, 20);

        Assert.DoesNotContain(ctx.OpacityPushes, o => o < 0.999f);
    }

    [Fact]
    public void DisabledButton_PaintsSameVariantColors_AsEnabled()
    {
        var enabled = new Button
        {
            Text = "Save",
            Variant = ButtonVariant.Primary,
            Width = 100,
            Height = 32,
            IsVisualNode = true,
        };
        var enabledCtx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(enabled, enabledCtx, 100, 32);

        var disabled = new Button
        {
            Text = "Save",
            Variant = ButtonVariant.Primary,
            Width = 100,
            Height = 32,
            IsVisualNode = true,
            Enabled = false,
        };
        var disabledCtx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(disabled, disabledCtx, 100, 32);

        var enabledFill = Assert.Single(enabledCtx.Rects, r => r.Op == "FillRoundedRect");
        var disabledFill = Assert.Single(disabledCtx.Rects, r => r.Op == "FillRoundedRect");

        Assert.Equal(ThemeManager.Current.Primary.Base, enabledFill.Color);
        Assert.Equal(enabledFill.Color, disabledFill.Color); // same variant color, no gray swap
        Assert.Contains(disabledCtx.OpacityPushes, o => MathF.Abs(o - ThemeManager.Current.DisabledOpacity) < 0.001f);
    }

    [Fact]
    public void DisabledOnToggleSwitch_PaintsPrimaryTrack_UnderTheDim()
    {
        // A-23: a disabled ON switch must keep its accent track color — the renderer dim
        // is the only thing that changes it, not a gray-track recolor branch.
        var toggle = new ToggleSwitch
        {
            IsOn = true,
            Enabled = false,
            Width = 44,
            Height = 24,
            IsVisualNode = true,
        };

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(toggle, ctx, 44, 24);

        var track = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect");
        Assert.Equal(ThemeManager.Current.Primary.Base, track.Color);
        Assert.Contains(ctx.OpacityPushes, o => MathF.Abs(o - ThemeManager.Current.DisabledOpacity) < 0.001f);
    }
}

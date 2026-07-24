namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// G3: disabled collapses to a single mechanism — the renderer's opacity layer at
/// <see cref="ThemeTokens.DisabledOpacity"/>, wrapping border + fills + content. Per-control disabled
/// recolor branches are gone; a disabled control paints its NORMAL state colors, dimmed. The same single
/// opacity layer serves the read-only visual state at <see cref="ThemeTokens.ReadOnlyOpacity"/> — one
/// mechanism, two constants — gated on <see cref="Control.IsReadOnlyVisual"/> while <c>Enabled</c> stays true.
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
    public void ReadOnlyVisualNode_PushesOpacityAtReadOnlyOpacityToken()
    {
        // T-2.2: a read-only-visual control dims through the SAME opacity layer as disabled, but at the
        // lighter ReadOnlyOpacity constant. Enabled stays true — focus/hit-testing are unaffected.
        var marker = new Marker
        {
            Width = 40,
            Height = 20,
            IsVisualNode = true,
            ReadOnlyVisual = true,
        };

        Assert.True(marker.Enabled);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(marker, ctx, 40, 20);

        Assert.Contains(ctx.OpacityPushes, o => MathF.Abs(o - ThemeManager.Current.ReadOnlyOpacity) < 0.001f);
        Assert.DoesNotContain(ctx.OpacityPushes, o => MathF.Abs(o - ThemeManager.Current.DisabledOpacity) < 0.001f);
    }

    [Fact]
    public void DisabledWins_OverReadOnlyVisual_NoStacking()
    {
        // Precedence: if a control were somehow both disabled and read-only-visual, disabled wins (else if).
        // The two dims must NOT multiply (0.45 * 0.72 = 0.324) — only the DisabledOpacity layer is pushed.
        var marker = new Marker
        {
            Width = 40,
            Height = 20,
            IsVisualNode = true,
            Enabled = false,
            ReadOnlyVisual = true,
        };

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(marker, ctx, 40, 20);

        Assert.Contains(ctx.OpacityPushes, o => MathF.Abs(o - ThemeManager.Current.DisabledOpacity) < 0.001f);
        Assert.DoesNotContain(ctx.OpacityPushes, o => MathF.Abs(o - ThemeManager.Current.ReadOnlyOpacity) < 0.001f);
        var stacked = ThemeManager.Current.DisabledOpacity * ThemeManager.Current.ReadOnlyOpacity;
        Assert.DoesNotContain(ctx.OpacityPushes, o => MathF.Abs(o - stacked) < 0.001f);
    }

    [Fact]
    public void PlainNode_WithoutReadOnlyVisual_PushesNoOpacity()
    {
        // Default IsReadOnlyVisual => false: nothing changes for an ordinary control.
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

    [Fact]
    public void ReadOnlyCheckBox_PushesReadOnlyOpacity_NotDisabledOpacity()
    {
        // T-5.1: exercises the real control (not the synthetic Marker above) through the same
        // single-mechanism pipe — CheckBox.IsReadOnlyVisual feeds the renderer's opacity layer at
        // ReadOnlyOpacity, never DisabledOpacity, and Enabled stays true throughout.
        var cb = new CheckBox
        {
            Text = "Enable sync",
            IsChecked = true,
            IsReadOnly = true,
            Width = 160,
            Height = 24,
            IsVisualNode = true,
        };

        Assert.True(cb.Enabled);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cb, ctx, 160, 24);

        Assert.Contains(ctx.OpacityPushes, o => MathF.Abs(o - ThemeManager.Current.ReadOnlyOpacity) < 0.001f);
        Assert.DoesNotContain(ctx.OpacityPushes, o => MathF.Abs(o - ThemeManager.Current.DisabledOpacity) < 0.001f);
    }

    [Fact]
    public void DisabledButton_UnderRouterHover_StaysRestColors_AndNeverHovers()
    {
        // Task 2.8 deleted the per-control !Enabled recolor branches, which had silently
        // doubled as hover suppression. InputRouter must now withhold IsHovered from a
        // disabled control itself, or a mouse-move over it would paint Primary.Hover
        // under the dim instead of the REST Primary.Base (G3 violation).
        var window = new Window { Width = 200, Height = 100 };
        var button = new Button
        {
            Text = "Save",
            Variant = ButtonVariant.Primary,
            Width = 100,
            Height = 32,
            Enabled = false,
        };
        window.Add(button);
        button.IsVisualNode = true;
        button.ArrangeOverride(new Rectangle(0, 0, 100, 32));

        var router = new InputRouter(window);
        router.HandleMouseMove(50, 16); // inside the disabled button's bounds

        Assert.False(button.IsHovered);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(button, ctx, 100, 32);

        var fill = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect");
        Assert.Equal(ThemeManager.Current.Primary.Base, fill.Color); // rest color, not Primary.Hover
        Assert.Contains(ctx.OpacityPushes, o => MathF.Abs(o - ThemeManager.Current.DisabledOpacity) < 0.001f);
    }
}

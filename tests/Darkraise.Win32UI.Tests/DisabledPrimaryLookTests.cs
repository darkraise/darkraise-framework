using System.Collections;
using System.Reflection;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// The <see cref="DisabledPrimaryLook"/> axis: Neutral gives a disabled Primary button a grey face at full opacity and
/// changes nothing else; Dimmed, the default, keeps the one disabled dim. The axis flows through configuration, state
/// and capture like the other axes.
/// </summary>
[Collection("ThemeManager")]
public sealed class DisabledPrimaryLookTests : IDisposable
{
    public DisabledPrimaryLookTests() => ThemeManager.Initialize();

    public void Dispose() => ThemeManager.Initialize();

    private static Button Disabled(ButtonVariant variant = ButtonVariant.Primary) =>
        new()
        {
            Text = "Continue",
            Variant = variant,
            Width = 100,
            Height = 32,
            IsVisualNode = true,
            Enabled = false,
        };

    private static RecordingDrawingContext Render(Control control)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(control, ctx, control.Width, control.Height);
        return ctx;
    }

    private static bool Dims(RecordingDrawingContext ctx) =>
        ctx.OpacityPushes.Any(o => MathF.Abs(o - ThemeTokens.DisabledOpacity) < 0.001f);

    private static void AssertNeutral(Button button)
    {
        var tokens = ThemeManager.Current;
        var ctx = Render(button);
        Assert.Equal(tokens.Surface2, button.CurrentBoxStyle.Background);
        Assert.Equal(tokens.BorderHover, button.CurrentBoxStyle.BorderColor);
        Assert.Equal(1f, button.CurrentBoxStyle.BorderWidth);
        Assert.All(ctx.Texts, t => Assert.Equal(tokens.ForegroundMuted, t.Color));
        Assert.DoesNotContain(ctx.OpacityPushes, o => o < 0.999f);
    }

    // ── The look ──

    [Fact]
    public void Default_IsDimmed_AndKeepsTheAccentFillUnderTheDim()
    {
        var button = Disabled();

        var ctx = Render(button);

        Assert.Equal(DisabledPrimaryLook.Dimmed, ThemeManager.Current.DisabledPrimaryLook);
        Assert.Equal(ThemeManager.Current.Primary.Base, button.CurrentBoxStyle.Background);
        Assert.Null(button.CurrentBoxStyle.BorderColor);
        Assert.True(Dims(ctx));
    }

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void Neutral_PaintsAGreyFaceAtFullOpacity(AppTheme theme)
    {
        ThemeManager.Initialize(theme, disabledPrimaryLook: DisabledPrimaryLook.Neutral);
        var button = Disabled();

        AssertNeutral(button);

        Assert.Single(Render(button).Texts, t => t.Text == "Continue");
    }

    [Fact]
    public void Neutral_FollowsEnabled()
    {
        ThemeManager.SetDisabledPrimaryLook(DisabledPrimaryLook.Neutral);
        var button = Disabled();
        AssertNeutral(button);

        button.Enabled = true;

        Assert.Equal(ThemeManager.Current.Primary.Base, button.CurrentBoxStyle.Background);
        Assert.Null(button.CurrentBoxStyle.BorderColor);

        button.Enabled = false;

        AssertNeutral(button);
    }

    [Fact]
    public void Neutral_TakesNoHoverOrPressFill_NoHand_AndNoColourOverrides()
    {
        ThemeManager.SetDisabledPrimaryLook(DisabledPrimaryLook.Neutral);
        var button = Disabled();
        button.TextColor = ThemeColor.Destructive;
        Assert.Equal(CursorType.Arrow, button.HoverCursor);

        button.IsHovered = true;
        AssertNeutral(button);
        button.IsPressed = true;
        AssertNeutral(button);

        button.Enabled = true;
        Assert.Equal(CursorType.Hand, button.HoverCursor);
    }

    [Fact]
    public void Neutral_IconOnly_PaintsTheGlyphMuted()
    {
        ThemeManager.SetDisabledPrimaryLook(DisabledPrimaryLook.Neutral);
        Color? painted = null;
        var button = Disabled();
        button.Text = "";
        button.IconColor = ThemeManager.Current.Destructive.Base;
        button.CustomIcon = (_, _, _, _, color) => painted = color;

        AssertNeutral(button);

        Assert.Equal(ThemeManager.Current.ForegroundMuted, painted);
    }

    [Fact]
    public void Neutral_LeavesABusyButtonAlone()
    {
        ThemeManager.SetDisabledPrimaryLook(DisabledPrimaryLook.Neutral);
        var button = Disabled();
        button.Enabled = true;
        button.IsBusy = true;

        var ctx = Render(button);

        Assert.Equal(ThemeManager.Current.Primary.Base, button.CurrentBoxStyle.Background);
        Assert.DoesNotContain(ctx.OpacityPushes, o => o < 0.999f);
    }

    [Theory]
    [InlineData(ButtonVariant.Secondary)]
    [InlineData(ButtonVariant.Destructive)]
    [InlineData(ButtonVariant.Warning)]
    [InlineData(ButtonVariant.Ghost)]
    [InlineData(ButtonVariant.Outline)]
    public void Neutral_LeavesEveryOtherVariantDimmed(ButtonVariant variant)
    {
        var dimmed = Disabled(variant).CurrentBoxStyle;
        ThemeManager.SetDisabledPrimaryLook(DisabledPrimaryLook.Neutral);
        var button = Disabled(variant);

        Assert.Equal(dimmed, button.CurrentBoxStyle);
        Assert.True(Dims(Render(button)));
    }

    [Fact]
    public void Neutral_KeepsTheDimOnCustomColours()
    {
        ThemeManager.SetDisabledPrimaryLook(DisabledPrimaryLook.Neutral);
        var button = Disabled();
        button.CustomColors = ThemeManager.Current.Success;

        Assert.True(Dims(Render(button)));
        Assert.Equal(ThemeManager.Current.Success.Base, button.CurrentBoxStyle.Background);
    }

    [Fact]
    public void Neutral_StillDimsWithADisabledParent()
    {
        ThemeManager.SetDisabledPrimaryLook(DisabledPrimaryLook.Neutral);
        var panel = new Panel
        {
            Width = 200,
            Height = 60,
            IsVisualNode = true,
            Enabled = false,
        };
        var button = Disabled();
        panel.Add(button);
        button.ArrangeOverride(new Rectangle(0, 0, 100, 32));

        var ctx = Render(panel);

        Assert.Single(ctx.OpacityPushes, o => o < 0.999f); // the panel's dim, and no second one for the button
        Assert.True(Dims(ctx));
    }

    [Fact]
    public void Neutral_StaysOutOfTheTabOrder()
    {
        ThemeManager.SetDisabledPrimaryLook(DisabledPrimaryLook.Neutral);
        var panel = new Panel { IsVisualNode = true };
        var button = Disabled();
        panel.Add(button);

        Assert.DoesNotContain(button, FocusManager.GetFocusableControls(panel));
    }

    // ── Button group ──

    private static (RecordingDrawingContext Ctx, Button[] Segments) RenderGroup(bool leftEnabled, bool rightEnabled)
    {
        Button[] segments =
        [
            new()
            {
                Text = "One",
                Variant = ButtonVariant.Primary,
                Enabled = leftEnabled,
            },
            new()
            {
                Text = "Two",
                Variant = ButtonVariant.Primary,
                Enabled = rightEnabled,
            },
        ];
        var group = new ButtonGroup { IsVisualNode = true };
        foreach (var segment in segments)
            group.Add(segment);
        var size = group.Measure(new Size(2000, 2000));
        group.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
        return (Render(group), segments);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Neutral_GroupSegment_DividesWithItsOwnUndimmedOutline(bool leftEnabled, bool rightEnabled)
    {
        ThemeManager.SetDisabledPrimaryLook(DisabledPrimaryLook.Neutral);

        var (ctx, segments) = RenderGroup(leftEnabled, rightEnabled);

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawLine"); // no painted seam on top of the outline
        Assert.DoesNotContain(ctx.OpacityPushes, o => o < 0.999f);
        Assert.All(segments.Where(s => !s.Enabled), AssertNeutral);
    }

    [Fact]
    public void Dimmed_GroupSegment_KeepsTheDimmedHairline()
    {
        var (ctx, _) = RenderGroup(leftEnabled: true, rightEnabled: false);

        var seam = Assert.Single(ctx.Rects, r => r.Op == "DrawLine");
        Assert.Equal(ThemeManager.Current.Primary.Foreground.WithAlpha((byte)(64 * ThemeTokens.DisabledOpacity)), seam.Color);
    }

    // ── The axis ──

    [Fact]
    public void Neutral_ChangesNoOtherToken()
    {
        var dimmed = ThemeManager.Current;

        ThemeManager.SetDisabledPrimaryLook(DisabledPrimaryLook.Neutral);

        foreach (var property in typeof(ThemeTokens).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.Name == nameof(ThemeTokens.DisabledPrimaryLook))
                continue;
            Assert.True(Same(property.GetValue(dimmed), property.GetValue(ThemeManager.Current)), $"{property.Name} differs");
        }
    }

    [Fact]
    public void SetDisabledPrimaryLook_RaisesTokensChangedAndBumpsGeneration()
    {
        int raised = 0;
        int before = ThemeManager.Generation;
        void Handler() => raised++;
        ThemeManager.TokensChanged += Handler;
        try
        {
            ThemeManager.SetDisabledPrimaryLook(DisabledPrimaryLook.Neutral);
        }
        finally
        {
            ThemeManager.TokensChanged -= Handler;
        }

        Assert.Equal(1, raised);
        Assert.True(ThemeManager.Generation > before);
    }

    [Fact]
    public void CaptureAndApply_RoundTripTheLook()
    {
        ThemeManager.SetDisabledPrimaryLook(DisabledPrimaryLook.Neutral);
        var saved = ThemeManager.CaptureState();
        ThemeManager.Initialize();
        Assert.Equal(DisabledPrimaryLook.Dimmed, ThemeManager.DisabledPrimaryLook);

        ThemeManager.Apply(saved, notify: false);

        Assert.Equal(DisabledPrimaryLook.Neutral, ThemeManager.DisabledPrimaryLook);
        Assert.Equal(DisabledPrimaryLook.Neutral, ThemeManager.Current.DisabledPrimaryLook);
    }

    [Fact]
    public void ConfigurationAndState_CarryTheLook()
    {
        var config = new ApplicationConfiguration { DisabledPrimaryLook = DisabledPrimaryLook.Neutral };
        Assert.Equal(DisabledPrimaryLook.Dimmed, new ApplicationConfiguration().DisabledPrimaryLook);

        var state = new ThemeState();
        Assert.Equal(DisabledPrimaryLook.Dimmed, state.DisabledPrimaryLook);
        state.CopyFrom(ThemeState.FromConfiguration(config));
        Assert.Equal(DisabledPrimaryLook.Neutral, state.DisabledPrimaryLook);

        ThemeBootstrap.InitializeFromConfiguration(config);
        Assert.Equal(DisabledPrimaryLook.Neutral, ThemeManager.DisabledPrimaryLook);
    }

    private static bool Same(object? a, object? b) =>
        (a, b) switch
        {
            (ReadOnlyMemory<BoxShadow> x, ReadOnlyMemory<BoxShadow> y) => x.Span.SequenceEqual(y.Span),
            (IEnumerable x, IEnumerable y) when a is not string => x.Cast<object>().SequenceEqual(y.Cast<object>()),
            _ => Equals(a, b),
        };
}

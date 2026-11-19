namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>selection.md: a ring around the indicator only, at least 3:1 against what is behind it (rows 13, 15-17).</summary>
[Collection("ThemeManager")]
public class FocusRingContrastTests
{
    public FocusRingContrastTests() => ThemeManager.Initialize();

    public static TheoryData<AppTheme> Themes => new() { AppTheme.Light, AppTheme.Dark };

    static RecordingDrawingContext Render(Control control)
    {
        var host = new Panel();
        host.Add(control);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 240, 60));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(host, ctx, 240, 60);
        return ctx;
    }

    static double Contrast(Color a, Color b) =>
        ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(a), ColorHelper.GetLuminance(b));

    static Color Halo(ColorSet set) => set.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha));

    [Theory, MemberData(nameof(Themes))]
    public void CheckBoxRing_StillRingsTheIndicatorOnly(AppTheme mode)
    {
        ThemeManager.Initialize(mode);
        var box = new CheckBox { Text = "A long label for the ring" };
        box.IsFocusVisible = true;
        var ctx = Render(box);
        var ring = Assert.Single(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color.Equals(ThemeManager.Current.BorderFocus));
        Assert.True(ring.W <= box.IndicatorSize + 4);
    }

    [Theory, MemberData(nameof(Themes))]
    public void RadioButtonRing_IsACircleAroundTheIndicatorOnly(AppTheme mode)
    {
        ThemeManager.Initialize(mode);
        var radio = new RadioButton { Text = "A long label for the ring" };
        radio.IsFocusVisible = true;
        var ctx = Render(radio);
        Assert.Null(radio.CurrentBoxStyle.FocusRing);
        var ring = Assert.Single(ctx.Rects, r => r.Op == "DrawEllipse" && r.Color.Equals(ThemeManager.Current.BorderFocus));
        Assert.True(ring.W <= radio.IndicatorSize + 4);
    }

    [Theory, MemberData(nameof(Themes))]
    public void SelectedRadioButton_HasARingAtLeast3To1AgainstItsDisc(AppTheme mode)
    {
        ThemeManager.Initialize(mode);
        var t = ThemeManager.Current;
        var radio = new RadioButton { Text = "On", IsSelected = true };
        radio.IsFocusVisible = true;
        var ctx = Render(radio);
        Assert.Contains(
            ctx.Rects,
            r => r.Op == "DrawEllipse" && !r.Color.Equals(Halo(t.Primary)) && Contrast(r.Color, t.Primary.Base) >= 3.0
        );
    }

    [Theory, MemberData(nameof(Themes))]
    public void PrimaryButton_HasARingAtLeast3To1AgainstItsFill(AppTheme mode)
    {
        ThemeManager.Initialize(mode);
        var t = ThemeManager.Current;
        var button = new Button { Text = "Save", Variant = ButtonVariant.Primary };
        button.IsFocusVisible = true;
        var ctx = Render(button);
        Assert.Contains(
            ctx.Rects,
            r =>
                r.Op is "DrawRoundedRect" or "DrawRect"
                && !r.Color.Equals(Halo(t.Primary))
                && Contrast(r.Color, t.Primary.Base) >= 3.0
        );
    }

    public static TheoryData<AppTheme, ButtonVariant> FilledVerbs =>
        new()
        {
            { AppTheme.Light, ButtonVariant.Destructive },
            { AppTheme.Dark, ButtonVariant.Destructive },
            { AppTheme.Light, ButtonVariant.Warning },
            { AppTheme.Dark, ButtonVariant.Warning },
        };

    // A filled Destructive or Warning button rings in its own fill colour, so like Primary it needs an on-colour ring.
    [Theory, MemberData(nameof(FilledVerbs))]
    public void FilledVerbButton_HasARingAtLeast3To1AgainstItsFill(AppTheme mode, ButtonVariant variant)
    {
        ThemeManager.Initialize(mode);
        var t = ThemeManager.Current;
        var set = variant == ButtonVariant.Destructive ? t.Destructive : t.Warning;
        var button = new Button { Text = "Delete", Variant = variant };
        button.IsFocusVisible = true;
        var ctx = Render(button);
        Assert.Contains(
            ctx.Rects,
            r => r.Op is "DrawRoundedRect" or "DrawRect" && !r.Color.Equals(Halo(set)) && Contrast(r.Color, set.Base) >= 3.0
        );
    }

    [Theory, MemberData(nameof(Themes))]
    public void CheckedInvalidCheckBox_DrawsItsDangerStrokeOutsideTheFill(AppTheme mode)
    {
        ThemeManager.Initialize(mode);
        var t = ThemeManager.Current;
        var box = new CheckBox
        {
            Text = "Agree",
            IsChecked = true,
            HasError = true,
        };
        var ctx = Render(box);
        var fill = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.W == box.IndicatorSize);
        var stroke = Assert.Single(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color.Equals(t.Destructive.Base));
        Assert.True(stroke.X < fill.X && stroke.X + stroke.W > fill.X + fill.W, "the danger stroke must sit outside the fill");
        Assert.True(Contrast(t.Destructive.Base, t.Background) >= 3.0);
    }
}

namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class AdornedInputTests
{
    public AdornedInputTests() => ThemeManager.Initialize();

    [Fact]
    public void Field_IsLastDockedChild_AfterAffixesSet()
    {
        var adorned = new AdornedInput
        {
            Prefix = new Panel { Width = 20, Height = 20 },
            Suffix = new Panel { Width = 30, Height = 20 },
        };
        Assert.Equal(3, adorned.Children.Count);
        Assert.Same(adorned.InputBox, adorned.Children[^1]); // Fill child must be arranged last
    }

    [Fact]
    public void WrappedField_IsFlat_NoDoubleChrome()
    {
        var field = new TextBox();
        _ = new AdornedInput(field);
        Assert.True(field.Flat);
    }

    [Fact]
    public void TextAndPlaceholder_ProxyToInnerField()
    {
        var adorned = new AdornedInput { Placeholder = "Search", Text = "abc" };
        Assert.Equal("Search", adorned.InputBox.Placeholder);
        Assert.Equal("abc", adorned.InputBox.Text);
    }

    [Fact]
    public void HasError_TurnsBorderDestructive()
    {
        var adorned = new AdornedInput { HasError = true };
        Assert.Equal(ThemeManager.Current.Destructive.Base, adorned.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void Well_FillsSurfaceSunken_NotPageBackground()
    {
        var adorned = new AdornedInput();
        Assert.Equal(ThemeManager.Current.SurfaceSunken, adorned.CurrentBoxStyle.Background);
    }

    [Fact]
    public void ReplacingAffix_DetachesOldWithoutDisposing_AndReDocksFieldLast()
    {
        var adorned = new AdornedInput();
        var first = new Panel { Width = 10, Height = 10 };
        adorned.Prefix = first;
        var second = new Panel { Width = 12, Height = 10 };
        adorned.Prefix = second;

        // Caller keeps ownership of the replaced affix: it is detached from the tree (not
        // disposed), so it's still usable and NOT a child of `adorned` anymore.
        Assert.DoesNotContain(first, adorned.Children);
        Assert.Contains(second, adorned.Children);
        Assert.Same(adorned.InputBox, adorned.Children[^1]);
    }

    [Fact]
    public void Builder_Prefix_MaterializesAdornedInput()
    {
        Control c = View.TextBox().Prefix(View.Icon(IconKind.Search));
        Assert.IsType<AdornedInput>(c);
    }

    [Fact]
    public void Builder_Plain_MaterializesBareTextBox()
    {
        Control c = View.TextBox();
        Assert.IsType<TextBox>(c);
    }

    [Fact]
    public void Builder_LeadingIcon_AddsMutedSearchIconPrefix()
    {
        var adorned = Assert.IsType<AdornedInput>((Control)View.TextBox().LeadingIcon(IconKind.Search));
        var icon = Assert.IsType<Icon>(adorned.Prefix);
        Assert.Equal(IconKind.Search, icon.Kind);
        Assert.Equal(16f, icon.IconSize);
        Assert.Equal(ThemeColor.Muted, icon.Color);
    }

    [Fact]
    public void Builder_SuffixThenPlaceholder_ChainsToInnerField()
    {
        var adorned = Assert.IsType<AdornedInput>((Control)View.TextBox().Suffix(new Panel()).Placeholder("Go"));
        Assert.Equal("Go", adorned.InputBox.Placeholder);
    }

    [Fact]
    public void Affixes_InsetByTextboxInnerPadding()
    {
        var prefix = new Panel { Width = 16, Height = 16 };
        var suffix = new Panel { Width = 16, Height = 16 };
        var adorned = new AdornedInput { Prefix = prefix, Suffix = suffix };

        adorned.IsVisualNode = true; // drive layout headlessly (no HWND)
        adorned.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 240, ThemeManager.Current.ControlHeight));

        var inset = adorned.InputBox.InnerTextPadding; // affix sits exactly where the text sits
        Assert.Equal(inset, prefix.X); // leading glyph inset from the rounded corner
        Assert.Equal(240 - inset - suffix.Width, suffix.X); // trailing glyph inset symmetrically
    }

    [Fact]
    public void NoAffix_KeepsSingleTextboxInnerPadding()
    {
        var adorned = new AdornedInput();
        // With no affix the wrapper adds no surface padding, so the field keeps its own single inner
        // padding rather than being double-inset.
        Assert.Equal(0, adorned.Padding.Left);
        Assert.Equal(0, adorned.Padding.Right);
    }

    [Fact]
    public void SuffixFillsEdge_DropsTheTrailingInset_AndKeepsTheLeadingOne()
    {
        var suffix = new NumberInputStepper { Width = 28 };
        var adorned = new AdornedInput
        {
            Prefix = new Panel { Width = 10, Height = 10 },
            Suffix = suffix,
            SuffixFillsEdge = true,
        };

        var inset = adorned.InputBox.InnerTextPadding;
        Assert.Equal(inset, adorned.Padding.Left);
        Assert.Equal(0, adorned.Padding.Right);

        adorned.IsVisualNode = true;
        adorned.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 240, ThemeManager.Current.ControlHeight));
        Assert.Equal(240 - suffix.Width, suffix.X); // flush against the surface, like NumberInput's own column
    }

    [Fact]
    public void SuffixFillsEdge_SurvivesADensityChange()
    {
        var suffix = new NumberInputStepper { Width = 28 };
        var adorned = new AdornedInput { Suffix = suffix, SuffixFillsEdge = true };

        adorned.OnThemeChanged(); // a density switch re-applies the affix inset

        Assert.Equal(0, adorned.Padding.Right);
    }

    [Fact]
    public void Affix_PadsOnlyItsOwnSide()
    {
        var adorned = new AdornedInput
        {
            Prefix = new Panel { Width = 10, Height = 10 },
        };
        var inset = adorned.InputBox.InnerTextPadding;
        Assert.Equal(inset, adorned.Padding.Left); // leading side inset by the textbox inner padding
        Assert.Equal(0, adorned.Padding.Right); // trailing side untouched (no suffix)
    }

    [Fact]
    public void ClearButtonZone_DoesNotOverlapSuffix()
    {
        var suffix = new Panel { Width = 24, Height = 20 };
        var adorned = new AdornedInput { Suffix = suffix, Text = "typed" };
        adorned.InputBox.ShowClearButton = true;

        adorned.IsVisualNode = true; // drive layout headlessly (no HWND)
        adorned.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 240, ThemeManager.Current.ControlHeight));

        Assert.True(adorned.InputBox.ClearButtonVisible); // the "X" is actually active for this case
        // The clear "X" is owner-drawn inside the field's own right edge and the suffix docks to the
        // field's right; the field ending at or before the suffix starts guarantees the clear-button
        // hit-zone (a subset of the field bounds) cannot overlap the suffix.
        int fieldRight = adorned.InputBox.X + adorned.InputBox.Width;
        Assert.True(fieldRight <= suffix.X, $"field right {fieldRight} overlaps suffix left {suffix.X}");
    }

    [Fact]
    public void Builder_TwoAffixesOnSameBuilder_ReuseSingleWrapper()
    {
        var tb = View.TextBox();
        Control viaPrefix = tb.Prefix(new Panel { Width = 10, Height = 10 });
        Control viaSuffix = tb.Suffix(new Panel { Width = 12, Height = 10 });

        // Both affix calls on the same TextBoxBuilder must upgrade to ONE AdornedInput,
        // not two wrappers each re-parenting the same field.
        Assert.Same(viaPrefix, viaSuffix);
        var adorned = Assert.IsType<AdornedInput>(viaPrefix);
        Assert.NotNull(adorned.Prefix);
        Assert.NotNull(adorned.Suffix);
        Assert.Same(adorned.InputBox, adorned.Children[^1]);
    }

    // ── Text affix vertical centring: DockLayout stretches a Left/Right child to the full
    // remaining height, so a Label affix painted at its default top VAlign sat visibly above the
    // inner field's vertically-centred text. Only Label needs the nudge — every other affix type
    // (Icon, Button, ...) already centres its own content within whatever height it is given. ──

    [Fact]
    public void Prefix_LabelAffix_IsVerticallyCentered()
    {
        var adorned = new AdornedInput { Prefix = View.Label("https://") };
        var label = Assert.IsType<Label>(adorned.Prefix);

        Assert.Equal(1, label.VAlign);

        var ctx = new RecordingDrawingContext();
        label.OnPaintContent(ctx, new Darkraise.Win32UI.Layout.Rectangle(0, 0, 40, ThemeManager.Current.ControlHeight));
        Assert.Equal(1, Assert.Single(ctx.Texts).VAlign); // RED before the fix: recorded VAlign was 0
    }

    [Fact]
    public void Suffix_LabelAffix_IsVerticallyCentered()
    {
        var adorned = new AdornedInput { Suffix = View.Label("kg") };
        var label = Assert.IsType<Label>(adorned.Suffix);

        Assert.Equal(1, label.VAlign);
    }

    [Fact]
    public void ReplacingLabelAffix_NewLabelAlsoCentered()
    {
        var adorned = new AdornedInput { Prefix = View.Label("$") };
        var replacement = View.Label("kg").Build();
        adorned.Prefix = replacement;

        Assert.Equal(1, replacement.VAlign);
    }

    [Fact]
    public void NonLabelAffix_VAlignUntouched()
    {
        // A caller's own control owns its painting — AdornedInput must not reach into it, and must
        // not throw trying to (only Label carries a VAlign to set). Icon has no VAlign to observe, so
        // this also confirms the affix's own state (Kind) survives assignment untouched.
        var icon = View.Icon(IconKind.Search).Build();
        var adorned = new AdornedInput { Prefix = icon };

        Assert.Same(icon, adorned.Prefix);
        Assert.Equal(IconKind.Search, icon.Kind);
    }

    [Fact]
    public void ConsumerCanOverrideCenteringAfterAssignment()
    {
        // SetAffix runs synchronously inside the property setter, so a caller who explicitly wants a
        // top-aligned text affix can still flip it back right after assignment. The first assertion is
        // the meaningful one (auto-centring happened); the second only documents that the override
        // affordance exists — VAlign is a plain property, so round-tripping it proves nothing on its own.
        var adorned = new AdornedInput();
        var label = View.Label("note").Build();
        adorned.Prefix = label;
        Assert.Equal(1, label.VAlign);

        label.VAlign = 0;
        Assert.Equal(0, label.VAlign);
    }

    [Fact]
    public void Prefix_LabelAffix_SharesVerticalBandWithField()
    {
        // Outcome pin, not a flag pin: Label.VAlign == 1 alone does not guarantee a shared baseline —
        // that also depends on the affix and the field being arranged into the IDENTICAL rect. This
        // asserts the geometry DockLayout actually produces (mirrors a manual measurement: a real
        // 280x32 AdornedInput arranges its Label prefix and its TextBox field at the same Y and
        // Height). If ApplyAffixInset ever gained a vertical inset, or DockLayout stopped stretching
        // Left/Right children to the full row height, this fails even with VAlign correctly set to 1.
        var adorned = new AdornedInput { Prefix = View.Label("https://") };

        adorned.IsVisualNode = true; // drive layout headlessly (no HWND)
        adorned.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 280, 32)); // Cell = 32 (DensityMetrics.cs:73)

        var label = Assert.IsType<Label>(adorned.Prefix);
        Assert.Equal(0, label.Y);
        Assert.Equal(32, label.Height);
        Assert.Equal(0, adorned.InputBox.Y);
        Assert.Equal(32, adorned.InputBox.Height);
    }

    // ── §6/TI-6: the shell halo is keyboard-only, keyed off the inner field's ring state ──

    [Fact]
    public void ShellHalo_KeyboardOnly_AndReconcileDropsIt()
    {
        var t = ThemeManager.Current;
        var adorned = new AdornedInput();

        adorned.InputBox.IsFocused = true; // the router sets this before OnGotFocus
        adorned.InputBox.OnGotFocus(); // pointer focus-within: border recolors, no ring
        Assert.Equal(t.Primary.Base, adorned.CurrentBoxStyle.BorderColor);
        Assert.Null(adorned.CurrentBoxStyle.FocusRing);

        adorned.InputBox.IsFocusVisible = true; // keyboard: halo appears
        var ring = adorned.CurrentBoxStyle.FocusRing;
        Assert.NotNull(ring);
        Assert.Equal(t.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha)), ring!.Value.Color);

        adorned.InputBox.IsFocusVisible = false; // same-control reconcile: no focus events fire
        Assert.Null(adorned.CurrentBoxStyle.FocusRing);
    }
}

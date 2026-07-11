using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

[Collection("ThemeManager")]
public class WindowDialogTests
{
    public WindowDialogTests() => ThemeManager.Initialize();

    private static List<Button> FooterButtons(WindowDialog d) => Descendants(d.ContentRoot).OfType<Button>().ToList();

    private static IEnumerable<Control> Descendants(Control? c)
    {
        if (c is not ContainerControl container)
            yield break;
        foreach (var child in container.Children)
        {
            yield return child;
            foreach (var g in Descendants(child))
                yield return g;
        }
    }

    // ── Footer composition ──

    [Fact]
    public void OkCancelPreset_BuildsCancelThenOk()
    {
        var d = new WindowDialog { Title = "Confirm", Buttons = DialogButtons.OKCancel };
        Assert.Equal(new[] { "Cancel", "OK" }, FooterButtons(d).Select(b => b.Text).ToArray());
    }

    [Fact]
    public void YesNoCancelPreset_BuildsThreeButtonsInOrder()
    {
        var d = new WindowDialog { Title = "Save?", Buttons = DialogButtons.YesNoCancel };
        Assert.Equal(new[] { "Cancel", "No", "Yes" }, FooterButtons(d).Select(b => b.Text).ToArray());
    }

    [Fact]
    public void OkPreset_BuildsSingleOkButton()
    {
        var d = new WindowDialog { Title = "Done", Buttons = DialogButtons.OK };
        Assert.Single(FooterButtons(d), b => b.Text == "OK");
    }

    [Fact]
    public void NullButtons_BuildsNoPresetFooter()
    {
        var d = new WindowDialog { Title = "Custom", Buttons = null };
        Assert.Empty(FooterButtons(d));
    }

    [Fact]
    public void CustomFooter_OverridesPreset()
    {
        var custom = new Button { Text = "Apply" };
        var d = new WindowDialog
        {
            Title = "Custom",
            Buttons = DialogButtons.OK,
            Footer = custom,
        };
        Assert.Single(FooterButtons(d), b => b.Text == "Apply");
    }

    // ── Size presets ──

    [Theory]
    [InlineData(DialogSize.Small, 360)]
    [InlineData(DialogSize.Medium, 480)]
    [InlineData(DialogSize.Large, 640)]
    public void SizePreset_MapsToFixedWidth(DialogSize size, int expectedWidth)
    {
        var d = new WindowDialog
        {
            Title = "T",
            Message = "Hello",
            Size = size,
            Buttons = DialogButtons.OK,
        };
        Assert.Equal(expectedWidth, d.MeasureDialog().Width);
    }

    [Fact]
    public void AutoSize_ClampsWidthIntoRange()
    {
        var d = new WindowDialog
        {
            Title = "T",
            Message = "Hi",
            Size = DialogSize.Auto,
            Buttons = DialogButtons.OK,
        };
        Assert.InRange(d.MeasureDialog().Width, 360, 640);
    }

    [Fact]
    public void AutoSize_WithExplicitlySizedContent_UsesContentSizeNotPresetClamp()
    {
        // A wide custom Content (e.g. a file dialog view) must not be throttled to the 640 cap.
        var d = new WindowDialog
        {
            Title = "Files",
            Content = new Panel { Width = 720, Height = 560 },
            Buttons = null,
            Size = DialogSize.Auto,
        };
        var size = d.MeasureDialog();
        Assert.Equal(768, size.Width); // 720 + ContentPad*2 (24*2)
        Assert.True(size.Height >= 560, $"height={size.Height}");
    }

    [Fact]
    public void ContentPadding_DefaultsTo24_PreservingMeasuredWidth()
    {
        var d = new WindowDialog
        {
            Title = "Files",
            Content = new Panel { Width = 720, Height = 560 },
            Buttons = null,
            Size = DialogSize.Auto,
        };
        Assert.Equal(new Padding(24), d.ContentPadding);
        Assert.Equal(768, d.MeasureDialog().Width); // 720 + 24*2
    }

    [Fact]
    public void ContentPadding_Custom_TightensMeasuredWidth()
    {
        var d = new WindowDialog
        {
            Title = "Files",
            Content = new Panel { Width = 720, Height = 560 },
            Buttons = null,
            Size = DialogSize.Auto,
            ContentPadding = new Padding(4),
        };
        Assert.Equal(728, d.MeasureDialog().Width); // 720 + 4*2
    }

    [Fact]
    public void MeasuredHeight_IsAtLeastMinimum()
    {
        var d = new WindowDialog
        {
            Title = "T",
            Message = "Hi",
            Size = DialogSize.Medium,
        };
        Assert.True(d.MeasureDialog().Height >= 140);
    }

    // ── Body layout ──

    [Fact]
    public void Body_ContentArrangesInsideContentRoot()
    {
        var d = new WindowDialog
        {
            Title = "T",
            Content = new Panel { Width = 100, Height = 40 },
            Buttons = null,
        };
        d.ContentRoot.IsVisualNode = true;
        d.ContentRoot.ArrangeOverride(new Rectangle(0, 0, 480, 200));
        var content = d.Content!;
        Assert.True(content.X >= 24, $"content.X={content.X}");
        Assert.True(content.Y >= 24, $"content.Y={content.Y}");
    }

    [Fact]
    public void FooterButtons_AreRightAligned()
    {
        var d = new WindowDialog
        {
            Title = "T",
            Message = "Hi",
            Buttons = DialogButtons.OKCancel,
        };
        d.ContentRoot.IsVisualNode = true;
        // Mark the whole subtree visual so each level's ArrangeOverride cascades into its
        // own PerformLayout (what Window.Show does in the real app via PropagateRetainedMode).
        ContainerControl.PropagateVisualMode(d.ContentRoot);
        d.ContentRoot.ArrangeOverride(new Rectangle(0, 0, 480, 300));

        var buttons = FooterButtons(d);
        int minX = buttons.Min(b => b.X);
        // Right-justified: the buttons are pushed into the right half (leftmost X would be
        // ~0/24 if they were left-aligned in this 480-wide dialog).
        Assert.True(minX > 200, $"footer buttons should be right-aligned; leftmost X={minX}");
    }

    // ── Variant → chrome ──

    // MS-9 (2026-07-10 review): the Variant setter used to auto-enable TintedCaption for every
    // non-Default variant. modals.md reserves TintedCaption for "errors that must be unmissable" —
    // it is now an explicit opt-in only.
    [Fact]
    public void SettingVariant_DoesNotAutoEnableTintedCaption()
    {
        var d = new WindowDialog { Title = "Delete", Variant = SemanticVariant.Destructive };
        Assert.False(d.TintedCaption);
    }

    [Fact]
    public void UntintedVariant_LeavesCaptionOverridesNull()
    {
        // Same setup as the superseded auto-tint pin, minus the (now-removed) auto opt-in:
        // Variant alone, with no explicit TintedCaption, must leave the caption untouched.
        var d = new WindowDialog { Title = "Delete", Variant = SemanticVariant.Destructive };
        d.ApplyVariant();
        Assert.Null(d.ChromeForTest.CaptionBackground);
        Assert.Null(d.ChromeForTest.CaptionForeground);
    }

    [Fact]
    public void TintedDestructive_CaptionIsSubtleCompositeOverSurface2_TextStaysForeground()
    {
        var d = new WindowDialog
        {
            Title = "Delete",
            Variant = SemanticVariant.Destructive,
            TintedCaption = true,
        };
        d.ApplyVariant();
        var t = ThemeManager.Current;
        // §3.4 subtle recipe (Task 3.3's Color.Lerp pre-composite form): variant base @14% (α36)
        // source-over Surface2 — never the solid `a.Base` a "SOLID semantic fill" review flagged.
        var expected = Color.Lerp(t.Surface2, t.Destructive.Base, 36 / 255f);
        Assert.Equal(expected, d.ChromeForTest.CaptionBackground);
        Assert.Equal(t.Foreground, d.ChromeForTest.CaptionForeground);
    }

    [Fact]
    public void DefaultVariant_LeavesCaptionOverridesNull()
    {
        var d = new WindowDialog { Title = "Plain", Variant = SemanticVariant.Default };
        d.ApplyVariant();
        Assert.Null(d.ChromeForTest.CaptionBackground);
        Assert.Null(d.ChromeForTest.CaptionForeground);
    }

    [Fact]
    public void TintedCaption_SystemButtonWashes_ResolveToOnColorOverlayTokens()
    {
        var d = new WindowDialog
        {
            Title = "Delete",
            Variant = SemanticVariant.Destructive,
            TintedCaption = true,
        };
        d.ApplyVariant();
        var t = ThemeManager.Current;
        Assert.Equal(t.OnColorHoverOverlay, d.ChromeForTest.ResolveSystemButtonHoverBackground(t));
        Assert.Equal(t.OnColorPressedOverlay, d.ChromeForTest.ResolveSystemButtonPressedBackground(t));
    }

    [Fact]
    public void UntintedCaption_SystemButtonWashes_FallBackToOnColorOverlayTokens()
    {
        var d = new WindowDialog
        {
            Title = "Delete",
            Variant = SemanticVariant.Destructive,
            TintedCaption = false,
        };
        d.ApplyVariant();
        var t = ThemeManager.Current;
        Assert.Null(d.ChromeForTest.SystemButtonHoverBackground);
        Assert.Null(d.ChromeForTest.SystemButtonPressedBackground);
        Assert.Equal(t.OnColorHoverOverlay, d.ChromeForTest.ResolveSystemButtonHoverBackground(t));
        Assert.Equal(t.OnColorPressedOverlay, d.ChromeForTest.ResolveSystemButtonPressedBackground(t));
    }

    [Fact]
    public void NeutralCaption_WhenTintedCaptionFalse()
    {
        var d = new WindowDialog
        {
            Title = "Info",
            Variant = SemanticVariant.Info,
            TintedCaption = false,
        };
        d.ApplyVariant();
        Assert.Null(d.ChromeForTest.CaptionBackground);
    }

    [Fact]
    public void TintedDestructive_BorderMatchesAccentBorderForToken()
    {
        // MS-10 territory (deferred, P2 → Phase 8): the border tint is left exactly as it was —
        // identical for the tinted and untinted caption branches (see the Untinted twin below).
        var d = new WindowDialog
        {
            Title = "Delete",
            Variant = SemanticVariant.Destructive,
            TintedCaption = true,
        };
        d.ApplyVariant();
        var t = ThemeManager.Current;
        Assert.Equal(t.AccentBorderFor(t.Destructive), d.ChromeForTest.BorderColor);
    }

    [Fact]
    public void UntintedDestructive_BorderMatchesAccentBorderForToken()
    {
        var d = new WindowDialog
        {
            Title = "Delete",
            Variant = SemanticVariant.Destructive,
            TintedCaption = false,
        };
        d.ApplyVariant();
        var t = ThemeManager.Current;
        Assert.Equal(t.AccentBorderFor(t.Destructive), d.ChromeForTest.BorderColor);
    }

    [Fact]
    public void DefaultVariant_BorderFallsBackToNull()
    {
        var d = new WindowDialog { Title = "Plain", Variant = SemanticVariant.Default };
        d.ApplyVariant();
        Assert.Null(d.ChromeForTest.BorderColor);
    }

    // WindowDialog.cs:358-359 collapsed the title-bar icon tint to `accent?.Base ?? t.ForegroundMuted`
    // regardless of TintedCaption — pinning both branches so a future edit is deliberate.
    [Fact]
    public void DestructiveVariant_TitleBarIconTintsWithVariantBase()
    {
        var d = new WindowDialog { Title = "Delete", Variant = SemanticVariant.Destructive };
        d.ApplyVariant();
        var t = ThemeManager.Current;
        var icon = Assert.IsType<Icon>(d.TitleBar!.Icon);
        Assert.Equal(t.Destructive.Base, icon.ColorOverride);
    }

    [Fact]
    public void DefaultVariant_TitleBarIconTintsWithForegroundMuted()
    {
        // IconForVariant(Default) is null, so TitleIcon must be set explicitly for the title bar
        // to carry an icon at all — otherwise there is nothing to pin the tint on.
        var d = new WindowDialog
        {
            Title = "Info",
            Variant = SemanticVariant.Default,
            TitleIcon = IconKind.Info,
        };
        d.ApplyVariant();
        var t = ThemeManager.Current;
        var icon = Assert.IsType<Icon>(d.TitleBar!.Icon);
        Assert.Equal(t.ForegroundMuted, icon.ColorOverride);
    }

    // ── Result delivery / idempotency ──

    [Fact]
    public void Close_NeverShown_SetsResultAndFiresClosedOnce()
    {
        var d = new WindowDialog { Title = "T", Buttons = DialogButtons.OKCancel };
        int fired = 0;
        DialogResult got = DialogResult.None;
        d.Closed += r =>
        {
            fired++;
            got = r;
        };

        d.Close(DialogResult.OK);
        d.Close(DialogResult.Cancel); // second call is a no-op

        Assert.Equal(1, fired);
        Assert.Equal(DialogResult.OK, got);
        Assert.Equal(DialogResult.OK, d.Result);
    }

    [Fact]
    public void PresetButtonCommand_ClosesWithMappedResult()
    {
        var d = new WindowDialog { Title = "T", Buttons = DialogButtons.YesNo };
        DialogResult got = DialogResult.None;
        d.Closed += r => got = r;

        FooterButtons(d).First(b => b.Text == "Yes").Command!.Execute(null);

        Assert.Equal(DialogResult.Yes, got);
    }

    // ── Title-bar config ──

    [Fact]
    public void Default_HasCloseOnlyTitleBar()
    {
        var d = new WindowDialog { Title = "T" };
        Assert.True(d.TitleBar!.ShowClose);
        Assert.False(d.TitleBar!.ShowMinimize);
        Assert.False(d.TitleBar!.ShowMaximize);
    }

    [Fact]
    public void NonDismissible_HidesCloseButton()
    {
        var d = new WindowDialog { Title = "T", Dismissible = false };
        Assert.False(d.TitleBar!.ShowClose);
    }
}

using System.Linq;
using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// The footer hairline must span the dialog edge to edge, exactly as ModalDialog's does — a
/// Divider docked inside _root's ContentPad is inset by that padding and cannot. The band's
/// rhythm (air above the line, air below it before the buttons) matches ModalDialog's too.
/// </summary>
[Collection("ThemeManager")]
public class WindowDialogFooterTests
{
    public WindowDialogFooterTests() => ThemeManager.Initialize();

    private static System.Collections.Generic.List<Button> FooterButtons(WindowDialog d) =>
        Descendants(d.ContentRoot).OfType<Button>().ToList();

    private static System.Collections.Generic.IEnumerable<Control> Descendants(Control? c)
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

    private static WindowDialog PresetDialog() =>
        new()
        {
            Title = "Confirm",
            Message = "Save your changes?",
            Buttons = DialogButtons.OKCancel,
        };

    [Fact]
    public void Root_NoLongerCarriesHorizontalPadding()
    {
        var dialog = PresetDialog();

        Assert.Equal(0, dialog.ContentRoot.Padding.Left);
        Assert.Equal(0, dialog.ContentRoot.Padding.Right);
    }

    [Fact]
    public void FooterBand_SpansFullWidthWithNoHorizontalInset()
    {
        var dialog = PresetDialog();

        var band = dialog.FooterBandForTest;

        Assert.NotNull(band);
        Assert.Equal(0, band!.Margin.Left);
        Assert.Equal(0, band.Margin.Right);
    }

    [Fact]
    public void FooterBand_CarriesATopHairlineOnly()
    {
        var dialog = PresetDialog();

        var bt = dialog.FooterBandForTest!.BorderThickness;

        Assert.NotNull(bt);
        Assert.Equal(1f, bt!.Value.Top);
        Assert.Equal(0f, bt.Value.Left);
        Assert.Equal(0f, bt.Value.Right);
        Assert.Equal(0f, bt.Value.Bottom);
    }

    // Panel consumes BorderThickness before Padding (Panel.BorderLayoutInset), so a Padding-only
    // assertion can't see whether the hairline's own 1px stacks on top of the padding — it has to read
    // back the ARRANGED position of the footer content within the band. Covers both divider states: the
    // band carries a 1px top border only when the divider is on, so the compensation (or a missing one)
    // shows up differently in each case.
    private static (Panel Band, Control Footer) ArrangeBand(WindowDialog dialog)
    {
        var band = dialog.FooterBandForTest!;
        var footer = band.Children.Single();
        band.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(band);
        var natural = band.Measure(new Size(480, 200));
        band.ArrangeOverride(new Rectangle(0, 0, natural.Width, natural.Height));
        return (band, footer);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FooterBand_HasSymmetricAirAroundTheButtons(bool showFooterDivider)
    {
        var dialog = PresetDialog();
        dialog.ShowFooterDivider = showFooterDivider;

        var (band, footer) = ArrangeBand(dialog);

        int gapAbove = footer.Y;
        int gapBelow = band.Height - (footer.Y + footer.Height);

        Assert.Equal(12, gapAbove);
        Assert.Equal(12, gapBelow);
    }

    [Fact]
    public void NoDivider_ControlRemainsInTheTree()
    {
        var dialog = PresetDialog();

        Assert.DoesNotContain(dialog.ContentRoot.Children, c => c is Divider);
    }

    [Fact]
    public void ShowFooterDividerFalse_DropsTheHairlineButKeepsTheBand()
    {
        var dialog = PresetDialog();
        dialog.ShowFooterDivider = false;

        var band = dialog.FooterBandForTest;

        Assert.NotNull(band);
        Assert.True(band!.BorderThickness is null || band.BorderThickness.Value.Top == 0f);
    }

    [Fact]
    public void NoFooter_MeansNoBandAndNoHairline()
    {
        // Buttons defaults to null; set explicitly here so the intent of this case is on the page.
        var dialog = new WindowDialog
        {
            Title = "Bare",
            Message = "No buttons.",
            Buttons = null,
        };

        Assert.Null(dialog.FooterBandForTest);
    }

    // ── Detach reconciliation: the band/body host are framework-owned wrappers around a caller's own
    // Content/Footer, so every rebuild must land the caller's control in the FRESH wrapper — never leave
    // it parented to a discarded one, and never dispose it. ──

    [Fact]
    public void CustomFooter_SurvivesRepeatedRebuilds_StillParentedToTheCurrentBand()
    {
        var footer = new Button { Text = "Apply" };
        var dialog = new WindowDialog
        {
            Title = "T1",
            Buttons = null,
            Footer = footer,
        };
        var firstBand = dialog.FooterBandForTest!;

        // Each of these setters calls BuildContent() again, discarding the previous band/body host.
        dialog.Title = "T2";
        dialog.Message = "changed";
        dialog.Variant = SemanticVariant.Info;
        dialog.ShowFooterDivider = false;
        dialog.TitleIcon = IconKind.Info;

        Assert.Same(footer, dialog.Footer);
        // Parented to the CURRENT band, not a stale one an earlier rebuild already discarded.
        Assert.Same(dialog.FooterBandForTest, footer.Parent);
        Assert.Contains(footer, dialog.FooterBandForTest!.Children);
        // The discarded first band must not still reference the caller's control — without the
        // detach-before-drop guard it would, since the top-level _root detach loop only clears the
        // band's own tree-membership fields, never reaching into what the band itself still holds.
        Assert.DoesNotContain(footer, firstBand.Children);
    }

    [Fact]
    public void CustomContent_SurvivesRepeatedRebuilds_StillParentedToTheCurrentBodyHost()
    {
        var content = new Panel { Width = 200, Height = 100 };
        var dialog = new WindowDialog
        {
            Title = "T1",
            Buttons = null,
            Content = content,
        };
        var firstHost = (Panel)content.Parent!;

        dialog.Title = "T2";
        dialog.Footer = new Button { Text = "OK" }; // now adds a band alongside the body host
        dialog.Title = "T3";

        Assert.Same(content, dialog.Content);
        Assert.NotSame(firstHost, content.Parent); // parented to a fresh host each rebuild, not the first one
        Assert.Contains(content, ((Panel)content.Parent!).Children);
        Assert.DoesNotContain(content, firstHost.Children); // the first, discarded host keeps no reference
    }

    [Fact]
    public void NoFooterIsBuiltUntilOneIsAskedFor()
    {
        var dialog = new WindowDialog { Title = "Bare" };

        // A dialog that supplies its own buttons inside Content used to inherit a second, live preset
        // footer from this default — and a working Enter that bypassed its accept path.
        Assert.Null(dialog.Buttons);
        Assert.Null(dialog.FooterBandForTest);
    }

    [Fact]
    public void PresetLabelsAreSettable()
    {
        var dialog = new WindowDialog
        {
            Buttons = DialogButtons.OKCancel,
            ConfirmText = "Create project",
            CancelText = "Discard",
        };

        var labels = FooterButtons(dialog).Select(b => b.Text).ToList();

        Assert.Contains("Create project", labels);
        Assert.Contains("Discard", labels);
    }

    [Fact]
    public void ALongLabelIsNotClippedToTheEightyPixelFloor()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OK, ConfirmText = "Create project" };

        var button = Assert.Single(FooterButtons(dialog));

        // modals.md: 80px is a MINIMUM — "don't let preset buttons shrink to text".
        Assert.Equal(80, button.MinWidth);
        Assert.True(button.Measure(new Size(400, 100)).Width > 80);
    }

    [Fact]
    public void PresetLabelsFallBackToThePresetWords()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel };

        var labels = FooterButtons(dialog).Select(b => b.Text).ToList();

        Assert.Contains("OK", labels);
        Assert.Contains("Cancel", labels);
    }

    [Fact]
    public void ACustomFooterMakesButtonsInertForKeys()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel, Footer = new Panel() };
        var router = new InputRouter(dialog);
        dialog.SetInputRouterForTest(router);

        router.HandleKeyDown(0x0D);

        // Footer already wins visually; it must win for the keys too, or Enter closes past the
        // custom row with a result none of its buttons chose.
        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Fact]
    public void EscapeMapsToCancelOnEveryPreset()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OK };
        var router = new InputRouter(dialog);
        dialog.SetInputRouterForTest(router);

        router.HandleKeyDown(0x1B);

        // modals.md: "Esc triggers Cancel/No/close (maps to DialogResult.Cancel)".
        Assert.Equal(DialogResult.Cancel, dialog.Result);
    }

    [Fact]
    public void ANominatedFooterButtonCarriesTheBusySpinner()
    {
        var save = new Button { Text = "Save" };
        var dialog = new WindowDialog
        {
            Buttons = null,
            Footer = save,
            DefaultButton = save,
        };

        dialog.IsBusy = true;

        // A preset's own default button gets the spinner for free; a caller-supplied footer had no
        // way to say which of its buttons is the primary one.
        Assert.True(save.IsBusy);

        dialog.IsBusy = false;
        Assert.False(save.IsBusy);
    }
}

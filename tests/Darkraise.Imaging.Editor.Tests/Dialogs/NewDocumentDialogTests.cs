using System.Reflection;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

using Color = Darkraise.Win32UI.Graphics.Color;

public sealed class NewDocumentDialogTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ModalDialog OpenDialog(
        Window window,
        NewDocumentViewModel vm,
        out Task<bool> shown
    )
    {
        shown = NewDocumentDialog.ShowAsync(window, vm, Ct);
        return Assert.IsType<ModalDialog>(window.Children[^1]);
    }

    private static Button OkButton(ModalDialog dialog) =>
        ((ContainerControl)dialog.Footer!).Children.OfType<Button>().Single(b => b.Text == "OK");

    private static Button CancelButton(ModalDialog dialog) =>
        ((ContainerControl)dialog.Footer!)
            .Children.OfType<Button>()
            .Single(b => b.Text == "Cancel");

    private static IEnumerable<Control> Descendants(ContainerControl root)
    {
        foreach (var child in root.Children)
        {
            yield return child;
            if (child is ContainerControl container)
                foreach (var descendant in Descendants(container))
                    yield return descendant;
        }
    }

    private static T Find<T>(ModalDialog dialog, Func<T, bool> predicate)
        where T : Control =>
        Descendants((ContainerControl)dialog.Content!).OfType<T>().Single(predicate);

    /// <summary>Invokes a control's <see cref="Control.Click"/> the way a real mouse click eventually
    /// would, without one — the same reflection trick <c>ShellWindowBuilderTests.RaiseClick</c> and
    /// <c>ColorPanelViewTests.RaiseClick</c> use, because the field-like event can only be raised from
    /// inside <see cref="Control"/> itself.</summary>
    private static void RaiseClick(Control control)
    {
        var field = typeof(Control).GetField(
            nameof(Control.Click),
            BindingFlags.NonPublic | BindingFlags.Instance
        );
        ((Action?)field!.GetValue(control))?.Invoke();
    }

    /// <summary>The same trick as <see cref="RaiseClick"/>, for the hex box's Enter-key commit — there is
    /// no live native EDIT control here to press Enter in.</summary>
    private static void RaiseSubmitted(TextBox box)
    {
        var field = typeof(TextBox).GetField(
            nameof(TextBox.Submitted),
            BindingFlags.NonPublic | BindingFlags.Instance
        );
        ((Action?)field!.GetValue(box))?.Invoke();
    }

    [Fact]
    public async Task CancellingReturnsFalseAndLeavesTheViewModelUntouched()
    {
        using var window = new Window();
        var vm = new NewDocumentViewModel(null, null);
        var dialog = OpenDialog(window, vm, out var shown);

        RaiseClick(CancelButton(dialog));

        Assert.False(await shown);
        Assert.Empty(window.Children);
    }

    /// <summary>
    /// Chooses values that differ from every default the view-model would otherwise carry (1920x1080,
    /// 72 ppi, 8-bit, sRGB) — an implementation that ignored the dialog's fields and always accepted the
    /// seed spec would still pass a test built on the defaults.
    /// </summary>
    [Fact]
    public async Task AcceptingCapturesEveryFieldEnteredIntoTheViewModel()
    {
        using var window = new Window();
        var vm = new NewDocumentViewModel(null, null);
        var dialog = OpenDialog(window, vm, out var shown);

        Find<NumberInput>(dialog, n => n.Name == "width").Value = 800;
        Find<NumberInput>(dialog, n => n.Name == "height").Value = 600;
        Find<NumberInput>(dialog, n => n.Name == "ppi").Value = 150;
        Find<ComboBox>(dialog, c => c.Name == "depth").SelectedIndex = 1; // Bpc16
        Find<ComboBox>(dialog, c => c.Name == "profile").SelectedIndex = 1; // Adobe RGB (1998) compatible

        RaiseClick(OkButton(dialog));

        Assert.True(await shown);
        var spec = vm.CreateSpec();
        Assert.Equal(new SizeI(800, 600), spec.Size);
        Assert.Equal(150, spec.Ppi);
        Assert.Equal(ColorDepth.Bpc16, spec.Depth);
        Assert.Equal(Darkraise.Imaging.Color.ColorProfile.AdobeRgbCompatible.Id, spec.Profile);
    }

    [Fact]
    public async Task SelectingAPresetFillsSizeAndPpi_AndTheDialogStillAccepts()
    {
        using var window = new Window();
        var vm = new NewDocumentViewModel(null, null);
        var dialog = OpenDialog(window, vm, out var shown);
        // index 0 is the "Select preset..." placeholder, so the first real preset is index 1.
        int socialSquareIndex = 1 + vm.Presets.ToList().IndexOf(DocumentPresets.SocialSquare);

        Find<ComboBox>(dialog, c => c.Name == "preset").SelectedIndex = socialSquareIndex;

        Assert.Equal(new SizeI(1080, 1080), vm.CreateSpec().Size);
        Assert.Equal(72, vm.CreateSpec().Ppi);

        RaiseClick(OkButton(dialog));
        Assert.True(await shown);
    }

    [Fact]
    public async Task OkIsDisabledPastTheEngineLimit_AndCannotBeForcedToAccept()
    {
        using var window = new Window();
        var vm = new NewDocumentViewModel(null, null);
        var dialog = OpenDialog(window, vm, out var shown);

        Find<NumberInput>(dialog, n => n.Name == "width").Value = 40_000; // past DocumentLimits.MaxAxisPixels

        Assert.False(OkButton(dialog).Enabled);
        Assert.NotNull(vm.ValidationMessage);

        RaiseClick(CancelButton(dialog));
        Assert.False(await shown);
    }

    [Fact]
    public async Task ChoosingCustomBackgroundRevealsTheHexFieldAndCommitsTheColour()
    {
        using var window = new Window();
        var vm = new NewDocumentViewModel(null, null);
        var dialog = OpenDialog(window, vm, out var shown);
        var backgroundCombo = Find<ComboBox>(dialog, c => c.Name == "background");

        backgroundCombo.SelectedIndex = 2; // Custom
        var hex = Find<TextBox>(dialog, t => t.Name == "backgroundHex");
        Assert.True(hex.Enabled);

        hex.Text = "3366cc";
        RaiseSubmitted(hex);

        Assert.Equal(
            BackgroundFill.Color(NewDocumentDialog.ComposeBackgroundColor(0x33, 0x66, 0xcc)),
            vm.Background
        );

        RaiseClick(OkButton(dialog));
        Assert.True(await shown);
        Assert.Equal(BackgroundFillKind.Color, vm.CreateSpec().Background.Kind);
    }

    [Fact]
    public async Task ARejectedHexCommitLeavesTheColourUnchangedAndRevertsTheBox()
    {
        using var window = new Window();
        var vm = new NewDocumentViewModel(null, null);
        var dialog = OpenDialog(window, vm, out var shown);
        Find<ComboBox>(dialog, c => c.Name == "background").SelectedIndex = 2; // Custom
        var hex = Find<TextBox>(dialog, t => t.Name == "backgroundHex");

        hex.Text = "not-a-colour";
        RaiseSubmitted(hex);

        Assert.Equal(BackgroundFill.Color(0xFFFF_FFFF), vm.Background); // starting custom colour: white
        Assert.Equal("#ffffff", hex.Text);

        RaiseClick(CancelButton(dialog));
        Assert.False(await shown);
    }

    [Fact]
    public async Task SwitchingBackToWhiteHidesTheHexFieldAndRestoresTheKind()
    {
        using var window = new Window();
        var vm = new NewDocumentViewModel(null, null);
        var dialog = OpenDialog(window, vm, out var shown);
        var backgroundCombo = Find<ComboBox>(dialog, c => c.Name == "background");

        backgroundCombo.SelectedIndex = 2; // Custom
        backgroundCombo.SelectedIndex = 0; // back to White

        Assert.False(Find<TextBox>(dialog, t => t.Name == "backgroundHex").Enabled);
        Assert.Equal(BackgroundFill.White, vm.Background);

        RaiseClick(CancelButton(dialog));
        Assert.False(await shown);
    }

    [Theory]
    [InlineData(0x00, 0x00, 0x00)]
    [InlineData(0xFF, 0xFF, 0xFF)]
    [InlineData(0x33, 0x66, 0xCC)]
    public void ComposeAndDecomposeBackgroundColorRoundTrip(byte r, byte g, byte b)
    {
        uint packed = NewDocumentDialog.ComposeBackgroundColor(r, g, b);
        var decomposed = NewDocumentDialog.DecomposeBackgroundColor(packed);

        Assert.Equal(new Color(r, g, b), decomposed);
        // Alpha lives in the top byte, per ResizeCanvasCommand.PackBgraUniform's BGRA convention.
        Assert.Equal(0xFFu, packed >> 24);
    }

    [Fact]
    public void EveryFieldIsLabelLeftInOneColumn()
    {
        using var window = new Window();
        var dialog = OpenDialog(window, new NewDocumentViewModel(null, null), out _);
        var fields = Descendants((ContainerControl)dialog.Content!).OfType<Field>().ToArray();
        Assert.All(fields, f => Assert.Equal(Orientation.Horizontal, f.Orientation));
        Assert.Single(fields.Select(f => f.LabelWidth).Distinct());
    }
}

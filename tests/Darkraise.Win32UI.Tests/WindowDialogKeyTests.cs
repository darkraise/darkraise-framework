using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// A WindowDialog acts on Enter and Escape only after the focused control and any open overlay
/// have declined them.
/// </summary>
[Collection("ThemeManager")]
public class WindowDialogKeyTests
{
    public WindowDialogKeyTests() => ThemeManager.Initialize();

    private const int VkReturn = 0x0D;
    private const int VkEscape = 0x1B;

    private sealed class FakeOverlay : IDismissibleOverlay
    {
        public int Dismissals;

        public Control? DismissForEscape()
        {
            Dismissals++;
            return null;
        }
    }

    private static InputRouter Wire(WindowDialog dialog)
    {
        var router = new InputRouter(dialog);
        dialog.SetInputRouterForTest(router);
        return router;
    }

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

    private static Button FooterButton(WindowDialog dialog, string text) =>
        Descendants(dialog.ContentRoot).OfType<Button>().Single(b => b.Text == text);

    private static (WindowDialog Dialog, Button Save, Button Discard) CustomFooter()
    {
        var save = new Button { Text = "Save" };
        var discard = new Button { Text = "Discard" };
        var row = new Panel();
        row.Add(discard);
        row.Add(save);
        var dialog = new WindowDialog
        {
            Buttons = null,
            Footer = row,
            DefaultButton = save,
            CancelButton = discard,
        };
        return (dialog, save, discard);
    }

    [Theory]
    [InlineData(DialogButtons.OK, DialogResult.OK)]
    [InlineData(DialogButtons.OKCancel, DialogResult.OK)]
    [InlineData(DialogButtons.YesNo, DialogResult.Yes)]
    [InlineData(DialogButtons.YesNoCancel, DialogResult.Yes)]
    public void Enter_OnAPreset_ClosesWithItsDefaultResult(DialogButtons buttons, DialogResult expected)
    {
        var dialog = new WindowDialog { Buttons = buttons };
        var router = Wire(dialog);

        Assert.True(router.HandleKeyDown(VkReturn));

        Assert.Equal(expected, dialog.Result);
    }

    [Fact]
    public void Escape_ClosesWithCancel()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.YesNo };
        var router = Wire(dialog);

        Assert.True(router.HandleKeyDown(VkEscape));

        Assert.Equal(DialogResult.Cancel, dialog.Result);
    }

    [Fact]
    public void Escape_OnANonDismissibleDialog_DoesNothing()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OK, Dismissible = false };
        var router = Wire(dialog);

        Assert.False(router.HandleKeyDown(VkEscape));

        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Fact]
    public void Enter_OnAFocusedCancelButton_ActivatesCancel()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel };
        var router = Wire(dialog);
        router.SetFocus(FooterButton(dialog, "Cancel"));

        Assert.True(router.HandleKeyDown(VkReturn));

        Assert.Equal(DialogResult.Cancel, dialog.Result);
    }

    [Fact]
    public void Enter_WithACustomFooter_ClicksTheNominatedDefaultButton()
    {
        var (dialog, save, _) = CustomFooter();
        int saves = 0;
        save.Click += () => saves++;
        var router = Wire(dialog);

        Assert.True(router.HandleKeyDown(VkReturn));

        Assert.Equal(1, saves);
        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Enter_SkipsADefaultButtonThatIsDisabledOrHidden(bool enabled, bool visible)
    {
        var (dialog, save, _) = CustomFooter();
        save.Enabled = enabled;
        save.Visible = visible;
        int saves = 0;
        save.Click += () => saves++;
        var router = Wire(dialog);

        Assert.False(router.HandleKeyDown(VkReturn));

        Assert.Equal(0, saves);
        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Fact]
    public void Escape_WithACustomFooter_ClicksTheNominatedCancelButton()
    {
        var (dialog, _, discard) = CustomFooter();
        int discards = 0;
        discard.Click += () => discards++;
        var router = Wire(dialog);

        Assert.True(router.HandleKeyDown(VkEscape));

        Assert.Equal(1, discards);
        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Escape_WithoutAUsableCancelButton_ClosesWithCancel(bool nominateDisabledButton)
    {
        var (dialog, _, discard) = CustomFooter();
        if (nominateDisabledButton)
            discard.Enabled = false;
        else
            dialog.CancelButton = null;
        var router = Wire(dialog);

        Assert.True(router.HandleKeyDown(VkEscape));

        Assert.Equal(DialogResult.Cancel, dialog.Result);
    }

    [Theory]
    [InlineData(VkReturn)]
    [InlineData(VkEscape)]
    public void WhileBusy_TheDialogActsOnNeitherKey(int key)
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel, IsBusy = true };
        var router = Wire(dialog);

        Assert.False(router.HandleKeyDown(key));

        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Fact]
    public void AfterTheDialogClosed_EnterDoesNotClickTheDefaultButtonAgain()
    {
        var (dialog, save, _) = CustomFooter();
        int saves = 0;
        save.Click += () => saves++;
        var router = Wire(dialog);
        dialog.Close(DialogResult.OK);

        Assert.False(router.HandleKeyDown(VkReturn));

        Assert.Equal(0, saves);
    }

    [Fact]
    public void AnOpenOverlay_ClaimsEscapeBeforeTheDialog()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel };
        var router = Wire(dialog);
        var overlay = new FakeOverlay();
        router.PushOverlay(overlay);

        Assert.True(router.HandleKeyDown(VkEscape));

        Assert.Equal(1, overlay.Dismissals);
        Assert.Equal(DialogResult.None, dialog.Result);
    }
}

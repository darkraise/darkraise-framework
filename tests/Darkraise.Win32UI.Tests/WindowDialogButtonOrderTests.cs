using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class WindowDialogButtonOrderTests
{
    private const int VkReturn = 0x0D,
        VkEscape = 0x1B;

    public WindowDialogButtonOrderTests() => ThemeManager.Initialize();

    private static IEnumerable<Control> Descendants(Control root)
    {
        if (root is not ContainerControl container)
            yield break;
        foreach (var child in container.Children)
        {
            yield return child;
            foreach (var nested in Descendants(child))
                yield return nested;
        }
    }

    private static List<Button> Footer(WindowDialog dialog) => Descendants(dialog.FooterBandForTest!).OfType<Button>().ToList();

    private static InputRouter Wire(WindowDialog dialog)
    {
        var router = new InputRouter(dialog);
        dialog.SetInputRouterForTest(router);
        return router;
    }

    [Theory]
    [InlineData(DialogButtons.OK, "OK")]
    [InlineData(DialogButtons.OKCancel, "Cancel,OK")]
    [InlineData(DialogButtons.YesNo, "No,Yes")]
    [InlineData(DialogButtons.YesNoCancel, "Cancel,No,Yes")]
    public void TheDefaultOrder_IsToday(DialogButtons buttons, string expected)
    {
        var dialog = new WindowDialog { Buttons = buttons };

        Assert.Equal(DialogButtonOrder.Default, dialog.ButtonOrder);
        Assert.Equal(expected, string.Join(",", Footer(dialog).Select(b => b.Text)));
        Assert.Equal(ButtonVariant.Primary, Footer(dialog)[^1].Variant);
    }

    [Theory]
    [InlineData(DialogButtons.OK, "OK")]
    [InlineData(DialogButtons.OKCancel, "OK,Cancel")]
    [InlineData(DialogButtons.YesNo, "Yes,No")]
    [InlineData(DialogButtons.YesNoCancel, "Yes,No,Cancel")]
    public void CancelLast_PutsTheAffirmativeFirst_ThenNo_ThenCancel(DialogButtons buttons, string expected)
    {
        var dialog = new WindowDialog { Buttons = buttons, ButtonOrder = DialogButtonOrder.CancelLast };

        Assert.Equal(expected, string.Join(",", Footer(dialog).Select(b => b.Text)));
        Assert.Equal(ButtonVariant.Outline, Footer(dialog)[0].Variant);
    }

    [Fact]
    public void CancelLast_KeepsInitialFocusOnTheSafeExit()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel, ButtonOrder = DialogButtonOrder.CancelLast };

        Assert.Equal("Cancel", (dialog.InitialFocusTarget() as Button)?.Text);
    }

    [Fact]
    public void ADisabledDefaultButton_IgnoresEnter_ButEscapeStillCancels()
    {
        var dialog = new WindowDialog
        {
            Buttons = DialogButtons.OKCancel,
            ConfirmText = "Fetch",
            DefaultButtonEnabled = false,
        };
        var router = Wire(dialog);

        router.HandleKeyDown(VkReturn);
        var afterEnter = dialog.Result;
        router.HandleKeyDown(VkEscape);

        Assert.False(Footer(dialog).Single(b => b.Text == "Fetch").Enabled);
        Assert.Equal(DialogResult.None, afterEnter);
        Assert.Equal(DialogResult.Cancel, dialog.Result);
    }

    [Fact]
    public void ReEnablingTheDefaultButton_LetsEnterConfirm()
    {
        var dialog = new WindowDialog
        {
            Buttons = DialogButtons.OKCancel,
            ConfirmText = "Fetch",
            DefaultButtonEnabled = false,
        };
        var router = Wire(dialog);

        dialog.DefaultButtonEnabled = true;
        router.HandleKeyDown(VkReturn);

        Assert.True(Footer(dialog).Single(b => b.Text == "Fetch").Enabled);
        Assert.Equal(DialogResult.OK, dialog.Result);
    }
}

using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>An Enter no focused control claims activates a ModalDialog's default button.</summary>
[Collection("ThemeManager")]
public class ModalDialogKeyTests
{
    public ModalDialogKeyTests() => ThemeManager.Initialize();

    private const int VkReturn = 0x0D;

    private sealed class FocusProbe : Control
    {
        public FocusProbe() => Focusable = true;
    }

    // Focus is put on a body control that claims nothing, so Enter travels the whole chain: the
    // focused control first, then the dialog.
    private static (InputRouter Router, ModalDialog Dialog) Open(Action<ModalDialog> configure)
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);

        var dialog = new ModalDialog { Dismissible = true };
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        var body = new FocusProbe();
        dialog.Content = body;
        configure(dialog);
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;
        router.SetFocus(body);
        return (router, dialog);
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

    private static (Button Save, Panel Row) SaveFooter()
    {
        var save = new Button { Text = "Save" };
        var row = new Panel();
        row.Add(save);
        return (save, row);
    }

    [Fact]
    public void Enter_OnAPreset_RequestsOk()
    {
        var (router, dialog) = Open(d =>
        {
            d.Buttons = DialogButtons.OKCancel;
            d.ConfirmText = "Save";
        });

        Assert.True(router.HandleKeyDown(VkReturn));

        Assert.False(dialog.IsOpen);
        Assert.Equal(DialogResult.OK, dialog.Result);
    }

    [Fact]
    public void Enter_ClicksANominatedDefaultButton()
    {
        var (save, row) = SaveFooter();
        int saves = 0;
        save.Click += () => saves++;
        var (router, dialog) = Open(d =>
        {
            d.Footer = row;
            d.DefaultButton = save;
        });

        Assert.True(router.HandleKeyDown(VkReturn));

        Assert.Equal(1, saves);
        Assert.True(dialog.IsOpen);
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void Enter_DoesNothing_WhenTheDefaultButtonIsDisabledOrHiddenOrTheDialogIsBusy(bool enabled, bool visible, bool busy)
    {
        var (save, row) = SaveFooter();
        save.Enabled = enabled;
        save.Visible = visible;
        int saves = 0;
        save.Click += () => saves++;
        var (router, dialog) = Open(d =>
        {
            d.Footer = row;
            d.DefaultButton = save;
        });
        dialog.IsBusy = busy;

        Assert.False(router.HandleKeyDown(VkReturn));

        Assert.Equal(0, saves);
        Assert.True(dialog.IsOpen);
    }

    [Fact]
    public void Enter_WithNoDefaultButton_DoesNothing()
    {
        var (router, dialog) = Open(_ => { });

        Assert.False(router.HandleKeyDown(VkReturn));

        Assert.True(dialog.IsOpen);
    }

    [Fact]
    public void Enter_OnAClosedDialog_DoesNotClickTheDefaultButton()
    {
        var (save, row) = SaveFooter();
        int saves = 0;
        save.Click += () => saves++;
        var (_, dialog) = Open(d =>
        {
            d.Footer = row;
            d.DefaultButton = save;
        });
        dialog.IsOpen = false;

        Assert.False(dialog.OnKeyDownForTest(VkReturn));

        Assert.Equal(0, saves);
    }

    [Fact]
    public void Enter_OnAFocusedCancelButton_Cancels()
    {
        var (router, dialog) = Open(d =>
        {
            d.Buttons = DialogButtons.OKCancel;
            d.ConfirmText = "Save";
        });
        router.SetFocus(Descendants(dialog.Footer).OfType<Button>().Single(b => b.Text == "Cancel"));

        Assert.True(router.HandleKeyDown(VkReturn));

        Assert.Equal(DialogResult.Cancel, dialog.Result);
    }
}

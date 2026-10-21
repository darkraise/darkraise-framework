using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// A text field holds OS keyboard focus in its native EDIT, so an Enter it does not handle is
/// forwarded to the router by hand. These drive the method the EDIT's subclass procedure calls.
/// </summary>
[Collection("ThemeManager")]
public class TextBoxEnterForwardingTests
{
    public TextBoxEnterForwardingTests() => ThemeManager.Initialize();

    private const int VkReturn = 0x0D;

    private sealed class KeyProbe : ContainerControl
    {
        public bool ShouldHandle = true;
        public readonly List<int> Keys = [];
        public Action? DuringKey;

        protected internal override bool OnKeyDown(int keyCode)
        {
            DuringKey?.Invoke();
            Keys.Add(keyCode);
            return ShouldHandle;
        }
    }

    private static (InputRouter Router, KeyProbe Host) Host()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var host = new KeyProbe();
        host.OwnerWindow = window;
        host.IsVisualNode = true;
        window.Add(host);
        return (router, host);
    }

    private static T Focused<T>(InputRouter router, KeyProbe host, T box)
        where T : TextBox
    {
        host.Add(box);
        router.SetFocus(box);
        return box;
    }

    [Fact]
    public void AnUnwiredEnter_ReachesAnAncestor()
    {
        var (router, host) = Host();
        var box = Focused(router, host, new TextBox());

        Assert.True(box.HandleEnterKeyDown(shift: false, ctrl: false));

        Assert.Equal(new[] { VkReturn }, host.Keys);
    }

    [Fact]
    public void AnUnwiredEnterNobodyClaims_IsLeftToTheEdit()
    {
        var (router, host) = Host();
        host.ShouldHandle = false;
        var box = Focused(router, host, new TextBox());

        Assert.False(box.HandleEnterKeyDown(shift: false, ctrl: false));

        Assert.False(box.TakePendingEnterCharSwallow());
    }

    [Fact]
    public void AWiredSubmit_ConsumesEnterByDefault()
    {
        var (router, host) = Host();
        var box = Focused(router, host, new TextBox());
        int submits = 0;
        box.Submitted += () => submits++;

        Assert.True(box.HandleEnterKeyDown(shift: false, ctrl: false));

        Assert.Equal(1, submits);
        Assert.Empty(host.Keys);
    }

    [Fact]
    public void AWiredSubmit_ThatDoesNotConsume_AlsoForwards()
    {
        var (router, host) = Host();
        var box = Focused(router, host, new TextBox { SubmitConsumesEnter = false });
        int submits = 0;
        box.Submitted += () => submits++;

        Assert.True(box.HandleEnterKeyDown(shift: false, ctrl: false));

        Assert.Equal(1, submits);
        Assert.Equal(new[] { VkReturn }, host.Keys);
    }

    [Fact]
    public void AWiredSubmit_IsHandled_EvenWhenNobodyClaimsTheForward()
    {
        var (router, host) = Host();
        host.ShouldHandle = false;
        var box = Focused(router, host, new TextBox { SubmitConsumesEnter = false });
        box.Submitted += () => { };

        Assert.True(box.HandleEnterKeyDown(shift: false, ctrl: false));
    }

    [Fact]
    public void AHandlerThatMovesFocusAway_EndsTheGesture()
    {
        var (router, host) = Host();
        var elsewhere = new Button();
        host.Add(elsewhere);
        var box = Focused(router, host, new TextBox { SubmitConsumesEnter = false });
        box.Submitted += () => router.SetFocus(elsewhere);

        Assert.True(box.HandleEnterKeyDown(shift: false, ctrl: false));

        Assert.Empty(host.Keys);
    }

    [Fact]
    public void AHandlerThatDisposesTheBox_EndsTheGesture()
    {
        // Dispose alone leaves the box in its parent, so only the disposed check stops the forward.
        var (router, host) = Host();
        var box = Focused(router, host, new TextBox { SubmitConsumesEnter = false });
        box.Submitted += () => box.Dispose();

        Assert.True(box.HandleEnterKeyDown(shift: false, ctrl: false));

        Assert.Empty(host.Keys);
    }

    [Fact]
    public void EnterInAnAlertDialogsTypeToConfirmInput_DoesNotConfirm()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var dialog = new AlertDialog
        {
            Message = "m",
            ConfirmText = "Delete",
            TypeToConfirm = "quarterly-report.xlsx",
        };
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(dialog);
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        bool confirmed = false;
        dialog.Confirmed += () => confirmed = true;
        dialog.IsOpen = true;
        var input = dialog.ConfirmInput!;
        input.SimulateTypedTextForTest("quarterly-report.xlsx");
        Assert.Same(input, router.FocusedControl);

        Assert.False(input.HandleEnterKeyDown(shift: false, ctrl: false));

        Assert.False(confirmed);
        Assert.True(dialog.IsOpen);
    }

    [Fact]
    public void ATextarea_KeepsAPlainEnter_AndForwardsCtrlEnter()
    {
        var (router, host) = Host();
        var area = Focused(router, host, new Textarea());

        Assert.False(area.HandleEnterKeyDown(shift: false, ctrl: false));
        Assert.False(area.TakePendingEnterCharSwallow());
        Assert.Empty(host.Keys);

        Assert.True(area.HandleEnterKeyDown(shift: false, ctrl: true));
        Assert.Equal(new[] { VkReturn }, host.Keys);
    }

    [Fact]
    public void CtrlEnterInATextarea_SwallowsItsLineFeedCharacterOnce()
    {
        var (router, host) = Host();
        var area = Focused(router, host, new Textarea());

        Assert.True(area.HandleEnterKeyDown(shift: false, ctrl: true));

        Assert.True(area.SwallowsEditChar(0x0A));
        Assert.False(area.SwallowsEditChar(0x0A));
    }

    [Fact]
    public void ALineFeedWithNoHandledEnter_ReachesTheEdit()
    {
        var area = new Textarea();

        Assert.False(area.SwallowsEditChar(0x0A));
    }

    [Fact]
    public void TheCharacterSwallow_IsTakenOnce()
    {
        var (router, host) = Host();
        var box = Focused(router, host, new TextBox());
        box.HandleEnterKeyDown(shift: false, ctrl: false);

        Assert.True(box.SwallowsEnterChar(shift: false, ctrl: false));
        Assert.False(box.SwallowsEnterChar(shift: false, ctrl: false));
    }

    [Fact]
    public void TheCharacterSwallow_IsArmedWhileTheForwardRuns()
    {
        var (router, host) = Host();
        var box = Focused(router, host, new TextBox());
        bool armed = false;
        host.DuringKey = () => armed = box.TakePendingEnterCharSwallow();

        Assert.True(box.HandleEnterKeyDown(shift: false, ctrl: false));

        Assert.True(armed);
        Assert.False(box.TakePendingEnterCharSwallow());
    }

    [Fact]
    public void AWiredBox_StillSwallowsTheCharacter_WithNothingPending()
    {
        var box = new TextBox();
        box.Submitted += () => { };

        Assert.True(box.SwallowsEnterChar(shift: false, ctrl: false));
    }

    [Fact]
    public void ANumberInput_CommitsItsValue_ThenForwards()
    {
        var (router, host) = Host();
        var number = new NumberInput();
        host.Add(number);
        router.SetFocus(number.InputBox);
        number.SetTextForHostTest("42");

        Assert.False(number.SubmitConsumesEnter);
        Assert.True(number.InputBox.HandleEnterKeyDown(shift: false, ctrl: false));

        Assert.Equal(42d, number.Value);
        Assert.Equal(new[] { VkReturn }, host.Keys);
    }

    [Fact]
    public void ANumberInput_CanBeToldToConsumeEnter()
    {
        var number = new NumberInput { SubmitConsumesEnter = true };

        Assert.True(number.InputBox.SubmitConsumesEnter);
    }

    [Fact]
    public void ATextBoxInAModalDialog_ReachesItsDefaultButton()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var save = new Button { Text = "Save" };
        int saves = 0;
        save.Click += () => saves++;
        var row = new Panel();
        row.Add(save);
        var dialog = new ModalDialog { Dismissible = true };
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        var box = new TextBox();
        dialog.Content = box;
        dialog.Footer = row;
        dialog.DefaultButton = save;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;
        router.SetFocus(box);

        Assert.True(box.HandleEnterKeyDown(shift: false, ctrl: false));

        Assert.Equal(1, saves);
    }

    [Fact]
    public void ATextBoxInAWindowDialog_ReachesItsDefaultAndItsEscape()
    {
        var box = new TextBox();
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel, Content = box };
        var router = new InputRouter(dialog);
        dialog.SetInputRouterForTest(router);
        router.SetFocus(box);

        Assert.True(box.HandleEnterKeyDown(shift: false, ctrl: false));
        Assert.Equal(DialogResult.OK, dialog.Result);

        var escapeBox = new TextBox();
        var escapeDialog = new WindowDialog { Buttons = DialogButtons.OKCancel, Content = escapeBox };
        var escapeRouter = new InputRouter(escapeDialog);
        escapeDialog.SetInputRouterForTest(escapeRouter);
        escapeRouter.SetFocus(escapeBox);

        Assert.True(escapeBox.HandleEscapeKey());
        Assert.Equal(DialogResult.Cancel, escapeDialog.Result);
    }
}

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation.Elements;

[Collection("RealMouse")]
public sealed class UIElementDesktopTests : IDisposable
{
    readonly MsaaTestWindow _window = new();

    public void Dispose() => _window.Dispose();

    static UIElement Client(nint hwnd) =>
        UIElement.FromWindow(new WindowHandle(hwnd))
        ?? throw new InvalidOperationException($"No MSAA client for window 0x{hwnd:X}.");

    [Fact]
    public void EachControl_HasItsStandardRoleAndName()
    {
        using var label = Client(_window.Label);
        using var edit = Client(_window.Edit);
        using var save = Client(_window.SaveButton);
        Assert.Equal(ElementRole.StaticText, label.Role);
        Assert.Equal(MsaaTestWindow.LabelText, label.Name);
        Assert.Equal(ElementRole.Text, edit.Role);
        Assert.Equal(MsaaTestWindow.LabelText, edit.Name);
        Assert.Equal(ElementRole.PushButton, save.Role);
        Assert.Equal(MsaaTestWindow.SaveText, save.Name);
        Assert.Equal(_window.Edit, edit.WndContainer.Handle);
    }

    [Fact]
    public void TheRoot_ListsOneWindowObjectPerControlInZOrder()
    {
        using var root = Client(_window.Handle);
        Assert.Equal(ElementRole.Client, root.Role);
        Assert.Equal(MsaaTestWindow.Title, root.Name);
        var children = root.Children;
        try
        {
            Assert.All(children, child => Assert.Equal(ElementRole.Window, child.Role));
            Assert.Equal(
                [
                    MsaaTestWindow.LabelText,
                    MsaaTestWindow.LabelText,
                    MsaaTestWindow.SaveText,
                    MsaaTestWindow.SaveText,
                    MsaaTestWindow.HiddenText,
                    MsaaTestWindow.QuotedText,
                ],
                children.Select(child => child.Name)
            );
            Assert.Equal(_window.HiddenButton, children[4].WndContainer.Handle);
            Assert.True((children[4].State & ElementState.Invisible) != 0);
        }
        finally
        {
            foreach (var child in children)
                child.Dispose();
        }
    }

    [Fact]
    public void Rect_InPhysicalPixels_IsTheWindowsOwn()
    {
        nint[] controls = [_window.Label, _window.SaveButton, _window.SecondSaveButton, _window.QuotedButton];
        var (windows, elements) = PerMonitorV2.Run(() =>
            (
                controls.Select(control => new WindowHandle(control).Rect).ToArray(),
                controls
                    .Select(control =>
                    {
                        using var element = Client(control);
                        return element.Rect;
                    })
                    .ToArray()
            )
        );
        Assert.Equal(windows, elements);
    }

    [Fact]
    public void Invoke_OnStaticText_Throws()
    {
        using var label = Client(_window.Label);
        var error = Assert.Throws<AutomationException>(label.Invoke);
        Assert.IsType<COMException>(error.InnerException);
    }

    [Fact]
    public void Invoke_OnAButton_ClicksIt()
    {
        using var save = Client(_window.SaveButton);
        save.Invoke();
        Assert.True(
            _window.WaitForClick(MsaaTestWindow.SaveButtonId, TimeSpan.FromSeconds(5)),
            "the button never reported BN_CLICKED to its window"
        );
    }

    [Fact]
    public void SetValue_OnTheEdit_ChangesItsText()
    {
        using var edit = Client(_window.Edit);
        edit.SetValue("invoice-42.pdf");
        Assert.Equal("invoice-42.pdf", edit.Value);
    }

    [Fact]
    public void SetValue_OnStaticText_Throws()
    {
        using var label = Client(_window.Label);
        Assert.Throws<AutomationException>(() => label.SetValue("x"));
    }

    [Fact]
    public void FromPoint_AtTheButtonsCentre_FindsTheButton()
    {
        using var save = Client(_window.SaveButton);
        var centre = save.Rect.Center;
        using var hit = UIElement.FromPoint(centre.X, centre.Y);
        Assert.NotNull(hit);
        Assert.Equal(ElementRole.PushButton, hit.Role);
        Assert.Equal(MsaaTestWindow.SaveText, hit.Name);
        Assert.Equal(_window.SaveButton, hit.WndContainer.Handle);
    }
}

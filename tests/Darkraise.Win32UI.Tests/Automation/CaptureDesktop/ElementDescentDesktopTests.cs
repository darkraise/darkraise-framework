using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Interop;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Tests.Automation.Elements;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation.CaptureDesktop;

[Collection("RealMouse")]
public sealed class ElementDescentDesktopTests : IDisposable
{
    const string HiddenSavePath = @"window ""Save""/push button ""Save""";
    const string FirstVisibleSavePath = @"window ""Save""#2/push button ""Save""";
    const string SecondVisibleSavePath = @"window ""Save""#3/push button ""Save""";
    const string EditPath = @"window ""File name:""#2/editable text ""File name:""";
    const string QuotedPath = @"window ""Say \""hi\""\\now""/push button ""Say \""hi\""\\now""";

    readonly MsaaTestWindow _window = new(hiddenSaveFirst: true);

    public void Dispose() => _window.Dispose();

    static CancellationToken Token => TestContext.Current.CancellationToken;

    static AutoRect WindowRect(nint window)
    {
        _ = NativeMethods.GetWindowRect(window, out var rect);
        return new AutoRect(rect.Left, rect.Top, rect.Right, rect.Bottom);
    }

    PickedElement Pick(AutoPoint point)
    {
        var picked = ElementDescent.At(_window.Handle, point, Token);
        Assert.NotNull(picked);
        Assert.Equal(_window.Handle, picked.Window.Handle);
        return picked;
    }

    [Fact]
    public void EachControl_IsPickedWithItsFinderPath() =>
        PerMonitorV2.Run(() =>
        {
            Assert.Equal(("push button", "Save", SecondVisibleSavePath), Read(Pick(WindowRect(_window.SecondSaveButton).Center)));
            Assert.Equal(("editable text", MsaaTestWindow.LabelText, EditPath), Read(Pick(WindowRect(_window.Edit).Center)));
            Assert.Equal(
                ("push button", MsaaTestWindow.QuotedText, QuotedPath),
                Read(Pick(WindowRect(_window.QuotedButton).Center))
            );
            var label = Pick(WindowRect(_window.Label).Center);
            Assert.Equal(("text", MsaaTestWindow.LabelText), (label.Role, label.Name));
        });

    [Fact]
    public void TheVisibleSaveAfterTheHiddenOne_IsNumberTwo() =>
        PerMonitorV2.Run(() =>
        {
            Assert.Equal(("push button", "Save", FirstVisibleSavePath), Read(Pick(WindowRect(_window.SaveButton).Center)));
            var all = new UIElementFinder(new WindowHandle(_window.Handle))
                .VisibleOnly(false)
                .WithRole(ElementRole.PushButton)
                .WithName(MsaaTestWindow.SaveText)
                .FindAll(Token);
            try
            {
                Assert.Equal([HiddenSavePath, FirstVisibleSavePath, SecondVisibleSavePath], all.Select(element => element.Path));
            }
            finally
            {
                foreach (var element in all)
                    element.Dispose();
            }
        });

    [Fact]
    public void EveryPick_ResolvesThroughWithPath_ToAnElementWithTheSameRect() =>
        PerMonitorV2.Run(() =>
        {
            foreach (
                var control in new[]
                {
                    _window.Label,
                    _window.Edit,
                    _window.SaveButton,
                    _window.SecondSaveButton,
                    _window.QuotedButton,
                }
            )
            {
                var picked = Pick(WindowRect(control).Center);
                using var found = new UIElementFinder(new WindowHandle(_window.Handle)).WithPath(picked.Path).Find(Token);
                Assert.NotNull(found);
                Assert.Equal(picked.Rect, found.Rect);
            }
        });

    [Fact]
    public void APointOnAHiddenChild_PicksItsParent() =>
        PerMonitorV2.Run(() =>
        {
            var picked = Pick(WindowRect(_window.HiddenButton).Center);
            Assert.Equal(("client", MsaaTestWindow.Title, ""), Read(picked));
        });

    [Fact]
    public void APointOnAButtonsEdge_PicksTheButton_NotItsWindowObject() =>
        PerMonitorV2.Run(() =>
        {
            var button = WindowRect(_window.SecondSaveButton);
            var picked = Pick(new AutoPoint(button.Left, button.Top));
            Assert.Equal(("push button", "Save", SecondVisibleSavePath), Read(picked));
            using var found = new UIElementFinder(new WindowHandle(_window.Handle)).WithPath(picked.Path).Find(Token);
            Assert.NotNull(found);
            Assert.Equal(picked.Rect, found.Rect);
        });

    [Fact]
    public void APointOnTheEditsBorder_PicksTheEdit_NotItsWindowObject() =>
        PerMonitorV2.Run(() =>
        {
            var edit = WindowRect(_window.Edit);
            Assert.Equal(("editable text", MsaaTestWindow.LabelText, EditPath), Read(Pick(new AutoPoint(edit.Left, edit.Top))));
        });

    static (string Role, string Name, string Path) Read(PickedElement picked) => (picked.Role, picked.Name, picked.Path);
}

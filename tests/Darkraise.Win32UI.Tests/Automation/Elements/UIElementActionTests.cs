using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Interop;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation.Elements;

public class UIElementActionTests
{
    [Fact]
    public void Actions_ThatTheObjectPerforms_ReachIt()
    {
        var node = new FakeAccessible("field");
        using var element = node.ToElement();
        element.Invoke();
        element.SetValue("typed");
        element.Select();
        element.Focus();
        Assert.Equal(1, node.Invocations);
        Assert.Equal("typed", node.Value);
        Assert.Equal([2, 1], node.SelectFlags);
    }

    [Theory]
    [InlineData(FakeAccessible.S_FALSE)]
    [InlineData(FakeAccessible.DISP_E_MEMBERNOTFOUND)]
    [InlineData(FakeAccessible.E_FAIL)]
    public void Actions_ThatTheObjectRefuses_Throw(int result)
    {
        using var element = new FakeAccessible("field")
        {
            DefaultActionResult = result,
            SetValueResult = result,
            SelectResult = result,
        }.ToElement();
        foreach (var action in new Action[] { element.Invoke, () => element.SetValue("x"), element.Select, element.Focus })
        {
            var error = Assert.Throws<AutomationException>(action);
            var inner = Assert.IsType<COMException>(error.InnerException);
            Assert.Equal(result, inner.ErrorCode);
        }
    }

    [Theory]
    [InlineData(FakeAccessible.S_FALSE)]
    [InlineData(FakeAccessible.E_FAIL)]
    public void ExpandCollapseAndToggle_ThatTheObjectRefuses_Throw(int result)
    {
        var node = new FakeAccessible("node", ElementRole.OutlineItem) { DefaultActionResult = result };
        using var element = node.ToElement();
        node.State = ElementState.Collapsed;
        AssertRefused(element.Expand, result);
        node.State = ElementState.Expanded;
        AssertRefused(element.Collapse, result);
        AssertRefused(element.Toggle, result);
        Assert.Equal(3, node.Invocations);
    }

    static void AssertRefused(Action action, int result)
    {
        var error = Assert.Throws<AutomationException>(action);
        Assert.Equal(result, Assert.IsType<COMException>(error.InnerException).ErrorCode);
    }

    [Fact]
    public void Actions_OnADisposedElement_ThrowObjectDisposed()
    {
        var element = new FakeAccessible("gone").ToElement();
        element.Dispose();
        Assert.Throws<ObjectDisposedException>(element.Invoke);
        Assert.Throws<ObjectDisposedException>(() => element.SetValue("x"));
        Assert.Throws<ObjectDisposedException>(element.Select);
        Assert.Throws<ObjectDisposedException>(element.Focus);
        Assert.Throws<ObjectDisposedException>(element.Expand);
        Assert.Throws<ObjectDisposedException>(element.Collapse);
        Assert.Throws<ObjectDisposedException>(element.Toggle);
    }

    [Fact]
    public void ScrollIntoView_GivesTheFocus_AndStillIgnoresARefusal()
    {
        var node = new FakeAccessible("x") { SelectResult = FakeAccessible.E_FAIL };
        using var element = node.ToElement();
        element.ScrollIntoView();
        Assert.Equal([0x1], node.SelectFlags);
    }

    [Fact]
    public void TheSelectionFlags_TakeTheirOleaccValues()
    {
        Assert.Equal(
            [0x1, 0x2, 0x4, 0x8, 0x10],
            [
                NativeConstants.SELFLAG_TAKEFOCUS,
                NativeConstants.SELFLAG_TAKESELECTION,
                NativeConstants.SELFLAG_EXTENDSELECTION,
                NativeConstants.SELFLAG_ADDSELECTION,
                NativeConstants.SELFLAG_REMOVESELECTION,
            ]
        );
    }
}

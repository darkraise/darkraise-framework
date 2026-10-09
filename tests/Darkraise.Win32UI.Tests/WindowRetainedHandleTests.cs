namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// A Window's content is added before <c>Show()</c>, while the window still has no handle and no
/// OwnerWindow — so <c>ContainerControl.Add</c> takes neither of its branches and leaves those
/// children unmarked. The window's HWND then appears and the inherited <c>OnHandleCreated</c> walk
/// hands every unmarked child a real HWND that nothing ever destroys. Those orphans stay 0x0 at
/// 96 DPI, but on a scaled display <c>Show()</c>'s DPI-growth <c>SetWindowPos</c> arranges them once
/// through the HWND branch of <c>ArrangeOverride</c>, which passes logical bounds to
/// <c>MoveWindow</c> as physical pixels. The result is unpainted white rectangles covering the
/// logical client size, punched out of the retained frame by the window's WS_CLIPCHILDREN.
/// </summary>
[Collection("ThemeManager")]
public class WindowRetainedHandleTests
{
    public WindowRetainedHandleTests() => ThemeManager.Initialize();

    [Fact]
    public void HandleCreated_MarksPreShowChildrenRetained_WithoutCreatingChildHandles()
    {
        var window = new Window();
        var body = new Panel();
        var nested = new Panel();
        body.Add(nested);
        window.Add(body);
        window.TitleBar = new WindowTitleBar();

        // Added before the window knows itself, so nothing has marked them yet.
        Assert.False(body.IsVisualNode);
        Assert.False(window.TitleBar.IsVisualNode);

        // Teeth: the assembly-wide HWND guard turns any child CreateWindowExW into a throw, so this
        // call fails outright if the walk still hands a retained child its own HWND.
        window.SimulateHandleCreatedForTest();

        Assert.True(body.IsVisualNode);
        Assert.True(nested.IsVisualNode);
        Assert.True(window.TitleBar.IsVisualNode);
        Assert.Equal(IntPtr.Zero, body.Handle);
        Assert.Equal(IntPtr.Zero, nested.Handle);
        Assert.Equal(IntPtr.Zero, window.TitleBar.Handle);
    }
}

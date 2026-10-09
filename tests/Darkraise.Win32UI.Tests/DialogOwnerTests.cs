namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DialogOwnerTests
{
    public DialogOwnerTests() => ThemeManager.Initialize();

    [Fact]
    public void TheForegroundWindow_WinsWhenItIsOneOfOurs()
    {
        var main = new Window();
        var tool = new Window();
        var live = new List<(Window, IntPtr, bool)> { (main, (IntPtr)10, true), (tool, (IntPtr)20, true) };

        Assert.Same(main, DialogModalHost.ResolveOwner((IntPtr)10, live));
    }

    [Fact]
    public void AForeignForeground_FallsBackToTheLastUsableWindow()
    {
        var main = new Window();
        var hidden = new Window();
        var live = new List<(Window, IntPtr, bool)> { (main, (IntPtr)10, true), (hidden, (IntPtr)20, false) };

        Assert.Same(main, DialogModalHost.ResolveOwner((IntPtr)999, live));
    }

    [Fact]
    public void NoUsableWindow_MeansNoOwner()
    {
        var hidden = new Window();
        var live = new List<(Window, IntPtr, bool)> { (hidden, (IntPtr)20, false) };

        Assert.Null(DialogModalHost.ResolveOwner((IntPtr)999, live));
        Assert.Null(DialogModalHost.ResolveOwner(IntPtr.Zero, []));
    }

    [Fact]
    public void AZeroForeground_NeverMatchesAHandleLessEntry()
    {
        var unshown = new Window();
        var main = new Window();
        var live = new List<(Window, IntPtr, bool)> { (unshown, IntPtr.Zero, false), (main, (IntPtr)10, true) };

        Assert.Same(main, DialogModalHost.ResolveOwner(IntPtr.Zero, live));
    }
}

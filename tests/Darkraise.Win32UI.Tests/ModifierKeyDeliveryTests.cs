namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ModifierKeyDeliveryTests
{
    public ModifierKeyDeliveryTests() => ThemeManager.Initialize();

    private const int Repeat = 1 << 30;

    private sealed class Probe : Control
    {
        public int Calls { get; private set; }

        protected internal override void OnModifierKeysChanged() => Calls++;
    }

    private sealed class Box : Panel
    {
        public int Calls { get; private set; }

        protected internal override void OnModifierKeysChanged() => Calls++;
    }

    [Theory]
    [InlineData(NativeConstants.WM_KEYDOWN, 0x10, 0, true)] // Shift down
    [InlineData(NativeConstants.WM_KEYUP, 0x10, 0, true)] // Shift up
    [InlineData(NativeConstants.WM_KEYDOWN, 0x11, 0, true)] // Ctrl
    [InlineData(NativeConstants.WM_SYSKEYDOWN, 0x12, 0, true)] // Alt arrives as a system key
    [InlineData(NativeConstants.WM_SYSKEYUP, 0x12, 0, true)]
    [InlineData(NativeConstants.WM_KEYDOWN, 0xA0, 0, true)] // left Shift
    [InlineData(NativeConstants.WM_KEYDOWN, 0xA5, 0, true)] // right Alt
    [InlineData(NativeConstants.WM_KEYDOWN, 0x10, Repeat, false)] // auto-repeat of a held Shift
    [InlineData(NativeConstants.WM_KEYDOWN, 0x41, 0, false)] // 'A'
    [InlineData(NativeConstants.WM_SYSKEYDOWN, 0x41, 0, false)] // Alt+A
    [InlineData(NativeConstants.WM_CHAR, 0x10, 0, false)]
    public void IsModifierTransition(uint msg, int vk, int lParam, bool expected)
    {
        Assert.Equal(expected, Window.IsModifierTransition(msg, vk, lParam));
    }

    [Fact]
    public void Delivery_ReachesTheHoveredControlAndEachAncestor()
    {
        var box = new Box();
        var probe = new Probe();
        box.Add(probe);

        Window.DeliverModifierKeysChanged(probe);

        Assert.Equal(1, probe.Calls);
        Assert.Equal(1, box.Calls);
    }

    [Fact]
    public void NoteModifierKey_ReachesTheHoveredControl_AndIgnoresOtherKeys()
    {
        var window = new Window { Width = 800, Height = 600 };
        var probe = new Probe { Width = 100, Height = 50 };
        window.Add(probe);
        probe.IsVisualNode = true;
        probe.ArrangeOverride(new Rectangle(0, 0, 100, 50));
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.HandleMouseMove(50, 25);

        window.NoteModifierKey(NativeConstants.WM_SYSKEYDOWN, 0x12, IntPtr.Zero);
        window.NoteModifierKey(NativeConstants.WM_KEYDOWN, 0x41, IntPtr.Zero);

        Assert.Equal(1, probe.Calls);
    }

    [Fact]
    public void NoteModifierKey_WithNothingHovered_DoesNothing()
    {
        var window = new Window { Width = 800, Height = 600 };
        window.SetInputRouterForTest(new InputRouter(window));

        var ex = Record.Exception(() => window.NoteModifierKey(NativeConstants.WM_KEYDOWN, 0x10, IntPtr.Zero));

        Assert.Null(ex);
    }

    [Fact]
    public void AFocusedTextFieldsEdit_StillDeliversModifiers()
    {
        var window = new Window { Width = 800, Height = 600 };
        var probe = new Probe { Width = 100, Height = 50 };
        window.Add(probe);
        probe.IsVisualNode = true;
        probe.ArrangeOverride(new Rectangle(0, 0, 100, 50));
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.HandleMouseMove(50, 25);

        TextBox.NoteModifierKeyFromEdit(window, NativeConstants.WM_KEYDOWN, 0x10, IntPtr.Zero);

        Assert.Equal(1, probe.Calls);
    }

    [Fact]
    public void AnEditWithNoWindow_DeliversNothing()
    {
        var ex = Record.Exception(() =>
            TextBox.NoteModifierKeyFromEdit((Window?)null, NativeConstants.WM_KEYDOWN, 0x10, IntPtr.Zero)
        );

        Assert.Null(ex);
    }

    [Theory]
    [InlineData(NativeConstants.WM_KEYDOWN, 1)]
    [InlineData(NativeConstants.WM_SYSKEYDOWN, 1)]
    [InlineData(NativeConstants.WM_KEYUP, 1)]
    [InlineData(NativeConstants.WM_SYSKEYUP, 1)]
    [InlineData(NativeConstants.WM_CHAR, 0)]
    [InlineData(NativeConstants.WM_MOUSEMOVE, 0)]
    public void TheEditSubclass_DeliversOnlyKeyMessagesOfARegisteredEdit(uint msg, int expectedCalls)
    {
        var window = new Window { Width = 800, Height = 600 };
        var probe = new Probe { Width = 100, Height = 50 };
        var field = new TextBox { Width = 100, Height = 20 };
        window.Add(probe);
        window.Add(field);
        probe.IsVisualNode = true;
        probe.ArrangeOverride(new Rectangle(0, 0, 100, 50));
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.HandleMouseMove(50, 25);
        var hwnd = new IntPtr(0x7001);
        TextBox.RegisterEditForTest(hwnd, field);
        try
        {
            TextBox.NoteModifierKeyFromEdit(hwnd, msg, 0x10, IntPtr.Zero);
            TextBox.NoteModifierKeyFromEdit(new IntPtr(0x7002), msg, 0x10, IntPtr.Zero); // not an edit of ours
        }
        finally
        {
            TextBox.UnregisterEditForTest(hwnd);
        }

        Assert.Equal(expectedCalls, probe.Calls);
    }
}

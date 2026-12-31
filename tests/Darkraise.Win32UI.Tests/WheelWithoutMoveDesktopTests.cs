using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Support;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// The first wheel turn over a window that appeared under a resting pointer. It moves the real pointer and shows a
/// topmost window for a moment.
/// </summary>
[Collection("RealMouse")]
public sealed class WheelWithoutMoveDesktopTests
{
    private static void Pump(TimeSpan limit, Func<bool> done)
    {
        var deadline = DateTime.UtcNow + limit;
        while (!done() && DateTime.UtcNow < deadline)
        {
            while (NativeMethods.PeekMessageW(out var message, 0, 0, 0, NativeConstants.PM_REMOVE))
                NativeMethods.DispatchMessageW(in message);
            Thread.Sleep(5);
        }
    }

    [RealInputFact]
    public void A_wheel_with_no_move_since_the_window_appeared_scrolls_the_list_under_the_pointer()
    {
        var (routed, scrolled, control) = PerMonitorV2.Run(() =>
        {
            ThemeManager.Initialize();
            var previousOptions = AutomationSettings.Mouse;
            AutomationSettings.Mouse = new MouseOptions { MoveSpeed = 0 };
            var original = Mouse.Position;
            var rest = ScreenInfo.Primary.WorkArea.Center;
            Window? window = null;
            try
            {
                Mouse.Move(rest);
                var list = new ListBox();
                for (var i = 0; i < 200; i++)
                    list.Items.Add($"row {i}");
                window = new Window
                {
                    X = (int)rest.X - 200,
                    Y = (int)rest.Y - 150,
                    Width = 400,
                    Height = 300,
                };
                window.Add(list);
                var arrived = 0;
                var consumed = 0;
                window.WheelRouted += (_, _, handled) =>
                {
                    arrived++;
                    if (handled)
                        consumed++;
                };
                // The suite's ban is for windows on threads without a pump (HwndGuardTests); this thread pumps its own,
                // and the collection runs alone.
                NativeWindow.DisallowHandleCreation = false;
                try
                {
                    window.Show();
                }
                finally
                {
                    NativeWindow.DisallowHandleCreation = true;
                }
                NativeMethods.SetWindowPos(
                    window.Handle,
                    NativeConstants.HWND_TOPMOST,
                    0,
                    0,
                    0,
                    0,
                    NativeConstants.SWP_NOMOVE | NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOACTIVATE
                );
                Pump(TimeSpan.FromMilliseconds(300), () => false);
                Assert.True(NativeMethods.GetCursorPos(out var cursor), "The pointer's position cannot be read.");
                var under = NativeMethods.WindowFromPoint(cursor);
                Assert.Equal(window.Handle, NativeMethods.GetAncestor(under, NativeConstants.GA_ROOT));

                Mouse.Wheel(-1);
                Pump(TimeSpan.FromSeconds(1), () => arrived > 0);
                var first = (arrived, consumed);

                Mouse.Move(cursor.X + 1, cursor.Y);
                Mouse.Wheel(-1);
                Pump(TimeSpan.FromSeconds(1), () => arrived > first.arrived);
                return (first.arrived, first.consumed, arrived - first.arrived);
            }
            finally
            {
                window?.Close();
                Mouse.Move(original);
                AutomationSettings.Mouse = previousOptions;
            }
        });

        Assert.True(control == 1, "Inconclusive: the wheel after a 1 px move did not reach the window either.");
        Assert.True(routed == 1, "Windows did not deliver the wheel before the pointer moved.");
        Assert.True(scrolled == 1, "The window got the wheel, but nothing scrolled.");
    }
}

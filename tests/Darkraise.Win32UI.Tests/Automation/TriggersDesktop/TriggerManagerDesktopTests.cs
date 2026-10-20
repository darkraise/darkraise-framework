using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Interop;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Triggers;
using Darkraise.Win32UI.Automation.Types;
using static Darkraise.Win32UI.Tests.Automation.Triggers.TriggerTesting;

namespace Darkraise.Win32UI.Tests.Automation.TriggersDesktop;

// Presses a key and moves the cursor: an owner-gated run.
[Collection("RealMouse")]
public sealed class TriggerManagerDesktopTests
{
    static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void AHotkey_IsHeardWhileTheLoopWaits()
    {
        using var fired = new ManualResetEventSlim();
        using var manager = new TriggerManager();
        manager.RunAsync();
        manager.AddHotkey(KeyCode.F24, ModifierKeys.None, fired.Set);
        Until(() => manager.IsWaiting, "the wait");

        Keyboard.Press(KeyCode.F24, Token);

        Assert.True(fired.Wait(TimeSpan.FromSeconds(5), Token), "the hotkey never fired");
    }

    [Fact]
    public void AnEdgeTrigger_FiresAfterItsDwell_WhileTheLoopWaits()
    {
        var monitors = ScreenInfo.All.Select(screen => screen.Rect).ToList();
        AutoPoint? target = null;
        foreach (var rect in monitors)
        {
            var point = new AutoPoint(rect.Center.X, rect.Top);
            if (TriggerManager.ZoneAt(point, monitors) == ScreenEdge.Top)
            {
                target = point;
                break;
            }
        }
        Assert.SkipWhen(target is null, "No monitor has a top edge of its own.");

        var home = Mouse.Position;
        using var fired = new ManualResetEventSlim();
        using var manager = new TriggerManager();
        manager.RunAsync();
        var trigger = MouseTrigger.OnEdge(ScreenEdge.Top, fired.Set);
        trigger.Dwell = TimeSpan.FromMilliseconds(300);
        manager.AddMouse(trigger);
        try
        {
            Until(() => manager.IsWaiting, "the wait");
            Mouse.Move(target!.Value, Token);
            InjectMove(1, 0);
            Assert.True(fired.Wait(TimeSpan.FromSeconds(5), Token), "the edge trigger never fired");
        }
        finally
        {
            Mouse.Move(home, Token);
        }
    }

    // SetCursorPos, which Mouse.Move uses, raises no low-level mouse hook event; injected input does.
    static void InjectMove(int dx, int dy) =>
        InputSink.Current.SendInput([
            new INPUT
            {
                Type = NativeConstants.INPUT_MOUSE,
                Union = new INPUTUNION
                {
                    Mouse = new MOUSEINPUT
                    {
                        Dx = dx,
                        Dy = dy,
                        Flags = NativeConstants.MOUSEEVENTF_MOVE,
                    },
                },
            },
        ]);
}

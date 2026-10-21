using System.Collections.Concurrent;
using System.Diagnostics;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Interop;
using Darkraise.Win32UI.Automation.Triggers;

namespace Darkraise.Win32UI.Tests.Automation.Triggers;

[Collection("TriggerManagerThread")]
public class TriggerManagerConcurrencyTests
{
    static void Nothing() { }

    [Fact]
    public void TriggersAddedAndRemovedFromManyThreads_AreLiveFromAddToRemove()
    {
        var hooks = new FakeHooks();
        using var manager = new TriggerManager(new TriggerOptions(), hooks.ToEnvironment());
        manager.RunAsync();
        var failures = new ConcurrentQueue<string>();

        var threads = Enumerable
            .Range(0, 8)
            .Select(index => new Thread(() =>
            {
                try
                {
                    for (var round = 0; round < 50; round++)
                    {
                        var hotkey = manager.AddHotkey(KeyCode.F13, ModifierKeys.None, Nothing);
                        if (!manager.KeyboardHookInstalled)
                            failures.Enqueue($"thread {index}: no keyboard hook after AddHotkey");
                        var mouse = manager.AddMouse(MouseTrigger.OnEdge(ScreenEdge.Top, Nothing));
                        if (!manager.MouseHookInstalled)
                            failures.Enqueue($"thread {index}: no mouse hook after AddMouse");
                        var window = manager.AddWindow(WindowTriggerEvent.Active, _ => { }, className: "NoSuchClass");
                        if (!manager.WinEventHookInstalled)
                            failures.Enqueue($"thread {index}: no WinEvent hook after AddWindow");
                        if (!manager.RemoveHotkey(hotkey) || !manager.RemoveMouse(mouse) || !manager.RemoveWindow(window))
                            failures.Enqueue($"thread {index}: a remove found nothing");
                    }
                }
                catch (Exception ex)
                {
                    failures.Enqueue($"thread {index}: {ex}");
                }
            }))
            .ToList();
        threads.ForEach(thread => thread.Start());
        foreach (var thread in threads)
            Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "a thread did not finish");

        Assert.Empty(failures);
        Assert.Equal(0, hooks.LiveTotal);
        Assert.False(manager.KeyboardHookInstalled);
        Assert.False(manager.MouseHookInstalled);
        Assert.False(manager.WinEventHookInstalled);
    }

    [Fact]
    public void ALongLivedManagerWithRealHooks_LeaksNoHandles()
    {
        using var manager = new TriggerManager();
        manager.RunAsync();

        void Cycle()
        {
            var hotkey = manager.AddHotkey(KeyCode.F24, ModifierKeys.Ctrl | ModifierKeys.Shift | ModifierKeys.Alt, Nothing);
            var mouse = manager.AddMouse(MouseTrigger.OnEdge(ScreenEdge.Top, Nothing));
            Assert.True(manager.RemoveHotkey(hotkey));
            Assert.True(manager.RemoveMouse(mouse));
        }

        for (var i = 0; i < 20; i++)
            Cycle();
        var handles = HandleCount();

        for (var i = 0; i < 300; i++)
            Cycle();

        Assert.InRange(HandleCount() - handles, int.MinValue, 50);
        Assert.False(manager.KeyboardHookInstalled);
        Assert.False(manager.MouseHookInstalled);
    }

    [Fact]
    public void ManyManagersStartedAndDisposed_LeaveNoThreadsHandlesOrWindows()
    {
        static nint StartAndDispose()
        {
            var manager = new TriggerManager();
            manager.AddHotkey(KeyCode.F24, ModifierKeys.Ctrl | ModifierKeys.Shift | ModifierKeys.Alt, Nothing);
            manager.RunAsync();
            var window = manager.DisplayWindow;
            manager.Dispose();
            return window;
        }

        for (var i = 0; i < 5; i++)
            StartAndDispose();
        var threads = ThreadCount();
        var handles = HandleCount();

        var windows = Enumerable.Range(0, 40).Select(_ => StartAndDispose()).ToList();

        Assert.All(windows, window => Assert.False(NativeMethods.IsWindow(window)));
        Assert.InRange(ThreadCount() - threads, int.MinValue, 10);
        Assert.InRange(HandleCount() - handles, int.MinValue, 50);
    }

    static int HandleCount()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        using var process = Process.GetCurrentProcess();
        return process.HandleCount;
    }

    static int ThreadCount()
    {
        using var process = Process.GetCurrentProcess();
        return process.Threads.Count;
    }
}

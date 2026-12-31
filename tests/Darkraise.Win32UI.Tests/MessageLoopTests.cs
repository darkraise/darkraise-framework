namespace Darkraise.Win32UI.Tests;

using System.ComponentModel;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

[Collection("MessageLoop")]
public class MessageLoopTests
{
    [Fact]
    public void Binding_PushesSynchronously_WhenLoopInitializedButNotPumping()
    {
        MessageLoop.Initialize();

        var vm = new BindableSource { Value = "initial" };
        string? received = null;
        using var binding = new Darkraise.Win32UI.Binding.Binding<BindableSource, string>(vm, v => v.Value, v => received = v);

        // A source change from a non-UI thread: without a running pump, the binding must
        // push synchronously instead of queueing to a pump that will never drain.
        var thread = new Thread(() => vm.Value = "updated");
        thread.Start();
        thread.Join();

        Assert.Equal("updated", received);
    }

    private sealed class BindableSource : INotifyPropertyChanged
    {
        private string _value = "";

        public string Value
        {
            get => _value;
            set
            {
                _value = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    [Fact]
    public void SyncContext_Post_QueuesWork_ExecutedOnDrain()
    {
        var ctx = new Win32UISynchronizationContext();
        var ran = false;

        ctx.Post(_ => ran = true, null);

        Assert.False(ran);
        MessageLoop.ProcessInvokeQueue();
        Assert.True(ran);
    }

    [Fact]
    public void SyncContext_CreateCopy_ReturnsWin32UIContext()
    {
        var ctx = new Win32UISynchronizationContext();

        Assert.IsType<Win32UISynchronizationContext>(ctx.CreateCopy());
    }

    // MessageLoop is static process state, so the initialize/stop lifecycle is exercised
    // as one sequenced test — separate [Fact]s could observe each other's thread affinity.
    [Fact]
    public void Lifecycle_InitializeInstallsContext_StopRejectsMarshaling_ReinitializeRecovers()
    {
        // A sibling fact may already have initialized or stopped the static loop. Start from that
        // state on purpose, then reset, so the sequence below holds in any test order.
        MessageLoop.Initialize();
        MessageLoop.NotifyStopped();
        MessageLoop.ResetForTest();
        try
        {
            // Before Initialize: cross-thread marshaling has nobody to pump it — must throw, not deadlock.
            Assert.False(MessageLoop.IsInitialized);
            Assert.IsType<InvalidOperationException>(InvokeFromBackgroundThread());

            // Initialize marks this thread as the UI thread and installs the SynchronizationContext.
            MessageLoop.Initialize();
            Assert.True(MessageLoop.IsInitialized);
            Assert.True(MessageLoop.CheckAccess());
            Assert.IsType<Win32UISynchronizationContext>(SynchronizationContext.Current);

            // Idempotent: a second Initialize must not throw or steal thread affinity.
            MessageLoop.Initialize();
            Assert.True(MessageLoop.CheckAccess());

            // Send on the UI thread runs inline.
            var sent = false;
            SynchronizationContext.Current!.Send(_ => sent = true, null);
            Assert.True(sent);

            // After the pump stops, cross-thread marshaling must throw, not deadlock.
            MessageLoop.NotifyStopped();
            Assert.IsType<InvalidOperationException>(InvokeFromBackgroundThread());

            // Re-initialize recovers.
            MessageLoop.Initialize();
            Assert.True(MessageLoop.CheckAccess());
        }
        finally
        {
            // Leaves the loop usable for any later test, whichever assertion failed.
            MessageLoop.Initialize();
        }
    }

    // The drain-slicing tests use DrainYieldHookForTest to stand in for "a pump is running and a
    // continuation timer was scheduled" — the test host must not create a pump — and then call
    // ContinueDrain() where production's WM_TIMER would. Every action sleeps past the one-frame
    // budget so the yield decision is deterministic, not a race against the clock.
    [Fact]
    public void InvokeQueue_OverBudgetBatch_YieldsBetweenSlices_RunsAllExactlyOnceInOrder()
    {
        var ran = new List<int>();
        try
        {
            MessageLoop.DrainYieldHookForTest = () => true;
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                MessageLoop.BeginInvoke(() =>
                {
                    ran.Add(idx);
                    Thread.Sleep(25); // each action alone exceeds the ~16.7ms budget
                });
            }

            MessageLoop.ProcessInvokeQueue();
            int afterFirstSlice = ran.Count;
            Assert.InRange(afterFirstSlice, 1, 3); // progress, but NOT the whole batch in one dispatch

            // Stale WM_INVOKE messages arriving during the yield must not start another slice.
            MessageLoop.ProcessInvokeQueue();
            Assert.Equal(afterFirstSlice, ran.Count);

            // The continuation (WM_TIMER in production) resumes until the queue is empty.
            for (int guard = 0; guard < 10 && ran.Count < 4; guard++)
                MessageLoop.ContinueDrain();

            Assert.Equal(new[] { 0, 1, 2, 3 }, ran);
        }
        finally
        {
            MessageLoop.DrainYieldHookForTest = null;
            MessageLoop.ContinueDrain(); // unlatch and flush, whatever the test left behind
        }
    }

    [Fact]
    public void InvokeQueue_PostsDuringSlicedDrain_AppendInOrder_AndAllEventuallyRun()
    {
        var ran = new List<string>();
        try
        {
            MessageLoop.DrainYieldHookForTest = () => true;
            MessageLoop.BeginInvoke(() =>
            {
                ran.Add("a");
                MessageLoop.BeginInvoke(() => ran.Add("c")); // posted mid-drain: lands behind b
                Thread.Sleep(25);
            });
            MessageLoop.BeginInvoke(() =>
            {
                ran.Add("b");
                Thread.Sleep(25);
            });

            MessageLoop.ProcessInvokeQueue();
            for (int guard = 0; guard < 10 && ran.Count < 3; guard++)
                MessageLoop.ContinueDrain();

            Assert.Equal(new[] { "a", "b", "c" }, ran);
        }
        finally
        {
            MessageLoop.DrainYieldHookForTest = null;
            MessageLoop.ContinueDrain();
        }
    }

    // Headless consumers (this suite above all) post work and call ProcessInvokeQueue once with no
    // pump running. With nothing to service a continuation, the budget must not apply: one call
    // still runs everything, no matter how slow the batch.
    [Fact]
    public void InvokeQueue_WithoutRunningPump_DrainsFullySynchronously()
    {
        MessageLoop.Initialize(); // dispatcher window may exist — only a running pump permits a yield
        Assert.False(MessageLoop.IsRunning);
        var ran = new List<int>();
        for (int i = 0; i < 3; i++)
        {
            int idx = i;
            MessageLoop.BeginInvoke(() =>
            {
                ran.Add(idx);
                Thread.Sleep(25);
            });
        }

        MessageLoop.ProcessInvokeQueue();

        Assert.Equal(new[] { 0, 1, 2 }, ran);
    }

    [Fact]
    public void InvokeQueue_HandledException_RoutesToHandler_AndKeepsDraining()
    {
        var seen = new List<Exception>();
        EventHandler<DispatchExceptionEventArgs> handler = (_, e) =>
        {
            seen.Add(e.Exception);
            e.Handled = true;
        };
        MessageLoop.UnhandledDispatchException += handler;
        try
        {
            var secondRan = false;
            MessageLoop.BeginInvoke(() => throw new InvalidOperationException("boom"));
            MessageLoop.BeginInvoke(() => secondRan = true);

            MessageLoop.ProcessInvokeQueue();

            Assert.Single(seen);
            Assert.True(secondRan);
            MessageLoop.RethrowPendingDispatchException(); // handled — nothing pending
        }
        finally
        {
            MessageLoop.UnhandledDispatchException -= handler;
        }
    }

    // Windows calls an EDIT's subclass procedure, and an exception that left it would end the process.
    [Fact]
    public void AnExceptionInAnEditsProcedure_RoutesToHandler()
    {
        var hwnd = new IntPtr(0x7003);
        var field = new TextBox { HostKeyUp = _ => throw new InvalidOperationException("boom") };
        var seen = new List<Exception>();
        EventHandler<DispatchExceptionEventArgs> handler = (_, e) =>
        {
            seen.Add(e.Exception);
            e.Handled = true;
        };
        MessageLoop.UnhandledDispatchException += handler;
        TextBox.RegisterEditForTest(hwnd, field);
        try
        {
            Assert.Equal(IntPtr.Zero, TextBox.EditSubclassProc(hwnd, NativeConstants.WM_KEYUP, 0x41, IntPtr.Zero));
        }
        finally
        {
            TextBox.UnregisterEditForTest(hwnd);
            MessageLoop.UnhandledDispatchException -= handler;
        }

        Assert.Equal("boom", Assert.Single(seen).Message);
    }

    [Fact]
    public void InvokeQueue_UnhandledException_IsStored_AndRethrownOnce()
    {
        MessageLoop.BeginInvoke(() => throw new InvalidOperationException("fatal"));

        MessageLoop.ProcessInvokeQueue();

        var ex = Record.Exception(MessageLoop.RethrowPendingDispatchException);
        Assert.IsType<InvalidOperationException>(ex);
        Assert.Equal("fatal", ex.Message);
        MessageLoop.RethrowPendingDispatchException(); // cleared after rethrow — must not throw again
    }

    // The startup window — Initialize() has run, Run() has not — reads as "not running" exactly like a
    // stopped pump, but the work queued in it IS deliverable. Aborting there killed a real app's
    // debounced settings save (a thread-pool callback marshaling in while the shell was still
    // activating) whenever startup outlasted the poll.
    [Fact]
    public void Invoke_DuringStartupWindow_WaitsForThePump_ButStillFailsFastWithNonePromised()
    {
        MessageLoop.Initialize();

        // No pump promised: a host that will never pump must keep failing fast, not hang.
        Assert.IsType<InvalidOperationException>(InvokeFromBackgroundThread());

        MessageLoop.NotifyPumpPending();
        try
        {
            var ran = false;
            Exception? captured = null;
            var caller = new Thread(() => captured = Record.Exception(() => MessageLoop.Invoke(() => ran = true)));
            caller.Start();

            // Past the 250ms poll that used to abort here, with nothing draining the queue yet.
            Thread.Sleep(400);
            Assert.False(ran);
            Assert.True(caller.IsAlive);

            // Stands in for the WM_INVOKE dispatch the starting pump makes.
            MessageLoop.ProcessInvokeQueue();

            Assert.True(caller.Join(TimeSpan.FromSeconds(5)));
            Assert.Null(captured);
            Assert.True(ran);
        }
        finally
        {
            MessageLoop.NotifyPumpAbandoned();
        }
    }

    // A UI thread that exits without stopping the pump takes the dispatcher window with it; the next
    // UI thread must get a window of its own, or every BeginInvoke posts to a destroyed one.
    [Fact]
    public void SecondInitializeOnNewThread_ProcessesBeginInvoke()
    {
        MessageLoop.ResetForTest();
        try
        {
            RunOnStaThread(MessageLoop.Initialize);
            var ran = false;
            RunOnStaThread(() =>
            {
                MessageLoop.Initialize();
                MessageLoop.BeginInvoke(() =>
                {
                    ran = true;
                    MessageLoop.Exit(0);
                });
                MessageLoop.Run();
            });

            Assert.True(ran);
        }
        finally
        {
            MessageLoop.Initialize();
        }
    }

    // Windows may hand the dead dispatcher's HWND to another thread's window before the next Initialize.
    [Fact]
    public void Initialize_TreatsALiveHwndOwnedByAnotherThread_AsDead()
    {
        MessageLoop.ResetForTest();
        try
        {
            RunOnStaThread(MessageLoop.Initialize);
            MessageLoop.IsWindowForTest = _ => true;
            MessageLoop.WindowThreadForTest = _ => uint.MaxValue;
            var ran = false;
            RunOnStaThread(() =>
            {
                MessageLoop.Initialize();
                MessageLoop.BeginInvoke(() =>
                {
                    ran = true;
                    MessageLoop.Exit(0);
                });
                MessageLoop.Run();
            });

            Assert.True(ran);
        }
        finally
        {
            MessageLoop.IsWindowForTest = null;
            MessageLoop.WindowThreadForTest = null;
            MessageLoop.Initialize();
        }
    }

    // Background, so a pump that never sees its quit cannot outlive the test host.
    private static void RunOnStaThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => failure = Record.Exception(action)) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)), "The STA thread did not finish within 5 s.");
        Assert.Null(failure);
    }

    // A dedicated thread, not Task.Run: blocking on an unstarted task can inline it onto the
    // blocking (UI) thread, where Invoke legitimately runs the action instead of throwing.
    private static Exception? InvokeFromBackgroundThread()
    {
        Exception? captured = null;
        var thread = new Thread(() => captured = Record.Exception(() => MessageLoop.Invoke(() => { })));
        thread.Start();
        thread.Join();
        return captured;
    }
}

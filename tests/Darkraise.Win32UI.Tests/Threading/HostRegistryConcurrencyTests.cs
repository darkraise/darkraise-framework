namespace Darkraise.Win32UI.Tests.Threading;

using System.Collections.Concurrent;
using System.ComponentModel;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class HostRegistryConcurrencyCollectionDefinition
{
    public const string Name = "HostRegistryConcurrency";
}

/// <summary>
/// The process-wide registries an HWND-free control path writes, driven from several threads at once: a
/// host's tests build controls on many test threads, each tree on its own thread. Serial so the global counts
/// these tests assert on see no other test's writes.
/// </summary>
[Collection(HostRegistryConcurrencyCollectionDefinition.Name)]
public sealed class HostRegistryConcurrencyTests
{
    private const int Threads = 8;

    public HostRegistryConcurrencyTests() => ThemeManager.Initialize();

    [Fact]
    public void A1_bindings_on_eight_threads_stay_tracked_until_disposal()
    {
        for (int round = 0; round < 20; round++)
        {
            int trackedBefore = BindingExtensions.TrackedControlCountForTest;
            var controls = new Label[Threads][];
            try
            {
                RunOnThreads(t =>
                {
                    var built = new Label[200];
                    controls[t] = built;
                    for (int i = 0; i < built.Length; i++)
                    {
                        var source = new Source();
                        built[i] = new Label().BindText(source, s => s.Name).BindVisibility(source, s => s.Shown);
                    }
                    for (int i = 0; i < built.Length; i += 2)
                        built[i].Dispose();
                });

                foreach (var built in controls)
                {
                    for (int i = 0; i < built.Length; i++)
                        Assert.Equal(i % 2 == 0 ? 0 : 2, BindingExtensions.TrackedBindingCountForTest(built[i]));
                }
            }
            finally
            {
                foreach (var built in controls)
                {
                    if (built is null)
                        continue;
                    foreach (var label in built)
                        label?.Dispose();
                }
            }
            foreach (var built in controls)
            {
                foreach (var label in built)
                    Assert.Equal(0, BindingExtensions.TrackedBindingCountForTest(label));
            }
            Assert.Equal(trackedBefore, BindingExtensions.TrackedControlCountForTest);
        }
    }

    [Fact]
    public void A2_concurrent_invalidations_advance_the_generation_by_exactly_n()
    {
        int start = Control.HostSurfaceGeneration;

        RunOnThreads(_ =>
        {
            for (int i = 0; i < 10_000; i++)
                Control.InvalidateHostSurfaces();
        });

        Assert.Equal(start + Threads * 10_000, Control.HostSurfaceGeneration);
    }

    [Fact]
    public void A3_template_registrations_race_with_lookups()
    {
        var register = typeof(DataTemplateBinder).GetMethod(nameof(DataTemplateBinder.RegisterAot))!;
        var readerKeys = Enumerable.Range(Threads * 50, 4).Select(ProbePair).ToArray();
        foreach (var (vm, view) in readerKeys)
            register.MakeGenericMethod(vm, view).Invoke(null, null);

        RunWritersAndReaders(
            Threads,
            t =>
            {
                for (int k = 50 * t; k < 50 * t + 50; k++)
                {
                    var (vm, view) = ProbePair(k);
                    register.MakeGenericMethod(vm, view).Invoke(null, null);
                }
            },
            () =>
            {
                foreach (var (vm, view) in readerKeys)
                {
                    Assert.Equal(view, DataTemplateBinder.GetViewType(vm));
                    var first = DataTemplateBinder.CreateRegisteredViewWithInstance(
                        (DarkraiseScreen)Activator.CreateInstance(vm)!
                    );
                    var second = DataTemplateBinder.CreateRegisteredViewWithInstance(
                        (DarkraiseScreen)Activator.CreateInstance(vm)!
                    );
                    Assert.IsType(view, first.View);
                    Assert.IsType(view, second.View);
                    Assert.NotSame(first.View, second.View);
                }
            }
        );

        for (int k = 0; k < Threads * 50 + 4; k++)
        {
            var (vm, view) = ProbePair(k);
            Assert.Equal(view, DataTemplateBinder.GetViewType(vm));
            var created = DataTemplateBinder.CreateRegisteredViewWithInstance((DarkraiseScreen)Activator.CreateInstance(vm)!);
            Assert.IsType(view, created.View);
        }
    }

    [Fact]
    public void Main_window_writes_from_eight_threads_leave_one_of_the_written_windows()
    {
        var previous = Window.MainWindow;
        var windows = Enumerable.Range(0, Threads).Select(_ => new Window()).ToArray();
        try
        {
            RunOnThreads(t =>
            {
                for (int i = 0; i < 1_000; i++)
                {
                    Window.MainWindow = windows[t];
                    var seen = Window.MainWindow;
                    Assert.True(seen is null || seen == previous || windows.Contains(seen));
                }
            });

            Assert.Contains(Window.MainWindow, windows);
        }
        finally
        {
            Window.MainWindow = previous;
        }
    }

    [Fact]
    public void Toasts_shown_and_removed_on_eight_threads_leave_an_exact_active_count()
    {
        int before = Toast.ActiveCountForTest;
        var owners = new Window[Threads];
        try
        {
            RunOnThreads(t =>
            {
                var window = new Window { Width = 800, Height = 600 };
                owners[t] = window;
                var shown = new Toast[50];
                for (int i = 0; i < shown.Length; i++)
                    shown[i] = Toast.Show(window, "toast", $"{t}/{i}", duration: TimeSpan.Zero)!;
                for (int i = 0; i < shown.Length; i += 2)
                    window.Remove(shown[i]);
            });

            Assert.Equal(before + Threads * 25, Toast.ActiveCountForTest);
        }
        finally
        {
            RunOnThreads(t => RemoveToasts(owners[t]));
        }
        Assert.Equal(before, Toast.ActiveCountForTest);
    }

    [Fact]
    public void Toast_stacks_adopted_and_detached_on_eight_threads_leave_an_exact_registry()
    {
        int before = ToastStack.RegistryCountForTest;
        var previous = Toast.StackBehavior;
        Toast.StackBehavior = ToastStackBehavior.Stack;
        var owners = new Window[Threads];
        try
        {
            RunOnThreads(t =>
            {
                var window = new Window { Width = 800, Height = 600 };
                window.SetFrameSchedulerForTest(new FrameScheduler(window));
                window.SimulateHandleCreatedForTest();
                owners[t] = window;
                foreach (var corner in Enum.GetValues<NotificationPosition>())
                {
                    for (int i = 0; i < 10; i++)
                        Toast.Show(window, "toast", $"{t}/{corner}/{i}", duration: TimeSpan.Zero, position: corner);
                }
            });

            Assert.Equal(before + Threads * Enum.GetValues<NotificationPosition>().Length, ToastStack.RegistryCountForTest);
        }
        finally
        {
            Toast.StackBehavior = previous;
            RunOnThreads(t => RemoveToasts(owners[t]));
        }
        Assert.Equal(before, ToastStack.RegistryCountForTest);
    }

    [Fact]
    public void Banners_whose_show_fails_on_eight_threads_leave_no_registry_entry()
    {
        var before = NotificationBanner.LiveBanners.ToArray();
        var added = Array.Empty<NotificationBanner>();
        try
        {
            RunWritersAndReaders(
                2,
                t =>
                {
                    // The host-test HWND ban fails the show at the window-creation step.
                    for (int i = 0; i < 25; i++)
                        Assert.Throws<InvalidOperationException>(() => NotificationBanner.Show("banner", $"{t}/{i}"));
                },
                () => _ = NotificationBanner.LiveBanners.Count
            );

            added = NotificationBanner.LiveBanners.Except(before).Cast<NotificationBanner>().ToArray();
            Assert.Empty(added);
        }
        finally
        {
            foreach (var banner in added)
                banner.Dismiss();
        }
    }

    [Fact]
    public void Popovers_whose_open_fails_on_eight_threads_leave_no_open_stack_entry()
    {
        var opened = new ProbePopover[Threads][];
        try
        {
            RunOnThreads(t =>
            {
                var mine = new ProbePopover[25];
                opened[t] = mine;
                for (int i = 0; i < mine.Length; i++)
                {
                    mine[i] = new ProbePopover(dismissOthers: false);
                    // The host-test HWND ban fails the open at the window-creation step.
                    Assert.Throws<InvalidOperationException>(mine[i].OpenNow);
                    _ = Popover.OpenPopovers.Count;
                }
            });

            var all = opened.SelectMany(p => p).ToArray();
            Assert.DoesNotContain(Popover.OpenPopovers, p => all.Contains(p));
            Assert.All(all, p => Assert.False(p.IsOpen));
        }
        finally
        {
            foreach (var popover in opened.SelectMany(p => p ?? []))
                popover?.CloseNow();
        }
    }

    [Fact]
    public void Banners_registered_on_eight_threads_are_tracked_until_dismissed()
    {
        var before = NotificationBanner.LiveBanners.ToArray();
        var made = new NotificationBanner[Threads][];
        try
        {
            RunWritersAndReaders(
                2,
                t =>
                {
                    var mine = new NotificationBanner[25];
                    made[t] = mine;
                    for (int i = 0; i < mine.Length; i++)
                    {
                        mine[i] = NotificationBanner.NewForTest();
                        mine[i].RegisterForTest();
                    }
                },
                () => _ = NotificationBanner.LiveBanners.Count
            );

            Assert.Equal(Threads * 25, NotificationBanner.LiveBanners.Except(before).Count());
        }
        finally
        {
            RunOnThreads(t =>
            {
                foreach (var banner in made[t] ?? [])
                    banner?.Dismiss();
            });
        }

        Assert.Equal(before, NotificationBanner.LiveBanners.ToArray());
    }

    [Fact]
    public void Popovers_put_on_the_open_stack_on_eight_threads_leave_it_when_closed()
    {
        var opened = new ProbePopover[Threads][];
        try
        {
            RunOnThreads(t =>
            {
                var mine = new ProbePopover[25];
                opened[t] = mine;
                for (int i = 0; i < mine.Length; i++)
                {
                    mine[i] = new ProbePopover(dismissOthers: false);
                    mine[i].OpenOnStackForTest();
                    _ = Popover.OpenPopovers.Count;
                }
            });

            var all = opened.SelectMany(p => p).ToArray();
            Assert.All(all, p => Assert.Contains(p, Popover.OpenPopovers));
        }
        finally
        {
            RunOnThreads(t =>
            {
                foreach (var popover in opened[t] ?? [])
                {
                    popover?.CloseNow();
                    _ = Popover.OpenPopovers.Count;
                }
            });
        }

        var closed = opened.SelectMany(p => p).ToArray();
        Assert.DoesNotContain(Popover.OpenPopovers, p => closed.Contains(p));
    }

    [Fact]
    public void A_popover_opening_on_one_thread_closes_its_own_threads_popovers_and_leaves_another_threads_open()
    {
        ProbePopover? other = null;
        RunOnThreads(
            1,
            _ =>
            {
                other = new ProbePopover(dismissOthers: false);
                other.OpenOnStackForTest();
            }
        );
        var own = new ProbePopover(dismissOthers: false);
        own.OpenOnStackForTest();
        var opener = new ProbePopover(dismissOthers: true);
        try
        {
            // The open dismisses this thread's popovers, then the HWND ban fails it at the window step.
            Assert.Throws<InvalidOperationException>(opener.OpenNow);

            Assert.Contains(other!, Popover.OpenPopovers);
            Assert.DoesNotContain(own, Popover.OpenPopovers);
            Assert.False(own.IsOpen);
        }
        finally
        {
            own.CloseNow();
            other!.CloseNow();
        }
    }

    [Fact]
    public void Capture_arbiter_registrations_on_eight_threads_leave_the_exact_live_set()
    {
        var arbiter = new PopupCaptureArbiter();
        RunWritersAndReaders(
            4,
            t =>
            {
                for (int i = 0; i < 200; i++)
                {
                    Action<bool> handler = _ => { };
                    arbiter.AppActivationChanged += handler;
                    arbiter.Register(Handle(t, i));
                    arbiter.AppActivationChanged -= handler;
                }
                for (int i = 0; i < 200; i += 2)
                    arbiter.Unregister(Handle(t, i));
            },
            () =>
            {
                _ = arbiter.LivePopups.Sum(h => (long)h);
                _ = arbiter.Topmost;
                _ = arbiter.ShouldReclaim(1, 2);
            }
        );

        var expected = Enumerable
            .Range(0, Threads)
            .SelectMany(t => Enumerable.Range(0, 200).Where(i => i % 2 == 1).Select(i => Handle(t, i)))
            .Order()
            .ToArray();
        Assert.Equal(expected, arbiter.LivePopups.Order().ToArray());

        static IntPtr Handle(int thread, int index) => thread * 1_000 + index + 1;
    }

    [Fact]
    public void Tooltip_closes_on_eight_threads_publish_a_close_tick()
    {
        Tooltip.ResetWarmChainForTest();
        long start = Environment.TickCount64;
        try
        {
            RunWritersAndReaders(
                2,
                _ =>
                {
                    for (int i = 0; i < 200; i++)
                    {
                        var tooltip = new Tooltip();
                        tooltip.MarkOpenForTest();
                        ((IDismissibleOverlay)tooltip).DismissForEscape();
                    }
                },
                // The readers add contention only: a 64-bit host reads an aligned long whole, so no reader assertion
                // could show a missing Volatile there.
                () => _ = Tooltip.LastWarmCloseTickForTest
            );

            Assert.InRange(Tooltip.LastWarmCloseTickForTest, start, Environment.TickCount64);
        }
        finally
        {
            Tooltip.ResetWarmChainForTest();
        }
    }

    [Fact]
    public void Dialog_shown_subscriptions_on_eight_threads_leave_exactly_the_kept_handlers()
    {
        var calls = new int[Threads * 100];
        var handlers = new Action<Window>[calls.Length];
        var counted = new Window();
        var churn = new Window();
        for (int k = 0; k < handlers.Length; k++)
        {
            int slot = k;
            handlers[k] = shown =>
            {
                if (shown == counted)
                    Interlocked.Increment(ref calls[slot]);
            };
        }
        try
        {
            RunWritersAndReaders(
                2,
                t =>
                {
                    for (int k = t * 100; k < t * 100 + 100; k++)
                        ThemedDialogs.Shown += handlers[k];
                    for (int k = t * 100; k < t * 100 + 100; k += 2)
                        ThemedDialogs.Shown -= handlers[k];
                },
                () => ThemedDialogs.RaiseShown(churn)
            );

            ThemedDialogs.RaiseShown(counted);

            Assert.Equal(Enumerable.Range(0, calls.Length).Select(k => k % 2).ToArray(), calls);
        }
        finally
        {
            foreach (var handler in handlers)
                ThemedDialogs.Shown -= handler;
        }
    }

    [Fact]
    public void Zoom_coordinator_installed_from_eight_threads_subscribes_once()
    {
        bool wasInstalled = UiZoomCoordinator.IsInstalledForTest;
        try
        {
            for (int round = 0; round < 200; round++)
            {
                UiZoomCoordinator.UninstallForTest();
                int subscribers = UiZoom.ChangedSubscriberCountForTest;

                RunOnThreads(_ => UiZoomCoordinator.EnsureInstalled());

                Assert.Equal(subscribers + 1, UiZoom.ChangedSubscriberCountForTest);
            }
        }
        finally
        {
            UiZoomCoordinator.UninstallForTest();
            if (wasInstalled)
                UiZoomCoordinator.EnsureInstalled();
        }
    }

    [Fact]
    public void Draml_registrations_on_eight_threads_race_with_lookups()
    {
        var setters = new Dictionary<string, DramlSetter>();
        try
        {
            RunWritersAndReaders(
                Threads,
                t =>
                {
                    for (int i = 0; i < 50; i++)
                    {
                        DramlRegistry.RegisterElement($"Probe{t}_{i}", () => new Panel(), setters);
                        DramlRegistry.RegisterMarkupExtension($"Probe{t}_{i}", _ => { });
                    }
                },
                () =>
                {
                    Assert.NotNull(DramlRegistry.Find("Stack"));
                    Assert.NotNull(DramlRegistry.FindExtension("Token"));
                    Assert.Contains("Bind", DramlRegistry.ExtensionNames.ToArray());
                }
            );

            for (int t = 0; t < Threads; t++)
            {
                for (int i = 0; i < 50; i++)
                {
                    Assert.NotNull(DramlRegistry.Find($"Probe{t}_{i}"));
                    Assert.NotNull(DramlRegistry.FindExtension($"Probe{t}_{i}"));
                }
            }
        }
        finally
        {
            RunOnThreads(t =>
            {
                for (int i = 0; i < 50; i++)
                {
                    DramlRegistry.UnregisterElement($"Probe{t}_{i}");
                    DramlRegistry.UnregisterMarkupExtension($"Probe{t}_{i}");
                }
            });
        }
        for (int t = 0; t < Threads; t++)
        {
            for (int i = 0; i < 50; i++)
                Assert.Null(DramlRegistry.Find($"Probe{t}_{i}"));
        }
    }

    private static void RemoveToasts(Window? window)
    {
        if (window is null)
            return;
        foreach (var toast in window.Children.OfType<Toast>().ToArray())
            window.Remove(toast);
    }

    private static void RunOnThreads(Action<int> body) => RunOnThreads(Threads, body);

    // Eight writers run once each; each reader runs at least once and loops until every writer has returned, failed
    // or not.
    private static void RunWritersAndReaders(int readers, Action<int> writer, Action reader)
    {
        int writersLeft = Threads;
        RunOnThreads(
            Threads + readers,
            t =>
            {
                if (t >= Threads)
                {
                    do reader();
                    while (Volatile.Read(ref writersLeft) > 0);
                    return;
                }
                try
                {
                    writer(t);
                }
                finally
                {
                    Interlocked.Decrement(ref writersLeft);
                }
            }
        );
    }

    // Every thread waits on one barrier, so the bodies overlap; the first failure is rethrown on the test thread.
    private static void RunOnThreads(int count, Action<int> body)
    {
        var failures = new ConcurrentQueue<Exception>();
        using var barrier = new Barrier(count);
        var threads = Enumerable
            .Range(0, count)
            .Select(t => new Thread(() =>
            {
                try
                {
                    barrier.SignalAndWait();
                    body(t);
                }
                catch (Exception ex)
                {
                    failures.Enqueue(ex);
                }
            })
            {
                // A worker stuck in a deadlock must not keep the test host alive after the Join assertion fails.
                IsBackground = true,
            })
            .ToArray();
        foreach (var thread in threads)
            thread.Start();
        foreach (var thread in threads)
            Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "a worker thread did not finish in 60 s");
        if (failures.TryDequeue(out var first))
            throw new AggregateException(failures.Prepend(first));
    }

    private static readonly Type[] _markers =
    [
        typeof(M0),
        typeof(M1),
        typeof(M2),
        typeof(M3),
        typeof(M4),
        typeof(M5),
        typeof(M6),
        typeof(M7),
    ];

    private static (Type ViewModel, Type View) ProbePair(int combination)
    {
        Type[] args = [_markers[combination / 64], _markers[combination / 8 % 8], _markers[combination % 8]];
        return (typeof(ProbeVm<,,>).MakeGenericType(args), typeof(ProbeView<,,>).MakeGenericType(args));
    }

    private sealed class M0;

    private sealed class M1;

    private sealed class M2;

    private sealed class M3;

    private sealed class M4;

    private sealed class M5;

    private sealed class M6;

    private sealed class M7;

    public sealed class ProbeVm<TA, TB, TC> : DarkraiseScreen;

    public sealed class ProbeView<TA, TB, TC> : ViewBase<ProbeVm<TA, TB, TC>>
    {
        protected override Control BuildView(ProbeVm<TA, TB, TC> vm) => new Panel();
    }

    private sealed class ProbePopover(bool dismissOthers) : Popover
    {
        protected override bool DismissesOtherPopoversOnOpen => dismissOthers;

        public void OpenNow() => Open();

        public void CloseNow() => Close();
    }

    private sealed class Source : INotifyPropertyChanged
    {
        public string Name { get; } = "x";

        public bool Shown { get; } = true;

        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { }
        }
    }
}

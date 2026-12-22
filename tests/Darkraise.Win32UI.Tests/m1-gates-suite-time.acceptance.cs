namespace Darkraise.Win32UI.Tests;

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Reflection;
using Darkraise.Dialogs;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;

// Acceptance tests for docs/dforge/specs/2026-12-04-m1-gates-suite-time-design.md, framework half (A1, A2, A3, A19, A26).
// Written from the spec's statements alone. This collection never runs beside another one: A2's counter is shared by
// every reparent in the parallel classes.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class M1GatesAcceptanceCollectionDefinition
{
    public const string Name = "M1GatesAcceptance";
}

[Collection(M1GatesAcceptanceCollectionDefinition.Name)]
public sealed class M1GatesSuiteTimeAcceptanceTests
{
    private const int Threads = 8;

    public M1GatesSuiteTimeAcceptanceTests() => ThemeManager.Initialize();

    private sealed class Src : INotifyPropertyChanged
    {
        public string Name { get; } = "x";

        public bool Shown { get; } = true;

        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { }
        }
    }

    [Fact]
    public void a1_bindings_on_eight_threads_are_tracked_until_each_control_is_disposed()
    {
        for (int round = 0; round < 10; round++)
        {
            int baseline = BindingExtensions.TrackedControlCountForTest;
            var made = new Label[Threads][];
            var disposedHalf = new bool[Threads];
            try
            {
                RunOnThreads(
                    Threads,
                    t =>
                    {
                        var mine = new Label[150];
                        made[t] = mine;
                        for (int i = 0; i < mine.Length; i++)
                        {
                            var source = new Src();
                            mine[i] = new Label().BindText(source, s => s.Name).BindVisibility(source, s => s.Shown);
                        }
                        for (int i = 0; i < mine.Length; i += 2)
                            mine[i].Dispose();
                        disposedHalf[t] = true;
                    }
                );

                foreach (var mine in made)
                {
                    for (int i = 0; i < mine.Length; i++)
                    {
                        int tracked = BindingExtensions.TrackedBindingCountForTest(mine[i]);
                        if (i % 2 == 0)
                            Assert.Equal(0, tracked);
                        else
                            Assert.True(tracked > 0, "a live control lost its tracked bindings");
                    }
                }
            }
            finally
            {
                foreach (var mine in made.Where(m => m is not null))
                foreach (var label in mine)
                    label?.Dispose();
            }
            foreach (var mine in made)
            foreach (var label in mine)
                Assert.Equal(0, BindingExtensions.TrackedBindingCountForTest(label));
            Assert.Equal(baseline, BindingExtensions.TrackedControlCountForTest);
        }
    }

    [Fact]
    public void a2_n_invalidations_from_several_threads_advance_the_generation_by_exactly_n()
    {
        const int PerThread = 20_000;
        int start = Control.HostSurfaceGeneration;

        RunOnThreads(
            Threads,
            _ =>
            {
                for (int i = 0; i < PerThread; i++)
                    Control.InvalidateHostSurfaces();
            }
        );

        Assert.Equal(start + Threads * PerThread, Control.HostSurfaceGeneration);
    }

    [Fact]
    public void a2_the_test_class_runs_in_a_collection_with_parallelization_disabled()
    {
        var collection = typeof(M1GatesSuiteTimeAcceptanceTests).GetCustomAttribute<CollectionAttribute>();
        Assert.NotNull(collection);
        var definition = typeof(M1GatesAcceptanceCollectionDefinition).GetCustomAttribute<CollectionDefinitionAttribute>();
        Assert.NotNull(definition);
        Assert.True(definition!.DisableParallelization);
    }

    // ---- A3 (framework half): every static the walk table marks "reached without a handle" ----

    public sealed class QVm<TA, TB> : DarkraiseScreen;

    public sealed class QView<TA, TB> : ViewBase<QVm<TA, TB>>
    {
        protected override Control BuildView(QVm<TA, TB> vm) => new Panel();
    }

    private sealed class K0;

    private sealed class K1;

    private sealed class K2;

    private sealed class K3;

    private sealed class K4;

    private sealed class K5;

    private sealed class K6;

    private sealed class K7;

    private static readonly Type[] Keys =
    [
        typeof(K0),
        typeof(K1),
        typeof(K2),
        typeof(K3),
        typeof(K4),
        typeof(K5),
        typeof(K6),
        typeof(K7),
    ];

    private static (Type Vm, Type View) Pair(int n) =>
        (
            typeof(QVm<,>).MakeGenericType(Keys[n / 8 % 8], Keys[n % 8]),
            typeof(QView<,>).MakeGenericType(Keys[n / 8 % 8], Keys[n % 8])
        );

    [Fact]
    public void a3_DataTemplateBinder_maps_survive_registration_on_eight_threads_beside_readers()
    {
        var register = typeof(DataTemplateBinder).GetMethod(nameof(DataTemplateBinder.RegisterAot))!;
        // every thread registers the same 64 keys (re-registration), while readers resolve them
        int writersLeft = Threads;
        RunOnThreads(
            Threads + 2,
            t =>
            {
                if (t >= Threads)
                {
                    do
                    {
                        for (int n = 0; n < 64; n++)
                        {
                            var (vm, view) = Pair(n);
                            var found = DataTemplateBinder.GetViewType(vm);
                            Assert.True(found is null || found == view);
                        }
                    } while (Volatile.Read(ref writersLeft) > 0);
                    return;
                }
                try
                {
                    for (int round = 0; round < 3; round++)
                    for (int n = 0; n < 64; n++)
                    {
                        var (vm, view) = Pair(n);
                        register.MakeGenericMethod(vm, view).Invoke(null, null);
                    }
                }
                finally
                {
                    Interlocked.Decrement(ref writersLeft);
                }
            }
        );

        for (int n = 0; n < 64; n++)
        {
            var (vm, view) = Pair(n);
            Assert.Equal(view, DataTemplateBinder.GetViewType(vm));
            var created = DataTemplateBinder.CreateRegisteredViewWithInstance((DarkraiseScreen)Activator.CreateInstance(vm)!);
            Assert.IsType(view, created.View);
        }
    }

    [Fact]
    public void a3_DramlRegistry_keeps_every_name_registered_from_eight_threads()
    {
        var noSetters = new Dictionary<string, DramlSetter>();
        try
        {
            RunOnThreads(
                Threads,
                t =>
                {
                    for (int i = 0; i < 60; i++)
                    {
                        DramlRegistry.RegisterElement($"AccProbe{t}_{i}", () => new Panel(), noSetters);
                        DramlRegistry.RegisterMarkupExtension($"AccProbe{t}_{i}", _ => { });
                    }
                }
            );
            for (int t = 0; t < Threads; t++)
            for (int i = 0; i < 60; i++)
            {
                Assert.NotNull(DramlRegistry.Find($"AccProbe{t}_{i}"));
                Assert.NotNull(DramlRegistry.FindExtension($"AccProbe{t}_{i}"));
            }
        }
        finally
        {
            RunOnThreads(
                Threads,
                t =>
                {
                    for (int i = 0; i < 60; i++)
                    {
                        DramlRegistry.UnregisterElement($"AccProbe{t}_{i}");
                        DramlRegistry.UnregisterMarkupExtension($"AccProbe{t}_{i}");
                    }
                }
            );
        }
        for (int t = 0; t < Threads; t++)
        for (int i = 0; i < 60; i++)
            Assert.Null(DramlRegistry.Find($"AccProbe{t}_{i}"));
    }

    [Fact]
    public void a3_ThemedDialogs_Shown_keeps_exactly_the_handlers_left_subscribed()
    {
        var calls = new int[Threads * 100];
        var handlers = new Action<Window>[calls.Length];
        var probe = new Window();
        for (int k = 0; k < handlers.Length; k++)
        {
            int slot = k;
            handlers[k] = w =>
            {
                if (w == probe)
                    Interlocked.Increment(ref calls[slot]);
            };
        }
        try
        {
            RunOnThreads(
                Threads,
                t =>
                {
                    for (int k = t * 100; k < t * 100 + 100; k++)
                        ThemedDialogs.Shown += handlers[k];
                    for (int k = t * 100; k < t * 100 + 100; k += 2)
                        ThemedDialogs.Shown -= handlers[k];
                }
            );
            ThemedDialogs.RaiseShown(probe);
            Assert.Equal(Enumerable.Range(0, calls.Length).Select(k => k % 2).ToArray(), calls);
        }
        finally
        {
            foreach (var handler in handlers)
                ThemedDialogs.Shown -= handler;
        }
    }

    [Fact]
    public void a3_Window_MainWindow_written_from_eight_threads_ends_as_one_written_window()
    {
        var previous = Window.MainWindow;
        var windows = Enumerable.Range(0, Threads).Select(_ => new Window()).ToArray();
        try
        {
            RunOnThreads(
                Threads,
                t =>
                {
                    for (int i = 0; i < 2_000; i++)
                        Window.MainWindow = windows[t];
                }
            );
            Assert.Contains(Window.MainWindow, windows);
        }
        finally
        {
            Window.MainWindow = previous;
        }
    }

    [Fact]
    public void a3_Toast_registry_counts_exactly_what_eight_threads_left_showing()
    {
        int before = Toast.ActiveCountForTest;
        var owners = new Window[Threads];
        try
        {
            RunOnThreads(
                Threads,
                t =>
                {
                    var window = new Window { Width = 800, Height = 600 };
                    owners[t] = window;
                    var shown = new Toast[60];
                    for (int i = 0; i < shown.Length; i++)
                        shown[i] = Toast.Show(window, "toast", $"{t}/{i}", duration: TimeSpan.Zero)!;
                    for (int i = 0; i < shown.Length; i += 2)
                        window.Remove(shown[i]);
                }
            );
            Assert.Equal(before + Threads * 30, Toast.ActiveCountForTest);
        }
        finally
        {
            RunOnThreads(
                Threads,
                t =>
                {
                    if (owners[t] is null)
                        return;
                    foreach (var toast in owners[t].Children.OfType<Toast>().ToArray())
                        owners[t].Remove(toast);
                }
            );
        }
        Assert.Equal(before, Toast.ActiveCountForTest);
    }

    [Fact]
    public void a3_PopupCaptureArbiter_keeps_exactly_the_registered_handles()
    {
        var arbiter = new PopupCaptureArbiter();
        RunOnThreads(
            Threads,
            t =>
            {
                for (int i = 0; i < 300; i++)
                {
                    Action<bool> handler = _ => { };
                    arbiter.AppActivationChanged += handler;
                    arbiter.Register(t * 1_000 + i + 1);
                    arbiter.AppActivationChanged -= handler;
                }
                for (int i = 0; i < 300; i += 2)
                    arbiter.Unregister(t * 1_000 + i + 1);
            }
        );

        var expected = Enumerable
            .Range(0, Threads)
            .SelectMany(t => Enumerable.Range(0, 300).Where(i => i % 2 == 1).Select(i => (IntPtr)(t * 1_000 + i + 1)))
            .Order()
            .ToArray();
        Assert.Equal(expected, arbiter.LivePopups.Order().ToArray());
    }

    [Fact]
    public void a3_UiZoomCoordinator_subscribes_once_however_many_threads_install_it()
    {
        bool was = UiZoomCoordinator.IsInstalledForTest;
        try
        {
            for (int round = 0; round < 100; round++)
            {
                UiZoomCoordinator.UninstallForTest();
                int subscribers = UiZoom.ChangedSubscriberCountForTest;
                RunOnThreads(Threads, _ => UiZoomCoordinator.EnsureInstalled());
                Assert.Equal(subscribers + 1, UiZoom.ChangedSubscriberCountForTest);
            }
        }
        finally
        {
            UiZoomCoordinator.UninstallForTest();
            if (was)
                UiZoomCoordinator.EnsureInstalled();
        }
    }

    [Fact]
    public void a3_Tooltip_closes_on_eight_threads_leave_a_tick_from_the_run()
    {
        Tooltip.ResetWarmChainForTest();
        long start = Environment.TickCount64;
        try
        {
            RunOnThreads(
                Threads,
                _ =>
                {
                    for (int i = 0; i < 200; i++)
                    {
                        var tooltip = new Tooltip();
                        tooltip.MarkOpenForTest();
                        ((IDismissibleOverlay)tooltip).DismissForEscape();
                    }
                }
            );
            Assert.InRange(Tooltip.LastWarmCloseTickForTest, start, Environment.TickCount64);
        }
        finally
        {
            Tooltip.ResetWarmChainForTest();
        }
    }

    [Fact]
    public void a3_NotificationBanner_registry_tracks_every_banner_until_dismissed()
    {
        var before = NotificationBanner.LiveBanners.ToArray();
        // A failed show leaves the registry (M1 register row 17), so the banners join it through the HWND-free seam.
        RunOnThreads(
            Threads,
            t =>
            {
                for (int i = 0; i < 25; i++)
                    NotificationBanner.NewForTest().RegisterForTest();
            }
        );
        var added = NotificationBanner.LiveBanners.Except(before).Cast<NotificationBanner>().ToArray();
        try
        {
            Assert.Equal(Threads * 25, added.Length);
        }
        finally
        {
            foreach (var banner in added)
                banner.Dismiss();
        }
        Assert.Equal(before, NotificationBanner.LiveBanners.ToArray());
    }

    // ---- A19: the silent-mover scan's declaration pattern ----

    [Fact]
    public void a19_the_scan_names_a_type_under_every_combination_of_modifiers()
    {
        var field = typeof(WholeWindowInvalidationTests).GetField(
            "TypeDeclaration",
            BindingFlags.NonPublic | BindingFlags.Static
        );
        Assert.NotNull(field);
        var pattern = (System.Text.RegularExpressions.Regex)field!.GetValue(null)!;

        string[] modifiers =
        [
            "public",
            "internal",
            "private",
            "protected",
            "file",
            "sealed",
            "static",
            "abstract",
            "partial",
            "readonly",
            "unsafe",
            "new",
            "required",
            "ref",
        ];
        var rng = new Random(12345);
        int checks = 0;
        // every single modifier, every ordered pair, and many random longer orderings
        var sequences = new List<string[]>();
        foreach (var a in modifiers)
        {
            sequences.Add([a]);
            foreach (var b in modifiers.Where(m => m != a))
                sequences.Add([a, b]);
        }
        for (int i = 0; i < 400; i++)
            sequences.Add(modifiers.OrderBy(_ => rng.Next()).Take(rng.Next(3, 8)).ToArray());
        foreach (var sequence in sequences)
        {
            foreach (
                var (keyword, name) in new[]
                {
                    ("class", "Alpha"),
                    ("struct", "Beta"),
                    ("interface", "Gamma"),
                    ("record", "Delta"),
                    ("record struct", "Epsilon"),
                    ("record class", "Zeta"),
                }
            )
            {
                string line = $"    {string.Join(' ', sequence)} {keyword} {name}(int X) : Control";
                var match = pattern.Match(line);
                Assert.True(match.Success, $"no declaration found in \"{line}\"");
                Assert.Equal(name, match.Groups[2].Value);
                checks++;
            }
        }
        Assert.True(checks > 2_000);
        foreach (
            var (line, name) in new[] { ("record struct Plain(int X);", "Plain"), ("record class Plain2(int X);", "Plain2") }
        )
            Assert.Equal(name, pattern.Match(line).Groups[2].Value);
    }

    // ---- A26 (framework half): the YesNo preset still makes Yes the Enter result ----

    [Fact]
    public void a26_the_YesNo_preset_still_closes_with_Yes_on_Enter()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.YesNo };
        dialog.AttachInputForHostTest();

        Assert.True(dialog.KeyDownForHostTest(0x0D));

        Assert.Equal(DialogResult.Yes, dialog.Result);
    }

    // Every thread waits on one barrier so the bodies overlap; the first failure is rethrown.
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
                IsBackground = true,
            })
            .ToArray();
        foreach (var thread in threads)
            thread.Start();
        foreach (var thread in threads)
            Assert.True(thread.Join(TimeSpan.FromSeconds(90)), "a worker thread did not finish in 90 s");
        if (failures.TryDequeue(out var first))
            throw new AggregateException(failures.Prepend(first));
    }
}

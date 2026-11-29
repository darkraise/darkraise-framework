using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Microsoft.Extensions.Time.Testing;

namespace Darkraise.Win32UI.Tests.Automation.Capture;

public sealed class ElementLookupTests : IDisposable
{
    const nint WindowA = 0xA;
    const nint WindowB = 0xB;
    static readonly TimeSpan Five = TimeSpan.FromSeconds(5);

    // Not disposed: a hung lookup may still be returning from its wait when the test ends.
    readonly ManualResetEventSlim _hang = new();
    readonly SerialThread _overlay = new();
    readonly List<ElementLookup> _lookups = [];

    public void Dispose()
    {
        // Whatever a test asserted, its lookups stop; Dispose is idempotent and belongs on the overlay thread.
        var stopped = _overlay
            .Run(() =>
            {
                foreach (var lookup in _lookups)
                    lookup.Dispose();
            })
            .Wait(Five);
        _hang.Set();
        _overlay.Dispose();
        Assert.True(stopped, "the lookups did not stop on the overlay thread within 5 s");
    }

    ElementLookup Track(ElementLookup lookup)
    {
        _lookups.Add(lookup);
        return lookup;
    }

    static CancellationToken Token => TestContext.Current.CancellationToken;

    static PickedElement Element(nint window, AutoPoint point) =>
        new(new WindowHandle(window), "push button", $"at {point.X}", "", AutoRect.FromXYWH(point.X, point.Y, 1, 1));

    ElementLookup Lookup(
        Func<nint, AutoPoint, CancellationToken, PickedElement?> lookup,
        TimeSpan? budget = null,
        TimeSpan? pickTimeout = null,
        TimeProvider? time = null
    ) =>
        Track(
            new(
                lookup,
                _overlay.Post,
                window => $"'Window {window}' (FakeClass)",
                budget ?? TimeSpan.FromSeconds(10),
                pickTimeout,
                time
            )
        );

    async Task WaitOnOverlay(Func<bool> condition)
    {
        var deadline = Environment.TickCount64 + 5000;
        while (!await _overlay.Run(condition))
        {
            if (Environment.TickCount64 > deadline)
                throw new TimeoutException("The condition did not hold within 5 s.");
            await Task.Delay(10, Token);
        }
    }

    [Fact]
    public void TheSpecValues_AreTheDefaults()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(500), ElementLookup.HoverBudget);
        Assert.Equal(TimeSpan.FromSeconds(2), ElementLookup.PickTimeout);
        Assert.Equal(3, ElementLookup.MaxAbandonedWorkers);
    }

    [Fact]
    public async Task Hover_ReportsOnlyTheNewestPosition()
    {
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lastFound = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var found = new ConcurrentQueue<string?>();
        var lookup = Lookup(
            (window, point, token) =>
            {
                if (point.X == 1)
                {
                    firstStarted.TrySetResult();
                    token.WaitHandle.WaitOne(Five);
                    token.ThrowIfCancellationRequested();
                }
                return Element(window, point);
            }
        );
        lookup.Found += element =>
        {
            found.Enqueue(element?.Name);
            if (element?.Name == "at 3")
                lastFound.TrySetResult();
        };
        await _overlay.Run(() => lookup.Hover(WindowA, new AutoPoint(1, 0)));
        await firstStarted.Task.WaitAsync(Five, Token);
        await _overlay.Run(() =>
        {
            lookup.Hover(WindowA, new AutoPoint(2, 0));
            lookup.Hover(WindowA, new AutoPoint(3, 0));
        });
        await lastFound.Task.WaitAsync(Five, Token);
        await Task.Delay(100, Token);
        await _overlay.Run(lookup.Dispose);
        Assert.Equal(["at 3"], found);
    }

    [Fact]
    public async Task AHoverAfterAPickTimedOut_IsRefused()
    {
        var failed = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        using var release = new ManualResetEventSlim();
        var lookup = Lookup(
            (_, _, _) =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                    release.Wait(CancellationToken.None);
                return null;
            },
            pickTimeout: TimeSpan.FromMilliseconds(100)
        );
        await _overlay.Run(() => lookup.Pick(WindowA, default, _ => { }, error => failed.TrySetResult(error)));
        Assert.IsType<TimeoutException>(await failed.Task.WaitAsync(Five, Token));

        await _overlay.Run(() => lookup.Hover(WindowB, new AutoPoint(1, 1)));
        release.Set();
        await Task.Delay(300, Token);

        Assert.Equal(1, Volatile.Read(ref calls));
    }

    [Fact]
    public async Task ALookupPastTheBudget_SaysNotResponding_AndANewWorkerAnswersTheNext()
    {
        var threads = new ConcurrentQueue<int>();
        var notResponding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var found = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lookup = Lookup(
            (window, point, _) =>
            {
                threads.Enqueue(Environment.CurrentManagedThreadId);
                if (point.X == 1)
                    _hang.Wait(CancellationToken.None);
                return Element(window, point);
            },
            budget: TimeSpan.FromMilliseconds(100)
        );
        lookup.NotResponding += () => notResponding.TrySetResult();
        lookup.Found += element => found.TrySetResult(element?.Name);
        await _overlay.Run(() => lookup.Hover(WindowA, new AutoPoint(1, 0)));
        await notResponding.Task.WaitAsync(Five, Token);
        await _overlay.Run(() => lookup.Hover(WindowA, new AutoPoint(2, 0)));
        Assert.Equal("at 2", await found.Task.WaitAsync(Five, Token));
        Assert.Equal(1, await _overlay.Run(() => lookup.AbandonedWorkers));
        Assert.Equal(2, threads.Distinct().Count());
        await _overlay.Run(lookup.Dispose);
    }

    [Fact]
    public async Task AfterThreeAbandonedWorkers_TheHungWindowIsNotAskedAgain_ButAnotherWindowIs()
    {
        var asked = new ConcurrentQueue<nint>();
        var found = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lookup = Lookup(
            (window, point, _) =>
            {
                asked.Enqueue(window);
                if (window == WindowA)
                    _hang.Wait(CancellationToken.None);
                return Element(window, point);
            },
            budget: TimeSpan.FromMilliseconds(50)
        );
        lookup.Found += element => found.TrySetResult(element?.Name);
        for (var i = 1; i <= ElementLookup.MaxAbandonedWorkers; i++)
        {
            var abandoned = i;
            await _overlay.Run(() => lookup.Hover(WindowA, new AutoPoint(abandoned, 0)));
            await WaitOnOverlay(() => lookup.AbandonedWorkers == abandoned);
        }
        var askedBefore = asked.Count;
        var notResponding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await _overlay.Run(() =>
        {
            lookup.NotResponding += () => notResponding.TrySetResult();
            lookup.Hover(WindowA, new AutoPoint(9, 0));
        });
        await notResponding.Task.WaitAsync(Five, Token);
        Assert.Equal(askedBefore, asked.Count);
        await _overlay.Run(() => lookup.Hover(WindowB, new AutoPoint(5, 0)));
        Assert.Equal("at 5", await found.Task.WaitAsync(Five, Token));
        Assert.Equal(ElementLookup.MaxAbandonedWorkers, await _overlay.Run(() => lookup.AbandonedWorkers));
        await _overlay.Run(lookup.Dispose);
    }

    [Fact]
    public async Task OnceTheHungWindowIsHovered_AnOlderHoverOfAnotherWindowIsNotReported()
    {
        const nint WindowC = 0xC;
        using var startedB = new ManualResetEventSlim();
        using var releaseB = new ManualResetEventSlim();
        var postedB = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lookup = Track(
            new ElementLookup(
                (window, point, _) =>
                {
                    if (window == WindowA)
                        _hang.Wait(CancellationToken.None);
                    if (window == WindowB)
                    {
                        startedB.Set();
                        releaseB.Wait(CancellationToken.None);
                    }
                    return Element(window, point);
                },
                action =>
                {
                    _overlay.Post(action);
                    // Timers post from the thread pool; a worker posts a lookup's completion from its own thread.
                    if (!Thread.CurrentThread.IsThreadPoolThread && releaseB.IsSet)
                        postedB.TrySetResult();
                },
                window => $"'Window {window}' (FakeClass)",
                TimeSpan.FromMilliseconds(50)
            )
        );
        lookup.Found += element => first.TrySetResult(element?.Name);
        for (var i = 1; i <= ElementLookup.MaxAbandonedWorkers; i++)
        {
            var abandoned = i;
            await _overlay.Run(() => lookup.Hover(WindowA, new AutoPoint(abandoned, 0)));
            await WaitOnOverlay(() => lookup.AbandonedWorkers == abandoned);
        }
        var saidNotResponding = await _overlay.Run(() =>
        {
            var notResponding = false;
            lookup.NotResponding += () => notResponding = true;
            // The budget check runs on this thread too, so holding it here keeps B's lookup from being judged hung.
            lookup.Hover(WindowB, new AutoPoint(7, 0));
            startedB.Wait(Five, CancellationToken.None);
            lookup.Hover(WindowA, new AutoPoint(9, 0));
            releaseB.Set();
            return notResponding;
        });
        Assert.True(saidNotResponding);
        await postedB.Task.WaitAsync(Five, Token);
        await _overlay.Run(() => lookup.Hover(WindowC, new AutoPoint(8, 0)));
        Assert.Equal("at 8", await first.Task.WaitAsync(Five, Token));
        await _overlay.Run(lookup.Dispose);
    }

    [Fact]
    public async Task ARequestQueuedForTheHungWindow_IsNotHandedToTheLastWorker()
    {
        var asked = new ConcurrentQueue<nint>();
        var found = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var budget = TimeSpan.FromMilliseconds(50);
        // A real clock lets each replacement worker hang past the budget on its own, so the count would move on
        // between the test's polls; on this clock a worker is judged hung only when the test advances it.
        var clock = new FakeTimeProvider();
        var lookup = Lookup(
            (window, point, _) =>
            {
                asked.Enqueue(window);
                if (window == WindowA)
                    _hang.Wait(CancellationToken.None);
                return Element(window, point);
            },
            budget: budget,
            time: clock
        );
        lookup.Found += element => found.TrySetResult(element?.Name);
        await _overlay.Run(() => lookup.Hover(WindowA, new AutoPoint(0, 0)));
        await WaitOnOverlay(() => asked.Count == 1);
        for (var i = 1; i <= ElementLookup.MaxAbandonedWorkers; i++)
        {
            var abandoned = i;
            // Queued behind the hung lookup, so abandoning that worker hands this request to the next one.
            await _overlay.Run(() => lookup.Hover(WindowA, new AutoPoint(abandoned, 0)));
            clock.Advance(budget);
            await WaitOnOverlay(() => lookup.AbandonedWorkers == abandoned);
            if (abandoned < ElementLookup.MaxAbandonedWorkers)
                await WaitOnOverlay(() => asked.Count == abandoned + 1);
        }
        await _overlay.Run(() => lookup.Hover(WindowB, new AutoPoint(5, 0)));
        Assert.Equal("at 5", await found.Task.WaitAsync(Five, Token));
        Assert.Equal(ElementLookup.MaxAbandonedWorkers, asked.Count(window => window == WindowA));
        await _overlay.Run(lookup.Dispose);
    }

    [Fact]
    public async Task ALookupThatThrowsItsOwnCancellation_FailsThePick_InsteadOfWaitingForTheTimeout()
    {
        var failed = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lookup = Lookup((_, _, _) => throw new OperationCanceledException(), pickTimeout: TimeSpan.FromSeconds(30));
        await _overlay.Run(() => lookup.Pick(WindowA, default, _ => { }, exception => failed.TrySetResult(exception)));
        Assert.IsType<OperationCanceledException>(await failed.Task.WaitAsync(Five, Token));
        await _overlay.Run(lookup.Dispose);
    }

    [Fact]
    public async Task AfterDispose_ALookupReturningLate_PostsNothing()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var posts = 0;
        var lookup = Track(
            new ElementLookup(
                (window, point, _) =>
                {
                    started.TrySetResult();
                    _hang.Wait(CancellationToken.None);
                    return Element(window, point);
                },
                action =>
                {
                    Interlocked.Increment(ref posts);
                    _overlay.Post(action);
                },
                window => $"'Window {window}' (FakeClass)",
                TimeSpan.FromSeconds(10)
            )
        );
        await _overlay.Run(() => lookup.Hover(WindowA, default));
        await started.Task.WaitAsync(Five, Token);
        await _overlay.Run(lookup.Dispose);
        var before = Volatile.Read(ref posts);
        _hang.Set();
        await Task.Delay(200, Token);
        Assert.Equal(before, Volatile.Read(ref posts));
    }

    [Fact]
    public async Task AfterDispose_AHungLookup_DoesNotKeepTheSubscribersAlive()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lookup = Lookup(
            (window, point, _) =>
            {
                started.TrySetResult();
                _hang.Wait(CancellationToken.None);
                return Element(window, point);
            }
        );
        var subscriber = Subscribe(lookup);
        await _overlay.Run(() => lookup.Hover(WindowA, default));
        await started.Task.WaitAsync(Five, Token);
        await _overlay.Run(lookup.Dispose);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(subscriber.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference Subscribe(ElementLookup lookup)
    {
        var subscriber = new Subscriber();
        lookup.Found += subscriber.OnFound;
        lookup.NotResponding += subscriber.OnNotResponding;
        return new WeakReference(subscriber);
    }

    sealed class Subscriber
    {
        int _calls;

        public void OnFound(PickedElement? element) => _calls++;

        public void OnNotResponding() => _calls++;
    }

    [Fact]
    public async Task Pick_CompletesWithTheElementAtThePoint()
    {
        var picked = new TaskCompletionSource<PickedElement?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lookup = Lookup((window, point, _) => Element(window, point));
        await _overlay.Run(() =>
            lookup.Pick(
                WindowA,
                new AutoPoint(4, 0),
                element => picked.TrySetResult(element),
                error => picked.TrySetException(error)
            )
        );
        Assert.Equal("at 4", (await picked.Task.WaitAsync(Five, Token))?.Name);
        await _overlay.Run(lookup.Dispose);
    }

    [Fact]
    public async Task APickSlowerThanTheHoverBudget_IsNotAbandoned_AndCompletes()
    {
        var threads = new ConcurrentQueue<int>();
        var picked = new TaskCompletionSource<PickedElement?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lookup = Lookup(
            (window, point, _) =>
            {
                threads.Enqueue(Environment.CurrentManagedThreadId);
                Thread.Sleep(400);
                return Element(window, point);
            },
            budget: TimeSpan.FromMilliseconds(100)
        );
        await _overlay.Run(() =>
            lookup.Pick(
                WindowA,
                new AutoPoint(6, 0),
                element => picked.TrySetResult(element),
                error => picked.TrySetException(error)
            )
        );
        Assert.Equal("at 6", (await picked.Task.WaitAsync(Five, Token))?.Name);
        Assert.Equal(0, await _overlay.Run(() => lookup.AbandonedWorkers));
        Assert.Single(threads);
        await _overlay.Run(lookup.Dispose);
    }

    [Fact]
    public async Task APickThatDoesNotCompleteInTime_FailsWithATimeoutNamingTheWindow()
    {
        var failed = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lookup = Lookup(
            (_, _, _) =>
            {
                _hang.Wait(CancellationToken.None);
                return null;
            },
            pickTimeout: TimeSpan.FromMilliseconds(200)
        );
        await _overlay.Run(() =>
            lookup.Pick(
                WindowA,
                new AutoPoint(1, 0),
                _ => failed.TrySetException(new InvalidOperationException("picked")),
                error => failed.TrySetResult(error)
            )
        );
        var error = Assert.IsType<TimeoutException>(await failed.Task.WaitAsync(Five, Token));
        Assert.Equal("'Window 10' (FakeClass) did not respond within 0.2 s.", error.Message);
        await _overlay.Run(lookup.Dispose);
    }

    [Fact]
    public async Task AHoverWhoseLookupThrows_ReportsNoElement()
    {
        var found = new ConcurrentQueue<string?>();
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lookup = Lookup(
            (window, point, _) => point.X == 2 ? throw new InvalidOperationException("unreadable") : Element(window, point)
        );
        lookup.Found += element =>
        {
            found.Enqueue(element?.Name);
            if (found.Count == 2)
                second.TrySetResult();
        };
        await _overlay.Run(() => lookup.Hover(WindowA, new AutoPoint(1, 0)));
        await WaitOnOverlay(() => !found.IsEmpty);
        await _overlay.Run(() => lookup.Hover(WindowA, new AutoPoint(2, 0)));
        await second.Task.WaitAsync(Five, Token);
        Assert.Equal(["at 1", null], found);
    }

    [Fact]
    public async Task APickThatTimedOut_IsNotAbandonedByALaterBudgetCheck()
    {
        var failed = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var notResponding = 0;
        var lookup = Lookup(
            (_, _, _) =>
            {
                _hang.Wait(CancellationToken.None);
                return null;
            },
            budget: TimeSpan.FromMilliseconds(50),
            pickTimeout: TimeSpan.FromMilliseconds(100)
        );
        lookup.NotResponding += () => Interlocked.Increment(ref notResponding);
        await _overlay.Run(() => lookup.Pick(WindowA, default, _ => { }, error => failed.TrySetResult(error)));
        Assert.IsType<TimeoutException>(await failed.Task.WaitAsync(Five, Token));
        await Task.Delay(300, Token);
        Assert.Equal(0, await _overlay.Run(() => lookup.AbandonedWorkers));
        Assert.Equal(0, Volatile.Read(ref notResponding));
    }

    [Fact]
    public async Task ATokenCallbackThatWaitsForTheLookupToEnd_DoesNotHoldUpTheNextHover()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var postedDuringCancel = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var completionPosted = new ManualResetEventSlim();
        var lookup = Track(
            new ElementLookup(
                (window, point, token) =>
                {
                    if (point.X == 1)
                    {
                        // Runs inside Cancel, on the cancelling thread; not disposed here, since disposing a
                        // registration waits for its running callback. It ends when the worker posts its completion, or
                        // when the test ends and sets _hang, so a lookup stuck behind this callback fails the test
                        // instead of timing it.
                        _ = token.Register(() =>
                            postedDuringCancel.TrySetResult(
                                WaitHandle.WaitAny([completionPosted.WaitHandle, _hang.WaitHandle]) == 0
                            )
                        );
                        started.TrySetResult();
                        while (!token.IsCancellationRequested)
                            Thread.Sleep(1);
                        throw new OperationCanceledException(token);
                    }
                    return Element(window, point);
                },
                action =>
                {
                    // Timers post from the thread pool; a worker posts a lookup's completion from its own thread.
                    if (!Thread.CurrentThread.IsThreadPoolThread)
                        completionPosted.Set();
                    _overlay.Post(action);
                },
                window => $"'Window {window}' (FakeClass)",
                TimeSpan.FromSeconds(10)
            )
        );
        await _overlay.Run(() => lookup.Hover(WindowA, new AutoPoint(1, 0)));
        await started.Task.WaitAsync(Five, Token);
        await _overlay.Run(() => lookup.Hover(WindowA, new AutoPoint(2, 0))).WaitAsync(Five, Token);
        Assert.True(await postedDuringCancel.Task.WaitAsync(Five, Token), "the lookup could not post while Cancel ran");
    }

    [Fact]
    public async Task AnIdleLookup_PostsNoBudgetCheck()
    {
        var timerPosts = 0;
        var found = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lookup = Track(
            new ElementLookup(
                (window, point, _) => Element(window, point),
                action =>
                {
                    // Timers post from the thread pool; a worker posts a lookup's completion from its own thread.
                    if (Thread.CurrentThread.IsThreadPoolThread)
                        Interlocked.Increment(ref timerPosts);
                    _overlay.Post(action);
                },
                window => $"'Window {window}' (FakeClass)",
                TimeSpan.FromMilliseconds(50)
            )
        );
        lookup.Found += _ => found.TrySetResult();
        await _overlay.Run(() => lookup.Hover(WindowA, default));
        await found.Task.WaitAsync(Five, Token);
        var before = Volatile.Read(ref timerPosts);
        await Task.Delay(300, Token);
        Assert.Equal(before, Volatile.Read(ref timerPosts));
    }

    [Fact]
    public async Task Lookups_RunOnBackgroundMtaThreads()
    {
        var kind = new TaskCompletionSource<(ApartmentState, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lookup = Lookup(
            (_, _, _) =>
            {
                kind.TrySetResult((Thread.CurrentThread.GetApartmentState(), Thread.CurrentThread.IsBackground));
                return null;
            }
        );
        await _overlay.Run(() => lookup.Hover(WindowA, default));
        Assert.Equal((ApartmentState.MTA, true), await kind.Task.WaitAsync(Five, Token));
        await _overlay.Run(lookup.Dispose);
    }
}

/// <summary>Stands in for the overlay thread: runs posted actions one at a time on a thread of its own.</summary>
internal sealed class SerialThread : IDisposable
{
    readonly BlockingCollection<Action> _actions = new();
    readonly Thread _thread;

    public SerialThread()
    {
        _thread = new Thread(() =>
        {
            foreach (var action in _actions.GetConsumingEnumerable())
                action();
        })
        {
            IsBackground = true,
            Name = nameof(SerialThread),
        };
        _thread.Start();
    }

    public void Post(Action action)
    {
        try
        {
            _actions.Add(action);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ObjectDisposedException) { }
    }

    public Task Run(Action action) =>
        Run(() =>
        {
            action();
            return true;
        });

    public Task<T> Run<T>(Func<T> function)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            try
            {
                done.SetResult(function());
            }
            catch (Exception exception)
            {
                done.SetException(exception);
            }
        });
        return done.Task;
    }

    public void Dispose()
    {
        _actions.CompleteAdding();
        _thread.Join(TimeSpan.FromSeconds(5));
        _actions.Dispose();
    }
}

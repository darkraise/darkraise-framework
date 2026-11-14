using System.Collections.Concurrent;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Editor.Panels;
using Xunit;
using Xunit.Sdk;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>
/// Acceptance tests for the spec "editor tests on one UI thread" (A1-A6, A9): written from the spec text and
/// driven through the attributes, <see cref="EditorUiThread"/> and <see cref="EditorTestHost"/>.
/// </summary>
public sealed class EditorTestUiThreadAcceptanceTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(500);

    private static readonly ConcurrentBag<Thread> ThreadsSeen = [];

    private static void AssertDedicatedFreshThread()
    {
        var thread = Thread.CurrentThread;
        Assert.False(thread.IsThreadPoolThread);
        Assert.True(thread.IsBackground);
        Assert.IsType<EditorUiContext>(SynchronizationContext.Current);
        Assert.DoesNotContain(thread, ThreadsSeen);
        ThreadsSeen.Add(thread);
    }

    // ---- A1 ----

    [EditorFact]
    public async Task a1_EditorFact_RunsBodyAndEveryCapturedContinuation_OnOneDedicatedThread()
    {
        var thread = Thread.CurrentThread;
        var context = SynchronizationContext.Current;
        AssertDedicatedFreshThread();

        await Task.Run(() => Thread.Sleep(10), TestContext.Current.CancellationToken);
        Assert.Same(thread, Thread.CurrentThread);

        await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.Same(thread, Thread.CurrentThread);

        await Task.Yield();
        Assert.Same(thread, Thread.CurrentThread);

        await Nested();
        Assert.Same(thread, Thread.CurrentThread);

        var posted = new TaskCompletionSource<Thread>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Task.Run(
            () => context!.Post(_ => posted.SetResult(Thread.CurrentThread), null),
            TestContext.Current.CancellationToken
        );
        Assert.Same(thread, await posted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

        var scheduled = await Task.Factory.StartNew(
            () => Thread.CurrentThread,
            TestContext.Current.CancellationToken,
            TaskCreationOptions.None,
            TaskScheduler.FromCurrentSynchronizationContext()
        );
        Assert.Same(thread, scheduled);
        Assert.Same(context, SynchronizationContext.Current);

        static async Task Nested()
        {
            var before = Thread.CurrentThread;
            await Task.Run(() => { }).ConfigureAwait(true);
            Assert.Same(before, Thread.CurrentThread);
        }
    }

    [EditorFact]
    public void a1_EditorFact_Synchronous_RunsOnADedicatedThread() => AssertDedicatedFreshThread();

    [EditorTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task a1_EditorTheory_EveryRowGetsItsOwnThread_AndKeepsIt(int row)
    {
        Assert.InRange(row, 1, 3);
        var thread = Thread.CurrentThread;
        AssertDedicatedFreshThread();

        await Task.Run(() => { }, TestContext.Current.CancellationToken);
        Assert.Same(thread, Thread.CurrentThread);
        await Task.Delay(5, TestContext.Current.CancellationToken);
        Assert.Same(thread, Thread.CurrentThread);
    }

    // ---- A2 ----

    [EditorFact]
    public async Task a2_APresetApply_RebuildsPropertiesAndDeliversEveryHostCallback_OnTheTestUiThread()
    {
        var thread = Thread.CurrentThread;
        var delivered = new ConcurrentBag<Thread>();
        var rebuilds = new ConcurrentBag<Thread>();

        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());

        var properties = workspace.PropertiesModelForTest!;
        properties.PropertyChanged += (_, e) =>
        {
            delivered.Add(Thread.CurrentThread);
            if (e.PropertyName is nameof(PropertiesPanelViewModel.Kind) or nameof(PropertiesPanelViewModel.Fields))
                rebuilds.Add(Thread.CurrentThread);
        };
        workspace.LayersModelForTest!.PropertyChanged += (_, _) => delivered.Add(Thread.CurrentThread);
        document.PropertyChanged += (_, _) => delivered.Add(Thread.CurrentThread);
        h.Documents.ActiveChanged += (_, _) => delivered.Add(Thread.CurrentThread);

        await ApplyExposurePreset(workspace);

        Assert.Equal(AdjustmentKind.Exposure, properties.Kind);
        Assert.NotEmpty(rebuilds);
        Assert.All(rebuilds, t => Assert.Same(thread, t));
        Assert.NotEmpty(delivered);
        Assert.All(delivered, t => Assert.Same(thread, t));
        Assert.NotEmpty(PropertiesPanelView.RowsForTest(workspace.Panels.PropertiesHost));
        Assert.True(h.Ui.IsOnUiThread);
        Assert.Equal(0, h.Ui.DroppedPosts);
    }

    [EditorFact]
    public async Task a2_AWorkerRaisedDocumentEvent_ReachesTheEditorOnTheUiThread()
    {
        var thread = Thread.CurrentThread;
        await using var h = new EditorTestHost();
        h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        var seen = new ConcurrentBag<Thread>();
        document.PropertyChanged += (_, _) => seen.Add(Thread.CurrentThread);

        await ApplyExposurePreset(h.Workspace!);

        Assert.NotEmpty(seen);
        Assert.All(seen, t => Assert.Same(thread, t));
    }

    private static async Task ApplyExposurePreset(ImageEditorWorkspace workspace)
    {
        var ct = TestContext.Current.CancellationToken;
        var host = workspace.Panels.AdjustmentsHost;
        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Exposure).RightClickForTest();
        var tiles = AdjustmentsPanelView.PresetTilesForTest(host);
        for (var i = 0; i < 500 && !tiles.All(t => t.HasPictureForTest); i++)
            await Task.Delay(10, ct);
        tiles[1].ClickForTest();
        await workspace.AdjustmentPresetApplyForTest.WaitAsync(TimeSpan.FromSeconds(30), ct);
    }

    // ---- A3 ----

    [Fact]
    public void a3_BuildingTheHost_InAPlainFact_ThrowsNamingBothAttributes()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => new EditorTestHost());
        Assert.Contains("[EditorFact]", ex.Message);
        Assert.Contains("[EditorTheory]", ex.Message);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void a3_BuildingTheHost_InAPlainTheory_ThrowsNamingBothAttributes(int row)
    {
        Assert.InRange(row, 1, 2);
        var ex = Assert.Throws<InvalidOperationException>(() => new EditorTestHost());
        Assert.Contains("[EditorFact]", ex.Message);
        Assert.Contains("[EditorTheory]", ex.Message);
    }

    [Fact]
    public async Task a3_BuildingTheHost_AfterAnAwaitInAPlainFact_ThrowsNamingBothAttributes()
    {
        await Task.Yield();
        var ex = Assert.Throws<InvalidOperationException>(() => new EditorTestHost());
        Assert.Contains("[EditorFact]", ex.Message);
        Assert.Contains("[EditorTheory]", ex.Message);
    }

    [Fact]
    public void a3_BuildingTheHost_UnderSomeOtherSynchronizationContext_Throws()
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
        try
        {
            var ex = Assert.Throws<InvalidOperationException>(() => new EditorTestHost());
            Assert.Contains("[EditorFact]", ex.Message);
            Assert.Contains("[EditorTheory]", ex.Message);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    // ---- A4 ----

    [EditorFact]
    public void a4_PostOrRun_OnTheUiThread_RunsBeforeTheCallReturns()
    {
        var ui = Assert.IsType<EditorUiContext>(SynchronizationContext.Current);
        var ranOn = (Thread?)null;

        ui.PostOrRun(() => ranOn = Thread.CurrentThread);

        Assert.Same(Thread.CurrentThread, ranOn);
    }

    [EditorFact]
    public async Task a4_PostOrRun_FromAnotherThread_RunsLaterOnTheUiThread()
    {
        var ui = Assert.IsType<EditorUiContext>(SynchronizationContext.Current);
        var thread = Thread.CurrentThread;
        var ranOn = (Thread?)null;
        var ranWhenCallReturned = true;

        // The UI thread stays busy here, so the posted callback cannot have run when the worker's call returns.
        var worker = new Thread(() =>
        {
            ui.PostOrRun(() => ranOn = Thread.CurrentThread);
            ranWhenCallReturned = ranOn is not null;
        });
        worker.Start();
        worker.Join();

        Assert.False(ranWhenCallReturned);
        Assert.Null(ranOn);

        await Task.Yield();

        Assert.Same(thread, ranOn);
    }

    [Fact]
    public async Task a4_PostOrRun_ThroughADirectRun_InlineOnTheThread_AndMarshalledFromElsewhere()
    {
        var ui = new EditorUiThread("a4-direct", EditorUiThread.DefaultWatchdog);
        Thread? bodyThread = null;
        Thread? inlineRanOn = null;
        var inlineRanBeforeReturn = false;
        Thread? marshalledRanOn = null;
        var marshalledRanBeforeReturn = true;

        await ui.RunAsync(() => Body());

        async Task Body()
        {
            bodyThread = Thread.CurrentThread;
            ui.Context.PostOrRun(() => inlineRanOn = Thread.CurrentThread);
            inlineRanBeforeReturn = inlineRanOn is not null;

            await Task.Run(() =>
            {
                ui.Context.PostOrRun(() => marshalledRanOn = Thread.CurrentThread);
                marshalledRanBeforeReturn = marshalledRanOn is not null;
            });
            await Task.Yield();
        }

        Assert.True(inlineRanBeforeReturn);
        Assert.Same(bodyThread, inlineRanOn);
        Assert.False(marshalledRanBeforeReturn);
        Assert.Same(bodyThread, marshalledRanOn);
    }

    [Fact]
    public async Task a4_PostOrRun_OnTheUiThread_RunsInlineEvenWhenAWorkerPostIsQueued()
    {
        var ui = new EditorUiThread("a4-overtake", EditorUiThread.DefaultWatchdog);
        var order = new List<string>();

        await ui.RunAsync(() =>
        {
            var worker = new Thread(() => ui.Context.PostOrRun(() => order.Add("worker")));
            worker.Start();
            worker.Join();
            ui.Context.PostOrRun(() => order.Add("ui"));
            order.Add("after");
            return null;
        });

        Assert.Equal(["ui", "after", "worker"], order);
    }

    // ---- A5 ----

    [Fact]
    public async Task a5_ACallbackPostedFromAWorker_ThatThrows_FailsTheRun()
    {
        var boom = new InvalidOperationException("a5 worker callback");
        var ui = new EditorUiThread("a5-worker", EditorUiThread.DefaultWatchdog);

        var run = ui.RunAsync(() => Body());

        async Task Body()
        {
            await Task.Run(() => ui.Context.PostOrRun(() => throw boom));
            await Task.Delay(50);
        }

        var failure = await Assert.ThrowsAsync<AggregateException>(() => run);
        Assert.Contains(boom, failure.InnerExceptions);
    }

    [Fact]
    public async Task a5_ACallbackThatThrowsAfterTheBodyCompleted_StillFailsTheRun()
    {
        var boom = new InvalidOperationException("a5 drained callback");
        var ui = new EditorUiThread("a5-drained", EditorUiThread.DefaultWatchdog);

        var run = ui.RunAsync(() =>
        {
            ui.Context.Post(_ => throw boom, null);
            return null;
        });

        var failure = await Assert.ThrowsAsync<AggregateException>(() => run);
        Assert.Contains(boom, failure.InnerExceptions);
    }

    [Fact]
    public async Task a5_EveryThrowingCallbackIsKept_AndLaterCallbacksStillRun()
    {
        var first = new InvalidOperationException("first");
        var second = new ArgumentException("second");
        var ranAfter = false;
        var ui = new EditorUiThread("a5-many", EditorUiThread.DefaultWatchdog);

        var run = ui.RunAsync(() =>
        {
            ui.Context.Post(_ => throw first, null);
            ui.Context.Post(_ => ranAfter = true, null);
            ui.Context.Post(_ => throw second, null);
            return null;
        });

        var failure = await Assert.ThrowsAsync<AggregateException>(() => run);
        Assert.Equal(new Exception[] { first, second }, failure.InnerExceptions);
        Assert.True(ranAfter);
    }

    [Fact]
    public async Task a5_ACallbackThatThrows_FailsTheRun_EvenWhenTheBodyItselfSucceeds()
    {
        var boom = new InvalidOperationException("a5 body fine");
        var ui = new EditorUiThread("a5-body-fine", EditorUiThread.DefaultWatchdog);
        var bodyFinished = false;

        var run = ui.RunAsync(() => Body());

        async Task Body()
        {
            ui.Context.Post(_ => throw boom, null);
            await Task.Delay(30);
            bodyFinished = true;
        }

        await Assert.ThrowsAsync<AggregateException>(() => run);
        Assert.True(bodyFinished);
        Assert.True(run.IsFaulted);
    }

    // ---- A6 ----

    [EditorTheory]
    [InlineData(1, "one")]
    [InlineData(2, "two")]
    [InlineData(3, null)]
    public async Task a6_InlineDataRows_BindTheirOwnArguments(int number, string? name)
    {
        Assert.Equal(
            number switch
            {
                1 => "one",
                2 => "two",
                3 => null,
                _ => "unexpected row",
            },
            name
        );
        await Task.Yield();
        Assert.IsType<EditorUiContext>(SynchronizationContext.Current);
    }

    [EditorTheory]
    [InlineData(5L, typeof(long))]
    [InlineData(7, typeof(int))]
    [InlineData(StringComparison.Ordinal, typeof(StringComparison))]
    public void a6_InlineDataRows_KeepTheirArgumentTypes(object value, Type type) => Assert.IsType(type, value);

    public static TheoryData<int, string> SerializableRows => new() { { 10, "ten" }, { 20, "twenty" } };

    [EditorTheory]
    [MemberData(nameof(SerializableRows))]
    public void a6_SerializableMemberDataRows_BindTheirOwnArguments(int number, string name)
    {
        Assert.Equal(number == 10 ? "ten" : "twenty", name);
        Assert.IsType<EditorUiContext>(SynchronizationContext.Current);
    }

    public sealed record Plain(int Value);

    public static IEnumerable<object[]> NonSerializableRows =>
        [
            [new Plain(100), "hundred"],
            [new Plain(200), "two hundred"],
        ];

    [EditorTheory]
    [MemberData(nameof(NonSerializableRows))]
    public async Task a6_NonSerializableMemberDataRows_BindTheirOwnArguments(Plain plain, string name)
    {
        Assert.Equal(plain.Value == 100 ? "hundred" : "two hundred", name);
        await Task.Yield();
        Assert.IsType<EditorUiContext>(SynchronizationContext.Current);
    }

    public sealed class SerializableClassRows : TheoryData<int, string>
    {
        public SerializableClassRows()
        {
            Add(1000, "thousand");
            Add(2000, "two thousand");
        }
    }

    [EditorTheory]
    [ClassData(typeof(SerializableClassRows))]
    public void a6_SerializableClassDataRows_BindTheirOwnArguments(int number, string name)
    {
        Assert.Equal(number == 1000 ? "thousand" : "two thousand", name);
        Assert.IsType<EditorUiContext>(SynchronizationContext.Current);
    }

    public sealed class NonSerializableClassRows : IEnumerable<object[]>
    {
        public IEnumerator<object[]> GetEnumerator()
        {
            yield return [new Plain(7), "seven"];
            yield return [new Plain(8), "eight"];
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [EditorTheory]
    [ClassData(typeof(NonSerializableClassRows))]
    public void a6_NonSerializableClassDataRows_BindTheirOwnArguments(Plain plain, string name)
    {
        Assert.Equal(plain.Value == 7 ? "seven" : "eight", name);
        Assert.IsType<EditorUiContext>(SynchronizationContext.Current);
    }

    [EditorFact]
    public async Task a6_TheCancellationToken_IsTheTestsOwn_AndUsableInTheBody()
    {
        var token = TestContext.Current.CancellationToken;
        Assert.True(token.CanBeCanceled);
        Assert.False(token.IsCancellationRequested);
        Assert.Contains(
            nameof(a6_TheCancellationToken_IsTheTestsOwn_AndUsableInTheBody),
            TestContext.Current.Test!.TestDisplayName
        );

        await Task.Delay(10, token);
        Assert.Equal(token, TestContext.Current.CancellationToken);
    }

    [EditorTheory]
    [InlineData(1)]
    public async Task a6_TheCancellationToken_IsTheTestsOwn_InATheoryRow(int row)
    {
        Assert.Equal(1, row);
        var token = TestContext.Current.CancellationToken;
        Assert.True(token.CanBeCanceled);
        Assert.False(token.IsCancellationRequested);
        Assert.Contains(nameof(a6_TheCancellationToken_IsTheTestsOwn_InATheoryRow), TestContext.Current.Test!.TestDisplayName);
        await Task.Delay(10, token);
    }

    [Fact]
    public async Task a6_TheOuterTestsCancellationToken_IsTheOneTheBodySees()
    {
        var outer = TestContext.Current.CancellationToken;
        CancellationToken inner = default;

        await new EditorUiThread("a6-token", EditorUiThread.DefaultWatchdog).RunAsync(() =>
        {
            inner = TestContext.Current.CancellationToken;
            return null;
        });

        Assert.Equal(outer, inner);
        Assert.True(inner.CanBeCanceled);
    }

    [Fact]
    public async Task a6_AnAssertSkip_ReachesTheCallerAsTheSameDynamicSkipException()
    {
        Exception? thrown = null;
        var run = new EditorUiThread("a6-skip", EditorUiThread.DefaultWatchdog).RunAsync(() => Body());

        async Task Body()
        {
            await Task.Yield();
            try
            {
                Assert.Skip("a6 skip reason");
            }
            catch (Exception ex)
            {
                thrown = ex;
                throw;
            }
        }

        Exception? caught = null;
        try
        {
            await run;
        }
        catch (Exception ex)
        {
            caught = ex;
        }

        Assert.NotNull(caught);
        Assert.Same(thrown, caught);
        Assert.IsNotType<AggregateException>(caught);
        Assert.StartsWith(Xunit.v3.DynamicSkipToken.Value, caught.Message, StringComparison.Ordinal);
        Assert.EndsWith("a6 skip reason", caught.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task a6_AnAssertionFailure_KeepsItsExactTypeAndMessage()
    {
        var plain = Record.Exception(() => Assert.Equal(41, 42));
        Assert.NotNull(plain);

        var run = new EditorUiThread("a6-assert", EditorUiThread.DefaultWatchdog).RunAsync(() => Body());

        static async Task Body()
        {
            await Task.Yield();
            Assert.Equal(41, 42);
        }

        var caught = await Record.ExceptionAsync(() => run);

        Assert.NotNull(caught);
        Assert.IsNotType<AggregateException>(caught);
        Assert.Equal(plain.GetType(), caught.GetType());
        Assert.Equal(plain.Message, caught.Message);
        Assert.Contains("41", caught.Message);
        Assert.Contains("42", caught.Message);
    }

    [Fact]
    public async Task a6_ASynchronousAssertionFailure_KeepsItsExactTypeAndMessage()
    {
        var plain = Record.Exception(() => Assert.Fail("a6 explicit message"));
        Assert.NotNull(plain);

        var caught = await Record.ExceptionAsync(() =>
            new EditorUiThread("a6-assert-sync", EditorUiThread.DefaultWatchdog).RunAsync(() =>
            {
                Assert.Fail("a6 explicit message");
                return null;
            })
        );

        Assert.NotNull(caught);
        Assert.Equal(plain.GetType(), caught.GetType());
        Assert.Equal(plain.Message, caught.Message);
    }

    // ---- A9 ----

    [Fact]
    public async Task a9_AnIdleTest_FailsWithATimeoutException_NamingTheTest()
    {
        var never = new TaskCompletionSource();
        var ui = new EditorUiThread("a9-idle-test", Short);

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => ui.RunAsync(() => never.Task));

        var timeout = Assert.IsAssignableFrom<TimeoutException>(failure);
        Assert.IsNotType<AggregateException>(failure);
        Assert.Contains("a9-idle-test", timeout.Message);
    }

    [Fact]
    public async Task a9_ATimeoutAfterRecordedCallbackExceptions_ComesFirstInAnAggregate_NamingTheTest()
    {
        var recorded = new InvalidOperationException("a9 recorded");
        var never = new TaskCompletionSource();
        var ui = new EditorUiThread("a9-aggregate-test", Short);

        var run = ui.RunAsync(() =>
        {
            ui.Context.Post(_ => throw recorded, null);
            return never.Task;
        });

        var failure = await Assert.ThrowsAsync<AggregateException>(() => run);

        var timeout = Assert.IsAssignableFrom<TimeoutException>(failure.InnerExceptions[0]);
        Assert.Contains("a9-aggregate-test", timeout.Message);
        Assert.Same(recorded, failure.InnerExceptions[1]);
        Assert.Equal(2, failure.InnerExceptions.Count);
    }

    [Fact]
    public async Task a9_ABlockedTest_TimesOut_AndItsThreadCannotHoldTheProcessOpen()
    {
        using var release = new ManualResetEventSlim();
        Thread? thread = null;
        var ui = new EditorUiThread("a9-blocked-test", Short);

        var run = ui.RunAsync(() =>
        {
            thread = Thread.CurrentThread;
            release.Wait(TimeSpan.FromSeconds(60));
            return null;
        });

        try
        {
            var failure = await Assert.ThrowsAnyAsync<Exception>(() => run);
            Assert.IsAssignableFrom<TimeoutException>(failure);
            Assert.Contains("a9-blocked-test", failure.Message);

            Assert.NotNull(thread);
            Assert.True(thread.IsAlive);
            Assert.True(thread.IsBackground);
            Assert.False(thread.IsThreadPoolThread);
        }
        finally
        {
            release.Set();
        }

        Assert.True(thread!.Join(TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public async Task a9_AfterAnIdleTimeout_NoPostAndNoContinuationRuns()
    {
        var gate = new TaskCompletionSource();
        var continued = false;
        var posted = false;
        var ui = new EditorUiThread("a9-idle-after", Short);

        var run = ui.RunAsync(() => Body());

        async Task Body()
        {
            await gate.Task;
            continued = true;
        }

        await Assert.ThrowsAnyAsync<TimeoutException>(() => run);

        ui.Context.Post(_ => posted = true, null);
        ui.Context.PostOrRun(() => posted = true);
        gate.SetResult();
        await Task.Delay(300, TestContext.Current.CancellationToken);

        Assert.False(continued);
        Assert.False(posted);
        Assert.True(ui.Context.DroppedPosts >= 1);
    }

    [Fact]
    public async Task a9_AfterABlockedBodyTimesOut_NothingQueuedBeforeAndNoContinuationRuns_WhenItReturns()
    {
        using var release = new ManualResetEventSlim();
        Thread? thread = null;
        var queuedRan = false;
        var continued = false;
        var ui = new EditorUiThread("a9-blocked-after", Short);

        var run = ui.RunAsync(() => Body());

        async Task Body()
        {
            thread = Thread.CurrentThread;
            ui.Context.Post(_ => queuedRan = true, null);
            release.Wait(TimeSpan.FromSeconds(60));
            await Task.Yield();
            continued = true;
        }

        try
        {
            await Assert.ThrowsAnyAsync<TimeoutException>(() => run);
        }
        finally
        {
            release.Set();
        }

        Assert.True(thread!.Join(TimeSpan.FromSeconds(30)));
        await Task.Delay(200, TestContext.Current.CancellationToken);

        Assert.False(queuedRan);
        Assert.False(continued);
    }

    [Fact]
    public async Task a9_AfterADrainingCallbackTimesOut_NoLaterCallbackRuns()
    {
        using var release = new ManualResetEventSlim();
        using var entered = new ManualResetEventSlim();
        Thread? thread = null;
        var laterRan = false;
        var ui = new EditorUiThread("a9-draining-after", Short);

        var run = ui.RunAsync(() =>
        {
            ui.Context.Post(
                _ =>
                {
                    thread = Thread.CurrentThread;
                    entered.Set();
                    release.Wait(TimeSpan.FromSeconds(60));
                },
                null
            );
            ui.Context.Post(_ => laterRan = true, null);
            return null;
        });

        try
        {
            var failure = await Assert.ThrowsAnyAsync<TimeoutException>(() => run);
            Assert.Contains("a9-draining-after", failure.Message);
        }
        finally
        {
            release.Set();
        }

        Assert.True(entered.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.True(thread!.Join(TimeSpan.FromSeconds(30)));
        await Task.Delay(200, TestContext.Current.CancellationToken);

        Assert.False(laterRan);
    }
}

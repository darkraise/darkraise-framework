using System.Collections.Concurrent;
using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Tests.Automation;

public sealed class ElementSessionTests
{
    sealed class ScriptBackend : IElementBackend
    {
        public ConcurrentQueue<AutoPoint> Points { get; } = new();
        public ManualResetEventSlim? Hang { get; set; }
        public Exception? Failure { get; set; }
        public IReadOnlyList<ElementInfo> Children { get; set; } = [];
        public IReadOnlyList<ElementInfo>? Branch { get; set; } = [];
        public IReadOnlyList<ElementInfo> Found { get; set; } = [];
        public ElementInfo? Described { get; set; }
        public int LastLimit { get; private set; }
        public ConcurrentBag<int> Threads { get; } = new();
        public int ChildCount { get; set; }

        // Touched only on the session's owning thread; read by the test after an awaited call.
        public HashSet<long> Held { get; } = [];
        public List<long> Released { get; } = [];
        long _lastChildId = 1_000_000;

        void Enter()
        {
            Threads.Add(Environment.CurrentManagedThreadId);
            if (Failure is not null)
                throw Failure;
        }

        public ElementInfo? At(AutoPoint point, ElementHandle handle)
        {
            Points.Enqueue(point);
            Hang?.Wait();
            Enter();
            return point.X < 0
                ? null
                : new ElementInfo(handle, "button", $"at{point.X}", "1", AutoRect.FromXYWH(point.X, 0, 5, 5), 7);
        }

        public IReadOnlyList<ElementInfo> ChildrenOf(ElementHandle handle)
        {
            Enter();
            if (ChildCount == 0)
                return Children;
            var children = new List<ElementInfo>(ChildCount);
            for (var i = 0; i < ChildCount; i++)
            {
                var id = ++_lastChildId;
                Held.Add(id);
                children.Add(Named($"child{i}") with { Handle = new ElementHandle(id, 0) });
            }
            return children;
        }

        public IReadOnlyList<ElementInfo>? BranchTo(ElementHandle handle)
        {
            Enter();
            return Branch;
        }

        public ElementInfo? Describe(ElementHandle handle)
        {
            Enter();
            return Described;
        }

        public IReadOnlyList<ElementInfo> FindAll(nint window, ElementFindQuery query, int limit)
        {
            Enter();
            LastLimit = limit;
            return Found;
        }

        public void Release(long id)
        {
            Released.Add(id);
            Held.Remove(id);
        }

        public void ReleaseAll() { }
    }

    static ElementInfo Named(string name) => new(default, "button", name, "1", AutoRect.FromXYWH(0, 0, 1, 1), 7);

    [Fact]
    public async Task ListCalls_ReturnTheBackendsAnswer_OnTheThreadThatOwnsTheElements()
    {
        var backend = new ScriptBackend
        {
            Children = [Named("child")],
            Branch = [Named("branch")],
            Found = [Named("found")],
            Described = Named("one"),
        };
        using var session = new ElementSession(backend, TimeSpan.FromSeconds(5));
        var handle = (await session.LookupAtAsync(new AutoPoint(1, 0))).Element!.Handle;

        Assert.Equal("child", (await session.ChildrenOfAsync(handle))![0].Name);
        Assert.Equal("branch", (await session.BranchToAsync(handle))![0].Name);
        Assert.Equal("one", (await session.DescribeAsync(handle))!.Name);
        Assert.Equal("found", (await session.FindAllAsync(7, new ElementFindQuery("button", null, false, null), 3))![0].Name);

        Assert.Equal(3, backend.LastLimit);
        Assert.Single(backend.Threads.Distinct());
        Assert.DoesNotContain(Environment.CurrentManagedThreadId, backend.Threads);
    }

    [Fact]
    public async Task ABackendFailure_AnswersNoneOrNull_AndTheSessionKeepsWorking()
    {
        var backend = new ScriptBackend();
        using var session = new ElementSession(backend, TimeSpan.FromSeconds(5));
        var handle = (await session.LookupAtAsync(new AutoPoint(1, 0))).Element!.Handle;

        backend.Failure = new InvalidOperationException("gone");
        Assert.Equal(ElementLookupStatus.None, (await session.LookupAtAsync(new AutoPoint(2, 0))).Status);
        Assert.Null(await session.ChildrenOfAsync(handle));

        backend.Failure = null;
        Assert.Equal(ElementLookupStatus.Found, (await session.LookupAtAsync(new AutoPoint(3, 0))).Status);
        Assert.Equal(0, session.Abandons);
    }

    // A surface that closes mid-lookup must not leave its awaiter hanging, and a hung owner must not block Dispose.
    [Fact]
    public async Task Dispose_AnswersWhatIsOutstanding_AndMayBeCalledTwice()
    {
        using var release = new ManualResetEventSlim();
        var session = new ElementSession(new ScriptBackend { Hang = release }, TimeSpan.FromSeconds(30));
        var running = session.LookupAtAsync(new AutoPoint(1, 0));

        session.Dispose();
        session.Dispose();
        var result = await running.WaitAsync(TimeSpan.FromSeconds(5));
        var later = await session.LookupAtAsync(new AutoPoint(2, 0)).WaitAsync(TimeSpan.FromSeconds(5));
        release.Set();

        Assert.Equal(ElementLookupStatus.TimedOut, result.Status);
        Assert.Equal(ElementLookupStatus.TimedOut, later.Status);
        Assert.Equal(0, session.Abandons);
    }

    [Fact]
    public async Task ConcurrentLookups_EachCompleteOnce_InOrder()
    {
        var backend = new ScriptBackend();
        using var session = new ElementSession(backend, TimeSpan.FromSeconds(5));

        var tasks = Enumerable.Range(0, 50).Select(i => session.LookupAtAsync(new AutoPoint(i, 0))).ToArray();
        var results = await Task.WhenAll(tasks);

        Assert.Equal(Enumerable.Range(0, 50), backend.Points.Select(point => point.X));
        Assert.Equal(Enumerable.Range(0, 50).Select(i => $"at{i}"), results.Select(result => result.Element!.Name));
    }

    [Fact]
    public async Task NoElementAtPoint_ReportsNone()
    {
        using var session = new ElementSession(new ScriptBackend(), TimeSpan.FromSeconds(5));

        var result = await session.LookupAtAsync(new AutoPoint(-1, 0));

        Assert.Equal(ElementLookupStatus.None, result.Status);
        Assert.Null(result.Element);
    }

    [Fact]
    public async Task AHang_TimesOutRunningAndQueued_ReplacesTheThread_AndInvalidatesHandles()
    {
        using var release = new ManualResetEventSlim();
        var backend = new ScriptBackend();
        using var session = new ElementSession(backend, TimeSpan.FromMilliseconds(100));
        var before = await session.LookupAtAsync(new AutoPoint(1, 0));
        var replaced = 0;
        session.Replaced += () => Interlocked.Increment(ref replaced);

        backend.Hang = release;
        var running = session.LookupAtAsync(new AutoPoint(2, 0));
        var queued = session.LookupAtAsync(new AutoPoint(3, 0));
        var results = await Task.WhenAll(running, queued);
        backend.Hang = null;
        release.Set();

        Assert.All(results, result => Assert.Equal(ElementLookupStatus.TimedOut, result.Status));
        Assert.Equal(1, session.Abandons);
        Assert.Equal(1, replaced);
        Assert.Null(await session.ChildrenOfAsync(before.Element!.Handle));
        Assert.Equal(ElementLookupStatus.Found, (await session.LookupAtAsync(new AutoPoint(4, 0))).Status);
    }

    // The watchdog timer's constructor runs on the owning thread, where this exception would end the process.
    [Theory]
    [InlineData(-5.0)]
    [InlineData(5_000_000_000.0)]
    public void ALimitTheWatchdogCannotHold_IsRefusedToTheCaller(double milliseconds)
    {
        var limit = TimeSpan.FromMilliseconds(milliseconds);

        Assert.Throws<ArgumentOutOfRangeException>(() => new ElementSession(new ScriptBackend(), limit));
        using var session = new ElementSession(new ScriptBackend(), TimeSpan.FromSeconds(5));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            _ = session.LookupAtAsync(new AutoPoint(1, 0), limit);
        });
    }

    [Fact]
    public async Task PerCallLimit_OverridesTheDefault()
    {
        using var release = new ManualResetEventSlim();
        var backend = new ScriptBackend { Hang = release };
        using var session = new ElementSession(backend, TimeSpan.FromSeconds(30));

        var result = await session
            .LookupAtAsync(new AutoPoint(1, 0), TimeSpan.FromMilliseconds(50))
            .WaitAsync(TimeSpan.FromSeconds(5));
        release.Set();

        Assert.Equal(ElementLookupStatus.TimedOut, result.Status);
    }

    [Fact]
    public async Task ReplacedSubscriberThatThrows_DoesNotStopLaterSubscribers()
    {
        using var release = new ManualResetEventSlim();
        var backend = new ScriptBackend { Hang = release };
        using var session = new ElementSession(backend, TimeSpan.FromMilliseconds(100));
        var later = new TaskCompletionSource();
        session.Replaced += () => throw new InvalidOperationException("boom");
        session.Replaced += () => later.TrySetResult();

        var result = await session.LookupAtAsync(new AutoPoint(1, 1)).WaitAsync(TimeSpan.FromSeconds(5));
        await later.Task.WaitAsync(TimeSpan.FromSeconds(5));
        release.Set();

        Assert.Equal(ElementLookupStatus.TimedOut, result.Status);
        Assert.Equal(1, session.Abandons);
    }

    [Fact]
    public async Task ABranchTheBackendReportsGone_AnswersNull()
    {
        var backend = new ScriptBackend { Branch = null };
        using var session = new ElementSession(backend, TimeSpan.FromSeconds(5));
        var found = (await session.LookupAtAsync(new AutoPoint(1, 1))).Element!;

        Assert.Null(await session.BranchToAsync(found.Handle));
    }

    [Fact]
    public async Task ReExpanding_DoesNotGrowHeldChildren()
    {
        var backend = new ScriptBackend { ChildCount = 2000 };
        using var session = new ElementSession(backend, TimeSpan.FromSeconds(5));
        var root = (await session.LookupAtAsync(new AutoPoint(1, 1))).Element!;

        for (var i = 0; i < 3; i++)
            Assert.Equal(2000, (await session.ChildrenOfAsync(root.Handle))!.Count);

        Assert.True(backend.Held.Count <= 2000, $"held {backend.Held.Count}");
        Assert.Equal(4000, backend.Released.Count);
    }

    [Fact]
    public async Task ReExpanding_ReleasesWhatWasExpandedUnderTheOldChildren()
    {
        var backend = new ScriptBackend { ChildCount = 3 };
        using var session = new ElementSession(backend, TimeSpan.FromSeconds(5));
        var root = (await session.LookupAtAsync(new AutoPoint(1, 1))).Element!;

        var child = (await session.ChildrenOfAsync(root.Handle))![0];
        var grandchildren = (await session.ChildrenOfAsync(child.Handle))!;
        _ = await session.ChildrenOfAsync(root.Handle);

        Assert.All(grandchildren, grandchild => Assert.Contains(grandchild.Handle.Id, backend.Released));
        Assert.Equal(3, backend.Held.Count);
    }

    // Register row 63: a zero limit has expired before the lookup can start, so the session answers TimedOut without
    // running it and without abandoning its thread. Racing a 0 ms watchdog against the lookup made v0.4b a60 flaky.
    [Fact]
    public async Task AZeroLimitRequest_TimesOutWithoutRunning_AndKeepsTheThread()
    {
        var backend = new ScriptBackend();
        using var session = new ElementSession(backend, TimeSpan.FromSeconds(5));

        for (var i = 0; i < 50; i++)
            Assert.Equal(ElementLookupStatus.TimedOut, (await session.LookupAtAsync(new AutoPoint(1, 1), TimeSpan.Zero)).Status);

        Assert.Empty(backend.Points);
        Assert.Equal(0, session.Abandons);
        Assert.Equal(ElementLookupStatus.Found, (await session.LookupAtAsync(new AutoPoint(2, 2))).Status);
    }

    static ElementInfo WithId(string name, long id) => Named(name) with { Handle = new ElementHandle(id, 0) };

    [Fact]
    public async Task ANewLookup_ReleasesThePreviousLookupsElement_AndItsHandleAnswersNull()
    {
        var backend = new ScriptBackend { Described = Named("one"), ChildCount = 2 };
        using var session = new ElementSession(backend, TimeSpan.FromSeconds(5));
        var first = (await session.LookupAtAsync(new AutoPoint(1, 0))).Element!;

        _ = await session.LookupAtAsync(new AutoPoint(2, 0));

        Assert.Contains(first.Handle.Id, backend.Released);
        Assert.Null(await session.DescribeAsync(first.Handle));
        Assert.Null(await session.ChildrenOfAsync(first.Handle));
    }

    [Fact]
    public async Task ANewBranch_ReleasesThePreviousBranchAndWhatWasExpandedUnderIt_ButNotTheElementItWasAskedFor()
    {
        var backend = new ScriptBackend { ChildCount = 2 };
        using var session = new ElementSession(backend, TimeSpan.FromSeconds(5));
        var leaf = (await session.LookupAtAsync(new AutoPoint(1, 0))).Element!;
        backend.Branch = [WithId("root", 500), WithId("parent", 501), leaf];
        var branch = (await session.BranchToAsync(leaf.Handle))!;
        var expanded = (await session.ChildrenOfAsync(branch[0].Handle))!;

        backend.Branch = [WithId("root", 600), leaf];
        _ = await session.BranchToAsync(leaf.Handle);

        Assert.Contains(500L, backend.Released);
        Assert.Contains(501L, backend.Released);
        Assert.All(expanded, child => Assert.Contains(child.Handle.Id, backend.Released));
        Assert.DoesNotContain(leaf.Handle.Id, backend.Released);
        Assert.Null(await session.ChildrenOfAsync(branch[0].Handle));
    }

    [Fact]
    public async Task ANewFind_ReleasesThePreviousResults()
    {
        var backend = new ScriptBackend { Found = [WithId("a", 700), WithId("b", 701)] };
        using var session = new ElementSession(backend, TimeSpan.FromSeconds(5));
        var query = new ElementFindQuery("button", null, false, null);
        _ = await session.FindAllAsync(7, query, 5);

        backend.Found = [WithId("c", 702)];
        _ = await session.FindAllAsync(7, query, 5);

        Assert.Equal([700L, 701L], backend.Released.Where(id => id >= 700).Order());
    }
}

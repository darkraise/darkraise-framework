using System.Diagnostics;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitProcessSchedulerTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "darkraise-scheduler-tests");

    private static string Repo(string name) => Path.Combine(Root, name);

    private static GitSlotRequest Request(string repository, GitPriority priority) =>
        new(Guid.NewGuid().ToString("N"), repository, ["status"], priority, null);

    private static GitSlotRequest LaneRequest(string repository, Func<GitPriority> lane) =>
        new(Guid.NewGuid().ToString("N"), repository, ["status"], null, lane);

    private static Task<GitSlot> Acquire(
        GitProcessScheduler scheduler,
        string repository,
        GitPriority priority = GitPriority.Visible,
        CancellationToken cancellationToken = default
    ) => scheduler.AcquireAsync(Request(repository, priority), cancellationToken);

    private static async Task<GitSlot> HeldAsync(GitProcessScheduler scheduler, string repository, GitPriority priority)
    {
        var task = Acquire(scheduler, repository, priority);
        Assert.True(task.IsCompletedSuccessfully, $"a {priority} holder on {repository} was not admitted at once");
        return await task;
    }

    private static int Admitted(IEnumerable<Task<GitSlot>> tasks) => tasks.Count(task => task.IsCompletedSuccessfully);

    private static async Task<int> DrainAsync(List<Task<GitSlot>> tasks)
    {
        var released = new HashSet<Task<GitSlot>>();
        var most = 0;
        while (released.Count < tasks.Count)
        {
            var admitted = tasks.Where(task => task.IsCompletedSuccessfully).ToList();
            most = Math.Max(most, admitted.Count - released.Count);
            var next = admitted.First(task => !released.Contains(task));

            (await next).Dispose();
            released.Add(next);

            Assert.Equal(Math.Min(tasks.Count, admitted.Count + 1), Admitted(tasks));
        }
        return most;
    }

    [Fact]
    public async Task A5_twelve_runs_on_one_repository_never_hold_more_than_four()
    {
        var scheduler = new GitProcessScheduler(8, 4);

        var tasks = Enumerable.Range(0, 12).Select(_ => Acquire(scheduler, Repo("r"))).ToList();

        Assert.Equal(4, Admitted(tasks));
        Assert.Equal(4, await DrainAsync(tasks));
    }

    [Fact]
    public async Task A6_runs_on_three_repositories_never_hold_more_than_eight()
    {
        var scheduler = new GitProcessScheduler(8, 4);

        var tasks = Enumerable.Range(0, 12).Select(index => Acquire(scheduler, Repo("r" + (index % 3)))).ToList();

        Assert.Equal(8, Admitted(tasks));
        Assert.Equal(8, await DrainAsync(tasks));
    }

    [Fact]
    public async Task A7_a_freed_slot_goes_to_interactive_then_visible_then_background()
    {
        var scheduler = new GitProcessScheduler(1, 1);
        var holder = await HeldAsync(scheduler, Repo("r"), GitPriority.Visible);
        var queued = new List<(string Name, Task<GitSlot> Task)>
        {
            ("background", Acquire(scheduler, Repo("r"), GitPriority.Background)),
            ("visible 1", Acquire(scheduler, Repo("r"), GitPriority.Visible)),
            ("interactive", Acquire(scheduler, Repo("r"), GitPriority.Interactive)),
            ("visible 2", Acquire(scheduler, Repo("r"), GitPriority.Visible)),
        };
        var order = new List<string>();

        var current = holder;
        while (order.Count < queued.Count)
        {
            current.Dispose();
            var next = Assert.Single(queued, entry => entry.Task.IsCompletedSuccessfully && !order.Contains(entry.Name));
            order.Add(next.Name);
            current = await next.Task;
        }
        current.Dispose();

        Assert.Equal(["interactive", "visible 1", "visible 2", "background"], order);
    }

    [Theory]
    [InlineData(8, 4, new[] { "r1", "r2", "r3", "r4" }, new string[0], "r5", GitPriority.Background, false)]
    [InlineData(8, 4, new[] { "r1", "r2", "r3", "r4" }, new string[0], "r5", GitPriority.Visible, true)]
    [InlineData(8, 4, new[] { "r", "r" }, new[] { "o1", "o2", "o3" }, "r", GitPriority.Background, false)]
    [InlineData(1, 1, new string[0], new string[0], "r", GitPriority.Background, true)]
    [InlineData(8, 4, new[] { "r5", "r6", "r7" }, new[] { "r1", "r2", "r3", "r4" }, "r8", GitPriority.Background, true)]
    [InlineData(8, 4, new[] { "r" }, new[] { "r", "r" }, "r", GitPriority.Background, true)]
    public async Task A8_background_holders_cap_background_runs_at_half_a_limit(
        int globalLimit,
        int repositoryLimit,
        string[] backgroundHolders,
        string[] visibleHolders,
        string requested,
        GitPriority priority,
        bool admittedAtOnce
    )
    {
        var scheduler = new GitProcessScheduler(globalLimit, repositoryLimit);
        var holders = new List<GitSlot>();
        foreach (var repository in backgroundHolders)
            holders.Add(await HeldAsync(scheduler, Repo(repository), GitPriority.Background));
        foreach (var repository in visibleHolders)
            holders.Add(await HeldAsync(scheduler, Repo(repository), GitPriority.Visible));

        var request = Acquire(scheduler, Repo(requested), priority);

        Assert.Equal(admittedAtOnce, request.IsCompletedSuccessfully);
        foreach (var holder in holders)
            holder.Dispose();
        (await request.WaitAsync(TimeSpan.FromSeconds(10))).Dispose();
    }

    [Fact]
    public async Task A9_a_waiter_blocked_by_its_repository_does_not_hold_back_another()
    {
        var scheduler = new GitProcessScheduler(8, 1);
        var holder = await HeldAsync(scheduler, Repo("r1"), GitPriority.Visible);
        var waiter = Acquire(scheduler, Repo("r1"), GitPriority.Interactive);

        var other = Acquire(scheduler, Repo("r2"), GitPriority.Background);

        Assert.True(other.IsCompletedSuccessfully);
        Assert.False(waiter.IsCompleted);
        (await other).Dispose();
        holder.Dispose();
        (await waiter).Dispose();
    }

    [Fact]
    public async Task A11_cancelling_a_queued_request_throws_and_leaves_the_queue()
    {
        var scheduler = new GitProcessScheduler(1, 1);
        var holder = await HeldAsync(scheduler, Repo("r"), GitPriority.Visible);
        using var cancellation = new CancellationTokenSource();
        var cancelled = Acquire(scheduler, Repo("r"), GitPriority.Interactive, cancellation.Token);
        var next = Acquire(scheduler, Repo("r"));

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        holder.Dispose();
        Assert.True(next.IsCompletedSuccessfully);
        (await next).Dispose();
        (await HeldAsync(scheduler, Repo("r"), GitPriority.Visible)).Dispose();
    }

    [Theory]
    [InlineData("refresh")]
    [InlineData("request")]
    public async Task A23_a_lane_that_turns_visible_while_queued_is_admitted_as_visible(string trigger)
    {
        var scheduler = new GitProcessScheduler(8, 4);
        var holders = new List<GitSlot>();
        foreach (var repository in new[] { "r1", "r2", "r3", "r4" })
            holders.Add(await HeldAsync(scheduler, Repo(repository), GitPriority.Background));
        var value = GitPriority.Background;
        var waiter = scheduler.AcquireAsync(LaneRequest(Repo("r5"), () => value), CancellationToken.None);
        Assert.False(waiter.IsCompleted);

        value = GitPriority.Visible;
        GitSlot? unrelated = null;
        if (trigger == "refresh")
            scheduler.Refresh();
        else
            unrelated = await HeldAsync(scheduler, Repo("r6"), GitPriority.Visible);

        Assert.True(waiter.IsCompletedSuccessfully);
        var slot = await waiter;
        Assert.Equal(GitPriority.Visible, slot.Priority);
        slot.Dispose();
        unrelated?.Dispose();
        foreach (var holder in holders)
            holder.Dispose();
    }

    [Fact]
    public async Task A23_a_lane_that_turns_visible_is_admitted_on_release_ahead_of_an_earlier_background_waiter()
    {
        var scheduler = new GitProcessScheduler(1, 1);
        var holder = await HeldAsync(scheduler, Repo("r"), GitPriority.Visible);
        var background = scheduler.AcquireAsync(Request(Repo("r"), GitPriority.Background), CancellationToken.None);
        var value = GitPriority.Background;
        var lane = scheduler.AcquireAsync(LaneRequest(Repo("r"), () => value), CancellationToken.None);

        value = GitPriority.Visible;
        holder.Dispose();

        Assert.True(lane.IsCompletedSuccessfully);
        Assert.False(background.IsCompleted);
        var slot = await lane;
        Assert.Equal(GitPriority.Visible, slot.Priority);
        slot.Dispose();
        (await background).Dispose();
    }

    [Fact]
    public async Task A11_a_cancel_racing_an_admission_never_strands_a_slot()
    {
        var scheduler = new GitProcessScheduler(1, 1);
        for (var iteration = 0; iteration < 200; iteration++)
        {
            var holder = await HeldAsync(scheduler, Repo("r"), GitPriority.Visible);
            using var cancellation = new CancellationTokenSource();
            var waiter = Acquire(scheduler, Repo("r"), GitPriority.Visible, cancellation.Token);
            using var barrier = new Barrier(2);
            var free = new Thread(() =>
            {
                barrier.SignalAndWait();
                holder.Dispose();
            });
            var cancel = new Thread(() =>
            {
                barrier.SignalAndWait();
                cancellation.Cancel();
            });

            free.Start();
            cancel.Start();
            free.Join();
            cancel.Join();

            try
            {
                (await waiter.WaitAsync(TimeSpan.FromSeconds(10))).Dispose();
            }
            catch (OperationCanceledException) { }
        }

        var first = Acquire(scheduler, Repo("r"));
        var second = Acquire(scheduler, Repo("r"));
        Assert.True(first.IsCompletedSuccessfully);
        Assert.False(second.IsCompleted);
        (await first).Dispose();
        Assert.True(second.IsCompletedSuccessfully);
        (await second).Dispose();
    }

    [Fact]
    public async Task A28_every_admitted_slot_frees_exactly_once()
    {
        var scheduler = new GitProcessScheduler(2, 2);
        var once = await HeldAsync(scheduler, Repo("r"), GitPriority.Visible);
        var remaining = await HeldAsync(scheduler, Repo("r"), GitPriority.Visible);

        once.Dispose();
        once.Dispose();
        var tasks = new List<Task<GitSlot>> { Acquire(scheduler, Repo("r")), Acquire(scheduler, Repo("r")) };

        Assert.Equal(1, Admitted(tasks));
        remaining.Dispose();
        foreach (var task in tasks)
            (await task).Dispose();

        using var cancellation = new CancellationTokenSource();
        var admitted = Acquire(scheduler, Repo("r"), GitPriority.Visible, cancellation.Token);
        Assert.True(admitted.IsCompletedSuccessfully);
        cancellation.Cancel();
        var slot = await admitted;
        Assert.False(slot.IsReleased);
        slot.Dispose();
        Assert.True(slot.IsReleased);
        var both = new List<Task<GitSlot>> { Acquire(scheduler, Repo("r")), Acquire(scheduler, Repo("r")) };
        Assert.Equal(2, Admitted(both));
        foreach (var task in both)
            (await task).Dispose();
    }

    [Fact]
    public async Task A30_a_lane_that_throws_first_fails_before_queueing_and_later_keeps_its_value()
    {
        var scheduler = new GitProcessScheduler(1, 1);

        var error = Assert.Throws<InvalidOperationException>(() =>
        {
            _ = scheduler.AcquireAsync(
                LaneRequest(Repo("r"), () => throw new InvalidOperationException("lane")),
                CancellationToken.None
            );
        });
        Assert.Equal("lane", error.Message);
        var holder = await HeldAsync(scheduler, Repo("r"), GitPriority.Visible);

        var calls = 0;
        var waiter = scheduler.AcquireAsync(
            LaneRequest(Repo("r"), () => calls++ == 0 ? GitPriority.Background : throw new InvalidOperationException("later")),
            CancellationToken.None
        );
        Assert.False(waiter.IsCompleted);
        holder.Dispose();

        Assert.True(waiter.IsCompletedSuccessfully);
        var slot = await waiter;
        Assert.Equal(GitPriority.Background, slot.Priority);
        Assert.True(calls >= 2, $"the lane was called {calls} times");
        slot.Dispose();
    }

    [Fact]
    public void The_shared_scheduler_has_the_default_limits_and_bad_limits_throw()
    {
        Assert.Same(GitProcessScheduler.Shared, GitProcessScheduler.Shared);
        Assert.Equal(8, GitProcessScheduler.Shared.GlobalLimit);
        Assert.Equal(4, GitProcessScheduler.Shared.RepositoryLimit);
        Assert.Throws<ArgumentOutOfRangeException>(() => new GitProcessScheduler(0, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GitProcessScheduler(8, 0));
        Assert.Throws<ArgumentException>(() =>
            new GitSlotRequest("id", Repo("r"), ["status"], GitPriority.Visible, () => GitPriority.Visible)
        );
        Assert.Throws<ArgumentException>(() => new GitSlotRequest("id", Repo("r"), ["status"], null, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GitProcessScheduler(8, 4, TimeSpan.MaxValue, TimeProvider.System));
        _ = new GitProcessScheduler(8, 4, TimeSpan.FromMilliseconds(uint.MaxValue - 1), TimeProvider.System);
    }

    [Fact]
    public void The_shared_scheduler_keys_repositories_as_a_new_one_does()
    {
        var repositories = typeof(GitProcessScheduler).GetField(
            "_repositories",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance
        )!;
        var shared = (System.Collections.IDictionary)repositories.GetValue(GitProcessScheduler.Shared)!;
        var comparer = (IEqualityComparer<string>)shared.GetType().GetProperty("Comparer")!.GetValue(shared)!;

        Assert.Equal(OperatingSystem.IsWindows(), comparer.Equals(Repo("repo"), Repo("REPO")));
    }

    [Fact]
    public async Task A_throwing_long_wait_handler_skips_no_other_handler_and_the_wait_is_still_traced()
    {
        var prefix = Guid.NewGuid().ToString("N");
        var recorder = new TraceRecorder(prefix);
        Trace.Listeners.Add(recorder);
        try
        {
            var time = new ManualClock();
            var scheduler = new GitProcessScheduler(1, 1, TimeSpan.FromSeconds(3), time);
            var waits = new List<GitSchedulerWait>();
            scheduler.LongWait += _ => throw new InvalidOperationException("handler failed");
            scheduler.LongWait += waits.Add;
            var holder = await scheduler.AcquireAsync(Named(prefix + "-h", Repo("r"), ["fetch"], GitPriority.Visible), default);
            var waiter = scheduler.AcquireAsync(Named(prefix + "-w", Repo("r"), ["status"], GitPriority.Visible), default);

            time.Advance(TimeSpan.FromSeconds(3));

            Assert.Single(waits);
            Assert.Single(recorder.Lines);
            holder.Dispose();
            (await waiter).Dispose();
        }
        finally
        {
            Trace.Listeners.Remove(recorder);
        }
    }

    [Fact]
    public async Task In_flow_admission_does_not_cross_schedulers()
    {
        var first = new GitProcessScheduler(1, 1);
        var second = new GitProcessScheduler(1, 1);
        var repository = Repo("r");
        var secondHolder = await HeldAsync(second, repository, GitPriority.Visible);

        async Task<(GitSlot Held, Task<GitSlot> Crossing)> HoldFlowAsync()
        {
            var held = await HeldAsync(first, repository, GitPriority.Visible);
            held.MarkFlow();
            return (held, Acquire(second, repository));
        }

        var (held, crossing) = await HoldFlowAsync();

        Assert.False(crossing.IsCompleted);
        held.Dispose();
        secondHolder.Dispose();
        (await crossing).Dispose();
    }

    private static readonly AsyncLocal<string?> Marker = new();

    [Fact]
    public async Task A_long_wait_handler_sees_none_of_the_requesters_async_locals()
    {
        var time = new ManualClock { CapturesExecutionContext = true };
        var scheduler = new GitProcessScheduler(1, 1, TimeSpan.FromSeconds(3), time);
        var seen = new List<string?>();
        scheduler.LongWait += _ => seen.Add(Marker.Value);
        var repository = Repo("r");
        var holder = await HeldAsync(scheduler, repository, GitPriority.Visible);
        var waiter = await Task.Run(() =>
        {
            Marker.Value = "requester";
            return Task.FromResult(Acquire(scheduler, repository));
        });
        Marker.Value = "advancer";

        time.Advance(TimeSpan.FromSeconds(3));

        Assert.Equal([null], seen);
        holder.Dispose();
        (await waiter).Dispose();
    }

    [Fact]
    public async Task A_timer_that_cannot_be_created_fails_the_request_and_leaves_nothing()
    {
        var time = new ManualClock();
        var scheduler = new GitProcessScheduler(1, 1, TimeSpan.FromSeconds(3), time);
        var repository = Repo("r");
        var holder = await scheduler.AcquireAsync(Named("holder", repository, ["status"], GitPriority.Visible), default);
        var failure = new InvalidOperationException("no timer");
        time.FailNextTimer(failure);

        var thrown = Assert.Throws<InvalidOperationException>(() =>
        {
            _ = Acquire(scheduler, repository);
        });

        Assert.Same(failure, thrown);
        var snapshot = scheduler.Snapshot();
        Assert.Equal("holder", Assert.Single(snapshot.Holders).OperationId);
        Assert.Empty(snapshot.Waiters);
        holder.Dispose();
        var third = Acquire(scheduler, repository);
        Assert.True(third.IsCompletedSuccessfully);
        (await third).Dispose();
    }

    private static GitSlotRequest Named(string id, string repository, string[] arguments, GitPriority priority) =>
        new(id, repository, arguments, priority, null);

    private sealed class TraceRecorder(string prefix) : TraceListener
    {
        public readonly List<string> Lines = [];

        public override void TraceEvent(
            TraceEventCache? eventCache,
            string source,
            TraceEventType eventType,
            int id,
            string? message
        ) => Record(message);

        public override void TraceEvent(
            TraceEventCache? eventCache,
            string source,
            TraceEventType eventType,
            int id,
            string? format,
            params object?[]? args
        ) => Record(args is null ? format : string.Format(System.Globalization.CultureInfo.InvariantCulture, format!, args));

        public override void Write(string? message) { }

        public override void WriteLine(string? message) { }

        private void Record(string? message)
        {
            if (message is not null && message.Contains(prefix))
            {
                lock (Lines)
                    Lines.Add(message);
            }
        }
    }

    [Theory]
    [InlineData(null, true, false, false, "Visible")]
    [InlineData(null, true, true, false, "Background")]
    [InlineData(null, false, false, false, "Interactive")]
    [InlineData(null, false, true, false, "Background")]
    [InlineData(null, true, false, true, "lane")]
    [InlineData(null, false, true, true, "lane")]
    [InlineData("Interactive", true, true, true, "Interactive")]
    [InlineData("Background", false, false, false, "Background")]
    [InlineData("Interactive then none", true, false, false, "Visible")]
    public void A10_priority_resolves_scope_then_write_then_lane_then_runner_kind(
        string? scope,
        bool isRead,
        bool nonInteractive,
        bool hasLane,
        string expected
    )
    {
        Func<GitPriority> lane = () => GitPriority.Background;
        var outer = scope switch
        {
            "Background" => GitProcessScheduler.Prioritize(GitPriority.Background),
            null => null,
            _ => GitProcessScheduler.Prioritize(GitPriority.Interactive),
        };
        var inner = scope == "Interactive then none" ? GitProcessScheduler.Prioritize(null) : null;
        try
        {
            var (priority, resolvedLane) = GitProcessScheduler.Resolve(isRead, nonInteractive, hasLane ? lane : null);

            if (expected == "lane")
            {
                Assert.Null(priority);
                Assert.Same(lane, resolvedLane);
            }
            else
            {
                Assert.Equal(Enum.Parse<GitPriority>(expected), priority);
                Assert.Null(resolvedLane);
            }
            if (inner is not null)
            {
                inner.Dispose();
                inner = null;
                Assert.Equal(GitPriority.Interactive, GitProcessScheduler.Resolve(isRead, nonInteractive, null).Priority);
            }
        }
        finally
        {
            inner?.Dispose();
            outer?.Dispose();
        }
    }

    [Fact]
    public async Task The_ambient_scope_flows_into_awaited_work_and_nests()
    {
        static GitPriority? Resolved() => GitProcessScheduler.Resolve(isRead: true, nonInteractive: false, lane: null).Priority;

        using (GitProcessScheduler.Prioritize(GitPriority.Interactive))
        {
            Assert.Equal(GitPriority.Interactive, await Task.Run(Resolved));
            using (GitProcessScheduler.Prioritize(GitPriority.Background))
                Assert.Equal(GitPriority.Background, await Task.Run(Resolved));
        }

        Assert.Equal(GitPriority.Visible, await Task.Run(Resolved));
    }

    [Fact]
    public async Task A12_a_request_from_a_held_flow_is_admitted_at_once_and_traced_once()
    {
        var prefix = Guid.NewGuid().ToString("N");
        var recorder = new TraceRecorder(prefix);
        Trace.Listeners.Add(recorder);
        try
        {
            var scheduler = new GitProcessScheduler(1, 1);
            var repository = Repo("r");

            async Task<(GitSlot Held, Task<GitSlot> InFlow)> HoldFlowAsync()
            {
                var held = await scheduler.AcquireAsync(
                    Named(prefix + "-s", repository, ["status"], GitPriority.Visible),
                    default
                );
                held.MarkFlow();
                return (held, scheduler.AcquireAsync(Named(prefix + "-f", repository, ["status"], GitPriority.Visible), default));
            }

            var (held, inFlowTask) = await HoldFlowAsync();
            Assert.True(inFlowTask.IsCompletedSuccessfully);
            var inFlow = await inFlowTask;
            var other = await Task.Run(() =>
                Task.FromResult(
                    scheduler.AcquireAsync(Named(prefix + "-o", repository, ["status"], GitPriority.Visible), default)
                )
            );

            Assert.True(inFlow.AdmittedInFlow);
            Assert.False(other.IsCompleted);
            var line = Assert.Single(recorder.Lines);
            Assert.Equal(
                $"git scheduler: {prefix}-f (status, {GitProcessScheduler.NormalizeKey(repository)}) asked for a slot inside an admitted run and was admitted at once",
                line
            );
            inFlow.Dispose();
            Assert.False(other.IsCompleted);
            held.Dispose();
            (await other).Dispose();
            var first = Acquire(scheduler, repository);
            var second = Acquire(scheduler, repository);
            Assert.True(first.IsCompletedSuccessfully);
            Assert.False(second.IsCompleted);
            (await first).Dispose();
            (await second).Dispose();
        }
        finally
        {
            Trace.Listeners.Remove(recorder);
        }
    }

    [Fact]
    public async Task A12_a_captured_flow_is_in_flow_only_while_its_slot_is_held()
    {
        var scheduler = new GitProcessScheduler(1, 1);
        var repository = Repo("r");
        var firstGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        GitSlot? held = null;
        Task<Task<GitSlot>>? first = null;
        Task<Task<GitSlot>>? second = null;

        async Task MarkAsync()
        {
            held = await Acquire(scheduler, repository);
            held.MarkFlow();
            first = Task.Run(async () =>
            {
                await firstGate.Task;
                return scheduler.AcquireAsync(Named("first", repository, ["status"], GitPriority.Visible), default);
            });
            second = Task.Run(async () =>
            {
                await secondGate.Task;
                return scheduler.AcquireAsync(Named("second", repository, ["status"], GitPriority.Visible), default);
            });
        }

        await MarkAsync();
        firstGate.SetResult();
        var firstRequest = await first!.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(firstRequest.IsCompletedSuccessfully);
        var inFlow = await firstRequest;
        Assert.True(inFlow.AdmittedInFlow);
        held!.Dispose();
        inFlow.Dispose();
        var holder = await HeldAsync(scheduler, repository, GitPriority.Visible);

        secondGate.SetResult();
        var secondRequest = await second!.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(secondRequest.IsCompleted);
        Assert.Contains(scheduler.Snapshot().Waiters, entry => entry.OperationId == "second");
        holder.Dispose();
        var later = await secondRequest.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(later.AdmittedInFlow);
        later.Dispose();
    }

    private static void AssertEntry(
        GitSchedulerEntry entry,
        string id,
        string[] arguments,
        string key,
        GitPriority priority,
        DateTimeOffset since
    )
    {
        Assert.Equal(id, entry.OperationId);
        Assert.Equal(arguments, entry.Arguments);
        Assert.Equal(key, entry.Repository);
        Assert.Equal(priority, entry.Priority);
        Assert.Equal(since, entry.Since);
    }

    [Fact]
    public async Task A25_the_snapshot_lists_holders_and_waiters()
    {
        var time = new ManualClock();
        var scheduler = new GitProcessScheduler(1, 1, TimeSpan.FromSeconds(10), time);
        var repository = Repo("r");
        var key = GitProcessScheduler.NormalizeKey(repository);
        string[] fetch = ["-c", "x=y", "fetch", "https://u:p@host/r"];
        var holder = await scheduler.AcquireAsync(Named("h", repository, fetch, GitPriority.Visible), default);
        var heldSince = time.GetUtcNow();
        time.Advance(TimeSpan.FromSeconds(1));
        var visible = scheduler.AcquireAsync(Named("w1", repository, ["status"], GitPriority.Visible), default);
        var visibleSince = time.GetUtcNow();
        time.Advance(TimeSpan.FromSeconds(1));
        var interactive = scheduler.AcquireAsync(Named("w2", repository, ["log"], GitPriority.Interactive), default);
        var interactiveSince = time.GetUtcNow();

        var snapshot = scheduler.Snapshot();

        AssertEntry(Assert.Single(snapshot.Holders), "h", fetch, key, GitPriority.Visible, heldSince);
        Assert.Equal(2, snapshot.Waiters.Count);
        AssertEntry(snapshot.Waiters[0], "w2", ["log"], key, GitPriority.Interactive, interactiveSince);
        AssertEntry(snapshot.Waiters[1], "w1", ["status"], key, GitPriority.Visible, visibleSince);
        holder.Dispose();
        (await interactive).Dispose();
        (await visible).Dispose();
    }

    [Fact]
    public async Task A25_a_long_wait_is_raised_and_traced_once_without_arguments()
    {
        var prefix = Guid.NewGuid().ToString("N");
        var recorder = new TraceRecorder(prefix);
        Trace.Listeners.Add(recorder);
        try
        {
            var time = new ManualClock();
            var scheduler = new GitProcessScheduler(1, 1, TimeSpan.FromSeconds(3), time);
            var waits = new List<GitSchedulerWait>();
            scheduler.LongWait += waits.Add;
            var repository = Repo("r");
            var key = GitProcessScheduler.NormalizeKey(repository);
            var holder = await scheduler.AcquireAsync(
                Named(prefix + "-h", repository, ["-c", "x=y", "fetch", "https://u:p@host/r"], GitPriority.Visible),
                default
            );
            var heldSince = time.GetUtcNow();
            time.Advance(TimeSpan.FromSeconds(1));
            var queuedAt = time.GetUtcNow();
            var waiter = scheduler.AcquireAsync(Named(prefix + "-w1", repository, ["status"], GitPriority.Visible), default);

            time.Advance(TimeSpan.FromSeconds(2.9));
            Assert.Empty(waits);
            time.Advance(TimeSpan.FromSeconds(0.1));

            var wait = Assert.Single(waits);
            Assert.Equal(new GitSchedulerRun(prefix + "-w1", "status", key, GitPriority.Visible, queuedAt), wait.Waiter);
            Assert.Equal([new GitSchedulerRun(prefix + "-h", "fetch", key, GitPriority.Visible, heldSince)], wait.Holders);
            var line = Assert.Single(recorder.Lines);
            Assert.Equal(
                $"git scheduler: {prefix}-w1 (status, {key}) has waited 3 s for a slot; holders: {prefix}-h (fetch, {key})",
                line
            );
            Assert.DoesNotContain("https://u:p@host/r", line);
            Assert.DoesNotContain("x=y", line);

            time.Advance(TimeSpan.FromSeconds(3));
            Assert.Single(waits);
            Assert.Single(recorder.Lines);

            var armed = time.Armed;
            using var cancellation = new CancellationTokenSource();
            var cancelled = scheduler.AcquireAsync(
                Named(prefix + "-w3", repository, ["status"], GitPriority.Visible),
                cancellation.Token
            );
            var admitted = scheduler.AcquireAsync(
                Named(prefix + "-w2", repository, ["status"], GitPriority.Interactive),
                default
            );
            Assert.Equal(armed + 2, time.Armed);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
            Assert.Equal(armed + 1, time.Armed);
            holder.Dispose();
            Assert.True(admitted.IsCompletedSuccessfully);
            Assert.Equal(armed, time.Armed);
            time.Advance(TimeSpan.FromSeconds(10));

            Assert.Single(waits);
            Assert.Single(recorder.Lines);
            Assert.Null(typeof(GitSchedulerRun).GetProperty("Arguments"));
            Assert.Null(typeof(GitSchedulerWait).GetProperty("Arguments"));
            (await admitted).Dispose();
            (await waiter).Dispose();
        }
        finally
        {
            Trace.Listeners.Remove(recorder);
        }
    }

    [Theory]
    [InlineData(new[] { "status" }, "status")]
    [InlineData(new[] { "-c", "a=b", "fetch", "origin" }, "fetch")]
    [InlineData(new[] { "--namespace", "n", "fetch", "https://u:p@h/r" }, "fetch")]
    [InlineData(new[] { "--git-dir=x", "-C", "d", "log" }, "log")]
    [InlineData(new[] { "--unknown", "https://u:p@h" }, "?")]
    [InlineData(new[] { "https://u:p@h" }, "?")]
    [InlineData(new string[0], "?")]
    [InlineData(new[] { "-c" }, "?")]
    [InlineData(new[] { "--no-optional-locks", "status" }, "status")]
    [InlineData(new[] { "--no-pager", "--literal-pathspecs", "log" }, "log")]
    public void CommandLabel_skips_global_options_and_hides_everything_else(string[] arguments, string label) =>
        Assert.Equal(label, GitProcessScheduler.CommandLabel(arguments));
}

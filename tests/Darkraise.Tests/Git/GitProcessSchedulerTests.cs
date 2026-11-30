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

    // Frees one admitted slot at a time; each free admits exactly one more while any request waits. Returns the most
    // slots held at once.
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
    }
}

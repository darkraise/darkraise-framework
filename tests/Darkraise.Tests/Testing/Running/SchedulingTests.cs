using Darkraise.Testing.Running;

namespace Darkraise.Tests.Testing.Running;

public sealed class SchedulingTests
{
    [Fact]
    public async Task Never_more_bodies_than_workers()
    {
        RunProbe probe = new();
        TestCase[] cases = [.. Enumerable.Range(0, 40).Select(i => probe.Case($"c{i}", group: $"g{i}", held: true))];

        Task<TestRunSummary> run = Run(cases, 3);

        Assert.True(probe.WaitForStarted(3, RunProbe.Limit));
        Assert.False(probe.WaitForStarted(4, TimeSpan.FromMilliseconds(300)));
        probe.Open();
        TestRunSummary summary = await run.WaitAsync(RunProbe.Limit);

        Assert.Equal(3, probe.MaxInProgress);
        Assert.Equal(40, summary.Passed);
        Assert.All(summary.Results, result => Assert.Equal(TestOutcome.Passed, result.Outcome));
    }

    [Fact]
    public async Task Cases_of_one_group_never_overlap_and_start_in_registry_order()
    {
        RunProbe probe = new();
        TestCase[] cases = [.. Enumerable.Range(0, 30).Select(i => probe.Case($"c{i:00}", group: $"g{i % 3}"))];

        TestRunSummary summary = await Run(cases, 8).WaitAsync(RunProbe.Limit);

        Assert.Equal(30, summary.Passed);
        foreach (IGrouping<string?, TestCase> group in cases.GroupBy(c => c.Group))
        {
            string[] ids = [.. group.Select(c => c.Id)];
            foreach (string a in ids)
            foreach (string b in ids.Where(b => string.CompareOrdinal(a, b) < 0))
                Assert.False(probe.Overlapped(a, b), $"{a} and {b} overlapped");
            Assert.Equal(ids, probe.Started.Where(ids.Contains));
        }
    }

    [Fact]
    public async Task Two_cases_naming_one_resource_never_overlap()
    {
        RunProbe probe = new();
        string[][] names =
        [
            ["a"],
            ["b"],
            ["a", "b"],
        ];
        TestCase[] cases =
        [
            .. Enumerable.Range(0, 20).Select(i => probe.Case($"c{i:00}", group: $"g{i}", resources: names[i % 3])),
        ];

        TestRunSummary summary = await Run(cases, 8).WaitAsync(RunProbe.Limit);

        Assert.Equal(20, summary.Passed);
        foreach (TestCase a in cases)
        foreach (
            TestCase b in cases.Where(b => string.CompareOrdinal(a.Id, b.Id) < 0 && b.Resources.Intersect(a.Resources).Any())
        )
            Assert.False(probe.Overlapped(a.Id, b.Id), $"{a.Id} and {b.Id} overlapped");
    }

    [Fact]
    public async Task A_later_case_of_a_group_waits_behind_an_earlier_one_waiting_for_a_resource()
    {
        RunProbe probe = new();
        TestCase[] cases =
        [
            probe.Case("c1", group: "g1", resources: ["a"], held: true),
            probe.Case("c2", group: "g2", resources: ["a"]),
            probe.Case("c3", group: "g2"),
            probe.Case("c4", group: "g3"),
        ];

        Task<TestRunSummary> run = Run(cases, 3);

        Assert.True(probe.WaitForExited("c4", RunProbe.Limit));
        Assert.True(probe.WaitForStarted("c1", RunProbe.Limit));
        Assert.Equal(["c1", "c4"], probe.Started.Order(StringComparer.Ordinal));
        probe.Open();
        TestRunSummary summary = await run.WaitAsync(RunProbe.Limit);

        Assert.Equal(4, summary.Passed);
        Assert.Equal(["c2", "c3"], probe.Started.Where(id => id is "c2" or "c3"));
    }

    [Fact]
    public async Task A_case_waiting_for_a_resource_does_not_hold_back_a_free_one()
    {
        RunProbe probe = new();
        TestCase[] cases =
        [
            probe.Case("c1", group: "g1", resources: ["a"], held: true),
            probe.Case("c2", group: "g2", resources: ["a"]),
            probe.Case("c3", group: "g3"),
        ];

        Task<TestRunSummary> run = Run(cases, 2);

        Assert.True(probe.WaitForExited("c3", RunProbe.Limit));
        Assert.True(probe.WaitForStarted("c1", RunProbe.Limit));
        Assert.Equal(["c1", "c3"], probe.Started.Order(StringComparer.Ordinal));
        probe.Open();
        TestRunSummary summary = await run.WaitAsync(RunProbe.Limit);

        Assert.Equal(3, summary.Passed);
        Assert.Equal("c2", probe.Started[2]);
    }

    [Fact]
    public async Task A_run_alone_case_overlaps_nothing_and_runs_after_the_rest()
    {
        RunProbe probe = new();
        TestCase[] cases =
        [
            .. Enumerable.Range(0, 12).Select(i => probe.Case($"c{i:00}", group: $"g{i}", runsAlone: i is 0 or 4)),
        ];
        string[] alone = ["c00", "c04"];
        string[] ordinary = [.. cases.Select(c => c.Id).Except(alone)];

        TestRunSummary summary = await Run(cases, 4).WaitAsync(RunProbe.Limit);

        Assert.Equal(12, summary.Passed);
        int lastOrdinaryExit = ordinary.Max(id => probe.Span(id).Exit);
        foreach (string id in alone)
        {
            Assert.All(cases.Where(c => c.Id != id), other => Assert.False(probe.Overlapped(id, other.Id), other.Id));
            Assert.True(probe.Span(id).Enter > lastOrdinaryExit, id);
        }
        Assert.Equal(alone, probe.Started.Where(alone.Contains));
    }

    [Fact]
    public async Task One_worker_starts_in_registry_order()
    {
        RunProbe probe = new();
        string?[] groups = ["g1", "g2", null, "g1", "g3"];
        TestCase[] cases = [.. Enumerable.Range(0, 25).Select(i => probe.Case($"c{i:00}", group: groups[i % groups.Length]))];

        TestRunSummary summary = await Run(cases, 1).WaitAsync(RunProbe.Limit);

        Assert.Equal(25, summary.Passed);
        Assert.Equal(cases.Select(c => c.Id), probe.Started);
    }

    [Fact]
    public async Task A_large_run_of_few_groups_and_resources_never_overlaps_and_ends()
    {
        const int Count = 6000;
        string[][] names =
        [
            [],
            ["a"],
            ["b"],
            ["a", "b"],
            [],
        ];
        int[] inGroup = new int[7];
        int[] inResource = new int[2];
        int overlaps = 0;
        TestCase[] cases =
        [
            .. Enumerable
                .Range(0, Count)
                .Select(i => new TestCase
                {
                    Id = $"c{i}",
                    Group = i % 9 == 0 ? null : $"g{i % 7}",
                    Resources = names[i % 5],
                    Body = _ =>
                    {
                        bool grouped = i % 9 != 0;
                        if (grouped && Interlocked.Increment(ref inGroup[i % 7]) != 1)
                            Interlocked.Increment(ref overlaps);
                        foreach (string name in names[i % 5])
                        {
                            if (Interlocked.Increment(ref inResource[name[0] - 'a']) != 1)
                                Interlocked.Increment(ref overlaps);
                        }
                        Thread.Yield();
                        foreach (string name in names[i % 5])
                            Interlocked.Decrement(ref inResource[name[0] - 'a']);
                        if (grouped)
                            Interlocked.Decrement(ref inGroup[i % 7]);
                        return default;
                    },
                }),
        ];

        TestRunSummary summary = await Run(cases, 8).WaitAsync(RunProbe.Limit);

        Assert.Equal(Count, summary.Passed);
        Assert.Equal(0, overlaps);
    }

    [Fact]
    public async Task Workers_are_background_threads_and_awaits_resume()
    {
        bool? background = null;
        SynchronizationContext? context = new();
        TestCase[] cases =
        [
            new()
            {
                Id = "a",
                Body = async _ =>
                {
                    background = Thread.CurrentThread.IsBackground;
                    context = SynchronizationContext.Current;
                    await Task.Yield();
                    await Task.Delay(10);
                },
            },
        ];

        TestRunSummary summary = await Run(cases, 2).WaitAsync(RunProbe.Limit);

        Assert.Equal(TestOutcome.Passed, Assert.Single(summary.Results).Outcome);
        Assert.True(background);
        Assert.Null(context);
    }

    private static Task<TestRunSummary> Run(IReadOnlyList<TestCase> cases, int workers) =>
        TestRunner.RunAsync(
            cases,
            new TestRunOptions { Workers = workers },
            new StringWriter(),
            new StringWriter(),
            TimeProvider.System,
            CancellationToken.None
        );
}

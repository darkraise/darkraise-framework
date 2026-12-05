using Darkraise.Testing.Running;

namespace Darkraise.Tests.Testing.Running;

public sealed class SchedulerModelTests
{
    // The scheduler must hand out, at every moment, exactly the case a scan of the pending cases in registry order
    // would: random suites and random interleavings of hand-outs and releases are run against that scan.
    [Fact]
    public void Every_handout_is_the_first_case_in_registry_order_that_can_start()
    {
        for (int seed = 0; seed < 2000; seed++)
        {
            Random random = new(seed);
            TestCase[] cases = Suite(random);
            Scheduler scheduler = new(cases);
            Scan scan = new(cases);
            List<int> inProgress = [];
            int handedOut = 0;

            for (int step = 0; ; step++)
            {
                Assert.True(step < cases.Length * 20 + 20, $"seed {seed}: the run did not end");
                if (inProgress.Count > 0 && random.Next(3) == 0)
                {
                    int released = inProgress[random.Next(inProgress.Count)];
                    inProgress.Remove(released);
                    scheduler.Release(released);
                    scan.Release(released);
                    continue;
                }

                Handout expected = scan.Poll(out int expectedIndex);
                Handout actual = scheduler.Poll(out int actualIndex);
                Assert.True(
                    expected == actual && expectedIndex == actualIndex,
                    $"seed {seed} step {step}: expected {expected} {expectedIndex}, got {actual} {actualIndex}"
                );
                if (actual == Handout.Case)
                {
                    inProgress.Add(actualIndex);
                    handedOut++;
                }
                else if (inProgress.Count == 0)
                {
                    Assert.True(actual == Handout.End, $"seed {seed} step {step}: nothing runs and nothing is handed out");
                    break;
                }
                else if (actual == Handout.Nothing || random.Next(2) == 0)
                {
                    int released = inProgress[random.Next(inProgress.Count)];
                    inProgress.Remove(released);
                    scheduler.Release(released);
                    scan.Release(released);
                }
            }

            Assert.True(handedOut == cases.Length, $"seed {seed}: {handedOut} of {cases.Length} cases were handed out");
        }
    }

    private static TestCase[] Suite(Random random)
    {
        int groups = random.Next(0, 6);
        int resources = random.Next(0, 5);
        TestCase[] cases = new TestCase[random.Next(1, 60)];
        for (int i = 0; i < cases.Length; i++)
        {
            List<string> named = [];
            for (int r = random.Next(0, 3); r > 0 && resources > 0; r--)
                named.Add("r" + random.Next(resources));
            cases[i] = new TestCase
            {
                Id = "c" + i,
                Group = groups > 0 && random.Next(5) > 0 ? "g" + random.Next(groups) : null,
                Resources = named,
                RunsAlone = random.Next(12) == 0,
                Skip = random.Next(10) == 0 ? "skipped" : null,
                Body = static _ => default,
            };
        }
        return cases;
    }

    // The reference: every hand-out scans the pending cases in registry order.
    private sealed class Scan
    {
        private readonly IReadOnlyList<TestCase> cases;
        private readonly List<int> ordinary = [];
        private readonly Queue<int> alone = new();
        private readonly HashSet<string> busyGroups = new(StringComparer.Ordinal);
        private readonly HashSet<string> heldResources = new(StringComparer.Ordinal);
        private int ordinaryInProgress;
        private bool aloneInProgress;

        public Scan(IReadOnlyList<TestCase> cases)
        {
            this.cases = cases;
            for (int i = 0; i < cases.Count; i++)
            {
                if (RunsAlone(cases[i]))
                    alone.Enqueue(i);
                else
                    ordinary.Add(i);
            }
        }

        public Handout Poll(out int index)
        {
            index = -1;
            if (ordinary.Count == 0 && alone.Count == 0)
                return Handout.End;
            HashSet<string> waitingGroups = new(StringComparer.Ordinal);
            for (int i = 0; i < ordinary.Count; i++)
            {
                TestCase candidate = cases[ordinary[i]];
                bool behind = candidate.Skip is null && candidate.Group is { } group && waitingGroups.Contains(group);
                if (behind || !IsFree(candidate))
                {
                    if (candidate.Group is { } waiting)
                        waitingGroups.Add(waiting);
                    continue;
                }
                index = ordinary[i];
                ordinary.RemoveAt(i);
                if (candidate.Skip is null)
                {
                    if (candidate.Group is { } held)
                        busyGroups.Add(held);
                    foreach (string resource in candidate.Resources)
                        heldResources.Add(resource);
                }
                ordinaryInProgress++;
                return Handout.Case;
            }
            if (ordinary.Count == 0 && ordinaryInProgress == 0 && !aloneInProgress)
            {
                index = alone.Dequeue();
                aloneInProgress = true;
                return Handout.Case;
            }
            return Handout.Nothing;
        }

        public void Release(int index)
        {
            TestCase released = cases[index];
            if (RunsAlone(released))
            {
                aloneInProgress = false;
                return;
            }
            ordinaryInProgress--;
            if (released.Skip is not null)
                return;
            if (released.Group is { } group)
                busyGroups.Remove(group);
            foreach (string resource in released.Resources)
                heldResources.Remove(resource);
        }

        private static bool RunsAlone(TestCase testCase) => testCase.RunsAlone && testCase.Skip is null;

        private bool IsFree(TestCase testCase) =>
            testCase.Skip is not null
            || (
                (testCase.Group is not { } group || !busyGroups.Contains(group))
                && !testCase.Resources.Any(heldResources.Contains)
            );
    }
}

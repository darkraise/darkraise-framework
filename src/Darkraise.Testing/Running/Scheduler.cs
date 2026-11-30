namespace Darkraise.Testing.Running;

// Hands out cases in registry order: an ordinary case once its group is idle and all its resources are free, a
// run-alone case only when no ordinary case is pending or in progress, one at a time. A case with a skip reason runs
// no body, so it holds nothing and is handed out as soon as the scan reaches it.
internal sealed class Scheduler
{
    private readonly object gate = new();
    private readonly IReadOnlyList<TestCase> cases;
    private readonly List<int> ordinary = [];
    private readonly Queue<int> alone = new();
    private readonly HashSet<string> busyGroups = new(StringComparer.Ordinal);
    private readonly HashSet<string> heldResources = new(StringComparer.Ordinal);
    private int ordinaryInProgress;
    private bool aloneInProgress;
    private bool stopped;

    public Scheduler(IReadOnlyList<TestCase> cases)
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

    // Blocks until a case can start, and returns false once nothing is left to hand out.
    public bool TryTake(out int index)
    {
        lock (gate)
        {
            while (true)
            {
                if (stopped || (ordinary.Count == 0 && alone.Count == 0))
                {
                    index = -1;
                    return false;
                }
                // A group's cases start in registry order: once one waits, its later cases wait behind it.
                HashSet<string>? waitingGroups = null;
                for (int i = 0; i < ordinary.Count; i++)
                {
                    TestCase candidate = cases[ordinary[i]];
                    bool behind =
                        candidate.Skip is null && candidate.Group is { } group && waitingGroups?.Contains(group) == true;
                    if (behind || !IsFree(candidate))
                    {
                        if (candidate.Group is { } waiting)
                            (waitingGroups ??= []).Add(waiting);
                        continue;
                    }
                    index = ordinary[i];
                    ordinary.RemoveAt(i);
                    Hold(candidate);
                    ordinaryInProgress++;
                    return true;
                }
                if (ordinary.Count == 0 && ordinaryInProgress == 0 && !aloneInProgress)
                {
                    index = alone.Dequeue();
                    aloneInProgress = true;
                    return true;
                }
                Monitor.Wait(gate);
            }
        }
    }

    public void Release(int index)
    {
        lock (gate)
        {
            TestCase released = cases[index];
            if (RunsAlone(released))
            {
                aloneInProgress = false;
            }
            else
            {
                ordinaryInProgress--;
                if (released.Skip is null)
                {
                    if (released.Group is { } group)
                        busyGroups.Remove(group);
                    foreach (string resource in released.Resources)
                        heldResources.Remove(resource);
                }
            }
            Monitor.PulseAll(gate);
        }
    }

    public void Stop()
    {
        lock (gate)
        {
            stopped = true;
            Monitor.PulseAll(gate);
        }
    }

    private static bool RunsAlone(TestCase testCase) => testCase.RunsAlone && testCase.Skip is null;

    private bool IsFree(TestCase testCase)
    {
        if (testCase.Skip is not null)
            return true;
        if (testCase.Group is { } group && busyGroups.Contains(group))
            return false;
        foreach (string resource in testCase.Resources)
        {
            if (heldResources.Contains(resource))
                return false;
        }
        return true;
    }

    private void Hold(TestCase testCase)
    {
        if (testCase.Skip is not null)
            return;
        if (testCase.Group is { } group)
            busyGroups.Add(group);
        foreach (string resource in testCase.Resources)
            heldResources.Add(resource);
    }
}

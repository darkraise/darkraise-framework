namespace Darkraise.Testing.Running;

internal enum Handout
{
    Case,
    Nothing,
    End,
}

// Hands out, each time, the first case in registry order that can start: an ordinary case once its group is idle and
// all its resources are free, a run-alone case only when no ordinary case is pending or in progress, one at a time.
// A case with a skip reason runs no body, so it holds nothing and waits for nothing.
//
// A group's cases form a chain that starts one case at a time, so only its head is ever a candidate. A head is
// either ready or parked on one resource it names that is held. When a resource is freed, its first parked head
// that can start is made ready; the others stay parked behind it. A ready head that finds a resource taken again
// parks, and passes each free resource it names on to that resource's next parked head. So a parked head always
// waits either on a held resource or behind a ready head of a lower index, and the lowest ready head that can
// start is the first case that can start.
internal sealed class Scheduler
{
    private readonly object gate = new();
    private readonly IReadOnlyList<TestCase> cases;

    // The case that starts after each case in its group's chain, or -1.
    private readonly int[] next;
    private readonly PriorityQueue<int, int> ready = new();
    private readonly Dictionary<string, PriorityQueue<int, int>> parked = new(StringComparer.Ordinal);
    private readonly HashSet<string> held = new(StringComparer.Ordinal);
    private readonly Queue<int> alone = new();
    private int ordinaryPending;
    private int ordinaryInProgress;
    private bool aloneInProgress;
    private bool stopped;
    private int idle;

    public Scheduler(IReadOnlyList<TestCase> cases)
    {
        this.cases = cases;
        next = new int[cases.Count];
        Dictionary<string, int> last = new(StringComparer.Ordinal);
        for (int i = 0; i < cases.Count; i++)
        {
            TestCase testCase = cases[i];
            next[i] = -1;
            if (RunsAlone(testCase))
            {
                alone.Enqueue(i);
                continue;
            }
            ordinaryPending++;
            if (testCase.Skip is null && testCase.Group is { } group)
            {
                bool follows = last.TryGetValue(group, out int previous);
                last[group] = i;
                if (follows)
                {
                    next[previous] = i;
                    continue;
                }
            }
            ready.Enqueue(i, i);
        }
    }

    // Blocks until a case can start, and returns false once nothing is left to hand out.
    public bool TryTake(out int index)
    {
        lock (gate)
        {
            while (true)
            {
                Handout handout = Next(out index);
                if (handout == Handout.End)
                    return false;
                if (handout == Handout.Case)
                {
                    // A worker woken for one case wakes the next while cases remain.
                    if (idle > 0 && ready.Count > 0)
                        Monitor.Pulse(gate);
                    return true;
                }
                idle++;
                Monitor.Wait(gate);
                idle--;
            }
        }
    }

    // What TryTake does at this moment, without waiting.
    internal Handout Poll(out int index)
    {
        lock (gate)
            return Next(out index);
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
                    // Every resource is freed before any waiter is looked at, so one that names two of them can start.
                    IReadOnlyList<string> resources = released.Resources;
                    for (int i = 0; i < resources.Count; i++)
                        held.Remove(resources[i]);
                    for (int i = 0; i < resources.Count; i++)
                        Wake(resources[i]);
                }
                if (next[index] >= 0)
                    Settle(next[index]);
            }
            Signal();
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

    // Called under the lock.
    private Handout Next(out int index)
    {
        index = -1;
        if (stopped || (ordinaryPending == 0 && alone.Count == 0))
            return Handout.End;
        while (ready.TryDequeue(out int head, out _))
        {
            TestCase candidate = cases[head];
            if (Blocker(candidate) is { } resource)
            {
                Park(head, resource);
                IReadOnlyList<string> resources = candidate.Resources;
                for (int i = 0; i < resources.Count; i++)
                {
                    if (!held.Contains(resources[i]))
                        Wake(resources[i]);
                }
                continue;
            }
            if (candidate.Skip is null)
            {
                IReadOnlyList<string> resources = candidate.Resources;
                for (int i = 0; i < resources.Count; i++)
                    held.Add(resources[i]);
            }
            ordinaryPending--;
            ordinaryInProgress++;
            index = head;
            return Handout.Case;
        }
        if (ordinaryPending == 0 && ordinaryInProgress == 0 && !aloneInProgress)
        {
            index = alone.Dequeue();
            aloneInProgress = true;
            return Handout.Case;
        }
        return Handout.Nothing;
    }

    // The first held resource the case names; null when it can start.
    private string? Blocker(TestCase testCase)
    {
        if (testCase.Skip is not null)
            return null;
        IReadOnlyList<string> resources = testCase.Resources;
        for (int i = 0; i < resources.Count; i++)
        {
            if (held.Contains(resources[i]))
                return resources[i];
        }
        return null;
    }

    // Makes the head ready, or parks it on a held resource it names; returns whether it is ready.
    private bool Settle(int head)
    {
        if (Blocker(cases[head]) is { } resource)
        {
            Park(head, resource);
            return false;
        }
        ready.Enqueue(head, head);
        return true;
    }

    private void Park(int head, string resource)
    {
        if (!parked.TryGetValue(resource, out PriorityQueue<int, int>? waiters))
            parked.Add(resource, waiters = new PriorityQueue<int, int>());
        waiters.Enqueue(head, head);
    }

    // Called for a free resource: its first parked head that can start becomes ready, and those before it park
    // on the held resource that stops them.
    private void Wake(string resource)
    {
        if (!parked.TryGetValue(resource, out PriorityQueue<int, int>? waiters))
            return;
        while (waiters.TryDequeue(out int head, out _))
        {
            if (Settle(head))
                return;
        }
    }

    // Called under the lock after a release. A waiting worker can go on only when a head is ready or no ordinary
    // case is pending (a run-alone case's turn, or the end), so no other change wakes one.
    private void Signal()
    {
        if (idle == 0)
            return;
        if (ordinaryPending == 0 || ready.Count >= idle)
        {
            Monitor.PulseAll(gate);
            return;
        }
        for (int i = ready.Count; i > 0; i--)
            Monitor.Pulse(gate);
    }
}

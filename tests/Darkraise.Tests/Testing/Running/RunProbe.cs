using Darkraise.Testing.Running;

namespace Darkraise.Tests.Testing.Running;

internal sealed class RunProbe
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private readonly object gate = new();
    private readonly TaskCompletionSource opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Dictionary<string, (int Enter, int Exit)> spans = new(StringComparer.Ordinal);
    private readonly List<string> started = [];
    private int sequence;
    private int inProgress;
    private int maxInProgress;

    public int MaxInProgress
    {
        get
        {
            lock (gate)
                return maxInProgress;
        }
    }

    public IReadOnlyList<string> Started
    {
        get
        {
            lock (gate)
                return [.. started];
        }
    }

    public TestCase Case(
        string id,
        string? group = null,
        IReadOnlyList<string>? resources = null,
        bool runsAlone = false,
        bool held = false
    ) =>
        new()
        {
            Id = id,
            Group = group,
            Resources = resources ?? [],
            RunsAlone = runsAlone,
            Body = _ => BodyAsync(id, held),
        };

    public void Open() => opened.TrySetResult();

    public bool WaitForStarted(int count, TimeSpan limit) => WaitUntil(() => started.Count >= count, limit);

    public bool WaitForStarted(string id, TimeSpan limit) => WaitUntil(() => started.Contains(id), limit);

    public bool WaitForExited(string id, TimeSpan limit) =>
        WaitUntil(() => spans.TryGetValue(id, out (int Enter, int Exit) span) && span.Exit > 0, limit);

    public bool Overlapped(string a, string b)
    {
        lock (gate)
        {
            (int Enter, int Exit) x = spans[a];
            (int Enter, int Exit) y = spans[b];
            return x.Enter < y.Exit && y.Enter < x.Exit;
        }
    }

    public (int Enter, int Exit) Span(string id)
    {
        lock (gate)
            return spans[id];
    }

    private async ValueTask BodyAsync(string id, bool held)
    {
        lock (gate)
        {
            spans[id] = (++sequence, 0);
            started.Add(id);
            maxInProgress = Math.Max(maxInProgress, ++inProgress);
            Monitor.PulseAll(gate);
        }
        try
        {
            if (held)
                await opened.Task.WaitAsync(Limit);
            else
                await Task.Delay(2);
        }
        finally
        {
            lock (gate)
            {
                spans[id] = (spans[id].Enter, ++sequence);
                inProgress--;
                Monitor.PulseAll(gate);
            }
        }
    }

    private bool WaitUntil(Func<bool> condition, TimeSpan limit)
    {
        DateTime deadline = DateTime.UtcNow + limit;
        lock (gate)
        {
            while (!condition())
            {
                TimeSpan remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero)
                    return false;
                Monitor.Wait(gate, remaining);
            }
            return true;
        }
    }
}

using System.Diagnostics;

namespace Darkraise.Dlender;

/// <summary>How long each step of a command took, so that the slow one is known.</summary>
internal sealed class Steps
{
    private long _last = Stopwatch.GetTimestamp();

    /// <summary>The seconds of each step, in the order they were done.</summary>
    public Dictionary<string, double> Seconds { get; } = [];

    /// <summary>What was done since the last step, or since the beginning, was this one.</summary>
    public void Done(string name)
    {
        long now = Stopwatch.GetTimestamp();
        double before = Seconds.GetValueOrDefault(name);
        Seconds[name] = Math.Round(before + Stopwatch.GetElapsedTime(_last, now).TotalSeconds, 2);
        _last = now;
    }
}

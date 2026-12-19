namespace Darkraise.Text.Unicode;

/// <summary>A run of text in one script (<see cref="ScriptRuns.Enumerate"/>).</summary>
/// <param name="Start">The index of the run's first UTF-16 code unit.</param>
/// <param name="Length">The number of code units in the run.</param>
/// <param name="Script">The run's script; <see cref="UnicodeScript.Common"/> for a run of Common, Inherited and
/// unassigned characters alone.</param>
public readonly record struct ScriptRun(int Start, int Length, UnicodeScript Script)
{
    /// <summary>The index just past the run's last code unit.</summary>
    public int End => Start + Length;
}

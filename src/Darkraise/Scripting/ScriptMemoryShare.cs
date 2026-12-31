namespace Darkraise.Scripting;

/// <summary>
/// The memory that the scripts of several engines on one thread may hold together, such as those of a page's frames. Each engine
/// adds what its last measurement found; the one that goes past the whole is stopped.
/// </summary>
internal sealed class ScriptMemoryShare(long max)
{
    private long _held;

    public long Max { get; } = max;

    /// <summary>Puts one engine's new figure in the place of its last one.</summary>
    /// <returns>Whether all of them together are within the share.</returns>
    public bool Change(long from, long to) => (_held += to - from) <= Max;
}

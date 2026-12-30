namespace Darkraise.Media.Streaming;

/// <summary>Tells where segments end, so that those of all tracks end together.</summary>
/// <param name="duration">How long a segment should be.</param>
/// <param name="shared">Where the segments of the video begin that the others follow; null when there is none.</param>
/// <param name="sharedEnd">Where that video ends.</param>
internal sealed class SegmentGrid(TimeSpan duration, IReadOnlyList<TimeSpan>? shared, TimeSpan sharedEnd)
{
    // Files that tell times in thousandths put pictures a little before a multiple.
    private static readonly TimeSpan s_near = TimeSpan.FromMilliseconds(2);

    // Damaged files have times that nothing can be added to.
    private static readonly TimeSpan s_most = TimeSpan.FromDays(1_000_000);

    private int _next;
    private TimeSpan _end = shared is null ? duration : (sharedEnd < s_most ? sharedEnd : s_most) + duration;

    /// <summary>Whether a new segment begins at a time. It is asked with times that go up.</summary>
    internal bool IsNext(TimeSpan time)
    {
        time = time < s_most ? time : s_most;
        if (shared is not null && _next < shared.Count)
        {
            if (time + s_near < shared[_next])
                return false;
            while (_next < shared.Count && time + s_near >= shared[_next])
                _next++;
            return true;
        }

        if (time + s_near < _end)
            return false;
        _end = duration * (Math.Floor((time + s_near) / duration) + 1);
        return true;
    }
}

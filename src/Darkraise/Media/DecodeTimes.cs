using Darkraise.Imaging;
using Darkraise.Media.Codecs;

namespace Darkraise.Media;

/// <summary>
/// Finds when pictures are decoded in a file that only tells when they are shown: as pictures come one after the other, each at the
/// earliest time that is not later than any picture is shown.
/// </summary>
/// <param name="depth">How many pictures at most come before one that is shown earlier.</param>
/// <param name="duration">How long a picture lasts.</param>
internal sealed class DecodeTimes(int depth, long duration)
{
    /// <summary>The most that H.264 and HEVC allow.</summary>
    internal const int MostDepth = 16;

    private readonly PriorityQueue<long, long> _waiting = new();
    private long _first;
    private long _last;
    private int _count;

    /// <summary>Finds how far pictures are out of order, and how long one lasts, from the times of the first ones.</summary>
    /// <param name="times">When they are shown.</param>
    /// <param name="depth">How far they may be out of order later, by what the codec tells.</param>
    internal static DecodeTimes Measure(IReadOnlyList<long> times, int depth)
    {
        for (int i = 0; i < times.Count; i++)
        {
            int later = 0;
            for (int before = Math.Max(i - 2 * MostDepth, 0); before < i; before++)
            {
                if (times[before] > times[i])
                    later++;
            }

            depth = Math.Max(depth, later);
        }

        long duration = times.Count > 1 ? (times.Max() - times.Min()) / (times.Count - 1) : 0;
        return new DecodeTimes(Math.Min(depth, MostDepth), duration);
    }

    /// <summary>How many pictures of a track at most come before one that is shown earlier, as far as its codec tells it.</summary>
    internal static int DepthOf(MediaTrack track)
    {
        bool isHevc = track.Codec == MediaCodecs.Hevc;
        if (!isHevc && track.Codec != MediaCodecs.H264)
            return 1;
        try
        {
            int depth = 0;
            foreach (byte[] set in isHevc ? HevcConfig.SetsOf(track.CodecData.Span) : H264Config.SetsOf(track.CodecData.Span))
            {
                if (set.Length == 0)
                    continue;
                int? own = isHevc
                    ? HevcConfig.KindOf(set[0]) == HevcConfig.SequenceSet
                        ? HevcConfig.ReadSequence(set)?.Reordered
                        : null
                    : H264Config.KindOf(set[0]) == H264Config.SequenceSet
                        ? H264Config.ReadSequence(set)?.Reordered
                        : null;
                depth = Math.Max(depth, own ?? 0);
            }

            return depth;
        }
        catch (MalformedFileException)
        {
            return 0;
        }
    }

    /// <summary>Whether the first pictures have to be looked at.</summary>
    internal bool IsAtStart { get; private set; } = true;

    /// <summary>Begins anew, behind a place that was sought.</summary>
    internal void Reset()
    {
        _waiting.Clear();
        (_count, IsAtStart) = (0, true);
    }

    /// <summary>Begins with some pictures.</summary>
    /// <param name="earliest">When the first of them is shown, which need not be the one that comes first.</param>
    internal void Begin(long earliest)
    {
        (_first, IsAtStart) = (earliest, false);
        _last = long.MinValue;
    }

    /// <summary>Tells when the next picture is decoded.</summary>
    /// <param name="time">When it is shown.</param>
    internal long Next(long time)
    {
        _waiting.Enqueue(time, time);
        // The first ones are decoded before anything is shown.
        long decoded = _count < depth ? _first - (depth - _count) * duration : _waiting.Dequeue();
        _count++;
        _last = Math.Max(Math.Min(decoded, time), _last);
        return _last;
    }
}

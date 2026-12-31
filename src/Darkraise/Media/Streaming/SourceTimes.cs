using Darkraise.Imaging;

namespace Darkraise.Media.Streaming;

/// <summary>
/// Where the times of a file begin. What was cut out of something longer keeps the times that it had there, and all tracks of the new
/// file begin so much earlier.
/// </summary>
/// <param name="Begin">The time of the source that is 0 in the new file.</param>
internal readonly record struct SourceTimes(TimeSpan Begin)
{
    /// <summary>Finds the beginning of the video and the sound among some tracks. The reader is somewhere else afterwards.</summary>
    internal static SourceTimes Find(MediaReader reader, IEnumerable<MediaTrack> among, CancellationToken cancellationToken)
    {
        // Among so many packets the earliest is looked for.
        const int MostPackets = 256;
        MediaTrack[] tracks = [.. among.Where(track => track.Kind != MediaKind.Text)];
        // An MP4 file in one piece says itself where it begins.
        if (tracks.Length == 0 || reader.Format == MediaFormat.Mp4 && Array.Exists(tracks, track => track.Duration is not null))
            return default;
        TimeSpan? begin = null;
        try
        {
            reader.SelectTracks([.. tracks.Select(track => track.Index)]);
            reader.Rewind(cancellationToken);
            for (int i = 0; i < MostPackets && reader.TryRead(out MediaPacket packet, cancellationToken); i++)
            {
                TimeSpan time = reader.Tracks[packet.Track].TimeBase.ToTimeSpan(packet.Time);
                if (begin is null || time < begin)
                    begin = time;
            }
        }
        catch (FileFormatException)
        {
            // Whoever needs what is damaged tells of it.
        }

        return new SourceTimes(Clamp(begin ?? default, 0));
    }

    /// <summary>The time in the new file.</summary>
    internal TimeSpan Shift(TimeSpan time) => Clamp(time, -Farthest) - Begin;

    /// <summary>The packet with its times in the new file.</summary>
    internal MediaPacket Shift(in MediaPacket packet, MediaTimeBase unit)
    {
        long begin = unit.FromTimeSpan(Begin);
        return packet with { Time = packet.Time - begin, DecodeTime = packet.DecodeTime - begin };
    }

    // Damaged files may tell any time.
    private const long Farthest = long.MaxValue / 4;

    private static TimeSpan Clamp(TimeSpan time, long least) => new(Math.Clamp(time.Ticks, least, Farthest));
}

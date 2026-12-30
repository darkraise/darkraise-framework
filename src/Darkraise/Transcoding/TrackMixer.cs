using Darkraise.Imaging;
using Darkraise.Media;

namespace Darkraise.Transcoding;

/// <summary>
/// Puts the packets of tracks that are made on several threads into one file, in the order of their times. A thread that is far ahead of
/// the others waits.
/// </summary>
/// <param name="writer">Gets the packets.</param>
/// <param name="count">
/// How many places there are. The packets of each come from a thread that depends on none of the others, and may be of several tracks when
/// they are in order.
/// </param>
/// <param name="report">Is told the times of what is written.</param>
/// <param name="cancellationToken">Ends the waiting.</param>
internal sealed class TrackMixer(MediaWriter writer, int count, Action<TimeSpan>? report, CancellationToken cancellationToken)
{
    // At a place more than this does not wait.
    private const int MostWaiting = 1 << 24;

    // What a packet costs besides its data.
    private const int Overhead = 128;

    private readonly Lane[] _lanes = [.. Enumerable.Range(0, count).Select(_ => new Lane())];
    private bool _isBegun;

    /// <summary>Tells what the tracks of a place are, before their first packet. Packets have their numbers among these.</summary>
    internal void Open(int place, params MediaTrack[] tracks)
    {
        lock (_lanes)
        {
            _lanes[place].Tracks = tracks;
            WriteReady();
        }
    }

    internal void Write(int place, in MediaPacket packet)
    {
        Lane lane = _lanes[place];
        lock (_lanes)
        {
            while (lane.Bytes > MostWaiting)
            {
                // Nobody rings when the work is cancelled.
                const int Milliseconds = 50;
                cancellationToken.ThrowIfCancellationRequested();
                Monitor.Wait(_lanes, Milliseconds);
            }

            lane.Packets.Enqueue(packet);
            lane.Bytes += packet.Data.Length + Overhead;
            WriteReady();
        }
    }

    /// <summary>Tells that a place gets no more packets. One that was not opened is left out.</summary>
    internal void End(int place)
    {
        lock (_lanes)
        {
            _lanes[place].IsEnded = true;
            WriteReady();
        }
    }

    // Writes what nothing earlier can come before.
    private void WriteReady()
    {
        if (!_isBegun)
        {
            if (!Array.TrueForAll(_lanes, lane => lane.IsEnded || lane.Tracks is not null))
                return;
            // Players expect the video first.
            foreach (MediaKind kind in (ReadOnlySpan<MediaKind>)[MediaKind.Video, MediaKind.Audio, MediaKind.Text])
            {
                foreach (Lane lane in _lanes)
                {
                    for (int i = 0; i < lane.Tracks?.Length; i++)
                    {
                        if (lane.Tracks[i].Kind == kind)
                            lane.Indexes[i] = writer.AddTrack(lane.Tracks[i]);
                    }
                }
            }

            _isBegun = true;
        }

        bool hasWritten = false;
        while (FindNext() is { } next)
        {
            MediaPacket packet = next.Packets.Dequeue();
            next.Bytes -= packet.Data.Length + Overhead;
            Write(writer, packet with { Track = next.Indexes[packet.Track] });
            report?.Invoke(next.TimeOf(packet));
            hasWritten = true;
        }

        if (hasWritten)
            Monitor.PulseAll(_lanes);
    }

    /// <summary>Writes a packet, whose times are those of the source.</summary>
    /// <exception cref="MalformedFileException">The new file cannot tell them.</exception>
    internal static void Write(MediaWriter writer, in MediaPacket packet)
    {
        try
        {
            writer.Write(packet);
        }
        catch (ArgumentException exception)
        {
            throw new MalformedFileException($"The times or packets of the file are damaged: {exception.Message}", exception);
        }
    }

    private Lane? FindNext()
    {
        Lane? first = null;
        TimeSpan least = default;
        foreach (Lane lane in _lanes)
        {
            if (!lane.Packets.TryPeek(out MediaPacket packet))
            {
                if (lane.IsEnded)
                    continue;
                return null;
            }

            TimeSpan time = lane.TimeOf(packet);
            if (first is null || time < least)
                (first, least) = (lane, time);
        }

        return first;
    }

    private sealed class Lane
    {
        internal Queue<MediaPacket> Packets { get; } = new();

        internal MediaTrack[]? Tracks
        {
            get;
            set => (field, Indexes) = (value, new int[value?.Length ?? 0]);
        }

        internal int[] Indexes { get; private set; } = [];

        internal long Bytes { get; set; }

        internal bool IsEnded { get; set; }

        internal TimeSpan TimeOf(in MediaPacket packet) => Tracks![packet.Track].TimeBase.ToTimeSpan(packet.DecodeTime);
    }
}

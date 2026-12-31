using System.Collections.Concurrent;
using Darkraise.Imaging.Codecs;
using Darkraise.Media;
using Darkraise.Media.Streaming;
using Darkraise.Video;
using Darkraise.Video.Encoders;

namespace Darkraise.Transcoding;

/// <summary>Decodes a video once and gives its pictures to all that encode it, each of which works on a thread of its own.</summary>
internal sealed class PictureFeed : IDisposable
{
    // How many decoded pictures wait for each encoder.
    private const int MostWaiting = 3;

    // Encoders count in this unit.
    private const int UnitsPerSecond = 90_000;

    private readonly VideoReader _reader;
    private readonly double? _rate;
    private readonly SourceTimes _times;
    private readonly List<BlockingCollection<VideoFrame>> _queues = [];
    private VideoFrame? _first;
    private TimeSpan _firstTime;
    private long _lastTime = -1;
    private long _lastPlace = -1;

    // When the last picture that was read has been shown, whether it was handed on or not.
    private TimeSpan _end;

    // No two pictures are nearer than a unit, so a higher rate leaves none out.
    private PictureFeed(VideoReader reader, double? rate, SourceTimes times) =>
        (_reader, _rate, _times) = (reader, rate < UnitsPerSecond ? rate : null, times);

    /// <summary>How large the pictures are when they are upright.</summary>
    internal (int Width, int Height) Size { get; private set; }

    /// <summary>What the colours of the video mean.</summary>
    internal CicpColour Color { get; private set; } = SourcePictures.ColorOf(null, 0);

    /// <summary>Whether there is a picture at all.</summary>
    internal bool HasPictures => _first is not null;

    internal MediaTrack Track => _reader.Track;

    internal int DamagedPackets => _reader.DamagedPackets;

    /// <summary>How many pictures were handed on.</summary>
    internal long Count { get; private set; }

    /// <summary>Begins with a reader, which is then the feed's, and decodes the first picture.</summary>
    internal static PictureFeed Open(VideoReader reader, double? rate, SourceTimes times, CancellationToken cancellationToken)
    {
        var feed = new PictureFeed(reader, rate, times);
        try
        {
            feed._first = feed.ReadNext(out feed._firstTime, cancellationToken);
            if (feed._first is { } first)
            {
                feed.Size = reader.Track.Rotation is 90 or 270 ? (first.Height, first.Width) : (first.Width, first.Height);
                feed.Color = SourcePictures.ColorOf(first.Color, first.Height);
            }

            return feed;
        }
        catch
        {
            feed.Dispose();
            throw;
        }
    }

    /// <summary>Makes an encoder, before the work begins.</summary>
    /// <param name="conversion">How it encodes.</param>
    /// <param name="keyEvery">At the multiples of which time decoding has to be able to begin; zero for none.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    internal Encoding Prepare(VideoConversion conversion, TimeSpan keyEvery, CancellationToken cancellationToken)
    {
        var queue = new BlockingCollection<VideoFrame>(MostWaiting);
        _queues.Add(queue);
        (int width, int height) = SizeOf(conversion.MaxWidth, conversion.MaxHeight, Size);
        CicpColour color = conversion.Encoder.Color ?? Color;
        VideoEncoderOptions options = conversion.Encoder with
        {
            Color = color,
            KeyEvery = keyEvery,
            KeyInterval = conversion.Encoder.KeyInterval > keyEvery ? conversion.Encoder.KeyInterval : keyEvery,
            Stopping = cancellationToken,
        };
        VideoPacketEncoder encoder = VideoPacketEncoder.Create(options, width, height);
        var scaler = new PictureScaler(width, height, Track.Rotation, color, options.ThreadCount) { Source = Color };
        MediaTrack track = encoder.Track with { Language = Track.Language, Name = Track.Name, IsDefault = Track.IsDefault };
        return new Encoding(track, queue, scaler, encoder, cancellationToken);
    }

    /// <summary>One of those that encode the pictures.</summary>
    internal sealed class Encoding(
        MediaTrack track,
        BlockingCollection<VideoFrame> queue,
        PictureScaler scaler,
        VideoPacketEncoder encoder,
        CancellationToken cancellationToken
    )
    {
        internal MediaTrack Track => track;

        /// <summary>Encodes all pictures, on a thread of its own.</summary>
        internal void Run(Action<MediaPacket> write)
        {
            foreach (VideoFrame frame in queue.GetConsumingEnumerable(cancellationToken))
            {
                using (frame)
                using (VideoFrame own = scaler.Scale(frame, frame.Time))
                    encoder.Write(own);
                Drain();
            }

            encoder.Finish();
            Drain();

            void Drain()
            {
                while (encoder.TryTake(out MediaPacket packet))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    write(packet);
                }
            }
        }
    }

    /// <summary>Decodes all pictures for the encoders.</summary>
    internal void Run(Action<TimeSpan>? report, CancellationToken cancellationToken)
    {
        (VideoFrame? frame, TimeSpan time) = (_first, _firstTime);
        _first = null;
        while (frame is not null)
        {
            VideoFrame? next;
            TimeSpan nextTime;
            using (frame)
            {
                next = ReadNext(out nextTime, cancellationToken);
                // The last one stays until those that were left out behind it have been shown too.
                TimeSpan duration = next is null && _end > time ? _end - time : frame.Duration;
                foreach (BlockingCollection<VideoFrame> queue in _queues)
                    queue.Add(frame.Share(time, frame.Color, duration), cancellationToken);
            }

            Count++;
            report?.Invoke(time);
            (frame, time) = (next, nextTime);
        }

        foreach (BlockingCollection<VideoFrame> queue in _queues)
            queue.CompleteAdding();
    }

    // Reads the next picture that is shown: one that begins before the video does is shown from its start.
    private VideoFrame? ReadNext(out TimeSpan time, CancellationToken cancellationToken)
    {
        // Files that tell times in thousandths put pictures a little before their places.
        const double NearSeconds = 0.002;
        while (_reader.TryRead(out VideoFrame? frame, cancellationToken))
        {
            time = _times.Shift(frame.Time);
            // Damaged files may tell any duration.
            TimeSpan end = time + TimeSpan.FromTicks(Math.Min(frame.Duration.Ticks, long.MaxValue / 2));
            _end = end > _end ? end : _end;
            if (time < TimeSpan.Zero && end > TimeSpan.Zero)
                time = TimeSpan.Zero;
            long units = MediaTimeBase.PerSecond(UnitsPerSecond).FromTimeSpan(time);
            long place = _rate is { } rate ? (long)((time.TotalSeconds + NearSeconds) * rate) : long.MaxValue;
            if (time >= TimeSpan.Zero && units > _lastTime && (_rate is null || place > _lastPlace))
            {
                (_lastTime, _lastPlace) = (units, place);
                return frame;
            }

            frame.Dispose();
        }

        time = default;
        return null;
    }

    /// <summary>How large pictures become that keep their shape and grow in neither direction.</summary>
    internal static (int Width, int Height) SizeOf(int? maxWidth, int? maxHeight, (int Width, int Height) size)
    {
        double part = Math.Min(RoomOf(maxWidth, maxHeight, size), 1);
        return (Fit(size.Width, maxWidth), Fit(size.Height, maxHeight));

        int Fit(int length, int? limit)
        {
            int most = Math.Min(length, limit ?? length),
                even = 2 * (int)Math.Round(length * part / 2, MidpointRounding.AwayFromZero);
            return Math.Max(even > most ? most / 2 * 2 : even, 2);
        }
    }

    /// <summary>How many times larger the pictures could be and still fit; 1 when nothing limits them.</summary>
    internal static double RoomOf(VideoConversion conversion, (int Width, int Height) size) =>
        RoomOf(conversion.MaxWidth, conversion.MaxHeight, size);

    private static double RoomOf(int? maxWidth, int? maxHeight, (int Width, int Height) size)
    {
        double room = Math.Min(
            (double?)maxWidth / size.Width ?? double.PositiveInfinity,
            (double?)maxHeight / size.Height ?? double.PositiveInfinity
        );
        return double.IsPositiveInfinity(room) ? 1 : room;
    }

    public void Dispose()
    {
        _first?.Dispose();
        foreach (BlockingCollection<VideoFrame> queue in _queues)
            queue.Dispose();
        _reader.Dispose();
    }
}

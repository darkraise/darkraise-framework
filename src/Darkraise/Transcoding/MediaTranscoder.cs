using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Media.Streaming;
using Darkraise.Video;

namespace Darkraise.Transcoding;

/// <summary>
/// Makes other media files of media files: with other codecs, sizes and containers, or as a stream of several sizes between which
/// players choose.
/// </summary>
/// <remarks>
/// Of several videos the first that is a default one is taken, or else the first. Files are read while others are written, so that a
/// long video needs no more memory than a short one; an encoder of 1080p holds about 500 MB. A file that begins at another time than 0,
/// as pieces of something longer do, begins at 0 afterwards. Neither HDR nor pixels that are not square are changed. The progress is told
/// by the threads that work, which wait for it.
/// </remarks>
public static class MediaTranscoder
{
    private static readonly MediaTrack[] s_none = [];

    /// <summary>Converts a file into another one, whose name tells the container.</summary>
    /// <param name="path">The file.</param>
    /// <param name="target">
    /// The new file, which replaces one that is there. After an exception it can be there without being whole.
    /// </param>
    /// <param name="options">What is encoded anew; the rest is copied.</param>
    /// <param name="progress">Gets the time in the media up to which it is written, about once for each second.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    /// <returns>What was written, and what was left out.</returns>
    /// <exception cref="ArgumentException">
    /// An option is out of range, the name of the new file tells no container, or the container or codec cannot hold what is asked for.
    /// </exception>
    /// <exception cref="UnsupportedFormatException">
    /// The file is of no format that is known, or what is to be encoded cannot be decoded with these options.
    /// </exception>
    /// <exception cref="FileFormatException">The file is damaged, or over a limit.</exception>
    /// <exception cref="IOException">The new file cannot be written, for one because it is the old one.</exception>
    /// <exception cref="TimeoutException"><see cref="TranscodeSettings.MaxTime"/> was over.</exception>
    public static TranscodeReport Convert(
        string path,
        string target,
        TranscodeOptions options,
        IProgress<TimeSpan>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentException.ThrowIfNullOrEmpty(target);
        using IByteSource source = ByteSource.FromFile(path);
        return Convert(
            source,
            () => MediaWriter.CreateFile(target),
            track => MediaWriter.CanHold(target, track),
            options,
            progress,
            cancellationToken
        );
    }

    /// <summary>Converts a file into another one.</summary>
    /// <param name="source">The bytes of the file, which are not disposed.</param>
    /// <param name="target">Gets the new file, and is not closed. For an MP4 file it has to be able to seek.</param>
    /// <param name="format">The container of the new file.</param>
    /// <param name="options">What is encoded anew; the rest is copied.</param>
    /// <param name="progress">Gets the time in the media up to which it is written, about once for each second.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    /// <returns>What was written, and what was left out.</returns>
    /// <exception cref="ArgumentException">An option is out of range, or the container or codec cannot hold what is asked for.</exception>
    /// <exception cref="UnsupportedFormatException">
    /// The file is of no format that is known, or what is to be encoded cannot be decoded with these options.
    /// </exception>
    /// <exception cref="FileFormatException">The file is damaged, or over a limit.</exception>
    /// <exception cref="TimeoutException"><see cref="TranscodeSettings.MaxTime"/> was over.</exception>
    public static TranscodeReport Convert(
        IByteSource source,
        Stream target,
        MediaFormat format,
        TranscodeOptions options,
        IProgress<TimeSpan>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        return Convert(
            source,
            () => MediaWriter.Create(target, format),
            track => MediaWriter.CanHold(format, track),
            options,
            progress,
            cancellationToken
        );
    }

    /// <summary>Makes a stream of several sizes, for HLS and DASH, in a folder.</summary>
    /// <param name="path">The file.</param>
    /// <param name="folder">Where the files are written; it is made when it is not there. Files of the same names are replaced.</param>
    /// <param name="options">The sizes, and how they are encoded.</param>
    /// <param name="progress">Gets the time in the media up to which it is decoded, about once for each second.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    /// <returns>What was written, and what was left out.</returns>
    /// <exception cref="ArgumentException">An option is out of range, or players cannot take what is asked for.</exception>
    /// <exception cref="UnsupportedFormatException">
    /// The file is of no format that is known, or has no video or no sound that can be decoded with these options.
    /// </exception>
    /// <exception cref="FileFormatException">The file is damaged, or over a limit.</exception>
    /// <exception cref="TimeoutException"><see cref="TranscodeSettings.MaxTime"/> was over.</exception>
    public static StreamPackage WriteLadder(
        string path,
        string folder,
        LadderOptions options,
        IProgress<TimeSpan>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentException.ThrowIfNullOrEmpty(folder);
        using IByteSource source = ByteSource.FromFile(path);
        return WriteLadder(source, StreamPackager.InFolder(folder), options, progress, cancellationToken);
    }

    /// <summary>Makes a stream of several sizes, for HLS and DASH.</summary>
    /// <param name="source">The bytes of the file, which are not disposed.</param>
    /// <param name="create">
    /// Gives the stream for a file, whose name has <c>/</c> between folders. Each is closed when its file is whole, and the playlists
    /// come last.
    /// </param>
    /// <param name="options">The sizes, and how they are encoded.</param>
    /// <param name="progress">Gets the time in the media up to which it is decoded, about once for each second.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    /// <returns>What was written, and what was left out.</returns>
    /// <exception cref="ArgumentException">An option is out of range, or players cannot take what is asked for.</exception>
    /// <exception cref="UnsupportedFormatException">
    /// The file is of no format that is known, or has no video or no sound that can be decoded with these options.
    /// </exception>
    /// <exception cref="FileFormatException">The file is damaged, or over a limit.</exception>
    /// <exception cref="TimeoutException"><see cref="TranscodeSettings.MaxTime"/> was over.</exception>
    public static StreamPackage WriteLadder(
        IByteSource source,
        Func<string, Stream> create,
        LadderOptions options,
        IProgress<TimeSpan>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(create);
        ArgumentNullException.ThrowIfNull(options);
        options.Check();
        return Guarded(options, crew => LadderWork.Run(source, create, options, new Meter(progress), crew), cancellationToken);
    }

    /// <summary>Reads one picture of a video, upright, to show it for the whole.</summary>
    /// <param name="source">The bytes of the file, which are not disposed.</param>
    /// <param name="time">When it is shown; behind the end it is the last one.</param>
    /// <param name="maxWidth">How wide it is at most; null for as wide as it is. Sizes are always even.</param>
    /// <param name="maxHeight">How high it is at most; null for as high as it is.</param>
    /// <param name="options">How video is decoded; null for the defaults.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    /// <returns>The pixels, with 8 bits a sample, or 16 when the video has more than 8.</returns>
    /// <exception cref="ArgumentException">A size is below 2.</exception>
    /// <exception cref="UnsupportedFormatException">The file has no video that can be decoded with these options.</exception>
    /// <exception cref="FileFormatException">The file is damaged, over a limit, or has no picture.</exception>
    public static PixelBuffer ReadPoster(
        IByteSource source,
        TimeSpan time,
        int? maxWidth = null,
        int? maxHeight = null,
        VideoDecodeOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        if (maxWidth < 2)
            throw new ArgumentOutOfRangeException(nameof(maxWidth), maxWidth, "Pictures have at least 2 x 2 pixels.");
        if (maxHeight < 2)
            throw new ArgumentOutOfRangeException(nameof(maxHeight), maxHeight, "Pictures have at least 2 x 2 pixels.");
        using VideoReader reader = VideoReader.Open(source, options, cancellationToken);
        reader.Seek(time, cancellationToken);
        if (!reader.TryRead(out VideoFrame? frame, cancellationToken))
            throw new MalformedFileException("The video has no picture that can be decoded.");
        using (frame)
        {
            int rotation = reader.Track.Rotation;
            (int, int) size = rotation is 90 or 270 ? (frame.Height, frame.Width) : (frame.Width, frame.Height);
            (int width, int height) = PictureFeed.SizeOf(maxWidth, maxHeight, size);
            var scaler = new PictureScaler(
                width,
                height,
                rotation,
                Darkraise.Video.Encoders.SourcePictures.ColorOf(frame.Color, frame.Height),
                Math.Min(Environment.ProcessorCount, 8)
            );
            using VideoFrame own = scaler.Scale(frame, frame.Time);
            return own.ToPixels();
        }
    }

    private static TranscodeReport Convert(
        IByteSource source,
        Func<MediaWriter> create,
        Predicate<MediaTrack> canHold,
        TranscodeOptions options,
        IProgress<TimeSpan>? progress,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Check();
        return Guarded(options, crew => Convert(source, create, canHold, options, new Meter(progress), crew), cancellationToken);
    }

    private static TranscodeReport Convert(
        IByteSource source,
        Func<MediaWriter> create,
        Predicate<MediaTrack> canHold,
        TranscodeOptions options,
        Meter meter,
        Crew crew
    )
    {
        IReadOnlyList<MediaTrack> tracks;
        SourceTimes times;
        using (MediaReader reader = MediaReader.Open(source, null, crew.Token))
            (tracks, times) = (reader.Tracks, SourceTimes.Find(reader, reader.Tracks, crew.Token));
        MediaTrack[] videos = options.KeepsVideo
            ? [.. Of(tracks, MediaKind.Video).OrderBy(track => track.IsDefault ? 0 : 1)]
            : s_none;
        MediaTrack[] sounds = options.KeepsAudio ? Of(tracks, MediaKind.Audio) : s_none;
        MediaTrack[] others = options.KeepsSubtitles ? Of(tracks, MediaKind.Text) : s_none;
        // The order of the new file: the video, the sound, the subtitles.
        var copied = new List<MediaTrack>();
        PictureFeed? pictures = null;
        List<SoundFeed> feeds = [];
        try
        {
            if (videos.Length > 0 && options.Video is not null)
                pictures = PictureFeed.Open(
                    VideoReader.Open(source, options.VideoDecoding, crew.Token),
                    options.MaxFrameRate,
                    times,
                    crew.Token
                );
            else if (Array.Find(videos, canHold) is { } first)
                copied.Add(first);
            if (options.Audio is { } audio)
                feeds = SoundFeed.OpenAll(source, sounds, audio, options, times, crew.Token);
            else
                copied.AddRange(sounds.Where(track => canHold(track)));
            copied.AddRange(others.Where(track => canHold(track)));

            // All that the options can be wrong in is found before the new file is there.
            PictureFeed.Encoding? video = pictures is { HasPictures: true }
                ? pictures.Prepare(options.Video!, TimeSpan.Zero, crew.Token)
                : null;
            MediaTrack[] encoded = [.. video is null ? s_none : [video.Track], .. feeds.Select(feed => feed.Track)];
            if (Array.Find(encoded, track => !canHold(track)) is { } strange)
                throw new ArgumentException($"The container of the new file cannot hold {strange.Codec}.", nameof(options));
            if (encoded.Length + copied.Count == 0)
                throw new UnsupportedFormatException("The file has nothing that the new one could have.");

            using MediaWriter writer = create();
            var mixer = new TrackMixer(writer, encoded.Length + Math.Min(copied.Count, 1), meter.Tell, crew.Token);
            int place = 0;
            if (video is not null)
            {
                Start(video.Track, video.Run, mixer, place++, crew);
                crew.Start(() => pictures!.Run(null, crew.Token));
            }

            foreach (SoundFeed feed in feeds)
                Start(feed.Track, write => feed.Run(write, crew.Token), mixer, place++, crew);
            if (copied.Count > 0)
                StartCopy(source, [.. copied], times, mixer, place, crew);
            crew.Wait();
            writer.Finish();
            HashSet<int> used = [.. copied.Select(track => track.Index), .. feeds.Select(feed => feed.Source.Index)];
            if (video is not null)
                used.Add(pictures!.Track.Index);
            return new TranscodeReport
            {
                Tracks = [.. writer.Tracks],
                LeftOut = [.. tracks.Where(track => !used.Contains(track.Index))],
                PictureCount = pictures?.Count ?? 0,
                DamagedPackets = pictures?.DamagedPackets ?? 0,
            };
        }
        finally
        {
            // Nothing is taken away from a thread that still works.
            crew.Dispose();
            pictures?.Dispose();
            foreach (SoundFeed feed in feeds)
                feed.Dispose();
        }
    }

    /// <summary>Makes a track on a thread of its own.</summary>
    internal static void Start(MediaTrack track, Action<Action<MediaPacket>> work, TrackMixer mixer, int place, Crew crew) =>
        crew.Start(() =>
        {
            mixer.Open(place, track);
            work(packet => mixer.Write(place, packet with { Track = 0 }));
            mixer.End(place);
        });

    /// <summary>Copies the packets of tracks on one thread, which reads the file once for all of them.</summary>
    internal static void StartCopy(
        IByteSource source,
        MediaTrack[] tracks,
        SourceTimes times,
        TrackMixer mixer,
        int place,
        Crew crew
    ) =>
        crew.Start(() =>
        {
            using MediaReader reader = MediaReader.Open(source, null, crew.Token);
            int[] indexes = [.. tracks.Select(track => track.Index)];
            reader.SelectTracks(indexes);
            mixer.Open(place, tracks);
            while (reader.TryRead(out MediaPacket packet, crew.Token))
            {
                int number = Array.IndexOf(indexes, packet.Track);
                mixer.Write(place, times.Shift(packet, tracks[number].TimeBase) with { Track = number });
            }

            mixer.End(place);
        });

    internal static MediaTrack[] Of(IReadOnlyList<MediaTrack> tracks, MediaKind kind) =>
        [.. tracks.Where(track => track.Kind == kind)];

    // Tells a time that is over from what the caller has cancelled.
    private static T Guarded<T>(TranscodeSettings settings, Func<Crew, T> work, CancellationToken cancellationToken)
    {
        using var crew = new Crew(settings.MaxTime, cancellationToken);
        try
        {
            return work(crew);
        }
        catch (OperationCanceledException)
        {
            crew.ThrowIfEnded();
            throw;
        }
    }

    /// <summary>Tells how far the work is, not for every packet.</summary>
    internal sealed class Meter(IProgress<TimeSpan>? progress)
    {
        private static readonly TimeSpan s_step = TimeSpan.FromSeconds(1);

        private TimeSpan _next;

        internal void Tell(TimeSpan time)
        {
            if (progress is null || time < _next)
                return;
            // Damaged files may tell any time.
            _next = time < TimeSpan.MaxValue - s_step ? time + s_step : TimeSpan.MaxValue;
            progress.Report(time);
        }
    }
}

using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Media.Streaming;
using Darkraise.Video;

namespace Darkraise.Transcoding;

/// <summary>
/// Encodes a video in several sizes at once, each into a file of its own, and packages these files. The stream cannot be written at
/// once, because the playlists tell how many bits all of it takes.
/// </summary>
internal static class LadderWork
{
    internal static StreamPackage Run(
        IByteSource source,
        Func<string, Stream> create,
        LadderOptions options,
        MediaTranscoder.Meter meter,
        Crew crew
    )
    {
        IReadOnlyList<MediaTrack> tracks;
        SourceTimes times;
        using (MediaReader reader = MediaReader.Open(source, null, crew.Token))
            (tracks, times) = (reader.Tracks, SourceTimes.Find(reader, reader.Tracks, crew.Token));
        MediaTrack[] sounds = MediaTranscoder.Of(tracks, MediaKind.Audio);
        MediaTrack[] texts =
        [
            .. MediaTranscoder
                .Of(tracks, MediaKind.Text)
                .Where(track => track.Codec is MediaCodecs.WebVtt or MediaCodecs.SubRip && Holds(MediaFormat.Matroska, track)),
        ];
        var parts = new List<Part>();
        List<SoundFeed> feeds = [];
        PictureFeed? pictures = null;
        try
        {
            pictures = PictureFeed.Open(
                VideoReader.Open(source, options.VideoDecoding, crew.Token),
                options.MaxFrameRate,
                times,
                crew.Token
            );
            if (!pictures.HasPictures)
                throw new UnsupportedFormatException("The video has no picture that can be decoded.");
            if (options.Audio is { } audio)
            {
                feeds = SoundFeed.OpenAll(source, sounds, audio, options, times, crew.Token);
                sounds = [.. feeds.Select(feed => feed.Source)];
            }
            else
            {
                sounds = [.. sounds.Where(track => Holds(MediaFormat.Mp4, track))];
            }

            PictureFeed.Encoding[] videos =
            [
                .. Choose(options.Videos, pictures.Size)
                    .Select(video => pictures.Prepare(video, options.Package.SegmentDuration, crew.Token)),
            ];
            foreach (MediaTrack track in videos.Select(video => video.Track).Concat(feeds.Select(feed => feed.Track)))
            {
                if (!StreamPackager.CanTake(track, options.Package.Format))
                    throw new ArgumentException($"Players cannot take {track.Codec} in this format.", nameof(options));
            }

            foreach (PictureFeed.Encoding video in videos)
            {
                MediaWriter writer = Add(MediaFormat.Mp4);
                writer.AddTrack(video.Track);
                crew.Start(() =>
                {
                    video.Run(packet => TrackMixer.Write(writer, packet));
                    writer.Finish();
                });
            }

            if (sounds.Length > 0)
            {
                var mixer = new TrackMixer(Add(MediaFormat.Mp4), Math.Max(feeds.Count, 1), null, crew.Token);
                if (options.Audio is null)
                    MediaTranscoder.StartCopy(source, sounds, times, mixer, 0, crew);
                for (int i = 0; i < feeds.Count; i++)
                {
                    SoundFeed feed = feeds[i];
                    MediaTranscoder.Start(feed.Track, write => feed.Run(write, crew.Token), mixer, i, crew);
                }
            }

            if (texts.Length > 0)
            {
                var mixer = new TrackMixer(Add(MediaFormat.Matroska), 1, null, crew.Token);
                MediaTranscoder.StartCopy(source, texts, times, mixer, 0, crew);
            }

            crew.Start(() => pictures.Run(meter.Tell, crew.Token));
            crew.Wait();

            var readers = new List<MediaReader>();
            try
            {
                foreach (Part part in parts)
                    readers.Add(MediaReader.Open(part.Finish(), null, crew.Token));

                StreamPackage package = StreamPackager.Write(readers, create, options.Package, crew.Token);
                // What players cannot take of the sound is known only now, and what has nothing.
                HashSet<int> used =
                [
                    pictures.Track.Index,
                    .. sounds.Select(track => track.Index),
                    .. texts.Select(track => track.Index),
                ];
                int soundPart = parts.Count - (texts.Length > 0 ? 2 : 1),
                    textPart = parts.Count - 1;
                foreach ((int part, MediaTrack track) in package.LeftOut)
                {
                    if (sounds.Length > 0 && part == soundPart)
                        used.Remove(sounds[track.Index].Index);
                    else if (texts.Length > 0 && part == textPart)
                        used.Remove(texts[track.Index].Index);
                }

                return package with
                {
                    Renditions = [.. package.Renditions.Select(one => one with { Source = 0 })],
                    LeftOut = [.. tracks.Where(track => !used.Contains(track.Index)).Select(track => (0, track))],
                };
            }
            finally
            {
                foreach (MediaReader reader in readers)
                    reader.Dispose();
            }
        }
        finally
        {
            // Nothing is taken away from a thread that still works.
            crew.Dispose();
            foreach (Part part in parts)
                part.Dispose();
            foreach (SoundFeed feed in feeds)
                feed.Dispose();
            pictures?.Dispose();
        }

        static bool Holds(MediaFormat format, MediaTrack track) => MediaWriter.CanHold(format, track);

        MediaWriter Add(MediaFormat format)
        {
            parts.Add(new Part(options.TemporaryFolder ?? Path.GetTempPath(), format));
            return parts[^1].Writer;
        }
    }

    /// <summary>
    /// Leaves out the videos that are larger than the source when there is one of its size, and else all but the smallest of these.
    /// </summary>
    internal static List<VideoConversion> Choose(IReadOnlyList<VideoConversion> videos, (int Width, int Height) size)
    {
        double[] rooms = [.. videos.Select(video => PictureFeed.RoomOf(video, size))];
        double[] larger = [.. rooms.Where(room => room > 1)];
        double most = larger.Length == 0 || rooms.Contains(1) ? 1 : larger.Min();
        return [.. videos.Where((_, i) => rooms[i] <= most)];
    }

    // A file that is there only as long as it is needed.
    private sealed class Part : IDisposable
    {
        private readonly FileStream _stream;
        private IByteSource? _bytes;

        internal Part(string folder, MediaFormat format)
        {
            const int Buffer = 1 << 16;
            string path = Path.Combine(folder, $"darkraise-{Path.GetRandomFileName()}.tmp");
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
                BufferSize = Buffer,
                Options = FileOptions.DeleteOnClose,
            };
            // Others may read the folder for such files, and the video is none of their business.
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            _stream = new FileStream(path, options);
            Writer = MediaWriter.Create(_stream, format);
        }

        internal MediaWriter Writer { get; }

        /// <summary>Completes the file, which is read from then on.</summary>
        internal IByteSource Finish()
        {
            Writer.Finish();
            _stream.Position = 0;
            return _bytes = ByteSource.FromStream(_stream, 1);
        }

        public void Dispose()
        {
            Writer.Dispose();
            _bytes?.Dispose();
            _stream.Dispose();
        }
    }
}

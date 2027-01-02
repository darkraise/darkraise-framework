namespace Darkraise.Media.Streaming;

/// <summary>
/// Packages media for streaming with HLS and DASH: cuts its tracks into segments, without decoding them, and writes the playlists
/// that tell players of them. A player can change between the videos of several sources, which show the same with more or fewer bits.
/// </summary>
public static class StreamPackager
{
    private const string HlsName = "main.m3u8";
    private const string DashName = "main.mpd";

    /// <summary>Writes a package into a folder, which is made when it is not there. Files of the same names are replaced.</summary>
    /// <param name="sources">
    /// The media, which are read from their beginning. Of each one video is taken, the sound of the first that has any, the subtitles of
    /// the first that has any, and both of all that have no video.
    /// </param>
    /// <param name="folder">Where the files are written.</param>
    /// <param name="options">How it is packaged; null for the defaults.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    /// <exception cref="ArgumentException">
    /// There is nothing in the sources that a player could take, or a packet that the segments cannot hold, or an option is out of range.
    /// </exception>
    /// <exception cref="Darkraise.Imaging.FileFormatException">A source is damaged.</exception>
    /// <exception cref="IOException">A file cannot be written, for one because it is a source.</exception>
    public static StreamPackage Write(
        IReadOnlyList<MediaReader> sources,
        string folder,
        StreamPackageOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        return Write(sources, InFolder(folder), options, cancellationToken);
    }

    /// <summary>Makes files in a folder, and the folders that they need.</summary>
    internal static Func<string, Stream> InFolder(string folder) =>
        name =>
        {
            string path = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Shared with nobody, a source that is being read cannot be cut off here.
            return new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        };

    /// <summary>Writes a package to streams.</summary>
    /// <param name="sources">
    /// The media, which are read from their beginning. Of each one video is taken, the sound of the first that has any, the subtitles of
    /// the first that has any, and both of all that have no video.
    /// </param>
    /// <param name="create">
    /// Gives the stream for a file, whose name has <c>/</c> between folders. Each is closed when its file is whole, and the playlists
    /// come last: what is there without them, after an exception, is not whole.
    /// </param>
    /// <param name="options">How it is packaged; null for the defaults.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    /// <exception cref="ArgumentException">
    /// There is nothing in the sources that a player could take, or a packet that the segments cannot hold, or an option is out of range.
    /// </exception>
    /// <exception cref="Darkraise.Imaging.FileFormatException">A source is damaged.</exception>
    public static StreamPackage Write(
        IReadOnlyList<MediaReader> sources,
        Func<string, Stream> create,
        StreamPackageOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(create);
        options ??= new StreamPackageOptions();
        options.Check();

        var left = new List<(int, MediaTrack)>();
        List<MediaTrack>[] chosen = Choose(sources, options.Format, left);
        if (chosen.All(tracks => tracks.Count == 0))
            throw new ArgumentException("The sources have nothing that a player could take.", nameof(sources));

        SourceTimes times = FindTimes(sources, chosen, cancellationToken);
        (IReadOnlyList<TimeSpan>? cuts, TimeSpan end) = FindCuts(sources, chosen, times, options, cancellationToken);
        var writers = new List<SegmentWriter>();
        var texts = new List<SubtitleFile>();
        var budget = new SubtitleFile.Budget();
        try
        {
            for (int i = 0; i < sources.Count; i++)
                WriteSource(
                    sources[i],
                    i,
                    chosen[i],
                    times,
                    new Cuts(cuts, end),
                    options,
                    create,
                    writers,
                    texts,
                    budget,
                    cancellationToken
                );
            SegmentWriter[] filled = [.. writers.Where(writer => writer.Segments.Count > 0)];
            if (filled.Length == 0)
                throw new ArgumentException("The tracks of the sources are empty.", nameof(sources));
            left.AddRange(writers.Where(writer => writer.Segments.Count == 0).Select(writer => (writer.Source, writer.Track)));
            left.AddRange(texts.Where(text => text.Count == 0).Select(text => (text.Source, text.Track)));
            texts.RemoveAll(text => text.Count == 0);
            StreamDescription description = new(filled, texts, options);
            foreach (SubtitleFile text in texts)
                Put(create, text.Name, text.ToBytes(options.Format));
            foreach ((string name, byte[] playlist) in HlsPlaylists.Write(description, HlsName))
                Put(create, name, playlist);
            if (options.Format == MediaFormat.Mp4)
                Put(create, DashName, DashManifest.Write(description));
            return new StreamPackage
            {
                HlsFile = HlsName,
                DashFile = options.Format == MediaFormat.Mp4 ? DashName : null,
                Duration = description.Duration,
                Renditions = description.Renditions,
                LeftOut = left,
            };
        }
        finally
        {
            foreach (SegmentWriter writer in writers)
            {
                try
                {
                    writer.Dispose();
                }
                catch (IOException)
                {
                    // Nothing is open when the work went well, and else what failed before tells more.
                }
            }
        }
    }

    private sealed record Cuts(IReadOnlyList<TimeSpan>? Times, TimeSpan End);

    private static void Put(Func<string, Stream> create, string name, byte[] data)
    {
        using Stream stream = create(name) ?? throw new InvalidOperationException($"No stream was given for '{name}'.");
        stream.Write(data);
    }

    // One source with a video gives the sound, and one the subtitles, for the others have the same.
    private static List<MediaTrack>[] Choose(IReadOnlyList<MediaReader> sources, MediaFormat format, List<(int, MediaTrack)> left)
    {
        var given = new HashSet<MediaKind>();
        var all = new List<MediaTrack>[sources.Count];
        for (int i = 0; i < all.Length; i++)
        {
            MediaTrack[] usable = [.. sources[i].Tracks.Where(track => CanTake(track, format))];
            MediaTrack[] videos = [.. usable.Where(track => track.Kind == MediaKind.Video)];
            MediaTrack? video = Array.Find(videos, track => track.IsDefault) ?? videos.FirstOrDefault();
            all[i] =
            [
                .. usable.Where(track =>
                    track.Kind == MediaKind.Video ? track == video : video is null || !given.Contains(track.Kind)
                ),
            ];
            left.AddRange(sources[i].Tracks.Except(all[i]).Select(track => (i, track)));
            given.UnionWith(all[i].Select(track => track.Kind));
        }

        return all;
    }

    /// <summary>Whether players can take a track in the segments of a format.</summary>
    internal static bool CanTake(MediaTrack track, MediaFormat format) =>
        track.Kind switch
        {
            MediaKind.Video => track.Codec is MediaCodecs.H264 or MediaCodecs.Hevc or MediaCodecs.Av1 or MediaCodecs.Vp9
                && MediaWriter.CanHold(format, track),
            MediaKind.Audio => track.Codec
                is MediaCodecs.Aac
                    or MediaCodecs.Mp3
                    or MediaCodecs.Opus
                    or MediaCodecs.Flac
                    or MediaCodecs.Alac
                    or MediaCodecs.Ac3
                    or MediaCodecs.Eac3
                && !(format == MediaFormat.MpegTs && track.Codec == MediaCodecs.Opus)
                && MediaWriter.CanHold(format, track),
            _ => !track.IsEncrypted && track.Codec is MediaCodecs.WebVtt or MediaCodecs.SubRip,
        };

    // The sources show the same, so the one time at which the earliest begins is 0 for all of them.
    private static SourceTimes FindTimes(
        IReadOnlyList<MediaReader> sources,
        List<MediaTrack>[] chosen,
        CancellationToken cancellationToken
    )
    {
        SourceTimes? first = null;
        for (int i = 0; i < chosen.Length; i++)
        {
            if (chosen[i].TrueForAll(track => track.Kind is not (MediaKind.Video or MediaKind.Audio)))
                continue;
            SourceTimes own = SourceTimes.Find(sources[i], chosen[i], cancellationToken);
            if (first is null || own.Begin < first.Value.Begin)
                first = own;
        }

        return first ?? default;
    }

    // The sound and the other videos are cut where the first video is, and where it can be is known only from its pictures.
    private static (IReadOnlyList<TimeSpan>? Times, TimeSpan End) FindCuts(
        IReadOnlyList<MediaReader> sources,
        List<MediaTrack>[] chosen,
        SourceTimes times,
        StreamPackageOptions options,
        CancellationToken cancellationToken
    )
    {
        const int Kinds = 2;
        for (int i = 0; i < Kinds * sources.Count; i++)
        {
            MediaKind kind = i < sources.Count ? MediaKind.Video : MediaKind.Audio;
            MediaReader source = sources[i % sources.Count];
            if (chosen[i % sources.Count].Find(track => track.Kind == kind) is not { } leading)
                continue;
            var grid = new SegmentGrid(options.SegmentDuration, null, default);
            var cuts = new List<TimeSpan>();
            TimeSpan end = default;
            source.SelectTracks(leading.Index);
            source.Rewind(cancellationToken);
            for (bool isFirst = true; source.TryRead(out MediaPacket read, cancellationToken); isFirst = false)
            {
                MediaPacket packet = times.Shift(read, leading.TimeBase);
                TimeSpan time = leading.TimeBase.ToTimeSpan(packet.Time);
                if ((packet.IsKey || kind == MediaKind.Audio) && grid.IsNext(time) && !isFirst)
                    cuts.Add(time);
                TimeSpan last = leading.TimeBase.ToTimeSpan(packet.Time + packet.Duration);
                end = last > end ? last : end;
            }

            // Nobody needs a segment for the last bit.
            if (cuts.Count > 0 && end - cuts[^1] < options.SegmentDuration / 8)
                cuts.RemoveAt(cuts.Count - 1);
            return (cuts, end);
        }

        return (null, default);
    }

    private static void WriteSource(
        MediaReader source,
        int index,
        List<MediaTrack> chosen,
        SourceTimes times,
        Cuts cuts,
        StreamPackageOptions options,
        Func<string, Stream> create,
        List<SegmentWriter> writers,
        List<SubtitleFile> texts,
        SubtitleFile.Budget budget,
        CancellationToken cancellationToken
    )
    {
        if (chosen.Count == 0)
            return;
        var own = new Dictionary<int, SegmentWriter>();
        var ownTexts = new Dictionary<int, SubtitleFile>();
        foreach (MediaTrack track in chosen)
        {
            if (track.Kind is not (MediaKind.Video or MediaKind.Audio))
            {
                ownTexts[track.Index] = new SubtitleFile($"text-{texts.Count + 1}", index, track, budget);
                texts.Add(ownTexts[track.Index]);
                continue;
            }

            string kind = track.Kind == MediaKind.Video ? "video" : "audio";
            string id = $"{kind}-{writers.Count(writer => writer.Track.Kind == track.Kind) + 1}";
            var grid = new SegmentGrid(options.SegmentDuration, cuts.Times, cuts.End);
            own[track.Index] = new SegmentWriter(id, index, track, grid, options, create);
            writers.Add(own[track.Index]);
        }

        source.SelectTracks([.. chosen.Select(track => track.Index)]);
        source.Rewind(cancellationToken);
        while (source.TryRead(out MediaPacket read, cancellationToken))
        {
            MediaPacket packet = times.Shift(read, source.Tracks[read.Track].TimeBase);
            if (own.TryGetValue(packet.Track, out SegmentWriter? writer))
                writer.Write(packet);
            else
                ownTexts[packet.Track].Add(packet);
        }

        foreach (SegmentWriter writer in own.Values)
            writer.Finish();
    }
}

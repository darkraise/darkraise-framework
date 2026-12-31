using System.Text.RegularExpressions;

namespace Darkraise.Media.Streaming;

/// <summary>A track with what playlists tell about it.</summary>
internal sealed class RenditionDescription
{
    internal RenditionDescription(SegmentWriter writer, TimeSpan segmentDuration)
    {
        Writer = writer;
        IReadOnlyList<Segment> segments = writer.Segments;
        Starts = new long[segments.Count];
        Lengths = new long[segments.Count];
        for (int i = 0; i < segments.Count; i++)
            Starts[i] = Math.Max(segments[i].Start, i == 0 ? 0 : Starts[i - 1] + 1);
        // One segment is shown until the next begins.
        for (int i = 0; i < segments.Count; i++)
            Lengths[i] = Math.Max((i + 1 < segments.Count ? Starts[i + 1] : segments[i].End) - Starts[i], 1);
        double seconds = SecondsOf(Starts[^1]) + SecondsOf(Lengths[^1]) - SecondsOf(Starts[0]);
        BitRate = RateOf(segments.Sum(segment => segment.Size), seconds);
        PeakBitRate = Math.Max(PeakOf(segments, segmentDuration.TotalSeconds / 2), BitRate);
        // One picture has no rate.
        PicturesPerSecond = Track.Kind == MediaKind.Video && writer.PictureCount > 1 ? writer.PictureCount / seconds : 0;
        Codec = CodecStrings.Of(Track) ?? Track.Codec;
        End = TimeSpan.FromSeconds(Math.Min(SecondsOf(Starts[^1]) + SecondsOf(Lengths[^1]), StreamDescription.MostSeconds));
        Language = StreamDescription.LanguageOf(Track);
    }

    internal SegmentWriter Writer { get; }

    internal string Id => Writer.Id;

    internal MediaTrack Track => Writer.Track;

    internal string Codec { get; }

    internal string? Language { get; }

    /// <summary>When each segment begins, in the unit of <see cref="SegmentWriter.TimeBase"/>.</summary>
    internal long[] Starts { get; }

    internal long[] Lengths { get; }

    internal long BitRate { get; }

    internal long PeakBitRate { get; }

    internal double PicturesPerSecond { get; }

    internal TimeSpan End { get; }

    /// <summary>The size that it is shown with.</summary>
    internal (int Width, int Height) Size =>
        Track.Rotation is 90 or 270 ? (Track.Height, Track.Width) : (Track.Width, Track.Height);

    internal double SecondsOf(long time) => (double)time * Writer.TimeBase.Numerator / Writer.TimeBase.Denominator;

    /// <summary>Whether the segments of another begin when its own do, so that a player can change between them anywhere.</summary>
    internal bool IsAlignedWith(RenditionDescription other)
    {
        const double Near = 0.002;
        if (Starts.Length != other.Starts.Length)
            return false;
        for (int i = 0; i < Starts.Length; i++)
        {
            if (Math.Abs(SecondsOf(Starts[i]) - other.SecondsOf(other.Starts[i])) > Near)
                return false;
        }

        return true;
    }

    private static long RateOf(long bytes, double seconds) => (long)Math.Ceiling(bytes * 8 / seconds);

    // RFC 8216, 4.1: the most of any segments behind each other that last long enough together. A short one alone tells nothing about
    // the rate that a player needs.
    private long PeakOf(IReadOnlyList<Segment> segments, double least)
    {
        long bytes = 0,
            peak = 0;
        double seconds = 0;
        for (int first = 0, next = 0; first < segments.Count; first++)
        {
            for (; next < segments.Count && seconds < least; next++)
            {
                bytes += segments[next].Size;
                seconds += SecondsOf(Lengths[next]);
            }

            if (seconds < least)
                break;
            peak = Math.Max(peak, RateOf(bytes, seconds));
            bytes -= segments[first].Size;
            seconds -= SecondsOf(Lengths[first]);
        }

        return peak;
    }
}

/// <summary>What the playlists of a package tell.</summary>
internal sealed partial class StreamDescription
{
    internal StreamDescription(
        IEnumerable<SegmentWriter> writers,
        IReadOnlyList<SubtitleFile> texts,
        StreamPackageOptions options
    )
    {
        (Texts, Options) = (texts, options);
        RenditionDescription[] all = [.. writers.Select(writer => new RenditionDescription(writer, options.SegmentDuration))];
        Videos = [.. all.Where(one => one.Track.Kind == MediaKind.Video)];
        Sounds = [.. all.Where(one => one.Track.Kind == MediaKind.Audio)];
        Duration = all.Max(one => one.End);
        Renditions =
        [
            .. all.Select(one => new StreamRendition
            {
                Id = one.Id,
                Source = one.Writer.Source,
                Track = one.Track,
                Codec = one.Codec,
                SegmentCount = one.Starts.Length,
                BitRate = one.BitRate,
                PeakBitRate = one.PeakBitRate,
            }),
            .. texts.Select(text => new StreamRendition
            {
                Id = text.Id,
                Source = text.Source,
                Track = text.Track,
                Codec = "wvtt",
                SegmentCount = 1,
            }),
        ];
    }

    internal StreamPackageOptions Options { get; }

    internal IReadOnlyList<RenditionDescription> Videos { get; }

    internal IReadOnlyList<RenditionDescription> Sounds { get; }

    internal IReadOnlyList<SubtitleFile> Texts { get; }

    internal IReadOnlyList<StreamRendition> Renditions { get; }

    internal TimeSpan Duration { get; }

    /// <summary>The most that is told of any time: damaged files have some that nothing can be told of.</summary>
    internal const double MostSeconds = 1e10;

    /// <summary>The language of a track; null when nobody told it, or what stands there is none.</summary>
    internal static string? LanguageOf(MediaTrack track) =>
        track.Language is { } language && language != "und" && Language().IsMatch(language) ? language : null;

    [GeneratedRegex("^[A-Za-z]{2,8}(-[A-Za-z0-9]{1,8})*\\z", RegexOptions.CultureInvariant)]
    private static partial Regex Language();
}

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Imaging;

namespace Darkraise.Media.Streaming;

/// <summary>Gathers the subtitles of a track, which players of HLS and DASH both take as one file of WebVTT.</summary>
internal sealed partial class SubtitleFile(string id, int source, MediaTrack track)
{
    /// <summary>The most letters that the cues of a track may have, for they are gathered before they are written.</summary>
    internal const int MostLetters = 1 << 25;

    private readonly StringBuilder _cues = new();

    internal string Id => id;

    internal string Name => id + ".vtt";

    internal int Source => source;

    internal MediaTrack Track => track;

    internal int Count { get; private set; }

    /// <summary>When the last has been shown.</summary>
    internal TimeSpan End { get; private set; }

    internal void Add(in MediaPacket packet)
    {
        TimeSpan unknown = TimeSpan.FromSeconds(5),
            most = TimeSpan.FromSeconds(StreamDescription.MostSeconds),
            start = track.TimeBase.ToTimeSpan(packet.Time),
            end = packet.Duration > 0 ? track.TimeBase.ToTimeSpan(packet.Time + packet.Duration)
            : start < most ? start + unknown
            : start;
        string text = Encoding.UTF8.GetString(packet.Data.Span);
        text = Clean(track.Codec == MediaCodecs.SubRip ? FromSubRip(text) : text);
        if (end <= TimeSpan.Zero || end > most || text.Length == 0)
            return;
        if (text.Length > MostLetters - _cues.Length)
            throw new ImageLimitExceededException($"The subtitles of a track have more than {MostLetters} letters.");
        Count++;
        End = end > End ? end : End;
        _cues.Append(CultureInfo.InvariantCulture, $"\n{Tell(start)} --> {Tell(end)}\n{text}\n");
    }

    internal byte[] ToBytes(MediaFormat format)
    {
        var file = new StringBuilder("WEBVTT\n");
        // The clock of a transport stream does not begin at 0.
        if (format == MediaFormat.MpegTs)
            file.Append(CultureInfo.InvariantCulture, $"X-TIMESTAMP-MAP=MPEGTS:{MpegTs.TsWriter.Lead},LOCAL:00:00:00.000\n");
        // Behind the first line stand the looks and the places of the cues.
        if (track.Codec == MediaCodecs.WebVtt)
        {
            string head = Encoding.UTF8.GetString(track.CodecData.Span).ReplaceLineEndings("\n");
            int line = head.IndexOf('\n');
            string rest = line < 0 ? "" : head[line..].Trim('\n');
            if (rest.Length > 0 && !rest.Contains("-->", StringComparison.Ordinal))
                file.Append('\n').Append(rest).Append('\n');
        }

        file.Append(_cues);
        return Encoding.UTF8.GetBytes(file.ToString());
    }

    // SubRip has only the marks for bold, italic and underlined letters in common with WebVTT, and no escapes.
    private static string FromSubRip(string text) =>
        SubRipMark()
            .Replace(
                text,
                mark =>
                    mark.Groups["same"].Success ? mark.Value.ToLowerInvariant()
                    : mark.Value == "&" ? "&amp;"
                    : mark.Value == "<" ? "&lt;"
                    : ""
            );

    [GeneratedRegex(
        """(?<same></?[biu]>)|</?font[^<>]*>|\{\\[^{}]*\}|[&<]""",
        RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant
    )]
    private static partial Regex SubRipMark();

    // An empty line would end the cue, and an arrow begin another.
    private static string Clean(string text)
    {
        string[] lines = text.ReplaceLineEndings("\n")
            .Replace("\0", "", StringComparison.Ordinal)
            .Replace("-->", "--&gt;", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return string.Join('\n', lines.Where(line => !string.IsNullOrWhiteSpace(line)));
    }

    private static string Tell(TimeSpan time)
    {
        time = time < TimeSpan.Zero ? TimeSpan.Zero : time;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{(long)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}.{time.Milliseconds:000}"
        );
    }
}

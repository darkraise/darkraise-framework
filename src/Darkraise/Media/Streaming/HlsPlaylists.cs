using System.Globalization;
using System.Text;

namespace Darkraise.Media.Streaming;

/// <summary>Writes the playlists of HLS (RFC 8216).</summary>
internal static class HlsPlaylists
{
    private const string TextGroup = "text";

    // The curves of HDR (ITU-T H.273).
    private const int Perceptual = 16,
        HybridLogGamma = 18;

    /// <summary>Writes one for each track, and last the one with which a player begins.</summary>
    internal static IEnumerable<(string Name, byte[] Data)> Write(StreamDescription description, string mainName)
    {
        foreach (RenditionDescription one in description.Videos.Concat(description.Sounds))
            yield return (NameOf(one.Id), WriteTrack(one, description));
        foreach (SubtitleFile text in description.Texts)
            yield return (NameOf(text.Id), WriteText(text, description));
        yield return (mainName, WriteMain(description));
    }

    private static string NameOf(string id) => id + ".m3u8";

    private static StringBuilder Begin(StreamDescription description)
    {
        const int WithHeads = 7,
            WithRanges = 4;
        var list = new StringBuilder("#EXTM3U\n");
        int version = description.Options.Format == MediaFormat.Mp4 ? WithHeads : WithRanges;
        return list.Append(CultureInfo.InvariantCulture, $"#EXT-X-VERSION:{version}\n");
    }

    private static byte[] End(StringBuilder list) => Encoding.UTF8.GetBytes(list.ToString());

    private static byte[] WriteTrack(RenditionDescription one, StreamDescription description)
    {
        StringBuilder list = Begin(description);
        SegmentWriter writer = one.Writer;
        double[] seconds = [.. one.Lengths.Select(one.SecondsOf)];
        // A track that begins late has to stay beside the others.
        seconds[0] += one.SecondsOf(one.Starts[0]);
        WriteHead(list, seconds.Max());
        if (writer.IsClosed)
            list.Append("#EXT-X-INDEPENDENT-SEGMENTS\n");
        bool isSingleFile = description.Options.IsSingleFile;
        if (writer.HeadSize > 0)
        {
            list.Append(CultureInfo.InvariantCulture, $"#EXT-X-MAP:URI=\"{writer.HeadName}\"");
            if (isSingleFile)
                list.Append(CultureInfo.InvariantCulture, $",BYTERANGE=\"{writer.HeadSize}@0\"");
            list.Append('\n');
        }

        for (int i = 0; i < seconds.Length; i++)
        {
            Segment segment = writer.Segments[i];
            list.Append(CultureInfo.InvariantCulture, $"#EXTINF:{seconds[i]:0.000###},\n");
            if (isSingleFile)
                list.Append(CultureInfo.InvariantCulture, $"#EXT-X-BYTERANGE:{segment.Size}@{segment.Offset}\n");
            list.Append(writer.NameOf((i + 1).ToString(CultureInfo.InvariantCulture))).Append('\n');
        }

        return End(list.Append("#EXT-X-ENDLIST\n"));
    }

    private static byte[] WriteText(SubtitleFile text, StreamDescription description)
    {
        double seconds = Math.Max((text.End > description.Duration ? text.End : description.Duration).TotalSeconds, 0.001);
        StringBuilder list = Begin(description);
        WriteHead(list, seconds);
        list.Append(CultureInfo.InvariantCulture, $"#EXTINF:{seconds:0.000###},\n{text.Name}\n#EXT-X-ENDLIST\n");
        return End(list);
    }

    private static void WriteHead(StringBuilder list, double longest) =>
        list.Append(
            CultureInfo.InvariantCulture,
            $"#EXT-X-TARGETDURATION:{Math.Max((long)Math.Round(longest, MidpointRounding.AwayFromZero), 1)}\n#EXT-X-PLAYLIST-TYPE:VOD\n"
        );

    private static byte[] WriteMain(StreamDescription description)
    {
        StringBuilder list = Begin(description);
        if (description.Videos.Concat(description.Sounds).All(one => one.Writer.IsClosed))
            list.Append("#EXT-X-INDEPENDENT-SEGMENTS\n");
        if (description.Texts.Count > 0)
        {
            var names = new HashSet<string>();
            foreach (SubtitleFile text in description.Texts)
                WriteMedia(list, "SUBTITLES", TextGroup, text.Id, text.Track, names, false, null);
        }

        List<List<RenditionDescription>> groups = GroupSounds(description.Sounds);
        // Sound that is alone and has no other language needs no list of what can be chosen.
        if (description.Videos.Count == 0 && groups.TrueForAll(group => group.Count == 1))
        {
            groups.ForEach(group => WriteVariant(list, group[0], null, null, description));
            return End(list);
        }

        for (int i = 0; i < groups.Count; i++)
        {
            var names = new HashSet<string>();
            RenditionDescription first = groups[i].Find(sound => sound.Track.IsDefault) ?? groups[i][0];
            foreach (RenditionDescription sound in groups[i])
                WriteMedia(list, "AUDIO", GroupOf(i), sound.Id, sound.Track, names, sound == first, sound.Track.Channels);
        }

        if (description.Videos.Count == 0)
        {
            for (int i = 0; i < groups.Count; i++)
                WriteVariant(list, groups[i][0], groups[i], GroupOf(i), description);
        }

        foreach (RenditionDescription video in description.Videos)
        {
            if (groups.Count == 0)
                WriteVariant(list, video, null, null, description);
            for (int i = 0; i < groups.Count; i++)
                WriteVariant(list, video, groups[i], GroupOf(i), description);
        }

        return End(list);

        static string GroupOf(int index) => string.Create(CultureInfo.InvariantCulture, $"audio-{index + 1}");
    }

    // A player takes one of the groups, by the codecs that it knows and the bits that it can load, and lets its user choose a language
    // in it. So each has one codec and one source where that is possible, and all have every language.
    private static List<List<RenditionDescription>> GroupSounds(IReadOnlyList<RenditionDescription> sounds)
    {
        var groups = new List<List<RenditionDescription>>();
        foreach (RenditionDescription sound in sounds)
        {
            List<RenditionDescription>? group = groups.Find(group =>
                group[0].Codec == sound.Codec
                && !group.Exists(other => other.Writer.Source != sound.Writer.Source && other.Language == sound.Language)
            );
            if (group is null)
                groups.Add([sound]);
            else
                group.Add(sound);
        }

        foreach (List<RenditionDescription> group in groups)
        {
            foreach (string? language in sounds.Select(sound => sound.Language).Distinct())
            {
                if (!group.Exists(sound => sound.Language == language))
                    group.Add(sounds.First(sound => sound.Language == language));
            }
        }

        // Two languages in two codecs came to be the same group twice.
        var sets = new List<List<RenditionDescription>>();
        foreach (List<RenditionDescription> group in groups)
        {
            if (!sets.Exists(set => set.Count == group.Count && set.TrueForAll(group.Contains)))
                sets.Add(group);
        }

        return sets;
    }

    private static void WriteMedia(
        StringBuilder list,
        string type,
        string group,
        string id,
        MediaTrack track,
        HashSet<string> names,
        bool isDefault,
        int? channels
    )
    {
        string? language = StreamDescription.LanguageOf(track);
        // Names of a group differ, and the same sound has the same in all.
        string own = Quotable(track.Name ?? language ?? (type == "AUDIO" ? "Audio" : "Subtitles")),
            name = own;
        for (int i = 2; !names.Add(name); i++)
            name = string.Create(CultureInfo.InvariantCulture, $"{own} {i}");
        list.Append(CultureInfo.InvariantCulture, $"#EXT-X-MEDIA:TYPE={type},GROUP-ID=\"{group}\",NAME=\"{name}\"");
        if (language is not null)
            list.Append(CultureInfo.InvariantCulture, $",LANGUAGE=\"{Quotable(language)}\"");
        list.Append(isDefault ? ",DEFAULT=YES,AUTOSELECT=YES" : ",DEFAULT=NO,AUTOSELECT=YES");
        if (channels > 0)
            list.Append(CultureInfo.InvariantCulture, $",CHANNELS=\"{channels}\"");
        list.Append(CultureInfo.InvariantCulture, $",URI=\"{NameOf(id)}\"\n");
    }

    private static void WriteVariant(
        StringBuilder list,
        RenditionDescription one,
        List<RenditionDescription>? sounds,
        string? soundGroup,
        StreamDescription description
    )
    {
        bool isSound = one.Track.Kind == MediaKind.Audio;
        long peak = (isSound ? 0 : one.PeakBitRate) + (sounds?.Max(sound => sound.PeakBitRate) ?? 0),
            average = (isSound ? 0 : one.BitRate) + (sounds?.Max(sound => sound.BitRate) ?? 0);
        if (sounds is null)
            (peak, average) = (one.PeakBitRate, one.BitRate);
        string codecs = string.Join(',', (sounds ?? []).Prepend(one).Select(sound => CodecOf(sound.Codec)).Distinct());
        list.Append(
            CultureInfo.InvariantCulture,
            $"#EXT-X-STREAM-INF:BANDWIDTH={peak},AVERAGE-BANDWIDTH={average},CODECS=\"{codecs}\""
        );
        if (one.Size is { Width: > 0, Height: > 0 } size)
            list.Append(CultureInfo.InvariantCulture, $",RESOLUTION={size.Width}x{size.Height}");
        if (one.PicturesPerSecond > 0)
            list.Append(CultureInfo.InvariantCulture, $",FRAME-RATE={one.PicturesPerSecond:0.000}");
        // Without a word a player takes a video not to be HDR.
        if (one.Track.Color is { Transfer: (Perceptual or HybridLogGamma) and var curve })
            list.Append(curve == Perceptual ? ",VIDEO-RANGE=PQ" : ",VIDEO-RANGE=HLG");
        if (soundGroup is not null)
            list.Append(CultureInfo.InvariantCulture, $",AUDIO=\"{soundGroup}\"");
        if (description.Texts.Count > 0)
            list.Append(CultureInfo.InvariantCulture, $",SUBTITLES=\"{TextGroup}\"");
        list.Append(CultureInfo.InvariantCulture, $"\n{NameOf(one.Id)}\n");
    }

    // Apple calls MP3 by the kind of object that MPEG-4 gave it, and the others as MP4 files do.
    private static string CodecOf(string codec) =>
        codec switch
        {
            "mp4a.6B" or "mp4a.69" => "mp4a.40.34",
            "opus" => "Opus",
            "flac" => "fLaC",
            _ => codec,
        };

    private static string Quotable(string text) =>
        string.Concat(
            text.Select(letter =>
                letter == '"' ? '\''
                : char.IsControl(letter) ? ' '
                : letter
            )
        );
}

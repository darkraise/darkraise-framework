using System.Globalization;
using System.Text;
using System.Xml;

namespace Darkraise.Media.Streaming;

/// <summary>Writes the manifest of DASH (ISO/IEC 23009-1).</summary>
internal static class DashManifest
{
    private const string Namespace = "urn:mpeg:dash:schema:mpd:2011";

    internal static byte[] Write(StreamDescription description)
    {
        using var stream = new MemoryStream();
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = true,
            NewLineChars = "\n",
        };
        using (var xml = XmlWriter.Create(stream, settings))
        {
            RenditionDescription[] all = [.. description.Videos, .. description.Sounds];
            TimeSpan longest = TimeSpan.FromSeconds(
                Math.Min(all.Max(one => one.Lengths.Max(one.SecondsOf)), StreamDescription.MostSeconds)
            );
            string profile = description.Options.IsSingleFile ? "main" : "live";
            xml.WriteStartElement("MPD", Namespace);
            xml.WriteAttributeString("profiles", $"urn:mpeg:dash:profile:isoff-{profile}:2011");
            xml.WriteAttributeString("type", "static");
            xml.WriteAttributeString("mediaPresentationDuration", XmlConvert.ToString(description.Duration));
            xml.WriteAttributeString("maxSegmentDuration", XmlConvert.ToString(longest));
            xml.WriteAttributeString("minBufferTime", XmlConvert.ToString(longest));
            xml.WriteStartElement("Period", Namespace);
            xml.WriteAttributeString("id", "0");
            xml.WriteAttributeString("start", "PT0S");
            foreach (List<RenditionDescription> set in Group(all))
                WriteSet(xml, set, description.Options.IsSingleFile);
            foreach (SubtitleFile text in description.Texts)
                WriteText(xml, text);
            xml.WriteEndElement();
            xml.WriteEndElement();
        }

        return stream.ToArray();
    }

    // A player changes only between those of one set: they show the same, in one codec, from several sources.
    private static List<List<RenditionDescription>> Group(IEnumerable<RenditionDescription> all)
    {
        var sets = new List<List<RenditionDescription>>();
        foreach (RenditionDescription one in all)
        {
            List<RenditionDescription>? set = sets.Find(set =>
                set[0].Track.Kind == one.Track.Kind
                && set[0].Track.Codec == one.Track.Codec
                && (
                    one.Track.Kind == MediaKind.Video
                    || (set[0].Language == one.Language && set[0].Track.Channels == one.Track.Channels)
                )
                && !set.Exists(other => other.Writer.Source == one.Writer.Source)
            );
            if (set is null)
                sets.Add([one]);
            else
                set.Add(one);
        }

        return sets;
    }

    private static void WriteSet(XmlWriter xml, List<RenditionDescription> set, bool isSingleFile)
    {
        MediaTrack track = set[0].Track;
        string kind = track.Kind == MediaKind.Video ? "video" : "audio";
        xml.WriteStartElement("AdaptationSet", Namespace);
        xml.WriteAttributeString("contentType", kind);
        xml.WriteAttributeString("mimeType", kind + "/mp4");
        xml.WriteAttributeString("segmentAlignment", set.TrueForAll(one => one.IsAlignedWith(set[0])) ? "true" : "false");
        // 3: pictures that are shown before the key may need others.
        xml.WriteAttributeString("startWithSAP", set.TrueForAll(one => one.Writer.IsClosed) ? "1" : "3");
        WriteNames(xml, track);
        foreach (RenditionDescription one in set)
            WriteRendition(xml, one, isSingleFile);
        xml.WriteEndElement();
    }

    private static void WriteNames(XmlWriter xml, MediaTrack track)
    {
        if (StreamDescription.LanguageOf(track) is { } language)
            xml.WriteAttributeString("lang", language);
        if (track.Name is not { } name)
            return;
        string label = string.Concat(name.EnumerateRunes().Where(rune => !rune.IsBmp || XmlConvert.IsXmlChar((char)rune.Value)));
        xml.WriteElementString("Label", Namespace, label);
    }

    private static void WriteRendition(XmlWriter xml, RenditionDescription one, bool isSingleFile)
    {
        MediaTrack track = one.Track;
        xml.WriteStartElement("Representation", Namespace);
        xml.WriteAttributeString("id", one.Id);
        xml.WriteAttributeString("codecs", one.Codec);
        WriteNumber(xml, "bandwidth", one.PeakBitRate);
        if (track.Kind == MediaKind.Video)
        {
            if (track is { Width: > 0, Height: > 0 })
            {
                WriteNumber(xml, "width", track.Width);
                WriteNumber(xml, "height", track.Height);
            }

            if (one.PicturesPerSecond > 0)
                xml.WriteAttributeString("frameRate", RateOf(one.PicturesPerSecond));
        }
        else
        {
            if (track.SampleRate > 0)
                WriteNumber(xml, "audioSamplingRate", track.SampleRate);
            if (track.Channels > 0)
            {
                xml.WriteStartElement("AudioChannelConfiguration", Namespace);
                xml.WriteAttributeString("schemeIdUri", "urn:mpeg:dash:23003:3:audio_channel_configuration:2011");
                WriteNumber(xml, "value", track.Channels);
                xml.WriteEndElement();
            }
        }

        SegmentWriter writer = one.Writer;
        if (isSingleFile)
            xml.WriteElementString("BaseURL", Namespace, writer.HeadName);
        xml.WriteStartElement(isSingleFile ? "SegmentList" : "SegmentTemplate", Namespace);
        WriteNumber(xml, "timescale", writer.TimeBase.Denominator);
        if (isSingleFile)
        {
            xml.WriteStartElement("Initialization", Namespace);
            WriteRange(xml, "range", 0, writer.HeadSize);
            xml.WriteEndElement();
        }
        else
        {
            xml.WriteAttributeString("initialization", writer.HeadName);
            xml.WriteAttributeString("media", writer.NameOf("$Number$"));
            WriteNumber(xml, "startNumber", 1);
        }

        WriteTimeline(xml, one);
        if (isSingleFile)
        {
            foreach (Segment segment in writer.Segments)
            {
                xml.WriteStartElement("SegmentURL", Namespace);
                WriteRange(xml, "mediaRange", segment.Offset, segment.Size);
                xml.WriteEndElement();
            }
        }

        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private static void WriteTimeline(XmlWriter xml, RenditionDescription one)
    {
        int over = one.Writer.TimeBase.Numerator;
        xml.WriteStartElement("SegmentTimeline", Namespace);
        for (int i = 0; i < one.Starts.Length; )
        {
            int repeated = 0;
            while (i + repeated + 1 < one.Starts.Length && one.Lengths[i + repeated + 1] == one.Lengths[i])
                repeated++;
            xml.WriteStartElement("S", Namespace);
            if (i == 0)
                WriteNumber(xml, "t", one.Starts[0] * over);
            WriteNumber(xml, "d", one.Lengths[i] * over);
            if (repeated > 0)
                WriteNumber(xml, "r", repeated);
            xml.WriteEndElement();
            i += repeated + 1;
        }

        xml.WriteEndElement();
    }

    private static void WriteText(XmlWriter xml, SubtitleFile text)
    {
        const int Guess = 256;
        xml.WriteStartElement("AdaptationSet", Namespace);
        xml.WriteAttributeString("contentType", "text");
        xml.WriteAttributeString("mimeType", "text/vtt");
        WriteNames(xml, text.Track);
        xml.WriteStartElement("Representation", Namespace);
        xml.WriteAttributeString("id", text.Id);
        WriteNumber(xml, "bandwidth", Guess);
        xml.WriteElementString("BaseURL", Namespace, text.Name);
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private static void WriteRange(XmlWriter xml, string name, long offset, long size) =>
        xml.WriteAttributeString(name, string.Create(CultureInfo.InvariantCulture, $"{offset}-{offset + size - 1}"));

    private static void WriteNumber(XmlWriter xml, string name, long value) =>
        xml.WriteAttributeString(name, value.ToString(CultureInfo.InvariantCulture));

    // A whole number, or one of those that television has, such as 30000/1001, or else thousandths.
    private static string RateOf(double rate)
    {
        const double Near = 0.004;
        long whole = (long)Math.Round(rate);
        if (whole > 0 && Math.Abs(rate - whole) < Near)
            return whole.ToString(CultureInfo.InvariantCulture);
        double television = whole * 1000 / 1001.0;
        return whole > 0 && Math.Abs(rate - television) < Near
            ? string.Create(CultureInfo.InvariantCulture, $"{whole * 1000}/1001")
            : string.Create(CultureInfo.InvariantCulture, $"{Math.Max((long)Math.Round(rate * 1000), 1)}/1000");
    }
}

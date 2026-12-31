using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Media.Streaming;

namespace Darkraise.Tests.Media;

public class StreamPackagerTests
{
    private static readonly StreamPackageOptions s_short = new() { SegmentDuration = TimeSpan.FromSeconds(2) };

    [Fact]
    public void A_file_becomes_segments_with_playlists()
    {
        Package package = Create(s_short, File(5, MediaCodecs.H264, MediaCodecs.Aac, MediaCodecs.WebVtt));

        Assert.Equal(
            [
                "audio-1.m3u8",
                "audio-1/1.m4s",
                "audio-1/2.m4s",
                "audio-1/3.m4s",
                "audio-1/init.mp4",
                "main.m3u8",
                "main.mpd",
                "text-1.m3u8",
                "text-1.vtt",
                "video-1.m3u8",
                "video-1/1.m4s",
                "video-1/2.m4s",
                "video-1/3.m4s",
                "video-1/init.mp4",
            ],
            package.Files.Keys
        );
        Assert.Equal(("main.m3u8", "main.mpd"), (package.Result.HlsFile, package.Result.DashFile));
        Assert.Equal(["video-1", "audio-1", "text-1"], package.Result.Renditions.Select(one => one.Id));
        Assert.Equal(["avc1.64000A", "mp4a.40.2", "wvtt"], package.Result.Renditions.Select(one => one.Codec));
        Assert.Equal([3, 3, 1], package.Result.Renditions.Select(one => one.SegmentCount));
        Assert.Empty(package.Result.LeftOut);
        Assert.Equal(
            """
            #EXTM3U
            #EXT-X-VERSION:7
            #EXT-X-TARGETDURATION:2
            #EXT-X-PLAYLIST-TYPE:VOD
            #EXT-X-INDEPENDENT-SEGMENTS
            #EXT-X-MAP:URI="video-1/init.mp4"
            #EXTINF:2.000,
            video-1/1.m4s
            #EXTINF:2.000,
            video-1/2.m4s
            #EXTINF:1.200,
            video-1/3.m4s
            #EXT-X-ENDLIST

            """,
            package.Text("video-1.m3u8")
        );
        string main = package.Text("main.m3u8");
        Assert.Contains("CODECS=\"avc1.64000A,mp4a.40.2\",RESOLUTION=", main);
        Assert.Contains("FRAME-RATE=25.000,AUDIO=\"audio-1\",SUBTITLES=\"text\"\nvideo-1.m3u8\n", main);
        Assert.Contains("TYPE=AUDIO,GROUP-ID=\"audio-1\"", main);
        Assert.Contains("DEFAULT=YES,AUTOSELECT=YES,CHANNELS=\"2\",URI=\"audio-1.m3u8\"", main);
    }

    [Theory]
    [InlineData(MediaCodecs.H264, MediaFormat.Mp4)]
    [InlineData(MediaCodecs.H264, MediaFormat.MpegTs)]
    [InlineData(MediaCodecs.Hevc, MediaFormat.Mp4)]
    [InlineData(MediaCodecs.Hevc, MediaFormat.MpegTs)]
    [InlineData(MediaCodecs.Av1, MediaFormat.Mp4)]
    [InlineData(MediaCodecs.Vp9, MediaFormat.Mp4)]
    [InlineData(MediaCodecs.Aac, MediaFormat.Mp4)]
    [InlineData(MediaCodecs.Aac, MediaFormat.MpegTs)]
    [InlineData(MediaCodecs.Mp3, MediaFormat.Mp4)]
    [InlineData(MediaCodecs.Mp3, MediaFormat.MpegTs)]
    [InlineData(MediaCodecs.Opus, MediaFormat.Mp4)]
    [InlineData(MediaCodecs.Flac, MediaFormat.Mp4)]
    [InlineData(MediaCodecs.Alac, MediaFormat.Mp4)]
    [InlineData(MediaCodecs.Ac3, MediaFormat.Mp4)]
    [InlineData(MediaCodecs.Ac3, MediaFormat.MpegTs)]
    [InlineData(MediaCodecs.Eac3, MediaFormat.Mp4)]
    public void The_segments_of_a_track_have_its_packets(string codec, MediaFormat format)
    {
        SampleTrack track = SampleTracks.Create(codec, 6);
        byte[] file = SampleTracks.Write(MediaFormat.Mp4, null, track);
        string[] expected = [.. track.Packets.Select(packet => Convert.ToHexString(packet.Data.Span))];
        foreach (bool isSingleFile in (bool[])[false, true])
        {
            Package package = Create(s_short with { Format = format, IsSingleFile = isSingleFile }, file);
            StreamRendition one = Assert.Single(package.Result.Renditions);

            Assert.Equal(3, one.SegmentCount);
            Assert.True(one.BitRate > 0 && one.PeakBitRate >= one.BitRate);
            string[] actual = [.. Read(package.Load(one.Id)).Select(packet => Convert.ToHexString(packet.Data.Span))];
            Assert.Equal(expected.Length, actual.Length);
            // In a transport stream what a decoder needs stands before each key.
            for (int i = 0; i < actual.Length; i++)
                Assert.EndsWith(expected[i], actual[i]);
            Assert.Equal(format == MediaFormat.Mp4, package.Files.ContainsKey("main.mpd"));
            Assert.Equal(isSingleFile, package.Text(one.Id + ".m3u8").Contains("BYTERANGE", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData(MediaFormat.Mp4)]
    [InlineData(MediaFormat.MpegTs)]
    public void Each_segment_begins_with_a_key(MediaFormat format)
    {
        Package package = Create(s_short with { Format = format }, File(6, MediaCodecs.H264));
        for (int i = 1; i <= 3; i++)
        {
            byte[] segment =
                format == MediaFormat.Mp4
                    ? [.. package.Files["video-1/init.mp4"], .. package.Files[$"video-1/{i}.m4s"]]
                    : package.Files[$"video-1/{i}.ts"];
            List<MediaPacket> packets = Read(segment);

            Assert.True(packets[0].IsKey);
            Assert.Equal(50, packets.Count);
        }
    }

    [Fact]
    public void The_manifest_tells_when_each_segment_begins()
    {
        Package package = Create(s_short, File(5, MediaCodecs.Av1, MediaCodecs.Opus));
        XNamespace dash = "urn:mpeg:dash:schema:mpd:2011";
        XElement root = XDocument.Parse(package.Text("main.mpd")).Root!;

        Assert.Equal("static", root.Attribute("type")!.Value);
        XElement[] sets = [.. root.Descendants(dash + "AdaptationSet")];
        Assert.Equal(["video/mp4", "audio/mp4"], sets.Select(set => set.Attribute("mimeType")!.Value));
        foreach (XElement template in root.Descendants(dash + "SegmentTemplate"))
        {
            double unit = double.Parse(template.Attribute("timescale")!.Value, CultureInfo.InvariantCulture);
            double seconds = template
                .Descendants(dash + "S")
                .Sum(one => (1 + (int?)one.Attribute("r") ?? 1) * (double)one.Attribute("d")! / unit);

            Assert.Equal(0, (int)template.Descendants(dash + "S").First().Attribute("t")!);
            Assert.InRange(seconds, 4.95, 5.25);
        }
    }

    [Fact]
    public void Ranges_of_one_file_follow_each_other()
    {
        Package package = Create(s_short with { IsSingleFile = true }, File(5, MediaCodecs.H264));
        long at = 0;
        foreach (string line in package.Text("video-1.m3u8").Split('\n'))
        {
            int start = line.IndexOf("BYTERANGE", StringComparison.Ordinal);
            if (start < 0)
                continue;
            string[] range = line[(start + 10)..].Trim('"', '=', ':').Split('@');
            Assert.Equal(at, long.Parse(range[1], CultureInfo.InvariantCulture));
            at += long.Parse(range[0], CultureInfo.InvariantCulture);
        }

        Assert.Equal(package.Files["video-1.mp4"].Length, at);
        Assert.Contains("SegmentURL mediaRange=", package.Text("main.mpd"));
    }

    [Fact]
    public void Videos_of_several_sources_are_choices_and_share_the_sound_of_the_first()
    {
        byte[] first = File(4, MediaCodecs.H264, MediaCodecs.Aac),
            second = File(4, MediaCodecs.H264, MediaCodecs.Aac),
            sound = File(4, MediaCodecs.Opus);
        Package package = Create(s_short, first, second, sound);

        Assert.Equal(["video-1", "audio-1", "video-2", "audio-2"], package.Result.Renditions.Select(one => one.Id));
        Assert.Equal([0, 0, 1, 2], package.Result.Renditions.Select(one => one.Source));
        string main = package.Text("main.m3u8");
        // Each video with each kind of sound.
        Assert.Equal(4, main.Split("#EXT-X-STREAM-INF").Length - 1);
        Assert.Contains("CODECS=\"avc1.64000A,Opus\"", main);
        XNamespace dash = "urn:mpeg:dash:schema:mpd:2011";
        XElement video = XDocument.Parse(package.Text("main.mpd")).Descendants(dash + "AdaptationSet").First();
        Assert.Equal(2, video.Elements(dash + "Representation").Count());
        Assert.Equal("true", video.Attribute("segmentAlignment")!.Value);
    }

    [Theory]
    [InlineData(1, false, false)]
    [InlineData(16, true, false)]
    [InlineData(18, false, true)]
    public void Players_are_told_of_hdr(int curve, bool isPerceptual, bool isHybrid)
    {
        SampleTrack sample = SampleTracks.Create(MediaCodecs.Hevc);
        byte[] file = SampleTracks.Write(
            MediaFormat.Mp4,
            null,
            sample with
            {
                Track = sample.Track with { Color = new MediaColor(9, curve, 9, false) },
            }
        );

        string main = Create(s_short, file).Text("main.m3u8");

        Assert.Equal(isPerceptual, main.Contains(",VIDEO-RANGE=PQ"));
        Assert.Equal(isHybrid, main.Contains(",VIDEO-RANGE=HLG"));
    }

    [Fact]
    public void Every_group_of_sounds_has_every_language()
    {
        string Main(params SampleTrack[] sounds)
        {
            byte[] file = SampleTracks.Write(MediaFormat.Matroska, null, [SampleTracks.Create(MediaCodecs.H264, 2), .. sounds]);
            return Create(s_short, file).Text("main.m3u8");
        }

        // One codec for each language: one group with both.
        string main = Main(In("eng", MediaCodecs.Aac), In("fra", MediaCodecs.Ac3));
        Assert.Equal(1, Count(main, "#EXT-X-STREAM-INF"));
        Assert.Contains("CODECS=\"avc1.64000A,mp4a.40.2,ac-3\"", main);
        Assert.Contains("NAME=\"fra\",LANGUAGE=\"fra\",DEFAULT=NO", main);

        // Both codecs for one language, and one for the other.
        main = Main(In("eng", MediaCodecs.Aac), In("eng", MediaCodecs.Ac3), In("fra", MediaCodecs.Ac3));
        Assert.Equal(2, Count(main, "#EXT-X-STREAM-INF"));
        foreach (string group in (string[])["audio-1", "audio-2"])
        {
            foreach (string language in (string[])["eng", "fra"])
                Assert.Equal(1, Count(main, $"GROUP-ID=\"{group}\",NAME=\"{language}\""));
        }
    }

    [Fact]
    public void Sound_alone_is_one_choice_with_its_languages()
    {
        byte[] file = SampleTracks.Write(MediaFormat.Matroska, null, In("eng", MediaCodecs.Aac), In("fra", MediaCodecs.Aac));
        string main = Create(s_short, file).Text("main.m3u8");
        Assert.Equal((1, 2), (Count(main, "#EXT-X-STREAM-INF"), Count(main, "#EXT-X-MEDIA:TYPE=AUDIO")));

        main = Create(s_short, File(4, MediaCodecs.Aac), File(4, MediaCodecs.Opus)).Text("main.m3u8");
        Assert.Equal((2, 0), (Count(main, "#EXT-X-STREAM-INF"), Count(main, "#EXT-X-MEDIA")));
    }

    [Fact]
    public void The_sound_is_that_of_the_first_source_that_has_any()
    {
        Package package = Create(
            s_short,
            File(2, MediaCodecs.H264),
            File(2, MediaCodecs.Vp9, MediaCodecs.H264, MediaCodecs.Aac),
            File(2, MediaCodecs.H264, MediaCodecs.Opus)
        );

        Assert.Equal(
            [(0, "avc1.64000A"), (1, "vp09.00.10.08"), (1, "mp4a.40.2"), (2, "avc1.64000A")],
            package.Result.Renditions.Select(one => (one.Source, one.Codec))
        );
        Assert.Equal(
            [(1, MediaCodecs.H264), (2, MediaCodecs.Opus)],
            package.Result.LeftOut.Select(one => (one.Source, one.Track.Codec))
        );
    }

    [Fact]
    public void Names_cannot_break_the_playlists()
    {
        SampleTrack sound = SampleTracks.Create(MediaCodecs.Aac, 2),
            video = SampleTracks.Create(MediaCodecs.H264, 2);
        sound = sound with { Track = sound.Track with { Name = "A\"\n#B\u0001 <\U0001F600>", Language = "\0\0\0" } };
        Package package = Create(s_short, SampleTracks.Write(MediaFormat.Matroska, null, video, sound));

        string main = package.Text("main.m3u8");
        Assert.Contains(",NAME=\"A' #B  <\U0001F600>\",DEFAULT=YES", main);
        Assert.DoesNotContain("LANGUAGE", main);
        XNamespace dash = "urn:mpeg:dash:schema:mpd:2011";
        XElement label = Assert.Single(XDocument.Parse(package.Text("main.mpd")).Descendants(dash + "Label"));
        Assert.Equal("A\"\n#B <\U0001F600>", label.Value);
        Assert.Null(label.Parent!.Attribute("lang"));
    }

    [Fact]
    public void A_recording_that_begins_between_keys_is_not_called_independent()
    {
        SampleTrack video = SampleTracks.Create(MediaCodecs.H264, 4);
        video = video with { Packets = [.. video.Packets.Skip(5)] };
        Package package = Create(s_short, SampleTracks.Write(MediaFormat.MpegTs, null, video));

        Assert.DoesNotContain("INDEPENDENT", package.Text("main.m3u8"));
        Assert.Contains("startWithSAP=\"3\"", package.Text("main.mpd"));
    }

    [Fact]
    public void One_picture_has_a_duration_and_no_rate()
    {
        SampleTrack video = SampleTracks.Create(MediaCodecs.H264, 1);
        video = video with { Packets = [video.Packets[0]] };
        Package package = Create(s_short, SampleTracks.Write(MediaFormat.MpegTs, null, video));

        Assert.Equal(0.04, package.Result.Duration.TotalSeconds, 3);
        Assert.InRange(package.Result.Renditions[0].PeakBitRate, 1000, 10_000_000);
        Assert.DoesNotContain("frameRate", package.Text("main.mpd"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_long_segment_is_written_in_parts(bool isSingleFile)
    {
        SampleTrack video = SampleTracks.Create(MediaCodecs.H264, 1.2);
        video = video with
        {
            Packets =
            [
                .. video.Packets.Select(
                    (packet, i) =>
                        packet with
                        {
                            Data = (byte[])[0, 0x10, 0, 0, i == 0 ? (byte)0x65 : (byte)0x41, .. new byte[(1 << 20) - 1]],
                            IsKey = i == 0,
                        }
                ),
            ],
        };
        Package package = Create(
            s_short with
            {
                IsSingleFile = isSingleFile,
            },
            SampleTracks.Write(MediaFormat.Matroska, null, video)
        );

        Assert.Equal(1, package.Result.Renditions[0].SegmentCount);
        Assert.Equal(video.Packets.Count, Read(package.Load("video-1")).Count);
    }

    [Theory]
    [InlineData(MediaCodecs.H264)]
    [InlineData(MediaCodecs.Vp9)]
    public void The_samples_of_a_segment_last_until_the_next_one_begins(string codec)
    {
        SampleTrack video = MediaRoundTripTests.Uneven(SampleTracks.Create(codec, 8)),
            sound = SampleTracks.Create(MediaCodecs.Aac, 8);
        sound = sound with { Packets = [.. sound.Packets.Where((_, i) => i % 5 != 3)] };
        Package package = Create(s_short, SampleTracks.Write(MediaFormat.Mp4, null, video, sound));

        MediaRoundTripTests.AssertAddsUp(package.Load("video-1"), 1, video.Packets.Count);
        MediaRoundTripTests.AssertAddsUp(package.Load("audio-1"), 1, sound.Packets.Count);
        Assert.All(
            package.Files.Where(file =>
                file.Key.StartsWith("video-1/", StringComparison.Ordinal) && file.Key.EndsWith(".m4s", StringComparison.Ordinal)
            ),
            file =>
                Assert.True(
                    Read([.. package.Files["video-1/init.mp4"], .. file.Value])[0].IsKey,
                    $"{file.Key} does not begin with a key."
                )
        );
    }

    [Fact]
    public void Packets_that_are_not_heard_make_no_segment_and_no_time()
    {
        // Those that are not heard would fill another segment.
        const int Heard = 100,
            Unheard = 60,
            Packet = 960;
        SampleTrack sound = SampleTracks.Create(MediaCodecs.Opus, 4);
        byte[] file = SampleTracks.Write(
            MediaFormat.Matroska,
            null,
            sound with
            {
                Packets =
                [
                    .. sound
                        .Packets.Take(Heard + Unheard)
                        .Select(
                            (packet, i) =>
                                i < Heard ? packet : packet with { Duration = 0, Cut = Packet * 1_000_000_000L / 48_000 }
                        ),
                ],
            }
        );
        Package package = Create(s_short with { SegmentDuration = TimeSpan.FromSeconds(1) }, file);

        Assert.Equal((Heard * Packet - 312) / 48_000.0, package.Result.Duration.TotalSeconds, 2);
        Assert.Equal(2, package.Result.Renditions[0].SegmentCount);
    }

    [Fact]
    public void The_peak_is_that_of_segments_that_last_as_long_as_was_asked()
    {
        SampleTrack video = SampleTracks.Create(MediaCodecs.H264, 24);
        // Two seconds with many bits, then a group of twenty seconds with few.
        video = video with
        {
            Packets =
            [
                .. video.Packets.Select(
                    (packet, i) =>
                        packet with
                        {
                            Data =
                                i < 50
                                    ? (byte[])[0, 0, 0x27, 0x10, packet.IsKey ? (byte)0x65 : (byte)0x41, .. new byte[9999]]
                                    : packet.Data,
                            IsKey = packet.IsKey && i is 0 or 50 or 550,
                        }
                ),
            ],
        };
        StreamRendition one = Create(s_short, SampleTracks.Write(MediaFormat.Matroska, null, video)).Result.Renditions[0];

        Assert.InRange(one.PeakBitRate, 2_000_000, 2_200_000);
        Assert.InRange(one.BitRate, 100_000, 300_000);
    }

    [Fact]
    public void Subtitles_become_one_file_of_webvtt()
    {
        SampleTrack video = SampleTracks.Create(MediaCodecs.H264, 4),
            text = SampleTracks.Create(MediaCodecs.SubRip, 4);
        string[] cues = ["{\\an8}<font color=\"red\">A</font> & b < <I>c</I>", "One\r\n\r\ntwo --> three", " "];
        text = text with
        {
            Track = text.Track with { TimeBase = new MediaTimeBase(1, 1000) },
            Packets =
            [
                .. cues.Select(
                    (cue, i) =>
                        new MediaPacket
                        {
                            Data = Encoding.UTF8.GetBytes(cue),
                            Time = 1000 * i + 500,
                            DecodeTime = 1000 * i + 500,
                            Duration = 750,
                            IsKey = true,
                        }
                ),
            ],
        };
        byte[] file = SampleTracks.Write(MediaFormat.Matroska, null, video, text);
        const string Cues =
            "\n00:00:00.500 --> 00:00:01.250\nA &amp; b &lt; <i>c</i>\n\n00:00:01.500 --> 00:00:02.250\nOne\ntwo --&gt; three\n";

        Assert.Equal("WEBVTT\n" + Cues, Create(s_short, file).Text("text-1.vtt"));
        Assert.Equal(
            "WEBVTT\nX-TIMESTAMP-MAP=MPEGTS:126000,LOCAL:00:00:00.000\n" + Cues,
            Create(s_short with { Format = MediaFormat.MpegTs }, file).Text("text-1.vtt")
        );
    }

    [Fact]
    public void Subtitles_that_grow_too_long_are_refused()
    {
        SampleTrack text = SampleTracks.Create(MediaCodecs.SubRip, 1);
        // Each letter becomes five.
        MediaPacket packet = text.Packets[0] with
        {
            Data = Encoding.UTF8.GetBytes(new string('&', 1 << 20)),
            Duration = 1,
        };
        text = text with { Packets = [.. Enumerable.Range(0, 4).Select(i => packet with { Time = i, DecodeTime = i })] };
        byte[] file = SampleTracks.Write(MediaFormat.Matroska, null, SampleTracks.Create(MediaCodecs.H264, 1), text, text);

        // Neither track is too long alone.
        Assert.Throws<ImageLimitExceededException>(() => Create(s_short, file));
    }

    [Fact]
    public void A_track_that_begins_late_stays_beside_the_others()
    {
        SampleTrack video = SampleTracks.Create(MediaCodecs.H264, 6),
            sound = SampleTracks.Create(MediaCodecs.Flac, 4);
        Package package = Create(s_short, SampleTracks.Write(MediaFormat.Matroska, null, video, Later(sound, 1.5)));

        List<MediaPacket> packets = Read(package.Load("audio-1"), out MediaTrack track);
        Assert.InRange(track.TimeBase.ToTimeSpan(packets[0].Time).TotalSeconds, 1.499, 1.501);
        double told = package
            .Text("audio-1.m3u8")
            .Split('\n')
            .Where(line => line.StartsWith("#EXTINF:", StringComparison.Ordinal))
            .Sum(line => double.Parse(line[8..^1], CultureInfo.InvariantCulture));
        Assert.InRange(told, 5.4, 5.7);
    }

    // A piece of a longer recording keeps the times that it had there.
    [Theory]
    [InlineData(MediaFormat.Matroska, false)]
    [InlineData(MediaFormat.Matroska, true)]
    [InlineData(MediaFormat.Mp4, false)]
    [InlineData(MediaFormat.MpegTs, false)]
    public void A_package_begins_at_0_wherever_its_sources_do(MediaFormat format, bool hasText)
    {
        const double Begin = 36_000;
        SampleTrack[] tracks = [SampleTracks.Create(MediaCodecs.H264, 6), Later(SampleTracks.Create(MediaCodecs.Aac, 4), 1.5)];
        if (hasText)
            tracks = [.. tracks, SampleTracks.Create(MediaCodecs.SubRip, 4)];
        byte[] file = Write(0),
            late = Write(Begin);

        Package package = Create(s_short, late, late),
            expected = Create(s_short, file, file);

        Assert.InRange(package.Result.Duration.TotalSeconds, 5.9, 6.2);
        Assert.Equal(expected.Files.Keys, package.Files.Keys);
        foreach (string name in expected.Files.Keys.Where(name => Path.GetExtension(name) is ".m3u8" or ".mpd" or ".vtt"))
            Assert.Equal(expected.Text(name), package.Text(name));

        byte[] Write(double begin) =>
            SampleTracks.Write(
                format,
                new MediaWriteOptions { IsFragmented = format == MediaFormat.Mp4 },
                [.. tracks.Select(track => Later(track, begin))]
            );
    }

    [Theory]
    [InlineData(MediaCodecs.SubRip)]
    [InlineData(MediaCodecs.Aac)]
    public void Tracks_that_have_nothing_are_left_out(string codec)
    {
        SampleTrack video = SampleTracks.Create(MediaCodecs.H264, 2),
            empty = SampleTracks.Create(codec, 2) with { Packets = [] };

        Package package = Create(s_short, SampleTracks.Write(MediaFormat.Matroska, null, video, empty));

        Assert.Equal(["video-1"], package.Result.Renditions.Select(one => one.Id));
        Assert.Equal([(0, codec)], package.Result.LeftOut.Select(one => (one.Source, one.Track.Codec)));
    }

    [Fact]
    public void Tracks_that_players_cannot_take_are_left_out()
    {
        Package package = Create(s_short, File(2, MediaCodecs.H264, MediaCodecs.Vorbis, MediaCodecs.Ass));

        Assert.Equal([MediaCodecs.Vorbis, MediaCodecs.Ass], package.Result.LeftOut.Select(one => one.Track.Codec));
        Assert.Throws<ArgumentException>(() => Create(s_short, File(2, MediaCodecs.Vorbis)));
        Assert.Throws<ArgumentException>(() => Create(s_short with { Format = MediaFormat.MpegTs }, File(2, MediaCodecs.Vp9)));
    }

    [Fact]
    public void Options_that_nothing_can_be_made_with_are_refused()
    {
        byte[] file = File(1, MediaCodecs.H264);

        Assert.Throws<ArgumentException>(() => Create(new StreamPackageOptions { Format = MediaFormat.Ogg }, file));
        Assert.Throws<ArgumentException>(() => Create(new StreamPackageOptions { SegmentDuration = TimeSpan.Zero }, file));
        Assert.Throws<ArgumentException>(() => Create(new StreamPackageOptions { SegmentDuration = TimeSpan.MaxValue }, file));
        Assert.Throws<ArgumentException>(() => Create(s_short));
    }

    [Fact]
    public void A_folder_takes_a_package_but_never_the_place_of_a_source()
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("darkraise-streaming-");
        try
        {
            string source = Path.Combine(folder.FullName, "video-1.mp4");
            byte[] file = File(2, MediaCodecs.H264);
            System.IO.File.WriteAllBytes(source, file);
            using (MediaReader reader = MediaReader.OpenFile(source))
            {
                StreamPackager.Write([reader], Path.Combine(folder.FullName, "out"), s_short);
                Assert.Throws<IOException>(() =>
                    StreamPackager.Write([reader], folder.FullName, s_short with { IsSingleFile = true })
                );
                Assert.Throws<IOException>(() => MediaWriter.CreateFile(source));
            }

            Assert.True(System.IO.File.Exists(Path.Combine(folder.FullName, "out", "video-1", "init.mp4")));
            Assert.Equal(file, System.IO.File.ReadAllBytes(source));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(MediaCodecs.H264, "avc1.64000A")]
    [InlineData(MediaCodecs.Hevc, "hvc1.1.6.L30.90")]
    [InlineData(MediaCodecs.Av1, "av01.0.00M.08")]
    [InlineData(MediaCodecs.Vp9, "vp09.00.10.08")]
    [InlineData(MediaCodecs.Aac, "mp4a.40.2")]
    [InlineData(MediaCodecs.Mp3, "mp4a.6B")]
    [InlineData(MediaCodecs.Opus, "opus")]
    [InlineData(MediaCodecs.Eac3, "ec-3")]
    [InlineData(MediaCodecs.Ass, null)]
    public void Codecs_have_the_names_that_players_know(string codec, string? expected) =>
        Assert.Equal(expected, CodecStrings.Of(SampleTracks.Create(codec, 1).Track));

    [Fact]
    public void What_is_not_usual_in_a_codec_is_told_in_its_name()
    {
        MediaTrack av1 = SampleTracks.Create(MediaCodecs.Av1, 1).Track,
            hevc = SampleTracks.Create(MediaCodecs.Hevc, 1).Track;
        byte[] main10 = hevc.CodecData.ToArray();
        (main10[1], main10[2], main10[6], main10[12]) = (0x22, 0x20, 0xB0, 153);

        Assert.Equal(
            "av01.1.09H.10.0.000.01.01.01.0",
            CodecStrings.Of(av1 with { CodecData = new byte[] { 0x81, 0x29, 0xC0, 0 } })
        );
        Assert.Equal(
            "av01.0.04M.08.1.110.01.01.01.0",
            CodecStrings.Of(av1 with { CodecData = new byte[] { 0x81, 0x04, 0x1C, 0 } })
        );
        Assert.Equal("hvc1.2.4.H153.B0", CodecStrings.Of(hevc with { CodecData = main10 }));
        Assert.Equal(
            "mp4a.40.5",
            CodecStrings.Of(SampleTracks.Create(MediaCodecs.Aac, 1).Track with { CodecData = new byte[] { 0x2B, 0x92, 0x08, 0 } })
        );
        Assert.Null(CodecStrings.Of(av1 with { CodecData = default }));
    }

    private static SampleTrack Later(SampleTrack track, double seconds)
    {
        long late = track.Track.TimeBase.FromTimeSpan(TimeSpan.FromSeconds(seconds));
        return track with
        {
            Packets =
            [
                .. track.Packets.Select(packet =>
                    packet with
                    {
                        Time = packet.Time + late,
                        DecodeTime = packet.DecodeTime + late,
                    }
                ),
            ],
        };
    }

    private static SampleTrack In(string language, string codec)
    {
        SampleTrack track = SampleTracks.Create(codec, 2);
        return track with { Track = track.Track with { Language = language } };
    }

    private static int Count(string text, string part) => text.Split(part).Length - 1;

    private static byte[] File(double seconds, params string[] codecs) =>
        SampleTracks.Write(MediaFormat.Matroska, null, [.. codecs.Select(codec => SampleTracks.Create(codec, seconds))]);

    private static Package Create(StreamPackageOptions options, params byte[][] sources)
    {
        MediaReader[] readers = [.. sources.Select(source => MediaReader.Open(ByteSource.FromMemory(source)))];
        var streams = new SortedDictionary<string, MemoryStream>(StringComparer.Ordinal);
        try
        {
            StreamPackage result = StreamPackager.Write(readers, name => streams[name] = new MemoryStream(), options);
            return new Package(
                result,
                new SortedDictionary<string, byte[]>(
                    streams.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray()),
                    StringComparer.Ordinal
                )
            );
        }
        finally
        {
            Array.ForEach(readers, reader => reader.Dispose());
        }
    }

    private static List<MediaPacket> Read(byte[] file) => Read(file, out _);

    private static List<MediaPacket> Read(byte[] file, out MediaTrack track)
    {
        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file));
        track = Assert.Single(reader.Tracks);
        var packets = new List<MediaPacket>();
        while (reader.TryRead(out MediaPacket packet))
            packets.Add(packet);
        return packets;
    }

    private sealed record Package(StreamPackage Result, SortedDictionary<string, byte[]> Files)
    {
        internal string Text(string name) => Encoding.UTF8.GetString(Files[name]);

        /// <summary>What a player has when it has loaded all of a track.</summary>
        internal byte[] Load(string id)
        {
            string[] names = [.. Text(id + ".m3u8").Split('\n').Where(line => line.Length > 0 && line[0] != '#').Distinct()];
            byte[] head = Files.TryGetValue(id + "/init.mp4", out byte[]? data) ? data : [];
            return [.. head, .. names.SelectMany(name => Files[name])];
        }
    }
}

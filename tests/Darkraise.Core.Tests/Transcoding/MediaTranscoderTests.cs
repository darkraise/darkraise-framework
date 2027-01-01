using System.Globalization;
using System.Text;
using Darkraise.Audio;
using Darkraise.Audio.Aac;
using Darkraise.Audio.Encoders;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Media.Streaming;
using Darkraise.Tests.Media;
using Darkraise.Tests.Video.Encoders;
using Darkraise.Transcoding;
using Darkraise.Video;
using Darkraise.Video.Encoders;
using Darkraise.Video.H264;
using Darkraise.Video.Hevc;

namespace Darkraise.Tests.Transcoding;

public sealed class MediaTranscoderTests
{
    private static readonly VideoEncoderOptions s_fast = new Vp9EncoderOptions { Effort = VideoEncodeEffort.Fast, Quality = 80 };

    [Fact]
    public void Video_and_sound_are_encoded_and_subtitles_copied()
    {
        byte[] source = SourceFile.Create(50, hasText: true, languages: ["eng", "vie"]);
        var times = new List<TimeSpan>();

        (TranscodeReport report, byte[] file) = Convert(
            source,
            MediaFormat.Matroska,
            new TranscodeOptions
            {
                Video = new VideoConversion(new H264EncoderOptions { Effort = VideoEncodeEffort.Fast }) { MaxHeight = 32 },
                Audio = new AudioConversion(new FlacEncoderOptions()) { MaxChannels = 1 },
            },
            times
        );

        Assert.Equal(
            [MediaCodecs.H264, MediaCodecs.Flac, MediaCodecs.Flac, MediaCodecs.SubRip],
            report.Tracks.Select(track => track.Codec)
        );
        Assert.Empty(report.LeftOut);
        Assert.Equal((50L, 0), (report.PictureCount, report.DamagedPackets));
        Assert.Equal(
            [TimeSpan.Zero, TimeSpan.FromSeconds(1)],
            times.Select(time => TimeSpan.FromSeconds(Math.Round(time.TotalSeconds)))
        );
        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file));
        Assert.Equal((48, 32, "film"), (reader.Tracks[0].Width, reader.Tracks[0].Height, reader.Tracks[0].Name));
        Assert.Equal([("eng", 1), ("vie", 1)], reader.Tracks.Skip(1).Take(2).Select(track => (track.Language, track.Channels)));
        // Untold colours of a small video are those of BT.601.
        Assert.Equal(new MediaColor(6, 6, 6, false), reader.Tracks[0].Color);
        List<MediaPacket> packets = MediaRoundTripTests.ReadAll(reader);
        Assert.Equal([50, 1], [packets.Count(packet => packet.Track == 0), packets.Count(packet => packet.Track == 3)]);
        // The file is in the order of decoding, which for pictures is up to a third of a second before they are shown.
        TimeSpan last = default;
        foreach (MediaPacket packet in packets)
        {
            TimeSpan time = reader.Tracks[packet.Track].TimeBase.ToTimeSpan(packet.Time);
            Assert.True(time >= last - TimeSpan.FromSeconds(0.6), $"{packet.Track} at {time} comes behind {last}.");
            last = time;
        }
    }

    [Fact]
    public void The_pictures_and_the_tone_are_those_of_the_source()
    {
        byte[] source = SourceFile.Create(30, 128, 128, languages: ["eng"]);

        (_, byte[] file) = Convert(
            source,
            MediaFormat.Mp4,
            new TranscodeOptions
            {
                Video = new VideoConversion(s_fast with { Quality = 95 }),
                Audio = new AudioConversion(new FlacEncoderOptions()),
            }
        );

        using VideoReader reader = VideoReader.Open(ByteSource.FromMemory(file));
        for (int i = 0; i < 30; i++)
        {
            Assert.True(reader.TryRead(out VideoFrame? frame));
            using (frame)
            {
                Assert.Equal(i / 25.0, frame.Time.TotalSeconds, 3);
                Assert.InRange(MovingPictures.ErrorOf(frame, i, i < 15 ? 0 : 1), 0, 4);
            }
        }

        Assert.False(reader.TryRead(out _));
        using AudioStream sound = AudioDecoderRegistry.CreateDefault().Open(ByteSource.FromMemory(file), null);
        float[] samples = new float[2 * SourceFile.SampleRate];
        Assert.Equal(SourceFile.SampleRate, sound.Read(samples));
        float[] tone = SourceFile.Tone(1, 440, 2);
        double apart = samples.Skip(9600).Take(48_000).Zip(tone.Skip(9600), (one, other) => Math.Abs(one - other)).Max();
        Assert.InRange(apart, 0, 0.05);
    }

    [Fact]
    public void What_is_not_encoded_is_copied_byte_for_byte()
    {
        byte[] source = SourceFile.Create(20, hasText: true, languages: ["eng"]);

        (TranscodeReport report, byte[] file) = Convert(source, MediaFormat.Mp4, new TranscodeOptions { KeepsAudio = false });

        // MP4 files have subtitles in another form.
        Assert.Equal([MediaCodecs.Opus, MediaCodecs.SubRip], report.LeftOut.Select(track => track.Codec));
        Assert.Equal(0, report.PictureCount);
        using MediaReader old = MediaReader.Open(ByteSource.FromMemory(source)),
            made = MediaReader.Open(ByteSource.FromMemory(file));
        old.SelectTracks(0);
        List<MediaPacket> before = MediaRoundTripTests.ReadAll(old),
            after = MediaRoundTripTests.ReadAll(made);
        Assert.Equal(before.Count, after.Count);
        for (int i = 0; i < before.Count; i++)
            Assert.True(before[i].Data.Span.SequenceEqual(after[i].Data.Span));
    }

    [Fact]
    public void Pictures_that_lie_on_their_side_are_put_upright()
    {
        byte[] source = SourceFile.Create(3, 128, 64, rotation: 90);

        (TranscodeReport report, byte[] file) = Convert(
            source,
            MediaFormat.Mp4,
            new TranscodeOptions { Video = new VideoConversion(s_fast with { Quality = 95 }) }
        );

        Assert.Equal((64, 128, 0), (report.Tracks[0].Width, report.Tracks[0].Height, report.Tracks[0].Rotation));
        using VideoReader old = VideoReader.Open(ByteSource.FromMemory(source)),
            made = VideoReader.Open(ByteSource.FromMemory(file));
        Assert.True(old.TryRead(out VideoFrame? lying));
        Assert.True(made.TryRead(out VideoFrame? upright));
        using (lying)
        using (upright)
        {
            ushort[] from = lying.ReadPlane(0),
                to = upright.ReadPlane(0);
            // What was at the left of the last row is at the top left.
            double apart = Enumerable.Range(0, to.Length).Average(i => Math.Abs(to[i] - from[(63 - i % 64) * 128 + i / 64]));
            Assert.InRange(apart, 0, 3);
        }
    }

    [Theory]
    [InlineData(10, 20)]
    [InlineData(12.5, 25)]
    [InlineData(25, 50)]
    [InlineData(24.9, 49)]
    [InlineData(60, 50)]
    public void Of_too_many_pictures_a_second_some_are_left_out(double rate, int count)
    {
        byte[] source = SourceFile.Create(50, 32, 32);

        (TranscodeReport report, _) = Convert(
            source,
            MediaFormat.Mp4,
            new TranscodeOptions { Video = new VideoConversion(s_fast), MaxFrameRate = rate }
        );

        Assert.Equal(count, report.PictureCount);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0.1)]
    [InlineData(10)]
    [InlineData(1e19)]
    [InlineData(double.MaxValue)]
    public void A_video_lasts_as_long_when_pictures_are_left_out(double rate)
    {
        const int Pictures = 40;
        (TranscodeReport report, byte[] file) = Convert(
            SourceFile.Create(Pictures, 32, 32),
            MediaFormat.Mp4,
            new TranscodeOptions { Video = new VideoConversion(s_fast), MaxFrameRate = rate }
        );

        Assert.Equal(Math.Min(Pictures, (int)Math.Ceiling(Pictures / 25.0 * Math.Min(rate, 100))), report.PictureCount);
        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file));
        MediaPacket last = MediaRoundTripTests.ReadAll(reader)[^1];
        Assert.InRange(reader.Tracks[0].TimeBase.ToTimeSpan(last.Time + last.Duration).TotalSeconds, 1.59, 1.61);
    }

    // What the source does not tell is told by its size, and other colours are made from that.
    [Theory]
    [InlineData("h264", false, null)]
    [InlineData("h264", true, null)]
    [InlineData("h264", false, 5.0)]
    [InlineData("hevc", true, 5.0)]
    [InlineData("vp9", true, null)]
    public void A_video_with_a_pause_ends_with_the_picture_that_is_shown_last(string codec, bool isFragmented, double? rate)
    {
        const int Pictures = 24;
        const double Usual = 0.04,
            End = Pictures * Usual + 5;
        VideoEncoderOptions options = codec switch
        {
            "h264" => new H264EncoderOptions { Effort = VideoEncodeEffort.Fast },
            "hevc" => new HevcEncoderOptions { Effort = VideoEncodeEffort.Fast },
            _ => s_fast,
        };
        VideoPacketEncoder encoder = VideoPacketEncoder.Create(options with { KeyInterval = TimeSpan.FromMinutes(1) }, 32, 32);
        for (int i = 0; i < Pictures; i++)
        {
            using VideoFrame made = MovingPictures.MakeFrame(32, 32, i, 25),
                frame = made.Share(
                    TimeSpan.FromSeconds(i * Usual + (i < Pictures / 2 ? 0 : 5)),
                    made.Color,
                    TimeSpan.FromSeconds(Usual)
                );
            encoder.Write(frame);
        }

        encoder.Finish();
        using var source = new MemoryStream();
        using (
            MediaWriter writer = MediaWriter.Create(
                source,
                MediaFormat.Mp4,
                new MediaWriteOptions { IsFragmented = isFragmented }
            )
        )
        {
            writer.AddTrack(encoder.Track);
            while (encoder.TryTake(out MediaPacket packet))
                writer.Write(packet);
            writer.Finish();
        }

        using MediaReader before = MediaReader.Open(ByteSource.FromMemory(source.ToArray()));
        Assert.InRange(before.Duration!.Value.TotalSeconds, End - 0.01, End + 0.01);
        (_, byte[] file) = Convert(
            source.ToArray(),
            MediaFormat.Mp4,
            new TranscodeOptions
            {
                Video = new VideoConversion(s_fast),
                MaxFrameRate = rate,
                VideoDecoding = VideoDecodeOptions.Default.WithH264().WithHevc(),
            }
        );

        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file));
        MediaPacket last = MediaRoundTripTests.ReadAll(reader)[^1];
        Assert.InRange(reader.Tracks[0].TimeBase.ToTimeSpan(last.Time + last.Duration).TotalSeconds, End - 0.01, End + 0.01);
    }

    [Fact]
    public void Colours_that_are_not_told_are_converted_like_others()
    {
        const int Width = 64,
            Height = 48;
        VideoPacketEncoder encoder = VideoPacketEncoder.Create(new Vp9EncoderOptions { Quality = 95 }, Width, Height);
        using (PixelBuffer pixels = MovingPictures.Fill(Width, Height, 200, 60, 30))
            encoder.Write(pixels, TimeSpan.Zero);
        encoder.Finish();
        Assert.True(encoder.TryTake(out MediaPacket packet));
        byte[] data = packet.Data.ToArray();
        // Behind the three bytes that begin a key picture stand three bits with the matrix; 0 is for one that is not known.
        data[4] &= 0b0001_1111;
        using var source = new MemoryStream();
        using (MediaWriter writer = MediaWriter.Create(source, MediaFormat.Matroska))
        {
            writer.AddTrack(encoder.Track with { Color = null, CodecData = default });
            writer.Write(packet with { Data = data });
            writer.Finish();
        }

        using (VideoReader reader = VideoReader.Open(ByteSource.FromMemory(source.ToArray())))
        {
            Assert.True(reader.TryRead(out VideoFrame? frame));
            using (frame)
                Assert.Null(frame.Color);
        }

        (_, byte[] file) = Convert(
            source.ToArray(),
            MediaFormat.Matroska,
            new TranscodeOptions
            {
                Video = new VideoConversion(new Vp9EncoderOptions { Quality = 95, Color = new CicpColour(1, 1, 1, false) }),
            }
        );

        using PixelBuffer poster = MediaTranscoder.ReadPoster(ByteSource.FromMemory(file), TimeSpan.Zero);
        ReadOnlySpan<byte> pixel = poster.GetRow(0, Height / 2).Slice(Width / 2 * 3, 3);
        Assert.InRange(pixel[0], 196, 204);
        Assert.InRange(pixel[1], 56, 64);
        Assert.InRange(pixel[2], 26, 34);
    }

    [Fact]
    public void Sound_that_a_host_has_to_ask_for_is_not_dropped_silently()
    {
        byte[] source = SampleTracks.Write(MediaFormat.Mp4, null, SampleTracks.Create(MediaCodecs.Aac));
        var options = new TranscodeOptions { Audio = new AudioConversion(new OpusEncoderOptions()) };

        UnsupportedFormatException failure = Assert.Throws<UnsupportedFormatException>(() =>
            Convert(source, MediaFormat.Mp4, options)
        );

        Assert.Contains("WithAac", failure.Message);
        Assert.Contains(
            "WithH264",
            Assert
                .Throws<UnsupportedFormatException>(() =>
                    Convert(
                        SampleTracks.Write(MediaFormat.Mp4, null, SampleTracks.Create(MediaCodecs.H264)),
                        MediaFormat.Mp4,
                        new TranscodeOptions { Video = new VideoConversion(s_fast) }
                    )
                )
                .Message
        );
        AudioDecoderRegistry own = AudioDecoderRegistry.CreateDefault().WithAac();
        Assert.IsNotType<UnsupportedFormatException>(
            Record.Exception(() => Convert(source, MediaFormat.Mp4, options with { AudioDecoders = own }))
        );
    }

    // A piece of a recording keeps the times that it had there.
    [Theory]
    [InlineData(MediaFormat.Matroska, 10, false)]
    [InlineData(MediaFormat.Matroska, 0.5, false)]
    [InlineData(MediaFormat.Mp4, 10, false)]
    [InlineData(MediaFormat.Mp4, 5000, true)]
    [InlineData(MediaFormat.Matroska, 10, true)]
    public void All_tracks_begin_together_wherever_the_file_begins(MediaFormat format, double start, bool copiesVideo)
    {
        byte[] source = SourceFile.Create(30, format: format, start: start, languages: ["eng"]);
        var options = new TranscodeOptions
        {
            Video = copiesVideo ? null : new VideoConversion(s_fast),
            Audio = new AudioConversion(new FlacEncoderOptions()),
        };
        using var file = new MemoryStream();

        MediaTranscoder.Convert(
            ByteSource.FromMemory(source),
            file,
            MediaFormat.Matroska,
            options,
            cancellationToken: TestContext.Current.CancellationToken
        );

        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file.ToArray()));
        var firsts = new Dictionary<int, double>();
        var ends = new Dictionary<int, double>();
        while (reader.TryRead(out MediaPacket packet, TestContext.Current.CancellationToken))
        {
            MediaTimeBase unit = reader.Tracks[packet.Track].TimeBase;
            firsts.TryAdd(packet.Track, unit.ToTimeSpan(packet.Time).TotalSeconds);
            ends[packet.Track] = unit.ToTimeSpan(packet.Time + packet.Duration).TotalSeconds;
        }

        Assert.Equal(2, firsts.Count);
        Assert.All(firsts.Values, first => Assert.InRange(first, 0, 0.03));
        Assert.All(ends.Values, end => Assert.InRange(end, 1.1, 1.3));
    }

    [Fact]
    public void A_mistake_in_the_options_leaves_an_old_file_as_it_is()
    {
        string folder = Directory.CreateTempSubdirectory("darkraise-").FullName;
        try
        {
            string source = Path.Combine(folder, "in.mkv"),
                target = Path.Combine(folder, "out.webm");
            File.WriteAllBytes(source, SourceFile.Create(3, languages: ["eng"]));
            File.WriteAllText(target, "precious");

            Assert.ThrowsAny<ArgumentException>(() =>
                MediaTranscoder.Convert(
                    source,
                    target,
                    new TranscodeOptions { Video = new(new Vp9EncoderOptions { Quality = 200 }) }
                )
            );
            Assert.ThrowsAny<ArgumentException>(() =>
                MediaTranscoder.Convert(
                    source,
                    target,
                    new TranscodeOptions { Audio = new AudioConversion(new FlacEncoderOptions()) }
                )
            );

            Assert.Equal("precious", File.ReadAllText(target));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // Transport streams hold neither VP9 nor, for players, Opus.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_ladder_that_players_cannot_take_is_refused_before_the_work(bool hasSound)
    {
        byte[] source = SourceFile.Create(5, languages: ["eng"]);
        VideoEncoderOptions codec = hasSound ? new H264EncoderOptions() : new Vp9EncoderOptions();
        var files = new List<string>();

        Assert.Throws<ArgumentException>(() =>
            MediaTranscoder.WriteLadder(
                ByteSource.FromMemory(source),
                name =>
                {
                    files.Add(name);
                    return new MemoryStream();
                },
                new LadderOptions([new VideoConversion(codec)])
                {
                    Audio = hasSound ? new AudioConversion(new OpusEncoderOptions()) : null,
                    Package = new StreamPackageOptions { Format = MediaFormat.MpegTs },
                }
            )
        );
        Assert.Empty(files);
    }

    [Fact]
    public void A_failure_of_one_track_ends_all()
    {
        byte[] source = SourceFile.Create(50, languages: ["eng"]);

        // An IVF file has one track.
        Assert.Throws<ArgumentException>(() =>
            Convert(
                source,
                MediaFormat.Ivf,
                new TranscodeOptions
                {
                    Video = new VideoConversion(s_fast),
                    Audio = new AudioConversion(new OpusEncoderOptions()),
                }
            )
        );
    }

    [Fact]
    public void The_work_ends_when_it_is_cancelled_or_takes_too_long()
    {
        byte[] source = SourceFile.Create(200, languages: ["eng"]);
        var options = new TranscodeOptions
        {
            Video = new VideoConversion(new Av1EncoderOptions()),
            Audio = new AudioConversion(new OpusEncoderOptions()),
        };

        Assert.Throws<TimeoutException>(() =>
            Convert(source, MediaFormat.Mp4, options with { MaxTime = TimeSpan.FromMilliseconds(100) })
        );
        using var ended = new CancellationTokenSource();
        var progress = new Told(_ => ended.Cancel());
        using var stream = new MemoryStream();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            MediaTranscoder.Convert(ByteSource.FromMemory(source), stream, MediaFormat.Mp4, options, progress, ended.Token)
        );
    }

    [Fact]
    public void Options_that_make_no_sense_are_refused()
    {
        byte[] source = SourceFile.Create(1, 16, 16);
        TranscodeOptions[] wrong =
        [
            new() { Video = new VideoConversion(s_fast) { MaxHeight = 1 } },
            new() { Video = new VideoConversion(null!) },
            new() { Audio = new AudioConversion(new OpusEncoderOptions()) { MaxChannels = 3 } },
            new() { MaxFrameRate = double.NaN },
            new() { MaxFrameRate = 0 },
            new() { VideoDecoding = new VideoDecodeOptions { Threads = -1 } },
            new() { MaxTime = TimeSpan.Zero },
        ];
        foreach (TranscodeOptions options in wrong)
            Assert.ThrowsAny<ArgumentException>(() => Convert(source, MediaFormat.Mp4, options));
        Assert.Throws<UnsupportedFormatException>(() =>
            Convert(source, MediaFormat.Mp4, new TranscodeOptions { KeepsVideo = false })
        );
    }

    [Fact]
    public void A_file_is_not_written_over_itself()
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-{Guid.NewGuid():N}.mkv");
        byte[] source = SourceFile.Create(2, 16, 16);
        File.WriteAllBytes(path, source);
        try
        {
            Assert.Throws<IOException>(() => MediaTranscoder.Convert(path, path, new TranscodeOptions()));
            Assert.Equal(source, File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(0, null, 0)]
    [InlineData(0.5, 32, 12)]
    [InlineData(99, null, 29)]
    public void A_poster_is_the_picture_of_a_time(double seconds, int? highest, int number)
    {
        byte[] source = SourceFile.Create(30, 128, 128);

        using PixelBuffer poster = MediaTranscoder.ReadPoster(
            ByteSource.FromMemory(source),
            TimeSpan.FromSeconds(seconds),
            maxHeight: highest
        );

        int size = highest ?? 128;
        Assert.Equal((size, size), (poster.Width, poster.Height));
        using VideoFrame expected = MovingPictures.MakeFrame(128, 128, number, 25, scene: number < 15 ? 0 : 1);
        double wanted = expected.ReadPlane(0).Average(sample => (double)sample);
        double grey = 0;
        for (int y = 0; y < size; y++)
        {
            ReadOnlySpan<byte> row = poster.GetRow(0, y);
            for (int x = 0; x < size; x++)
                grey += (0.299 * row[3 * x] + 0.587 * row[3 * x + 1] + 0.114 * row[3 * x + 2]) / size / size;
        }

        Assert.InRange(grey * 219 / 255 + 16 - wanted, -3, 3);
    }

    [Fact]
    public void A_ladder_is_cut_at_the_same_pictures_and_leaves_no_files()
    {
        byte[] source = SourceFile.Create(80, 128, 96, hasText: true, languages: ["eng", "vie"]);
        string folder = Directory.CreateTempSubdirectory("darkraise-").FullName;
        var files = new SortedDictionary<string, MemoryStream>(StringComparer.Ordinal);
        try
        {
            StreamPackage package = MediaTranscoder.WriteLadder(
                ByteSource.FromMemory(source),
                name =>
                {
                    // Until the end the tracks are in files, which nobody else may read.
                    string[] parts = Directory.GetFiles(folder);
                    Assert.Equal(4, parts.Length);
                    foreach (string part in parts)
                    {
                        if (!OperatingSystem.IsWindows())
                            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(part));
                    }

                    return files[name] = new MemoryStream();
                },
                new LadderOptions([
                    new VideoConversion(s_fast) { MaxHeight = 1080 },
                    new VideoConversion(s_fast) { MaxHeight = 720 },
                    new VideoConversion(s_fast with { Quality = 40 }) { MaxHeight = 48 },
                ])
                {
                    Audio = new AudioConversion(new OpusEncoderOptions { BitRate = 32_000 }),
                    Package = new StreamPackageOptions { SegmentDuration = TimeSpan.FromSeconds(1) },
                    TemporaryFolder = folder,
                }
            );

            Assert.Equal(
                ["video-1", "video-2", "audio-1", "audio-2", "text-1"],
                package.Renditions.Select(rendition => rendition.Id)
            );
            Assert.Equal([(128, 96), (64, 48)], package.Renditions.Take(2).Select(one => (one.Track.Width, one.Track.Height)));
            Assert.All(package.Renditions, rendition => Assert.Equal(0, rendition.Source));
            Assert.Empty(package.LeftOut);
            string[] cuts =
            [
                .. new[] { "video-1", "video-2" }.Select(id =>
                    string.Join(' ', TextOf(id).Split('\n').Where(line => line.StartsWith("#EXTINF", StringComparison.Ordinal)))
                ),
            ];
            Assert.Equal("#EXTINF:1.000, #EXTINF:1.000, #EXTINF:1.000, #EXTINF:0.200,", cuts[0]);
            Assert.Equal(cuts[0], cuts[1]);
            Assert.Empty(Directory.GetFileSystemEntries(folder));
        }
        finally
        {
            Directory.Delete(folder, true);
        }

        string TextOf(string id) => System.Text.Encoding.UTF8.GetString(files[id + ".m3u8"].ToArray());
    }

    [Fact]
    public void Sound_that_players_cannot_take_is_told()
    {
        byte[] source = SampleTracks.Write(
            MediaFormat.Matroska,
            null,
            SampleTracks.Create(MediaCodecs.Vorbis),
            SampleTracks.Create(MediaCodecs.Mp3)
        );
        byte[] video = SourceFile.Create(5, 32, 32);
        // The picture comes from another file, so that the sound does not have to be real.
        using var joined = new MemoryStream();
        using (MediaWriter writer = MediaWriter.Create(joined, MediaFormat.Matroska))
        using (MediaReader one = MediaReader.Open(ByteSource.FromMemory(video)))
        using (MediaReader other = MediaReader.Open(ByteSource.FromMemory(source)))
        {
            foreach (MediaTrack track in one.Tracks.Concat(other.Tracks))
                writer.AddTrack(track);
            foreach (MediaPacket packet in MediaRoundTripTests.ReadAll(one))
                writer.Write(packet);
            foreach (MediaPacket packet in MediaRoundTripTests.ReadAll(other))
                writer.Write(packet with { Track = packet.Track + 1 });
            writer.Finish();
        }

        StreamPackage package = MediaTranscoder.WriteLadder(
            ByteSource.FromMemory(joined.ToArray()),
            _ => new MemoryStream(),
            new LadderOptions([new VideoConversion(s_fast)])
        );

        Assert.Equal([MediaCodecs.Vp9, MediaCodecs.Mp3], package.Renditions.Select(rendition => rendition.Track.Codec));
        Assert.Equal([(0, MediaCodecs.Vorbis)], package.LeftOut.Select(left => (left.Source, left.Track.Codec)));
    }

    [Theory]
    [InlineData(MediaCodecs.SubRip)]
    [InlineData(MediaCodecs.Mp3)]
    public void Tracks_that_have_nothing_are_told(string codec)
    {
        using var joined = new MemoryStream();
        using (MediaWriter writer = MediaWriter.Create(joined, MediaFormat.Matroska))
        using (MediaReader video = MediaReader.Open(ByteSource.FromMemory(SourceFile.Create(5, 32, 32))))
        {
            writer.AddTrack(video.Tracks[0]);
            writer.AddTrack(SampleTracks.Create(codec).Track);
            foreach (MediaPacket packet in MediaRoundTripTests.ReadAll(video))
                writer.Write(packet);
            writer.Finish();
        }

        StreamPackage package = MediaTranscoder.WriteLadder(
            ByteSource.FromMemory(joined.ToArray()),
            _ => new MemoryStream(),
            new LadderOptions([new VideoConversion(s_fast)])
        );

        Assert.Equal([MediaCodecs.Vp9], package.Renditions.Select(rendition => rendition.Track.Codec));
        Assert.Equal([(0, codec)], package.LeftOut.Select(left => (left.Source, left.Track.Codec)));
    }

    [Theory]
    [InlineData("720 480 240", "720 480 240")]
    [InlineData("2160 1080 480", "1080 480")]
    [InlineData("1080 720 480", "720 480")]
    [InlineData("2160 2160 1440", "1440")]
    [InlineData("1440 1440 2160", "1440 1440")]
    public void Videos_larger_than_the_source_are_left_out(string heights, string expected)
    {
        VideoConversion[] videos =
        [
            .. heights
                .Split(' ')
                .Select(height => new VideoConversion(s_fast) { MaxHeight = int.Parse(height, CultureInfo.InvariantCulture) }),
        ];

        List<VideoConversion> chosen = LadderWork.Choose(videos, (1280, 720));

        Assert.Equal(expected, string.Join(' ', chosen.Select(video => video.MaxHeight)));
    }

    private static (TranscodeReport Report, byte[] File) Convert(
        byte[] source,
        MediaFormat format,
        TranscodeOptions options,
        List<TimeSpan>? times = null
    )
    {
        using var stream = new MemoryStream();
        TranscodeReport report = MediaTranscoder.Convert(
            ByteSource.FromMemory(source),
            stream,
            format,
            options,
            times is null ? null : new Told(times.Add)
        );
        return (report, stream.ToArray());
    }

    private sealed class Told(Action<TimeSpan> tell) : IProgress<TimeSpan>
    {
        public void Report(TimeSpan value) => tell(value);
    }
}

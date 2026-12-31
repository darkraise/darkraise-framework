using System.Buffers.Binary;
using Darkraise.Audio.Metadata;
using Darkraise.Audio.Metadata.Ogg;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Media.Matroska;
using Darkraise.Media.MpegTs;
using Darkraise.Media.Ogg;

namespace Darkraise.Tests.Media;

/// <summary>Files that are right, but other than most.</summary>
public class MediaOddFilesTests
{
    [Fact]
    public void Pictures_that_only_later_are_out_of_order_can_be_copied()
    {
        // The first 200 come as they are shown.
        SampleTrack video = SampleTracks.Create(MediaCodecs.H264, 16);
        MediaPacket[] packets =
        [
            .. video.Packets.Select((packet, i) => i < 200 ? packet with { Time = i * 40, DecodeTime = (i - 2) * 40 } : packet),
        ];
        byte[] file = SampleTracks.Write(MediaFormat.Matroska, null, video with { Packets = packets });

        byte[] copy = Copy(file, MediaFormat.Mp4);

        MediaRoundTripTests.AssertSame(video with { Packets = packets }, Open(copy).Tracks[0], ReadAll(copy), MediaFormat.Mp4);
    }

    [Fact]
    public void Pictures_that_are_shown_before_they_are_decoded_are_decoded_earlier()
    {
        SampleTrack video = SampleTracks.Create(MediaCodecs.H264);
        byte[] file = SampleTracks.Write(MediaFormat.Mp4, null, video);
        int at = file.AsSpan().IndexOf("ctts"u8);
        file[at + 4] = 1;
        for (int left = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at + 8)); left > 0; left--)
        {
            Span<byte> shift = file.AsSpan(at + 8 + 8 * left);
            BinaryPrimitives.WriteInt32BigEndian(shift, BinaryPrimitives.ReadInt32BigEndian(shift) - 80);
        }

        List<MediaPacket> packets = ReadAll(file);

        Assert.Equal(-80, packets[0].Time);
        Assert.True(packets.TrueForAll(packet => packet.DecodeTime <= packet.Time), "A packet is decoded after it is shown.");
        Assert.Equal(packets.Count, ReadAll(Copy(file, MediaFormat.Mp4)).Count);
        using MediaReader reader = Open(file);
        reader.Seek(TimeSpan.FromSeconds(0.4));
        Assert.True(reader.TryRead(out MediaPacket key));
        Assert.Equal((320L, true), (key.Time, key.IsKey));
    }

    [Fact]
    public void A_track_that_begins_after_the_first_fragment_begins_when_it_should()
    {
        SampleTrack video = SampleTracks.Create(MediaCodecs.H264, 6),
            text = SampleTracks.Create(MediaCodecs.TimedText),
            sound = SampleTracks.Create(MediaCodecs.Ac3);
        text = text with { Packets = [text.Packets[0] with { Time = 5000, DecodeTime = 5000, Duration = 500 }] };
        long later = 3L * sound.Track.TimeBase.Denominator / sound.Track.TimeBase.Numerator;
        sound = sound with
        {
            Packets =
            [
                .. sound.Packets.Select(packet => packet with { Time = packet.Time + later, DecodeTime = packet.Time + later }),
            ],
        };
        byte[] file = SampleTracks.Write(MediaFormat.Mp4, new MediaWriteOptions { IsFragmented = true }, video, text, sound);

        using MediaReader reader = Open(file);
        List<MediaPacket> packets = MediaRoundTripTests.ReadAll(reader);

        Assert.Equal(5, Seconds(reader, packets.Find(packet => packet.Track == 1)), 3);
        Assert.Equal(3, Seconds(reader, packets.Find(packet => packet.Track == 2)), 3);
        // Its description was not known before its first packet.
        int at = file.AsSpan().IndexOf("dac3"u8);
        Assert.Equal(11, BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at - 4)));
    }

    [Fact]
    public void Sound_in_fragments_of_its_own_is_found_again()
    {
        SampleTrack video = SampleTracks.Create(MediaCodecs.H264, 6),
            sound = SampleTracks.Create(MediaCodecs.Aac, 6);
        byte[] file = SplitFragments(
            SampleTracks.Write(
                MediaFormat.Mp4,
                new MediaWriteOptions { IsFragmented = true, FragmentDuration = TimeSpan.FromSeconds(1) },
                sound,
                video
            )
        );
        using MediaReader reader = Open(file);
        Assert.Equal(sound.Packets.Count + video.Packets.Count, ReadAll(file).Count);

        reader.Seek(TimeSpan.FromSeconds(3));
        List<MediaPacket> packets = MediaRoundTripTests.ReadAll(reader);

        MediaPacket key = packets.Find(packet => packet.Track == 1),
            heard = packets.Find(packet => packet.Track == 0);
        Assert.True(key.IsKey);
        Assert.InRange(Seconds(reader, key), 2.5, 3);
        Assert.InRange(Seconds(reader, heard), Seconds(reader, key) - 0.03, Seconds(reader, key));
    }

    [Theory]
    [InlineData(MediaFormat.Mp4, MediaCodecs.H264)]
    [InlineData(MediaFormat.MpegTs, MediaCodecs.H264)]
    [InlineData(MediaFormat.Ogg, MediaCodecs.Opus)]
    public void What_a_decoder_needs_may_change(MediaFormat format, string codec)
    {
        SampleTrack track = SampleTracks.Create(codec);
        byte[] other = track.Track.CodecData.ToArray();
        // In H.264 another picture parameter set, in Opus another gain.
        other[codec == MediaCodecs.H264 ? ^5 : 16] ^= 1;
        int at = codec == MediaCodecs.H264 ? 20 : 50;
        MediaPacket[] packets = [.. track.Packets.Select((packet, i) => i == at ? packet with { CodecData = other } : packet)];

        byte[] file = SampleTracks.Write(format, null, track with { Packets = packets });

        List<MediaPacket> read = ReadAll(file);
        Assert.Equal(packets.Length, read.Count);
        if (format == MediaFormat.MpegTs)
        {
            byte[] set = other[^8..^4];
            Assert.True(read[at].Data.Span.IndexOf(set) >= 0, "The new set is not in the stream.");
            Assert.True(read[0].Data.Span.IndexOf(set) < 0, "The new set stands too early.");
            return;
        }

        Assert.Equal([at], Enumerable.Range(0, read.Count).Where(i => !read[i].CodecData.IsEmpty));
        Assert.Equal(other, read[at].CodecData.ToArray());
        Assert.Throws<ArgumentException>(() => SampleTracks.Write(MediaFormat.Matroska, null, track with { Packets = packets }));
    }

    [Fact]
    public void Headers_that_come_back_are_written_once()
    {
        SampleTrack track = SampleTracks.Create(MediaCodecs.H264);
        byte[] first = track.Track.CodecData.ToArray(),
            other = [.. first];
        other[^5] ^= 1;
        MediaPacket[] packets = [.. track.Packets.Select((packet, i) => packet with { CodecData = i % 2 == 0 ? first : other })];

        byte[] file = SampleTracks.Write(MediaFormat.Mp4, null, track with { Packets = packets });

        Assert.Equal(2, file.AsSpan().Count("avcC"u8));
        List<MediaPacket> read = ReadAll(file);
        Assert.True(read[0].CodecData.IsEmpty);
        for (int i = 1; i < read.Count; i++)
            Assert.True(read[i].CodecData.Span.SequenceEqual(i % 2 == 0 ? first : other), $"Packet {i} has others.");
    }

    [Fact]
    public void A_name_may_be_followed_by_a_number_that_begins_no_box()
    {
        SampleTrack sound = SampleTracks.Create(MediaCodecs.Aac);
        byte[] file = SampleTracks.Write(MediaFormat.Mp4, null, sound with { Track = sound.Track with { Name = "Namexxxx" } });
        int at = file.AsSpan().IndexOf("nameName"u8);
        file[at - 1] = 12;
        file.AsSpan(at + 8, 4).Clear();

        using MediaReader reader = Open(file);

        Assert.Equal("Name", reader.Tracks[0].Name);
    }

    [Fact]
    public void What_a_file_cannot_hold_is_left_out()
    {
        SampleTrack video = SampleTracks.Create(MediaCodecs.H264),
            plain = SampleTracks.Create(MediaCodecs.PcmLittleEndian, 0.5);
        using MediaReader reader = Open(SampleTracks.Write(MediaFormat.Matroska, null, plain, video));
        using MediaWriter writer = MediaWriter.Create(
            new MemoryStream(),
            MediaFormat.Mp4,
            new MediaWriteOptions { IsFragmented = true }
        );

        IReadOnlyList<MediaTrack> left = writer.CopyFrom(reader);

        Assert.Equal([MediaCodecs.PcmLittleEndian], left.Select(track => track.Codec));
        Assert.Equal(MediaCodecs.H264, Assert.Single(writer.Tracks).Codec);
    }

    [Fact]
    public void A_file_for_the_web_holds_only_what_the_web_plays()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".webm");
        try
        {
            using MediaWriter writer = MediaWriter.CreateFile(path);
            Assert.Throws<ArgumentException>(() => writer.AddTrack(SampleTracks.Create(MediaCodecs.H264).Track));
            Assert.Equal(0, writer.AddTrack(SampleTracks.Create(MediaCodecs.Vp9).Track));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Many_frames_in_one_block_do_not_drift()
    {
        SampleTrack sound = SampleTracks.Create(MediaCodecs.Aac);
        var file = new EbmlWriter();
        file.Group(MatroskaIds.Header, all => all.Text(MatroskaIds.DocType, "matroska"));
        file.Raw([0x18, 0x53, 0x80, 0x67, 0xFF]);
        file.Group(
            MatroskaIds.Tracks,
            tracks =>
                tracks.Group(
                    MatroskaIds.TrackEntry,
                    track =>
                    {
                        track.Number(MatroskaIds.TrackNumber, 1);
                        track.Number(MatroskaIds.TrackType, 2);
                        track.Text(MatroskaIds.CodecId, "A_AAC");
                        track.Bytes(MatroskaIds.CodecPrivate, sound.Track.CodecData.Span);
                    }
                )
        );
        file.Raw([0x1F, 0x43, 0xB6, 0x75, 0xFF]);
        file.Number(MatroskaIds.Timestamp, 0);
        // Eight frames of one length.
        file.Bytes(MatroskaIds.SimpleBlock, [0x81, 0, 0, 0x84, 7, .. new byte[8 * 5]]);

        using MediaReader reader = Open(file.Written.ToArray());
        List<MediaPacket> packets = MediaRoundTripTests.ReadAll(reader);

        Assert.Equal(
            Enumerable.Range(0, 8).Select(i => (long)Math.Round(i * 1024e3 / reader.Tracks[0].SampleRate)),
            packets.Select(packet => packet.Time)
        );
    }

    [Fact]
    public void Transport_streams_one_behind_the_other_play_on()
    {
        SampleTrack video = SampleTracks.Create(MediaCodecs.H264, 4),
            sound = SampleTracks.Create(MediaCodecs.Aac, 4);
        byte[] one = SampleTracks.Write(MediaFormat.MpegTs, null, video, sound);

        using MediaReader reader = Open([.. one, .. one]);
        List<MediaPacket> packets = MediaRoundTripTests.ReadAll(reader);

        for (int track = 0; track < 2; track++)
        {
            MediaPacket[] own = [.. packets.Where(packet => packet.Track == track)];
            for (int i = 1; i < own.Length; i++)
                Assert.True(own[i].DecodeTime >= own[i - 1].DecodeTime, $"Packet {i} of track {track} goes back.");
            Assert.InRange(Seconds(reader, own[^1]), 7.8, 8.3);
        }

        Assert.Equal(2 * video.Packets.Count, packets.Count(packet => packet.Track == 0));
        byte[] copy = Copy([.. one, .. one], MediaFormat.Mp4);
        Assert.InRange(Open(copy).Duration!.Value.TotalSeconds, 7.9, 8.4);
    }

    [Fact]
    public void Packets_that_are_sent_twice_are_read_once()
    {
        byte[] file = SampleTracks.Write(
            MediaFormat.MpegTs,
            null,
            SampleTracks.Create(MediaCodecs.H264),
            SampleTracks.Create(MediaCodecs.Aac)
        );
        byte[] twice = [.. file.Chunk(188).SelectMany(packet => (byte[])[.. packet, .. packet])];

        List<MediaPacket> expected = ReadAll(file),
            packets = ReadAll(twice);

        Assert.Equal(expected.Count, packets.Count);
        for (int i = 0; i < packets.Count; i++)
            Assert.True(expected[i].Data.Span.SequenceEqual(packets[i].Data.Span), $"Packet {i} is another.");
    }

    [Fact]
    public void Pictures_that_do_not_tell_their_time_get_it_from_their_place()
    {
        // I, P, B, B and then another group of I and P; 25 pictures a second.
        const int Step = 3600;
        var stream = new TsStream(new TsStreamInfo(256, MediaKind.Video, MediaCodecs.Mpeg2, null, 0));
        var packets = new List<TsStream.Packet>();
        stream.Add(90_000 + 2 * Step, 90_000 - Step, Picture(2, 1, true), packets);
        stream.Add(null, null, Picture(5, 2, false), packets);
        stream.Add(null, null, Picture(3, 3, false), packets);
        stream.Add(null, null, Picture(4, 3, false), packets);
        stream.Add(null, null, Picture(0, 1, true), packets);
        stream.Add(null, null, Picture(1, 2, false), packets);

        Assert.Equal([2, 5, 3, 4, 6, 7], packets.Select(packet => (packet.Time - 90_000) / Step));
        Assert.Equal([-1, 0, 1, 2, 3, 4], packets.Select(packet => (packet.DecodeTime - 90_000) / Step));

        static byte[] Picture(int number, int kind, bool isGroup) =>
            [
                .. isGroup ? (byte[])[0, 0, 1, 0xB3, 4, 0, 0x30, 0x13, 0, 0, 0, 0, 0, 0, 1, 0xB8, 0, 0, 0, 0] : [],
                0,
                0,
                1,
                0,
                (byte)(number >> 2),
                (byte)(number << 6 | kind << 3),
                0,
                0,
            ];
    }

    [Theory]
    [InlineData("060501FF060184", true)]
    [InlineData("0605020102", false)]
    [InlineData("06FF05000601", false)]
    [InlineData("0605FF060184", false)]
    public void A_point_to_begin_at_need_not_be_the_first_message(string unit, bool isKey)
    {
        var stream = new TsStream(new TsStreamInfo(256, MediaKind.Video, MediaCodecs.H264, null, 0));

        Assert.Equal(isKey, stream.IsKey([0, 0, 0, 1, .. Convert.FromHexString(unit), 0, 0, 0, 1, 0x41, 1, 2, 3]));
    }

    [Fact]
    public void The_clock_is_told_often_when_pictures_are_not()
    {
        SampleTrack slow = SampleTracks.Create(MediaCodecs.Vp8) with { Track = SampleTracks.Create(MediaCodecs.H264).Track };
        MediaPacket[] packets =
        [
            .. SampleTracks
                .Create(MediaCodecs.H264)
                .Packets.Take(10)
                .Select((packet, i) => packet with { Time = 1000 * i, DecodeTime = 1000 * i }),
        ];
        byte[] file = SampleTracks.Write(MediaFormat.MpegTs, null, slow with { Packets = packets });
        var clocks = new List<long>();
        foreach (byte[] packet in file.Chunk(188))
        {
            if ((packet[3] & 0x20) != 0 && packet[4] > 0 && (packet[5] & 0x10) != 0)
                clocks.Add((long)BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(6)) << 1 | (long)(packet[10] >> 7));
        }

        Assert.True(clocks.Count >= 90, $"There are {clocks.Count} clocks in nine seconds.");
        for (int i = 1; i < clocks.Count; i++)
            Assert.InRange(clocks[i] - clocks[i - 1], 0, 9000);
        Assert.Equal(10, ReadAll(file).Count);
    }

    [Theory]
    [InlineData(MediaCodecs.Opus)]
    [InlineData(MediaCodecs.Vorbis)]
    [InlineData(MediaCodecs.Flac)]
    public void Ogg_recorded_from_a_running_stream_begins_at_once(string codec)
    {
        SampleTrack sound = SampleTracks.Create(codec);
        byte[] file = SampleTracks.Write(MediaFormat.Ogg, null, sound);
        long late = 36_000L * sound.Track.SampleRate;
        byte[] recorded = Later(file, late),
            chained = [.. file, .. recorded];
        using MediaReader plain = Open(file),
            reader = Open(recorded),
            twice = Open(chained),
            twicePlain = Open([.. file, .. file]);

        Assert.Equal(TimeSpan.Zero, plain.StartTime);
        Assert.Equal((TimeSpan.FromHours(10), plain.Duration), (reader.StartTime, reader.Duration));
        Assert.Equal(twicePlain.Duration, twice.Duration);
        Assert.Equal(TimesOf(plain), TimesOf(reader));
        Assert.Equal(TimesOf(twicePlain), TimesOf(twice));
        foreach ((MediaReader one, MediaReader other) in ((MediaReader, MediaReader)[])[(plain, reader), (twicePlain, twice)])
        {
            one.Seek(one.Duration!.Value * 0.8);
            other.Seek(one.Duration!.Value * 0.8);
            Assert.Equal(TimesOf(one), TimesOf(other));
        }

        static long[] TimesOf(MediaReader reader)
        {
            var times = new List<long>();
            while (reader.TryRead(out MediaPacket packet))
                times.Add(packet.Time);
            return [.. times];
        }
    }

    [Theory]
    [InlineData(MediaCodecs.Opus)]
    [InlineData(MediaCodecs.Vorbis)]
    [InlineData(MediaCodecs.Flac)]
    public void Ogg_whose_first_sound_is_damaged_keeps_its_times(string codec)
    {
        SampleTrack sound = SampleTracks.Create(codec, 6);
        byte[] file = SampleTracks.Write(MediaFormat.Ogg, null, sound);
        long late = 36_000L * sound.Track.SampleRate;
        OggPage lost = FirstOfSound(file);
        using MediaReader plain = Open(file),
            damaged = Open(Damaged(file)),
            recorded = Open(Damaged(Later(file, late))),
            joined = Open([.. file[..(int)lost.Offset], .. file[(int)lost.End..]]);
        List<MediaPacket> whole = MediaRoundTripTests.ReadAll(plain),
            left = MediaRoundTripTests.ReadAll(damaged);

        Assert.True(left.Count < whole.Count);
        Assert.Equal((TimeSpan.Zero, plain.Duration), (damaged.StartTime, damaged.Duration));
        // The first packet of Vorbis behind a gap is not heard, as the one before it is missing.
        Assert.Equal(whole[^(left.Count - 1)..].Select(packet => packet.Time), left[1..].Select(packet => packet.Time));
        // Where a running stream was joined, pages are missing too, and its times are far from 0 also when it is damaged.
        Assert.True(joined.StartTime > TimeSpan.Zero && joined.Duration < plain.Duration);
        Assert.Equal(joined.StartTime + TimeSpan.FromHours(10), recorded.StartTime);

        byte[] Damaged(byte[] file)
        {
            byte[] damaged = [.. file];
            damaged[(int)lost.BodyOffset + 9] ^= 0x55;
            return damaged;
        }

        static OggPage FirstOfSound(byte[] file)
        {
            for (int at = 0; ; )
            {
                OggPage page = OggPage.ReadHead(file.AsSpan(at), at)!;
                if (page.Granule > 0)
                    return page;
                at = (int)page.End;
            }
        }
    }

    [Theory]
    [InlineData(MediaCodecs.Opus)]
    [InlineData(MediaCodecs.Vorbis)]
    public void Tags_of_Ogg_files_behind_each_other_tell_the_length_of_all(string codec)
    {
        SampleTrack sound = SampleTracks.Create(codec);
        byte[] file = SampleTracks.Write(MediaFormat.Ogg, null, sound),
            recorded = Later(file, 36_000L * sound.Track.SampleRate);
        using MediaReader plain = Open(file);
        TimeSpan one = plain.Duration!.Value;

        AssertLength(one, file);
        AssertLength(one, recorded);
        AssertLength(2 * one, [.. file, .. file]);
        AssertLength(2 * one, [.. file, .. recorded]);
        AssertLength(2 * one, [.. recorded, .. file]);

        static void AssertLength(TimeSpan expected, byte[] file) =>
            Assert.InRange(
                AudioTagFile.Read(ByteSource.FromMemory(file)).Duration!.Value.Ticks,
                expected.Ticks - 1,
                expected.Ticks + 1
            );
    }

    [Fact]
    public void Tags_of_Ogg_files_behind_each_other_cost_no_more_than_their_limit()
    {
        const int Most = 1 << 20,
            // The end of a file and some places in it are looked at whatever the limit is.
            Fixed = 1 << 22;
        SampleTrack sound = SampleTracks.Create(MediaCodecs.Opus, 60);
        byte[] file = SampleTracks.Write(
            MediaFormat.Ogg,
            null,
            sound with
            {
                Packets = [.. sound.Packets.Select(packet => packet with { Data = (byte[])[0xFC, .. new byte[1200]] })],
            }
        );
        byte[] three = [.. file, .. file, .. file],
            noise = [.. file, .. Enumerable.Repeat("OggS"u8.ToArray(), Most / 8).SelectMany(one => one), .. file];
        var small = new AudioTagOptions { MaxTagBytes = Most };
        using MediaReader plain = Open(file);
        double one = plain.Duration!.Value.TotalSeconds;

        Assert.True(three.Length > 2 * (Most + Fixed));
        AssertCost(one, file, small);
        AssertCost(null, three, small);
        AssertCost(null, noise, small);
        AssertCost(3 * one, three, AudioTagOptions.Default);

        static void AssertCost(double? expected, byte[] file, AudioTagOptions options)
        {
            var source = new CountingSource(file);
            AudioTagInfo info = AudioTagFile.Read(source, options);
            Assert.Equal(AudioFormat.OggOpus, info.Format);
            Assert.Equal(expected is null, info.Duration is null);
            if (expected is { } seconds)
                Assert.InRange(info.Duration!.Value.TotalSeconds, seconds - 0.001, seconds + 0.001);
            if (options.MaxTagBytes == Most)
                Assert.InRange(source.Bytes, 1, Most + Fixed);
        }
    }

    private sealed class CountingSource(byte[] file) : IByteSource
    {
        private readonly IByteSource _file = ByteSource.FromMemory(file);

        internal long Bytes { get; private set; }

        public long Length => _file.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            int read = _file.ReadAt(offset, destination);
            Bytes += read;
            return read;
        }

        public void Dispose() => _file.Dispose();
    }

    [Theory]
    [InlineData(48_000, 3)]
    [InlineData(32_000, 3)]
    [InlineData(24_000, 4)]
    [InlineData(16_000, 4)]
    public void A_transport_stream_tells_of_which_standard_its_sound_is(int rate, byte type)
    {
        SampleTrack sound = SampleTracks.Create(MediaCodecs.Mp3);
        byte[] file = SampleTracks.Write(MediaFormat.MpegTs, null, sound with { Track = sound.Track with { SampleRate = rate } });

        // The first stream of the program, its number and that nothing more is said of it.
        Assert.True(file.AsSpan(0, 2 * 188).IndexOf((ReadOnlySpan<byte>)[type, 0xE1, 0, 0xF0, 0]) > 188);
    }

    // The pages of sound count on from a later time.
    private static byte[] Later(byte[] file, long samples)
    {
        byte[] later = [.. file];
        for (int at = 0; at < later.Length; )
        {
            OggPage page = OggPage.ReadHead(later.AsSpan(at), at)!;
            Span<byte> bytes = later.AsSpan(at, (int)(page.End - page.Offset));
            if (page.Granule > 0)
            {
                BinaryPrimitives.WriteInt64LittleEndian(bytes[6..], page.Granule + samples);
                BinaryPrimitives.WriteUInt32LittleEndian(bytes[22..], OggPages.Crc(bytes));
            }

            at += bytes.Length;
        }

        return later;
    }

    [Fact]
    public void A_lost_page_does_not_join_two_packets()
    {
        SampleTrack sound = SampleTracks.Create(MediaCodecs.Flac);
        // Each packet goes over two pages and more.
        MediaPacket[] packets =
        [
            .. sound
                .Packets.Take(4)
                .Select(packet =>
                    packet with
                    {
                        Data = (byte[])[.. packet.Data.Span, .. Enumerable.Range(0, 100_000).Select(i => (byte)(i % 251))],
                    }
                ),
        ];
        byte[] file = SampleTracks.Write(MediaFormat.Ogg, null, sound with { Packets = packets });
        var pages = new List<int>();
        for (int at = 0; (at = file.AsSpan(at).IndexOf("OggS"u8) is >= 0 and var next ? at + next : -1) >= 0; at += 4)
            pages.Add(at);
        // The third page of sound is in the first packet or the second.
        byte[] damaged = [.. file[..pages[4]], .. file[pages[5]..]];

        List<MediaPacket> read = ReadAll(damaged);

        Assert.Equal(3, read.Count);
        Assert.True(read.TrueForAll(one => packets.Any(packet => packet.Data.Span.SequenceEqual(one.Data.Span))));
    }

    [Fact]
    public void Fragments_that_tell_of_many_samples_without_data_are_not_searched()
    {
        byte[] file = SampleTracks.Write(
            MediaFormat.Mp4,
            new MediaWriteOptions { IsFragmented = true },
            SampleTracks.Create(MediaCodecs.H264)
        );
        int at = file.AsSpan().IndexOf("moof"u8) - 4;
        // A run whose samples all have the size and the duration of the defaults, which are 0.
        byte[] fragment =
        [
            .. "\0\0\0\u0040moof\0\0\0\u0010mfhd\0\0\0\0\0\0\0\u0001\0\0\0\u0028traf"u8,
            .. "\0\0\0\u0010tfhd\0\0\0\0\0\0\0\u0001\0\0\0\u0010trun\0\0\0\0\0\u0001\u007F\u007F"u8,
        ];
        file = [.. file[..at], .. Enumerable.Repeat(fragment, 1000).SelectMany(one => one)];
        using MediaReader reader = Open(file);

        Assert.Throws<Darkraise.Imaging.MalformedFileException>(() => reader.Seek(TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void A_fragment_may_not_tell_of_a_million_samples_without_data()
    {
        byte[] file = SampleTracks.Write(
            MediaFormat.Mp4,
            new MediaWriteOptions { IsFragmented = true },
            SampleTracks.Create(MediaCodecs.H264)
        );
        int at = file.AsSpan().IndexOf("trun"u8);
        (file[at + 6], file[at + 7]) = (0, 1);
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(at + 8), 1_000_000);

        Assert.Throws<Darkraise.Imaging.ImageLimitExceededException>(() => ReadAll(file));
    }

    [Fact]
    public void Files_of_AAC_begin_behind_a_tag_and_go_on_behind_what_is_damaged()
    {
        SampleTrack track = SampleTracks.Create(MediaCodecs.Aac);
        byte[] file = SampleTracks.WriteAdts(track),
            tag = [.. "ID3"u8, 4, 0, 0, 0, 0, 0, 5, 1, 2, 3, 4, 5];
        int half = 7 * 10 + track.Packets.Take(10).Sum(packet => packet.Data.Length);

        using MediaReader reader = MediaReader.Open(
            ByteSource.FromMemory((byte[])[.. tag, .. file[..half], 9, 9, 0xFF, 0xF1, 9, .. file[half..], .. "TAG and more"u8])
        );
        List<MediaPacket> packets = MediaRoundTripTests.ReadAll(reader);

        Assert.Equal(MediaFormat.Adts, reader.Format);
        Assert.Equal([0x11, 0x90], reader.Tracks[0].CodecData.ToArray());
        Assert.Equal(
            track.Packets.Select(packet => Convert.ToHexString(packet.Data.Span)),
            packets.Select(packet => Convert.ToHexString(packet.Data.Span))
        );
        Assert.Equal(packets.Count * 1024L, reader.Tracks[0].Duration);
    }

    [Fact]
    public void A_file_of_AAC_tells_where_its_channels_change()
    {
        SampleTrack track = SampleTracks.Create(MediaCodecs.Aac, 0.2);
        byte[] two = SampleTracks.WriteAdts(track),
            one = [.. two],
            other = [.. two];
        for (int i = 0, at = 0; i < track.Packets.Count; at += 7 + track.Packets[i++].Data.Length)
        {
            // One channel, and 44,100 samples a second.
            one[at + 3] = (byte)(one[at + 3] & 0x3F | 0x40);
            other[at + 2] = 0x50;
        }

        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory((byte[])[.. two, .. one]));
        List<MediaPacket> packets = MediaRoundTripTests.ReadAll(reader);

        int count = track.Packets.Count;
        Assert.Equal(2 * count, packets.Count);
        Assert.Equal([0x11, 0x88], packets[count].CodecData.ToArray());
        Assert.All(packets.Where((_, i) => i != count), packet => Assert.True(packet.CodecData.IsEmpty));
        reader.Seek(TimeSpan.Zero);
        Assert.True(reader.TryRead(out MediaPacket first));
        Assert.Equal([0x11, 0x90], first.CodecData.ToArray());
        Assert.Throws<UnsupportedFormatException>(() => MediaReader.Open(ByteSource.FromMemory((byte[])[.. two, .. other])));
    }

    [Fact]
    public void AAC_is_only_read_as_a_file_of_its_own()
    {
        using MediaReader reader = MediaReader.Open(
            ByteSource.FromMemory(SampleTracks.WriteAdts(SampleTracks.Create(MediaCodecs.Aac)))
        );
        using var output = new MemoryStream();
        using (MediaWriter writer = MediaWriter.Create(output, MediaFormat.Mp4))
        {
            writer.CopyFrom(reader);
            writer.Finish();
        }

        using MediaReader copy = MediaReader.Open(ByteSource.FromMemory(output.ToArray()));
        reader.Seek(TimeSpan.Zero);
        Assert.Equal(
            MediaRoundTripTests.ReadAll(reader).Select(packet => Convert.ToHexString(packet.Data.Span)),
            MediaRoundTripTests.ReadAll(copy).Select(packet => Convert.ToHexString(packet.Data.Span))
        );
        Assert.Throws<ArgumentOutOfRangeException>(() => MediaWriter.Create(output, MediaFormat.Adts));
        Assert.False(MediaWriter.CanHold(MediaFormat.Adts, reader.Tracks[0]));
    }

    // Gives each track of a fragment a fragment of its own.

    private static byte[] SplitFragments(byte[] file)
    {
        var split = new List<byte>();
        for (int at = 0; at < file.Length; )
        {
            int size = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
            if (!file.AsSpan(at + 4, 4).SequenceEqual("moof"u8))
            {
                split.AddRange(file.AsSpan(at, size));
                at += size;
                continue;
            }

            byte[] moof = file[at..(at + size)];
            int dataSize = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at + size));
            byte[] data = file[(at + size)..(at + size + dataSize)];
            // What is before the parts of the tracks: two heads.
            for (int part = 24; part < moof.Length; )
            {
                int length = BinaryPrimitives.ReadInt32BigEndian(moof.AsSpan(part));
                byte[] own = [.. moof[..24], .. moof[part..(part + length)]];
                BinaryPrimitives.WriteInt32BigEndian(own, own.Length);
                Span<byte> place = own.AsSpan(own.AsSpan().IndexOf("trun"u8) + 12);
                BinaryPrimitives.WriteInt32BigEndian(
                    place,
                    BinaryPrimitives.ReadInt32BigEndian(place) - moof.Length + own.Length
                );
                split.AddRange(own);
                split.AddRange(data);
                part += length;
            }

            at += size + dataSize;
        }

        return [.. split];
    }

    private static double Seconds(MediaReader reader, MediaPacket packet) =>
        reader.Tracks[packet.Track].TimeBase.ToTimeSpan(packet.Time).TotalSeconds;

    private static MediaReader Open(byte[] file) => MediaReader.Open(ByteSource.FromMemory(file));

    private static List<MediaPacket> ReadAll(byte[] file)
    {
        using MediaReader reader = Open(file);
        return MediaRoundTripTests.ReadAll(reader);
    }

    private static byte[] Copy(byte[] file, MediaFormat format)
    {
        using MediaReader reader = Open(file);
        using var stream = new MemoryStream();
        using MediaWriter writer = MediaWriter.Create(stream, format);
        writer.CopyFrom(reader);
        writer.Finish();
        return stream.ToArray();
    }
}

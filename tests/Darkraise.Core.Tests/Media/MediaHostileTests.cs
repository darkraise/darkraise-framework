using System.Buffers.Binary;
using System.IO.Compression;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Media.Codecs;
using Darkraise.Media.Matroska;
using Darkraise.Media.Ogg;

namespace Darkraise.Tests.Media;

public sealed class MediaHostileTests
{
    public static TheoryData<string> Files => [.. SampleFiles.Create().Keys];

    [Theory]
    [MemberData(nameof(Files))]
    public void A_damaged_file_is_read_as_far_as_it_goes_or_refused(string name)
    {
        byte[] file = SampleFiles.Create()[name];
        using MediaReader good = MediaReader.Open(ByteSource.FromMemory(file));
        int whole = MediaRoundTripTests.ReadAll(good).Count;
        var random = new Random(2026);
        for (int i = 0; i < 400; i++)
        {
            byte[] damaged = i % 4 == 0 ? file[..random.Next(file.Length)] : [.. file];
            for (int change = 0; change < i % 4; change++)
                damaged[random.Next(i % 2 == 0 ? Math.Min(600, damaged.Length) : damaged.Length)] = (byte)random.Next(256);
            try
            {
                using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(damaged));
                MediaRoundTripTests.ReadAll(reader);
                reader.Seek(TimeSpan.FromSeconds(1));
                // Behind the damage there can be more than was read before it, but nothing twice.
                List<MediaPacket> packets = MediaRoundTripTests.ReadAll(reader);
                Assert.True(packets.Count <= whole, $"{name}, change {i}: {packets.Count} packets are read of {whole}.");
            }
            catch (FileFormatException) { }
            catch (Exception error) when (error is not AssertionFailedException)
            {
                throw new InvalidOperationException($"{name}, change {i}", error);
            }
        }
    }

    // So many bytes of 255 that their sum is over the largest number.
    private const int TooMany = int.MaxValue / byte.MaxValue + 2;

    [Fact]
    public void Lengths_of_Opus_that_are_too_large_for_a_number_end_the_piece()
    {
        const int PacketBytes = 188,
            HeadLength = 4;
        SampleTrack sound = SampleTracks.Create(MediaCodecs.Opus);
        using var file = new MemoryStream();
        file.Write(SampleTracks.Write(MediaFormat.MpegTs, null, sound));
        byte[] piece = new byte[TooMany + 20];
        ((ReadOnlySpan<byte>)[0, 0, 1, 0xBD, 0, 0, 0x84, 0x80, 5, 0x21, 0, 1, 0, 1, 0x7F, 0xE0]).CopyTo(piece);
        piece.AsSpan(16, TooMany).Fill(byte.MaxValue);
        for (int at = 0, i = 0; at < piece.Length; at += PacketBytes - HeadLength, i++)
        {
            byte[] packet = new byte[PacketBytes];
            ((ReadOnlySpan<byte>)[0x47, (byte)(at == 0 ? 0x41 : 1), 0, (byte)(0x10 | i & 15)]).CopyTo(packet);
            piece.AsSpan(at, Math.Min(PacketBytes - HeadLength, piece.Length - at)).CopyTo(packet.AsSpan(HeadLength));
            file.Write(packet);
        }

        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file.ToArray()));

        Assert.Equal(sound.Packets.Count, MediaRoundTripTests.ReadAll(reader).Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Lengths_of_the_headers_of_Vorbis_that_are_too_large_for_a_number_are_refused(byte headers)
    {
        byte[] data = [headers, .. new byte[TooMany], 0, .. new byte[64]];
        data.AsSpan(1, TooMany).Fill(byte.MaxValue);

        Assert.Null(PacketLacing.Split(data));
    }

    [Fact]
    public void A_file_of_nothing_but_beginnings_behind_another_is_refused()
    {
        const int SerialAt = 14,
            HeadLength = 27;
        var file = new List<byte>(SampleTracks.Write(MediaFormat.Ogg, null, SampleTracks.Create(MediaCodecs.Opus)));
        for (int i = 0; i <= MediaLimits.Default.MaxTracks; i++)
        {
            byte[] page = [.. "OggS"u8, 0, 2, .. new byte[HeadLength - 7], 1, 8, .. "OpusHead"u8];
            BinaryPrimitives.WriteInt32LittleEndian(page.AsSpan(SerialAt), 1_000_000 + i);
            OggPage.Seal(page);
            file.AddRange(page);
        }

        Assert.Throws<ImageLimitExceededException>(() => MediaReader.Open(ByteSource.FromMemory(file.ToArray())));
    }

    [Fact]
    public void What_is_no_media_file_is_refused()
    {
        Assert.Throws<UnsupportedFormatException>(() => MediaReader.Open(ByteSource.FromMemory("Hello"u8.ToArray())));
        Assert.Throws<UnsupportedFormatException>(() => MediaReader.Open(ByteSource.FromMemory(Array.Empty<byte>())));
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void A_file_over_a_limit_is_refused(string name)
    {
        IByteSource file = ByteSource.FromMemory(SampleFiles.Create()[name]);

        Assert.Throws<ImageLimitExceededException>(() => ReadWith(new MediaLimits { MaxPacketBytes = 20 }));
        if (name is not ("ivf" or "adts"))
            Assert.Throws<ImageLimitExceededException>(() =>
                ReadWith(new MediaLimits { MaxTracks = name.StartsWith("ts", StringComparison.Ordinal) ? 1 : 0 })
            );

        void ReadWith(MediaLimits limits)
        {
            using MediaReader reader = MediaReader.Open(file, new MediaReadOptions { Limits = limits });
            MediaRoundTripTests.ReadAll(reader);
        }
    }

    [Fact]
    public void A_table_that_is_longer_than_its_file_takes_no_memory()
    {
        byte[] file = SampleFiles.Create()["mp4"];
        int at = file.AsSpan().IndexOf("stsz"u8);
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(at + 12), int.MaxValue);
        long before = GC.GetAllocatedBytesForCurrentThread();

        Assert.ThrowsAny<FileFormatException>(() => MediaReader.Open(ByteSource.FromMemory(file)));

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1 << 20);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Many_small_frames_that_unpack_to_much_are_refused(bool isStripped)
    {
        // 200 frames in one block, each of which is a million bytes when it is unpacked.
        const int Frames = 200,
            FrameBytes = 1_000_000;
        byte[] zeros = new byte[FrameBytes];
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.SmallestSize, leaveOpen: true))
            zlib.Write(zeros);
        byte[] frame = isStripped ? [1] : packed.ToArray();
        var block = new List<byte> { 0x81, 0, 0, 0x84, Frames - 1 };
        for (int i = 0; i < Frames; i++)
            block.AddRange(frame);
        var file = new EbmlWriter();
        file.Group(MatroskaIds.Header, all => all.Text(MatroskaIds.DocType, "matroska"));
        file.Group(
            MatroskaIds.Segment,
            all =>
            {
                all.Group(
                    MatroskaIds.Tracks,
                    tracks =>
                        tracks.Group(
                            MatroskaIds.TrackEntry,
                            track =>
                            {
                                track.Number(MatroskaIds.TrackNumber, 1);
                                track.Number(MatroskaIds.TrackType, 17);
                                track.Text(MatroskaIds.CodecId, "S_TEXT/UTF8");
                                track.Group(
                                    MatroskaIds.ContentEncodings,
                                    some =>
                                        some.Group(MatroskaIds.ContentEncoding, one => WriteCompression(one, isStripped, zeros))
                                );
                            }
                        )
                );
                all.Group(
                    MatroskaIds.Cluster,
                    cluster =>
                    {
                        cluster.Number(MatroskaIds.Timestamp, 0);
                        cluster.Bytes(MatroskaIds.SimpleBlock, block.ToArray());
                    }
                );
            }
        );
        using MediaReader reader = MediaReader.Open(
            ByteSource.FromMemory(file.Written.ToArray()),
            new MediaReadOptions { Limits = new MediaLimits { MaxPacketBytes = 4 * FrameBytes } }
        );

        Assert.Throws<ImageLimitExceededException>(() => reader.TryRead(out _));
    }

    [Fact]
    public void A_time_beyond_all_others_is_refused()
    {
        byte[] file = SampleTracks.Write(MediaFormat.Ivf, null, SampleTracks.Create(MediaCodecs.Vp8));
        BinaryPrimitives.WriteInt64LittleEndian(file.AsSpan(32 + 4), long.MinValue + 5);
        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file));

        Assert.Throws<MalformedFileException>(() => reader.TryRead(out _));
    }

    [Fact]
    public void A_seek_reads_clusters_without_lengths_once()
    {
        // Small clusters that do not tell where they end, and only a packet that is no key in each.
        const int Clusters = 1000,
            ClusterBytes = 1 << 12;
        var file = new EbmlWriter();
        file.Group(MatroskaIds.Header, all => all.Text(MatroskaIds.DocType, "webm"));
        file.Raw([0x18, 0x53, 0x80, 0x67, 0xFF]);
        file.Group(
            MatroskaIds.Tracks,
            tracks =>
                tracks.Group(
                    MatroskaIds.TrackEntry,
                    track =>
                    {
                        track.Number(MatroskaIds.TrackNumber, 1);
                        track.Number(MatroskaIds.TrackType, 1);
                        track.Text(MatroskaIds.CodecId, "V_VP8");
                    }
                )
        );
        for (int i = 0; i < Clusters; i++)
        {
            file.Raw([0x1F, 0x43, 0xB6, 0x75, 0xFF]);
            file.Number(MatroskaIds.Timestamp, i);
            file.Bytes(MatroskaIds.SimpleBlock, [0x81, 0, 0, 0, .. new byte[ClusterBytes]]);
        }

        var bytes = new CountingSource(ByteSource.FromMemory(file.Written.ToArray()));
        using MediaReader reader = MediaReader.Open(bytes);
        reader.Seek(TimeSpan.FromSeconds(3));

        Assert.InRange(bytes.Reads, 1, 10 * Clusters);
    }

    [Fact]
    public void Headers_that_are_empty_or_absent_do_no_harm()
    {
        // A sequence header of AV1 without a byte.
        byte[] file = SampleTracks.Write(MediaFormat.Ivf, null, SampleTracks.Create(MediaCodecs.Av1));
        file[32 + 12 + 1] = 0;
        using (MediaReader reader = MediaReader.Open(ByteSource.FromMemory(file)))
            Assert.True(reader.TryRead(out _));

        // A second file of Ogg behind the first, whose FLAC begins with sound.
        file = SampleTracks.Write(MediaFormat.Ogg, null, SampleTracks.Create(MediaCodecs.Flac));
        int first = file.AsSpan().IndexOf("\u007FFLAC"u8);
        file[first] = 0xFF;
        Assert.ThrowsAny<FileFormatException>(() => MediaReader.Open(ByteSource.FromMemory(file)));
    }

    [Fact]
    public void A_writer_refuses_what_it_cannot_keep()
    {
        using var stream = new MemoryStream();
        using MediaWriter writer = MediaWriter.Create(stream, MediaFormat.Mp4);
        SampleTrack video = SampleTracks.Create(MediaCodecs.H264);
        Assert.Throws<InvalidOperationException>(writer.Finish);
        Assert.Throws<ArgumentException>(() => writer.AddTrack(video.Track with { CodecData = default }));
        Assert.Throws<ArgumentException>(() => writer.AddTrack(video.Track with { TimeBase = default }));
        Assert.Throws<ArgumentException>(() => writer.AddTrack(video.Track with { IsEncrypted = true }));
        Assert.Throws<ArgumentException>(() => writer.AddTrack(SampleTracks.Create(MediaCodecs.Ass).Track));
        Assert.Equal(0, writer.AddTrack(video.Track));
        Assert.Throws<ArgumentException>(() => writer.Write(video.Packets[0] with { Track = 1 }));
        Assert.Throws<ArgumentException>(() => writer.Write(video.Packets[0] with { Duration = -1 }));
        writer.Write(video.Packets[1]);
        Assert.Throws<ArgumentException>(() => writer.Write(video.Packets[0]));
        Assert.Throws<InvalidOperationException>(() => writer.AddTrack(video.Track));
        writer.Finish();
        Assert.Throws<InvalidOperationException>(() => writer.Write(video.Packets[2]));
        writer.Dispose();
        Assert.Throws<ObjectDisposedException>(() => writer.Write(video.Packets[2]));
    }

    [Fact]
    public void Times_are_told_in_other_units_to_the_nearest_one()
    {
        MediaTimeBase film = new(1001, 30000),
            thousandths = MediaTimeBase.PerSecond(1000);

        Assert.Equal(33, MediaTimeBase.Scale(1, film, thousandths));
        Assert.Equal(-33, MediaTimeBase.Scale(-1, film, thousandths));
        Assert.Equal(100_100, MediaTimeBase.Scale(3000, film, thousandths));
        Assert.Equal(3000, film.FromTimeSpan(TimeSpan.FromMilliseconds(100_100)));
        Assert.Equal(long.MaxValue, MediaTimeBase.Scale(long.MaxValue / 2, film, new MediaTimeBase(1, int.MaxValue)));
    }

    [Fact]
    public void The_last_time_until_another_is_not_behind_it()
    {
        MediaTimeBase fine = MediaTimeBase.PerSecond(1_000_000_000);
        var tick = new TimeSpan(1);

        // Those from 50 to 149 are told as the first tick.
        Assert.Equal(tick, fine.ToTimeSpan(149));
        Assert.Equal((149, 49), (fine.LastUntil(tick), fine.LastUntil(TimeSpan.Zero)));
        MediaTimeBase film = new(1001, 30000);
        Assert.Equal((0, 1), (film.LastUntil(TimeSpan.FromMilliseconds(33)), film.LastUntil(TimeSpan.FromMilliseconds(34))));
        Assert.True(film.ToTimeSpan(film.LastUntil(TimeSpan.MaxValue)) <= TimeSpan.MaxValue);
    }

    private static void WriteCompression(EbmlWriter one, bool isStripped, byte[] zeros) =>
        one.Group(
            MatroskaIds.ContentCompression,
            how =>
            {
                how.Number(MatroskaIds.ContentAlgorithm, isStripped ? 3 : 0);
                if (isStripped)
                    how.Bytes(MatroskaIds.ContentSettings, zeros);
            }
        );

    private sealed class CountingSource(IByteSource source) : IByteSource
    {
        internal int Reads { get; private set; }

        public long Length => source.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            Reads++;
            return source.ReadAt(offset, destination);
        }

        public void Dispose() => source.Dispose();
    }
}

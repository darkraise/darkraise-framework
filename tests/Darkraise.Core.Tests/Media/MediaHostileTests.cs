using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Testing;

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
        if (name is not "ivf")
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
}

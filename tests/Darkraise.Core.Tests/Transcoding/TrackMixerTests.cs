using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Transcoding;

namespace Darkraise.Tests.Transcoding;

public sealed class TrackMixerTests
{
    private static readonly MediaTrack s_track = new()
    {
        Kind = MediaKind.Audio,
        Codec = MediaCodecs.PcmLittleEndian,
        TimeBase = MediaTimeBase.PerSecond(1000),
        SampleRate = 1000,
        Channels = 1,
        BitsPerSample = 16,
    };

    [Fact]
    public void Packets_are_written_in_the_order_of_their_times()
    {
        using var stream = new MemoryStream();
        using MediaWriter writer = MediaWriter.Create(stream, MediaFormat.Matroska);
        var mixer = new TrackMixer(writer, 3, null, CancellationToken.None);
        mixer.Open(1, s_track with { Language = "vie" });
        mixer.Write(1, PacketAt(10));
        mixer.Write(1, PacketAt(30));
        // The first is opened later, and the last never.
        mixer.Open(0, s_track with { Language = "eng" });
        mixer.End(2);
        mixer.Write(0, PacketAt(0));
        mixer.Write(0, PacketAt(20));
        mixer.End(1);
        mixer.Write(0, PacketAt(40));
        mixer.End(0);
        writer.Finish();

        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(stream.ToArray()));
        Assert.Equal(["eng", "vie"], reader.Tracks.Select(track => track.Language));
        var found = new List<(int, long)>();
        while (reader.TryRead(out MediaPacket packet))
            found.Add((packet.Track, reader.Tracks[packet.Track].TimeBase.ToTimeSpan(packet.Time).Milliseconds));
        Assert.Equal([(0, 0), (1, 10), (0, 20), (1, 30), (0, 40)], found);
    }

    [Fact]
    public async Task A_track_that_is_far_ahead_waits_for_the_others()
    {
        const int Large = 1 << 20,
            Count = 40;
        using var stream = new MemoryStream();
        using MediaWriter writer = MediaWriter.Create(stream, MediaFormat.Matroska);
        var mixer = new TrackMixer(writer, 2, null, TestContext.Current.CancellationToken);
        mixer.Open(0, s_track);
        mixer.Open(1, s_track);
        int done = 0;
        Task ahead = Task.Run(() =>
        {
            for (int i = 0; i < Count; i++)
            {
                mixer.Write(0, new MediaPacket(0, i, i, 1, true, new byte[Large]));
                Interlocked.Increment(ref done);
            }

            mixer.End(0);
        });
        while (Volatile.Read(ref done) < 16)
            await Task.Delay(1, TestContext.Current.CancellationToken);
        await Task.Delay(100, TestContext.Current.CancellationToken);

        Assert.Equal(16, Volatile.Read(ref done));
        mixer.End(1);
        await ahead;
        writer.Finish();
        Assert.True(stream.Length > (long)Count * Large);
    }

    private static MediaPacket PacketAt(long time) => new(0, time, time, 10, true, new byte[20]);
}

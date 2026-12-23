using Darkraise.Remote;
using Darkraise.Remote.Ssh.Channels;

namespace Darkraise.Tests.Remote.Ssh.Channels;

// What a channel holds for its reader, by the segments it takes from the pool. The hook sees what this thread rents, so the
// buffer is used here without a channel around it.
public sealed class SshChannelReceiveBufferTests
{
    private const int Segment = 32 * 1024;

    // An idle channel holds nothing, and a connection has a thousand of them.
    [Fact]
    public void A_segment_is_rented_with_the_first_byte_and_goes_back_with_the_last()
    {
        List<long> rented = Watch(rents =>
        {
            var buffer = new SshChannelReceiveBuffer(new Lock());
            Assert.Empty(rents);
            byte[] target = new byte[100];
            for (int round = 1; round <= 3; round++)
            {
                Assert.Equal(0, buffer.Append(new byte[10]));
                Assert.Equal(0, buffer.Append(new byte[20]));
                Assert.Equal(round, rents.Count);
                Assert.Equal(30, buffer.Read(target));
                Assert.Equal(0, buffer.Length);
            }
        });

        Assert.Equal(new long[] { Segment, Segment, Segment }, rented);
    }

    // A server may send a secret, and the pool hands a segment on as it is.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_segment_goes_back_to_the_pool_cleared(bool stops)
    {
        // The pool gives a thread what that thread has returned last.
        byte[] segment = RemoteBuffers.Rent(Segment);
        RemoteBuffers.Return(segment, clear: true);
        byte[] data = new byte[1_000];
        data.AsSpan().Fill(0xA5);
        var buffer = new SshChannelReceiveBuffer(new Lock());
        buffer.Append(data);
        Assert.Equal(data, segment[..data.Length]);

        if (stops)
        {
            buffer.Stop();
        }
        else
        {
            Assert.Equal(data.Length, buffer.Read(data));
        }

        Assert.False(segment.AsSpan().ContainsAnyExcept((byte)0));
        Assert.Same(segment, RemoteBuffers.Rent(Segment));
        RemoteBuffers.Return(segment);
    }

    // However small the packets are, what they bring stands closely packed.
    [Fact]
    public void Many_small_packets_take_no_more_segments_than_their_bytes()
    {
        byte[] sent = new byte[1_000_003];
        new Random(8).NextBytes(sent);
        var buffer = new SshChannelReceiveBuffer(new Lock());

        List<long> rented = Watch(_ =>
        {
            for (int start = 0; start < sent.Length; start += 77)
            {
                buffer.Append(sent.AsSpan(start, Math.Min(77, sent.Length - start)));
            }
        });

        Assert.Equal(31, rented.Count);
        Assert.Equal(sent.Length, buffer.Length);
        byte[] received = new byte[sent.Length];
        int read = 0;
        while (read < received.Length)
        {
            int length = buffer.Read(received.AsSpan(read, Math.Min(50_000, received.Length - read)));
            Assert.InRange(length, 1, 50_000);
            read += length;
        }

        Assert.Equal(sent, received);
        Assert.Equal(0, buffer.Read(received));
    }

    // Data for a read that waits is copied once, and only the rest of it needs a segment.
    [Fact]
    public async Task A_read_that_waits_gets_the_data_without_a_segment()
    {
        var buffer = new SshChannelReceiveBuffer(new Lock());
        byte[] target = new byte[5];
        Assert.True(buffer.TryWait(target));
        Assert.False(buffer.TryWait(new byte[1]));
        var task = new ValueTask<int>(buffer, buffer.Version);

        List<long> rented = Watch(rents =>
        {
            Assert.Equal(0, buffer.Append([]));
            Assert.True(buffer.IsWaiting);
            Assert.Equal(5, buffer.Append("hello"u8));
            Assert.False(buffer.IsWaiting);
            Assert.Empty(rents);
            Assert.Equal(0, buffer.Append(" there"u8));
        });

        Assert.Equal(new long[] { Segment }, rented);
        Assert.Equal("hello"u8, target);

        // The read is over for the server, but nobody has taken its result yet, so no other one may wait.
        Assert.False(buffer.TryWait(new byte[1]));
        buffer.Complete(5);
        Assert.Equal(5, await task);
        Assert.True(buffer.TryWait(target));
        Assert.True(buffer.TryEndWait());
        Assert.False(buffer.TryEndWait());
    }

    private static List<long> Watch(Action<List<long>> use)
    {
        var rented = new List<long>();
        RemoteBuffers.RequestedForTests = rented.Add;
        try
        {
            use(rented);
        }
        finally
        {
            RemoteBuffers.RequestedForTests = null;
        }

        return rented;
    }
}

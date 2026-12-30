using System.Runtime.CompilerServices;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Transport;

// These look at something that the whole process shares, so they run alone.
[CollectionDefinition("RemoteTransportAlone", DisableParallelization = true)]
public sealed class SshTransportAllocationDefinition;

[Collection("RemoteTransportAlone")]
public sealed class SshTransportAllocationTests(ITestOutputHelper output)
{
    private readonly ManualClock _clock = new();

    // One byte goes to the server and comes back, as a keystroke does: a packet each way, and four waits that suspend. The
    // counter is that of the process, so the scripted server allocates nothing either. The JIT compiles while this runs, which
    // allocates; there the test only shows that it runs. The MAC counts in the last row alone: the other ciphers have none.
    [Theory(Timeout = 60_000)]
    [InlineData(SshCipherAlgorithm.Aes256Gcm, SshMacAlgorithm.HmacSha512Etm)]
    [InlineData(SshCipherAlgorithm.ChaCha20Poly1305, SshMacAlgorithm.HmacSha512Etm)]
    [InlineData(SshCipherAlgorithm.Aes256Ctr, SshMacAlgorithm.HmacSha1)]
    public async Task One_packet_each_way_allocates_nothing(SshCipherAlgorithm cipher, SshMacAlgorithm mac)
    {
        var server = new SshServerPeerOptions { Time = _clock, Macs = [SshAlgorithms.NameOf(mac)] };
        await using var run = new TransportRun(_clock, server)
        {
            Algorithms = TransportRun.Policy with { Ciphers = [cipher], Macs = [mac] },
        };
        SshTransport transport = await run.ConnectAsync(run.Peer.Wire.First);
        await run.LogInAsync();
        uint channel = await run.OpenEchoAsync();

        // The request for the shell has left by then. What a handler still has to send is lost when another one replaces it.
        await run.RoundTripAsync();
        var keyboard = new Keyboard(transport, TransportMessage.ChannelData(channel, [1]));
        transport.Attach(keyboard);

        // The loop stands in this method, because one that is awaited in each run would allocate its own state machine.
        long best = long.MaxValue;
        for (int turn = 0; turn < 6; turn++)
        {
            long before = GC.GetTotalAllocatedBytes(precise: true);
            for (int key = 0; key < 1_000; key++)
            {
                await keyboard.TypeAsync();
            }

            // The first turn warms up.
            best = turn == 0 ? best : Math.Min(best, GC.GetTotalAllocatedBytes(precise: true) - before);
        }

        output.WriteLine($"{cipher} with {mac}, best of five: {best} bytes");
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            Assert.Equal(0, best);
        }
    }

    // What was decrypted, and the login with its password, stood in these. The pool hands an array on as it is.
    [Fact(Timeout = 30_000)]
    public async Task Both_buffers_go_back_to_the_pool_without_what_they_held()
    {
        await using var run = new TransportRun(_clock);
        await run.LogInAsync();
        await run.RoundTripAsync();
        byte[][] buffers = run.Wire.Buffers;
        Assert.Equal(2, buffers.Length);
        Assert.All(buffers, static buffer => Assert.True(buffer.AsSpan().ContainsAnyExcept((byte)0)));

        await run.EndAsync();

        Assert.All(buffers, static buffer => Assert.False(buffer.AsSpan().ContainsAnyExcept((byte)0)));
    }

    // Sends one payload again and again, each time that the last one has come back.
    private sealed class Keyboard(ISshPacketLink link, byte[] payload) : ISshPacketHandler
    {
        private readonly AsyncSignal _echoed = new();
        private volatile bool _isPressed;
        private volatile bool _isClosed;

        public ValueTask TypeAsync()
        {
            ObjectDisposedException.ThrowIf(_isClosed, link);
            _isPressed = true;
            link.RequestSend();
            return _echoed.WaitAsync();
        }

        public bool OnPacket(ReadOnlySpan<byte> received)
        {
            if (received[0] == SshMessage.ChannelData)
            {
                _echoed.Set();
            }

            return true;
        }

        public int TakePacket(Span<byte> destination)
        {
            if (!_isPressed)
            {
                return 0;
            }

            _isPressed = false;
            payload.CopyTo(destination);
            return payload.Length;
        }

        // Ends the wait for an echo that does not come any more, and every later one.
        public void OnClosed(RemoteException? cause)
        {
            _isClosed = true;
            _echoed.Set();
        }
    }
}

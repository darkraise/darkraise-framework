using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Servers;

public class ServerProbeTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(500);

    [Theory]
    [InlineData("SSH-2.0-OpenSSH_8.9\r\n", "2.0", "OpenSSH_8.9")]
    [InlineData("SSH-2.0-OpenSSH_8.9p1 Ubuntu-3ubuntu0.10\r\n", "2.0", "OpenSSH_8.9p1")]
    [InlineData("SSH-2.0-dropbear_2026.94", "2.0", "dropbear_2026.94")]
    [InlineData("SSH-1.99-x\r\n", null, "protocol 1.99")]
    [InlineData("SSH-1.5-x\r\n", null, "protocol 1.5")]
    [InlineData("hello\r\n", null, "SSH-")]
    [InlineData("", null, "empty")]
    [InlineData("long", null, "255")]
    public void ParseLine_reads_an_identification(string line, string? protocol, string expected)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(line == "long" ? "SSH-2.0-" + new string('a', 246) + "\r\n" : line);
        if (protocol is null)
        {
            FormatException rejected = Assert.Throws<FormatException>(() => ServerProbe.ParseLine(bytes));
            Assert.Contains(expected, rejected.Message, StringComparison.Ordinal);
            return;
        }

        (string parsedProtocol, string software) = ServerProbe.ParseLine(bytes);
        Assert.Equal(protocol, parsedProtocol);
        Assert.Equal(expected, software);
    }

    [Theory]
    [InlineData("openssh", "10.6p2", "SSH-2.0-OpenSSH_10.6", true)]
    [InlineData("openssh", "8.9p1", "SSH-2.0-OpenSSH_8.9", true)]
    [InlineData("openssh", "8.9p1", "SSH-2.0-OpenSSH_8.9p1", true)]
    [InlineData("dropbear", "2026.94", "SSH-2.0-dropbear_2026.94", true)]
    [InlineData("openssh", "8.9p1", "SSH-1.99-OpenSSH_8.9", false)]
    [InlineData("openssh", "8.9p1", "SSH-2.0-OpenSSH_9.9", false)]
    [InlineData("openssh", "8.9p1", "SSH-2.0-OpenSSH_8.9p2", false)]
    [InlineData("dropbear", "2026.94", "SSH-2.0-OpenSSH_10.6", false)]
    public void Matches_follows_the_labels(string software, string version, string line, bool expected)
    {
        Assert.Equal(expected, ServerProbe.Matches(Server(22, software, version), line));
    }

    [Theory]
    [InlineData("closed port", "refused the connection|sent no identification within")]
    [InlineData("accepts and closes", "closed the connection")]
    [InlineData("silent", "sent no identification within")]
    [InlineData("a 300-byte line", "longer than 255 bytes")]
    [InlineData("an unterminated 300-byte line", "longer than 255 bytes")]
    [InlineData("5,000 bytes with no SSH-", "4096 bytes without an identification")]
    [InlineData("protocol 1.5", "protocol 1.5 is not 2.0")]
    public async Task Probe_fails_within_its_limit(string peer, string cause)
    {
        await using Peer listener = Peer.Start(
            peer switch
            {
                "closed port" => null,
                "accepts and closes" => [],
                "silent" => Peer.Silent,
                "a 300-byte line" => Encoding.ASCII.GetBytes(new string('x', 300) + "\r\n"),
                "an unterminated 300-byte line" => Encoding.ASCII.GetBytes(new string('x', 300)),
                "5,000 bytes with no SSH-" => Encoding.ASCII.GetBytes(
                    string.Concat(Enumerable.Repeat("not an identification\r\n", 220))
                ),
                _ => Encoding.ASCII.GetBytes("SSH-1.5-old\r\n"),
            }
        );

        Stopwatch clock = Stopwatch.StartNew();
        ServerProbeException failure = await Assert.ThrowsAsync<ServerProbeException>(() =>
            ServerProbe.ReadIdentificationAsync(Server(listener.Port), Limit, TestContext.Current.CancellationToken)
        );
        clock.Stop();

        Assert.Contains("probe-test", failure.Message, StringComparison.Ordinal);
        // A closed loopback port is refused on Linux and macOS but runs into the limit on Windows: '|' separates either cause.
        Assert.Contains(cause.Split('|'), c => failure.Message.Contains(c, StringComparison.Ordinal));
        Assert.Contains("received", failure.Message, StringComparison.Ordinal);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), $"took {clock.Elapsed}");
    }

    [Fact]
    public async Task Probe_skips_lines_before_the_identification()
    {
        await using Peer listener = Peer.Start(Encoding.ASCII.GetBytes("hello\r\nSSH-2.0-dropbear_2026.94\r\n"));
        string line = await ServerProbe.ReadIdentificationAsync(
            Server(listener.Port),
            Limit,
            TestContext.Current.CancellationToken
        );
        Assert.Equal("SSH-2.0-dropbear_2026.94", line);
    }

    [Fact]
    public async Task Probe_passes_a_cancelled_token_through()
    {
        await using Peer listener = Peer.Start(Peer.Silent);
        using CancellationTokenSource cancellation = new(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ServerProbe.ReadIdentificationAsync(Server(listener.Port), TimeSpan.FromSeconds(5), cancellation.Token)
        );
    }

    private static RemoteServer Server(int port, string software = "openssh", string version = "10.6p2") =>
        new(
            "probe-test",
            software,
            version,
            new RemoteEndpoint("127.0.0.1", port),
            "darkraise",
            "throwaway",
            "/k",
            ["ssh-ed25519 AAAA"]
        );

    // A loopback listener that answers its first connection with the given bytes and then holds it open; no bytes and
    // no Silent closes the connection at once, and null closes the port before the probe connects.
    private sealed class Peer : IAsyncDisposable
    {
        public static readonly byte[] Silent = [0];

        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _serving;

        private Peer(TcpListener listener, byte[] answer)
        {
            _listener = listener;
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            _serving = ServeAsync(answer);
        }

        public int Port { get; }

        public static Peer Start(byte[]? answer)
        {
            TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            Peer peer = new(listener, answer ?? []);
            if (answer is null)
                listener.Stop();
            return peer;
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync().ConfigureAwait(false);
            _listener.Stop();
            try
            {
                await _serving.ConfigureAwait(false);
            }
            catch (Exception exception)
                when (exception is OperationCanceledException or SocketException or ObjectDisposedException or IOException) { }
            _stop.Dispose();
        }

        private async Task ServeAsync(byte[] answer)
        {
            using TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
            if (answer.Length == 0)
                return;
            NetworkStream stream = client.GetStream();
            if (!ReferenceEquals(answer, Silent))
                await stream.WriteAsync(answer, _stop.Token).ConfigureAwait(false);
            await Task.Delay(Timeout.Infinite, _stop.Token).ConfigureAwait(false);
        }
    }
}

using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Forwarding;

// The sample of the README's section "Forwarding ports". It is the body between its two markers, line for line, run here through a
// scripted server that is a database and a web page to whoever connects.
public sealed class SshForwardingSampleTests
{
    [Fact(Timeout = 60_000)]
    public async Task Ports_in_both_directions()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Program = PlayAsync });
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        var statusBar = new StatusBar();

        // README:ssh-forwarding
        // ssh -L 0:db.internal:5432. This machine listens and the server connects, so db.internal is a name of the server's
        // network. The system chooses the port.
        await using SshForward database = connection.AddForward(
            SshForwardRequest.Local(SshForwardAddress.Loopback(0), SshForwardAddress.Tcp("db.internal", 5432))
        );

        // One connection that cannot be passed on, such as when the database is down. The forward goes on. The handlers run on the
        // thread pool.
        database.ConnectionFailed += (_, failed) => statusBar.Show(failed.Failure.Message);

        // The forward itself does not listen any more, such as when the SSH connection is lost.
        database.StateChanged += (_, change) =>
        {
            if (change.Failure is { } failure)
            {
                statusBar.Show(failure.Message);
            }
        };
        await database.StartAsync(cancellationToken);
        string connectionString = $"Host=127.0.0.1;Port={database.BoundTo!.Port};Database=shop";

        // ssh -R 8080:localhost:5000. The server listens and this machine connects, here to a program of its own.
        await using SshForward preview = connection.AddForward(
            SshForwardRequest.Remote(SshForwardAddress.Loopback(8080), SshForwardAddress.Loopback(5000))
        );
        try
        {
            await preview.StartAsync(cancellationToken);
        }
        catch (SshForwardException e) when (e.Reason == SshForwardError.RefusedByServer)
        {
            statusBar.Show("The server does not let you listen on port 8080.");
        }

        // ssh -D 0. A SOCKS5 proxy: each program names its own target, and the server looks the name up.
        await using SshForward proxy = connection.AddForward(SshForwardRequest.Dynamic(SshForwardAddress.Loopback(0)));
        await proxy.StartAsync(cancellationToken);
        using var handler = new SocketsHttpHandler { Proxy = new WebProxy($"socks5://127.0.0.1:{proxy.BoundTo!.Port}") };
        using var http = new HttpClient(handler);
        string page = await http.GetStringAsync("http://wiki.internal/", cancellationToken);
        // README:end

        Assert.Equal("wiki.internal:80 says hello", page);
        Assert.Equal(SshForwardAddress.Loopback(8080), preview.BoundTo);
        Assert.Equal("", statusBar.Text);
        Assert.StartsWith("Host=127.0.0.1;Port=", connectionString, StringComparison.Ordinal);
        using Socket program = await ForwardFace.DialAsync(database);
        await ForwardFace.SayAsync(program, "select\r\n\r\n"u8.ToArray());
        Assert.EndsWith(
            "db.internal:5432 says hello",
            Encoding.ASCII.GetString(await ForwardFace.ReadToEndAsync(program)),
            StringComparison.Ordinal
        );
    }

    // Answers everything up to an empty line as a web server does, and leaves.
    private static async Task PlayAsync(PeerSession session)
    {
        var request = new StringBuilder();
        byte[] buffer = new byte[256];
        while (!request.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            int count = await session.Input.ReadAsync(buffer);
            if (count == 0)
            {
                return;
            }

            request.Append(Encoding.ASCII.GetString(buffer, 0, count));
        }

        string text = $"{session.Target} says hello";
        await session.Output.WriteAsync(
            Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {text.Length}\r\n\r\n{text}")
        );
    }

    // Stands for the control of an application that shows a message.
    private sealed class StatusBar
    {
        private volatile string _text = "";

        public string Text => _text;

        public void Show(string text) => _text = text;
    }
}

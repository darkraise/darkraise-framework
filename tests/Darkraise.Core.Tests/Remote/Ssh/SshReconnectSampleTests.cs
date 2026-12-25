using System.Text;
using System.Threading.Channels;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh;

// The sample of the README's section "Reconnecting". It is the body between its two markers, line for line, run here against
// scripted servers of which the first is cut off.
public sealed class SshReconnectSampleTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("darkraise-reconnect-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact(Timeout = 60_000)]
    public async Task A_terminal_that_comes_back()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        string keyFile = Path.Combine(_folder.FullName, "id_ed25519");
        await File.WriteAllTextAsync(keyFile, PeerKeys.Ed25519UserFile, cancellationToken);
        await using var host = new ReconnectHost(static number => new SshServerPeerOptions
        {
            UserName = "deploy",
            Program = session => PlayAsync(session, isLast: number == 2),
        });
        ConnectionRoute route = host;
        IHostKeyVerifier verifier = new StubVerifier();
        var statusBar = new StatusBar();
        var window = new TerminalWindow { Shown = text => CutBehind(text, host) };

        // README:ssh-reconnect
        // Every attempt signs with the key. Its using stands in front of that of the connection, which therefore ends first.
        using SshPrivateKey key = await SshPrivateKey.LoadAsync(keyFile, cancellationToken: cancellationToken);
        var options = new SshConnectionOptions("server.example.org", "deploy")
        {
            HostKeyVerifier = verifier,
            Authentication = [new SshPublicKeyAuthentication(key)],
            Route = route,
        };
        var policy = new SshReconnectPolicy { FirstDelay = TimeSpan.FromMilliseconds(250) };
        await using SshReconnectingConnection connection = await SshReconnectingConnection.ConnectAsync(
            options,
            policy,
            cancellationToken
        );

        // The handler runs on the thread pool, so an application with a user interface moves to its own thread.
        connection.StateChanged += (_, change) => statusBar.Show($"{change.State}");

        // The forward moves to each new connection by itself.
        SshForward database = connection.AddForward(
            SshForwardRequest.Local(SshForwardAddress.Loopback(0), SshForwardAddress.Tcp("db.internal", 5432))
        );
        await database.StartAsync(cancellationToken);

        // A shell does not. Whatever ran in it is lost with its connection, and the next one is a new program.
        bool hasEnded = false;
        while (!hasEnded)
        {
            // Throws the reason once there will be no other connection.
            SshConnection current = await connection.WaitForConnectionAsync(cancellationToken);
            try
            {
                await using SshShell shell = await current.OpenShellAsync(cancellationToken: cancellationToken);
                await window.RunAsync(shell, cancellationToken);
                hasEnded = true;
            }
            catch (RemoteException) when (connection.Current != current)
            {
                // The link is gone, and not only this shell has failed: wait for the next one.
            }
        }
        // README:end

        Assert.Equal("first second", window.Text);
        Assert.Equal(2, host.Connects);
        foreach (string expected in new[] { "Waiting", "Connecting", "Connected" })
        {
            Assert.Equal(expected, await statusBar.NextAsync(cancellationToken));
        }
    }

    // The first shell runs until its connection is cut, the last one ends by itself.
    private static async Task PlayAsync(PeerSession session, bool isLast)
    {
        await session.Output.WriteAsync(isLast ? "second"u8.ToArray() : "first "u8.ToArray());
        if (isLast)
        {
            await session.ExitAsync(0);
        }
        else
        {
            // Nobody types anything, so this ends with the connection.
            Assert.Equal(0, await session.Input.ReadAsync(new byte[1]));
        }
    }

    private static void CutBehind(string text, ReconnectHost host)
    {
        if (text == "first ")
        {
            host.Server.Cut();
        }
    }

    // Stands for the control of an application that shows a terminal.
    private sealed class TerminalWindow
    {
        public required Action<string> Shown { get; init; }

        public string Text { get; private set; } = "";

        // Shows what the terminal prints until its program ends.
        public async Task RunAsync(SshShell terminal, CancellationToken cancellationToken)
        {
            byte[] buffer = new byte[256];
            int read;
            while ((read = await terminal.ReadAsync(buffer, cancellationToken)) > 0)
            {
                Text += Encoding.ASCII.GetString(buffer, 0, read);
                Shown(Text);
            }
        }
    }

    private sealed class StatusBar
    {
        private readonly Channel<string> _texts = Channel.CreateUnbounded<string>();

        public void Show(string text) => _texts.Writer.TryWrite(text);

        public Task<string> NextAsync(CancellationToken cancellationToken) => _texts.Reader.ReadAsync(cancellationToken).AsTask();
    }
}

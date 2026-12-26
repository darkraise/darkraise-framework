using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Behaviour;

// Commands, shells and tunnels on a host that has them.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class SshSessionTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_command_gives_its_status_and_both_outputs(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection connection = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);

        SshCommandResult result = await connection.RunCommandAsync(
            "printf 'the output'; printf 'the error' >&2; exit 7",
            cancellationToken: Token
        );

        Assert.Equal(new TerminalExit(7), result.Exit);
        Assert.Equal("the output", Encoding.UTF8.GetString(result.StandardOutput.Span));
        Assert.Equal("the error", Encoding.UTF8.GetString(result.StandardError.Span));
        Assert.False(result.IsTruncated);
    }

    // The command says that it runs, and is one process, so that nothing is left of it. If the signal is lost it ends by itself.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_signal_ends_a_command(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection connection = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using SshCommand command = await connection.StartCommandAsync(
            "echo ready; exec sleep 30",
            cancellationToken: Token
        );
        byte[] ready = new byte[6];
        await command.StandardOutput.ReadExactlyAsync(ready, Token);
        Assert.Equal("ready\n", Encoding.UTF8.GetString(ready));

        await command.SendSignalAsync("TERM", Token);

        Assert.Equal(new TerminalExit(Signal: "TERM"), await command.Completion.WaitAsync(Token));
    }

    // What runs in the terminal sees its size, and sees it change. The terminal shows each line that is typed as well, in which
    // the size does not stand yet.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_shell_sees_how_large_its_terminal_is(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection connection = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using SshShell shell = await connection.OpenShellAsync(cancellationToken: Token);

        await shell.WriteAsync("echo size=$(stty size).\n"u8.ToArray(), Token);
        await ReadAsync(shell, until: "size=24 80.");
        await shell.ResizeAsync(new TerminalSize(132, 43), Token);
        await shell.WriteAsync("echo size=$(stty size).\n"u8.ToArray(), Token);
        await ReadAsync(shell, until: "size=43 132.");
        await shell.WriteAsync("exit 7\n"u8.ToArray(), Token);
        await ReadAsync(shell, until: null);

        Assert.Equal(new TerminalExit(7), await shell.Completion.WaitAsync(Token));
    }

    // The tunnel leads to the server's own port, as the server sees it, so that nothing else has to run there. Through it the
    // server introduces itself as it has done here, and goes on once it has read who is speaking.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_tunnel_leads_to_a_port_that_the_server_reaches(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection connection = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using Stream tunnel = await connection.OpenTcpAsync(new RemoteEndpoint("127.0.0.1", 22), Token);

        byte[] identification = new byte[Encoding.UTF8.GetByteCount(connection.Info.ServerIdentification)];
        await tunnel.ReadExactlyAsync(identification, Token);
        await tunnel.WriteAsync("SSH-2.0-Darkraise\r\n"u8.ToArray(), Token);

        // The end of that line, and the first packet: its length, the length of its padding, and its message number.
        byte[] rest = new byte[8];
        await tunnel.ReadExactlyAsync(rest, Token);
        Assert.Equal(connection.Info.ServerIdentification, Encoding.UTF8.GetString(identification));
        Assert.Equal("\r\n"u8.ToArray(), rest[..2]);
        Assert.Equal(SshMessage.KexInit, rest[7]);
    }

    // Reads until a text has come, or up to the end when there is none to wait for.
    private static async Task ReadAsync(SshShell shell, string? until)
    {
        var seen = new StringBuilder();
        byte[] buffer = new byte[4096];
        while (until is null || !seen.ToString().Contains(until, StringComparison.Ordinal))
        {
            int length = await shell.ReadAsync(buffer, Token);
            if (length == 0)
            {
                Assert.True(until is null, $"The shell ended without {until}: {seen}");
                return;
            }

            seen.Append(Encoding.UTF8.GetString(buffer, 0, length));
        }
    }
}

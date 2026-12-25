using System.Net;
using System.Net.Sockets;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Forwarding;

namespace Darkraise.Tests.Remote.Behaviour;

// OpenSSH's own ssh-agent, which runs on an announced server in the folder of a test. It is reached from here over a forward to
// its socket, as if it ran on this machine.
internal sealed class HostAgent : SshAgentConnector, IAsyncDisposable
{
    private readonly HostFolder _folder;
    private readonly HostPrograms _program;
    private readonly SshForward _forward;

    private HostAgent(HostFolder folder, HostPrograms program, SshForward forward)
    {
        _folder = folder;
        _program = program;
        _forward = forward;
    }

    // The connection is the test's, and leads to the server that has the folder.
    public static async Task<HostAgent> StartAsync(SshConnection connection, HostFolder folder)
    {
        HostPrograms program = await folder.StartAsync(HostScripts.Agent);
        try
        {
            SshForward forward = connection.AddForward(
                SshForwardRequest.Local(SshForwardAddress.Loopback(0), SshForwardAddress.UnixSocket($"{folder.Path}/agent"))
            );
            await forward.StartAsync(TestContext.Current.CancellationToken);
            return new HostAgent(folder, program, forward);
        }
        catch
        {
            await program.DisposeAsync();
            throw;
        }
    }

    // Runs ssh-add in the folder.
    public Task AddAsync(string arguments) => _folder.RunAsync($"SSH_AUTH_SOCK=$PWD/agent ssh-add -q {arguments}");

    public override async Task<Stream> ConnectAsync(CancellationToken cancellationToken = default)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, _forward.BoundTo!.Port), cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public ValueTask DisposeAsync() => _program.DisposeAsync();
}

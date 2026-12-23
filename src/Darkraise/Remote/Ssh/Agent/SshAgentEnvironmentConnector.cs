using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Agent;

// The agent that SSH_AUTH_SOCK names. A test gives the variable's value and the kind of system, because the environment is
// the whole process's.
[Experimental("DRREMOTE001")]
internal sealed class SshAgentEnvironmentConnector(Func<string?> readSocket, bool isWindows) : SshAgentConnector
{
    internal const string Variable = "SSH_AUTH_SOCK";

    // The pipe of the agent service that comes with Windows.
    private const string ServicePipe = "openssh-ssh-agent";

    public override async Task<Stream> ConnectAsync(CancellationToken cancellationToken = default) =>
        await Choose().ConnectAsync(cancellationToken).ConfigureAwait(false);

    // Only Windows has pipe paths. Elsewhere //./pipe/x is a file name like any other.
    internal SshAgentConnector Choose()
    {
        string? socket = readSocket();
        if (string.IsNullOrEmpty(socket))
        {
            return isWindows
                ? new SshAgentPipeConnector(ServicePipe)
                : throw new RemoteConnectionException($"{Variable} is not set, so no SSH agent is known.", isTransient: false);
        }

        return isWindows && SshAgentPipeConnector.IsPipePath(socket)
            ? new SshAgentPipeConnector(socket)
            : new SshAgentSocketConnector(socket);
    }
}

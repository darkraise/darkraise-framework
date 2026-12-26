using System.Diagnostics.CodeAnalysis;
using System.Net.Sockets;

namespace Darkraise.Remote.Ssh.Agent;

// An agent behind a Unix socket. Windows has these too, since version 1803 of Windows 10.
[Experimental("DRREMOTE001")]
internal sealed class SshAgentSocketConnector : SshAgentConnector
{
    private readonly UnixDomainSocketEndPoint _endPoint;

    internal SshAgentSocketConnector(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        Path = path;
        _endPoint = new UnixDomainSocketEndPoint(path);
    }

    internal string Path { get; }

    public override async Task<Stream> ConnectAsync(CancellationToken cancellationToken = default)
    {
        Socket? socket = null;
        try
        {
            socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await socket.ConnectAsync(_endPoint, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch (Exception error)
        {
            socket?.Dispose();
            if (error is not SocketException failure)
            {
                throw;
            }

            throw new RemoteConnectionException(
                $"The socket {RemoteText.EscapeShort(Path)} of the SSH agent could not be opened: {failure.SocketErrorCode}.",
                isTransient: true,
                innerException: failure
            );
        }
    }
}

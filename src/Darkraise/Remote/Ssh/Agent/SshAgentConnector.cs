using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Agent;

/// <summary>
/// How an SSH agent is reached. An agent holds private keys and signs with them, so that no other program has to read one.
/// </summary>
/// <remarks>
/// Derive from this class to reach an agent in another way than the ones here. A connector serves any number of connects at
/// once and stays its maker's: nothing in the module disposes it.
/// </remarks>
[Experimental("DRREMOTE001")]
public abstract class SshAgentConnector
{
    /// <summary>Creates the connector.</summary>
    protected SshAgentConnector() { }

    /// <summary>
    /// The agent that OpenSSH's programs would ask: the one that the environment variable <c>SSH_AUTH_SOCK</c> names. The
    /// variable is read again at each connect.
    /// </summary>
    /// <remarks>
    /// On Windows a value that starts with <c>\\.\pipe\</c> or <c>//./pipe/</c> names a pipe, and without the variable it is
    /// the pipe <c>openssh-ssh-agent</c> of the agent service that comes with Windows. Every other value is the path of a
    /// Unix socket. On other systems there is no agent when the variable is not set. An empty value counts as not set.
    /// </remarks>
    public static SshAgentConnector Default { get; } =
        new SshAgentEnvironmentConnector(
            static () => Environment.GetEnvironmentVariable(SshAgentEnvironmentConnector.Variable),
            OperatingSystem.IsWindows()
        );

    /// <summary>An agent that listens on a Unix socket.</summary>
    /// <param name="path">The path of the socket.</param>
    /// <returns>The connector.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="path"/> is empty, or longer than this system lets the path of a socket be.
    /// </exception>
    public static SshAgentConnector UnixSocket(string path) => new SshAgentSocketConnector(path);

    /// <summary>An agent that listens on a named pipe of this computer, as agents on Windows do.</summary>
    /// <remarks>
    /// The pipe has a quarter of a second to answer, because one that does not exist would otherwise be waited for without
    /// end. The program that made the pipe can learn which user connects, and cannot act as that user. Nobody checks whose
    /// program that is: while the agent does not run, another user of the computer can stand in for it.
    /// <para>
    /// This is for Windows. Elsewhere .NET makes a named pipe of a Unix socket in the folder for temporary files, which any user
    /// may have made: use <see cref="UnixSocket"/> there, with a path in a folder that only the user can write to.
    /// </para>
    /// </remarks>
    /// <param name="name">The name of the pipe, or its whole path, which starts with <c>\\.\pipe\</c>.</param>
    /// <returns>The connector.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> is empty, a path without a name, or has a part that is <c>.</c> or <c>..</c>, by which Windows
    /// would leave the pipes of this computer.
    /// </exception>
    public static SshAgentConnector NamedPipe(string name) => new SshAgentPipeConnector(name);

    /// <summary>Opens a connection to the agent.</summary>
    /// <remarks>
    /// <see cref="SshAgentClient"/> speaks the agent protocol (RFC 9987) over the stream and disposes it. Whatever this method
    /// or the stream throws reaches the client's caller inside an <see cref="SshAgentException"/>, whose reason is
    /// <see cref="SshAgentError.Unavailable"/>; only an <see cref="OperationCanceledException"/> comes out as it is. So a
    /// connector throws what fits its own way to the agent.
    /// </remarks>
    /// <param name="cancellationToken">Cancels the connect.</param>
    /// <returns>A stream that carries bytes both ways. It belongs to the caller.</returns>
    public abstract Task<Stream> ConnectAsync(CancellationToken cancellationToken = default);
}

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO.Pipes;
using System.Security.Principal;

namespace Darkraise.Remote.Ssh.Agent;

// An agent behind a named pipe of this computer.
[Experimental("DRREMOTE001")]
internal sealed class SshAgentPipeConnector : SshAgentConnector
{
    // Without a limit .NET waits for ever for a pipe that does not exist, which is every Windows host whose agent service is
    // off. With one it still tries at least once, and waits for a pipe that is busy with another client.
    internal const int ConnectMilliseconds = 250;

    // Windows takes either kind of slash. The two are of one length.
    private const string Prefix = @"\\.\pipe\";
    private const string SlashPrefix = "//./pipe/";

    internal SshAgentPipeConnector(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        Name = IsPipePath(name) ? name[Prefix.Length..] : name;
        if (Name.Length == 0)
        {
            throw new ArgumentException("The path of a pipe ends in its name.", nameof(name));
        }

        // .NET makes a path of the name and Windows takes the steps in it: `..\..\UNC\host\x` would be a file of another computer,
        // where Windows logs on as the user.
        if (HasStep(Name))
        {
            throw new ArgumentException("The name of a pipe has no part that is '.' or '..'.", nameof(name));
        }
    }

    // Without the prefix, which .NET puts in front itself.
    internal string Name { get; }

    // Windows does not tell the case of a pipe's path apart.
    internal static bool IsPipePath(string path) =>
        path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(SlashPrefix, StringComparison.OrdinalIgnoreCase);

    // Windows takes a part for a step only when it is just that: `a..b` and `...` are names.
    private static bool HasStep(string name)
    {
        foreach (Range part in name.AsSpan().SplitAny('\\', '/'))
        {
            if (name.AsSpan(part) is "." or "..")
            {
                return true;
            }
        }

        return false;
    }

    public override async Task<Stream> ConnectAsync(CancellationToken cancellationToken = default)
    {
        // Any program can make a pipe of this name while the agent is not running, and .NET's shorter constructors let whoever
        // made it act as the user who connects. At the level of identification it learns who that is and nothing more.
        // PipeOptions.CurrentUserOnly would refuse the agent service of Windows, which runs as another user.
        var pipe = new NamedPipeClientStream(
            ".",
            Name,
            PipeDirection.InOut,
            PipeOptions.Asynchronous,
            TokenImpersonationLevel.Identification
        );
        try
        {
            await pipe.ConnectAsync(ConnectMilliseconds, cancellationToken).ConfigureAwait(false);
            return pipe;
        }
        catch (Exception error)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            if (error is OperationCanceledException)
            {
                throw;
            }

            string name = RemoteText.EscapeShort(Name);
            string message =
                error is TimeoutException
                    ? string.Create(
                        CultureInfo.InvariantCulture,
                        $"No SSH agent answered on the pipe {name} within {ConnectMilliseconds} ms."
                    )
                    : $"The pipe {name} of the SSH agent could not be opened: {error.GetType().Name}.";
            throw new RemoteConnectionException(message, isTransient: true, innerException: error);
        }
    }
}

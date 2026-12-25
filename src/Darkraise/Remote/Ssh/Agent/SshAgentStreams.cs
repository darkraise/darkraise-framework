using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Agent;

// The connection to an agent, for whoever opens one: the client, and the binding in front of it. A connector and its stream are
// the application's as a rule, so nothing here relies on their looking at a token, and what they throw comes out as an
// SshAgentException.
[Experimental("DRREMOTE001")]
internal static class SshAgentStreams
{
    // Whatever goes wrong is an SshAgentException, but for a cancellation: of the caller's token, or of a connector that gave up
    // by itself. The wait ends with the token also when the connector does not, and what that brings later is closed.
    public static async Task<Stream> ConnectAsync(SshAgentConnector connector, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Task<Stream>? connecting = null;
        try
        {
            connecting = connector.ConnectAsync(cancellationToken);
            return await connecting.WaitAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("The connector gave no stream.");
        }
        catch (Exception error)
        {
            if (connecting is not null)
            {
                _ = DiscardAsync(connecting);
            }

            // A cancelled connect is one whatever the connector made of it.
            cancellationToken.ThrowIfCancellationRequested();
            if (error is OperationCanceledException)
            {
                throw;
            }

            throw Unavailable("The SSH agent could not be reached", error);
        }
    }

    // The module's own exceptions say in safe words what failed. Of one from elsewhere only the type is named.
    public static SshAgentException Unavailable(string what, Exception cause)
    {
        string why = cause switch
        {
            RemoteException => cause.Message,
            EndOfStreamException => "it ended before the answer did.",
            _ => $"{cause.GetType().Name}.",
        };
        return new SshAgentException($"{what}: {why}", SshAgentError.Unavailable, cause);
    }

    // It never throws.
    public static async Task CloseAsync(Stream stream)
    {
        try
        {
            await stream.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Nobody uses the stream any more, so nothing depends on how it ends.
        }
    }

    // For a task that nobody waits for any more, whose failure would else count as one that nobody has seen.
    public static void ObserveLater(Task task) =>
        _ = task.ContinueWith(
            static ended => _ = ended.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );

    // A connector may bring its stream after the caller has stopped waiting for it.
    private static async Task DiscardAsync(Task<Stream> connecting)
    {
        try
        {
            await CloseAsync(await connecting.ConfigureAwait(false)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // It brought none, and the caller knows already that there is no agent.
        }
    }
}

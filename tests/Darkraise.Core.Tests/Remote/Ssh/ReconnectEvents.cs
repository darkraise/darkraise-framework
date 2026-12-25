using System.Threading.Channels;
using Darkraise.Remote.Ssh;

namespace Darkraise.Tests.Remote.Ssh;

// Hears the changes of a reconnecting connection and hands them out one by one.
internal sealed class ReconnectEvents
{
    private readonly Channel<SshReconnectEventArgs> _changes = Channel.CreateUnbounded<SshReconnectEventArgs>();

    public ReconnectEvents(SshReconnectingConnection connection) =>
        connection.StateChanged += (sender, change) =>
        {
            if (!ReferenceEquals(connection, sender))
            {
                _changes.Writer.TryComplete(new InvalidOperationException("The sender is not the connection."));
            }

            _changes.Writer.TryWrite(change);
        };

    // Whether NextAsync has handed out all that was heard so far.
    public bool IsEmpty => _changes.Reader.Count == 0;

    public Task<SshReconnectEventArgs> NextAsync() => _changes.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask();

    public async Task<SshReconnectEventArgs> NextAsync(SshReconnectState expected)
    {
        SshReconnectEventArgs change = await NextAsync();
        Assert.True(change.State == expected, $"{change.State} came in place of {expected}: {change.Failure}");
        return change;
    }
}

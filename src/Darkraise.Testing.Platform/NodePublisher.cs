using System.Runtime.ExceptionServices;
using System.Threading.Channels;
using Microsoft.Testing.Platform.Extensions.Messages;

namespace Darkraise.Testing.Platform;

internal sealed class NodePublisher
{
    private readonly Channel<TestNode> queue = Channel.CreateUnbounded<TestNode>(
        new UnboundedChannelOptions { SingleReader = true }
    );
    private readonly Func<TestNode, Task> publish;
    private readonly Task pump;

    public NodePublisher(Func<TestNode, Task> publish)
    {
        ArgumentNullException.ThrowIfNull(publish);
        this.publish = publish;
        pump = Task.Run(PumpAsync);
    }

    public void Enqueue(TestNode node)
    {
        // The runner reports nothing once it has concluded, so a write after completion is a session bug, not a late result.
        if (!queue.Writer.TryWrite(node))
            throw new InvalidOperationException($"the result of {node.Uid.Value} was published after the session completed");
    }

    public Task CompleteAsync()
    {
        queue.Writer.TryComplete();
        return pump;
    }

    private async Task PumpAsync()
    {
        ExceptionDispatchInfo? failure = null;
        await foreach (TestNode node in queue.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            // Nodes after a failure are read and dropped, not left to pile up in the unbounded queue.
            if (failure is not null)
                continue;
            try
            {
                await publish(node).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                failure = ExceptionDispatchInfo.Capture(exception);
            }
        }
        failure?.Throw();
    }
}

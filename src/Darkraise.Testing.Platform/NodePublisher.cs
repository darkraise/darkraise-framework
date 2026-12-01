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

    public void Enqueue(TestNode node) => queue.Writer.TryWrite(node);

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

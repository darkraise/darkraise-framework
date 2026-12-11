using Darkraise.Testing.Platform;
using Microsoft.Testing.Platform.Extensions.Messages;

namespace Darkraise.Tests.Testing.Platform;

public sealed class NodePublisherTests
{
    [Fact]
    public async Task Nodes_are_published_in_enqueue_order()
    {
        List<string> published = [];
        NodePublisher publisher = new(async node =>
        {
            await Task.Yield();
            lock (published)
                published.Add(node.Uid.Value);
        });
        List<string> enqueued = [];
        Lock order = new();

        Thread[] threads =
        [
            .. Enumerable
                .Range(0, 8)
                .Select(thread => new Thread(() =>
                {
                    for (int i = 0; i < 500; i++)
                    {
                        lock (order)
                        {
                            TestNode node = Node($"{thread}-{i}");
                            publisher.Enqueue(node);
                            enqueued.Add(node.Uid.Value);
                        }
                    }
                })),
        ];
        foreach (Thread thread in threads)
            thread.Start();
        foreach (Thread thread in threads)
            thread.Join();
        await publisher.CompleteAsync();

        Assert.Equal(4000, published.Count);
        Assert.Equal(enqueued, published);
    }

    [Fact]
    public async Task Enqueue_never_waits_for_a_slow_publish()
    {
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<string> published = [];
        NodePublisher publisher = new(async node =>
        {
            await gate.Task;
            published.Add(node.Uid.Value);
        });

        // The loop runs off the test thread and the gate opens before any assertion, so an Enqueue that waits for the
        // publish fails this test instead of hanging the suite.
        Task enqueued = Task.Run(() =>
        {
            for (int i = 0; i < 1000; i++)
                publisher.Enqueue(Node(i.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        });
        bool returned = await Task.WhenAny(enqueued, Task.Delay(TimeSpan.FromSeconds(5))) == enqueued;
        int publishedWhileClosed = published.Count;
        gate.SetResult();
        await enqueued.WaitAsync(TimeSpan.FromSeconds(30));
        await publisher.CompleteAsync();

        Assert.True(returned, "1000 enqueues waited for the publish");
        Assert.Equal(0, publishedWhileClosed);
        Assert.Equal(
            Enumerable.Range(0, 1000).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            published
        );
    }

    [Fact]
    public async Task A_publish_that_throws_stops_and_surfaces()
    {
        InvalidOperationException failure = new("bus closed");
        TaskCompletionSource thrown = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<string> published = [];
        int calls = 0;
        NodePublisher publisher = new(node =>
        {
            if (++calls == 3)
            {
                thrown.SetResult();
                throw failure;
            }
            published.Add(node.Uid.Value);
            return Task.CompletedTask;
        });

        publisher.Enqueue(Node("a"));
        publisher.Enqueue(Node("b"));
        publisher.Enqueue(Node("c"));
        await thrown.Task.WaitAsync(TimeSpan.FromSeconds(10));
        publisher.Enqueue(Node("d"));
        publisher.Enqueue(Node("e"));

        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(publisher.CompleteAsync));
        Assert.Equal(["a", "b"], published);
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task A_node_enqueued_after_completion_throws()
    {
        List<string> published = [];
        NodePublisher publisher = new(node =>
        {
            published.Add(node.Uid.Value);
            return Task.CompletedTask;
        });
        publisher.Enqueue(Node("a"));
        await publisher.CompleteAsync();

        InvalidOperationException late = Assert.Throws<InvalidOperationException>(() => publisher.Enqueue(Node("b")));
        Assert.Equal("the result of b was published after the session completed", late.Message);
        Assert.Equal(["a"], published);
    }

    private static TestNode Node(string uid) => new() { Uid = uid, DisplayName = uid };
}

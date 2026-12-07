using System.Text;
using Darkraise.Remote;
using Xunit;

namespace Darkraise.Tests.Remote;

// The README's terminal sample is the body between the two markers, run here against a scripted channel.
public sealed class TerminalChannelSample
{
    [Fact]
    public async Task Sample_ReadsEveryByteBeforeAnOrderlyEnd()
    {
        var channel = new ScriptedChannel([Bytes("hello "), Bytes("world")], failure: null);
        using var output = new MemoryStream();

        TerminalExit exit = await ReadToEndAsync(channel, output, TestContext.Current.CancellationToken);

        Assert.Equal(Bytes("hello world"), output.ToArray());
        Assert.Equal(0, channel.LastRead);
        Assert.Equal(new TerminalExit(0), exit);
    }

    [Fact]
    public async Task Sample_ReadsWhatArrivedBeforeAFailure_ThenSeesTheCompletionFault()
    {
        var failure = new RemoteConnectionException("link lost", isTransient: true);
        var channel = new ScriptedChannel([Bytes("partial")], failure);
        using var output = new MemoryStream();
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        RemoteConnectionException thrown = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            ReadToEndAsync(channel, output, cancellationToken)
        );

        Assert.Equal(Bytes("partial"), output.ToArray());
        Assert.Same(failure, thrown);
        Assert.Same(failure, await Assert.ThrowsAsync<RemoteConnectionException>(() => channel.Completion));
    }

    private static async Task<TerminalExit> ReadToEndAsync(
        ITerminalChannel channel,
        Stream output,
        CancellationToken cancellationToken
    )
    {
        // README:terminal-read
        byte[] buffer = new byte[4096];
        int read;
        while ((read = await channel.ReadAsync(buffer, cancellationToken)) > 0)
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        return await channel.Completion;
        // README:end
    }

    private static byte[] Bytes(string text) => Encoding.ASCII.GetBytes(text);

    // Yields its chunks one per read, then ends in order with exit code 0 or, given a failure, throws it from every
    // later read and faults Completion with the same instance.
    private sealed class ScriptedChannel(byte[][] chunks, Exception? failure) : ITerminalChannel
    {
        private readonly TaskCompletionSource<TerminalExit> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _next;

        public int LastRead { get; private set; } = -1;

        public Task<TerminalExit> Completion => _completion.Task;

        public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_next < chunks.Length)
            {
                byte[] chunk = chunks[_next++];
                chunk.CopyTo(buffer);
                LastRead = chunk.Length;
                return ValueTask.FromResult(chunk.Length);
            }
            if (failure is not null)
            {
                _completion.TrySetException(failure);
                return ValueTask.FromException<int>(failure);
            }

            _completion.TrySetResult(new TerminalExit(0));
            LastRead = 0;
            return ValueTask.FromResult(0);
        }

        public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask ResizeAsync(TerminalSize size, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask<bool> SendBreakAsync(TimeSpan duration, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

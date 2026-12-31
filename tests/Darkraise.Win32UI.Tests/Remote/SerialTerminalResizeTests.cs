using Darkraise.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

public sealed class SerialTerminalResizeTests
{
    [Fact]
    public async Task A_size_does_nothing()
    {
        await using var port = new SerialTestPort();

        await port.Terminal.ResizeAsync(new TerminalSize(80, 24, 640, 480));
        await port.Terminal.ResizeAsync(new TerminalSize(0, 0));

        Assert.Empty(port.Device.Calls);
        Assert.Equal(0, port.Device.Probes);
    }

    [Fact]
    public async Task A_negative_number_is_refused()
    {
        await using var port = new SerialTestPort();
        TerminalSize[] sizes = [new(-1, 24), new(80, -1), new(80, 24, -1), new(80, 24, 0, -1)];

        foreach (TerminalSize size in sizes)
        {
            ArgumentOutOfRangeException refusal = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
                await port.Terminal.ResizeAsync(size)
            );
            Assert.Equal("size", refusal.ParamName);
        }
    }

    [Fact]
    public async Task A_cancelled_token_cancels_every_call()
    {
        await using var port = new SerialTestPort();
        var cancelled = new CancellationToken(canceled: true);
        Func<Task>[] calls =
        [
            async () => await port.Terminal.ReadAsync(new byte[8], cancelled),
            async () => await port.Terminal.WriteAsync(new byte[] { 1 }, cancelled),
            async () => await port.Terminal.WriteAsync(ReadOnlyMemory<byte>.Empty, cancelled),
            async () => await port.Terminal.ResizeAsync(new TerminalSize(80, 24), cancelled),
            async () => await port.Terminal.SendBreakAsync(TimeSpan.Zero, cancelled),
            async () => await port.Terminal.SetDtrAsync(true, cancelled),
            async () => await port.Terminal.SetRtsAsync(true, cancelled),
        ];

        foreach (Func<Task> call in calls)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call().WaitAsync(SerialTestPort.Limit));
        }

        await port.Terminal.WriteAsync(new byte[] { 2 }).AsTask().WaitAsync(SerialTestPort.Limit);
        Assert.Equal(new[] { "write" }, port.Device.Calls.ToArray());
    }
}

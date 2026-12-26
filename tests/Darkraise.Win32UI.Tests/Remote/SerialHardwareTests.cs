using System.Diagnostics;
using Darkraise.Remote;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

// The owner's check of a real port, for which someone has to pull an adapter out and put it in again. No other test opens a port
// of the computer.
public sealed class SerialHardwareTests
{
    private const string Variable = "DARKRAISE_SERIAL_PORT";

    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(2);

    [Fact]
    public async Task An_adapter_that_is_pulled_out_is_lost_and_opens_again_once_it_is_back()
    {
        string? name = Environment.GetEnvironmentVariable(Variable);
        Assert.SkipUnless(!string.IsNullOrEmpty(name), $"no serial port named ({Variable})");
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Assert.Contains(name, SerialTerminal.GetPortNames());

        await using (SerialTerminal terminal = await OpenAsync(name, cancellationToken))
        {
            await terminal
                .WriteAsync("darkraise\r\n"u8.ToArray(), cancellationToken)
                .AsTask()
                .WaitAsync(Patience, cancellationToken);
            RemoteConnectionException loss = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
                terminal.Completion.WaitAsync(Patience, cancellationToken)
            );
            Assert.True(loss.IsTransient);
        }

        SerialTerminal? reopened = null;
        long start = Stopwatch.GetTimestamp();
        while (reopened is null)
        {
            try
            {
                reopened = await OpenAsync(name, cancellationToken);
            }
            catch (RemoteConnectionException) when (Stopwatch.GetElapsedTime(start) < Patience)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }
        }

        await using (reopened)
        {
            await reopened
                .WriteAsync("darkraise\r\n"u8.ToArray(), cancellationToken)
                .AsTask()
                .WaitAsync(Patience, cancellationToken);
            Assert.False(reopened.Completion.IsCompleted);
        }
    }

    private static async Task<SerialTerminal> OpenAsync(string name, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Patience);
        return await SerialTerminal.OpenAsync(new SerialTerminalOptions(name), limit.Token);
    }
}

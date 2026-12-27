using System.Diagnostics;
using System.Text;
using Darkraise.Remote;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

// The owner's check of a real port, for which someone has to pull an adapter out and put it in again: once the test waits, there
// are two minutes for each. No other test but that of GitHub's runner opens a port of the computer.
public sealed class SerialHardwareTests
{
    private const string Variable = "DARKRAISE_SERIAL_PORT";

    // 1 when the person has tied TX to RX. A console that echoes what is typed looks the same from here, and is not to be sent
    // thousands of bytes that mean nothing.
    private const string LoopVariable = "DARKRAISE_SERIAL_LOOP";

    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task An_adapter_that_is_pulled_out_is_lost_and_opens_again_once_it_is_back()
    {
        string? name = Environment.GetEnvironmentVariable(Variable);
        Assert.SkipUnless(!string.IsNullOrEmpty(name), $"no serial port named ({Variable})");
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Assert.Contains(name, SerialTerminal.GetPortNames());

        await using (SerialTerminal terminal = await OpenAsync(name, cancellationToken))
        {
            RemoteConnectionException refusal = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
                OpenAsync(name, cancellationToken)
            );
            Assert.True(refusal.IsTransient);

            await TalkAsync(terminal, cancellationToken);
            foreach (bool active in new[] { false, true })
            {
                await terminal.SetDtrAsync(active, cancellationToken).AsTask().WaitAsync(Patience, cancellationToken);
                await terminal.SetRtsAsync(active, cancellationToken).AsTask().WaitAsync(Patience, cancellationToken);
            }

            long start = Stopwatch.GetTimestamp();
            bool hasBreak = await terminal
                .SendBreakAsync(TimeSpan.FromMilliseconds(500), cancellationToken)
                .AsTask()
                .WaitAsync(Patience, cancellationToken);
            Assert.True(!hasBreak || Stopwatch.GetElapsedTime(start) >= TimeSpan.FromMilliseconds(490));
            Say(hasBreak ? "The device sent a break." : "The device has no break.");
            Assert.False(terminal.Completion.IsCompleted);

            Say("Pull the adapter out now.");
            RemoteConnectionException loss = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
                terminal.Completion.WaitAsync(Patience, cancellationToken)
            );
            Assert.True(loss.IsTransient);
            Say(loss.Message);
        }

        Say("Put the adapter back in now.");
        await using SerialTerminal reopened = await OpenOnceItIsBackAsync(name, cancellationToken);
        await TalkAsync(reopened, cancellationToken);
        Assert.False(reopened.Completion.IsCompleted);
    }

    // Sends a line and says what came. With TX tied to RX it has to come back, and then more than the driver takes at once, whole.
    private static async Task TalkAsync(SerialTerminal terminal, CancellationToken cancellationToken)
    {
        byte[] line = Encoding.ASCII.GetBytes($"darkraise {Guid.NewGuid():N}\r\n");
        await terminal.WriteAsync(line, cancellationToken).AsTask().WaitAsync(Patience, cancellationToken);
        byte[] answer = await ReadUntilQuietAsync(terminal, cancellationToken);
        bool isBack = answer.AsSpan().IndexOf(line) >= 0;
        if (Environment.GetEnvironmentVariable(LoopVariable) != "1")
        {
            Say(
                $"{answer.Length} bytes came, {(isBack ? "the line that was sent among them" : "and not the line that was sent")}."
            );
            return;
        }

        Assert.True(isBack, $"TX is not tied to RX: {answer.Length} bytes came, and not the line that was sent.");
        byte[] sent = SerialTestPort.Pattern(20_000);
        Task writing = terminal.WriteAsync(sent, cancellationToken).AsTask();
        byte[] received = await ReadUntilQuietAsync(terminal, cancellationToken);
        await writing.WaitAsync(Patience, cancellationToken);
        Assert.Equal(sent, received);
        Say($"TX is tied to RX: {received.Length} bytes were read back as they were sent.");
    }

    private static async Task<byte[]> ReadUntilQuietAsync(SerialTerminal terminal, CancellationToken cancellationToken)
    {
        var received = new List<byte>();
        byte[] buffer = new byte[4096];
        long start = Stopwatch.GetTimestamp();
        // A device that never stops talking has said enough by then.
        while (Stopwatch.GetElapsedTime(start) < Patience)
        {
            using var quiet = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            quiet.CancelAfter(Quiet);
            try
            {
                int read = await terminal.ReadAsync(buffer, quiet.Token);
                received.AddRange(buffer.AsSpan(0, read));
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                break;
            }
        }

        return [.. received];
    }

    // As an application does: it tries again for as long as the failure is transient. Any other ends the test.
    private static async Task<SerialTerminal> OpenOnceItIsBackAsync(string name, CancellationToken cancellationToken)
    {
        long start = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                return await OpenAsync(name, cancellationToken);
            }
            catch (RemoteConnectionException e) when (e.IsTransient && Stopwatch.GetElapsedTime(start) < Patience)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }
        }
    }

    private static async Task<SerialTerminal> OpenAsync(string name, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Patience);
        return await SerialTerminal.OpenAsync(new SerialTerminalOptions(name) { BaudRate = 115_200 }, limit.Token);
    }

    // Someone stands there and has to know when. The output of a test comes only after its end.
    private static void Say(string line) => Console.WriteLine(line);
}

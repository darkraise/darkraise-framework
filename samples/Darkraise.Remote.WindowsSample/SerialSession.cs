using System.Text;
using Darkraise.Remote.Sample;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Remote.WindowsSample;

/// <summary>The command <c>serial</c>: the ports of the computer, or a session on one of them.</summary>
/// <param name="port">The name of the port.</param>
/// <param name="terminal">The terminal that shows what the device sends.</param>
internal sealed class SerialSession(string port, ITerminal terminal)
{
    /// <summary>The exit code of a session that did not begin, or that the person has not ended.</summary>
    private const int Failed = 255;

    /// <summary>Ctrl+]. A device on the line may want every other key, Ctrl+C too, and the line itself has no end.</summary>
    private const byte EndKey = 0x1D;

    /// <summary>How long the port may take to open. The module sets no limit, and the port of a Bluetooth device can take long.</summary>
    public TimeSpan OpenLimit { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>Writes the names of the ports, each on a line of the output.</summary>
    /// <returns>The exit code, 0 also when there is no port.</returns>
    public static async Task<int> ListAsync(ITerminal terminal, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> names = SerialTerminal.GetPortNames();
        if (names.Count == 0)
        {
            terminal.Show("This computer has no serial port.\n");
        }

        string lines = string.Concat(names.Select(static name => name + "\n"));
        await terminal.WriteAsync(Encoding.ASCII.GetBytes(lines), cancellationToken);
        return 0;
    }

    /// <summary>Opens the port and passes on what the device sends and what is typed, until Ctrl+] or a loss.</summary>
    /// <param name="cancellationToken">Ends the session.</param>
    /// <returns>0 when the person has ended it, or 255.</returns>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        if (!terminal.IsInteractive)
        {
            terminal.Show("The input is not a terminal, so nobody could end a session on a serial port.\n");
            return Failed;
        }

        try
        {
            await using SerialTerminal line = await OpenAsync(cancellationToken);
            terminal.Show($"{line.PortName} is open. Ctrl+] ends the session.\n");
            using (terminal.EnterRawMode(dropsInput: true))
            {
                await PassAsync(line, cancellationToken);
            }

            terminal.Show("\nThe session is over.\n");
            return 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            terminal.Show("cancelled\n");
        }
        catch (Exception failure) when (failure is RemoteException or ArgumentException)
        {
            // The module escapes what its messages quote, the name of the port too.
            terminal.Show($"\n{failure.Message}\n");
        }

        return Failed;
    }

    private async Task<SerialTerminal> OpenAsync(CancellationToken cancellationToken)
    {
        // 9600 baud, 8 data bits, no parity and one stop bit, as most consoles have it. An application lets its user choose.
        var options = new SerialTerminalOptions(port);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(OpenLimit);
        try
        {
            return await SerialTerminal.OpenAsync(options, limit.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new RemoteException($"{port} did not open within {OpenLimit.TotalSeconds:0.#} seconds.", isTransient: true);
        }
    }

    // Two flows. Whichever ends first ends the other: the person's by the key, the device's by a loss, which it throws.
    private async Task PassAsync(SerialTerminal line, CancellationToken cancellationToken)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task shown = ShowAsync(line, end.Token);
        Task typed = SendAsync(line, end.Token);
        Task first = await Task.WhenAny(shown, typed);
        await end.CancelAsync();
        foreach (Task flow in new[] { shown, typed })
        {
            try
            {
                await flow;
            }
            catch (Exception error) when (flow != first && error is (OperationCanceledException or RemoteException))
            {
                // It ends because the first one has.
            }
        }
    }

    private async Task ShowAsync(SerialTerminal line, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[4 * 1024];
        while (true)
        {
            int count = await line.ReadAsync(buffer, cancellationToken);
            await terminal.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
        }
    }

    private async Task SendAsync(SerialTerminal line, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[1024];
        while (await terminal.ReadAsync(buffer, cancellationToken) is > 0 and int count)
        {
            int end = buffer.AsSpan(0, count).IndexOf(EndKey);
            await line.WriteAsync(buffer.AsMemory(0, end < 0 ? count : end), cancellationToken);
            if (end >= 0)
            {
                return;
            }
        }
    }
}

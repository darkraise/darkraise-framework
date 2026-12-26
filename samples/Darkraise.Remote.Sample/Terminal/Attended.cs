using System.Runtime.InteropServices;

namespace Darkraise.Remote.Sample;

/// <summary>Runs a command that has the terminal for itself, and gives the terminal back whatever ends the command.</summary>
internal static class Attended
{
    /// <param name="command">Gets the terminal and a token, which a signal to the program cancels.</param>
    /// <returns>The exit code of the command.</returns>
    public static async Task<int> RunAsync(Func<ITerminal, CancellationToken, Task<int>> command)
    {
        // Ctrl+C is a signal only while no question is open and nothing reads the keys: there it is a key.
        // Nobody disposes the source, because a signal may come until the very end.
        var cancel = new CancellationTokenSource();
        using var terminal = new SystemTerminal();
        PosixSignal[] signals = [PosixSignal.SIGINT, PosixSignal.SIGTERM, PosixSignal.SIGHUP, PosixSignal.SIGQUIT];
        PosixSignalRegistration[] registered = [.. signals.Select(signal => PosixSignalRegistration.Create(signal, End))];
        try
        {
            return await command(terminal, cancel.Token);
        }
        finally
        {
            foreach (PosixSignalRegistration one in registered)
            {
                one.Dispose();
            }
        }

        // The terminal comes first: whatever hangs behind it, the person has a working one. A second signal ends the program.
        void End(PosixSignalContext signal)
        {
            terminal.Restore();
            signal.Cancel = !cancel.IsCancellationRequested;
            cancel.Cancel();
        }
    }
}

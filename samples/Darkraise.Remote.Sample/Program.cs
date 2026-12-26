using System.Runtime.InteropServices;

namespace Darkraise.Remote.Sample;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args is [ConnectArguments.Command, ..])
        {
            return ConnectArguments.Parse(args, out string wrong) is { } connect ? await ConnectAsync(connect) : Refuse(wrong);
        }

        return SampleArguments.Parse(args, out string reason) is { } check ? await CheckAsync(check) : Refuse(reason);
    }

    private static int Refuse(string reason)
    {
        Console.Error.WriteLine($"darkraise-remote-sample: {reason}");
        Console.Error.WriteLine($"usage: {SampleArguments.Usage}");
        Console.Error.WriteLine($"       {ConnectArguments.Usage}");
        Console.Error.WriteLine(
            $"       {SampleArguments.PasswordVariable} has the account's password for {SampleArguments.Command}"
        );
        return 2;
    }

    private static async Task<int> CheckAsync(SampleArguments arguments)
    {
        // The first Ctrl+C lets the scenario that is under way remove what it has made, the second one ends the program at once.
        // Nobody disposes it, because the key may be pressed until the very end.
        var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, pressed) =>
        {
            pressed.Cancel = !cancel.IsCancellationRequested;
            cancel.Cancel();
        };

        string? password = Environment.GetEnvironmentVariable(SampleArguments.PasswordVariable);
        var scenarios = new Scenarios(arguments, string.IsNullOrEmpty(password) ? null : password);
        return await Check.RunAsync(scenarios, Console.Out, TimeProvider.System, cancel.Token);
    }

    // Ctrl+C reaches this only while the program connects: at a question and in the shell it is a key.
    private static async Task<int> ConnectAsync(ConnectArguments arguments)
    {
        var cancel = new CancellationTokenSource();
        using var terminal = new SystemTerminal();
        PosixSignal[] signals = [PosixSignal.SIGINT, PosixSignal.SIGTERM, PosixSignal.SIGHUP, PosixSignal.SIGQUIT];
        PosixSignalRegistration[] registered = [.. signals.Select(signal => PosixSignalRegistration.Create(signal, End))];
        try
        {
            return await new Connect(arguments, terminal, UserFiles.Own).RunAsync(cancel.Token);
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

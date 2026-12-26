namespace Darkraise.Remote.Sample;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (SampleArguments.Parse(args, out string reason) is not { } arguments)
        {
            await Console.Error.WriteLineAsync($"darkraise-remote-sample: {reason}");
            await Console.Error.WriteLineAsync(SampleArguments.Usage);
            await Console.Error.WriteLineAsync($"       {SampleArguments.PasswordVariable} has the account's password");
            return 2;
        }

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
}

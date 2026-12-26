namespace Darkraise.Remote.Sample;

internal static class Program
{
    private const int LimitSeconds = 30;

    private static async Task<int> Main(string[] args)
    {
        if (SampleArguments.Parse(args, out string reason) is not { } arguments)
        {
            await Console.Error.WriteLineAsync($"darkraise-remote-sample: {reason}");
            await Console.Error.WriteLineAsync(SampleArguments.Usage);
            await Console.Error.WriteLineAsync($"       {SampleArguments.PasswordVariable} has the account's password");
            return 2;
        }

        string? password = Environment.GetEnvironmentVariable(SampleArguments.PasswordVariable);
        var scenarios = new Scenarios(arguments, string.IsNullOrEmpty(password) ? null : password);
        int passed = 0;
        int skipped = 0;
        int failed = 0;
        foreach ((string name, Func<CancellationToken, Task> runAsync) in scenarios.All)
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(LimitSeconds));
            try
            {
                await runAsync(limit.Token);
                passed++;
                Console.WriteLine($"ok {name}");
            }
            catch (ScenarioSkipped skip)
            {
                skipped++;
                Console.WriteLine($"skip {name}: {skip.Message}");
            }
            catch (Exception failure)
            {
                failed++;
                Console.WriteLine($"FAIL {name}: {Describe(failure, limit.IsCancellationRequested)}");
            }
        }

        if (failed > 0)
        {
            Console.WriteLine($"{failed} scenarios failed");
            return 1;
        }

        Console.WriteLine($"{passed} scenarios passed{(skipped > 0 ? $", {skipped} skipped" : "")}");
        return 0;
    }

    // One line. The module escapes what its messages quote of a server, and the others are about this machine.
    private static string Describe(Exception failure, bool isLate) =>
        failure switch
        {
            ScenarioFailure => failure.Message,
            OperationCanceledException when isLate => $"it took longer than {LimitSeconds} s",
            _ => $"{failure.GetType().Name}: {failure.Message.ReplaceLineEndings(" ")}",
        };
}

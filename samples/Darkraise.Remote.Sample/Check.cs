using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Sample;

/// <summary>The command <c>check</c>: runs the scenarios and reports each in a line.</summary>
internal static class Check
{
    private const int LimitSeconds = 10;

    /// <summary>Runs the scenarios one after another.</summary>
    /// <param name="scenarios">The scenarios. The first one shows whether the server lets the user in at all.</param>
    /// <param name="output">Takes the report.</param>
    /// <param name="time">Measures the time that a scenario has.</param>
    /// <param name="cancellationToken">Ends the run once the scenario that is under way has cleaned up.</param>
    /// <returns>The exit code: 0 when nothing failed, 1 when a scenario did or the run was cancelled.</returns>
    public static async Task<int> RunAsync(
        Scenarios scenarios,
        TextWriter output,
        TimeProvider time,
        CancellationToken cancellationToken
    )
    {
        int passed = 0;
        int skipped = 0;
        int failed = 0;
        int named = 0;
        foreach ((string name, Func<CancellationToken, Task> runAsync) in scenarios.All)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            if (failed > 0 && !scenarios.HasLoggedIn)
            {
                skipped++;
                await output.WriteLineAsync($"skip {name}: known-host failed", CancellationToken.None);
                continue;
            }

            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(LimitSeconds), time);
            using var end = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
            string line;
            try
            {
                await runAsync(end.Token);
                passed++;
                line = $"ok {name}";
            }
            catch (ScenarioSkipped skip)
            {
                skipped++;
                line = $"skip {name}: {skip.Message}";
            }
            catch (Exception failure)
            {
                failed++;
                line =
                    $"FAIL {name}: {Describe(failure, limit.IsCancellationRequested, cancellationToken.IsCancellationRequested)}";
            }

            // A cancelled run still tells what it did, so no line of the report takes the token.
            await output.WriteLineAsync(line, CancellationToken.None);
            for (; named < scenarios.LeftBehind.Count; named++)
            {
                await output.WriteLineAsync($"left behind: {scenarios.LeftBehind[named]}", CancellationToken.None);
            }
        }

        if (cancellationToken.IsCancellationRequested)
        {
            await output.WriteLineAsync("cancelled", CancellationToken.None);
            return 1;
        }

        await output.WriteLineAsync(
            failed > 0 ? $"{failed} scenarios failed"
                : skipped > 0 ? $"{passed} scenarios passed, {skipped} skipped"
                : $"{passed} scenarios passed",
            CancellationToken.None
        );
        return failed > 0 ? 1 : 0;
    }

    // One line. The module escapes what its messages quote of a server, and the others are about this machine.
    private static string Describe(Exception failure, bool hasEnded, bool isCancelled) =>
        failure switch
        {
            ScenarioFailure => failure.Message,
            OperationCanceledException when isCancelled => "it was cancelled",
            OperationCanceledException when hasEnded => $"it took longer than {LimitSeconds} s",
            _ => $"{failure.GetType().Name}: {failure.Message.ReplaceLineEndings(" ")}{HintOf(failure)}",
        };

    // An application asks its user here, about this one host, and names what is weak: the server may be old, or somebody on the way
    // to it wants the user to give in.
    private static string HintOf(Exception failure) =>
        failure switch
        {
            SshAlgorithmException { LegacyWouldHelp: true } => $" ({SampleArguments.Legacy} would allow it)",
            SshAuthenticationException { LegacyMightHelp: true } => $" ({SampleArguments.Legacy} might help)",
            _ => "",
        };
}
